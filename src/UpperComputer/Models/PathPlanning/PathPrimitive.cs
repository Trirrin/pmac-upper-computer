using System;
using System.Collections.Generic;
using UpperComputer.Models;

namespace UpperComputer.Models.PathPlanning
{
    /// <summary>Immutable machine-space geometric primitive (line or circular arc).</summary>
    public abstract class PathPrimitive
    {
        public string SourceShapeId { get; }
        public string SourceLayer { get; }

        public abstract GeoPoint Start { get; }
        public abstract GeoPoint End { get; }
        public abstract double Length { get; }

        protected PathPrimitive(string sourceShapeId, string sourceLayer)
        {
            SourceShapeId = sourceShapeId;
            SourceLayer = sourceLayer;
        }

        public abstract PathPrimitive Reversed();
        public abstract GeoPoint EvaluateAtDistance(double distanceMm);
        public abstract GeoPoint TangentAtStart();
        public abstract GeoPoint TangentAtEnd();
        public abstract GeoPoint TangentAtDistance(double distanceMm);

        internal static double Distance(GeoPoint a, GeoPoint b)
        {
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }

    public sealed class LinePrimitive : PathPrimitive
    {
        private readonly GeoPoint _start;
        private readonly GeoPoint _end;
        private readonly double _length;

        public override GeoPoint Start { get { return new GeoPoint(_start.X, _start.Y); } }
        public override GeoPoint End { get { return new GeoPoint(_end.X, _end.Y); } }
        public override double Length { get { return _length; } }

        public LinePrimitive(GeoPoint start, GeoPoint end, string sourceShapeId = null, string sourceLayer = null)
            : base(sourceShapeId, sourceLayer)
        {
            if (start == null) throw new ArgumentNullException("start");
            if (end == null) throw new ArgumentNullException("end");
            _start = new GeoPoint(start.X, start.Y);
            _end = new GeoPoint(end.X, end.Y);
            _length = Distance(_start, _end);
        }

        public override PathPrimitive Reversed()
        {
            return new LinePrimitive(_end, _start, SourceShapeId, SourceLayer);
        }

        public override GeoPoint EvaluateAtDistance(double distanceMm)
        {
            if (_length <= 1e-12)
            {
                return new GeoPoint(_start.X, _start.Y);
            }
            double t = Math.Max(0.0, Math.Min(1.0, distanceMm / _length));
            return new GeoPoint(
                _start.X + (_end.X - _start.X) * t,
                _start.Y + (_end.Y - _start.Y) * t);
        }

        public override GeoPoint TangentAtStart()
        {
            return UnitDirection();
        }

        public override GeoPoint TangentAtEnd()
        {
            return UnitDirection();
        }

        public override GeoPoint TangentAtDistance(double distanceMm)
        {
            return UnitDirection();
        }

        private GeoPoint UnitDirection()
        {
            if (_length <= 1e-12)
            {
                return new GeoPoint(1.0, 0.0);
            }
            return new GeoPoint((_end.X - _start.X) / _length, (_end.Y - _start.Y) / _length);
        }
    }

    public sealed class ArcPrimitive : PathPrimitive
    {
        private readonly GeoPoint _center;
        private readonly GeoPoint _start;
        private readonly GeoPoint _end;
        private readonly double _length;

        public GeoPoint Center { get { return new GeoPoint(_center.X, _center.Y); } }
        public double Radius { get; }
        public double StartAngleDeg { get; }

        /// <summary>Signed sweep in machine (X,Y) degrees: positive = CCW (CIRCLE2), negative = CW (CIRCLE1).</summary>
        public double SweepAngleDeg { get; }

        public bool IsFullCircle { get { return Math.Abs(Math.Abs(SweepAngleDeg) - 360.0) < 1e-6; } }
        public bool IsClockwiseInMachine { get { return SweepAngleDeg < 0.0; } }

