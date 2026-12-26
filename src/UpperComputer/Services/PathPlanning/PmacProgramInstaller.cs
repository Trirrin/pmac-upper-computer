using System;
using System.Globalization;
using UpperComputer.Services;

namespace UpperComputer.Services.PathPlanning
{
    public sealed class ProgramInstallResult
    {
        public bool Success { get; }

        /// <summary>The PROG holds a different program and the caller did not allow replacing it.</summary>
        public bool SlotOccupied { get; }

        /// <summary>
        /// The controller has no room for the program in a PROG: its words are more than the free memory,
        /// or PMAC refused a line for room while it was entered.
        /// </summary>
        public bool DoesNotFit { get; }

        public int ProgramNumber { get; }
        public int CoordinateSystem { get; }
        public string Message { get; }

        /// <summary>Latest listing read for the PROG, kept so a mismatch can be diagnosed from the controller's own text.</summary>
        public string ReadbackText { get; }

        private ProgramInstallResult(
            bool success,
            bool slotOccupied,
            bool doesNotFit,
            ProgramStructure structure,
            string message,
            string readbackText)
        {
            Success = success;
            SlotOccupied = slotOccupied;
            DoesNotFit = doesNotFit;
            ProgramNumber = structure != null ? structure.ProgramNumber : 0;
            CoordinateSystem = structure != null ? structure.CoordinateSystem : 1;
            Message = message;
            ReadbackText = readbackText ?? string.Empty;
        }

        internal static ProgramInstallResult Failed(string message)
        {
            return new ProgramInstallResult(false, false, false, null, message, null);
        }

        internal static ProgramInstallResult Occupied(ProgramStructure structure, int existingLines)
        {
            return new ProgramInstallResult(
                false,
                true,
                false,
                structure,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "PROG {0} 已存有其他程序（{1} 行），是否覆盖？",
                    structure.ProgramNumber,
                    existingLines),
                null);
        }

