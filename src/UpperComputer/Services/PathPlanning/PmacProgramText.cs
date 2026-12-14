using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>One executable line of a PMAC program text. Blank lines and comment lines are not statements.</summary>
    public sealed class ProgramStatement
    {
        public int LineNumber { get; }
        public string Text { get; }

        public ProgramStatement(int lineNumber, string text)
        {
            LineNumber = lineNumber;
            Text = text;
        }
    }

    /// <summary>Statement layout of a program text: what is sent ahead of the buffer, and what the buffer stores.</summary>
    public sealed class ProgramStructure
    {
        public bool IsValid { get; }
        public string Error { get; }
        public IReadOnlyList<ProgramStatement> Statements { get; }

        /// <summary>Index of the OPEN PROG statement within Statements, or -1 when the text has none.</summary>
        public int OpenIndex { get; }
        public int ProgramNumber { get; }
        public int CoordinateSystem { get; }

        /// <summary>Statements PMAC keeps in the program buffer: those after OPEN PROG, up to the CLOSE that ends them.</summary>
        public IReadOnlyList<ProgramStatement> Body { get; }

        private ProgramStructure(
            bool isValid,
            string error,
            IReadOnlyList<ProgramStatement> statements,
            int openIndex,
            int programNumber,
            int coordinateSystem,
            IReadOnlyList<ProgramStatement> body)
        {
            IsValid = isValid;
            Error = error;
            Statements = statements;
            OpenIndex = openIndex;
            ProgramNumber = programNumber;
            CoordinateSystem = coordinateSystem;
            Body = body;
        }

        internal static ProgramStructure Invalid(IReadOnlyList<ProgramStatement> statements, string error)
        {
            return new ProgramStructure(false, error, statements, -1, 0, 1, new ProgramStatement[0]);
        }

        internal static ProgramStructure Valid(
            IReadOnlyList<ProgramStatement> statements,
            int openIndex,
            int programNumber,
            int coordinateSystem,
            IReadOnlyList<ProgramStatement> body)
        {
            return new ProgramStructure(true, null, statements, openIndex, programNumber, coordinateSystem, body);
        }
    }

    /// <summary>Statement extraction and whitespace-insensitive comparison for PMAC program text and its LIST read-back.</summary>
    public static class PmacProgramText
    {
        private static readonly Regex OpenProgPattern = new Regex(
            @"^OPEN\s+PROG\s+(\d+)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex CoordinateSystemPattern = new Regex(
            @"^&(\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static List<ProgramStatement> CollectStatements(string programText)
        {
            List<ProgramStatement> statements = new List<ProgramStatement>();
            if (string.IsNullOrEmpty(programText))
            {
                return statements;
            }

            string[] lines = programText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                string text = lines[i].Trim();
                if (text.Length == 0 || text[0] == ';')
                {
                    continue;
                }
                statements.Add(new ProgramStatement(i + 1, text));
            }
            return statements;
        }

        public static ProgramStructure Parse(string programText)
        {
            List<ProgramStatement> statements = CollectStatements(programText);
            int openIndex = -1;
            int programNumber = 0;
            for (int i = 0; i < statements.Count; i++)
            {
                Match open = OpenProgPattern.Match(statements[i].Text);
                if (open.Success)
                {
                    openIndex = i;
                    programNumber = int.Parse(open.Groups[1].Value, CultureInfo.InvariantCulture);
                    break;
                }
            }

            if (openIndex < 0)
            {
                return ProgramStructure.Invalid(statements, "程序文本缺少 OPEN PROG n 语句");
            }

            int closeIndex = -1;
            int coordinateSystem = 1;
            for (int i = 0; i < statements.Count; i++)
            {
                string text = statements[i].Text;
                if (i > openIndex)
                {
                    if (string.Equals(text, "CLOSE", StringComparison.OrdinalIgnoreCase))
                    {
                        closeIndex = i;
                        break;
                    }
                }
                else if (i < openIndex)
                {
                    Match selected = CoordinateSystemPattern.Match(text);
                    if (selected.Success)
                    {
                        coordinateSystem = int.Parse(selected.Groups[1].Value, CultureInfo.InvariantCulture);
                    }
                }
            }

            if (closeIndex < 0)
            {
                return ProgramStructure.Invalid(statements, "程序文本在 OPEN PROG 之后没有 CLOSE");
            }

            return ProgramStructure.Valid(
                statements,
                openIndex,
                programNumber,
                coordinateSystem,
                statements.GetRange(openIndex + 1, closeIndex - openIndex - 1));
        }

        /// <summary>Removes whitespace and control characters and upper-cases, so layout differences between sent and listed text do not count.</summary>
        public static string Canonicalize(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            StringBuilder canonical = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (!char.IsWhiteSpace(ch) && !char.IsControl(ch))
                {
                    canonical.Append(char.ToUpperInvariant(ch));
                }
            }
            return canonical.ToString();
        }

        public static string CanonicalBody(ProgramStructure structure)
        {
            StringBuilder canonical = new StringBuilder();
            for (int i = 0; i < structure.Body.Count; i++)
            {
                canonical.Append(Canonicalize(structure.Body[i].Text));
            }
            return canonical.ToString();
        }

        public static int CountLines(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            int count = 0;
            string[] lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Trim().Length > 0)
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>Names the sent statement where a read-back first differs from what was downloaded.</summary>
        public static string DescribeMismatch(string expectedCanonical, string actualCanonical, IReadOnlyList<ProgramStatement> body)
        {
            if (actualCanonical.Length == 0)
            {
                return "回读内容为空，控制器没有保存下载的程序";
            }

            int firstDifference = 0;
            while (firstDifference < expectedCanonical.Length
                && firstDifference < actualCanonical.Length
                && expectedCanonical[firstDifference] == actualCanonical[firstDifference])
            {
                firstDifference++;
            }

            int consumed = 0;
            for (int i = 0; i < body.Count; i++)
            {
                string canonical = Canonicalize(body[i].Text);
                if (firstDifference < consumed + canonical.Length)
                {
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "回读内容与下载内容不一致，自第 {0} 个语句「{1}」起：应为 {2}，实为 {3}",
                        i + 1,
                        body[i].Text,
                        Excerpt(expectedCanonical, firstDifference),
                        Excerpt(actualCanonical, firstDifference));
                }
                consumed += canonical.Length;
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                "回读内容比下载内容多出：{0}",
                Excerpt(actualCanonical, firstDifference));
        }

        private static string Excerpt(string canonical, int from)
        {
            if (from >= canonical.Length)
            {
                return "（结束）";
            }
            return "…" + canonical.Substring(from, Math.Min(24, canonical.Length - from)) + "…";
        }
    }
}
