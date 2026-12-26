using System;
using System.Globalization;
using System.Text;
using UpperComputer.Models;
using UpperComputer.Services.PathPlanning;

namespace UpperComputer.Services
{
    /// <summary>Reads X/Y motor positions and soft travel limits from PMAC via IPmacService.</summary>
    public static class PmacStageTelemetry
    {
        private static readonly string[] MotionFlagNames = { "M137", "M237", "M140", "M240" };
        private static readonly string[] RapidSpeedSelectNames = { "I190", "I290" };

        // Actual position of motors 1 and 2 (SRM M162->D:$00008B, M262->D:$00010B): counts times Ixx08 * 32,
        // answered by RH while a rotary program buffer is open (Clipper, 2026-12-25).
        private const string ActualPositionX = "RHL:$00008B,1";
        private const string ActualPositionY = "RHL:$00010B,1";

        public static bool IsErrorResponse(string response)
        {
            return response != null
                && response.IndexOf("ERR", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool TryReadPosition(IPmacService service, out double xMm, out double yMm)
        {
            xMm = 0;
            yMm = 0;
            if (service == null || !service.IsConnected)
            {
                return false;
            }

            // PMAC refuses #1P #2P while a rotary program buffer is open; the registers behind it are answered.
            if (PmacRotaryBuffer.IsOpenOnPort)
            {
                return TryReadPositionRegisters(service, out xMm, out yMm);
            }

            double[] batch;
            if (TryParseBatch(service.ReadVariable("#1P #2P"), 2, out batch))
            {
                xMm = batch[0] / StageBounds.CountsPerMm;
                yMm = batch[1] / StageBounds.CountsPerMm;
                return true;
            }

            double xCounts;
            double yCounts;
            if (TryParseSingle(service.ReadVariable("#1P"), out xCounts)
                && TryParseSingle(service.ReadVariable("#2P"), out yCounts))
            {
                xMm = xCounts / StageBounds.CountsPerMm;
                yMm = yCounts / StageBounds.CountsPerMm;
                return true;
            }

            return false;
        }

        /// <summary>
        /// What a count is in the position registers of motors 1 and 2: Ixx08 * 32. False when they are not
        /// two positive numbers.
        /// </summary>
        internal static bool TryReadRegisterUnitsPerCount(IPmacService service, out double motor1, out double motor2)
        {
            motor1 = 0.0;
            motor2 = 0.0;
            if (!CanAsk(service))
            {
                return false;
            }

            string answer;
            double[] values;
            if (!service.TrySendCommand("I108 I208", out answer)
                || !TryParseBatch(answer, 2, out values)
                || values[0] <= 0.0
                || values[1] <= 0.0)
            {
                return false;
            }
            motor1 = values[0] * 32.0;
            motor2 = values[1] * 32.0;
            return true;
        }

        /// <summary>
        /// The positions from the motors' actual position registers, for while a rotary program buffer is
        /// open and #1P #2P is refused; the scale is the one <see cref="PmacRotaryBuffer.Open"/> read before.
        /// </summary>
        private static bool TryReadPositionRegisters(IPmacService service, out double xMm, out double yMm)
        {
            xMm = 0;
            yMm = 0;
            double[] unitsPerCount = PmacRotaryBuffer.PositionRegisterUnitsPerCount;
            string xWord;
            string yWord;
            long xUnits;
            long yUnits;
            if (unitsPerCount == null
                || !service.TrySendCommand(ActualPositionX, out xWord)
                || !service.TrySendCommand(ActualPositionY, out yWord)
                || !TryRegisterWord(xWord, out xUnits)
                || !TryRegisterWord(yWord, out yUnits))
            {
                return false;
            }
            xMm = xUnits / unitsPerCount[0] / StageBounds.CountsPerMm;
            yMm = yUnits / unitsPerCount[1] / StageBounds.CountsPerMm;
            return true;
        }

        /// <summary>A register read with RH: at most twelve hexadecimal digits, a 48-bit two's-complement number.</summary>
        private static bool TryRegisterWord(string answer, out long units)
        {
            units = 0;
            string[] tokens = Tokenize(answer);
            ulong raw;
            if (tokens.Length != 1
                || tokens[0].Length > 12
                || !ulong.TryParse(tokens[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out raw))
            {
                return false;
            }
            units = AsSigned48(raw);
            return true;
        }

        /// <summary>A 48-bit register or sample word as the signed number it holds.</summary>
        internal static long AsSigned48(ulong word)
        {
            return word >= (1UL << 47) ? unchecked((long)word - (1L << 48)) : (long)word;
        }

        public static bool TryReadHomed(IPmacService service, out bool isHomed)
        {
            isHomed = false;
            if (!CanAsk(service))
            {
                return false;
            }

            double[] batch;
            if (TryParseBatch(service.ReadVariable("M145 M245"), 2, out batch))
            {
                isHomed = batch[0] != 0.0 && batch[1] != 0.0;
                return true;
            }

            double xHomed;
            double yHomed;
            if (TryParseSingle(service.ReadVariable("M145"), out xHomed)
                && TryParseSingle(service.ReadVariable("M245"), out yHomed))
            {
                isHomed = xHomed != 0.0 && yHomed != 0.0;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Reads P3000, the state of homing PLC 14 (see PmacHomingCycle). False when the answer is not a whole
        /// non-negative number, which no state of that PLC is.
        /// </summary>
        public static bool TryReadHomingState(IPmacService service, out int state)
        {
            state = 0;
            if (!CanAsk(service))
            {
                return false;
            }

            double value;
            if (!TryParseSingle(service.ReadVariable("P3000"), out value)
                || value < 0.0
                || value > int.MaxValue
                || value != Math.Truncate(value))
            {
                return false;
            }
            state = (int)value;
            return true;
        }

        public static bool TryReadJogSpeeds(IPmacService service, out double speedX, out double speedY)
        {
            speedX = 0;
            speedY = 0;
            if (!CanAsk(service))
            {
                return false;
            }

            double[] batch;
            if (TryParseBatch(service.ReadVariable("I122 I222"), 2, out batch))
            {
                speedX = batch[0];
                speedY = batch[1];
                return true;
            }

            double xSpeed;
            double ySpeed;
            if (TryParseSingle(service.ReadVariable("I122"), out xSpeed)
                && TryParseSingle(service.ReadVariable("I222"), out ySpeed))
            {
                speedX = xSpeed;
                speedY = ySpeed;
                return true;
            }

            return false;
        }

        public static MachineStatus ReadMachineStatus(IPmacService service)
        {
            bool connected = service != null && service.IsConnected;
            MachineStatus status = new MachineStatus
            {
                ConnectionText = connected ? "PcommServer 已连接" : "未连接"
            };
            if (!connected)
            {
                return status;
            }

            double xMm;
            double yMm;
            if (TryReadPosition(service, out xMm, out yMm))
            {
                status.PosX = xMm;
                status.PosY = yMm;
            }

            bool isHomed;
            if (TryReadHomed(service, out isHomed))
            {
                status.IsHomed = isHomed;
            }

            int homingState;
            if (TryReadHomingState(service, out homingState))
            {
                status.HomingState = homingState;
            }

            return status;
        }

        public static StageBounds ReadSoftLimits(IPmacService service)
        {
            StageBounds fallback = StageBounds.DefaultSoftLimits;
            if (!CanAsk(service))
            {
                return fallback;
            }

            double[] values;
            if (!TryParseBatch(service.ReadVariable("I113 I114 I213 I214"), 4, out values))
            {
                values = new double[4];
                if (!TryParseSingle(service.ReadVariable("I113"), out values[0])
                    || !TryParseSingle(service.ReadVariable("I114"), out values[1])
                    || !TryParseSingle(service.ReadVariable("I213"), out values[2])
                    || !TryParseSingle(service.ReadVariable("I214"), out values[3]))
                {
                    return fallback;
                }
            }

            double xMaxCounts = values[0];
            double xMinCounts = values[1];
            double yMaxCounts = values[2];
            double yMinCounts = values[3];

            bool xValid = !(xMaxCounts == 0.0 && xMinCounts == 0.0) && xMaxCounts > xMinCounts;
            bool yValid = !(yMaxCounts == 0.0 && yMinCounts == 0.0) && yMaxCounts > yMinCounts;

            double xMinMm = xValid ? xMinCounts / StageBounds.CountsPerMm : fallback.XMinMm;
            double xMaxMm = xValid ? xMaxCounts / StageBounds.CountsPerMm : fallback.XMaxMm;
            double yMinMm = yValid ? yMinCounts / StageBounds.CountsPerMm : fallback.YMinMm;
            double yMaxMm = yValid ? yMaxCounts / StageBounds.CountsPerMm : fallback.YMaxMm;

            return new StageBounds(xMinMm, xMaxMm, yMinMm, yMaxMm, xValid && yValid);
        }

        /// <summary>
        /// Reads the X/Y motion flags. M137/M237 read 1 while an axis is moving and 0 at rest; M140/M240
        /// (in position) read 1 at rest and 0 while moving (Clipper trace of 2026-12-14).
        /// </summary>
        public static bool TryReadMotionFlags(
            IPmacService service,
            out bool xMoving,
            out bool yMoving,
            out bool xInPosition,
            out bool yInPosition)
        {
            double[] values;
            if (!TryReadValues(service, MotionFlagNames, out values))
            {
                xMoving = false;
                yMoving = false;
                xInPosition = false;
                yInPosition = false;
                return false;
            }

            xMoving = values[0] != 0.0;
            yMoving = values[1] != 0.0;
            xInPosition = values[2] != 0.0;
            yInPosition = values[3] != 0.0;
            return true;
        }

        /// <summary>
        /// Reads the motor rapid-speed selectors I190/I290. At 1 a RAPID move takes its speed from I116/I216,
        /// which the program header writes; at 0 it takes the jog speed I122/I222 instead (SRM, Ixx16).
        /// </summary>
        public static bool TryReadRapidSpeedSelect(IPmacService service, out double motor1, out double motor2)
        {
            double[] values;
            if (!TryReadValues(service, RapidSpeedSelectNames, out values))
            {
                motor1 = 0.0;
                motor2 = 0.0;
                return false;
            }

            motor1 = values[0];
            motor2 = values[1];
            return true;
        }

        /// <summary>False while a rotary program buffer of this process is open: PMAC would keep the read as a program line.</summary>
        private static bool CanAsk(IPmacService service)
        {
            return service != null && service.IsConnected && !PmacRotaryBuffer.IsOpenOnPort;
        }

        private static bool TryReadValues(IPmacService service, string[] names, out double[] values)
        {
            values = null;
            if (!CanAsk(service))
            {
                return false;
            }

            double[] batch;
            if (TryParseBatch(service.ReadVariable(string.Join(" ", names)), names.Length, out batch))
            {
                values = batch;
                return true;
            }

            double[] singles = new double[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                double value;
                if (!TryParseSingle(service.ReadVariable(names[i]), out value))
                {
                    return false;
                }
                singles[i] = value;
            }

            values = singles;
            return true;
        }

        private static bool TryParseBatch(string response, int expectedCount, out double[] values)
        {
            values = null;
            if (string.IsNullOrEmpty(response) || IsErrorResponse(response))
            {
                return false;
            }

            string[] tokens = Tokenize(response);
            if (tokens.Length != expectedCount)
            {
                return false;
            }

            double[] parsed = new double[expectedCount];
            for (int i = 0; i < expectedCount; i++)
            {
                double v;
                if (!TryParseFiniteDouble(tokens[i], out v))
                {
                    return false;
                }
                parsed[i] = v;
            }

            values = parsed;
            return true;
        }

        private static bool TryParseSingle(string response, out double value)
        {
            value = 0;
            if (string.IsNullOrEmpty(response) || IsErrorResponse(response))
            {
                return false;
            }

            string[] tokens = Tokenize(response);
            return tokens.Length == 1 && TryParseFiniteDouble(tokens[0], out value);
        }

        internal static string[] Tokenize(string response)
        {
            if (string.IsNullOrEmpty(response))
            {
                return new string[0];
            }

            StringBuilder cleaned = new StringBuilder(response.Length);
            for (int i = 0; i < response.Length; i++)
            {
                char ch = response[i];
                cleaned.Append(char.IsControl(ch) ? ' ' : ch);
            }
            return cleaned.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        }

        internal static bool TryParseFiniteDouble(string token, out double value)
        {
            return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !double.IsNaN(value)
                && !double.IsInfinity(value);
        }
    }
}
