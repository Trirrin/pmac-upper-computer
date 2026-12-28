using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class PmacMotionExecutorTests
    {
        private static readonly Regex SelectorWrite = new Regex(@"^I[12]90=", RegexOptions.IgnoreCase);

        // The Clipper's servo interrupt of 0.443 ms (I10 = 3713991): I5049 of them pass between two gathered samples.
        private const double ServoMs = 3713991.0 / 8388608.0;

        private sealed class Rig
        {
            public readonly FakePmacService Service = new FakePmacService();
            public readonly List<MotionExecutionCompleted> Completions = new List<MotionExecutionCompleted>();
            public readonly List<MotionExecutionProgress> Progress = new List<MotionExecutionProgress>();
            public readonly List<GeoShape> Shapes = new List<GeoShape>();

            public FakePmacController Controller;
            public MotionPlan Plan;
            public string ProgramText;
            public long NowMs;

            /// <summary>How far the clock lies ahead of the plan's time, as after a hold.</summary>
            public long ClockOffsetMs;
            public PmacMotionExecutor Executor;

            // Statements of the program body once the program streams: the controller then calculates them
            // as the axes go along the plan, unless the test says it halted.
            private int _bodyLines;
            public bool ControllerHalted { get; set; }

            /// <summary>The position of the axes at every progress report made while the rotary buffer was open.</summary>
            public readonly List<double> ProgressWhileOpen = new List<double>();
            // Manual mode at 1:1 leaves the shapes where their coordinates say.
            public PathPlanningOptions Options { get; } = new PathPlanningOptions
            {
                Mapping = new WorkspaceMappingOptions
                {
                    Mode = WorkspaceMappingMode.Manual,
                    InvertY = false
                }
            };

            public static Rig Create(GeoPoint lineStart, GeoPoint lineEnd, double feedrateMmPerSec = 25.0)
            {
                Rig rig = new Rig();
                FakeStage.SetStage(rig.Service, 0, 0);
                rig.Controller = new FakePmacController(rig.Service);
                rig.Options.FeedrateMmPerSec = feedrateMmPerSec;
                rig.Shapes.Add(new LineShape { Start = lineStart, End = lineEnd });
                rig.Plan = rig.Replan();
                rig.ProgramText = new PmacProgramEmitter().Emit(rig.Plan, rig.Options.Emit).ProgramText;
                rig.Executor = new PmacMotionExecutor(rig.Service, () => rig.NowMs);
                rig.Executor.Completed += rig.Completions.Add;
                rig.Executor.ProgressChanged += rig.Progress.Add;
                return rig;
            }

            public MotionPlan Replan()
            {
                return PathPlanningPipeline.CreateDefault().Plan(Shapes, StageBounds.DefaultSoftLimits, Options);
            }

            /// <summary>
            /// A plan whose program has many lines: a cut along a line, as a PMAC SPLINE1 program of a
            /// point every 20 ms. The line starts at the origin, so there is no RAPID move.
            /// </summary>
            public static Rig CreateSplineRig(double lineMm = 50.0)
            {
                Rig rig = Rig.Create(new GeoPoint(0, 0), new GeoPoint(lineMm, 0));
                rig.Options.StrategyId = "pmac-spline1";
                rig.Plan = rig.Replan();
                rig.ProgramText = new PmacProgramEmitter().Emit(rig.Plan, rig.Options.Emit).ProgramText;
                return rig;
            }

            /// <summary>From now on the program runs from a rotary buffer of these words, every line entered on line.</summary>
            public void StreamThrough(int rotaryWords)
            {
                Executor.RotaryBufferWords = rotaryWords;
                Executor.StreamPrograms = true;
                _bodyLines = PmacProgramText.Parse(ProgramText).Body.Count;
            }

            public double TotalTimeMs
            {
                get { return Plan.SimulatedTrajectory[Plan.SimulatedTrajectory.Count - 1].TimeMs; }
            }

            public string LastCommand
            {
                get { return Service.SentCommands[Service.SentCommands.Count - 1]; }
            }

            /// <summary>I190/I290 as the controller holds them.</summary>
            public string RapidSpeedSelect
            {
                get { return Service.VariableResponses["I190 I290"]; }
            }

            /// <summary>Plan time up to which the controller has been given gathered samples.</summary>
            public double GatheredUntilMs { get; private set; }

            /// <summary>The sampling period the controller was given for the run, in milliseconds.</summary>
            public double SamplePeriodMs
            {
                get { return int.Parse(Controller.GatherSetting("I5049"), CultureInfo.InvariantCulture) * ServoMs; }
            }

            /// <summary>
            /// Puts the axes where the plan has them at planTimeMs (still moving unless the plan is over)
            /// and polls once. The offsets are how far the gathered positions lie from where the plan has the axes.
            /// </summary>
            public void AdvanceTo(double planTimeMs, double offsetXMm = 0.0, double offsetYMm = 0.0)
            {
                TrajectorySample sample = SampleAt(planTimeMs);
                FakeStage.SetPosition(Service, sample.XMm, sample.YMm);
                FakeStage.SetMoving(Service, planTimeMs < TotalTimeMs);
                NowMs = (long)Math.Round(planTimeMs) + ClockOffsetMs;
                Poll(offsetXMm, offsetYMm);
            }

            /// <summary>Polls once; before that the controller has gathered the plan's positions up to the clock's time.</summary>
            public void Poll(double offsetXMm = 0.0, double offsetYMm = 0.0)
            {
                if (Executor.IsActive)
                {
                    double periodMs = SamplePeriodMs;
                    while (GatheredUntilMs + periodMs <= NowMs - ClockOffsetMs)
                    {
                        GatheredUntilMs += periodMs;
                        TrajectorySample sample = SampleAt(GatheredUntilMs);
                        Controller.AddGatheredSample(sample.XMm + offsetXMm, sample.YMm + offsetYMm, sample.XMm, sample.YMm);
                    }

                    // While the buffer is open the controller works through the lines of the program on the plan's schedule.
                    if (_bodyLines > 0 && Controller.IsRotaryOpen && !ControllerHalted)
                    {
                        int due = (int)Math.Min(_bodyLines, Math.Round(_bodyLines * Math.Max(0.0, NowMs - ClockOffsetMs) / TotalTimeMs));
                        Controller.CalculateRotaryLines(1, Math.Max(0, due - Controller.RotaryLinesCalculated(1)));
                    }
                }
                Executor.Poll();
                if (Controller.IsRotaryOpen && Progress.Count > 0)
                {
                    ProgressWhileOpen.Add(Progress[Progress.Count - 1].CurrentSample.XMm);
                }
            }

            public TrajectorySample SampleAt(double planTimeMs)
            {
                IReadOnlyList<TrajectorySample> samples = Plan.SimulatedTrajectory;
                TrajectorySample sample = samples[0];
                for (int i = 1; i < samples.Count && samples[i].TimeMs <= planTimeMs; i++)
                {
                    sample = samples[i];
                }
                return sample;
            }

            public void InstallAndStart()
            {
                Assert.IsTrue(Executor.Install(Plan, ProgramText, null), Executor.StatusMessage);
                Assert.IsNull(Executor.Start(), Executor.StatusMessage);
                GatheredUntilMs = 0;

                // The controller takes its first sample where the axes are when gathering starts.
                TrajectorySample first = SampleAt(0);
                Controller.AddGatheredSample(first.XMm, first.YMm, first.XMm, first.YMm);
            }

            /// <summary>Runs the plan to its end on the model's schedule.</summary>
            public void RunToTheEnd(double offsetXMm = 0.0, double offsetYMm = 0.0)
            {
                for (double t = 100; t < TotalTimeMs; t += 100)
                {
                    AdvanceTo(t, offsetXMm, offsetYMm);
                }
                AdvanceTo(TotalTimeMs + 200, offsetXMm, offsetYMm);
            }
        }

        private static Rig CreateRig()
        {
            Rig rig = Rig.Create(new GeoPoint(10, 0), new GeoPoint(110, 0));
            Assert.AreEqual(MotionBlockKind.Rapid, rig.Plan.Blocks[0].Kind);
            return rig;
        }

        [TestMethod]
        public void Install_BindsTheVerifiedProgramToThatPlanAndText()
        {
            Rig rig = CreateRig();
            bool asked = false;
            Assert.IsFalse(rig.Executor.IsInstalled);

            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, message => asked = true), rig.Executor.StatusMessage);

            Assert.IsFalse(asked, "An empty PROG must be used without asking.");
            Assert.IsTrue(rig.Executor.IsInstalled);
            Assert.AreEqual(MotionExecutorState.Idle, rig.Executor.State);
            Assert.IsFalse(rig.Executor.StatusIsError);
            Assert.IsTrue(rig.Executor.IsInstalledFor(rig.Plan, rig.ProgramText));
            Assert.IsFalse(rig.Executor.IsInstalledFor(rig.Plan, rig.ProgramText + "\r\n"));
            Assert.IsFalse(rig.Executor.IsInstalledFor(rig.Replan(), rig.ProgramText));
        }

        [TestMethod]
        public void Install_ReplacesAnotherProgramOnlyWhenPermitted()
        {
            Rig rig = CreateRig();
            rig.Controller.SetProgram(10, "RAPID", "X 5 Y 5");

            Assert.IsFalse(rig.Executor.Install(rig.Plan, rig.ProgramText, message => false));

            Assert.IsFalse(rig.Executor.IsInstalled);
            StringAssert.Contains(rig.Executor.StatusMessage, "已取消");
            CollectionAssert.AreEqual(new[] { "RAPID", "X 5 Y 5" }, rig.Controller.GetProgram(10));

            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, message => message.Contains("PROG 10")), rig.Executor.StatusMessage);

            Assert.IsTrue(rig.Executor.IsInstalled);
            Assert.IsTrue(rig.Controller.GetProgram(10).Count > 2);
        }

        [TestMethod]
        public void Install_WhileAnotherInstanceOfThisProgramRuns_RefusesBeforeTouchingTheController()
        {
            Rig rig = CreateRig();
            rig.Executor.OtherInstances = delegate { return new[] { 4321, 8765 }; };

            Assert.IsFalse(rig.Executor.Install(rig.Plan, rig.ProgramText, null));

            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "PID 4321, 8765");
            Assert.IsFalse(rig.Executor.IsInstalled);
            Assert.IsEmpty(rig.Service.SentCommands);
        }

        [TestMethod]
        public void Install_WhileRunning_IsRefused()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();

            Assert.IsFalse(rig.Executor.Install(rig.Plan, rig.ProgramText, null));

            Assert.IsTrue(rig.Executor.StatusIsError);
            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);
        }

        [TestMethod]
        public void Start_RefusesWhileAnyPreconditionIsMissing()
        {
            Rig rig = CreateRig();

            AssertStartRefused(rig, "尚未下载校验程序");
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);

            rig.Service.IsConnected = false;
            AssertStartRefused(rig, "未连接控制器");
            rig.Service.IsConnected = true;

            rig.Service.VariableResponses["M145 M245"] = "0 1";
            AssertStartRefused(rig, "尚未回零");

            FakeStage.SetStage(rig.Service, 0, 0);
            FakeStage.SetMoving(rig.Service, true);
            AssertStartRefused(rig, "未处于静止状态");

            FakeStage.SetStage(rig.Service, 0, 0);
            FakeStage.SetPosition(rig.Service, 4.2, 0);
            AssertStartRefused(rig, "回到零点");

            FakeStage.SetStage(rig.Service, 0, 0);
            rig.Service.VariableResponses["I113 I114 I213 I214"] = "250000 -118000 160000 -49000";
            AssertStartRefused(rig, "软限位");

            FakeStage.SetStage(rig.Service, 0, 0);
            rig.Service.VariableResponses.Remove("I190 I290");
            AssertStartRefused(rig, "读取 I190/I290 失败");
        }

        private static void AssertStartRefused(Rig rig, string expected)
        {
            string error = rig.Executor.Start();

            Assert.IsNotNull(error);
            StringAssert.Contains(error, expected);
            Assert.AreEqual(MotionExecutorState.Idle, rig.Executor.State);
            Assert.IsTrue(rig.Executor.StatusIsError);
            Assert.IsFalse(rig.Service.SentCommands.Any(c => c.StartsWith("&1B", StringComparison.Ordinal)));
            Assert.IsEmpty(SelectorWrites(rig), "A start that is refused must leave I190/I290 as they were.");
        }

        private static List<string> SelectorWrites(Rig rig)
        {
            return rig.Service.SentCommands.Where(c => SelectorWrite.IsMatch(c)).ToList();
        }

        private static void AssertSelectorRestored(Rig rig)
        {
            Assert.AreEqual("0 0", rig.RapidSpeedSelect);
            Assert.IsFalse(rig.Executor.StatusMessage.Contains("未还原"), rig.Executor.StatusMessage);
        }

        /// <summary>The run ended without the axes being known still, so the operator is told what to write back.</summary>
        private static void AssertSelectorLeftToTheOperator(Rig rig)
        {
            Assert.AreEqual("1 1", rig.RapidSpeedSelect);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "I190=0 I290=0");
        }

        [TestMethod]
        public void Start_WithoutRapidMoves_NeitherReadsNorWritesTheRapidSpeedSelect()
        {
            Rig rig = Rig.Create(new GeoPoint(0, 0), new GeoPoint(50, 0));
            Assert.IsFalse(rig.Plan.Blocks.Any(b => b.Kind == MotionBlockKind.Rapid));
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            rig.Service.VariableResponses.Remove("I190 I290");

            Assert.IsNull(rig.Executor.Start(), rig.Executor.StatusMessage);

            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);
            Assert.IsFalse(rig.Service.ReadQueries.Contains("I190 I290"), "Without a RAPID move the selectors do not matter.");
        }

        [TestMethod]
        public void Start_ForAPlanWithRapidMoves_SetsI190AndI290ToOne_AndRestoresThemOnceTheRunCompletes()
        {
            Rig rig = CreateRig();
            Assert.AreEqual("0 0", rig.RapidSpeedSelect);
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            Assert.AreEqual("0 0", rig.RapidSpeedSelect, "Installing the program must not touch the selectors.");

            Assert.IsNull(rig.Executor.Start(), rig.Executor.StatusMessage);

            CollectionAssert.AreEqual(new[] { "I190=1", "I290=1" }, SelectorWrites(rig));
            Assert.AreEqual("&1B10R", rig.LastCommand, "The selectors are set before the program starts.");
            Assert.AreEqual("1 1", rig.RapidSpeedSelect);

            rig.AdvanceTo(rig.TotalTimeMs + 200);

            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State);
            CollectionAssert.AreEqual(new[] { "I190=1", "I290=1", "I190=0", "I290=0" }, SelectorWrites(rig));
            AssertSelectorRestored(rig);
        }

        [TestMethod]
        public void Start_WhenTheSelectorsAreAlreadyOne_WritesNothing()
        {
            Rig rig = CreateRig();
            rig.Service.VariableResponses["I190 I290"] = "1 1";
            rig.InstallAndStart();

            rig.AdvanceTo(rig.TotalTimeMs + 200);

            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State);
            Assert.IsEmpty(SelectorWrites(rig));
            Assert.AreEqual("1 1", rig.RapidSpeedSelect);
        }

        [TestMethod]
        public void Finish_WhenTheSelectorsWereNeverChanged_DoesNotReadThemAgain()
        {
            Rig rig = CreateRig();
            rig.Service.VariableResponses["I190 I290"] = "1 1";
            rig.InstallAndStart();
            int reads = rig.Service.ReadQueries.Count(q => q == "I190 I290");
            rig.Service.VariableResponses["I190 I290"] = "ERR003";

            rig.AdvanceTo(rig.TotalTimeMs + 200);

            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State);
            Assert.IsFalse(rig.Executor.StatusIsError, rig.Executor.StatusMessage);
            Assert.AreEqual(reads, rig.Service.ReadQueries.Count(q => q == "I190 I290"));
        }

        [TestMethod]
        public void Start_WhenOneSelectorIsAlreadyOne_ChangesOnlyTheOther_AndRestoresOnlyIt()
        {
            Rig rig = CreateRig();
            rig.Service.VariableResponses["I190 I290"] = "1 0";
            rig.InstallAndStart();
            Assert.AreEqual("1 1", rig.RapidSpeedSelect);

            rig.Executor.BeginStop();
            Assert.IsTrue(rig.Executor.PollStop(rig.NowMs));

            CollectionAssert.AreEqual(new[] { "I290=1", "I290=0" }, SelectorWrites(rig));
            Assert.AreEqual("1 0", rig.RapidSpeedSelect);
            Assert.IsFalse(rig.Executor.StatusMessage.Contains("未还原"), rig.Executor.StatusMessage);
        }

        [TestMethod]
        public void Start_WhenTheControllerRefusesTheFirstSelector_DoesNotRun_AndHasNothingToUndo()
        {
            Rig rig = CreateRig();
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            rig.Service.RejectedCommands.Add("I190=1");

            string error = StartRefusedWithoutRunning(rig, "I190=1");

            CollectionAssert.AreEqual(new[] { "I190=1" }, SelectorWrites(rig));
            Assert.AreEqual("0 0", rig.RapidSpeedSelect);
            Assert.IsFalse(error.Contains("未还原"), error);
        }

        [TestMethod]
        public void Start_WhenTheControllerRefusesTheSecondSelector_WritesTheFirstBackAndDoesNotRun()
        {
            Rig rig = CreateRig();
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            rig.Service.RejectedCommands.Add("I290=1");

            string error = StartRefusedWithoutRunning(rig, "I290=1");

            // I290 never left its old value, but writing that value is harmless and keeps the rule simple.
            CollectionAssert.AreEqual(new[] { "I190=1", "I290=1", "I190=0", "I290=0" }, SelectorWrites(rig));
            Assert.AreEqual("0 0", rig.RapidSpeedSelect);
            Assert.IsFalse(error.Contains("未还原"), error);
        }

        private static string StartRefusedWithoutRunning(Rig rig, string refusedWrite)
        {
            string error = rig.Executor.Start();

            Assert.IsNotNull(error);
            StringAssert.Contains(error, refusedWrite);
            StringAssert.Contains(error, "ERR003");
            Assert.AreEqual(MotionExecutorState.Idle, rig.Executor.State);
            Assert.IsFalse(rig.Service.SentCommands.Contains("&1B10R"));
            return error;
        }

        [TestMethod]
        public void Start_WhenASelectorDoesNotTake_RestoresThemAndDoesNotRun()
        {
            Rig rig = CreateRig();
            rig.Controller.IgnoresRapidSpeedSelectWrites = true;
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);

            string error = rig.Executor.Start();

            Assert.IsNotNull(error);
            StringAssert.Contains(error, "I190/I290");
            Assert.AreEqual(MotionExecutorState.Idle, rig.Executor.State);
            Assert.IsFalse(rig.Service.SentCommands.Contains("&1B10R"));
            CollectionAssert.AreEqual(new[] { "I190=1", "I290=1", "I190=0", "I290=0" }, SelectorWrites(rig));
            Assert.AreEqual("0 0", rig.RapidSpeedSelect);
        }

        [TestMethod]
        public void Start_WhenTheProgramCannotBeStarted_RestoresTheSelectors()
        {
            Rig rig = CreateRig();
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            rig.Service.RejectedCommands.Add("&1B10R");

            string error = rig.Executor.Start();

            Assert.IsNotNull(error);
            StringAssert.Contains(error, "启动程序失败");
            Assert.AreEqual(MotionExecutorState.Idle, rig.Executor.State);
            CollectionAssert.AreEqual(new[] { "I190=1", "I290=1", "I190=0", "I290=0" }, SelectorWrites(rig));
            Assert.AreEqual("0 0", rig.RapidSpeedSelect);
        }

        [TestMethod]
        public void Stop_RestoresTheSelectorsOnceTheAxesAreStill()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            FakeStage.SetMoving(rig.Service, true);

            rig.Executor.BeginStop();
            rig.NowMs += 100;
            Assert.IsFalse(rig.Executor.PollStop(rig.NowMs));
            Assert.AreEqual("1 1", rig.RapidSpeedSelect, "Nothing is written while the axes are still moving.");

            FakeStage.SetMoving(rig.Service, false);
            rig.NowMs += 100;
            Assert.IsTrue(rig.Executor.PollStop(rig.NowMs));

            List<string> commands = rig.Service.SentCommands;
            int abort = commands.IndexOf("&1A");
            Assert.AreEqual("&1\\", commands[abort - 1]);
            // The selectors go back first; what the controller gathered is read after them.
            CollectionAssert.AreEqual(new[] { "I190=0", "I290=0" }, commands.Skip(abort + 1).Take(2).ToList());
            Assert.AreEqual("ENDGATHER", commands[abort + 3]);
            AssertSelectorRestored(rig);
        }

        [TestMethod]
        public void Finish_WhenTheControllerRefusesTheRestore_SaysWhatToRestoreByHand()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.Service.RejectedCommands.Add("I290=0");

            rig.AdvanceTo(rig.TotalTimeMs + 200);

            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State);
            Assert.IsTrue(rig.Completions[0].CompletedNormally);
            Assert.AreEqual("0 1", rig.RapidSpeedSelect, "I190 is written back; I290 is the one the controller refused.");
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "运行完成");
            // Nothing was read back once a write was refused, so the operator is given both commands.
            StringAssert.Contains(rig.Executor.StatusMessage, "I190=0 I290=0");
            StringAssert.Contains(rig.Executor.StatusMessage, "ERR003");
        }

        [TestMethod]
        public void Finish_WhenTheRestoreDoesNotReadBack_SaysWhatToRestoreByHand()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.Controller.IgnoresRapidSpeedSelectWrites = true;

            rig.AdvanceTo(rig.TotalTimeMs + 200);

            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State);
            Assert.AreEqual("1 1", rig.RapidSpeedSelect);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "I190=0 I290=0");
        }

        [TestMethod]
        public void OnConnectionChanged_WhileRunning_EndsTheRunAndSaysTheSelectorsWereNotRestored()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();

            rig.Executor.OnConnectionChanged();

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsFalse(rig.Executor.IsInstalled);
            AssertSelectorLeftToTheOperator(rig);
        }

        [TestMethod]
        public void Start_RunsTheProgramAndPollingFollowsTheAxesToTheEnd()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();

            Assert.AreEqual("&1B10R", rig.LastCommand);
            Assert.IsTrue(rig.Executor.IsActive);

            double lastTimeMs = -1.0;
            double lastXMm = double.NegativeInfinity;
            for (double t = 100; t < rig.TotalTimeMs; t += 100)
            {
                rig.AdvanceTo(t);
                MotionExecutionProgress progress = rig.Progress[rig.Progress.Count - 1];
                Assert.AreEqual(MotionExecutorState.Running, progress.State);
                Assert.IsTrue(progress.CurrentTimeMs >= lastTimeMs, "Progress time must not go backwards.");
                Assert.IsTrue(progress.CurrentSample.XMm >= lastXMm - 1e-9, "The marker must not move backwards along the line.");
                Assert.IsTrue(progress.CurrentTimeMs <= rig.TotalTimeMs + 1e-6);
                lastTimeMs = progress.CurrentTimeMs;
                lastXMm = progress.CurrentSample.XMm;
            }
            Assert.IsEmpty(rig.Completions);

            rig.AdvanceTo(rig.TotalTimeMs + 200);

            Assert.HasCount(1, rig.Completions);
            Assert.IsTrue(rig.Completions[0].CompletedNormally);
            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State);
            Assert.IsFalse(rig.Executor.IsActive);
            Assert.IsFalse(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Completions[0].Message, "运行完成");
        }

        [TestMethod]
        public void Poll_ReportsAnEarlyStopOnceTheAxesStayIdleBeforeTheEnd()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.AdvanceTo(1000);
            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);

            // The controller halts here: the axes report in position long before the plan ends.
            FakeStage.SetMoving(rig.Service, false);
            for (int i = 0; i < 15; i++)
            {
                rig.NowMs += 100;
                rig.Poll();
            }
            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);

            rig.NowMs += 100;
            rig.Poll();

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.HasCount(1, rig.Completions);
            Assert.IsFalse(rig.Completions[0].CompletedNormally);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Completions[0].Message, "到达终点前停止");
            AssertSelectorRestored(rig);
        }

        [TestMethod]
        public void Poll_CompletesWhenTheControllerReachesTheEndSoonerThanTheModel()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            IReadOnlyList<TrajectorySample> samples = rig.Plan.SimulatedTrajectory;
            TrajectorySample end = samples[samples.Count - 1];
            FakeStage.SetPosition(rig.Service, end.XMm, end.YMm);

            for (int i = 0; i < 16; i++)
            {
                rig.NowMs += 100;
                rig.Poll();
            }

            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State);
            Assert.IsTrue(rig.Completions[0].CompletedNormally);
            Assert.IsFalse(rig.Executor.StatusIsError);
            AssertSelectorRestored(rig);
        }

        [TestMethod]
        public void Poll_AbortsTheProgramOnceTheAxesCannotBeRead()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.Service.VariableResponses.Remove("#1P #2P");

            for (int i = 0; i < 9; i++)
            {
                rig.NowMs += 100;
                rig.Poll();
            }
            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);
            Assert.IsFalse(rig.Service.SentCommands.Contains("&1A"));

            rig.NowMs += 100;
            rig.Poll();

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsTrue(rig.Service.SentCommands.Contains("&1A"));
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "连续读取轴状态失败");
            AssertSelectorLeftToTheOperator(rig);
        }

        [TestMethod]
        public void Poll_AfterADisconnect_EndsTheRunAsUnconfirmed()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();

            rig.Service.IsConnected = false;
            rig.Executor.Poll();

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "连接已断开");
            AssertSelectorLeftToTheOperator(rig);
        }

        [TestMethod]
        public void PauseAndResume_FeedHoldsTheProgramAndResumesIt()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.NowMs = 500;

            rig.Executor.Pause();

            Assert.AreEqual(MotionExecutorState.Paused, rig.Executor.State);
            Assert.AreEqual("&1H", rig.LastCommand);
            Assert.IsTrue(rig.Executor.IsActive);

            rig.NowMs += 60000;
            rig.Executor.Poll();
            Assert.AreEqual(MotionExecutorState.Paused, rig.Executor.State);
            Assert.IsEmpty(rig.Completions);

            rig.Executor.Resume();

            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);
            Assert.AreEqual("&1R", rig.LastCommand);
        }

        [TestMethod]
        public void Pause_WhenTheControllerRefuses_KeepsRunningAndReportsWhy()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.Service.RejectedCommands.Add("&1H");

            rig.Executor.Pause();

            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "暂停失败");
            StringAssert.Contains(rig.Executor.StatusMessage, "ERR003");
        }

        [TestMethod]
        public void BeginStop_QuickStopsAlongThePathThenEndsTheProgramOnceTheAxesAreStill()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.NowMs = 800;
            FakeStage.SetMoving(rig.Service, true);

            rig.Executor.BeginStop();

            Assert.AreEqual("&1\\", rig.LastCommand);
            Assert.IsTrue(rig.Executor.IsActive);
            rig.NowMs += 100;
            Assert.IsFalse(rig.Executor.PollStop(rig.NowMs));
            Assert.IsFalse(rig.Service.SentCommands.Contains("&1A"));

            FakeStage.SetMoving(rig.Service, false);
            rig.NowMs += 100;
            Assert.IsTrue(rig.Executor.PollStop(rig.NowMs));

            CollectionAssert.Contains(rig.Service.SentCommands, "&1A");
            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.HasCount(1, rig.Completions);
            Assert.IsFalse(rig.Completions[0].CompletedNormally);
            Assert.IsFalse(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Completions[0].Message, "已停止");
            AssertSelectorRestored(rig);
        }

        [TestMethod]
        public void PollStop_ReportsWhenTheAxesAreStillButTheProgramCannotBeEnded()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.NowMs = 500;
            rig.Executor.BeginStop();
            rig.Service.RejectedCommands.Add("&1A");

            Assert.IsTrue(rig.Executor.PollStop(600));

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "轴已停止于");
            StringAssert.Contains(rig.Executor.StatusMessage, "结束程序的命令未被接受");
            StringAssert.Contains(rig.Executor.StatusMessage, "ERR003");
            AssertSelectorRestored(rig);
        }

        [TestMethod]
        public void BeginStop_EscalatesToAnAbortWhenAQuickStopDoesNotSettle()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            FakeStage.SetMoving(rig.Service, true);
            rig.NowMs = 1000;
            rig.Executor.BeginStop();

            Assert.IsFalse(rig.Executor.PollStop(1600));
            Assert.IsFalse(rig.Service.SentCommands.Contains("&1A"));

            Assert.IsFalse(rig.Executor.PollStop(1700));
            Assert.IsTrue(rig.Service.SentCommands.Contains("&1A"));

            FakeStage.SetMoving(rig.Service, false);
            Assert.IsTrue(rig.Executor.PollStop(1800));

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            StringAssert.Contains(rig.Completions[0].Message, "已中止");
            AssertSelectorRestored(rig);
        }

        [TestMethod]
        public void PollStop_ReportsAnUnconfirmedStopWhenTheAxesNeverSettle()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            FakeStage.SetMoving(rig.Service, true);
            rig.NowMs = 0;
            rig.Executor.BeginStop();

            Assert.IsFalse(rig.Executor.PollStop(2199));
            Assert.IsTrue(rig.Executor.PollStop(2200));

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "未能确认轴已停止");
            AssertSelectorLeftToTheOperator(rig);
        }

        [TestMethod]
        public void BeginStop_WhilePaused_AbortsTheHeldProgram()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.NowMs = 300;
            rig.Executor.Pause();

            rig.Executor.BeginStop();

            CollectionAssert.Contains(rig.Service.SentCommands, "&1A");
            Assert.IsFalse(rig.Service.SentCommands.Contains("&1\\"));
            rig.NowMs += 50;
            Assert.IsTrue(rig.Executor.PollStop(rig.NowMs));

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsFalse(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Completions[0].Message, "已停止");
            AssertSelectorRestored(rig);
        }

        [TestMethod]
        public void Stop_ReturnsOnceTheAxesAreStillAndIsHarmlessWhenNotRunning()
        {
            Rig rig = CreateRig();

            rig.Executor.Stop();

            Assert.AreEqual(MotionExecutorState.Idle, rig.Executor.State);
            Assert.IsEmpty(rig.Service.SentCommands);

            rig.InstallAndStart();
            rig.Executor.Stop();

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            StringAssert.Contains(rig.Executor.StatusMessage, "已停止");
            AssertSelectorRestored(rig);
        }

        [TestMethod]
        public void Install_DeletesAGatherBufferThatWasLeftBehind()
        {
            Rig rig = CreateRig();

            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);

            List<string> commands = rig.Service.SentCommands;
            Assert.AreEqual("ENDGATHER", commands[0]);
            Assert.AreEqual("DELETE GATHER", commands[1]);
        }

        [TestMethod]
        public void Start_GathersThePositionsOfBothAxesBeforeTheProgramRuns()
        {
            Rig rig = CreateRig();

            rig.InstallAndStart();

            Assert.AreEqual("1", rig.Controller.GatherSetting("I5000"), "The buffer wraps.");
            Assert.AreEqual("$80008B", rig.Controller.GatherSetting("I5001"));
            Assert.AreEqual("$80010B", rig.Controller.GatherSetting("I5002"));
            Assert.AreEqual("$800088", rig.Controller.GatherSetting("I5003"));
            Assert.AreEqual("$800108", rig.Controller.GatherSetting("I5004"));
            Assert.AreEqual("$800000", rig.Controller.GatherSetting("I5005"), "The servo counter, which times the samples.");
            Assert.AreEqual("$1F", rig.Controller.GatherSetting("I5050"));
            Assert.IsTrue(rig.Controller.IsGathering);
            Assert.AreEqual(6329 - 64, rig.Controller.GatherBufferWords, "The buffer takes what the controller has free.");
            Assert.IsNull(rig.Executor.LastRun);
            List<string> commands = rig.Service.SentCommands;
            int written = commands.IndexOf("I5001=$80008B");
            int gather = commands.IndexOf("GATHER");
            Assert.IsLessThan(gather, written);
            Assert.IsLessThan(commands.IndexOf("&1B10R"), gather);
        }

        [TestMethod]
        public void Start_WithGatheringSwitchedOff_RunsWithoutTouchingTheGatherSettings_AndLeavesNoRecord()
        {
            Rig rig = CreateRig();
            rig.Executor.GatherEnabled = false;

            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            rig.Service.SentCommands.Clear();
            rig.NowMs = 0;
            Assert.IsNull(rig.Executor.Start(), rig.Executor.StatusMessage);
            rig.RunToTheEnd();

            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State);
            Assert.IsFalse(rig.Service.SentCommands.Any(c => c.Contains("GATHER") || c.StartsWith("I50", StringComparison.Ordinal)));
            Assert.IsNull(rig.Executor.LastRun);
            Assert.IsFalse(rig.Executor.StatusIsError, rig.Executor.StatusMessage);
            Assert.IsFalse(rig.Controller.IsGathering);
            Assert.AreEqual(0, rig.Controller.GatherBufferWords);
            Assert.AreEqual("$8000A5", rig.Controller.GatherSetting("I5001"));
            Assert.AreEqual("10", rig.Controller.GatherSetting("I5049"));
        }

        // A line that takes 50 s at 5 mm/s, with 400 free words of buffer memory: the buffer holds 58
        // samples, so its pointer goes round about every 0.6 s at the sampling period.
        private static Rig CreateLongRig()
        {
            Rig rig = Rig.Create(new GeoPoint(0, 0), new GeoPoint(250, 0), 5.0);
            rig.Controller.FreeWords = 400;
            return rig;
        }

        [TestMethod]
        public void Poll_WhenTheRunOutlastsTheBuffer_TheRecordCoversTheWholeRunWithoutABreak()
        {
            Rig rig = CreateLongRig();
            rig.InstallAndStart();
            double periodMs = rig.SamplePeriodMs;

            rig.RunToTheEnd();

            MachineTrajectoryRecord record = rig.Executor.LastRun;
            Assert.IsNotNull(record, rig.Executor.StatusMessage);
            Assert.IsFalse(rig.Executor.StatusIsError, rig.Executor.StatusMessage);
            Assert.IsTrue(record.CompletedNormally);
            Assert.IsFalse(record.IsTruncated);
            int gathered = 1 + (int)Math.Floor((rig.TotalTimeMs + 200) / periodMs);
            Assert.HasCount(gathered, record.Samples);
            for (int i = 1; i < record.Samples.Count; i++)
            {
                Assert.IsGreaterThanOrEqualTo(record.Samples[i - 1].XMm, record.Samples[i].XMm);
                Assert.AreEqual(record.Samples[i - 1].TimeMs + periodMs, record.Samples[i].TimeMs, 1e-9, "No break where the pointer went round.");
            }
            Assert.AreEqual(0, record.LostSamples);
            Assert.AreEqual(250.0, record.Samples[record.Samples.Count - 1].XMm, 1e-9);
            Assert.IsFalse(rig.Controller.IsGathering);
            Assert.AreEqual(0, rig.Controller.GatherBufferWords);
            Assert.AreEqual("$8000A5", rig.Controller.GatherSetting("I5001"));
            Assert.AreEqual("10", rig.Controller.GatherSetting("I5049"));
        }

        [TestMethod]
        public void Poll_AfterAHoldLongerThanTheBufferCovers_ResumesWithTheNewestSamples_AndTheRecordCountsTheMissingOnes()
        {
            Rig rig = CreateLongRig();
            rig.InstallAndStart();
            rig.AdvanceTo(1000);

            // Nothing is read while the program is held, so the buffer goes round with resting positions.
            rig.Executor.Pause();
            rig.ClockOffsetMs = 10000;
            TrajectorySample held = rig.SampleAt(1000);
            for (int i = 0; i < 100; i++)
            {
                rig.Controller.AddGatheredSample(held.XMm, held.YMm, held.XMm, held.YMm);
            }

            rig.Executor.Resume();
            for (double t = 1100; t < rig.TotalTimeMs; t += 100)
            {
                rig.AdvanceTo(t);
            }
            rig.AdvanceTo(rig.TotalTimeMs + 200);

            MachineTrajectoryRecord record = rig.Executor.LastRun;
            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State);
            Assert.IsNotNull(record, rig.Executor.StatusMessage);
            Assert.IsFalse(rig.Executor.StatusIsError, rig.Executor.StatusMessage);
            Assert.IsTrue(record.CompletedNormally);
            Assert.IsFalse(record.IsTruncated);
            Assert.AreEqual(58, record.LostSamples, "Of the 100 samples taken while the program was held, the pointer wrote over 58 before they were read.");
            Assert.AreEqual(250.0, record.Samples[record.Samples.Count - 1].XMm, 1e-9);
            Assert.IsFalse(rig.Controller.IsGathering);
            Assert.AreEqual("$8000A5", rig.Controller.GatherSetting("I5001"));
        }

        [TestMethod]
        public void Poll_WhenAPageDoesNotComeBackWholeOnce_AsksForItAgain_AndTheRecordReachesTheEndOfTheRun()
        {
            Rig rig = CreateLongRig();
            int damaged = 1;
            rig.Controller.GatherPageTransform = page => damaged-- > 0 ? page.Substring(0, page.Length / 2) : page;
            rig.InstallAndStart();
            double periodMs = rig.SamplePeriodMs;

            rig.RunToTheEnd();

            MachineTrajectoryRecord record = rig.Executor.LastRun;
            Assert.IsNotNull(record, rig.Executor.StatusMessage);
            Assert.IsFalse(rig.Executor.StatusIsError, rig.Executor.StatusMessage);
            Assert.IsFalse(record.IsTruncated);
            Assert.AreEqual(0, record.LostSamples);
            Assert.HasCount(1 + (int)Math.Floor((rig.TotalTimeMs + 200) / periodMs), record.Samples);
            Assert.AreEqual(250.0, record.Samples[record.Samples.Count - 1].XMm, 1e-9);
        }

        [TestMethod]
        public void Finish_KeepsWhatTheControllerGathered_AndLeavesTheControllerAsItWasFound()
        {
            Rig rig = Rig.Create(new GeoPoint(0, 0), new GeoPoint(50, 0));
            rig.InstallAndStart();
            double periodMs = rig.SamplePeriodMs;

            // The axes ran 0.05 mm beside the line they were commanded along.
            rig.RunToTheEnd(0, 0.05);
            int gathered = 1 + (int)Math.Floor((rig.TotalTimeMs + 200) / periodMs);

            MachineTrajectoryRecord record = rig.Executor.LastRun;
            Assert.IsNotNull(record, rig.Executor.StatusMessage);
            Assert.IsFalse(rig.Executor.StatusIsError, rig.Executor.StatusMessage);
            Assert.IsTrue(record.CompletedNormally);
            Assert.AreSame(rig.Plan, record.Plan);
            Assert.AreEqual(10, record.ProgramNumber);
            Assert.AreEqual(periodMs, record.SamplePeriodMs, 1e-12, "The sampling period, read before the settings were put back.");
            Assert.IsFalse(record.IsTruncated);
            Assert.IsTrue(
                record.Samples.Count == gathered || record.Samples.Count == gathered - 1,
                string.Format(CultureInfo.InvariantCulture, "{0} samples, one every {1:0.####} ms", record.Samples.Count, record.SamplePeriodMs));
            Assert.AreEqual(0.0, record.Samples[0].XMm, 1e-9, "The first sample is taken where the axes are when gathering starts.");
            Assert.AreEqual(0.0, record.Samples[0].YMm, 1e-9);
            for (int i = 1; i < record.Samples.Count; i++)
            {
                MachineTrajectorySample sample = record.Samples[i];
                Assert.AreEqual(i * periodMs, sample.TimeMs, 1e-9, "By the servo counter, from where it was before GATHER.");
                Assert.AreEqual(0.05, sample.YMm, 1e-9, string.Format(CultureInfo.InvariantCulture, "Sample {0}: the position the axes reached.", i));
                Assert.IsFalse(sample.IsRapid, "The plan starts at the origin and has no RAPID move.");
            }
            Assert.AreEqual(0, record.LostSamples);

            Assert.IsFalse(rig.Controller.IsGathering);
            Assert.AreEqual(0, rig.Controller.GatherBufferWords);
            Assert.AreEqual(6329, rig.Controller.FreeWords);
            Assert.AreEqual("$8000A5", rig.Controller.GatherSetting("I5001"));
            Assert.AreEqual("$80008B", rig.Controller.GatherSetting("I5002"));
            Assert.AreEqual("$800125", rig.Controller.GatherSetting("I5003"));
            Assert.AreEqual("$80010B", rig.Controller.GatherSetting("I5004"));
            Assert.AreEqual("$0", rig.Controller.GatherSetting("I5005"));
            Assert.AreEqual("10", rig.Controller.GatherSetting("I5049"));
            Assert.AreEqual("$F", rig.Controller.GatherSetting("I5050"));
            List<string> commands = rig.Service.SentCommands;
            string firstPage = commands.First(c => c.StartsWith("RHL:", StringComparison.Ordinal));
            Assert.IsTrue(firstPage.StartsWith("RHL:$00EF03,", StringComparison.Ordinal), firstPage + ": the buffer is read from its start, straight from memory.");
            Assert.IsLessThan(commands.IndexOf(firstPage), commands.IndexOf("&1B10R"));
        }

        [TestMethod]
        public void Finish_TellsAPositionOnARapidMoveFromOneOnTheDrawing()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.RunToTheEnd();

            MachineTrajectoryRecord record = rig.Executor.LastRun;
            Assert.IsNotNull(record, rig.Executor.StatusMessage);
            Assert.IsTrue(record.Samples[0].IsRapid, "The first move takes the axes from the origin to the line.");
            Assert.IsFalse(record.Samples[record.Samples.Count - 1].IsRapid, "The last sample rests at the end of the line.");
            Assert.IsTrue(record.Samples.Any(s => s.IsRapid));
            Assert.IsTrue(record.Samples.Any(s => !s.IsRapid));
            MachineTrajectoryReport report = MachineTrajectoryComparison.Compare(rig.Plan, record);
            Assert.AreEqual(0.0, report.Overall.MaxErrorMm, 1e-6, "The axes followed the plan exactly.");
        }

        [TestMethod]
        public void Finish_WhenTheProgramIsHeldLongerThanTheBufferCovers_KeepsWhatWasReadAndTheNewestSamples_AndCountsTheRestAsLost()
        {
            Rig rig = Rig.Create(new GeoPoint(0, 0), new GeoPoint(50, 0));
            rig.InstallAndStart();
            rig.AdvanceTo(1000);

            // Gathering runs on while the program is held and nothing is read, so the pointer goes round.
            rig.Executor.Pause();
            rig.NowMs += 20000;
            rig.Poll();
            int gathered = 1 + (int)Math.Floor(21000 / rig.SamplePeriodMs);
            int newest = (rig.Controller.GatherPosition - 285 + 6220) % 6220 / 5;
            FakeStage.SetMoving(rig.Service, false);
            rig.Executor.Stop();

            MachineTrajectoryRecord record = rig.Executor.LastRun;
            Assert.IsNotNull(record, rig.Executor.StatusMessage);
            Assert.IsFalse(record.CompletedNormally);
            Assert.IsFalse(record.IsTruncated);
            Assert.HasCount(57 + newest, record.Samples, "Three pages were read before the hold; after it what lies at the pointer.");
            Assert.AreEqual(gathered - 57 - newest, record.LostSamples);
            Assert.AreEqual(0, rig.Controller.GatherBufferWords);
        }

        [TestMethod]
        public void Finish_WhenAPageOfTheBufferDoesNotComeBackWhole_ReportsItInRed_AndStillCleansUp()
        {
            Rig rig = CreateRig();
            rig.Controller.GatherPageTransform = page => page.Substring(0, page.Length / 2);
            rig.InstallAndStart();

            rig.RunToTheEnd();

            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State);
            Assert.IsNull(rig.Executor.LastRun);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "运行完成");
            StringAssert.Contains(rig.Executor.StatusMessage, "实机轨迹没有读到");
            StringAssert.Contains(rig.Executor.StatusMessage, "应答不完整");
            Assert.AreEqual(0, rig.Controller.GatherBufferWords);
            Assert.AreEqual("$8000A5", rig.Controller.GatherSetting("I5001"));
            Assert.AreEqual("0 0", rig.RapidSpeedSelect, "The selectors are written back before the buffer is read.");
        }

        [TestMethod]
        public void Start_WhenTheGatherBufferCannotBeDefined_LeavesTheControllerAsItWasFound_AndDoesNotRun()
        {
            Rig rig = CreateRig();
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            rig.Service.RejectedCommands.Add("DEFINE GATHER " + (6329 - 64).ToString(CultureInfo.InvariantCulture));

            string error = StartRefusedWithoutRunning(rig, "DEFINE GATHER");

            Assert.IsFalse(rig.Controller.IsGathering);
            Assert.AreEqual(0, rig.Controller.GatherBufferWords);
            Assert.AreEqual("$8000A5", rig.Controller.GatherSetting("I5001"));
            Assert.AreEqual("10", rig.Controller.GatherSetting("I5049"));
            AssertSelectorRestored(rig);
        }

        [TestMethod]
        public void Start_WhenTheProgramCannotBeStarted_EndsTheGatheringAndPutsItsSettingsBack()
        {
            Rig rig = CreateRig();
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            rig.Service.RejectedCommands.Add("&1B10R");

            string error = rig.Executor.Start();

            Assert.IsNotNull(error);
            StringAssert.Contains(error, "启动程序失败");
            Assert.IsFalse(error.Contains("未还原"), error);
            Assert.AreEqual(MotionExecutorState.Idle, rig.Executor.State);
            Assert.IsFalse(rig.Controller.IsGathering);
            Assert.AreEqual(0, rig.Controller.GatherBufferWords);
            Assert.AreEqual("$8000A5", rig.Controller.GatherSetting("I5001"));
            Assert.AreEqual("10", rig.Controller.GatherSetting("I5049"));
            AssertSelectorRestored(rig);
        }

        [TestMethod]
        public void Finish_AfterADisconnect_HasNoRecord_AndSaysTheGatherSettingsWereNotPutBack()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();

            rig.Service.IsConnected = false;
            rig.Executor.Poll();

            Assert.IsNull(rig.Executor.LastRun);
            StringAssert.Contains(rig.Executor.StatusMessage, "采集设置未还原");
            Assert.IsTrue(rig.Controller.IsGathering, "Nothing more is sent once the link is gone.");
        }

        [TestMethod]
        public void OnConnectionChanged_ForgetsTheVerifiedProgram()
        {
            Rig rig = CreateRig();
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);

            rig.Executor.OnConnectionChanged();

            Assert.IsFalse(rig.Executor.IsInstalled);
            Assert.IsFalse(rig.Executor.IsInstalledFor(rig.Plan, rig.ProgramText));
        }

        // A streamed run: the program is entered into the rotary program buffer and runs from there.

        /// <summary>The controller as a streamed run should leave it: no rotary buffer, no gather buffer, the gather settings as they were.</summary>
        private static void AssertNothingLeftInABuffer(Rig rig)
        {
            Assert.AreEqual(0, rig.Controller.RotaryWords(1), "The words of the rotary buffer are given back.");
            Assert.IsFalse(rig.Controller.IsRotaryOpen);
            Assert.IsFalse(PmacRotaryBuffer.IsOpenOnPort);
            Assert.IsFalse(rig.Controller.IsGathering);
            Assert.AreEqual(0, rig.Controller.GatherBufferWords);
            Assert.AreEqual("$8000A5", rig.Controller.GatherSetting("I5001"));
            Assert.AreEqual("10", rig.Controller.GatherSetting("I5049"));
        }

        [TestMethod]
        public void Install_WhenTheProgCannotHoldTheProgram_StreamsItInstead()
        {
            Rig rig = CreateRig();
            rig.Controller.FreeWords = 20;

            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);

            Assert.IsTrue(rig.Executor.IsStreamed);
            Assert.IsTrue(rig.Executor.IsInstalledFor(rig.Plan, rig.ProgramText));
            Assert.IsNull(rig.Controller.GetProgram(10), "Nothing was written into the PROG.");
            Assert.IsFalse(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "PROG 装不下");
            StringAssert.Contains(rig.Executor.StatusMessage, "改为流式下发");
            StringAssert.Contains(rig.Executor.StatusMessage, "1500 字");

            // The setup header went on line, as into a PROG; the body waits for the run.
            ProgramStructure structure = PmacProgramText.Parse(rig.ProgramText);
            List<string> commands = rig.Service.SentCommands;
            CollectionAssert.AreEqual(
                structure.Statements.Take(structure.OpenIndex).Select(s => s.Text).ToArray(),
                commands.Skip(commands.IndexOf("SIZE") + 1).ToArray());
            Assert.AreEqual(0, rig.Controller.RotaryWords(1), "Nothing is reserved before the run.");
        }

        [TestMethod]
        public void Install_WithStreamingForced_SendsTheHeaderOnLine_AndWritesNoProg()
        {
            Rig rig = CreateRig();
            rig.Executor.StreamPrograms = true;

            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);

            Assert.IsTrue(rig.Executor.IsStreamed);
            Assert.IsNull(rig.Controller.GetProgram(10));
            Assert.IsFalse(
                rig.Service.SentCommands.Any(c => c.StartsWith("LIST PROG", StringComparison.Ordinal)),
                "A streamed program is not read back from a PROG: it is proven in the rotary buffer before it runs.");
            StringAssert.Contains(rig.Executor.StatusMessage, "已准备流式下发");
            Assert.IsFalse(rig.Executor.StatusIsError);
        }

        [TestMethod]
        public void Install_WithStreamingForced_ForAProgramThatCannotBeCounted_ReportsWhyItCannotStream()
        {
            Rig rig = CreateRig();
            rig.Executor.StreamPrograms = true;
            string text = rig.ProgramText.Replace("X 110 Y 0", "X(P884+0.5) Y 0");
            Assert.AreNotEqual(rig.ProgramText, text);

            Assert.IsFalse(rig.Executor.Install(rig.Plan, text, null));

            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "无法估计");
            Assert.IsFalse(rig.Executor.IsInstalled);
        }

        [TestMethod]
        public void Start_ForAStreamedProgram_TakesTheBufferBeforeTheGather_PreloadsAndProvesIt_AndThenRuns()
        {
            Rig rig = CreateRig();
            rig.Executor.StreamPrograms = true;
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            IReadOnlyList<ProgramStatement> body = PmacProgramText.Parse(rig.ProgramText).Body;
            rig.Service.SentCommands.Clear();

            Assert.IsNull(rig.Executor.Start(), rig.Executor.StatusMessage);

            List<string> commands = rig.Service.SentCommands;
            int define = commands.IndexOf("&1 DEFINE ROT 1500");
            int gather = commands.IndexOf("GATHER");
            Assert.IsLessThan(define, commands.IndexOf("I190=1"), "The axes are checked and the selectors set before anything is reserved.");
            Assert.IsLessThan(commands.IndexOf("DEFINE GATHER 4765"), define, "The rotary buffer takes its words first: PMAC refuses to define one beside a gather buffer.");
            Assert.IsLessThan(commands.IndexOf("&1B0"), gather, "The buffer is opened for entry once the gathering runs.");
            int open = commands.IndexOf("OPEN ROT");
            Assert.AreEqual("&1PR", commands[open + 1], "Nothing is entered before PR is asked.");
            Assert.AreEqual("&1 " + body[0].Text, commands[open + 2]);
            int run = commands.IndexOf("&1R");
            Assert.AreEqual("&1 " + body[body.Count - 1].Text, commands[run - 6], "The whole program fits the buffer and is entered before R.");
            Assert.AreEqual("&1??", commands[run - 5], "What is reported of a run-time error is kept, to tell an old one from a new one.");
            Assert.AreEqual("&1PR", commands[run - 4], "The lines are proven by PR, by the words of the buffer, and by their listing.");
            Assert.AreEqual("RHX:$003141,1", commands[run - 3]);
            Assert.AreEqual("RHY:$003141,1", commands[run - 2]);
            Assert.AreEqual("LIST ROTARY", commands[run - 1]);

            Assert.IsTrue(rig.Controller.IsRotaryOpen);
            Assert.IsTrue(rig.Controller.IsRotaryProgramLive(1));
            Assert.IsTrue(rig.Controller.IsGathering);
            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);
            StringAssert.Contains(rig.Executor.StatusMessage, "流式运行中");

            rig.RunToTheEnd();

            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State, rig.Executor.StatusMessage);
            Assert.IsFalse(rig.Executor.StatusIsError, rig.Executor.StatusMessage);
            StringAssert.Contains(rig.Executor.StatusMessage, "流式程序 运行完成");
            MachineTrajectoryRecord record = rig.Executor.LastRun;
            Assert.IsNotNull(record, rig.Executor.StatusMessage);
            Assert.IsTrue(record.IsStreamed);
            Assert.AreEqual(0, record.ProgramNumber, "PMAC calls the rotary program 0.");
            Assert.IsTrue(record.CompletedNormally);
            Assert.IsFalse(record.IsTruncated);

            // The rotary program is ended before its buffer can be deleted, and the buffer after the gather buffer.
            commands = rig.Service.SentCommands;
            int abort = commands.IndexOf("&1A");
            Assert.IsLessThan(commands.IndexOf("DELETE GATHER"), abort, "The rotary program is ended before its buffer can be deleted, and the buffer after the gather buffer.");
            Assert.AreEqual("&1 DELETE ROT", commands[commands.Count - 1]);
            AssertNothingLeftInABuffer(rig);
            Assert.AreEqual("0 0", rig.RapidSpeedSelect);
        }

        [TestMethod]
        public void Start_WithGatheringSwitchedOff_ForAStreamedProgram_RunsFromTheBufferAlone()
        {
            Rig rig = CreateRig();
            rig.Executor.StreamPrograms = true;
            rig.Executor.GatherEnabled = false;
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            rig.Service.SentCommands.Clear();

            Assert.IsNull(rig.Executor.Start(), rig.Executor.StatusMessage);

            Assert.IsFalse(rig.Service.SentCommands.Any(c => c.Contains("GATHER") || c.StartsWith("I50", StringComparison.Ordinal)));
            rig.RunToTheEnd();

            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State, rig.Executor.StatusMessage);
            Assert.IsFalse(rig.Executor.StatusIsError, rig.Executor.StatusMessage);
            Assert.IsNull(rig.Executor.LastRun);
            AssertNothingLeftInABuffer(rig);
        }

        [TestMethod]
        public void Poll_WhileTheBufferIsOpen_FeedsTheLinesTheControllerHasCalculated_AndAsksNoPosition()
        {
            Rig rig = Rig.CreateSplineRig();
            rig.StreamThrough(100);
            Assert.IsGreaterThan(100, PmacProgramText.Parse(rig.ProgramText).Body.Count, "The program is longer than the 36 words the buffer leaves for lines.");
            rig.InstallAndStart();
            Assert.IsTrue(rig.Service.SentCommands.Contains("&1 DEFINE ROT 100"));

            int closedAtMs = -1;
            int mostWordsHeld = 0;
            for (double t = 100; t < rig.TotalTimeMs; t += 100)
            {
                if (rig.Controller.IsRotaryOpen)
                {
                    rig.Service.ReadQueries.Clear();
                }
                rig.AdvanceTo(t);
                if (rig.Controller.IsRotaryOpen)
                {
                    mostWordsHeld = Math.Max(mostWordsHeld, rig.Controller.RotaryWordsInUse(1));
                    Assert.IsLessThanOrEqualTo(100 - PmacRotaryBuffer.ReserveWords, rig.Controller.RotaryWordsInUse(1), "No more words are held than the feeder allows.");
                    Assert.IsFalse(
                        rig.Service.ReadQueries.Any(q => q == "#1P #2P" || q == "M137 M237 M140 M240"),
                        "While the buffer is open no position is asked for: PMAC would keep the query as a program line.");
                    StringAssert.Contains(rig.Executor.StatusMessage, "流式运行中：已送入 ");
                }
                else if (closedAtMs < 0)
                {
                    closedAtMs = (int)t;
                }
            }
            rig.AdvanceTo(rig.TotalTimeMs + 200);

            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State, rig.Executor.StatusMessage);
            Assert.IsFalse(rig.Executor.StatusIsError, rig.Executor.StatusMessage);
            Assert.IsGreaterThan((int)(rig.TotalTimeMs / 2), closedAtMs, "The buffer stays open until the last lines are sent, well into the run.");
            Assert.IsGreaterThanOrEqualTo(30, mostWordsHeld, "The buffer is kept as full as its words allow.");

            // With no position to be had, the marker followed the newest sample the controller gathered.
            Assert.IsGreaterThan(0, rig.ProgressWhileOpen.Count);
            Assert.IsTrue(rig.ProgressWhileOpen.Any(x => x > 1.0 && x < 45.0), "The marker moved along the line while the buffer was open.");
            for (int i = 1; i < rig.ProgressWhileOpen.Count; i++)
            {
                Assert.IsGreaterThanOrEqualTo(rig.ProgressWhileOpen[i - 1] - 1e-9, rig.ProgressWhileOpen[i], "The marker does not go backwards.");
            }

            MachineTrajectoryRecord record = rig.Executor.LastRun;
            Assert.IsNotNull(record, rig.Executor.StatusMessage);
            Assert.IsTrue(record.IsStreamed);
            Assert.IsTrue(record.CompletedNormally);
            Assert.IsFalse(record.IsTruncated);
            Assert.AreEqual(50.0, record.Samples[record.Samples.Count - 1].XMm, 1e-6);
            AssertNothingLeftInABuffer(rig);
        }

        [TestMethod]
        public void Stop_WhileTheBufferIsOpen_ClosesItFirst_AndThenStopsAsForAnyProgram()
        {
            Rig rig = Rig.CreateSplineRig();
            rig.StreamThrough(100);
            rig.InstallAndStart();
            rig.AdvanceTo(500);
            Assert.IsTrue(rig.Controller.IsRotaryOpen);
            FakeStage.SetMoving(rig.Service, true);

            rig.Executor.BeginStop();

            // With the buffer open PMAC answers no position; closed, the stop can be watched.
            List<string> commands = rig.Service.SentCommands;
            Assert.AreEqual("CLOSE", commands[commands.Count - 1]);
            Assert.AreEqual("&1\\", commands[commands.Count - 2]);
            Assert.IsFalse(rig.Controller.IsRotaryOpen);
            Assert.IsFalse(PmacRotaryBuffer.IsOpenOnPort);

            FakeStage.SetMoving(rig.Service, false);
            rig.NowMs += 100;
            Assert.IsTrue(rig.Executor.PollStop(rig.NowMs));

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsFalse(rig.Executor.StatusIsError, rig.Executor.StatusMessage);
            StringAssert.Contains(rig.Executor.StatusMessage, "流式程序 已停止");
            AssertNothingLeftInABuffer(rig);
        }

        [TestMethod]
        public void PauseAndResume_WhileTheBufferIsOpen_HoldAndReleaseTheProgram()
        {
            Rig rig = Rig.CreateSplineRig();
            rig.StreamThrough(100);
            rig.InstallAndStart();
            rig.AdvanceTo(400);

            rig.Executor.Pause();

            Assert.AreEqual(MotionExecutorState.Paused, rig.Executor.State);
            Assert.AreEqual("&1H", rig.LastCommand);
            Assert.IsTrue(rig.Controller.IsRotaryOpen);

            rig.NowMs += 60000;
            rig.Executor.Poll();
            Assert.AreEqual(MotionExecutorState.Paused, rig.Executor.State);

            rig.Executor.Resume();

            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);
            Assert.AreEqual("&1R", rig.LastCommand);
            StringAssert.Contains(rig.Executor.StatusMessage, "流式运行中");
        }

        [TestMethod]
        public void Poll_WhenTheControllerReportsARunTimeError_EndsTheRunWithTheErrorWord()
        {
            Rig rig = Rig.CreateSplineRig();
            rig.StreamThrough(100);
            rig.InstallAndStart();
            rig.AdvanceTo(400);

            // The coordinate system has stopped the program on an error.
            rig.Controller.RuntimeErrorWord = 0x0C;
            FakeStage.SetMoving(rig.Service, false);
            rig.NowMs += 100;
            rig.Poll();

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "运行时错误（错误字 00000C）");
            StringAssert.Contains(rig.Executor.StatusMessage, "已停止");
            CollectionAssert.Contains(rig.Service.SentCommands, "&1A");
            AssertNothingLeftInABuffer(rig);
        }

        [TestMethod]
        public void Poll_WhenTheAxesStandStillWhileTheBufferIsOpen_ReportsWhereTheProgramStopped()
        {
            Rig rig = Rig.CreateSplineRig();
            rig.StreamThrough(100);
            rig.InstallAndStart();
            rig.AdvanceTo(400);

            // The controller halts here: the axes report in position and no more lines are calculated.
            rig.ControllerHalted = true;
            FakeStage.SetMoving(rig.Service, false);
            for (int i = 0; i < 15; i++)
            {
                rig.NowMs += 100;
                rig.Poll();
            }
            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);

            rig.NowMs += 100;
            rig.Poll();

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "流式下发在送入第 ");
            StringAssert.Contains(rig.Executor.StatusMessage, "行后轴不再运动");
            AssertNothingLeftInABuffer(rig);
        }

        [TestMethod]
        public void Start_WhenThePreloadDoesNotVerify_LeavesTheControllerAsItWasFound_AndDoesNotRun()
        {
            Rig rig = CreateRig();
            rig.Executor.StreamPrograms = true;
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            rig.Controller.RotaryListingTransform = listing => listing + "DWELL 9\n";
            rig.Service.SentCommands.Clear();

            string error = rig.Executor.Start();

            Assert.IsNotNull(error);
            StringAssert.Contains(error, "LIST ROTARY 与送入的行不一致");
            StringAssert.Contains(rig.Executor.LastReadbackText, "DWELL 9", "The listing that did not agree is kept for the tooltip.");
            Assert.AreEqual(MotionExecutorState.Idle, rig.Executor.State);
            Assert.IsFalse(rig.Service.SentCommands.Contains("&1R"));
            Assert.IsFalse(rig.Controller.IsRotaryProgramLive(1));
            AssertNothingLeftInABuffer(rig);
            Assert.AreEqual("0 0", rig.RapidSpeedSelect);
        }

        [TestMethod]
        public void Start_WhenARotaryBufferCannotBeDefined_SaysSo_AndHasNothingToUndo()
        {
            Rig rig = CreateRig();
            rig.Executor.StreamPrograms = true;
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            string ignored;
            Assert.IsTrue(rig.Service.TrySendCommand("DEFINE GATHER 100", out ignored));
            rig.Service.SentCommands.Clear();

            string error = rig.Executor.Start();

            Assert.IsNotNull(error);
            StringAssert.Contains(error, "&1 DEFINE ROT 1500");
            StringAssert.Contains(error, "ERR003");
            Assert.AreEqual(MotionExecutorState.Idle, rig.Executor.State);
            Assert.IsFalse(rig.Service.SentCommands.Contains("&1R"));
            Assert.IsFalse(rig.Controller.IsRotaryOpen);
            Assert.AreEqual("0 0", rig.RapidSpeedSelect);
        }

        [TestMethod]
        public void Start_WhenTheProgramCannotBeStarted_EndsTheGatheringAndDeletesTheBuffer()
        {
            Rig rig = CreateRig();
            rig.Executor.StreamPrograms = true;
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            rig.Service.RejectedCommands.Add("&1R");

            string error = rig.Executor.Start();

            Assert.IsNotNull(error);
            StringAssert.Contains(error, "启动程序失败");
            Assert.IsFalse(error.Contains("未还原"), error);
            Assert.AreEqual(MotionExecutorState.Idle, rig.Executor.State);
            Assert.IsFalse(rig.Controller.IsRotaryProgramLive(1));
            AssertNothingLeftInABuffer(rig);
            Assert.AreEqual("0 0", rig.RapidSpeedSelect);
        }

        [TestMethod]
        public void Poll_AfterADisconnect_WhileTheBufferIsOpen_LeavesTheBufferForTheNextInstall()
        {
            Rig rig = Rig.CreateSplineRig();
            rig.StreamThrough(100);
            rig.InstallAndStart();
            rig.AdvanceTo(400);

            rig.Service.IsConnected = false;
            rig.Executor.Poll();

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "连接已断开");
            StringAssert.Contains(rig.Executor.StatusMessage, "采集设置未还原");
            StringAssert.Contains(rig.Executor.StatusMessage, "rotary 缓冲区留到下次");
            Assert.IsNull(rig.Executor.LastRun);

            // Whether the controller closed the buffer when the link dropped is not known, so nothing is asked of it.
            Assert.IsTrue(PmacRotaryBuffer.IsOpenOnPort);
            Assert.IsNull(rig.Service.GetStatus().PosX);
            Assert.AreEqual(100, rig.Controller.RotaryWords(1), "The words stay taken until the controller is reached again.");

            rig.Service.IsConnected = true;
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);

            Assert.AreEqual(0, rig.Controller.RotaryWords(1));
            Assert.IsFalse(PmacRotaryBuffer.IsOpenOnPort);
            Assert.IsNotNull(rig.Service.GetStatus().PosX);
            List<string> commands = rig.Service.SentCommands;
            int abort = commands.IndexOf("&1A");
            Assert.AreEqual("&1 DELETE ROT", commands[abort - 1], "PMAC refused to delete the buffer of the program still executing.");
            Assert.AreEqual("&1 DELETE ROT", commands[abort + 1]);
        }
    }
}
