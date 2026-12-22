using System.Globalization;
using UpperComputer.Services;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>
    /// The rotary program buffer of one coordinate system, through which a program larger than the
    /// controller's memory runs: the coordinate system executes the lines while the host keeps entering
    /// them. While the buffer is open, PMAC keeps as program lines the commands it can read as ones, so
    /// <see cref="IsOpenOnPort"/> has PmacStageTelemetry ask nothing.
    /// </summary>
    internal sealed class PmacRotaryBuffer
    {
        /// <summary>
        /// Words of the buffer never filled with program lines: for the RETURN that CLOSE appends, for a
        /// line that does not fit at the end of the buffer, and in case a line takes more words in a
        /// rotary buffer than in a PROG, which has not been measured on the controller.
        /// </summary>
        internal const int ReserveWords = 64;

        private readonly IPmacService _service;
        private readonly int _coordinateSystem;
        private readonly int _words;

        internal PmacRotaryBuffer(IPmacService service, int coordinateSystem, int words)
        {
            _service = service;
            _coordinateSystem = coordinateSystem;
            _words = words;
        }

        /// <summary>
        /// True from an accepted OPEN ROT until the controller has answered CLOSE. It stays true when
        /// CLOSE went unanswered, because a buffer that stayed open would keep the commands meant as
        /// on-line ones.
        /// </summary>
        internal static bool IsOpenOnPort
        {
            get;
            private set;
        }

        internal bool IsDefined
        {
            get;
            private set;
        }

        internal bool IsOpen
        {
            get;
            private set;
        }

        /// <summary>
        /// Reserves the words of the buffer. It has to precede DEFINE GATHER: PMAC answers ERR003 while
        /// a gather buffer exists. Null, or why the buffer was not defined.
        /// </summary>
        internal string Define()
        {
            string answer;
            string command = Command(" DEFINE ROT ") + _words.ToString(CultureInfo.InvariantCulture);
            if (!_service.TrySendCommand(command, out answer))
            {
                return command + " 被拒（控制器里可能已有 GATHER 缓冲区）：" + PmacCommandError.Describe(answer);
            }
            IsDefined = true;
            return null;
        }

        /// <summary>
        /// Points the coordinate system at its rotary program and opens the buffer for entry. Null once
        /// lines can be sent, or why not; the buffer is then not open, and <see cref="Delete"/> undoes it.
        /// </summary>
        internal string Open()
        {
            string answer;
            string point = Command("B0");

            // With the buffers open, B0 is a move of the B axis, so the program is pointed at first.
            if (!_service.TrySendCommand(point, out answer))
            {
                return point + " 被拒：" + PmacCommandError.Describe(answer);
            }

            // The User Manual has CLOSE precede every OPEN, so that no buffer left open is in the way.
            string left = CloseOnPort(_service);
            if (left != null)
            {
                return left;
            }

            if (!_service.TrySendCommand("OPEN ROT", out answer))
            {
                return "OPEN ROT 被拒：" + PmacCommandError.Describe(answer);
            }
            IsOpen = true;
            IsOpenOnPort = true;
            return null;
        }

        /// <summary>
        /// Asks how many of the lines sent the controller has not executed, then sends the next lines
        /// that fit beside them. Null once nothing more fits or nothing is left, or why the program
        /// cannot go on; a line the controller refused is not counted as sent.
        /// </summary>
        internal string Fill(PmacRotaryFeeder feeder)
        {
            int remaining;
            string answer;
            if (!TryReadLinesLeft(out remaining, out answer))
            {
                return "读取 rotary 缓冲区中尚未执行的行数（PR）失败：" + PmacCommandError.Describe(answer);
            }

            string failure = feeder.Observe(remaining);
            if (failure != null)
            {
                return failure;
            }

            string statement;
            while ((statement = feeder.Next()) != null)
            {
                if (!_service.TrySendCommand(Command(" ") + statement, out answer))
                {
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "控制器拒绝第 {0} 行「{1}」：{2}",
                        feeder.NextLineNumber,
                        statement,
                        PmacCommandError.Describe(answer));
                }
                feeder.Sent();
            }
            return null;
        }

        /// <summary>
        /// Closes the buffer, whose program then ends at the RETURN that CLOSE appends. Null, or why the
        /// buffer is still taken to be open.
        /// </summary>
        internal string Close()
        {
            if (!IsOpen)
            {
                return null;
            }

            string left = CloseOnPort(_service);
            if (left != null)
            {
                return left;
            }
            IsOpen = false;
            return null;
        }

        /// <summary>
        /// Gives the words of the buffer back. PMAC answers ERR003 while the buffer is open, while its
        /// program is still executing, or while a gather buffer exists. Null, or why it was not deleted.
        /// </summary>
        internal string Delete()
        {
            string answer;
            string command = Command(" DELETE ROT");
            if (!_service.TrySendCommand(command, out answer))
            {
                return command + " 被拒（缓冲区仍开着或程序仍在执行，或还有 GATHER 缓冲区）：" + PmacCommandError.Describe(answer);
            }
            IsDefined = false;
            return null;
        }

        /// <summary>
        /// For a rotary buffer an earlier run left open or defined, as after this program was closed while
        /// one ran: CLOSE, then DELETE ROT, which PMAC refuses with ERR003 when there is none. Null once
        /// the port has no rotary buffer open, or why that is not known; words PMAC would not give back
        /// stay taken until a later call.
        /// </summary>
        internal static string Discard(IPmacService service, int coordinateSystem)
        {
            if (service.IsConnected)
            {
                string left = CloseOnPort(service);
                if (left != null)
                {
                    return left;
                }
            }

            string answer;
            service.TrySendCommand("&" + coordinateSystem.ToString(CultureInfo.InvariantCulture) + " DELETE ROT", out answer);
            return null;
        }

        /// <summary>
        /// Sends CLOSE. Null once the controller has answered it, accepted or with ERR009, which is how
        /// PMAC reports a program buffer of incomplete structure and closes it all the same (SRM,
        /// CLOSE); until then the port is taken to have a rotary buffer open.
        /// </summary>
        private static string CloseOnPort(IPmacService service)
        {
            string answer;
            if (!service.TrySendCommand("CLOSE", out answer) && !PmacCommandError.IsError(answer, "009"))
            {
                return "rotary 缓冲区未能确认关闭：" + PmacCommandError.Describe(answer)
                    + "。它若仍开着，发给控制器的命令会被存进程序，状态读取已暂停；重新「下载校验」时会再发 CLOSE";
            }
            IsOpenOnPort = false;
            return null;
        }

        private bool TryReadLinesLeft(out int lines, out string answer)
        {
            lines = 0;
            if (!_service.TrySendCommand(Command("PR"), out answer))
            {
                return false;
            }

            string[] tokens = PmacStageTelemetry.Tokenize(answer);
            return tokens.Length == 1
                && int.TryParse(tokens[0], NumberStyles.None, CultureInfo.InvariantCulture, out lines);
        }

        private string Command(string suffix)
        {
            return "&" + _coordinateSystem.ToString(CultureInfo.InvariantCulture) + suffix;
        }
    }
}
