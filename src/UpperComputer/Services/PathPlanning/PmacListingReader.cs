using System;
using System.Collections.Generic;
using System.Globalization;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>
    /// Reads the listing of a motion program a page at a time, because a reply longer than one transfer
    /// block (1400 characters) does not come back whole from the controller: the Clipper cuts it, or
    /// returns it with characters missing while reporting the end of the transmission.
    /// LIST PROG n,start,length (SRM: start and length in words of the buffer) lists every line under
    /// the word address of its statement and cuts, after the tokens that fit, the statement that runs
    /// past the page end. Every page after the first therefore asks for the address of the last line
    /// of the page before, which it brings whole. A page that brings nothing beyond that line ends the
    /// listing.
    /// </summary>
    internal static class PmacListingReader
    {
        /// <summary>
        /// Words of buffer memory asked for at a time. The programs stored on the Clipper on 2026-12-16
        /// made at most 962 characters in 64 words and held no statement longer than 16 words, so every
        /// statement fits in a page; pages of 100 words grew to 1488 characters and came back damaged.
        /// </summary>
        private const int PageWords = 64;

        /// <summary>
        /// Null when the PROG was read, and also when PMAC answered ERR003 to the first page: that is
        /// how LIST PROGRAM reports a program that does not exist (SRM), which leaves
        /// <paramref name="listed"/> empty. Otherwise why the PROG could not be read. The lines of
        /// <paramref name="listed"/> are separated by LF, as in a listing the controller sends whole.
        /// </summary>
        internal static string Read(IPmacService service, int programNumber, out string listed)
        {
            int lastAddress;
            return Read(service, programNumber, out listed, out lastAddress);
        }

        /// <summary>
        /// As the other <see cref="Read"/>, and <paramref name="lastAddress"/> is the word address of the
        /// last line of the PROG: 0 when it is empty, else a lower bound of the words it takes.
        /// </summary>
        internal static string Read(IPmacService service, int programNumber, out string listed, out int lastAddress)
        {
            listed = string.Empty;
            lastAddress = 0;
            List<string> lines = new List<string>();
            int start = 0;
            int pageNumber = 0;
            while (true)
            {
                string answer;
                pageNumber++;
                string command = string.Format(
                    CultureInfo.InvariantCulture,
                    "LIST PROG {0},{1},{2}",
                    programNumber,
                    start,
                    PageWords);
                if (!service.TrySendCommand(command, out answer))
                {
                    if (start == 0 && PmacCommandError.IsError(answer, "003"))
                    {
                        return null;
                    }
                    return Failure(programNumber, PmacCommandError.Describe(answer));
                }

                List<ListingLine> page = ParsePage(answer);
                if (!IsSound(page, start))
                {
                    return Failure(
                        programNumber,
                        string.Format(CultureInfo.InvariantCulture, "第 {0} 页的应答格式异常", pageNumber));
                }
                if (page.Count == 0)
                {
                    break;
                }

                // The page begins with the line the page before ended on and may have cut. Every
                // statement fits in a page, so this copy of the line is whole.
                if (lines.Count > 0)
                {
                    lines.RemoveAt(lines.Count - 1);
                }
                for (int i = 0; i < page.Count; i++)
                {
                    lines.Add(page[i].Text);
                }

                lastAddress = page[page.Count - 1].Address;
                if (page.Count == 1)
                {
                    // Nothing follows the line the page began with, so the program ends there.
                    break;
                }
                start = lastAddress;
            }

            listed = lines.Count == 0 ? string.Empty : string.Join("\n", lines.ToArray()) + "\n";
            return null;
        }

        /// <summary>
        /// The lines of one page reply, each with the word address of its statement; null when a line
        /// that is not blank carries no address, which only a damaged reply does.
        /// </summary>
        private static List<ListingLine> ParsePage(string reply)
        {
            List<ListingLine> lines = new List<ListingLine>();
            if (string.IsNullOrEmpty(reply))
            {
                return lines;
            }

            string[] raw = reply.Split('\n');
            for (int i = 0; i < raw.Length; i++)
            {
                string line = raw[i].TrimEnd('\r');
                if (line.Length == 0)
                {
                    continue;
                }

                int colon = line.IndexOf(':');
                int address;
                if (colon <= 0
                    || !int.TryParse(line.Substring(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out address))
                {
                    return null;
                }
                lines.Add(new ListingLine(address, line.Substring(colon + 1)));
            }
            return lines;
        }

        /// <summary>True when the page continues what was read so far.</summary>
        private static bool IsSound(List<ListingLine> page, int start)
        {
            if (page == null)
            {
                return false;
            }
            if (page.Count > 0 && page[0].Address != start)
            {
                return false;
            }
            for (int i = 1; i < page.Count; i++)
            {
                if (page[i].Address <= page[i - 1].Address)
                {
                    return false;
                }
            }
            return true;
        }

        private static string Failure(int programNumber, string reason)
        {
            return string.Format(CultureInfo.InvariantCulture, "读取 PROG {0} 失败：{1}", programNumber, reason);
        }

        private struct ListingLine
        {
            internal readonly int Address;
            internal readonly string Text;

            internal ListingLine(int address, string text)
            {
                Address = address;
                Text = text;
            }
        }
    }
}
