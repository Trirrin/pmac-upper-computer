using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>The motion programs stored in the controller.</summary>
    public sealed class ProgramDirectory
    {
        /// <summary>Numbers of the stored motion programs in ascending order; empty when the table was not read.</summary>
        public IReadOnlyList<int> StoredPrograms { get; }

        /// <summary>Null when the controller's program table was read; otherwise why it was not.</summary>
        public string Error { get; }

        public bool IsRead
        {
            get { return Error == null; }
        }

        private ProgramDirectory(IReadOnlyList<int> storedPrograms, string error)
        {
            StoredPrograms = storedPrograms ?? new int[0];
            Error = error;
        }

        internal static ProgramDirectory Of(IReadOnlyList<int> storedPrograms)
        {
            return new ProgramDirectory(storedPrograms, null);
        }

        internal static ProgramDirectory Unread(string error)
        {
            return new ProgramDirectory(null, error);
        }
    }

    /// <summary>
    /// Reads the controller's motion-program table (Turbo PMAC SRM, Memory and I/O Map: Program and Buffer
    /// Pointers). X:$003000-$0030DF holds up to 224 entries; the low 16 bits of an entry are the program
    /// number, the high 8 bits its entry status. No on-line command lists the stored programs otherwise,
    /// so the table is read a page at a time.
    /// </summary>
    public static class PmacProgramDirectory
    {
        public const int TableEntries = 224;

        /// <summary>Highest number OPEN PROG accepts (SRM: an integer from 1 to 32767).</summary>
        private const int MaximumProgramNumber = 32767;
        private const int TableAddress = 0x003000;

        // A reply of up to about 1400 characters always comes back whole from the Clipper; a longer one is
        // cut or loses characters (measured 2026-12-15: the whole table, 1568 characters, was correct once in
        // five reads). 56 entries make a 392-character reply.
        private const int TablePage = 56;

        private const string FailurePrefix = "读取控制器程序表失败：";

        public static ProgramDirectory Read(IPmacService service)
        {
            if (service == null || !service.IsConnected)
            {
                return ProgramDirectory.Unread("未连接控制器");
            }

            StringBuilder reply = new StringBuilder();
            for (int first = 0; first < TableEntries; first += TablePage)
            {
                string answer;
                string page = string.Format(
                    CultureInfo.InvariantCulture,
                    "RHX:${0:X6},{1}",
                    TableAddress + first,
                    Math.Min(TablePage, TableEntries - first));
                if (!service.TrySendCommand(page, out answer))
                {
                    return ProgramDirectory.Unread(FailurePrefix + PmacCommandError.Describe(answer));
                }
                reply.Append(answer).Append(' ');
            }
            return Parse(reply.ToString());
        }

        internal static ProgramDirectory Parse(string reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
            {
                return ProgramDirectory.Unread(FailurePrefix + "控制器无应答");
            }

            string[] words = reply.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length != TableEntries)
            {
                return ProgramDirectory.Unread(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}应答含 {1} 个值，应为 {2} 个",
                    FailurePrefix,
                    words.Length,
                    TableEntries));
            }

            SortedSet<int> stored = new SortedSet<int>();
            for (int i = 0; i < words.Length; i++)
            {
                ulong value;
                if (words[i].Length > 6
                    || !ulong.TryParse(words[i], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value))
                {
                    return ProgramDirectory.Unread(string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}应答含无法解析的值「{1}」",
                        FailurePrefix,
                        words[i]));
                }

                int number = (int)(value & 0xFFFF);
                if (number >= 1 && number <= MaximumProgramNumber)
                {
                    stored.Add(number);
                }
            }
            return ProgramDirectory.Of(new List<int>(stored));
        }
    }
}
