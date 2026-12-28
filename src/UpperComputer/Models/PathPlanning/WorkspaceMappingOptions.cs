using System;
using UpperComputer.Models;

namespace UpperComputer.Models.PathPlanning
{
    /// <summary>
    /// Where the drawing goes on the stage. The two fit modes centre its bounding box in the safe
    /// area; AnchorToMachineOrigin puts the corner that lies top-left on the stage, once the drawing
    /// is turned and flipped, on the machine origin plus the offsets; Manual puts the drawing's own
    /// (0, 0) there with the given scale.
    /// </summary>
    public enum WorkspaceMappingMode
    {
        FitPreserveScale = 0,
        FitFillWorkspace = 1,
        AnchorToMachineOrigin = 2,
        Manual = 3
    }

    /// <summary>Axis-aligned 2D bounding box in millimeters.</summary>
    public sealed class GeoBounds
    {
        public static readonly GeoBounds Empty = new GeoBounds(0, 0, 0, 0, true);

        public double MinX { get; }
        public double MinY { get; }
        public double MaxX { get; }
        public double MaxY { get; }
        public bool IsEmpty { get; }

        public double Width { get { return IsEmpty ? 0.0 : MaxX - MinX; } }
        public double Height { get { return IsEmpty ? 0.0 : MaxY - MinY; } }
        public GeoPoint Center { get { return new GeoPoint((MinX + MaxX) * 0.5, (MinY + MaxY) * 0.5); } }

        public GeoBounds(double minX, double minY, double maxX, double maxY)
            : this(minX, minY, maxX, maxY, false)
        {
        }

        private GeoBounds(double minX, double minY, double maxX, double maxY, bool isEmpty)
        {
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
            IsEmpty = isEmpty;
        }

        public static GeoBounds FromStageBounds(StageBounds bounds)
        {
            if (bounds == null)
            {
                throw new ArgumentNullException("bounds");
            }
            return new GeoBounds(bounds.XMinMm, bounds.YMinMm, bounds.XMaxMm, bounds.YMaxMm);
        }

        public bool Contains(double x, double y, double tolerance = 0.0)
        {
            if (IsEmpty)
            {
                return false;
            }
            return x >= MinX - tolerance
                && x <= MaxX + tolerance
                && y >= MinY - tolerance
                && y <= MaxY + tolerance;
        }
    }

    public sealed class WorkspaceMappingOptions
    {
        public WorkspaceMappingMode Mode { get; set; } = WorkspaceMappingMode.FitPreserveScale;

        /// <summary>Maps CAD +Y up to physical #2+ down when true.</summary>
        public bool InvertY { get; set; } = true;

        public double MarginMm { get; set; } = 5.0;

        /// <summary>Uniform scale factor used in Manual mode (must be positive).</summary>
        public double Scale { get; set; } = 1.0;

        /// <summary>Machine X (mm) the anchored point lands on: the drawing's top-left corner in AnchorToMachineOrigin mode, its own origin in Manual mode.</summary>
        public double OffsetXMm { get; set; }

        /// <summary>Machine Y (mm) the anchored point lands on: the drawing's top-left corner in AnchorToMachineOrigin mode, its own origin in Manual mode.</summary>
        public double OffsetYMm { get; set; }

        /// <summary>CCW rotation in drawing space (degrees).</summary>
        public double RotationDeg { get; set; }

        public WorkspaceMappingOptions Clone()
        {
            return new WorkspaceMappingOptions
            {
                Mode = Mode,
                InvertY = InvertY,
                MarginMm = MarginMm,
                Scale = Scale,
                OffsetXMm = OffsetXMm,
                OffsetYMm = OffsetYMm,
                RotationDeg = RotationDeg
            };
        }
    }

    /// <summary>Immutable affine transform mapping CAD drawing coordinates (mm, +Y up) to PMAC machine coordinates (mm).</summary>
    public sealed class WorkspaceTransform
    {
        private readonly double _cos;
        private readonly double _sin;

        public GeoPoint DrawingPivot { get; }
        public GeoPoint MachineAnchor { get; }
        public double Scale { get; }
        public double RotationDeg { get; }
        public bool InvertY { get; }
        public GeoBounds DrawingBounds { get; }
        public GeoBounds MappedBounds { get; }
        public GeoBounds SafeBounds { get; }
        public bool WasAutoScaledDown { get; }

