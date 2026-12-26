using System.Collections.Generic;
using System.Globalization;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>
    /// Which lines of a program go into the rotary buffer next, so that it holds as much of the program
    /// as its words take and never more. PR reports by lines how many of the lines sent the controller
    /// has not calculated; the lines run in order, so those are the last ones sent, and their words are
    /// what the buffer still holds. PMAC frees the words of a line once it is calculated, long before it
    /// is executed, and lets its storage pointer wrap over calculated lines (Clipper, 2026-12-25).
    /// </summary>
    internal sealed class PmacRotaryFeeder
    {
        private readonly IReadOnlyList<ProgramStatement> _lines;
        private readonly int[] _words;
        private readonly int _usableWords;
        private readonly int _totalWords;
        private int _bufferedWords;
        private int _takenLine = -1;

        private PmacRotaryFeeder(IReadOnlyList<ProgramStatement> lines, int[] words, int usableWords)
        {
            _lines = lines;
            _words = words;
            _usableWords = usableWords;
            foreach (int wordsOfLine in words)
            {
                _totalWords += wordsOfLine;
            }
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

        /// <summary>Lines sent of which the controller has let go, which is when it has calculated them.</summary>
        internal int CalculatedCount
        {
            get;
            private set;
        }

        /// <summary>Words of the lines sent whose words the buffer still holds.</summary>
        internal int BufferedWords
        {
            get { return _bufferedWords; }
        }

        /// <summary>Words of every line sent so far, by the count of <see cref="PmacProgramWords"/>.</summary>
        internal int SentWords
        {
            get;
            private set;
        }

        /// <summary>Words the whole program takes, by the count of <see cref="PmacProgramWords"/>.</summary>
        internal int TotalWords
        {
            get { return _totalWords; }
        }

        internal bool AllSent
        {
            get { return SentCount == LineCount; }
        }

        /// <summary>
        /// At the last <see cref="Observe"/> everything sent was calculated although lines had been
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

                // A line no longer than the reserve keeps the preload away from the end of the buffer, so the
                // storage pointer does not skip to its start: Verify relies on that when it counts the preload.
                if (words[i] > usableWords || words[i] > PmacRotaryBuffer.ReserveWords)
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

        /// <summary>The line with this number among those sent, the first being 0.</summary>
        internal ProgramStatement SentLine(int index)
        {
            return _lines[index];
        }

        /// <summary>
        /// Takes what PR answered: how many of the lines sent are still to be calculated. Null, or why
        /// that cannot be true of the lines this feeder sent.
        /// </summary>
        internal string Observe(int remainingLines)
        {
            int calculated = SentCount - remainingLines;
            if (calculated < 0)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "rotary 缓冲区里有 {0} 行尚未计算，比已送入的 {1} 行还多：有别的客户端的命令被存进了缓冲区，或 PR 的计数与送入的行不一致",
                    remainingLines,
                    SentCount);
            }
            if (calculated < CalculatedCount)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "rotary 缓冲区里尚未计算的行数增至 {0}，而已送入 {1} 行、已算过 {2} 行：PR 的计数与送入的行不一致",
                    remainingLines,
                    SentCount,
                    CalculatedCount);
            }

            for (int i = CalculatedCount; i < calculated; i++)
            {
                _bufferedWords -= _words[i];
            }
            CalculatedCount = calculated;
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
            SentWords += _words[_takenLine];
            SentCount++;
            _takenLine = -1;
        }
    }
}
