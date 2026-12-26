using System;
using System.Globalization;
using System.Text;
using UpperComputer.Services;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>
    /// The rotary program buffer of one coordinate system, through which a program larger than the
    /// controller's memory runs: the coordinate system executes the lines while the host keeps entering
    /// them. While the buffer is open, PMAC keeps as program lines the commands it can read as ones, among
    /// them a bare variable query, so <see cref="IsOpenOnPort"/> has PmacStageTelemetry ask nothing but
    /// the position registers. What it answers instead is PR, LIST ROTARY, memory reads, the on-line
    /// program commands, and the status report of the coordinate system (Clipper, 2026-12-25).
    /// </summary>
    internal sealed class PmacRotaryBuffer
    {
        /// <summary>
        /// Words of the buffer never filled with program lines. PMAC stores no line in the last word of a
        /// buffer (20 words hold 19 one-word lines) and, when a line does not fit between the storage
        /// pointer and that word, stores it whole at the start of the buffer, so a turn of the buffer can
        /// leave a few words unused. The rest is margin should <see cref="PmacProgramWords"/> count a line
        /// wrong, which <see cref="Verify"/> finds from the storage pointer before a program starts.
        /// </summary>
        internal const int ReserveWords = 64;

        /// <summary>
        /// Words asked for a run: enough for some 300 lines, and of the 6686 free words of the Clipper it
        /// leaves about 5000 for the gather buffer, a thousand samples at the sampling period.
        /// </summary>
        internal const int DefaultWords = 1500;

        // On the Clipper X: and Y:$003141 hold the start and the storage pointer of the first coordinate
        // system's rotary buffer. Where those of the other systems lie has not been looked up.
        private const int FirstSystemPointerAddress = 0x003141;
        private const int AddressMask = 0x3FFFFF;

        // A reply longer than one transfer block (1400 characters) does not come back whole.
        private const int MostListingCharacters = 1000;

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
        /// on-line ones. While it is true, the axes are read from their position registers
        /// (<see cref="PmacStageTelemetry.TryReadPosition"/>).
        /// </summary>
        internal static bool IsOpenOnPort
        {
            get;
            private set;
        }

        /// <summary>
        /// What a count is in the actual position registers of motors 1 and 2, read before the buffer was
        /// opened: an I-variable is kept as a program line while it is open. Null when they could not be read.
        /// </summary>
        internal static double[] PositionRegisterUnitsPerCount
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
            double motor1;
            double motor2;
            PositionRegisterUnitsPerCount = PmacStageTelemetry.TryReadRegisterUnitsPerCount(_service, out motor1, out motor2)
                ? new[] { motor1, motor2 }
                : null;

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
        /// Asks how many of the lines sent the controller has not calculated, then sends the next lines
        /// that fit beside them. Null once nothing more fits or nothing is left, or why the program cannot
        /// go on; a line the controller refused is not counted as sent.
        /// </summary>
        /// <param name="whileRunning">
        /// True once the program runs. PMAC then may refuse a line for room although the count of words
        /// says it fits (ERR006), and keeps nothing of it; the line is offered again at the next fill
        /// and <paramref name="refusedLine"/> says which. Before the program runs such a line is a
        /// failure, because nothing has freed words yet.
        /// </param>
        internal string Fill(PmacRotaryFeeder feeder, bool whileRunning, out int refusedLine)
        {
            refusedLine = 0;
            int remaining;
            string answer;
            if (!TryReadLinesLeft(out remaining, out answer))
            {
                return "读取 rotary 缓冲区中尚未计算的行数（PR）失败：" + PmacCommandError.Describe(answer);
            }

            string failure = feeder.Observe(remaining);
            if (failure != null)
            {
                return failure;
            }

            string statement;
            while ((statement = feeder.Next()) != null)
            {
                if (_service.TrySendCommand(Command(" ") + statement, out answer))
                {
                    feeder.Sent();
                    continue;
                }

                if (whileRunning && PmacCommandError.IsError(answer, "006"))
                {
                    refusedLine = feeder.NextLineNumber;
                    break;
                }
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "控制器拒绝第 {0} 行「{1}」：{2}",
                    feeder.NextLineNumber,
                    statement,
                    PmacCommandError.Describe(answer));
            }
            return null;
        }

        /// <summary>
        /// Before the program starts, proves that the controller holds the lines sent and nothing else:
        /// PR counts them, the storage pointer of the buffer has moved by their words, and, when their
        /// listing comes back whole, LIST ROTARY reports them. Null, or what does not agree.
        /// </summary>
        internal string Verify(PmacRotaryFeeder feeder)
        {
            int remaining;
            string answer;
            if (!TryReadLinesLeft(out remaining, out answer))
            {
                return "预载后读取 PR 失败：" + PmacCommandError.Describe(answer);
            }
            if (remaining != feeder.SentCount)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "预载后 PR 回 {0} 行，与送入的 {1} 行不一致：有别的客户端的命令被存进了缓冲区，或控制器没有全部收下",
                    remaining,
                    feeder.SentCount);
            }

            int storedWords;
            if (!TryReadStoredWords(out storedWords, out answer))
            {
                return "读取 rotary 缓冲区指针失败：" + PmacCommandError.Describe(answer);
            }
            if (storedWords >= 0 && storedWords != feeder.SentWords)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "预载的 {0} 行在控制器里占 {1} 字，按字数规则应为 {2} 字：字数规则与这台控制器不符，不能流式下发",
                    feeder.SentCount,
                    storedWords,
                    feeder.SentWords);
            }

            if (feeder.SentCount == 0 || ListingCharacters(feeder) > MostListingCharacters)
            {
                return null;
            }
            if (!_service.TrySendCommand("LIST ROTARY", out answer))
            {
                return null;
            }

            StringBuilder expected = new StringBuilder();
            for (int i = 0; i < feeder.SentCount; i++)
            {
                expected.Append(PmacProgramText.Canonicalize(feeder.SentLine(i).Text));
            }
            string listed = PmacProgramText.CanonicalListing(answer);
            if (!PmacProgramText.Agree(expected.ToString(), listed))
            {
                LastListing = answer;
                return "预载后 LIST ROTARY 与送入的行不一致，不能启动：" + answer.Trim();
            }
            return null;
        }

        /// <summary>The listing that did not agree at the last <see cref="Verify"/>; null until then.</summary>
        internal string LastListing
        {
            get;
            private set;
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
        /// Ends the program of the coordinate system. A rotary program is still executing once it has run
        /// through its last line, and PMAC refuses to delete its buffer while it is, so this comes before
        /// <see cref="Delete"/>. Null once the controller has accepted it.
        /// </summary>
        internal string Abort()
        {
            string answer;
            string command = Command("A");
            return _service.TrySendCommand(command, out answer)
                ? null
                : command + " 被拒：" + PmacCommandError.Describe(answer);
        }

        /// <summary>
        /// Gives the words of the buffer back. The buffer has to be closed and its program ended, and no
        /// gather buffer may exist. Null, or why it was not deleted.
        /// </summary>
        internal string Delete()
        {
            string answer;
            string command = Command(" DELETE ROT");
            if (!_service.TrySendCommand(command, out answer))
            {
                return command + " 被拒（缓冲区仍开着、程序仍在执行，或还有 GATHER 缓冲区）：" + PmacCommandError.Describe(answer);
            }
            IsDefined = false;
            return null;
        }

        /// <summary>The status report of the coordinate system, which PMAC answers while the buffer is open.</summary>
        internal bool TryReadStatus(out PmacCoordinateStatus status)
        {
            return PmacCoordinateStatus.TryRead(_service, _coordinateSystem, out status);
        }

        /// <summary>
        /// For a rotary buffer an earlier run left open or defined, as after this program was closed while
        /// one ran: CLOSE, then DELETE ROT, which PMAC answers with ERR003 when there is none. A buffer
        /// whose program has run is not deleted until the program is ended, so then A comes first. Null
        /// once the port has no rotary buffer open, or why that is not known; words PMAC would not give
        /// back stay taken until a later call.
        /// </summary>
        internal static string Discard(IPmacService service, int coordinateSystem)
        {
            if (!service.IsConnected)
            {
                return null;
            }

            string left = CloseOnPort(service);
            if (left != null)
            {
                return left;
            }

            string answer;
            string command = "&" + coordinateSystem.ToString(CultureInfo.InvariantCulture);
            if (service.TrySendCommand(command + " DELETE ROT", out answer))
            {
                return null;
            }

            // ERR001 is a program still executing; only then is anything aborted, for a jog is no program.
            if (!PmacCommandError.IsError(answer, "001") || !service.TrySendCommand(command + "A", out answer))
            {
                return null;
            }
            service.TrySendCommand(command + " DELETE ROT", out answer);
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

        /// <summary>
        /// Words the storage pointer of the buffer lies beyond its start, which before the program runs
        /// is what the lines sent take. False when they are not read; -1 for a coordinate system whose
        /// pointers are not known.
        /// </summary>
        private bool TryReadStoredWords(out int words, out string answer)
        {
            words = -1;
            if (_coordinateSystem != 1)
            {
                answer = null;
                return true;
            }

            int start;
            int storage;
            if (!TryReadPointer('X', out start, out answer) || !TryReadPointer('Y', out storage, out answer))
            {
                return false;
            }
            words = (storage - start + AddressMask + 1) & AddressMask;
            return true;
        }

        /// <summary>Null and the word at X: or Y:$003141; or why it could not be read.</summary>
        private bool TryReadPointer(char register, out int word, out string answer)
        {
            word = 0;
            if (!_service.TrySendCommand(
                    string.Format(CultureInfo.InvariantCulture, "RH{0}:${1:X6},1", register, FirstSystemPointerAddress),
                    out answer))
            {
                return false;
            }

            string[] tokens = PmacStageTelemetry.Tokenize(answer);
            if (tokens.Length != 1 || tokens[0].Length > 6
                || !int.TryParse(tokens[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out word))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// The most the listing of the lines sent can be long: one line each, spelled no longer than sent.
        /// </summary>
        private static int ListingCharacters(PmacRotaryFeeder feeder)
        {
            int characters = 0;
            for (int i = 0; i < feeder.SentCount; i++)
            {
                characters += feeder.SentLine(i).Text.Length + 1;
            }
            return characters;
        }

        private string Command(string suffix)
        {
            return "&" + _coordinateSystem.ToString(CultureInfo.InvariantCulture) + suffix;
        }
    }
}
