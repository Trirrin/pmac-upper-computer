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
    /// entry while a buffer is open, CLOSE, the paged LIST PROG of PmacListingReader, and the program table
    /// read by PmacProgramDirectory. Follows the Clipper as measured on 2026-12-15 and 2026-12-16 (I9 = 2):
    /// a PROG that does not exist, and a page that starts past the last word of one, are refused with ERR003;
    /// keywords are reported in short form and the tokens of a statement packed without spaces; CLOSE stores
    /// a closing RETURN; and a command that reaches the controller while a buffer is open is kept in the
    /// program.
    /// </summary>
    internal sealed class FakePmacController
    {
        private const int TableAddress = 0x003000;

        // One transfer block holds 1400 characters. A longer reply is cut, or loses characters on the
        // way while still reporting the end of the transmission (Clipper, 2026-12-15 and 2026-12-16).
        private const int TransferBlockCharacters = 1400;

        private static readonly Regex OpenProgPattern = new Regex(@"^OPEN PROG (\d+)", RegexOptions.IgnoreCase);
        private static readonly Regex ListProgPattern = new Regex(@"^LIST PROG (\d+),(\d+),(\d+)$", RegexOptions.IgnoreCase);
        private static readonly Regex ReadTablePattern = new Regex(@"^RHX:\$([0-9A-F]{6}),(\d+)$", RegexOptions.IgnoreCase);
        private static readonly Regex LongKeyword = new Regex(@"\b(LINEAR|RAPID|DWELL|CIRCLE1|CIRCLE2|RETURN|NORMAL)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RapidSpeedSelectWrite = new Regex(@"^I([12])90=([-+0-9.]+)$", RegexOptions.IgnoreCase);
        private const string RapidSpeedSelectQuery = "I190 I290";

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

        // The servo counter, which every sample holds and which advances by I5049 with each; it starts
        // where a Clipper was on 2026-12-22.
        private int _servoCounter = 0x38153A;

        /// <summary>Words of buffer memory free while no gather buffer is defined; 6329 as on the Clipper.</summary>
        public int FreeWords
        {
            get { return _freeWords + _bufferWords; }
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
                int bufferStart = TopOfFreeMemory - _bufferWords;
                int word = _bufferWords == 0
                    ? TopOfFreeMemory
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
            int first = Convert.ToInt32(read.Groups[1].Value, 16) - (TopOfFreeMemory - _bufferWords);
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

        public List<string> GetProgram(int number)
        {
            List<string> lines;
            return _programs.TryGetValue(number, out lines) ? lines : null;
        }

        public void SetProgram(int number, params string[] lines)
        {
            _programs[number] = new List<string>(lines);
        }

        private string Handle(string command)
        {
            if (command == RejectedStatement)
            {
                return "\aERR003\r\n";
            }

            Match open = OpenProgPattern.Match(command);
            if (open.Success)
            {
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
