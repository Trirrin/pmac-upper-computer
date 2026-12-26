using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UpperComputer.Models;

namespace UpperComputer.Tests.Helpers
{
    /// <summary>
    /// Minimal model of PMAC program-buffer entry behind <see cref="FakePmacService"/>: OPEN PROG, statement
    /// entry while a buffer is open, CLOSE, the paged LIST PROG of PmacListingReader, the program table
    /// read by PmacProgramDirectory, and the rotary program buffers of PmacRotaryBuffer. Follows the Clipper
    /// as measured on 2026-12-15 and 2026-12-16 (I9 = 2): a PROG that does not exist, and a page that
    /// starts past the last word of one, are refused with ERR003; keywords are reported in short form and
    /// the tokens of a statement packed without spaces; CLOSE stores a closing RETURN; and a command that
    /// reaches the controller while a buffer is open is kept in the program. The rotary buffers follow the
    /// Clipper as measured on 2026-12-25.
    /// </summary>
    internal sealed class FakePmacController
    {
        private const int TableAddress = 0x003000;

        // One transfer block holds 1400 characters. A longer reply is cut, or loses characters on the
        // way while still reporting the end of the transmission (Clipper, 2026-12-15 and 2026-12-16).
        private const int TransferBlockCharacters = 1400;

        private static readonly Regex OpenProgPattern = new Regex(@"^OPEN PROG (\d+)", RegexOptions.IgnoreCase);
        private static readonly Regex ListProgPattern = new Regex(@"^LIST PROG (\d+),(\d+),(\d+)$", RegexOptions.IgnoreCase);
        private static readonly Regex RunProgramPattern = new Regex(@"^B(\d+)R$", RegexOptions.IgnoreCase);
        private static readonly Regex ReadTablePattern = new Regex(@"^RHX:\$([0-9A-F]{6}),(\d+)$", RegexOptions.IgnoreCase);
        private static readonly Regex LongKeyword = new Regex(@"\b(LINEAR|RAPID|DWELL|CIRCLE1|CIRCLE2|RETURN|NORMAL)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RapidSpeedSelectWrite = new Regex(@"^I([12])90=([-+0-9.]+)$", RegexOptions.IgnoreCase);
        private const string RapidSpeedSelectQuery = "I190 I290";

        // Rotary program buffers as the Clipper behaved on 2026-12-25. &n DEFINE ROT n takes n words of the
        // free memory just below its top, and is refused with ERR003 while a gather buffer exists or a
        // lower-numbered coordinate system has a rotary buffer. PMAC stores no line in the last word of the
        // buffer (20 words hold 19 one-word lines), so the lines not yet calculated may take n - 1 words; a
        // line beyond that is refused with ERR006 and nothing of it is kept. Their words are free again once
        // they are calculated, long before they are executed: the storage pointer then wraps over them. A
        // line that does not fit between the pointer and the last word is stored whole at the start of the
        // buffer. From B0, given while no buffer is open, R runs the rotary program, which is then executing
        // until A, through its last line and the RETURN that CLOSE appends; &n DELETE ROT is refused with
        // ERR001 meanwhile, and with ERR003 while the buffers are open or a gather buffer exists. OPEN ROT is
        // refused with ERR007 while a PROG is being entered. From then on the port keeps every statement,
        // every read of a variable and every assignment as the SRM says it does, and answers the rest as it
        // does while no buffer is open. PR answers how many lines the addressed coordinate system has not
        // calculated. LIST ROTARY reports the lines of the turn of the buffer that lies from its start to
        // the storage pointer, in short form and without addresses. X: and Y:$003141 hold the start and the
        // storage pointer of the first coordinate system's buffer, and &n?? its status: Running Program
        // from R until A, In Position as the motor flags have it, Run-Time Error while RuntimeErrorWord is
        // set, which Y:$002014 then reports.
        private static readonly Regex CoordinateSystemPrefix = new Regex(@"^&(\d+)\s*(.*)$", RegexOptions.IgnoreCase);
        private static readonly Regex DefineRot = new Regex(@"^DEFINE ROT (\d+)$", RegexOptions.IgnoreCase);
        private static readonly Regex DeleteRot = new Regex(@"^DELETE ROT(ARY)?$", RegexOptions.IgnoreCase);
        private static readonly Regex OpenRot = new Regex(@"^OPEN ROT(ARY)?$", RegexOptions.IgnoreCase);
        private static readonly Regex RotaryPointerRead = new Regex(@"^RH([XY]):\$0*3141,1$", RegexOptions.IgnoreCase);

        // Y:$002014 of the first coordinate system, $80 apart from one system to the next.
        private static readonly Regex RuntimeErrorWordRead = new Regex(
            @"^RHY:\$0*(2014|2094|2114|2194|2214|2294|2314|2394|2414|2494|2514|2594|2614|2694|2714|2794),1$",
            RegexOptions.IgnoreCase);
        private static readonly Regex VariableCommand = new Regex(@"^[MIPQ]\d+", RegexOptions.IgnoreCase);
        private static readonly Regex Number = new Regex(@"[-+]?\d+(?:\.\d+)?", RegexOptions.Compiled);
        private static readonly Regex Value = new Regex(@"^[-+]?\d+(?:\.\d+)?(?::[-+]?\d+(?:\.\d+)?)?$", RegexOptions.Compiled);
        private static readonly HashSet<string> StatementKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "ABS", "INC", "FRAX", "NORMAL", "RAPID", "LINEAR", "CIRCLE1", "CIRCLE2", "PVT", "SPLINE1", "DWELL", "TA", "TS", "TM", "F"
        };

