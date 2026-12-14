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