        /// <summary>The program is not entered at all: its words are more than the controller can free for them.</summary>
        internal static ProgramInstallResult TooLarge(ProgramStructure structure, int words, int freeWords)
        {
            return new ProgramInstallResult(
                false,
                false,
                true,
                structure,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "PROG 装不下：程序体 {0} 条语句占 {1} 字，控制器只有 {2} 字空闲内存",
                    structure.Body.Count,
                    words,
                    freeWords),
                null);
        }

        /// <summary>A line was refused for room while the program was entered; the PROG is empty again.</summary>
        internal static ProgramInstallResult NotEntered(ProgramStructure structure, string message)
        {
            return new ProgramInstallResult(false, false, true, structure, message, null);
        }

        internal static ProgramInstallResult Installed(ProgramStructure structure, bool downloaded, string readbackText)
        {
            string message = downloaded
                ? string.Format(
                    CultureInfo.InvariantCulture,
                    "PROG {0} 已下载，回读与下载内容一致（{1} 条语句）",
                    structure.ProgramNumber,
                    structure.Body.Count)
                : string.Format(
                    CultureInfo.InvariantCulture,
                    "PROG {0} 已是当前程序，回读一致（{1} 条语句），未重新下载",
                    structure.ProgramNumber,
                    structure.Body.Count);
            return new ProgramInstallResult(true, false, false, structure, message, readbackText);
        }

        internal static ProgramInstallResult Mismatch(ProgramStructure structure, string message, string readbackText)
        {
            return new ProgramInstallResult(false, false, false, structure, message, readbackText);
        }
    }

    /// <summary>
    /// Enters a motion program into its PROG buffer one statement at a time and proves by read-back that the
    /// controller stores exactly the program body. A rejected statement leaves the buffer cleared. A
    /// program the controller has no room for is not entered, or reported when PMAC refuses a line for room.
    /// </summary>
    public sealed class PmacProgramInstaller
    {
        // The RETURN that CLOSE appends, and room for the words a statement may take beyond what
        // PmacProgramWords counts.
        private const int ProgramOverheadWords = 16;

        private readonly IPmacService _service;

        public PmacProgramInstaller(IPmacService service)
        {
            _service = service;
        }

        public ProgramInstallResult Install(string programText, bool allowOverwrite)
        {
            ProgramStructure structure = PmacProgramText.Parse(programText);
            if (!structure.IsValid)
            {
                return ProgramInstallResult.Failed(structure.Error);
            }
            if (_service == null || !_service.IsConnected)
            {
                return ProgramInstallResult.Failed("未连接控制器");
            }

            bool xMoving;
            bool yMoving;
            if (!PmacStageTelemetry.TryReadMotionFlags(_service, out xMoving, out yMoving, out _, out _))
            {
                return ProgramInstallResult.Failed("读取轴运动状态失败，暂不下载");
            }
            if (xMoving || yMoving)
            {
                return ProgramInstallResult.Failed("轴正在运动（点动或回零中），请先停止再下载");
            }

            string listed;
            int lastAddress;
            string error = PmacListingReader.Read(_service, structure.ProgramNumber, out listed, out lastAddress);
            if (error != null)
            {
                return ProgramInstallResult.Failed(error);
            }

            string desired = PmacProgramText.CanonicalBody(structure);
            string existing = PmacProgramText.CanonicalListing(listed);
            bool occupied = existing.Length > 0;
            if (occupied && PmacProgramText.Agree(desired, existing))
            {
                return ProgramInstallResult.Installed(structure, false, listed);
            }
            if (occupied && !allowOverwrite)
            {
                return ProgramInstallResult.Occupied(
                    structure,
                    PmacProgramText.CountLines(PmacProgramText.WithoutAppendedReturn(listed)));
            }

            ProgramInstallResult tooLarge = CheckRoom(structure, occupied ? lastAddress : 0);
            if (tooLarge != null)
            {
                return tooLarge;
            }

            bool noRoom;
            error = Enter(structure, out noRoom);
            if (error != null)
            {
                return noRoom
                    ? ProgramInstallResult.NotEntered(structure, error)
                    : ProgramInstallResult.Failed(error);
            }

            error = PmacListingReader.Read(_service, structure.ProgramNumber, out listed);
            if (error != null)
            {
                return ProgramInstallResult.Failed(error);
            }

            string readBack = PmacProgramText.CanonicalListing(listed);
            if (!PmacProgramText.Agree(desired, readBack))
            {
                string[] foreign = PmacProgramText.FindForeignLines(desired, listed);
                return ProgramInstallResult.Mismatch(
                    structure,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "PROG {0} {1}",
                        structure.ProgramNumber,
                        foreign != null
                            ? PmacProgramText.DescribeForeignLines(foreign)
                            : PmacProgramText.DescribeMismatch(desired, readBack, structure.Body)),
                    listed);
            }
            return ProgramInstallResult.Installed(structure, true, listed);
        }

        /// <summary>
        /// Whether the controller has room for the program once the PROG is cleared: its words against
        /// SIZE and the words of the program the PROG holds now, which are free by then. Null when it fits
        /// or when either is not known, which leaves the decision to PMAC. A program whose size is not
        /// known is not reported either: it could not be streamed instead.
        /// </summary>
        private ProgramInstallResult CheckRoom(ProgramStructure structure, int wordsOfExisting)
        {
            int words;
            string answer;
            if (!PmacProgramWords.TryCountAll(structure.Body, out words) || !_service.TrySendCommand("SIZE", out answer))
            {
                return null;
            }

            string[] reported = PmacStageTelemetry.Tokenize(answer);
            double freeWords;

            // SIZE is negative while a buffer is open on the controller, which says nothing of the room.
            if (reported.Length != 1 || !PmacStageTelemetry.TryParseFiniteDouble(reported[0], out freeWords) || freeWords < 0.0)
            {
                return null;
            }

            long room = (long)freeWords + wordsOfExisting - ProgramOverheadWords;
            return words <= room ? null : ProgramInstallResult.TooLarge(structure, words, (int)freeWords);
        }

        /// <summary>
        /// Enters every statement. <paramref name="noRoom"/> is true when PMAC refused a line for room
        /// (ERR006), which is how it reports a program larger than its memory.
        /// </summary>
        private string Enter(ProgramStructure structure, out bool noRoom)
        {
            noRoom = false;
            bool opened = false;
            for (int i = 0; i < structure.Statements.Count; i++)
            {
                ProgramStatement statement = structure.Statements[i];
                string answer;
                if (_service.TrySendCommand(statement.Text, out answer))
                {
                    opened |= i == structure.OpenIndex;
                    continue;
                }

                // A rejected statement does not stop the ones after it from being stored, so the partial program must go.
                noRoom = PmacCommandError.IsError(answer, "006");
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "控制器拒绝第 {0} 行「{1}」：{2}。{3}",
                    statement.LineNumber,
                    statement.Text,
                    PmacCommandError.Describe(answer),
                    ClearBuffer(structure.ProgramNumber, opened));
            }
            return null;
        }

        private string ClearBuffer(int programNumber, bool opened)
        {
            string answer;
            _service.TrySendCommand("CLOSE", out answer);
            if (!opened)
            {
                return "程序缓冲区尚未打开，PROG 未改动。";
            }

            bool cleared = _service.TrySendCommand(
                "OPEN PROG " + programNumber.ToString(CultureInfo.InvariantCulture) + " CLEAR",
                out answer);
            bool closed = cleared && _service.TrySendCommand("CLOSE", out answer);
            if (cleared && closed)
            {
                return string.Format(CultureInfo.InvariantCulture, "已清空 PROG {0}。", programNumber);
            }
            return string.Format(
                CultureInfo.InvariantCulture,
                "清空 PROG {0} 未成功：{1}。请在 Pewin32 中检查。",
                programNumber,
                PmacCommandError.Describe(answer));
        }
    }
}