        // Data gathering as the Clipper behaved on 2026-12-16 and 2026-12-22: 6329 free words of buffer
        // memory below $1077C; DEFINE GATHER n takes n of them from the top; a sample is not started once
        // fewer than 48 words remain, whatever a sample takes, and with I5000 = 1 the storage pointer then
        // goes back to the start of the buffer. A sample is five 48-bit words: four positions as counts
        // times I108 * 32, then the servo counter, which advances by I5049 a sample. RHL: reads the buffer
        // as 12 hexadecimal digits to a word, 16 words to a line; LIST GATHER is refused while gathering
        // goes on. ENDGATHER and DELETE GATHER are accepted when there is nothing to end or to delete. The
        // controller holds the gather settings of an earlier user.
        private const int TopOfFreeMemory = 0x1077C;
        private const int GatherReserveWords = 48;
        private const string UnwrittenWord = "0F0F0F0F0F0F";
        private const double PositionUnitsPerCount = 3072.0;
        private static readonly Regex GatherSettingsQuery = new Regex(@"^I50\d\d( I50\d\d)*$", RegexOptions.IgnoreCase);
        private static readonly Regex GatherSettingWrite = new Regex(@"^(I50\d\d)=(.+)$", RegexOptions.IgnoreCase);
        private static readonly Regex GatherPointerRead = new Regex(@"^RH([XY]):\$0*3120,1$", RegexOptions.IgnoreCase);

        // D:$8B and D:$10B, the actual position of motor 1 and of motor 2, hold counts times I108 * 32 and
        // are read with RH at any time, a rotary buffer open or not (Clipper, 2026-12-25): twelve
        // hexadecimal digits for a long, six for its X or Y word, X the more significant.
        private const int ActualPositionRegister = 0x8B;
        private const int MotorStride = 0x80;
        private static readonly Regex PositionRegisterRead = new Regex(
            @"^RH([XYL]):\$0*(8B|10B),1$", RegexOptions.IgnoreCase);
        private static readonly Regex ServoCounterRead = new Regex(@"^RHX:\$0+,1$", RegexOptions.IgnoreCase);
        private static readonly Regex DefineGather = new Regex(@"^DEFINE GATHER (\d+)$", RegexOptions.IgnoreCase);
        private static readonly Regex ListGather = new Regex(@"^LIST GATHER\b", RegexOptions.IgnoreCase);
        private static readonly Regex ReadGatherMemory = new Regex(@"^RHL:\$([0-9A-F]{1,6}),(\d+)(?:,\d+)?$", RegexOptions.IgnoreCase);

