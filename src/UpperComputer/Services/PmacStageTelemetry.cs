using System;
using System.Globalization;
using System.Text;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>Reads X/Y motor positions and soft travel limits from PMAC via IPmacService.</summary>
    public static class PmacStageTelemetry
    {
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

        public static bool TryReadHomed(IPmacService service, out bool isHomed)
        {
            isHomed = false;
            if (service == null || !service.IsConnected)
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

        public static bool TryReadJogSpeeds(IPmacService service, out double speedX, out double speedY)
        {
            speedX = 0;
            speedY = 0;
            if (service == null || !service.IsConnected)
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

            return status;
        }

        public static StageBounds ReadSoftLimits(IPmacService service)
        {
            StageBounds fallback = StageBounds.DefaultSoftLimits;
            if (service == null || !service.IsConnected)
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

        private static string[] Tokenize(string response)
        {
            StringBuilder cleaned = new StringBuilder(response.Length);
            for (int i = 0; i < response.Length; i++)
            {
                char ch = response[i];
                cleaned.Append(char.IsControl(ch) ? ' ' : ch);
            }
            return cleaned.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static bool TryParseFiniteDouble(string token, out double value)
        {
            return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !double.IsNaN(value)
                && !double.IsInfinity(value);
        }
    }
}
