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

        public int ProgramNumber { get; }
        public int CoordinateSystem { get; }
        public string Message { get; }

        /// <summary>Latest LIST reply for the PROG, kept so a mismatch can be diagnosed from the controller's own text.</summary>
        public string ReadbackText { get; }

        private ProgramInstallResult(
            bool success,
            bool slotOccupied,
            ProgramStructure structure,
            string message,
            string readbackText)
        {
            Success = success;
            SlotOccupied = slotOccupied;
            ProgramNumber = structure != null ? structure.ProgramNumber : 0;
            CoordinateSystem = structure != null ? structure.CoordinateSystem : 1;
            Message = message;
            ReadbackText = readbackText ?? string.Empty;
        }

        internal static ProgramInstallResult Failed(string message)
        {
            return new ProgramInstallResult(false, false, null, message, null);
        }

        internal static ProgramInstallResult Occupied(ProgramStructure structure, int existingLines)
        {
            return new ProgramInstallResult(
                false,
                true,
                structure,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "PROG {0} 已存有其他程序（{1} 行），是否覆盖？",
                    structure.ProgramNumber,
                    existingLines),
                null);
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
            return new ProgramInstallResult(true, false, structure, message, readbackText);
        }

        internal static ProgramInstallResult Mismatch(ProgramStructure structure, string message, string readbackText)
        {
            return new ProgramInstallResult(false, false, structure, message, readbackText);
        }
    }

    /// <summary>
    /// Enters a motion program into its PROG buffer one statement at a time and proves by read-back that the
    /// controller stores exactly the program body. A rejected statement leaves the buffer cleared.
    /// </summary>
    public sealed class PmacProgramInstaller
    {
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
            string error = ReadList(structure.ProgramNumber, out listed);
            if (error != null)
            {
                return ProgramInstallResult.Failed(error);
            }

            string desired = PmacProgramText.CanonicalBody(structure);
            string existing = PmacProgramText.CanonicalListing(listed);
            bool occupied = existing.Length > 0;
            if (occupied && existing == desired)
            {
                return ProgramInstallResult.Installed(structure, false, listed);
            }
            if (occupied && !allowOverwrite)
            {
                return ProgramInstallResult.Occupied(
                    structure,
                    PmacProgramText.CountLines(PmacProgramText.WithoutAppendedReturn(listed)));
            }

            error = Enter(structure);
            if (error != null)
            {
                return ProgramInstallResult.Failed(error);
            }

            error = ReadList(structure.ProgramNumber, out listed);
            if (error != null)
            {
                return ProgramInstallResult.Failed(error);
            }

            string readBack = PmacProgramText.CanonicalListing(listed);
            if (readBack != desired)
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
        /// Null when the PROG was listed, and also when PMAC answered ERR003: that is how LIST PROGRAM
        /// reports a program that does not exist (SRM), which leaves <paramref name="listed"/> empty.
        /// Otherwise why the PROG could not be read.
        /// </summary>
        private string ReadList(int programNumber, out string listed)
        {
            string answer;
            listed = string.Empty;
            if (_service.TrySendCommand("LIST PROG " + programNumber.ToString(CultureInfo.InvariantCulture), out answer))
            {
                listed = answer ?? string.Empty;
                return null;
            }
            if (PmacCommandError.IsError(answer, "003"))
            {
                return null;
            }
            return string.Format(
                CultureInfo.InvariantCulture,
                "读取 PROG {0} 失败：{1}",
                programNumber,
                PmacCommandError.Describe(answer));
        }

        private string Enter(ProgramStructure structure)
        {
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