        private static readonly Dictionary<string, string> ShortForms =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "LINEAR", "LIN" },
                { "RAPID", "RPD" },
                { "DWELL", "DWE" },
                { "CIRCLE1", "CIR1" },
                { "CIRCLE2", "CIR2" },
                { "RETURN", "RET" },
                { "NORMAL", "NRM" }
            };

        private readonly Dictionary<int, List<string>> _programs = new Dictionary<int, List<string>>();
        private readonly Dictionary<string, string> _gatherSettings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "I5000", "0" },
            { "I5001", "$8000A5" },
            { "I5002", "$80008B" },
            { "I5003", "$800125" },
            { "I5004", "$80010B" },
            { "I5049", "10" },
            { "I5050", "$F" }
        };
        private string[] _gatherBuffer = new string[0];
        private readonly FakePmacService _service;
        private int _freeWords = 6329;
        private int _bufferWords;
        private int _gatherPosition;
        private bool _gathering;
        private List<string> _entry;
        private int _entryNumber;
        private int _entryStatements;
        private readonly Dictionary<int, RotaryBuffer> _rotary = new Dictionary<int, RotaryBuffer>();
        private bool _rotaryOpen;

        // Coordinate systems pointed at their rotary program by B0, and those executing a program.
        private readonly HashSet<int> _pointed = new HashSet<int>();
        private readonly HashSet<int> _executing = new HashSet<int>();
        private int _addressed = 1;

        public FakePmacController(FakePmacService service)
        {
            _service = service;
            service.MaxReplyCharacters = TransferBlockCharacters;
            service.CommandHandler = Handle;
        }

        /// <summary>A statement the controller refuses, whether it is an on-line command or entered into a program buffer.</summary>
        public string RejectedStatement { get; set; }

        /// <summary>Reply the controller gives to LIST PROG instead of a listing, such as BEL + ERRnnn.</summary>
        public string ListErrorReply { get; set; }

        /// <summary>Applied to every page of a listing, to reproduce layout differences between stored and listed text.</summary>
        public Func<string, string> ListingTransform { get; set; }

        /// <summary>
        /// Commands another client sends while a buffer is open, keyed by the number of statements stored
        /// so far; the controller keeps them in the program.
        /// </summary>
        public Dictionary<int, string> Intruders { get; } = new Dictionary<int, string>();

        /// <summary>Lets the controller acknowledge a write of I190/I290 without applying it: a value that does not take.</summary>
        public bool IgnoresRapidSpeedSelectWrites { get; set; }

        /// <summary>Applied to every page read from the gather buffer, to reproduce a reply that does not come back whole.</summary>
        public Func<string, string> GatherPageTransform { get; set; }

        /// <summary>
        /// The run-time error word of a coordinate system (Y:$002014 of the first): while it is not zero the
        /// coordinate system reports a run-time error, as after it stopped a program on one.
        /// </summary>
        public int RuntimeErrorWord { get; set; }

        /// <summary>Applied to every LIST ROTARY reply, to reproduce a listing that differs from what was sent.</summary>
        public Func<string, string> RotaryListingTransform { get; set; }

        /// <summary>Top of the memory a buffer can be defined in: below every rotary buffer that exists.</summary>
        private int RotaryTop
        {
            get
            {
                int top = TopOfFreeMemory;
                foreach (RotaryBuffer buffer in _rotary.Values)
                {
                    top -= buffer.Words;
                }
                return top;
            }
        }

        // The servo counter, which every sample holds and which advances by I5049 with each; it starts
        // where a Clipper was on 2026-12-22.
        private int _servoCounter = 0x38153A;

        /// <summary>Words of buffer memory free while no gather buffer is defined; 6329 as on the Clipper.</summary>
        public int FreeWords
        {
            get
            {
                int words = _freeWords + _bufferWords;
                foreach (RotaryBuffer buffer in _rotary.Values)
                {
                    words += buffer.Words;
                }
                return words;
            }
            set
            {
                _freeWords = value;
            }
        }

        /// <summary>What SIZE answers: the words free beside the gather buffer.</summary>
        public int Size
        {
            get { return _freeWords; }
        }

        public bool IsGathering
        {
            get { return _gathering; }
        }

        public int GatherBufferWords
        {
            get { return _bufferWords; }
        }

        /// <summary>Where the storage pointer is, in words from the start of the buffer.</summary>
        public int GatherPosition
        {
            get { return _gatherPosition; }
        }

        public string GatherSetting(string name)
        {
            return _gatherSettings.TryGetValue(name, out string value) ? value : "$0";
        }

        /// <summary>
        /// Lets the controller take one sample while it gathers: each position as a 48-bit word holding
        /// counts times I108 * 32, then the servo counter.
        /// </summary>
        public void AddGatheredSample(double xMm, double yMm, double commandedXMm, double commandedYMm)
        {
            bool wraps = GatherSetting("I5000") == "1";
            if (!_gathering || (!wraps && _bufferWords - _gatherPosition < GatherReserveWords))
            {
                return;
            }
            if (_bufferWords - _gatherPosition < GatherReserveWords)
            {
                _gatherPosition = 0;
            }
            string counter = _servoCounter.ToString("X6", CultureInfo.InvariantCulture);
            _gatherBuffer[_gatherPosition++] = PositionWord(xMm);
            _gatherBuffer[_gatherPosition++] = PositionWord(yMm);
            _gatherBuffer[_gatherPosition++] = PositionWord(commandedXMm);
            _gatherBuffer[_gatherPosition++] = PositionWord(commandedYMm);
            _gatherBuffer[_gatherPosition++] = counter + counter;
            int period = int.Parse(GatherSetting("I5049"), CultureInfo.InvariantCulture);
            _servoCounter = (_servoCounter + period) & 0xFFFFFF;
        }

        private static string PositionWord(double mm)
        {
            long units = (long)Math.Round(mm * StageBounds.CountsPerMm * PositionUnitsPerCount);
            return (units & 0xFFFFFFFFFFFFL).ToString("X12", CultureInfo.InvariantCulture);
        }

        private string AnswerGather(string command)
        {
            Match settings = GatherSettingsQuery.Match(command);
            if (settings.Success)
            {
                StringBuilder answer = new StringBuilder();
                foreach (string name in command.Split(' '))
                {
                    answer.Append(GatherSetting(name)).Append("\r\n");
                }
                return answer.ToString();
            }

            Match write = GatherSettingWrite.Match(command);
            if (write.Success)
            {
                _gatherSettings[write.Groups[1].Value] = write.Groups[2].Value;
                return string.Empty;
            }

            if (string.Equals(command, "SIZE", StringComparison.OrdinalIgnoreCase))
            {
                return _freeWords.ToString(CultureInfo.InvariantCulture) + "\r\n";
            }
            if (command == "I10")
            {
                return "3713991\r\n";
            }
            if (command == "I108 I208")
            {
                return "96\r\n96\r\n";
            }

            Match pointer = GatherPointerRead.Match(command);
            if (pointer.Success)
            {
                int bufferStart = RotaryTop - _bufferWords;
                int word = _bufferWords == 0
                    ? RotaryTop
                    : pointer.Groups[1].Value == "X" ? bufferStart : bufferStart + _gatherPosition;
                return word.ToString("X6", CultureInfo.InvariantCulture) + "\r\n";
            }

            if (ServoCounterRead.IsMatch(command))
            {
                return _servoCounter.ToString("X6", CultureInfo.InvariantCulture) + "\r\n";
            }

            if (string.Equals(command, "ENDGATHER", StringComparison.OrdinalIgnoreCase))
            {
                _gathering = false;
                return string.Empty;
            }
            if (string.Equals(command, "DELETE GATHER", StringComparison.OrdinalIgnoreCase))
            {
                _freeWords += _bufferWords;
                _bufferWords = 0;
                _gatherBuffer = new string[0];
                _gatherPosition = 0;
                _gathering = false;
                return string.Empty;
            }

            Match define = DefineGather.Match(command);
            if (define.Success)
            {
                if (_gathering)
                {
                    return "\aERR003\r\n";
                }
                _freeWords += _bufferWords;
                _bufferWords = int.Parse(define.Groups[1].Value, CultureInfo.InvariantCulture);
                _freeWords -= _bufferWords;
                _gatherBuffer = new string[_bufferWords];
                for (int i = 0; i < _bufferWords; i++)
                {
                    _gatherBuffer[i] = UnwrittenWord;
                }
                _gatherPosition = 0;
                return string.Empty;
            }
            if (string.Equals(command, "GATHER", StringComparison.OrdinalIgnoreCase))
            {
                if (_bufferWords == 0)
                {
                    return "\aERR003\r\n";
                }
                _gathering = true;
                return string.Empty;
            }

            if (ListGather.IsMatch(command))
            {
                return "\aERR003\r\n";
            }

            Match read = ReadGatherMemory.Match(command);
            if (!read.Success)
            {
                return null;
            }
            int first = Convert.ToInt32(read.Groups[1].Value, 16) - (RotaryTop - _bufferWords);
            int length = int.Parse(read.Groups[2].Value, CultureInfo.InvariantCulture);
            if (_bufferWords == 0 || first < 0 || first + length > _bufferWords)
            {
                return "\aERR003\r\n";
            }
            StringBuilder page = new StringBuilder();
            for (int i = 0; i < length; i++)
            {
                if (i > 0)
                {
                    page.Append(i % 16 == 0 ? "\r\n" : " ");
                }
                page.Append(_gatherBuffer[first + i]);
            }
            page.Append("\r\n");
            string listing = page.ToString();
            return GatherPageTransform != null ? GatherPageTransform(listing) : listing;
        }

        // What the rotary buffer commands do, and what the port does with a command while the rotary
        // buffers are open. Null when the command is neither.
        private string AnswerRotary(string command)
        {
            Match define = DefineRot.Match(command);
            if (define.Success)
            {
                int words = int.Parse(define.Groups[1].Value, CultureInfo.InvariantCulture);
                if (_bufferWords > 0 || words < 2 || HasRotaryBelow(_addressed))
                {
                    return "\aERR003\r\n";
                }

                RotaryBuffer replaced;
                if (_rotary.TryGetValue(_addressed, out replaced))
                {
                    _rotary.Remove(_addressed);
                    _freeWords += replaced.Words;
                }
                _rotary[_addressed] = new RotaryBuffer(words, RotaryTop - words);
                _freeWords -= words;
                return string.Empty;
            }

            if (DeleteRot.IsMatch(command))
            {
                RotaryBuffer buffer;
                if (_rotaryOpen || _bufferWords > 0 || !_rotary.TryGetValue(_addressed, out buffer) || HasRotaryBelow(_addressed))
                {
                    return "\aERR003\r\n";
                }
                if (buffer.Live)
                {
                    return "\aERR001\r\n";
                }
                _rotary.Remove(_addressed);
                _freeWords += buffer.Words;
                return string.Empty;
            }

            if (!_rotaryOpen)
            {
                if (OpenRot.IsMatch(command))
                {
                    _rotaryOpen = true;
                }
                else if (string.Equals(command, "B0", StringComparison.OrdinalIgnoreCase))
                {
                    _pointed.Add(_addressed);
                }
                return null;
            }

            RotaryBuffer target;
            bool hasBuffer = _rotary.TryGetValue(_addressed, out target);
            if (string.Equals(command, "PR", StringComparison.OrdinalIgnoreCase))
            {
                int left = hasBuffer ? target.Stored.Count - target.Calculated : 0;
                return left.ToString(CultureInfo.InvariantCulture) + "\r\n";
            }
            if (string.Equals(command, "LIST ROTARY", StringComparison.OrdinalIgnoreCase))
            {
                string listing = hasBuffer ? target.Listing() : string.Empty;
                return RotaryListingTransform != null ? RotaryListingTransform(listing) : listing;
            }
            if (!hasBuffer || !IsProgramLine(command))
            {
                return null;
            }

            return target.TryStore(command, LineWords(command)) ? string.Empty : "\aERR006\r\n";
        }

        /// <summary>
        /// What &lt;n??&gt; reports of the addressed coordinate system, as eighteen hexadecimal characters
        /// of three words: Running Program is bit 0 of the first, Run-Time Error bit 22, Rotary Buffer
        /// Request bit 16, and In Position bit 17 of the second.
        /// </summary>
        private string AnswerStatus()
        {
            int first = 0x280030 | (_executing.Contains(_addressed) ? 1 : 0);
            RotaryBuffer buffer;
            bool linesAhead = _rotary.TryGetValue(_addressed, out buffer) && buffer.Stored.Count > buffer.Calculated;
            int second = (RuntimeErrorWord != 0 ? 0x400000 : 0)
                | (linesAhead ? 0x010000 : 0)
                | (IsInPosition() ? 0x020000 : 0);
            return first.ToString("X6", CultureInfo.InvariantCulture)
                + second.ToString("X6", CultureInfo.InvariantCulture)
                + "000000\r\n";
        }

        private bool IsInPosition()
        {
            string flags;
            string[] tokens = _service.VariableResponses.TryGetValue("M137 M237 M140 M240", out flags)
                ? flags.Split(' ')
                : new string[0];
            int[] values = new int[4];
            for (int i = 0; i < values.Length; i++)
            {
                int.TryParse(tokens.Length == 4 ? tokens[i] : "x", NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]);
            }
            return tokens.Length == 4 && values[0] == 0 && values[1] == 0 && values[2] != 0 && values[3] != 0;
        }

        private string AnswerRotaryPointers(char register)
        {
            RotaryBuffer buffer;
            if (!_rotary.TryGetValue(1, out buffer))
            {
                return RotaryTop.ToString("X6", CultureInfo.InvariantCulture) + "\r\n";
            }
            int word = buffer.Start + (register == 'X' ? 0 : buffer.Pointer);
            return word.ToString("X6", CultureInfo.InvariantCulture) + "\r\n";
        }

        // The run-time error word of the coordinate system an address of the form Y:$0020xx belongs to.
        private string AnswerErrorWord(int address)
        {
            int system = (address - 0x002014) / 0x80 + 1;
            return address >= 0x002014 && system >= 1 && system <= 16 && RuntimeErrorWord != 0 && system == _addressed
                ? RuntimeErrorWord.ToString("X6", CultureInfo.InvariantCulture) + "\r\n"
                : "000000\r\n";
        }

        // What #1P #2P reports for the motor, times I108 * 32.
        private string AnswerPositionRegister(char register, int address)
        {
            string reported;
            string[] positions = _service.VariableResponses.TryGetValue("#1P #2P", out reported)
                ? reported.Split(new[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                : new string[0];
            int motor = (address - ActualPositionRegister) / MotorStride;
            double counts = 0.0;
            if (positions.Length > motor)
            {
                double.TryParse(positions[motor], NumberStyles.Float, CultureInfo.InvariantCulture, out counts);
            }

            long word = (long)Math.Round(counts * PositionUnitsPerCount) & 0xFFFFFFFFFFFFL;
            if (register == 'L')
            {
                return word.ToString("X12", CultureInfo.InvariantCulture) + "\r\n";
            }
            long half = register == 'X' ? (word >> 24) & 0xFFFFFF : word & 0xFFFFFF;
            return half.ToString("X6", CultureInfo.InvariantCulture) + "\r\n";
        }

        private bool HasRotaryBelow(int coordinateSystem)
        {
            foreach (int defined in _rotary.Keys)
            {
                if (defined < coordinateSystem)
                {
                    return true;
                }
            }
            return false;
        }

        // What PMAC keeps in an open motion program buffer: the statements, a read of an M-variable,
        // which it takes as a call of an M-code subroutine, an assignment, and B0, a move of the B axis
        // once the buffers are open (SRM; User Manual p.50).
        private static bool IsProgramLine(string command)
        {
            if (VariableCommand.IsMatch(command) || string.Equals(command, "B0", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string[] tokens = command.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
            {
                return false;
            }
            if (tokens.Length % 2 == 0)
            {
                bool move = true;
                for (int i = 0; i < tokens.Length && move; i += 2)
                {
                    move = tokens[i].Length == 1 && tokens[i][0] >= 'A' && tokens[i][0] <= 'Z' && Value.IsMatch(tokens[i + 1]);
                }
                if (move)
                {
                    return true;
                }
            }
            return tokens.Length <= 2 && (StatementKeywords.Contains(tokens[0]) || KeywordWithAxes.IsMatch(tokens[0]));
        }

        // INC(R), ABS and FRAX(X,Y) as the emitter writes them.
        private static readonly Regex KeywordWithAxes = new Regex(@"^(INC|ABS|FRAX)\([A-Z,]+\)$", RegexOptions.Compiled);

        private static int LineWords(string line)
        {
            int words = Math.Max(1, Number.Matches(line).Count);
            return line.StartsWith("NORMAL", StringComparison.OrdinalIgnoreCase) ? words + 1 : words;
        }

        public List<string> GetProgram(int number)
        {
            List<string> lines;
            return _programs.TryGetValue(number, out lines) ? lines : null;
        }

        public void SetProgram(int number, params string[] lines)
        {
            _programs[number] = new List<string>(lines);
        }

        public bool IsRotaryOpen
        {
            get { return _rotaryOpen; }
        }

        /// <summary>Words of the rotary buffer a coordinate system has; 0 when it has none.</summary>
        public int RotaryWords(int coordinateSystem)
        {
            RotaryBuffer buffer;
            return _rotary.TryGetValue(coordinateSystem, out buffer) ? buffer.Words : 0;
        }

        /// <summary>Words of the rotary buffer that hold lines the coordinate system has not executed.</summary>
        public int RotaryWordsInUse(int coordinateSystem)
        {
            RotaryBuffer buffer;
            return _rotary.TryGetValue(coordinateSystem, out buffer) ? buffer.WordsInUse : 0;
        }

        /// <summary>
        /// The lines of the turn of the rotary buffer of a coordinate system that lies from its start to
        /// its storage pointer, in the order stored: the latest lines, as LIST ROTARY reports them.
        /// </summary>
        public IReadOnlyList<string> RotaryLines(int coordinateSystem)
        {
            RotaryBuffer buffer;
            if (!_rotary.TryGetValue(coordinateSystem, out buffer))
            {
                return new string[0];
            }
            return buffer.Texts();
        }

        /// <summary>Words the storage pointer of the first coordinate system's rotary buffer lies beyond its start.</summary>
        public int RotaryPointerWords()
        {
            RotaryBuffer buffer;
            return _rotary.TryGetValue(1, out buffer) ? buffer.Pointer : 0;
        }

        /// <summary>True once R started the rotary program of a coordinate system, until A.</summary>
        public bool IsRotaryProgramLive(int coordinateSystem)
        {
            RotaryBuffer buffer;
            return _rotary.TryGetValue(coordinateSystem, out buffer) && buffer.Live;
        }

        /// <summary>Lines of the rotary buffer of a coordinate system the controller has calculated so far.</summary>
        public int RotaryLinesCalculated(int coordinateSystem)
        {
            RotaryBuffer buffer;
            return _rotary.TryGetValue(coordinateSystem, out buffer) ? buffer.Calculated : 0;
        }

        /// <summary>Lets the controller calculate count of the lines it holds, which frees their words.</summary>
        public void CalculateRotaryLines(int coordinateSystem, int count)
        {
            _rotary[coordinateSystem].Calculate(count);
        }

        // A rotary buffer as a ring of Words - 1 slots. Every line ever stored is kept in Stored, in order,
        // so that the ones calculated can be counted off however a turn of the buffer wrote over earlier
        // ones; Owner says for each slot which line lies there. The lines not yet calculated hold their
        // words; the storage pointer stands on the next free slot, or on the last word of the buffer when
        // they are all taken, and a line that does not fit before that word starts at slot 0.
        private sealed class RotaryBuffer
        {
            public readonly int Words;
            public readonly int Start;

            // Every line stored, in the order stored, written-over ones included.
            public readonly List<StoredLine> Stored = new List<StoredLine>();
            public readonly int[] Owner;
            public int Calculated;
            public int WordsInUse;
            public int Pointer;
            public bool Live;

            public RotaryBuffer(int words, int start)
            {
                Words = words;
                Start = start;
                Owner = new int[words];
                for (int slot = 0; slot < Owner.Length; slot++)
                {
                    Owner[slot] = -1;
                }
            }

            private int Slots
            {
                get { return Words - 1; }
            }

            public bool TryStore(string text, int words)
            {
                if (WordsInUse + words > Slots)
                {
                    return false;
                }

                int slot = Pointer == Slots || Pointer + words > Slots ? 0 : Pointer;
                for (int i = 0; i < words; i++)
                {
                    Owner[slot + i] = Stored.Count;
                }
                Stored.Add(new StoredLine(text, slot, words));
                Pointer = slot + words;
                WordsInUse += words;
                return true;
            }

            /// <summary>Calculates count lines from where the controller left off, which frees their words.</summary>
            public void Calculate(int count)
            {
                while (count-- > 0 && Calculated < Stored.Count)
                {
                    WordsInUse -= Stored[Calculated].Words;
                    Calculated++;
                }
            }

            /// <summary>The lines that lie from the start of the buffer up to the storage pointer, in the order they lie.</summary>
            public List<StoredLine> Turn()
            {
                List<StoredLine> turn = new List<StoredLine>();
                int last = -1;
                for (int slot = 0; slot < Pointer; slot++)
                {
                    if (Owner[slot] >= 0 && Owner[slot] != last)
                    {
                        turn.Add(Stored[Owner[slot]]);
                        last = Owner[slot];
                    }
                }
                return turn;
            }

            public List<string> Texts()
            {
                List<string> texts = new List<string>();
                foreach (StoredLine line in Turn())
                {
                    texts.Add(line.Text);
                }
                return texts;
            }

            /// <summary>LIST ROTARY: the lines of the turn of the buffer, in short form and packed as a listing of the Clipper.</summary>
            public string Listing()
            {
                StringBuilder listing = new StringBuilder();
                foreach (StoredLine line in Turn())
                {
                    foreach (string token in Tokens(line.Text))
                    {
                        listing.Append(token);
                    }
                    listing.Append('\n');
                }
                return listing.ToString();
            }
        }

        private struct StoredLine
        {
            public readonly string Text;
            public readonly int Start;
            public readonly int Words;

            public StoredLine(string text, int start, int words)
            {
                Text = text;
                Start = start;
                Words = words;
            }
        }

        private string Handle(string command)
        {
            if (command == RejectedStatement)
            {
                return "\aERR003\r\n";
            }

            // &n addresses a coordinate system for the commands that follow on the port.
            if (_entry == null)
            {
                Match address = CoordinateSystemPrefix.Match(command);
                if (address.Success)
                {
                    _addressed = int.Parse(address.Groups[1].Value, CultureInfo.InvariantCulture);
                    command = address.Groups[2].Value;
                    if (command.Length == 0)
                    {
                        return string.Empty;
                    }
                }
            }

            Match open = OpenProgPattern.Match(command);
            if (open.Success)
            {
                if (_rotaryOpen)
                {
                    return "\aERR007\r\n";
                }
                _entryNumber = int.Parse(open.Groups[1].Value, CultureInfo.InvariantCulture);
                _entry = new List<string>();
                _entryStatements = 0;
                return string.Empty;
            }

            if (string.Equals(command, "CLOSE", StringComparison.OrdinalIgnoreCase))
            {
                if (_entry != null)
                {
                    _entry.Add("RETURN");
                    _programs[_entryNumber] = _entry;
                    _entry = null;
                }

                // For a rotary buffer CLOSE appends the RETURN that ends its program, which takes none of
                // its words: the pointer stays and LIST ROTARY does not show it.
                _rotaryOpen = false;
                return string.Empty;
            }

            if (_entry != null)
            {
                _entry.Add(command);
                _entryStatements++;
                string intruder;
                if (Intruders.TryGetValue(_entryStatements, out intruder))
                {
                    _entry.Add(intruder);
                }
                return string.Empty;
            }

            string rotary = AnswerRotary(command);
            if (rotary != null)
            {
                return rotary;
            }

            // With no PROG being entered these are on-line commands; R starts the rotary program the
            // coordinate system was pointed at, open or closed, and A ends whatever program is executing.
            if (string.Equals(command, "??", StringComparison.OrdinalIgnoreCase))
            {
                return AnswerStatus();
            }
            Match rotaryPointer = RotaryPointerRead.Match(command);
            if (rotaryPointer.Success)
            {
                return AnswerRotaryPointers(rotaryPointer.Groups[1].Value[0]);
            }
            Match positionRegister = PositionRegisterRead.Match(command);
            if (positionRegister.Success)
            {
                return AnswerPositionRegister(
                    positionRegister.Groups[1].Value.ToUpperInvariant()[0],
                    Convert.ToInt32(positionRegister.Groups[2].Value, 16));
            }
            Match errorWord = RuntimeErrorWordRead.Match(command);
            if (errorWord.Success)
            {
                return AnswerErrorWord(Convert.ToInt32(errorWord.Groups[1].Value, 16));
            }
            if (string.Equals(command, "A", StringComparison.OrdinalIgnoreCase))
            {
                _executing.Remove(_addressed);
                RotaryBuffer ended;
                if (_rotary.TryGetValue(_addressed, out ended))
                {
                    ended.Live = false;
                }
                return string.Empty;
            }
            if (string.Equals(command, "R", StringComparison.OrdinalIgnoreCase))
            {
                RotaryBuffer started;
                if (_pointed.Contains(_addressed) && _rotary.TryGetValue(_addressed, out started))
                {
                    started.Live = true;
                }
                _executing.Add(_addressed);
                return string.Empty;
            }
            if (RunProgramPattern.IsMatch(command))
            {
                _executing.Add(_addressed);
                return string.Empty;
            }

            string gather = AnswerGather(command);
            if (gather != null)
            {
                return gather;
            }

            Match select = RapidSpeedSelectWrite.Match(command);
            if (select.Success)
            {
                if (!IgnoresRapidSpeedSelectWrites)
                {
                    WriteRapidSpeedSelect(
                        int.Parse(select.Groups[1].Value, CultureInfo.InvariantCulture),
                        double.Parse(select.Groups[2].Value, CultureInfo.InvariantCulture));
                }
                return string.Empty;
            }

            Match table = ReadTablePattern.Match(command);
            if (table.Success)
            {
                return ProgramTable(
                    Convert.ToInt32(table.Groups[1].Value, 16) - TableAddress,
                    int.Parse(table.Groups[2].Value, CultureInfo.InvariantCulture));
            }

            Match list = ListProgPattern.Match(command);
            if (!list.Success)
            {
                return string.Empty;
            }

            if (ListErrorReply != null)
            {
                return ListErrorReply;
            }

            List<string> lines = GetProgram(int.Parse(list.Groups[1].Value, CultureInfo.InvariantCulture));
            if (lines == null)
            {
                return "\aERR003\r\n";
            }
            string page = Listing(
                lines,
                int.Parse(list.Groups[2].Value, CultureInfo.InvariantCulture),
                int.Parse(list.Groups[3].Value, CultureInfo.InvariantCulture));
            if (page == null)
            {
                return "\aERR003\r\n";
            }
            return ListingTransform != null ? ListingTransform(page) : page;
        }

        // A statement takes one word per token. A start inside a statement lists that statement from
        // its first word, the length counts words from there, and the statement that runs past the page
        // end is listed with the tokens that fit.
        private static string Listing(List<string> lines, int start, int length)
        {
            int address = 0;
            int first = 0;
            while (first < lines.Count)
            {
                string[] opening = Tokens(lines[first]);
                if (address + opening.Length > start)
                {
                    break;
                }
                address += opening.Length;
                first++;
            }
            if (first == lines.Count)
            {
                return null;
            }

            int end = address + length;
            StringBuilder page = new StringBuilder();
            for (int i = first; i < lines.Count; i++)
            {
                string[] tokens = Tokens(lines[i]);
                if (address >= end)
                {
                    break;
                }
                page.Append(address.ToString(CultureInfo.InvariantCulture)).Append(':');
                for (int token = 0; token < tokens.Length && address + token < end; token++)
                {
                    page.Append(tokens[token]);
                }
                page.Append('\n');
                address += tokens.Length;
            }
            return page.ToString();
        }

        private static string[] Tokens(string statement)
        {
            return Abbreviate(statement).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static string Abbreviate(string line)
        {
            return LongKeyword.Replace(line, match => ShortForms[match.Value]);
        }

        private void WriteRapidSpeedSelect(int motor, double value)
        {
            string current;
            string[] tokens = _service.VariableResponses.TryGetValue(RapidSpeedSelectQuery, out current)
                ? current.Split(' ')
                : new string[0];
            double[] pair = { 0.0, 0.0 };
            for (int i = 0; i < pair.Length; i++)
            {
                double parsed;
                if (i < tokens.Length && double.TryParse(tokens[i], NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                {
                    pair[i] = parsed;
                }
            }
            pair[motor - 1] = value;
            _service.VariableResponses[RapidSpeedSelectQuery] =
                pair[0].ToString("0.###", CultureInfo.InvariantCulture) + " " + pair[1].ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>Words <paramref name="first"/> to <paramref name="count"/> of the table: FF and the program number for a stored program, 000000 otherwise.</summary>
        private string ProgramTable(int first, int count)
        {
            List<int> stored = new List<int>();
            foreach (KeyValuePair<int, List<string>> program in _programs)
            {
                if (program.Value.Count > 0)
                {
                    stored.Add(program.Key);
                }
            }

            StringBuilder table = new StringBuilder();
            for (int i = first; i < first + count; i++)
            {
                if (i > first)
                {
                    table.Append(i % 16 == 0 ? "\r\n" : " ");
                }
                table.Append(i < stored.Count
                    ? "FF" + stored[i].ToString("X4", CultureInfo.InvariantCulture)
                    : "000000");
            }
            return table.ToString();
        }
    }

    /// <summary>Presets for the variable reads the executor and installer make before moving anything.</summary>
    internal static class FakeStage
    {
        public static void SetStage(FakePmacService service, double xMm, double yMm)
        {
            service.IsConnected = true;
            service.VariableResponses["#1P #2P"] = Format(xMm * StageBounds.CountsPerMm, yMm * StageBounds.CountsPerMm);
            service.VariableResponses["M145 M245"] = "1 1";
            service.VariableResponses["M137 M237 M140 M240"] = "0 0 1 1";
            service.VariableResponses["I113 I114 I213 I214"] = "260000 -118000 160000 -49000";
            // The Clipper keeps the rapid-speed selectors at 0/0 (2026-12-15).
            service.VariableResponses["I190 I290"] = "0 0";
        }

        public static void SetPosition(FakePmacService service, double xMm, double yMm)
        {
            service.VariableResponses["#1P #2P"] = Format(xMm * StageBounds.CountsPerMm, yMm * StageBounds.CountsPerMm);
        }

        public static void SetMoving(FakePmacService service, bool moving)
        {
            service.VariableResponses["M137 M237 M140 M240"] = moving ? "1 1 0 0" : "0 0 1 1";
        }

        private static string Format(double xCounts, double yCounts)
        {
            return xCounts.ToString("0.####", CultureInfo.InvariantCulture)
                + " " + yCounts.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
