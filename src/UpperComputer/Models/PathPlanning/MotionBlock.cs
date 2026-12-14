using System;
using UpperComputer.Models;

namespace UpperComputer.Models.PathPlanning
{
    public enum MotionBlockKind
    {
        Rapid = 0,
        Dwell = 1,
        Linear = 2,
        Arc = 3,
        Pvt = 4,
        Spline = 5
    }

    public abstract class MotionBlock
    {
        public MotionBlockKind Kind { get; }
        public int ContourIndex { get; }
        public GeoPoint Start { get; }
        public GeoPoint End { get; }

        protected MotionBlock(MotionBlockKind kind, int contourIndex, GeoPoint start, GeoPoint end)
        {
            Kind = kind;
            ContourIndex = contourIndex;
            Start = start != null ? new GeoPoint(start.X, start.Y) : new GeoPoint(0, 0);
            End = end != null ? new GeoPoint(end.X, end.Y) : new GeoPoint(0, 0);
        }

        public abstract double PathLengthMm { get; }
    }

    public sealed class RapidBlock : MotionBlock
    {
        private readonly double _lengthMm;

        public double SpeedMmPerSec { get; }
        public override double PathLengthMm { get { return _lengthMm; } }

        public RapidBlock(int contourIndex, GeoPoint start, GeoPoint end, double speedMmPerSec)
            : base(MotionBlockKind.Rapid, contourIndex, start, end)
        {
            SpeedMmPerSec = speedMmPerSec;
            _lengthMm = PathPrimitive.Distance(start, end);
        }
    }

    public sealed class DwellBlock : MotionBlock
    {
        public double DwellTimeMs { get; }
        public override double PathLengthMm { get { return 0.0; } }

        public DwellBlock(int contourIndex, GeoPoint position, double dwellTimeMs = 0.0)
            : base(MotionBlockKind.Dwell, contourIndex, position, position)
        {
            DwellTimeMs = Math.Max(0.0, dwellTimeMs);
        }
    }

    public sealed class LinearBlock : MotionBlock
    {
        private readonly double _lengthMm;

        public double FeedrateMmPerSec { get; }

        /// <summary>When specified, emitter uses TM mode (time-division / step-timed linear move) instead of F mode.</summary>
        public double? MoveTimeMs { get; }

        public override double PathLengthMm { get { return _lengthMm; } }

        public LinearBlock(
            int contourIndex,
            GeoPoint start,
            GeoPoint end,
            double feedrateMmPerSec,
            double? moveTimeMs = null)
            : base(MotionBlockKind.Linear, contourIndex, start, end)
        {
            FeedrateMmPerSec = feedrateMmPerSec;
            MoveTimeMs = moveTimeMs;
            _lengthMm = PathPrimitive.Distance(start, end);
        }
    }

    public sealed class ArcBlock : MotionBlock
    {
        private readonly double _lengthMm;

        public GeoPoint Center { get; }
        public double Radius { get; }
        public double StartAngleDeg { get; }
        public double SweepAngleDeg { get; }
        public bool IsClockwiseInMachine { get; }
        public bool IsFullCircle { get { return Math.Abs(Math.Abs(SweepAngleDeg) - 360.0) < 1e-6; } }
        public double FeedrateMmPerSec { get; }
        public override double PathLengthMm { get { return _lengthMm; } }

        /// <summary>Incremental center X offset from arc start (PMAC I parameter under INC(R)).</summary>
        public double CenterOffsetI { get { return Center.X - Start.X; } }

        /// <summary>Incremental center Y offset from arc start (PMAC J parameter under INC(R)).</summary>
        public double CenterOffsetJ { get { return Center.Y - Start.Y; } }

        public ArcBlock(
            int contourIndex,
            GeoPoint start,
            GeoPoint end,
            GeoPoint center,
            double radius,
            double startAngleDeg,
            double sweepAngleDeg,
            bool isClockwiseInMachine,
            double feedrateMmPerSec)
            : base(MotionBlockKind.Arc, contourIndex, start, end)
        {
            Center = new GeoPoint(center.X, center.Y);
            Radius = radius;
            StartAngleDeg = startAngleDeg;
            SweepAngleDeg = sweepAngleDeg;
            IsClockwiseInMachine = isClockwiseInMachine;
            FeedrateMmPerSec = feedrateMmPerSec;
            _lengthMm = Math.Abs(sweepAngleDeg) * Math.PI / 180.0 * radius;
        }
    }

    public sealed class PvtBlock : MotionBlock
    {
        private readonly double _chordLengthMm;

        public GeoPoint StartVelocityMmPerSec { get; }
        public GeoPoint EndVelocityMmPerSec { get; }
        public double TimeMs { get; }
        public bool IsChainEnd { get; }

        public override double PathLengthMm { get { return _chordLengthMm; } }

        public PvtBlock(
            int contourIndex,
            GeoPoint start,
            GeoPoint end,
            GeoPoint startVelocityMmPerSec,
            GeoPoint endVelocityMmPerSec,
            double timeMs,
            bool isChainEnd = false)
            : base(MotionBlockKind.Pvt, contourIndex, start, end)
        {
            StartVelocityMmPerSec = new GeoPoint(startVelocityMmPerSec.X, startVelocityMmPerSec.Y);
            EndVelocityMmPerSec = new GeoPoint(endVelocityMmPerSec.X, endVelocityMmPerSec.Y);
            TimeMs = timeMs;
            IsChainEnd = isChainEnd;
            _chordLengthMm = PathPrimitive.Distance(start, end);
        }
    }

    public sealed class SplineBlock : MotionBlock
    {
        private readonly double _chordLengthMm;

        /// <summary>Point actually written into the PMAC SPLINE1 program (may be 5-point pre-compensated).</summary>
        public GeoPoint ProgrammedPoint { get; }

        /// <summary>Original nominal knot on the reference curve before pre-compensation.</summary>
        public GeoPoint NominalPoint { get; }

        public double SegmentTimeMs { get; }
        public bool IsPreCompensated { get; }
        public override double PathLengthMm { get { return _chordLengthMm; } }

        public SplineBlock(
            int contourIndex,
            GeoPoint previousNominalPoint,
            GeoPoint nominalPoint,
            GeoPoint programmedPoint,
            double segmentTimeMs,
            bool isPreCompensated)
            : base(MotionBlockKind.Spline, contourIndex, previousNominalPoint, nominalPoint)
        {
            NominalPoint = new GeoPoint(nominalPoint.X, nominalPoint.Y);
            ProgrammedPoint = new GeoPoint(programmedPoint.X, programmedPoint.Y);
            SegmentTimeMs = segmentTimeMs;
            IsPreCompensated = isPreCompensated;
            _chordLengthMm = PathPrimitive.Distance(previousNominalPoint, nominalPoint);
        }
    }
}
