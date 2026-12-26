using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning;

namespace UpperComputer.Services
{
    /// <summary>
    /// Installs a planned program in the controller, runs it, and follows the run by polling the motors
    /// while the controller gathers the positions of the axes. A program no PROG can hold runs from the
    /// rotary program buffer instead, its lines entered while it runs, as any program does when
    /// <see cref="StreamPrograms"/> is set. Every member runs synchronously on the caller's thread, which
    /// must own the PcommServer transport.
    /// </summary>
    public sealed class PmacMotionExecutor
    {
        public const int PollIntervalMs = 100;

        private const double StartToleranceMm = 0.05;
        private const double EndToleranceMm = 0.05;
        private const double SoftLimitToleranceMm = 0.05;

        // A quick stop still travels through the lookahead distance, so give it this long before escalating
        // to an abort, then this long again for the axes to settle after it.
        private const long QuickStopGraceMs = 700;
        private const long AbortConfirmMs = 1500;

        // Idle for its longest dwell plus this long, a run that has not reached the end has stopped early.
        private const long EarlyStopExtraMs = 1500;
        private const int MaxConsecutiveReadFailures = 10;

        private const int StopPollSleepMs = 20;

        // Ixx90 selects the speed of a RAPID move: at 1 the motor takes Ixx16, which the program header writes.
        private const double ProgramRapidSpeedSelect = 1.0;
        private const int RapidMotorCount = 2;

        // Said when the rotary buffer could not be closed: PMAC would keep what is sent as a program line.
        private const string PortClosedReason = "rotary 缓冲区未能关闭，不能再向控制器发命令";

        private enum StopPhase
        {
            None = 0,
            QuickStop = 1,
            Abort = 2
        }

        private readonly IPmacService _service;
        private readonly PmacProgramInstaller _installer;
        private readonly Func<long> _clockMs;

        private MotionPlan _plan;
        private string _programText;
        private int _programNumber;
        private int _coordinateSystem = 1;
        private bool _usesRapidMoves;

        // The installed program runs from the rotary program buffer: its body is fed by _feeder while it runs.
        private bool _streamed;
        private PmacRotaryFeeder _feeder;

        // The rotary buffer of the run going on, from Start until the run has ended.
        private PmacRotaryBuffer _rotary;
        private int _refusedLine;
        private bool _runTimeErrorBefore;

        private MotionExecutorState _state = MotionExecutorState.Idle;
        private string _statusMessage = "尚未下载校验";
        private bool _statusIsError;

        private TrajectoryTracker _tracker;
        private long _startMs;
        private long _pausedTotalMs;
        private long _pauseStartedMs;
        private long? _idleSinceMs;
        private long _earlyStopAfterMs;
        private int _readFailures;
        private int _lastIndex = -1;
        private double _lastXMm;
        private double _lastYMm;

        // The controller's own record of the run; sealed into LastRun when the run ends.
        private PmacGatherRun _gather;
        private DateTime _runStartedAt;

        private StopPhase _stopPhase;
        private bool _stopEscalated;
        private long _stopStartedMs;
        private string _stopReply;

        // Why a streamed run was stopped by the executor itself, as after a run-time error; null when the
        // operator stopped it.
        private string _haltReason;

        // I190/I290 as they were read before the run, once a motor was switched to 1 for it; null again once
        // they are written back or left to the operator. A motor is written back when its value is not 1.
        private double[] _rapidSpeedSelectBefore;

        public event Action<MotionExecutionProgress> ProgressChanged;
        public event Action<MotionExecutionCompleted> Completed;

        public PmacMotionExecutor(IPmacService service, Func<long> clockMs = null)
        {
            _service = service;
            _installer = new PmacProgramInstaller(service);
            _clockMs = clockMs ?? ClockMs;
        }

        public MotionExecutorState State
        {
            get { return _state; }
        }

        /// <summary>True while the controller is executing or holding the program.</summary>
        public bool IsActive
        {
            get
            {
                return _state == MotionExecutorState.Running || _state == MotionExecutorState.Paused;
            }
        }

        public bool IsInstalled
        {
            get { return _plan != null; }
        }

        /// <summary>
        /// PIDs of other running copies of this program; null skips the check. A copy that is connected
        /// polls the controller, and PMAC keeps those polls in a program buffer that is open.
        /// </summary>
        public Func<IReadOnlyList<int>> OtherInstances
        {
            get;
            set;
        }

        /// <summary>
        /// Whether a run records the axes with the controller's data gathering for the measured
        /// comparison. False leaves the controller's gather settings and buffer memory alone, and
        /// <see cref="LastRun"/> stays null.
        /// </summary>
        public bool GatherEnabled
        {
            get;
            set;
        } = true;

        /// <summary>
        /// True: every program runs from the rotary program buffer, its lines entered while it runs, and
        /// no PROG is written. False: a program goes there only when no PROG can hold it.
        /// </summary>
        public bool StreamPrograms
        {
            get;
            set;
        }

        /// <summary>Words of the rotary program buffer a streamed run is given.</summary>
        internal int RotaryBufferWords
        {
            get;
            set;
        } = PmacRotaryBuffer.DefaultWords;

        /// <summary>True when the installed program will run from the rotary program buffer.</summary>
        internal bool IsStreamed
        {
            get { return _streamed; }
        }

        public string StatusMessage
        {
            get { return _statusMessage; }
        }

