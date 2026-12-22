using System.Collections.Generic;
using System.Globalization;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>
    /// Which lines of a program go into the rotary buffer next, so that it holds as much of the program
    /// as its words take and never more. PR reports by lines how many of the lines sent the controller
    /// has not executed; the lines run in order, so those are the last ones sent, and their words are
    /// what the buffer holds.
    /// </summary>
    internal sealed class PmacRotaryFeeder
    {
        private readonly IReadOnlyList<ProgramStatement> _lines;
        private readonly int[] _words;
        private readonly int _usableWords;
        private int _bufferedWords;
        private int _takenLine = -1;

        private PmacRotaryFeeder(IReadOnlyList<ProgramStatement> lines, int[] words, int usableWords)
        {
            _lines = lines;
            _words = words;
            _usableWords = usableWords;
        }

        internal int LineCount
        {
            get { return _lines.Count; }
        }

        internal int SentCount
        {
            get;
            private set;
        }

        internal int ExecutedCount
        {
            get;
            private set;
        }

        internal int BufferedWords
        {
            get { return _bufferedWords; }
        }

        internal bool AllSent
        {
            get { return SentCount == LineCount; }
        }

        /// <summary>
        /// At the last <see cref="Observe"/> nothing sent was left to execute although lines had been
        /// sent: PMAC may have suspended the program in the path.
        /// </summary>
        internal bool CaughtUp
        {
            get;
            private set;
        }

        /// <summary>
        /// Null and a feeder for the lines, or why they cannot go through a rotary buffer of
        /// <paramref name="bufferWords"/>: a line whose size is not known, or one that does not fit.
        /// </summary>
        internal static string Size(IReadOnlyList<ProgramStatement> lines, int bufferWords, out PmacRotaryFeeder feeder)
        {
            feeder = null;
            int usableWords = bufferWords - PmacRotaryBuffer.ReserveWords;
            int[] words = new int[lines.Count];
            for (int i = 0; i < lines.Count; i++)
            {
                if (!PmacProgramWords.TryCount(lines[i].Text, out words[i]))
                {
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "无法估计第 {0} 行「{1}」在控制器里占多少字，不能流式下发",
                        lines[i].LineNumber,
                        lines[i].Text);
                }
                if (words[i] > usableWords)
                {
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "rotary 缓冲区 {0} 字放不下第 {1} 行「{2}」：它占 {3} 字，另需预留 {4} 字",
                        bufferWords,
                        lines[i].LineNumber,
                        lines[i].Text,
                        words[i],
                        PmacRotaryBuffer.ReserveWords);
                }
            }
            feeder = new PmacRotaryFeeder(lines, words, usableWords);
            return null;
        }

        /// <summary>
        /// Takes what PR answered: how many of the lines sent are still to be executed. Null, or why
        /// that cannot be true of the lines this feeder sent.
        /// </summary>
        internal string Observe(int remainingLines)
        {
            int executed = SentCount - remainingLines;
            if (executed < 0)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "rotary 缓冲区里有 {0} 行尚未执行，比已送入的 {1} 行还多：有别的客户端的命令被存进了缓冲区，或 PR 的计数与送入的行不一致",
                    remainingLines,
                    SentCount);
            }
            if (executed < ExecutedCount)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "rotary 缓冲区里尚未执行的行数增至 {0}，而已送入 {1} 行、已执行 {2} 行：PR 的计数与送入的行不一致",
                    remainingLines,
                    SentCount,
                    ExecutedCount);
            }

            for (int i = ExecutedCount; i < executed; i++)
            {
                _bufferedWords -= _words[i];
            }
            ExecutedCount = executed;
            CaughtUp = remainingLines == 0 && SentCount > 0;
            return null;
        }

        /// <summary>The first line not sent that fits beside those the controller still holds; null when there is none.</summary>
        internal string Next()
        {
            bool fits = !AllSent && _bufferedWords + _words[SentCount] <= _usableWords;
            _takenLine = fits ? SentCount : -1;
            return fits ? _lines[_takenLine].Text : null;
        }

        /// <summary>The line in the program text of the line <see cref="Next"/> gave.</summary>
        internal int NextLineNumber
        {
            get { return _lines[_takenLine].LineNumber; }
        }

        /// <summary>Says that the controller stored the line <see cref="Next"/> gave.</summary>
        internal void Sent()
        {
            _bufferedWords += _words[_takenLine];
            SentCount++;
            _takenLine = -1;
        }
    }
}
