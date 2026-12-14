namespace UpperComputer.Models
{
    /// <summary>X/Y stage travel bounds in millimeters relative to machine zero.</summary>
    public sealed class StageBounds
    {
        public const double CountsPerMm = 1000.0;

        // Measured 2026-12-14 on Clipper (PLC 14 soft limits / hard limits).
        public static readonly StageBounds DefaultSoftLimits = new StageBounds(-118.0, 260.0, -49.0, 160.0, false);
        public static readonly StageBounds MeasuredHardLimits = new StageBounds(-123.39, 265.09, -53.95, 165.30, false);

        public double XMinMm { get; }
        public double XMaxMm { get; }
        public double YMinMm { get; }
        public double YMaxMm { get; }
        public bool FromController { get; }

        public double WidthMm { get { return XMaxMm - XMinMm; } }
        public double HeightMm { get { return YMaxMm - YMinMm; } }

        public StageBounds(double xMinMm, double xMaxMm, double yMinMm, double yMaxMm, bool fromController)
        {
            XMinMm = xMinMm;
            XMaxMm = xMaxMm;
            YMinMm = yMinMm;
            YMaxMm = yMaxMm;
            FromController = fromController;
        }

        public bool Contains(double xMm, double yMm)
        {
            return xMm >= XMinMm && xMm <= XMaxMm && yMm >= YMinMm && yMm <= YMaxMm;
        }
    }
}
