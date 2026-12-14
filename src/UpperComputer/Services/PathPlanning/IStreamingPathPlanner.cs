using System;
using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning.Strategies;

namespace UpperComputer.Services.PathPlanning
{
    public sealed class StreamingOptions
    {
        public double MinStepMm { get; set; } = 0.25;
        public double MaxSpeedMmPerSec { get; set; } = 25.0;
        public double MaxAccelMmPerSec2 { get; set; } = 200.0;
        public double MinSegmentMs { get; set; } = 10.0;
        public double MaxSegmentMs { get; set; } = 4000.0;
        public bool ClampToBounds { get; set; } = true;
    }

    /// <summary>Stage 4 freehand rotary-buffer streaming seam converting live drawing samples into bounded PVT blocks.</summary>
    public interface IStreamingPathPlanner
    {
        bool IsStreaming { get; }
        int BoundsClampCount { get; }

        void BeginStream(WorkspaceTransform transform, StageBounds activeBounds, StreamingOptions options = null);
        IReadOnlyList<PvtBlock> PushPoint(GeoPoint drawingPoint, double timestampMs);
        IReadOnlyList<PvtBlock> EndStream();
    }

    /// <summary>Offline incremental 2-point-lookahead PVT stream planner ready to feed PMAC OPEN ROT in Stage 4.</summary>
    public sealed class IncrementalPvtStreamPlanner : IStreamingPathPlanner
    {
        private struct TimedPoint
        {
            public GeoPoint Point;
            public double TimeMs;
        }

        private WorkspaceTransform _transform;
        private StageBounds _bounds;
        private StreamingOptions _options;
        private readonly List<TimedPoint> _buffer = new List<TimedPoint>();
        private GeoPoint _lastEmittedVelocity = new GeoPoint(0, 0);
        private bool _isStreaming;
        private int _boundsClampCount;

        public bool IsStreaming { get { return _isStreaming; } }
        public int BoundsClampCount { get { return _boundsClampCount; } }

        public void BeginStream(WorkspaceTransform transform, StageBounds activeBounds, StreamingOptions options = null)
        {
            if (transform == null) throw new ArgumentNullException("transform");
            if (activeBounds == null) throw new ArgumentNullException("activeBounds");

            _transform = transform;
            _bounds = activeBounds;
            _options = options ?? new StreamingOptions();
            _buffer.Clear();
            _lastEmittedVelocity = new GeoPoint(0, 0);
            _boundsClampCount = 0;
            _isStreaming = true;
        }

        public IReadOnlyList<PvtBlock> PushPoint(GeoPoint drawingPoint, double timestampMs)
        {
            if (!_isStreaming)
            {
                throw new InvalidOperationException("Call BeginStream before pushing points.");
            }
            if (drawingPoint == null)
            {
                throw new ArgumentNullException("drawingPoint");
            }

            GeoPoint machinePt = _transform.TransformPoint(drawingPoint);
            if (!_bounds.Contains(machinePt.X, machinePt.Y))
            {
                _boundsClampCount++;
                if (_options.ClampToBounds)
                {
                    machinePt = new GeoPoint(
                        Clamp(machinePt.X, _bounds.XMinMm, _bounds.XMaxMm),
                        Clamp(machinePt.Y, _bounds.YMinMm, _bounds.YMaxMm));
                }
                else
                {
                    return new PvtBlock[0];
                }
            }

            if (_buffer.Count > 0)
            {
                TimedPoint prev = _buffer[_buffer.Count - 1];
                double dist = PathPrimitive.Distance(prev.Point, machinePt);
                if (dist < _options.MinStepMm)
                {
                    return new PvtBlock[0];
                }
                if (timestampMs <= prev.TimeMs)
                {
                    timestampMs = prev.TimeMs + _options.MinSegmentMs;
                }
            }

            _buffer.Add(new TimedPoint { Point = machinePt, TimeMs = timestampMs });

            if (_buffer.Count < 3)
            {
                return new PvtBlock[0];
            }

            // Emit piece buffer[0] -> buffer[1] using buffer[2] as 1-point lookahead for smooth tangent velocity at buffer[1].
            TimedPoint p0 = _buffer[0];
            TimedPoint p1 = _buffer[1];
            TimedPoint p2 = _buffer[2];

            GeoPoint vEnd = EstimateSmoothVelocity(p0, p1, p2);
            List<PvtBlock> emitted = EmitSubdividedPvt(p0.Point, p1.Point, _lastEmittedVelocity, vEnd, p1.TimeMs - p0.TimeMs, false);
            _lastEmittedVelocity = vEnd;
            _buffer.RemoveAt(0);
            return emitted;
        }

