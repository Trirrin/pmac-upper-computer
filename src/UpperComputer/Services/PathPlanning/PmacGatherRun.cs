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
    /// in I5001-I5005, every I5049 servo cycles; the servo counter is one of them and says when each sample
    /// was taken. With I5000 = 1 the storage pointer goes back to the start of the buffer once the buffer
    /// is full, so a run of any length is gathered without a break. LIST GATHER is refused while such a
    /// buffer is gathered into, so <see cref="Poll"/> reads the words between where the storage pointer
    /// was last read and where it is now straight from memory, before the pointer comes round and writes
    /// over them. The gather settings are global, so they are read before they are changed and written
    /// back after the buffer is deleted.
    /// </summary>
    internal sealed class PmacGatherRun
    {
        /// <summary>Four positions and the servo counter: one 48-bit word each.</summary>
        public const int SourcesPerSample = 5;

        /// <summary>
        /// Words at the end of the buffer that stay unused: the Clipper starts no sample once fewer remain
        /// (it stopped with 47 words left, 2026-12-16), whatever the sample takes, and wraps there too
        /// (2026-12-22: 71 samples of five words in 400 words).
        /// </summary>
        public const int ReserveWords = 48;

        /// <summary>
        /// The sampling period, the same for every run: the buffer wraps and is read out while the run
        /// lasts. At it the pointer writes about 500 words a second, half a page between two polls of 100 ms.
        /// </summary>
        public const double SamplingPeriodMs = 10.0;

        private const int HeadroomWords = 64;
        private const int MinimumSamples = 10;

        /// <summary>
        /// 19 samples, 95 words, to a page: about 1235 characters, which took about 24 ms on the Clipper
        /// (2026-12-22). A whole number of samples, so that what has been read always ends at a sample.
        /// </summary>
        private const int PageWords = SourcesPerSample * 19;

        // Three pages leave time for the poll of the axes in the 100 ms between two polls.
        private const int MaxPagesPerPoll = 3;

        private const int CounterMask = 0xFFFFFF;
        private const int AddressMask = 0x3FFFFF;

        // $8 gathers a register's X and Y words as one 48-bit value. In the SRM's motor registers $88 is
        // the commanded position and $8B the actual position, $80 apart from one motor to the next. The
        // servo counter is X:$000000, the upper word of D:$000000.
        private const string ActualX = "$80008B";
        private const string ActualY = "$80010B";
        private const string CommandedX = "$800088";
        private const string CommandedY = "$800108";
        private const string ServoCounter = "$800000";

        private static readonly string[] SettingNames = { "I5000", "I5001", "I5002", "I5003", "I5004", "I5005", "I5049", "I5050" };
        private const string SettingsQuery = "I5000 I5001 I5002 I5003 I5004 I5005 I5049 I5050";

        private readonly string[] _settingsBefore = new string[SettingNames.Length];
        private readonly List<string> _words = new List<string>();

        private int _periodCycles;
        private double _periodMs;
        private double _servoMs;

        // The buffer's start address, and how many words of it the pointer writes before it wraps.
        private int _startAddress;
        private int _capacityWords;

        // A position register holds counts times Ixx08 * 32 (Clipper: 1536 for 0.5 counts with I108 = 96).
        private double _positionUnitsPerCountX;
        private double _positionUnitsPerCountY;
        private bool _settingsChanged;

        // The servo counter read just before GATHER: time 0 of the record.
        private int _counterOrigin;

        // Where the buffer has been read to, in words from its start.
        private int _readPosition;

        /// <summary>
        /// The sampling period in servo cycles, as whole cycles, on a controller whose servo cycle takes
        /// <paramref name="servoMs"/>. False when a cycle is longer than the period or the buffer of
        /// <paramref name="bufferWords"/> holds fewer than a few samples.
        /// </summary>
        internal static bool TryPeriod(int bufferWords, double servoMs, out int periodCycles)
        {
            periodCycles = 0;
            if (servoMs <= 0.0 || servoMs > SamplingPeriodMs || bufferWords - ReserveWords < MinimumSamples * SourcesPerSample)
            {
                return false;
            }
            periodCycles = (int)Math.Floor(SamplingPeriodMs / servoMs);
            return true;
        }

        /// <summary>
        /// Words the pointer writes into a buffer of <paramref name="bufferWords"/> before it wraps: the
        /// controller starts a sample while 48 words or more remain.
        /// </summary>
        internal static int CapacityWords(int bufferWords)
        {
            return SourcesPerSample * ((bufferWords - ReserveWords) / SourcesPerSample + 1);
        }

        /// <summary>
        /// Keeps the gather settings, sizes the buffer to what the controller has free, and starts
        /// gathering at the sampling period. Returns null once gathering runs, or why it does not;
        /// <see cref="Abandon"/> undoes what was changed either way.
        /// </summary>
        internal string Begin(IPmacService service)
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
            if (!TryPeriod(bufferWords, ServoMs(servoTime), out _periodCycles))
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "空闲内存 {0} 字，放不下 GATHER 采集缓冲区（至少 {1} 个样本）",
                    freeWords,
                    MinimumSamples);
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
            _servoMs = ServoMs(servoTime);
            _periodMs = _periodCycles * _servoMs;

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
            _capacityWords = CapacityWords(bufferWords);

            // The upper two bits of the start pointer are not part of the address.
            string start = null;
            string storage = null;
            failure = ReadPointer(service, 'X', out start);
            if (failure == null) failure = ReadPointer(service, 'Y', out storage);
            if (failure != null)
            {
                return failure;
            }
            if (Address(start) != Address(storage))
            {
                return "定义采集缓冲区后指针不一致：起始 " + start + "，存储 " + storage;
            }
            _startAddress = Address(start);

            string counter;
            if (!service.TrySendCommand("RHX:$000000,1", out counter) || !IsHex(counter.Trim()) || counter.Trim().Length > 6)
            {
                return "读取伺服计数器失败：" + PmacCommandError.Describe(counter);
            }
            _counterOrigin = Convert.ToInt32(counter.Trim(), 16);

            if (!service.TrySendCommand("GATHER", out reply))
            {
                return "启动采集失败：" + PmacCommandError.Describe(reply);
            }
            return null;
        }

        /// <summary>
        /// While the program runs: reads the words between where the buffer was read to and where the
        /// storage pointer is, at most three pages. A page that does not come back whole is asked for again
        /// at the next call.
        /// </summary>
        internal void Poll(IPmacService service)
        {
            ReadUpTo(service, MaxPagesPerPoll);
        }

        /// <summary>
        /// Ends gathering, reads what is left of the buffer, deletes it, and puts the gather settings back.
        /// Returns the record, or null when no whole sample was read; <paramref name="left"/> names what the
        /// operator has to do by hand, and why the record stops where it does.
        /// </summary>
        internal MachineTrajectoryRecord Finish(
            IPmacService service,
            MotionPlan plan,
            int programNumber,
            bool streamed,
            DateTime startedAt,
            bool completedNormally,
            out string left)
        {
            left = null;
            List<string> unresolved = new List<string>();
            string failure = null;

            string reply;
            if (!service.TrySendCommand("ENDGATHER", out reply))
            {
                failure = "结束采集失败：" + PmacCommandError.Describe(reply);
            }
            if (failure == null)
            {
                failure = ReadUpTo(service, int.MaxValue);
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

            // Every word read belongs to a whole sample: the pointer and the pages both advance by samples.
            List<MachineTrajectorySample> samples = new List<MachineTrajectorySample>(_words.Count / SourcesPerSample);
            TrajectoryTracker tracker = new TrajectoryTracker(plan.SimulatedTrajectory);
            int lostSamples = 0;
            int previousCounter = 0;
            for (int first = 0; first < _words.Count; first += SourcesPerSample)
            {
                int counter = Counter(_words[first + 4]);
                if (samples.Count > 0)
                {
                    // The pointer may have gone round over unread samples, as while the program is held:
                    // the counter says how many lie between this sample and the one before.
                    int step = (counter - previousCounter) & CounterMask;
                    if (step < _periodCycles || step >= CounterMask / 2 || step % _periodCycles != 0)
                    {
                        continue;
                    }
                    lostSamples += step / _periodCycles - 1;
                }
                previousCounter = counter;
                double xMm = ToMm(_words[first], _positionUnitsPerCountX);
                double yMm = ToMm(_words[first + 1], _positionUnitsPerCountY);
                double timeMs = ((counter - _counterOrigin) & CounterMask) * _servoMs;
                int matched = tracker.Advance(xMm, yMm, timeMs);
                samples.Add(new MachineTrajectorySample(
                    timeMs,
                    xMm,
                    yMm,
                    ToMm(_words[first + 2], _positionUnitsPerCountX),
                    ToMm(_words[first + 3], _positionUnitsPerCountY),
                    matched >= 0 && plan.SimulatedTrajectory[matched].IsRapid));
            }

            if (failure != null)
            {
                unresolved.Insert(
                    0,
                    samples.Count > 0
                        ? string.Format(
                            CultureInfo.InvariantCulture,
                            "实机轨迹只记录到 {0:0.00} s：{1}",
                            samples[samples.Count - 1].TimeMs / 1000.0,
                            failure)
                        : "实机轨迹没有读到：" + failure);
            }
            if (unresolved.Count > 0)
            {
                left = string.Join("；", unresolved.ToArray());
            }
            if (samples.Count == 0)
            {
                return null;
            }

            return new MachineTrajectoryRecord(
                plan,
                programNumber,
                startedAt,
                completedNormally,
                samples,
                _periodMs,
                failure != null,
                lostSamples,
                streamed);
        }

        /// <summary>
        /// Where the axes were at the newest whole sample read so far. While a rotary program buffer is
        /// open PMAC answers no position, and the samples are then the only report of where the axes are.
        /// </summary>
        internal bool TryGetLatestPosition(out double xMm, out double yMm)
        {
            xMm = 0.0;
            yMm = 0.0;
            if (_words.Count < SourcesPerSample)
            {
                return false;
            }

            int first = _words.Count - SourcesPerSample;
            xMm = ToMm(_words[first], _positionUnitsPerCountX);
            yMm = ToMm(_words[first + 1], _positionUnitsPerCountY);
            return true;
        }

        /// <summary>
        /// For a run that did not start or can no longer be watched. While the controller still answers,
        /// gathering is ended, the buffer deleted, and the settings put back. Returns what was left, or null;
        /// <paramref name="why"/> says why nothing could be put back.
        /// </summary>
        internal string Abandon(IPmacService service, bool connected, string why = "连接已断开")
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
                unresolved.Add("采集设置未还原（" + why + "）；采集缓冲区留到下次「下载校验」时删除");
            }
            return unresolved.Count == 0 ? null : string.Join("；", unresolved.ToArray());
        }

        private static string[] SettingsFor(int periodCycles)
        {
            // I5000 = 1 keeps the buffer in regular RAM and has the pointer wrap at its end.
            return new[] { "1", ActualX, ActualY, CommandedX, CommandedY, ServoCounter, periodCycles.ToString(CultureInfo.InvariantCulture), "$1F" };
        }

        private static double ServoMs(double i10)
        {
            return i10 / 8388608.0;
        }

        /// <summary>
        /// Reads what lies between where the buffer was read to and where the storage pointer is, at most
        /// <paramref name="pages"/> pages of it, each stopping where the buffer wraps. That stretch always
        /// holds the newest words: the pointer writes over it only when it comes round again. Null, or why
        /// the pointer could not be read or a page did not come back whole; the pages before it are kept.
        /// </summary>
        private string ReadUpTo(IPmacService service, int pages)
        {
            string storage;
            string failure = ReadPointer(service, 'Y', out storage);
            if (failure != null)
            {
                return failure;
            }
            int position = Address(storage) - _startAddress;
            if (position < 0 || position > _capacityWords || position % SourcesPerSample != 0)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "采集缓冲区指针超出范围：起始 {0}，存储 {1}，可写 {2}",
                    _startAddress.ToString("X6", CultureInfo.InvariantCulture),
                    storage,
                    _capacityWords);
            }

            // The pointer stands anywhere from one sample in to the end of the buffer, so the stretch is
            // taken without a remainder: at the end it is the whole buffer, not nothing.
            int unread = position >= _readPosition
                ? position - _readPosition
                : position + _capacityWords - _readPosition;
            for (int taken = 0; taken < pages && unread > 0; taken++)
            {
                int count = Math.Min(Math.Min(PageWords, unread), _capacityWords - _readPosition);
                failure = ReadWords(service, _readPosition, count);
                if (failure != null)
                {
                    return failure;
                }
                _readPosition = (_readPosition + count) % _capacityWords;
                unread -= count;
            }
            return null;
        }

        /// <summary>
        /// Null and <paramref name="count"/> words of the buffer from word <paramref name="first"/>, 12
        /// hexadecimal digits each; or why the page did not come back whole.
        /// </summary>
        private string ReadWords(IPmacService service, int first, int count)
        {
            string answer;
            string command = string.Format(
                CultureInfo.InvariantCulture,
                "RHL:${0:X6},{1}",
                _startAddress + first,
                count);
            if (!service.TrySendCommand(command, out answer))
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "第 {0} 页读取失败：{1}",
                    first / PageWords + 1,
                    PmacCommandError.Describe(answer));
            }
            string[] page = PmacStageTelemetry.Tokenize(answer);
            if (page.Length != count)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "第 {0} 页应答不完整：应有 {1} 个字，收到 {2} 个",
                    first / PageWords + 1,
                    count,
                    page.Length);
            }
            foreach (string word in page)
            {
                if (word.Length != 12 || !IsHex(word))
                {
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "第 {0} 页应答格式异常：[{1}]",
                        first / PageWords + 1,
                        word);
                }
            }
            _words.AddRange(page);
            return null;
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

        private static int Address(string pointer)
        {
            return Convert.ToInt32(pointer, 16) & AddressMask;
        }

        private static ulong ParseWord(string word)
        {
            return ulong.Parse(word, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        /// <summary>The servo counter: the upper 24 bits of a gathered word.</summary>
        private static int Counter(string word)
        {
            return (int)(ParseWord(word) >> 24) & CounterMask;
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
            ulong raw = ParseWord(word);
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