        public bool StatusIsError
        {
            get { return _statusIsError; }
        }

        /// <summary>
        /// Latest listing read while installing, for diagnosing a read-back mismatch: that of the PROG, or
        /// that of the rotary buffer when the lines preloaded into it did not list as sent.
        /// </summary>
        public string LastReadbackText
        {
            get;
            private set;
        }

        /// <summary>
        /// The positions the controller reported during the last run that ended, with the plan it ran. Null
        /// until a run has ended, from the moment a new run starts until it ends, and after a run started
        /// with <see cref="GatherEnabled"/> false.
        /// </summary>
        public MachineTrajectoryRecord LastRun
        {
            get;
            private set;
        }

        /// <summary>
        /// Downloads the program and verifies it by read-back. When the PROG holds a different program,
        /// <paramref name="confirmOverwrite"/> decides whether it may be replaced. A program the PROG
        /// cannot hold is prepared for the rotary program buffer instead.
        /// </summary>
        public bool Install(MotionPlan plan, string programText, Func<string, bool> confirmOverwrite)
        {
            if (IsActive)
            {
                SetStatus("程序运行中，不能重新下载", true);
                return false;
            }

            IReadOnlyList<int> others = OtherInstances != null ? OtherInstances() : null;
            if (others != null && others.Count > 0)
            {
                SetStatus(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "检测到另一个上位机实例（PID {0}）。它连着控制器时，状态轮询会被存进正在下载的程序，请先关闭它",
                        string.Join(", ", others)),
                    true);
                return false;
            }

            // A gather buffer holds buffer memory the program needs, so the User Manual has the host delete
            // it before loading. Both commands are accepted when there is nothing to end or to delete.
            string ignored;
            _service.TrySendCommand("ENDGATHER", out ignored);
            _service.TrySendCommand("DELETE GATHER", out ignored);

            _plan = null;
            _programText = null;
            _feeder = null;
            _streamed = false;

            // A rotary buffer, open or only defined, is what a streamed run leaves when it cannot undo
            // itself. It goes after the gather buffer, which PMAC requires to be deleted first.
            ProgramStructure structure = PmacProgramText.Parse(programText);
            if (structure.IsValid)
            {
                string left = PmacRotaryBuffer.Discard(_service, structure.CoordinateSystem);
                if (left != null)
                {
                    SetStatus(left, true);
                    return false;
                }
            }

            if (StreamPrograms)
            {
                return InstallStreamed(plan, programText, structure, string.Empty);
            }

            ProgramInstallResult result = _installer.Install(programText, false);
            LastReadbackText = result.ReadbackText;
            if (result.SlotOccupied)
            {
                bool overwrite = confirmOverwrite != null && confirmOverwrite(result.Message);
                if (!overwrite)
                {
                    SetStatus("已取消：未改写控制器中的程序", false);
                    return false;
                }

                result = _installer.Install(programText, true);
                LastReadbackText = result.ReadbackText;
            }

            if (result.DoesNotFit)
            {
                // Nothing of the program is in the PROG, so its lines go through a rotary buffer while it runs.
                return InstallStreamed(plan, programText, structure, result.Message);
            }

            if (result.Success)
            {
                _plan = plan;
                _programText = programText;
                _programNumber = result.ProgramNumber;
                _coordinateSystem = result.CoordinateSystem;
                _usesRapidMoves = HasRapidMoves(plan);
                _state = MotionExecutorState.Idle;
            }

            SetStatus(result.Message, !result.Success);
            return result.Success;
        }

        /// <summary>
        /// Prepares a program to run from the rotary program buffer: its setup header is sent on line, as
        /// into a PROG, and its body waits for the run, when it is entered and checked before the program
        /// starts. <paramref name="why"/> says what kept it from a PROG.
        /// </summary>
        private bool InstallStreamed(MotionPlan plan, string programText, ProgramStructure structure, string why)
        {
            PmacRotaryFeeder feeder = null;
            string not = structure.IsValid
                ? PmacRotaryFeeder.Size(structure.Body, RotaryBufferWords, out feeder)
                : structure.Error;
            if (not != null)
            {
                SetStatus(why.Length == 0 ? not : why + "；" + not, true);
                return false;
            }

            for (int i = 0; i < structure.OpenIndex; i++)
            {
                string answer;
                string statement = structure.Statements[i].Text;
                if (!_service.TrySendCommand(statement, out answer))
                {
                    SetStatus(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "控制器拒绝程序头第 {0} 行「{1}」：{2}",
                            structure.Statements[i].LineNumber,
                            statement,
                            PmacCommandError.Describe(answer)),
                        true);
                    return false;
                }
            }

