using System;
using System.Globalization;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>
    /// What <c>&amp;n??</c> reports of a coordinate system: three 24-bit status words as eighteen
    /// hexadecimal characters (SRM, <c>??</c>, printed pages 6-47 to 6-51). PMAC answers it while a rotary
    /// program buffer is open too, when it answers no position, so it is how a streamed run is watched
    /// (Clipper, 2026-12-25). <c>&amp;n?</c> with one question mark is not this report: it gives the
    /// status word of a motor.
    /// </summary>
    internal sealed class PmacCoordinateStatus
    {
        // First word (X:$002040). From R until A, through the RETURN that ends a rotary program as well.
        private const int RunningProgramBit = 0x000001;

        // Second word (Y:$00203F).
        private const int RunTimeErrorBit = 0x400000;
        private const int RotaryBufferRequestBit = 0x010000;
        private const int InPositionBit = 0x020000;

        /// <summary>True while the coordinate system executes a motion program, a suspended one as well.</summary>
        internal bool RunningProgram
        {
            get;
            private set;
        }

        /// <summary>True while every motor of the coordinate system is at rest, outside any move and dwell.</summary>
        internal bool InPosition
        {
            get;
            private set;
        }

        /// <summary>
        /// True once the coordinate system has stopped a motion program on an error; the error word says
        /// which (SRM, Run-Time Error). It is not cleared by the end of a program.
        /// </summary>
        internal bool RunTimeError
        {
            get;
            private set;
        }

        /// <summary>
        /// True once the rotary buffer holds I17 lines ahead of what has been calculated, until fewer
        /// than I16 remain: the handshake the User Manual gives for filling a rotary buffer.
        /// </summary>
        internal bool RotaryBufferRequest
        {
            get;
            private set;
        }

        private PmacCoordinateStatus(int firstWord, int secondWord)
        {
            RunningProgram = (firstWord & RunningProgramBit) != 0;
            RunTimeError = (secondWord & RunTimeErrorBit) != 0;
            RotaryBufferRequest = (secondWord & RotaryBufferRequestBit) != 0;
            InPosition = (secondWord & InPositionBit) != 0;
        }

        /// <summary>False, or the status as the controller reports it; false when the reply is not its eighteen characters.</summary>
        internal static bool TryRead(IPmacService service, int coordinateSystem, out PmacCoordinateStatus status)
        {
            status = null;
            string answer;
            if (!service.TrySendCommand(Command(coordinateSystem, "??"), out answer))
            {
                return false;
            }

            string[] tokens = PmacStageTelemetry.Tokenize(answer);
            if (tokens.Length != 1 || tokens[0].Length != 18)
            {
                return false;
            }

            int firstWord;
            int secondWord;
            if (!TryWord(tokens[0].Substring(0, 6), out firstWord) || !TryWord(tokens[0].Substring(6, 6), out secondWord))
            {
                return false;
            }
            status = new PmacCoordinateStatus(firstWord, secondWord);
            return true;
        }

        /// <summary>
        /// The word that says why the coordinate system stopped its program on a run-time error
        /// (Y:$002014 of the first system, $80 apart from one to the next); null when it is not read.
        /// </summary>
        internal static int? ReadErrorWord(IPmacService service, int coordinateSystem)
        {
            string answer;
            int address = 0x002014 + (coordinateSystem - 1) * 0x80;
            string command = string.Format(CultureInfo.InvariantCulture, "RHY:${0:X6},1", address);
            if (!service.TrySendCommand(command, out answer))
            {
                return null;
            }

            string[] tokens = PmacStageTelemetry.Tokenize(answer);
            int word;
            return tokens.Length == 1 && TryWord(tokens[0], out word) ? (int?)word : null;
        }

        private static string Command(int coordinateSystem, string suffix)
        {
            return "&" + coordinateSystem.ToString(CultureInfo.InvariantCulture) + suffix;
        }

        private static bool TryWord(string hexadecimal, out int word)
        {
            return int.TryParse(hexadecimal, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out word);
        }
    }
}