        public override GeoPoint Start { get { return new GeoPoint(_start.X, _start.Y); } }
        public override GeoPoint End { get { return new GeoPoint(_end.X, _end.Y); } }
        public override double Length { get { return _length; } }

        public ArcPrimitive(
            GeoPoint center,
            double radius,
            double startAngleDeg,
            double sweepAngleDeg,
            string sourceShapeId = null,
            string sourceLayer = null)
            : base(sourceShapeId, sourceLayer)
        {
            if (center == null) throw new ArgumentNullException("center");
            if (radius <= 0 || double.IsNaN(radius) || double.IsInfinity(radius))
            {
                throw new ArgumentOutOfRangeException("radius", "Arc radius must be positive.");
            }
            if (Math.Abs(sweepAngleDeg) < 1e-9 || double.IsNaN(sweepAngleDeg) || double.IsInfinity(sweepAngleDeg))
            {
                throw new ArgumentOutOfRangeException("sweepAngleDeg", "Arc sweep angle must be non-zero.");
            }

            _center = new GeoPoint(center.X, center.Y);
            Radius = radius;
            StartAngleDeg = WorkspaceTransform.NormalizeAngle360(startAngleDeg);
            SweepAngleDeg = sweepAngleDeg;
            _length = Math.Abs(sweepAngleDeg) * Math.PI / 180.0 * radius;
            _start = PointAtAngleDeg(StartAngleDeg);
            _end = IsFullCircle ? new GeoPoint(_start.X, _start.Y) : PointAtAngleDeg(StartAngleDeg + SweepAngleDeg);
        }

        public GeoPoint PointAtAngleDeg(double angleDeg)
        {
            double rad = angleDeg * Math.PI / 180.0;
            return new GeoPoint(_center.X + Radius * Math.Cos(rad), _center.Y + Radius * Math.Sin(rad));
        }

        public override PathPrimitive Reversed()
        {
            double newStart = IsFullCircle
                ? StartAngleDeg
                : WorkspaceTransform.NormalizeAngle360(StartAngleDeg + SweepAngleDeg);
            return new ArcPrimitive(_center, Radius, newStart, -SweepAngleDeg, SourceShapeId, SourceLayer);
        }

        public ArcPrimitive RotateStartAngle(double newStartAngleDeg)
        {
            if (!IsFullCircle)
            {
                throw new InvalidOperationException("Only full-circle arcs can rotate their start angle.");
            }
            return new ArcPrimitive(_center, Radius, newStartAngleDeg, SweepAngleDeg, SourceShapeId, SourceLayer);
        }

        public override GeoPoint EvaluateAtDistance(double distanceMm)
        {
            if (_length <= 1e-12)
            {
                return Start;
            }
            double t = Math.Max(0.0, Math.Min(1.0, distanceMm / _length));
            if (t >= 1.0 && IsFullCircle)
            {
                return Start;
            }
            return PointAtAngleDeg(StartAngleDeg + SweepAngleDeg * t);
        }

        public override GeoPoint TangentAtStart()
        {
            return TangentAtAngleDeg(StartAngleDeg);
        }

        public override GeoPoint TangentAtEnd()
        {
            return TangentAtAngleDeg(StartAngleDeg + SweepAngleDeg);
        }

        public override GeoPoint TangentAtDistance(double distanceMm)
        {
            double t = _length <= 1e-12 ? 0.0 : Math.Max(0.0, Math.Min(1.0, distanceMm / _length));
            return TangentAtAngleDeg(StartAngleDeg + SweepAngleDeg * t);
        }

        private GeoPoint TangentAtAngleDeg(double angleDeg)
        {
            double rad = angleDeg * Math.PI / 180.0;
            double sign = SweepAngleDeg >= 0.0 ? 1.0 : -1.0;
            return new GeoPoint(-sign * Math.Sin(rad), sign * Math.Cos(rad));
        }

