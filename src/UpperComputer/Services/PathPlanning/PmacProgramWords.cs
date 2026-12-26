using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>
    /// The long words a statement takes in the controller's program memory, as the listings of the Clipper
    /// (2026-12-16) show: a value is a word (X1000 Y2000 two, X1000:5 Y2000:0 four), NORMAL K-1 is two, a
    /// keyword alone or with one number is one. A statement of any other form, such as one with an
    /// expression, has no size this knows. A rotary program buffer counts the same way (Clipper,
    /// 2026-12-25: a DWELL line is one word, a line of an assignment to a P-variable three).
    /// </summary>
    internal static class PmacProgramWords
    {
        private static readonly Regex Number = new Regex(@"^[-+]?\d+(?:\.\d+)?$", RegexOptions.Compiled);
        private static readonly Regex Keyword = new Regex(@"^[A-Z][A-Z0-9]*(?:\([A-Z,]+\))?$", RegexOptions.Compiled);

        internal static bool TryCount(string statement, out int words)
        {
            words = 0;
            if (string.IsNullOrWhiteSpace(statement))
            {
                return false;
            }

            string[] tokens = statement.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (IsAxis(tokens[0]))
            {
                return TryCountMove(tokens, out words);
            }

            if (!Keyword.IsMatch(tokens[0]))
            {
                return false;
            }

            if (tokens.Length == 1 || (tokens.Length == 2 && Number.IsMatch(tokens[1])))
            {
                words = 1;
                return true;
            }

            if (tokens.Length == 2 && tokens[0] == "NORMAL" && tokens[1] == "K-1")
            {
                words = 2;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Words every statement of a program body takes, when each is of a form this knows; false when
        /// one is not.
        /// </summary>
        internal static bool TryCountAll(IReadOnlyList<ProgramStatement> statements, out int words)
        {
            words = 0;
            for (int i = 0; i < statements.Count; i++)
            {
                int wordsOfStatement;
                if (!TryCount(statements[i].Text, out wordsOfStatement))
                {
                    return false;
                }
                words += wordsOfStatement;
            }
            return true;
        }

        private static bool TryCountMove(string[] tokens, out int words)
        {
            words = 0;
            if (tokens.Length % 2 != 0)
            {
                return false;
            }

            for (int i = 0; i < tokens.Length; i += 2)
            {
                if (!IsAxis(tokens[i]))
                {
                    return false;
                }

                string[] values = tokens[i + 1].Split(':');
                if (values.Length > 2)
                {
                    return false;
                }
                for (int v = 0; v < values.Length; v++)
                {
                    if (!Number.IsMatch(values[v]))
                    {
                        return false;
                    }
                }
                words += values.Length;
            }
            return true;
        }

        private static bool IsAxis(string token)
        {
            return token.Length == 1 && token[0] >= 'A' && token[0] <= 'Z';
        }
    }
}