            _plan = plan;
            _programText = programText;
            _programNumber = structure.ProgramNumber;
            _coordinateSystem = structure.CoordinateSystem;
            _usesRapidMoves = HasRapidMoves(plan);
            _feeder = feeder;
            _streamed = true;
            _state = MotionExecutorState.Idle;
            SetStatus(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}：程序头已发送，程序体 {1} 条语句约 {2} 字，运行时经 {3} 字的 rotary 缓冲区边送边跑，启动前在控制器上核对预载的行",
                    why.Length == 0 ? "已准备流式下发" : "PROG 装不下（" + why + "），改为流式下发",
                    feeder.LineCount,
                    feeder.TotalWords,
                    RotaryBufferWords),
                false);
            return true;
        }

        /// <summary>True when the controller holds this very program of this very plan.</summary>
        public bool IsInstalledFor(MotionPlan plan, string programText)
        {
            return _plan != null
                && ReferenceEquals(_plan, plan)
                && string.Equals(_programText, programText, StringComparison.Ordinal);
        }

        public void OnConnectionChanged()
        {
            if (IsActive)
            {
                Finish(MotionExecutorState.Stopped, true, "连接状态已变化，无法继续监控程序，请现场确认");
            }

            // A reconnect may reach different buffer contents, so the program has to be verified again.
            _plan = null;
            _programText = null;
            _feeder = null;
            _streamed = false;
        }

        /// <summary>
        /// Checks that the plan can run safely from the current state, switches I190/I290 to the program's rapid
        /// speed for a plan with RAPID moves, starts the controller's data gathering, and starts the program.
        /// Returns null, or why it did not start.
        /// </summary>
        public string Start()
        {
            if (IsActive)
            {
                return null;
            }
            if (_streamed)
            {
                return StartStreamed();
            }

            double xMm;
            double yMm;
            string error = CheckReadyToStart(out xMm, out yMm);
            string answer;
            if (error == null)
            {
                error = SelectProgramRapidSpeed();
            }
            if (error == null && GatherEnabled)
            {
                _gather = new PmacGatherRun();
                error = _gather.Begin(_service);
            }
            if (error == null && !_service.TrySendCommand(Command("B{0}R", _programNumber), out answer))
            {
                error = "启动程序失败：" + PmacCommandError.Describe(answer);
            }
            if (error != null)
            {
                string gatherLeft = _gather != null ? _gather.Abandon(_service, IsConnected) : null;
                _gather = null;
                string left = RestoreRapidSpeedSelect();
                if (left != null)
                {
                    error += "；" + left;
                }
                if (gatherLeft != null)
                {
                    error += "；" + gatherLeft;
                }
                SetStatus(error, true);
                return error;
            }

            EnterRunning(xMm, yMm);
            SetStatus(RunningStatus(), false);
            RaiseProgress();
            return null;
        }

        /// <summary>
        /// Does what <see cref="Start"/> does for a program of a PROG, with the program entered into the
        /// rotary buffer first and proven there before it starts. Nothing moves before R.
        /// </summary>
        private string StartStreamed()
        {
            double xMm;
            double yMm;
            string error = CheckReadyToStart(out xMm, out yMm);
            if (error == null)
            {
                error = SelectProgramRapidSpeed();
            }

            // The rotary buffer takes its words first: PMAC refuses to define one beside a gather buffer.
            _rotary = new PmacRotaryBuffer(_service, _coordinateSystem, RotaryBufferWords);
            if (error == null)
            {
                error = _rotary.Define();
            }
            if (error == null && GatherEnabled)
            {
                _gather = new PmacGatherRun();
                error = _gather.Begin(_service);
            }
            if (error == null)
            {
                error = _rotary.Open();
            }
            if (error == null)
            {
                error = Preload();
            }
            string answer;
            if (error == null && !_service.TrySendCommand(Command("R"), out answer))
            {
                error = "启动程序失败：" + PmacCommandError.Describe(answer);
            }
            if (error != null)
            {
                // UndoStreamedStart lets the buffer go, so its listing is kept first.
                string listing = _rotary != null ? _rotary.LastListing : null;
                string left = UndoStreamedStart();
                LastReadbackText = listing;
                if (left != null)
                {
                    error += "；" + left;
                }
                SetStatus(error, true);
                return error;
            }

            EnterRunning(xMm, yMm);
            SetStatus(RunningStatus(), false);
            RaiseProgress();
            return null;
        }

        /// <summary>
        /// Enters what fits of the program and proves that the controller holds it: the lines, their words,
        /// and for a short program their listing. Also keeps what the coordinate system reported of a
        /// run-time error, which it does not clear by itself, so one during the run can be told from an old one.
        /// </summary>
        private string Preload()
        {
            int refused;
            string failure = _rotary.Fill(_feeder, false, out refused);
            if (failure != null)
            {
                return "预载失败：" + failure;
            }

            PmacCoordinateStatus status;
            _runTimeErrorBefore = _rotary.TryReadStatus(out status) && status.RunTimeError;
            return _rotary.Verify(_feeder);
        }

        /// <summary>
        /// Undoes what a start into the rotary buffer did before it failed: the program is ended and the
        /// buffer closed, the gathering abandoned, the selectors written back, and the buffer deleted, which
        /// takes no gather buffer to exist. Null, or what is left.
        /// </summary>
        private string UndoStreamedStart()
        {
            List<string> left = new List<string>();
            Add(left, EndRotaryProgram());
            bool answers = PortAnswers;
            if (_gather != null)
            {
                PmacGatherRun gather = _gather;
                _gather = null;
                Add(left, gather.Abandon(_service, IsConnected && answers, PortClosedReason));
            }
            Add(left, answers ? RestoreRapidSpeedSelect() : LeaveRapidSpeedSelect());
            Add(left, DeleteRotary());
            return left.Count == 0 ? null : string.Join("；", left.ToArray());
        }

        /// <summary>
        /// False while a rotary buffer may still be open on the port: PMAC then keeps reads and writes as
        /// program lines, so nothing of the kind may be sent.
        /// </summary>
        private static bool PortAnswers
        {
            get { return !PmacRotaryBuffer.IsOpenOnPort; }
        }

        /// <summary>
        /// Reads the motors once and updates progress; ends the run when the program completes, stops early,
        /// or goes unobserved. While it goes on, the controller's gather buffer is read out. While the
        /// rotary buffer is open, the run is watched through the coordinate system instead
        /// (<see cref="PollWhileBufferOpen"/>).
        /// </summary>
        public void Poll()
        {
            if (_state != MotionExecutorState.Running || _stopPhase != StopPhase.None)
            {
                return;
            }

            if (_rotary != null && _rotary.IsOpen && PollWhileBufferOpen())
            {
                return;
            }

            if (!IsConnected)
            {
                Finish(MotionExecutorState.Stopped, true, "连接已断开，无法继续监控程序，请现场确认");
                return;
            }

            long now = Now;
            double xMm;
            double yMm;
            bool idle;
            if (!TryReadState(out xMm, out yMm, out idle))
            {
                // A run that cannot be watched must not carry on: once blind for a second, stop it.
                if (++_readFailures >= MaxConsecutiveReadFailures)
                {
                    string answer;
                    _service.TrySendCommand(Command("A"), out answer);
                    Finish(MotionExecutorState.Stopped, true, "连续读取轴状态失败，已发送 A 中止，请现场确认");
                }
                return;
            }
            _readFailures = 0;
            _lastXMm = xMm;
            _lastYMm = yMm;

            long elapsedMs = now - _startMs - _pausedTotalMs;
            _lastIndex = _tracker.Advance(xMm, yMm, elapsedMs);
            RaiseProgress();

            IReadOnlyList<TrajectorySample> samples = _plan.SimulatedTrajectory;
            TrajectorySample end = samples[samples.Count - 1];
            bool atEnd = DistanceSquared(xMm, yMm, end.XMm, end.YMm) <= EndToleranceMm * EndToleranceMm;
            if (atEnd && idle && elapsedMs >= end.TimeMs)
            {
                FinishCompleted(xMm, yMm);
                return;
            }

            // The buffer wraps, so it is read out while the run lasts.
            if (_gather != null)
            {
                _gather.Poll(_service);
            }

            if (!idle)
            {
                _idleSinceMs = null;
                return;
            }

            if (!_idleSinceMs.HasValue)
            {
                _idleSinceMs = now;
            }
            else if (now - _idleSinceMs.Value >= _earlyStopAfterMs)
            {
                // The controller finished sooner than the model predicted, or halted on a limit or a run-time error.
                if (atEnd)
                {
                    FinishCompleted(xMm, yMm);
                }
                else
                {
                    Finish(
                        MotionExecutorState.Stopped,
                        true,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "程序在到达终点前停止，轴位于 ({0:0.00}, {1:0.00}) mm，请在 Pewin32 中查看控制器状态",
                            xMm,
                            yMm),
                        true);
                }
            }
        }

        /// <summary>
        /// One poll while the rotary buffer is open. PMAC then keeps position queries as program lines, so
        /// the run is watched through the status of the coordinate system, the lines the buffer still
        /// holds, and, when the axes are gathered, the newest sample. True when the buffer is still open;
        /// false once every line is sent and the buffer is closed, from when the run is watched like any other.
        /// </summary>
        private bool PollWhileBufferOpen()
        {
            if (!IsConnected)
            {
                Finish(MotionExecutorState.Stopped, true, "连接已断开，无法继续监控程序，请现场确认");
                return true;
            }

            PmacCoordinateStatus status;
            if (!_rotary.TryReadStatus(out status))
            {
                // Once blind for a second, stop it: the program can neither be fed nor watched.
                if (++_readFailures >= MaxConsecutiveReadFailures)
                {
                    string answer;
                    _service.TrySendCommand(Command("A"), out answer);
                    Finish(MotionExecutorState.Stopped, true, "连续读取控制器状态失败，已发送 A 中止，请现场确认");
                }
                return true;
            }
            _readFailures = 0;

            if (status.RunTimeError && !_runTimeErrorBefore)
            {
                int? errorWord = PmacCoordinateStatus.ReadErrorWord(_service, _coordinateSystem);
                Halt(string.Format(
                    CultureInfo.InvariantCulture,
                    "控制器报出运行时错误（错误字 {0}），程序已停止",
                    errorWord.HasValue
                        ? errorWord.Value.ToString("X6", CultureInfo.InvariantCulture)
                        : "读不到"));
                return true;
            }

            string failure = _rotary.Fill(_feeder, true, out _refusedLine);
            if (failure != null)
            {
                Halt(failure);
                return true;
            }

            if (_feeder.AllSent)
            {
                failure = _rotary.Close();
                if (failure != null)
                {
                    Halt(failure);
                    return true;
                }
                SetStatus(RunningStatus(), false);
                return false;
            }
            SetStatus(RunningStatus(), false);

            // The buffer wraps, so it is read out while the run lasts; its newest sample is where the axes are.
            if (_gather != null)
            {
                _gather.Poll(_service);
                double xMm;
                double yMm;
                if (_gather.TryGetLatestPosition(out xMm, out yMm))
                {
                    _lastXMm = xMm;
                    _lastYMm = yMm;
                    _lastIndex = _tracker.Advance(xMm, yMm, Now - _startMs - _pausedTotalMs);
                    RaiseProgress();
                }
            }

            // The program cannot end while its buffer is open, so a standstill anywhere is a stop before the end.
            long now = Now;
            if (!status.InPosition)
            {
                _idleSinceMs = null;
            }
            else if (!_idleSinceMs.HasValue)
            {
                _idleSinceMs = now;
            }
            else if (now - _idleSinceMs.Value >= _earlyStopAfterMs)
            {
                // The controller halted on a limit, or a line was refused for room and the program ran out of lines.
                Halt(string.Format(
                    CultureInfo.InvariantCulture,
                    "流式下发在送入第 {0} 行后轴不再运动（共 {1} 行）{2}，请在 Pewin32 中查看控制器状态",
                    _feeder.SentCount,
                    _feeder.LineCount,
                    _refusedLine != 0
                        ? string.Format(CultureInfo.InvariantCulture, "：控制器对第 {0} 行回 ERR006，缓冲区放不下", _refusedLine)
                        : string.Empty));
            }
            return true;
        }

        /// <summary>
        /// Ends a streamed run that cannot go on while its buffer is open. The buffer is closed, and from
        /// then the program is stopped as by Stop, with the reason; with the buffer still open the axes
        /// cannot be watched, so the program is aborted at once.
        /// </summary>
        private void Halt(string reason)
        {
            _haltReason = reason;
            string left = _rotary.Close();
            if (left != null)
            {
                string answer;
                _service.TrySendCommand(Command("A"), out answer);
                Finish(MotionExecutorState.Stopped, true, reason + "；" + left);
                return;
            }

            BeginStop();
            while (!PollStop(Now))
            {
                Thread.Sleep(StopPollSleepMs);
            }
        }

        /// <summary>Feed-holds the running program until Resume.</summary>
        public void Pause()
        {
            if (_state != MotionExecutorState.Running || _stopPhase != StopPhase.None)
            {
                return;
            }

            string answer;
            if (!_service.TrySendCommand(Command("H"), out answer))
            {
                SetStatus("暂停失败：" + PmacCommandError.Describe(answer), true);
                return;
            }

            _pauseStartedMs = Now;
            _state = MotionExecutorState.Paused;
            SetStatus(string.Format(CultureInfo.InvariantCulture, "{0} 已暂停", ProgramName()), false);
        }

        public void Resume()
        {
            if (_state != MotionExecutorState.Paused)
            {
                return;
            }

            string answer;
            if (!_service.TrySendCommand(Command("R"), out answer))
            {
                SetStatus("继续失败：" + PmacCommandError.Describe(answer), true);
                return;
            }

            _pausedTotalMs += Now - _pauseStartedMs;
            _idleSinceMs = null;
            _state = MotionExecutorState.Running;
            SetStatus(RunningStatus(), false);
        }

        /// <summary>Sends the first stop command and returns; PollStop settles the stop.</summary>
        internal void BeginStop()
        {
            if (!IsActive)
            {
                return;
            }

            _stopStartedMs = Now;
            _stopEscalated = false;
            // A quick stop (\) decelerates along the programmed path. A held program is not moving, so it is aborted (A) at once.
            EnterStopPhase(_state == MotionExecutorState.Paused ? StopPhase.Abort : StopPhase.QuickStop);

            // With the rotary buffer open PMAC answers no position, so it is closed for the stop to be watched. The
            // program runs on to the RETURN that CLOSE appends; a CLOSE that goes unanswered leaves the stop unconfirmed.
            if (_rotary != null && _rotary.IsOpen)
            {
                _rotary.Close();
            }
        }

        /// <summary>Stops the program and returns once the axes are confirmed still, or their stop could not be confirmed.</summary>
        public void Stop()
        {
            if (!IsActive)
            {
                return;
            }

            BeginStop();
            while (!PollStop(Now))
            {
                Thread.Sleep(StopPollSleepMs);
            }
        }

        /// <summary>Checks once whether the axes have stopped; returns true once the stop is resolved.</summary>
        internal bool PollStop(long nowMs)
        {
            if (_stopPhase == StopPhase.None)
            {
                return true;
            }
            if (!IsConnected)
            {
                Finish(MotionExecutorState.Stopped, true, "连接已断开，无法确认轴已停止，请现场确认");
                return true;
            }

            double xMm;
            double yMm;
            bool idle;
            bool read = TryReadState(out xMm, out yMm, out idle);
            long sinceStopMs = nowMs - _stopStartedMs;

            if (read && idle)
            {
                if (_stopPhase == StopPhase.QuickStop)
                {
                    // A quick-stopped program can be resumed, so it is still live in its coordinate system. The User
                    // Manual has the host abort before it opens a program buffer, so end it now that the axes are still.
                    if (!EnterStopPhase(StopPhase.Abort))
                    {
                        Finish(
                            MotionExecutorState.Stopped,
                            true,
                            WithHaltReason(string.Format(
                                CultureInfo.InvariantCulture,
                                "轴已停止于 ({0:0.00}, {1:0.00}) mm，但结束程序的命令未被接受：{2}",
                                xMm,
                                yMm,
                                PmacCommandError.Describe(_stopReply))),
                            true);
                        return true;
                    }
                }

                Finish(
                    MotionExecutorState.Stopped,
                    _haltReason != null,
                    WithHaltReason(string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} 已{1}，轴位于 ({2:0.00}, {3:0.00}) mm",
                        ProgramName(),
                        _stopEscalated ? "中止" : "停止",
                        xMm,
                        yMm)),
                    true);
                return true;
            }

            if (_stopPhase == StopPhase.QuickStop && sinceStopMs >= QuickStopGraceMs)
            {
                // The quick stop did not settle in time; an abort stops each motor at its Ixx15 deceleration.
                _stopEscalated = true;
                EnterStopPhase(StopPhase.Abort);
            }

            if (sinceStopMs >= QuickStopGraceMs + AbortConfirmMs)
            {
                Finish(
                    MotionExecutorState.Stopped,
                    true,
                    WithHaltReason(read
                        ? "未能确认轴已停止：已发送 A 中止，请现场确认"
                        : "读取不到轴状态：已发送 A 中止，请现场确认"));
                return true;
            }
            return false;
        }

        private bool EnterStopPhase(StopPhase phase)
        {
            _stopPhase = phase;
            return _service.TrySendCommand(Command(phase == StopPhase.Abort ? "A" : "\\"), out _stopReply);
        }

        private string CheckReadyToStart(out double xMm, out double yMm)
        {
            xMm = 0.0;
            yMm = 0.0;
            if (_plan == null)
            {
                return "尚未下载校验程序";
            }
            if (!IsConnected)
            {
                return "未连接控制器";
            }
            if (_plan.SimulatedTrajectory.Count == 0)
            {
                return "当前规划没有可跟踪的轨迹";
            }

            bool isHomed;
            if (!PmacStageTelemetry.TryReadHomed(_service, out isHomed))
            {
                return "读取回零状态失败，请检查连接";
            }
            if (!isHomed)
            {
                return "尚未回零，不能运行";
            }

            bool xMoving;
            bool yMoving;
            bool xInPosition;
            bool yInPosition;
            if (!PmacStageTelemetry.TryReadPosition(_service, out xMm, out yMm)
                || !PmacStageTelemetry.TryReadMotionFlags(_service, out xMoving, out yMoving, out xInPosition, out yInPosition))
            {
                return "读取轴位置或运动状态失败，请检查连接";
            }
            if (!IsIdle(xMoving, yMoving, xInPosition, yInPosition))
            {
                return "轴未处于静止状态（可能在点动或回零中），请先停止";
            }

            // The program is absolute and its first block was validated from the plan's start point, so the axes must be there.
            GeoPoint start = (_plan.Options ?? new PathPlanningOptions()).StartPositionMm;
            if (DistanceSquared(xMm, yMm, start.X, start.Y) > StartToleranceMm * StartToleranceMm)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "轴位于 ({0:0.00}, {1:0.00}) mm，不在规划起点 ({2:0.##}, {3:0.##}) mm，请先「回到零点」",
                    xMm,
                    yMm,
                    start.X,
                    start.Y);
            }

            StageBounds limits = PmacStageTelemetry.ReadSoftLimits(_service);
            if (!limits.FromController)
            {
                return "读取控制器软限位失败，不能运行";
            }
            if (Math.Abs(limits.XMinMm - _plan.ActiveBounds.XMinMm) > SoftLimitToleranceMm
                || Math.Abs(limits.XMaxMm - _plan.ActiveBounds.XMaxMm) > SoftLimitToleranceMm
                || Math.Abs(limits.YMinMm - _plan.ActiveBounds.YMinMm) > SoftLimitToleranceMm
                || Math.Abs(limits.YMaxMm - _plan.ActiveBounds.YMaxMm) > SoftLimitToleranceMm)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "控制器软限位已变为 X[{0:0.#}, {1:0.#}] Y[{2:0.#}, {3:0.#}] mm，与规划时不同，请重新规划",
                    limits.XMinMm,
                    limits.XMaxMm,
                    limits.YMinMm,
                    limits.YMaxMm);
            }
            return null;
        }

        /// <summary>
        /// Puts I190/I290 to 1, so the RAPID moves of the program take the speed of I116/I216 that its header
        /// wrote instead of the jog speed, and remembers what to write back. Returns null, or why the program
        /// must not run.
        /// </summary>
        private string SelectProgramRapidSpeed()
        {
            if (!_usesRapidMoves)
            {
                return null;
            }

            double motor1;
            double motor2;
            if (!PmacStageTelemetry.TryReadRapidSpeedSelect(_service, out motor1, out motor2))
            {
                return "读取 I190/I290 失败，不能运行";
            }

            double[] before = { motor1, motor2 };
            for (int motor = 1; motor <= RapidMotorCount; motor++)
            {
                if (before[motor - 1] == ProgramRapidSpeedSelect)
                {
                    continue;
                }

                string answer;
                if (!_service.TrySendCommand(RapidSpeedSelectCommand(motor, ProgramRapidSpeedSelect), out answer))
                {
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "写入 I{0}90=1 失败，不能运行：{1}",
                        motor,
                        PmacCommandError.Describe(answer));
                }
                _rapidSpeedSelectBefore = before;
            }

            if (!ReadsRapidSpeedSelect(ProgramRapidSpeedSelect, ProgramRapidSpeedSelect))
            {
                return "写入 I190/I290=1 后读回不是 1/1，不能运行";
            }
            return null;
        }

        /// <summary>
        /// Writes back the selectors that <see cref="SelectProgramRapidSpeed"/> changed and reads them back.
        /// Returns null, or what the operator has to restore by hand.
        /// </summary>
        private string RestoreRapidSpeedSelect()
        {
            double[] before = _rapidSpeedSelectBefore;
            _rapidSpeedSelectBefore = null;
            if (before == null)
            {
                return null;
            }

            List<string> failures = new List<string>();
            for (int motor = 1; motor <= RapidMotorCount; motor++)
            {
                if (before[motor - 1] == ProgramRapidSpeedSelect)
                {
                    continue;
                }

                string answer;
                if (!_service.TrySendCommand(RapidSpeedSelectCommand(motor, before[motor - 1]), out answer))
                {
                    failures.Add(PmacCommandError.Describe(answer));
                }
            }

            if (failures.Count == 0 && !ReadsRapidSpeedSelect(before[0], before[1]))
            {
                failures.Add("读回值不是运行前的值");
            }
            return failures.Count == 0 ? null : NotRestoredMessage(before, string.Join("；", failures.ToArray()));
        }

        /// <summary>
        /// The run ended without the selectors being written back. <paramref name="why"/> says why they were not.
        /// </summary>
        private string LeaveRapidSpeedSelect(string why = "轴未确认停止，未写入")
        {
            double[] before = _rapidSpeedSelectBefore;
            _rapidSpeedSelectBefore = null;
            return before != null ? NotRestoredMessage(before, why) : null;
        }

        private static string NotRestoredMessage(double[] before, string why)
        {
            StringBuilder commands = new StringBuilder();
            for (int motor = 1; motor <= RapidMotorCount; motor++)
            {
                if (before[motor - 1] != ProgramRapidSpeedSelect)
                {
                    if (commands.Length > 0)
                    {
                        commands.Append(' ');
                    }
                    commands.Append(RapidSpeedSelectCommand(motor, before[motor - 1]));
                }
            }
            return string.Format(
                CultureInfo.InvariantCulture,
                "I190/I290 未还原为运行前的值（{0}），其他程序的空程速度会因此改变，请在 Pewin32 中执行 {1}",
                why,
                commands);
        }

        private bool ReadsRapidSpeedSelect(double motor1, double motor2)
        {
            double read1;
            double read2;
            return PmacStageTelemetry.TryReadRapidSpeedSelect(_service, out read1, out read2)
                && read1 == motor1
                && read2 == motor2;
        }

        private static string RapidSpeedSelectCommand(int motor, double value)
        {
            return string.Format(CultureInfo.InvariantCulture, "I{0}90={1:0.########}", motor, value);
        }

        private bool TryReadState(out double xMm, out double yMm, out bool idle)
        {
            bool xMoving = false;
            bool yMoving = false;
            bool xInPosition = false;
            bool yInPosition = false;
            bool read = PmacStageTelemetry.TryReadPosition(_service, out xMm, out yMm)
                && PmacStageTelemetry.TryReadMotionFlags(_service, out xMoving, out yMoving, out xInPosition, out yInPosition);
            idle = read && IsIdle(xMoving, yMoving, xInPosition, yInPosition);
            return read;
        }

        private void EnterRunning(double xMm, double yMm)
        {
            _tracker = new TrajectoryTracker(_plan.SimulatedTrajectory);
            _startMs = Now;
            _pausedTotalMs = 0;
            _idleSinceMs = null;
            _readFailures = 0;
            _stopPhase = StopPhase.None;
            _stopEscalated = false;
            _haltReason = null;
            _refusedLine = 0;
            _lastIndex = 0;
            _lastXMm = xMm;
            _lastYMm = yMm;
            _earlyStopAfterMs = LongestDwellMs(_plan) + EarlyStopExtraMs;
            _state = MotionExecutorState.Running;
            _runStartedAt = DateTime.Now;
            LastRun = null;
        }

        private void FinishCompleted(double xMm, double yMm)
        {
            Finish(
                MotionExecutorState.Completed,
                false,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} 运行完成，轴位于 ({1:0.00}, {2:0.00}) mm",
                    ProgramName(),
                    xMm,
                    yMm),
                true);
        }

        /// <summary>
        /// Ends the run, writes I190/I290 back, and reads what the controller gathered. The selectors are
        /// written only when <paramref name="axesStill"/> is true, which means the axes were seen at rest;
        /// otherwise the message names what the operator has to restore by hand. After a disconnect the
        /// gathered record is lost as well.
        /// </summary>
        private void Finish(MotionExecutorState finalState, bool isError, string message, bool axesStill = false)
        {
            _state = finalState;
            _stopPhase = StopPhase.None;
            _feeder = null;

            // The rotary program is ended and its buffer closed first: while the buffer is open, PMAC would keep
            // the reads and writes that follow as program lines.
            List<string> left = new List<string>();
            Add(left, EndRotaryProgram());
            bool answers = PortAnswers;
            Add(left, answers && axesStill ? RestoreRapidSpeedSelect() : LeaveRapidSpeedSelect());

            MachineTrajectoryRecord record = null;
            if (_gather != null)
            {
                PmacGatherRun gather = _gather;
                _gather = null;
                string gatherLeft = null;
                if (answers)
                {
                    record = gather.Finish(
                        _service,
                        _plan,
                        _streamed ? 0 : _programNumber,
                        _streamed,
                        _runStartedAt,
                        finalState == MotionExecutorState.Completed,
                        out gatherLeft);
                }
                else
                {
                    gatherLeft = gather.Abandon(_service, false, PortClosedReason);
                }
                Add(left, gatherLeft);
            }
            LastRun = record;

            // PMAC refuses to delete a rotary buffer beside a gather buffer, so this is last.
            Add(left, DeleteRotary());
            if (left.Count > 0)
            {
                isError = true;
                message += "；" + string.Join("；", left.ToArray());
            }
            SetStatus(message, isError);
            RaiseProgress();

            Action<MotionExecutionCompleted> handler = Completed;
            if (handler != null)
            {
                handler(new MotionExecutionCompleted(finalState == MotionExecutorState.Completed, message));
            }
        }

        /// <summary>
        /// Ends the rotary program and closes its buffer. A comes first: PMAC keeps a rotary program
        /// executing after its last line and refuses to delete its buffer while it does (Clipper,
        /// 2026-12-25). After CLOSE the controller answers reads again. Null, or what was not done; nothing
        /// is sent once the link is gone.
        /// </summary>
        private string EndRotaryProgram()
        {
            if (_rotary == null || !_rotary.IsDefined)
            {
                return null;
            }
            if (!IsConnected)
            {
                return null;
            }

            List<string> left = new List<string>();
            Add(left, _rotary.Abort());
            Add(left, _rotary.Close());
            return left.Count == 0 ? null : string.Join("；", left.ToArray());
        }

        /// <summary>
        /// Gives the rotary buffer back. Null, or what is left for the next install to undo: nothing can be
        /// sent once the link is gone or while the buffer is still open.
        /// </summary>
        private string DeleteRotary()
        {
            PmacRotaryBuffer rotary = _rotary;
            _rotary = null;
            if (rotary == null || !rotary.IsDefined)
            {
                return null;
            }
            if (!IsConnected || rotary.IsOpen)
            {
                return "rotary 缓冲区留到下次「下载校验」时删除";
            }
            return rotary.Delete();
        }

        private static void Add(List<string> left, string message)
        {
            if (message != null)
            {
                left.Add(message);
            }
        }

        private void RaiseProgress()
        {
            Action<MotionExecutionProgress> handler = ProgressChanged;
            if (handler == null || _plan == null || _tracker == null)
            {
                return;
            }

            TrajectorySample matched = _plan.SimulatedTrajectory[_lastIndex];
            TrajectorySample current = new TrajectorySample(
                matched.TimeMs,
                _lastXMm,
                _lastYMm,
                matched.VxMmPerSec,
                matched.VyMmPerSec,
                matched.AccelMmPerSec2,
                matched.IsRapid,
                matched.ContourIndex);
            handler(new MotionExecutionProgress(
                current.TimeMs,
                _tracker.TotalTimeMs,
                _lastIndex,
                current,
                _state));
        }

        /// <summary>What is running and, for a streamed program whose buffer is still open, how far it has been sent.</summary>
        private string RunningStatus()
        {
            if (!_streamed)
            {
                return string.Format(CultureInfo.InvariantCulture, "PROG {0} 运行中", _programNumber);
            }
            return _rotary != null && _rotary.IsOpen
                ? string.Format(
                    CultureInfo.InvariantCulture,
                    "流式运行中：已送入 {0}/{1} 行",
                    _feeder.SentCount,
                    _feeder.LineCount)
                : "流式程序运行中";
        }

        private string ProgramName()
        {
            return _streamed ? "流式程序" : "PROG " + _programNumber.ToString(CultureInfo.InvariantCulture);
        }

        private string WithHaltReason(string message)
        {
            return _haltReason != null ? _haltReason + "；" + message : message;
        }

        private string Command(string suffix)
        {
            return "&" + _coordinateSystem.ToString(CultureInfo.InvariantCulture) + suffix;
        }

        private string Command(string suffixFormat, object arg)
        {
            return Command(string.Format(CultureInfo.InvariantCulture, suffixFormat, arg));
        }

        private void SetStatus(string message, bool isError)
        {
            _statusMessage = message;
            _statusIsError = isError;
        }

        private bool IsConnected
        {
            get { return _service != null && _service.IsConnected; }
        }

        private long Now
        {
            get { return _clockMs(); }
        }

        private static bool IsIdle(bool xMoving, bool yMoving, bool xInPosition, bool yInPosition)
        {
            return !xMoving && !yMoving && xInPosition && yInPosition;
        }

        private static double DistanceSquared(double ax, double ay, double bx, double by)
        {
            double dx = ax - bx;
            double dy = ay - by;
            return dx * dx + dy * dy;
        }

        private static bool HasRapidMoves(MotionPlan plan)
        {
            for (int i = 0; i < plan.Blocks.Count; i++)
            {
                if (plan.Blocks[i].Kind == MotionBlockKind.Rapid)
                {
                    return true;
                }
            }
            return false;
        }

        private static long LongestDwellMs(MotionPlan plan)
        {
            double longest = 0.0;
            for (int i = 0; i < plan.Blocks.Count; i++)
            {
                DwellBlock dwell = plan.Blocks[i] as DwellBlock;
                if (dwell != null && dwell.DwellTimeMs > longest)
                {
                    longest = dwell.DwellTimeMs;
                }
            }
            return (long)longest;
        }

        private static long ClockMs()
        {
            return (long)(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency * 1000.0);
        }
    }
}