        /// <summary>Returns true if angleDeg lies on this arc's swept interval.</summary>
        public bool ContainsAngleDeg(double angleDeg, double toleranceDeg = 1e-7)
        {
            if (IsFullCircle)
            {
                return true;
            }
            double normTarget = WorkspaceTransform.NormalizeAngle360(angleDeg);
            double normStart = WorkspaceTransform.NormalizeAngle360(StartAngleDeg);
            if (SweepAngleDeg > 0.0)
            {
                double rel = WorkspaceTransform.NormalizeAngle360(normTarget - normStart);
                return rel <= SweepAngleDeg + toleranceDeg || (360.0 - rel) <= toleranceDeg;
            }
            else
            {
                double rel = WorkspaceTransform.NormalizeAngle360(normStart - normTarget);
                return rel <= -SweepAngleDeg + toleranceDeg || (360.0 - rel) <= toleranceDeg;
            }
        }
    }

    /// <summary>Ordered contiguous chain of machine-space primitives.</summary>
    public sealed class PathContour
    {
        private readonly List<PathPrimitive> _primitives;
        private readonly double _totalLengthMm;

        public int Index { get; }
        public IReadOnlyList<PathPrimitive> Primitives { get { return _primitives; } }
        public bool IsClosed { get; }
        public GeoPoint StartPoint { get { return _primitives.Count == 0 ? new GeoPoint(0, 0) : _primitives[0].Start; } }
        public GeoPoint EndPoint { get { return _primitives.Count == 0 ? new GeoPoint(0, 0) : _primitives[_primitives.Count - 1].End; } }
        public double TotalLengthMm { get { return _totalLengthMm; } }

        public bool IsSingleFullCircle
        {
            get
            {
                if (_primitives.Count != 1)
                {
                    return false;
                }
                ArcPrimitive arc = _primitives[0] as ArcPrimitive;
                return arc != null && arc.IsFullCircle;
            }
        }

        public PathContour(int index, IEnumerable<PathPrimitive> primitives, bool isClosed)
        {
            if (primitives == null) throw new ArgumentNullException("primitives");
            Index = index;
            _primitives = new List<PathPrimitive>(primitives);
            IsClosed = isClosed;
            double len = 0.0;
            for (int i = 0; i < _primitives.Count; i++)
            {
                len += _primitives[i].Length;
            }
            _totalLengthMm = len;
        }

        public PathContour WithIndex(int newIndex)
        {
            return new PathContour(newIndex, _primitives, IsClosed);
        }

        public PathContour Reversed(int? newIndex = null)
        {
            List<PathPrimitive> reversed = new List<PathPrimitive>(_primitives.Count);
            for (int i = _primitives.Count - 1; i >= 0; i--)
            {
                reversed.Add(_primitives[i].Reversed());
            }
            return new PathContour(newIndex ?? Index, reversed, IsClosed);
        }

        /// <summary>For closed contours, shifts the starting primitive (or circle start angle) to reduce rapid travel.</summary>
        public PathContour RotatedToStart(int primitiveIndex, double? circleStartAngleDeg = null, int? newIndex = null)
        {
            if (!IsClosed || _primitives.Count == 0)
            {
                return newIndex.HasValue ? WithIndex(newIndex.Value) : this;
            }

            if (IsSingleFullCircle && circleStartAngleDeg.HasValue)
            {
                ArcPrimitive circle = (ArcPrimitive)_primitives[0];
                return new PathContour(
                    newIndex ?? Index,
                    new PathPrimitive[] { circle.RotateStartAngle(circleStartAngleDeg.Value) },
                    true);
            }

            int count = _primitives.Count;
            int shift = ((primitiveIndex % count) + count) % count;
            List<PathPrimitive> rotated = new List<PathPrimitive>(count);
            for (int i = 0; i < count; i++)
            {
                rotated.Add(_primitives[(shift + i) % count]);
            }
            return new PathContour(newIndex ?? Index, rotated, true);
        }
    }
}