        public IReadOnlyList<PvtBlock> EndStream()
        {
            if (!_isStreaming)
            {
                return new PvtBlock[0];
            }

            _isStreaming = false;
            List<PvtBlock> flushed = new List<PvtBlock>();
            if (_buffer.Count >= 2)
            {
                TimedPoint p0 = _buffer[0];
                TimedPoint p1 = _buffer[1];
                double dtMs = Math.Max(_options.MinSegmentMs, p1.TimeMs - p0.TimeMs);
                flushed.AddRange(EmitSubdividedPvt(p0.Point, p1.Point, _lastEmittedVelocity, new GeoPoint(0, 0), dtMs, true));
            }
            else if (_buffer.Count == 1 && SpeedOf(_lastEmittedVelocity) > 1e-3)
            {
                // Decelerate to rest in place if stream ended with residual velocity.
                GeoPoint p = _buffer[0].Point;
                double decelMs = Math.Max(_options.MinSegmentMs, SpeedOf(_lastEmittedVelocity) / Math.Max(1.0, _options.MaxAccelMmPerSec2) * 1000.0);
                flushed.Add(new PvtBlock(0, p, p, _lastEmittedVelocity, new GeoPoint(0, 0), Math.Min(_options.MaxSegmentMs, decelMs), true));
            }

            _buffer.Clear();
            _lastEmittedVelocity = new GeoPoint(0, 0);
            return flushed;
        }

        private GeoPoint EstimateSmoothVelocity(TimedPoint p0, TimedPoint p1, TimedPoint p2)
        {
            double dtTotalSec = Math.Max(_options.MinSegmentMs / 1000.0, (p2.TimeMs - p0.TimeMs) / 1000.0);
            double vx = (p2.Point.X - p0.Point.X) / dtTotalSec;
            double vy = (p2.Point.Y - p0.Point.Y) / dtTotalSec;

            // Enforce speed cap and local chord safety limit to prevent Hermite overshoot.
            double speed = Math.Sqrt(vx * vx + vy * vy);
            double d01 = PathPrimitive.Distance(p0.Point, p1.Point);
            double dt01Sec = Math.Max(_options.MinSegmentMs / 1000.0, (p1.TimeMs - p0.TimeMs) / 1000.0);
            double maxSafeSpeed = Math.Min(_options.MaxSpeedMmPerSec, Math.Max(0.5, 1.5 * d01 / dt01Sec));

            if (speed > maxSafeSpeed && speed > 1e-9)
            {
                double scale = maxSafeSpeed / speed;
                vx *= scale;
                vy *= scale;
            }
            return new GeoPoint(vx, vy);
        }

        private List<PvtBlock> EmitSubdividedPvt(
            GeoPoint p0,
            GeoPoint p1,
            GeoPoint v0,
            GeoPoint v1,
            double requestedDtMs,
            bool isChainEnd)
        {
            List<PvtBlock> list = new List<PvtBlock>();
            double dist = PathPrimitive.Distance(p0, p1);
            double minTimeForSpeedMs = dist / Math.Max(0.5, _options.MaxSpeedMmPerSec) * 1000.0;
            double dtMs = Math.Max(_options.MinSegmentMs, Math.Max(requestedDtMs, minTimeForSpeedMs));

            double maxSeg = Math.Min(PmacPvtStrategy.MaxPvtSegmentMs, Math.Max(_options.MinSegmentMs, _options.MaxSegmentMs));
            int pieces = dtMs > maxSeg ? (int)Math.Ceiling(dtMs / (maxSeg * 0.85)) : 1;
            double pieceMs = dtMs / pieces;
            double totalSec = dtMs / 1000.0;

            GeoPoint curP = p0;
            GeoPoint curV = v0;
            for (int i = 1; i <= pieces; i++)
            {
                GeoPoint nextP;
                GeoPoint nextV;
                if (i == pieces)
                {
                    nextP = p1;
                    nextV = isChainEnd ? new GeoPoint(0, 0) : v1;
                }
                else
                {
                    double hx, hy, hvx, hvy, hacc;
                    TrajectoryKinematics.EvaluateCubicHermite(
                        p0, p1, v0, v1, totalSec, (double)i / pieces,
                        out hx, out hy, out hvx, out hvy, out hacc);
                    nextP = new GeoPoint(hx, hy);
                    nextV = new GeoPoint(hvx, hvy);
                }

                list.Add(new PvtBlock(0, curP, nextP, curV, nextV, pieceMs, isChainEnd && i == pieces));
                curP = nextP;
                curV = nextV;
            }
            return list;
        }

        private static double SpeedOf(GeoPoint v)
        {
            return Math.Sqrt(v.X * v.X + v.Y * v.Y);
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
