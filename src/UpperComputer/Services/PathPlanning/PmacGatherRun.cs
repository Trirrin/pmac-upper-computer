using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>
    /// One use of the controller's data gathering while a program runs. GATHER stores the registers named
    /// in I5001-I5004, every I5049 servo cycles, in a buffer of buffer memory; LIST GATHER reports that
    /// buffer once the run is over. The gather settings are global, so they are read before they are
    /// changed and written back after the buffer has been read and deleted.
    /// </summary>
    internal sealed class PmacGatherRun
    {
        /// <summary>Four 48-bit sources, one long word each: the actual and the commanded position of X and of Y.</summary>
        public const int SourcesPerSample = 4;

        /// <summary>
        /// Words at the end of the buffer that stay unused: the Clipper starts no sample once fewer remain
        /// (it stopped with 47 words left, 2026-12-16), whatever the sample takes.
        /// </summary>
        public const int ReserveWords = 48;

        /// <summary>The longest sampling period accepted, however long the plan; a plan that needs a longer one is refused.</summary>
        public const double MaximumPeriodMs = 100.0;

        private const int HeadroomWords = 64;
        private const int MinimumSamples = 10;

        /// <summary>LIST GATHER reports 13 characters to a word, 16 words to a line; 96 words made 1248 characters on the Clipper.</summary>
        private const int PageWords = 96;

        // $8 gathers a register's X and Y words as one 48-bit value. In the SRM's motor registers $88 is
        // the commanded position and $8B the actual position, $80 apart from one motor to the next.
        private const string ActualX = "$80008B";
        private const string ActualY = "$80010B";
        private const string CommandedX = "$800088";
        private const string CommandedY = "$800108";

        private static readonly string[] SettingNames = { "I5000", "I5001", "I5002", "I5003", "I5004", "I5049", "I5050" };
        private const string SettingsQuery = "I5000 I5001 I5002 I5003 I5004 I5049 I5050";

        private readonly string[] _settingsBefore = new string[SettingNames.Length];
        private int _periodCycles;
        private double _periodMs;
        private int _bufferWords;

        // A position register holds counts times Ixx08 * 32 (Clipper: 1536 for 0.5 counts with I108 = 96).
        private double _positionUnitsPerCountX;
        private double _positionUnitsPerCountY;
        private bool _settingsChanged;

        /// <summary>
        /// Keeps the gather settings, sizes the buffer to what the controller has free, and starts
        /// gathering at the shortest period whose samples cover <paramref name="coveredMs"/>. Returns null
        /// once gathering runs, or why it does not; <see cref="Abandon"/> undoes what was changed either way.
        /// </summary>
        internal string Begin(IPmacService service, double coveredMs)
        {
            string failure = ReadSettings(service, _settingsBefore);
            double freeMemory = 0.0;
            double servoTime = 0.0;
            if (failure == null) failure = ReadNumber(service, "SIZE", out freeMemory);
            if (failure == null) failure = ReadNumber(service, "I10", out servoTime);
            if (failure != null)
            {
                return failure;
            }
            int freeWords = (int)Math.Floor(freeMemory);

            int bufferWords = freeWords - HeadroomWords;
            if (!TryPlan(coveredMs, bufferWords, ServoMs(servoTime), out _periodCycles))
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "空闲内存 {0} 字放不下这次运行的 GATHER 采集（按 {1:0.0} s 计算，采样周期上限 {2:0} ms）",
                    freeWords,
                    coveredMs / 1000.0,
                    MaximumPeriodMs);
            }

            string[] settings = SettingsFor(_periodCycles);
            _settingsChanged = true;
            for (int i = 0; i < SettingNames.Length; i++)
            {
                string answer;
                if (!service.TrySendCommand(SettingNames[i] + "=" + settings[i], out answer))
                {
                    return "写入采集设置 " + SettingNames[i] + " 失败：" + PmacCommandError.Describe(answer);
                }
            }

            string[] readBack = new string[SettingNames.Length];
            failure = ReadSettings(service, readBack);
            if (failure != null)
            {
                return "写入采集设置后读回失败：" + failure;
            }
            for (int i = 0; i < SettingNames.Length; i++)
            {
                if (!SameNumber(readBack[i], settings[i]))
                {
                    return "写入采集设置后读回不一致：" + SettingNames[i] + " 应为 " + settings[i] + "，读到 " + readBack[i];
                }
            }

            double[] scales;
            failure = ReadNumbers(service, "I108 I208", 2, out scales);
            if (failure == null && (scales[0] <= 0.0 || scales[1] <= 0.0))
            {
                failure = "I108/I208 不是正数";
            }
            if (failure != null)
            {
                return "读取位置换算比例失败：" + failure;
            }
            _positionUnitsPerCountX = scales[0] * 32.0;
            _positionUnitsPerCountY = scales[1] * 32.0;
            _periodMs = _periodCycles * ServoMs(servoTime);

            string reply;
            if (!service.TrySendCommand("ENDGATHER", out reply))
            {
                return "ENDGATHER 被拒：" + PmacCommandError.Describe(reply);
            }
            string define = string.Format(CultureInfo.InvariantCulture, "DEFINE GATHER {0}", bufferWords);
            if (!service.TrySendCommand(define, out reply))
            {
                return define + " 被拒：" + PmacCommandError.Describe(reply);
            }
            _bufferWords = bufferWords;

            string start = null;
            string storage = null;
            failure = ReadPointer(service, 'X', out start);
            if (failure == null) failure = ReadPointer(service, 'Y', out storage);
            if (failure != null)
            {
                return failure;
            }
            if (start != storage)
            {
                return "定义采集缓冲区后指针不一致：起始 " + start + "，存储 " + storage;
            }
            if (!service.TrySendCommand("GATHER", out reply))
            {
                return "启动采集失败：" + PmacCommandError.Describe(reply);
            }
            return null;
        }

        /// <summary>
        /// The shortest sampling period, in servo cycles, whose samples cover <paramref name="coveredMs"/>
        /// within <paramref name="bufferWords"/>. False when even the longest accepted period does not.
        /// </summary>
        internal static bool TryPlan(double coveredMs, int bufferWords, double servoMs, out int periodCycles)
        {
            periodCycles = 0;
            long usable = (long)bufferWords - ReserveWords;
            if (servoMs <= 0.0 || coveredMs <= 0.0 || usable < MinimumSamples * SourcesPerSample)
            {
                return false;
            }
            int longestCycles = (int)Math.Floor(MaximumPeriodMs / servoMs);
            for (int cycles = 1; cycles <= longestCycles; cycles++)
            {
                if (Math.Ceiling(coveredMs / (cycles * servoMs)) * SourcesPerSample <= usable)
                {
                    periodCycles = cycles;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Ends gathering, reads the buffer, deletes it, and puts the gather settings back. Returns the
        /// record, or null when the buffer could not be read; <paramref name="left"/> names what the
        /// operator has to do by hand.
        /// </summary>
        internal MachineTrajectoryRecord Finish(
            IPmacService service,
            MotionPlan plan,
            int programNumber,
            DateTime startedAt,
            bool completedNormally,
            out string left)
        {
            left = null;
            List<string> unresolved = new List<string>();
            List<string> words = new List<string>();
            string failure = null;

            string reply;
            if (!service.TrySendCommand("ENDGATHER", out reply))
            {
                failure = "结束采集失败：" + PmacCommandError.Describe(reply);
            }

            int usedWords = 0;
            bool truncated = false;
            if (failure == null) failure = ReadUsedWords(service, out usedWords);
            if (failure == null)
            {
                truncated = _bufferWords - usedWords < ReserveWords;
                failure = ReadWords(service, usedWords, words);
            }

            if (!service.TrySendCommand("DELETE GATHER", out reply))
            {
                unresolved.Add("采集缓冲区未能删除，下次「下载校验」时会再试：" + PmacCommandError.Describe(reply));
            }
            string notRestored = RestoreSettings(service);
            if (notRestored != null)
            {
                unresolved.Add(notRestored);
            }

            if (failure != null)
            {
                unresolved.Insert(0, "实机轨迹没有读到：" + failure);
                left = string.Join("；", unresolved.ToArray());
                return null;
            }
            if (unresolved.Count > 0)
            {
                left = string.Join("；", unresolved.ToArray());
            }

            int sampleCount = usedWords / SourcesPerSample;
            TrajectoryTracker tracker = new TrajectoryTracker(plan.SimulatedTrajectory);
            List<MachineTrajectorySample> samples = new List<MachineTrajectorySample>(sampleCount);
            for (int i = 0; i < sampleCount; i++)
            {
                double timeMs = i * _periodMs;
                double xMm = ToMm(words[i * SourcesPerSample], _positionUnitsPerCountX);
                double yMm = ToMm(words[i * SourcesPerSample + 1], _positionUnitsPerCountY);
                double commandedXMm = ToMm(words[i * SourcesPerSample + 2], _positionUnitsPerCountX);
                double commandedYMm = ToMm(words[i * SourcesPerSample + 3], _positionUnitsPerCountY);
                int matched = tracker.Advance(xMm, yMm, timeMs);
                samples.Add(new MachineTrajectorySample(
                    timeMs,
                    xMm,
                    yMm,
                    commandedXMm,
                    commandedYMm,
                    matched >= 0 && plan.SimulatedTrajectory[matched].IsRapid));
            }

            return new MachineTrajectoryRecord(plan, programNumber, startedAt, completedNormally, samples, _periodMs, truncated);
        }

        /// <summary>
        /// For a run that did not start or can no longer be watched. While the controller still answers,
        /// gathering is ended, the buffer deleted, and the settings put back. Returns what was left, or null.
        /// </summary>
        internal string Abandon(IPmacService service, bool connected)
        {
            List<string> unresolved = new List<string>();
            if (connected)
            {
                string reply;
                if (!service.TrySendCommand("ENDGATHER", out reply)
                    || !service.TrySendCommand("DELETE GATHER", out reply))
                {
                    unresolved.Add("采集缓冲区未能删除，下次「下载校验」时会再试：" + PmacCommandError.Describe(reply));
                }
                string notRestored = RestoreSettings(service);
                if (notRestored != null)
                {
                    unresolved.Add(notRestored);
                }
            }
            else if (_settingsChanged)
            {
                unresolved.Add("连接已断开，采集设置未还原；采集缓冲区留到下次「下载校验」时删除");
            }
            return unresolved.Count == 0 ? null : string.Join("；", unresolved.ToArray());
        }

        private static string[] SettingsFor(int periodCycles)
        {
            // I5000 = 0 keeps the buffer in regular RAM and stops gathering at its end instead of wrapping.
            return new[] { "0", ActualX, ActualY, CommandedX, CommandedY, periodCycles.ToString(CultureInfo.InvariantCulture), "$F" };
        }

        private static double ServoMs(double i10)
        {
            return i10 / 8388608.0;
        }

        /// <summary>Null and the settings as the controller reports them, each on its own line; or why they could not be read.</summary>
        private static string ReadSettings(IPmacService service, string[] settings)
        {
            string answer;
            if (service.TrySendCommand(SettingsQuery, out answer))
            {
                string[] tokens = PmacStageTelemetry.Tokenize(answer);
                if (tokens.Length == settings.Length)
                {
                    Array.Copy(tokens, settings, settings.Length);
                    return null;
                }
            }
            for (int i = 0; i < settings.Length; i++)
            {
                if (!service.TrySendCommand(SettingNames[i], out answer) || PmacStageTelemetry.Tokenize(answer).Length != 1)
                {
                    return "读取采集设置 " + SettingNames[i] + " 失败：" + PmacCommandError.Describe(answer);
                }
                settings[i] = PmacStageTelemetry.Tokenize(answer)[0];
            }
            return null;
        }

        /// <summary>Writes the settings back as they were read; null, or the commands the operator has to run by hand.</summary>
        private string RestoreSettings(IPmacService service)
        {
            if (!_settingsChanged)
            {
                return null;
            }

            List<string> failures = new List<string>();
            string[] readBack = new string[SettingNames.Length];
            if (ReadSettings(service, readBack) != null)
            {
                failures.Add("读不回来");
            }
            else
            {
                for (int i = 0; i < SettingNames.Length; i++)
                {
                    if (SameNumber(readBack[i], _settingsBefore[i]))
                    {
                        continue;
                    }
                    string answer;
                    string command = SettingNames[i] + "=" + _settingsBefore[i];
                    if (!service.TrySendCommand(command, out answer))
                    {
                        failures.Add(PmacCommandError.Describe(answer));
                    }
                    else
                    {
                        string[] tokens = service.TrySendCommand(SettingNames[i], out answer) ? PmacStageTelemetry.Tokenize(answer) : new string[0];
                        if (tokens.Length != 1 || !SameNumber(tokens[0], _settingsBefore[i]))
                        {
                            failures.Add(SettingNames[i] + " 读回不是运行前的值");
                        }
                    }
                }
            }

            return failures.Count == 0 ? null : NotRestoredMessage(string.Join("；", failures.ToArray()));
        }

        private string NotRestoredMessage(string why)
        {
            StringBuilder commands = new StringBuilder();
            for (int i = 0; i < SettingNames.Length; i++)
            {
                commands.Append(i == 0 ? string.Empty : " ").Append(SettingNames[i]).Append('=').Append(_settingsBefore[i]);
            }
            return string.Format(
                CultureInfo.InvariantCulture,
                "采集设置未还原为运行前的值（{0}），请在 Pewin32 中执行 {1}",
                why,
                commands);
        }

        /// <summary>Null, or why the buffer could not be measured. The buffer took <paramref name="usedWords"/> words.</summary>
        private string ReadUsedWords(IPmacService service, out int usedWords)
        {
            usedWords = 0;
            string start = null;
            string storage = null;
            string failure = ReadPointer(service, 'X', out start);
            if (failure == null) failure = ReadPointer(service, 'Y', out storage);
            if (failure != null)
            {
                return failure;
            }
            usedWords = Convert.ToInt32(storage, 16) - Convert.ToInt32(start, 16);
            if (usedWords < 0 || usedWords > _bufferWords)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "采集缓冲区指针超出范围：起始 {0}，存储 {1}，长度 {2}",
                    start,
                    storage,
                    _bufferWords);
            }
            if (usedWords < SourcesPerSample)
            {
                return "控制器没有采到样本";
            }
            return null;
        }

        /// <summary>Null and the six-hex-digit word at X:$003120 or Y:$003120; or why it could not be read.</summary>
        private static string ReadPointer(IPmacService service, char register, out string word)
        {
            word = null;
            string answer;
            if (!service.TrySendCommand(string.Format(CultureInfo.InvariantCulture, "RH{0}:$003120,1", register), out answer)
                || PmacStageTelemetry.Tokenize(answer).Length != 1
                || PmacStageTelemetry.Tokenize(answer)[0].Length > 6
                || !IsHex(PmacStageTelemetry.Tokenize(answer)[0]))
            {
                return "读取采集缓冲区指针失败：" + PmacCommandError.Describe(answer);
            }
            word = PmacStageTelemetry.Tokenize(answer)[0].PadLeft(6, '0');
            return null;
        }

        /// <summary>Null and the first <paramref name="usedWords"/> words of the buffer, 12 hexadecimal digits each; or why a page did not come back whole.</summary>
        private static string ReadWords(IPmacService service, int usedWords, List<string> words)
        {
            for (int start = 0; start < usedWords; start += PageWords)
            {
                int length = Math.Min(PageWords, usedWords - start);
                string answer;
                string command = string.Format(CultureInfo.InvariantCulture, "LIST GATHER {0},{1}", start, length);
                if (!service.TrySendCommand(command, out answer))
                {
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "第 {0} 页读取失败：{1}",
                        start / PageWords + 1,
                        PmacCommandError.Describe(answer));
                }
                string[] page = PmacStageTelemetry.Tokenize(answer);
                if (page.Length != length)
                {
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "第 {0} 页应答不完整：应有 {1} 个字，收到 {2} 个",
                        start / PageWords + 1,
                        length,
                        page.Length);
                }
                for (int i = 0; i < page.Length; i++)
                {
                    if (page[i].Length != 12 || !IsHex(page[i]))
                    {
                        return string.Format(
                            CultureInfo.InvariantCulture,
                            "第 {0} 页应答格式异常：[{1}]",
                            start / PageWords + 1,
                            page[i]);
                    }
                }
                words.AddRange(page);
            }
            return null;
        }

        private static string ReadNumber(IPmacService service, string query, out double value)
        {
            double[] values;
            string failure = ReadNumbers(service, query, 1, out values);
            value = values.Length > 0 ? values[0] : 0.0;
            return failure;
        }

        private static string ReadNumbers(IPmacService service, string query, int count, out double[] values)
        {
            values = new double[count];
            string answer;
            if (!service.TrySendCommand(query, out answer))
            {
                return PmacCommandError.Describe(answer);
            }
            string[] tokens = PmacStageTelemetry.Tokenize(answer);
            if (tokens.Length != count)
            {
                return "应答不是 " + count.ToString(CultureInfo.InvariantCulture) + " 个数";
            }
            for (int i = 0; i < count; i++)
            {
                if (!PmacStageTelemetry.TryParseFiniteDouble(tokens[i], out values[i]))
                {
                    return "[" + tokens[i] + "] 不是数";
                }
            }
            return null;
        }

        /// <summary>Counts of a 48-bit two's-complement register, as millimeters. The register holds counts times <paramref name="unitsPerCount"/>.</summary>
        private static double ToMm(string word, double unitsPerCount)
        {
            ulong raw = ulong.Parse(word, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            long units = raw >= (1UL << 47) ? unchecked((long)raw - (1L << 48)) : (long)raw;
            return units / unitsPerCount / StageBounds.CountsPerMm;
        }

        /// <summary>The controller drops leading zeros ($00008B is reported as $8B), so settings compare as numbers.</summary>
        private static bool SameNumber(string a, string b)
        {
            long left;
            long right;
            return TryNumber(a, out left) && TryNumber(b, out right) && left == right;
        }

        private static bool TryNumber(string text, out long number)
        {
            number = 0;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            if (text[0] == '$')
            {
                return long.TryParse(text.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out number);
            }
            return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
        }

        private static bool IsHex(string text)
        {
            if (text.Length == 0)
            {
                return false;
            }
            foreach (char digit in text)
            {
                if (!Uri.IsHexDigit(digit))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