        public bool FlipsOrientation { get { return InvertY; } }

        public WorkspaceTransform(
            GeoPoint drawingPivot,
            GeoPoint machineAnchor,
            double scale,
            double rotationDeg,
            bool invertY,
            GeoBounds drawingBounds,
            GeoBounds mappedBounds,
            GeoBounds safeBounds,
            bool wasAutoScaledDown)
        {
            if (scale <= 0 || double.IsNaN(scale) || double.IsInfinity(scale))
            {
                throw new ArgumentOutOfRangeException("scale", "Scale must be a finite positive number.");
            }

            DrawingPivot = drawingPivot != null ? new GeoPoint(drawingPivot.X, drawingPivot.Y) : new GeoPoint(0, 0);
            MachineAnchor = machineAnchor != null ? new GeoPoint(machineAnchor.X, machineAnchor.Y) : new GeoPoint(0, 0);
            Scale = scale;
            RotationDeg = rotationDeg;
            InvertY = invertY;
            DrawingBounds = drawingBounds ?? GeoBounds.Empty;
            MappedBounds = mappedBounds ?? GeoBounds.Empty;
            SafeBounds = safeBounds ?? GeoBounds.Empty;
            WasAutoScaledDown = wasAutoScaledDown;

            double rad = rotationDeg * Math.PI / 180.0;
            _cos = Math.Cos(rad);
            _sin = Math.Sin(rad);
        }

        public GeoPoint TransformPoint(GeoPoint drawingPoint)
        {
            double dx = drawingPoint.X - DrawingPivot.X;
            double dy = drawingPoint.Y - DrawingPivot.Y;
            double rx = dx * _cos - dy * _sin;
            double ry = dx * _sin + dy * _cos;
            double xm = MachineAnchor.X + Scale * rx;
            double ym = MachineAnchor.Y + (InvertY ? -Scale * ry : Scale * ry);
            return new GeoPoint(xm, ym);
        }

        public GeoPoint InverseTransformPoint(GeoPoint machinePoint)
        {
            double rx = (machinePoint.X - MachineAnchor.X) / Scale;
            double ry = (machinePoint.Y - MachineAnchor.Y) / Scale;
            if (InvertY)
            {
                ry = -ry;
            }
            double dx = rx * _cos + ry * _sin;
            double dy = -rx * _sin + ry * _cos;
            return new GeoPoint(DrawingPivot.X + dx, DrawingPivot.Y + dy);
        }

        /// <summary>Transforms a drawing-space circular arc into machine space, flipping sweep sign when Y is inverted.</summary>
        public ArcPrimitive TransformArc(
            GeoPoint center,
            double radius,
            double startAngleDeg,
            double sweepAngleDeg,
            string sourceShapeId = null,
            string sourceLayer = null)
        {
            GeoPoint mappedCenter = TransformPoint(center);
            double mappedRadius = radius * Scale;

            double startRad = startAngleDeg * Math.PI / 180.0;
            GeoPoint drawingStart = new GeoPoint(
                center.X + radius * Math.Cos(startRad),
                center.Y + radius * Math.Sin(startRad));
            GeoPoint mappedStart = TransformPoint(drawingStart);

            double mappedStartDeg = Math.Atan2(mappedStart.Y - mappedCenter.Y, mappedStart.X - mappedCenter.X) * 180.0 / Math.PI;
            mappedStartDeg = NormalizeAngle360(mappedStartDeg);

            double mappedSweepDeg = FlipsOrientation ? -sweepAngleDeg : sweepAngleDeg;
            return new ArcPrimitive(
                mappedCenter,
                mappedRadius,
                mappedStartDeg,
                mappedSweepDeg,
                sourceShapeId,
                sourceLayer);
        }

        public static double NormalizeAngle360(double angleDeg)
        {
            double a = angleDeg % 360.0;
            if (a < 0.0)
            {
                a += 360.0;
            }
            if (a >= 360.0)
            {
                a = 0.0;
            }
            return a;
        }
    }
}
