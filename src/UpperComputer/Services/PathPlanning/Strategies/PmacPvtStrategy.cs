using System;
using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning.Strategies
{
    /// <summary>PMAC cubic Hermite PVT interpolation with curvature speed limiting, zero end velocities, and T <= 4000 ms subdivision.</summary>
    public sealed class PmacPvtStrategy : IInterpolationStrategy
    {
        public const double MinPvtSegmentMs = 5.0;
        public const double MaxPvtSegmentMs = 4000.0;
        private const double MaxArcStepDeg = 15.0;
        private const int MinSegmentsPerFullCircle = 8;

        public string Id { get { return "pmac-pvt"; } }
        public string DisplayName { get { return "PMAC PVT 三次 Hermite"; } }
        public InterpolationCapabilities Capabilities { get; } = new InterpolationCapabilities(false);

        private sealed class PvtNode
        {
            public GeoPoint Point;
            public GeoPoint Tangent;
            public double MaxSpeedMmPerSec;
        }

        private sealed class PiecePlan
        {
            public PathPrimitive Primitive;
            public double PieceLengthMm;
            public double SpeedMmPerSec;
            public double StartLimitMm;
            public double EndLimitMm;
            public GeoPoint JunctionTangent;
        }

        public InterpolationResult Generate(
            IReadOnlyList<PathContour> orderedContours,
            PathPlanningOptions options)
        {
            List<MotionBlock> blocks = new List<MotionBlock>();
            List<TrajectorySample> samples = new List<TrajectorySample>();
            List<PlanDiagnostic> diagnostics = new List<PlanDiagnostic>();

            if (orderedContours == null || orderedContours.Count == 0)
            {
                return new InterpolationResult(blocks, samples, diagnostics);
            }

            GeoPoint currentPos = new GeoPoint(options.StartPositionMm.X, options.StartPositionMm.Y);
            double currentTimeMs = 0.0;
            double shortestPieceMs = double.PositiveInfinity;

            for (int c = 0; c < orderedContours.Count; c++)
            {
                PathContour contour = orderedContours[c];
                if (contour.Primitives.Count == 0)
                {
                    continue;
                }

                List<SmoothSubChain> subChains = TrajectoryKinematics.SplitSmoothSubChains(
                    contour,
                    options.CornerExactStopAngleDeg);

                for (int sIdx = 0; sIdx < subChains.Count; sIdx++)
                {
                    SmoothSubChain chain = subChains[sIdx];
                    TrajectoryKinematics.AppendRapidMove(
                        blocks,
                        samples,
                        ref currentTimeMs,
                        ref currentPos,
                        chain.StartPoint,
                        contour.Index,
                        options);

                    List<PvtNode> nodes = DiscretizeChain(chain, options);
                    if (nodes.Count < 2)
                    {
                        currentPos = chain.EndPoint;
                        continue;
                    }

                    double[] speeds = ComputeVelocityProfile(nodes, options);
                    EmitChainPvtBlocks(
                        nodes,
                        speeds,
                        contour.Index,
                        options,
                        blocks,
                        samples,
                        ref currentTimeMs,
                        ref shortestPieceMs);

                    blocks.Add(new DwellBlock(contour.Index, chain.EndPoint, 0.0));
                    currentPos = chain.EndPoint;
                }
            }

            TrajectoryKinematics.AddShortBlockTimeWarning(diagnostics, shortestPieceMs, "PVT 最短分段时长");
            return new InterpolationResult(blocks, samples, diagnostics);
        }

        private static List<PvtNode> DiscretizeChain(SmoothSubChain chain, PathPlanningOptions options)
        {
            // A piece leaves its chord by up to 4/27 of an end tangent vector, at most twice the piece's length: hence 27/8.
            double crossTrack = 27.0 / 8.0 * options.MaxChordErrorMm;
            int count = chain.Primitives.Count;
            PiecePlan[] pieces = new PiecePlan[count];
            PiecePlan before = null;
            for (int i = 0; i < count; i++)
            {
                PiecePlan piece = PlanPieces(chain.Primitives[i], count == 1, options);
                pieces[i] = piece;
                if (piece == null)
                {
                    continue;
                }

                if (before != null)
                {
                    BlendCorner(before, piece, crossTrack);
                }
                before = piece;
            }

            List<PvtNode> nodes = new List<PvtNode>();
            for (int i = 0; i < count; i++)
            {
                PiecePlan piece = pieces[i];
                if (piece == null)
                {
                    continue;
                }

                PathPrimitive prim = piece.Primitive;
                List<double> distances = NodeDistances(piece);
                int startIdx = nodes.Count == 0 ? 0 : 1;
                for (int k = startIdx; k < distances.Count; k++)
                {
                    GeoPoint tangent = prim.TangentAtDistance(distances[k]);
                    if (k == distances.Count - 1)
                    {
                        tangent = piece.JunctionTangent ?? tangent;
                    }
                    nodes.Add(new PvtNode
                    {
                        Point = prim.EvaluateAtDistance(distances[k]),
                        Tangent = tangent,
                        MaxSpeedMmPerSec = piece.SpeedMmPerSec
                    });
                }
            }

            // Drop degenerate duplicate nodes while preserving exact endpoints.
            List<PvtNode> cleaned = new List<PvtNode>(nodes.Count);
            for (int i = 0; i < nodes.Count; i++)
            {
                if (cleaned.Count == 0)
                {
                    cleaned.Add(nodes[i]);
                }
                else
                {
                    double d = PathPrimitive.Distance(cleaned[cleaned.Count - 1].Point, nodes[i].Point);
                    if (d >= 1e-4 || i == nodes.Count - 1)
                    {
                        if (d < 1e-6 && cleaned.Count > 1)
                        {
                            cleaned[cleaned.Count - 1] = nodes[i];
                        }
                        else if (d >= 1e-6)
                        {
                            cleaned.Add(nodes[i]);
                        }
                    }
                }
            }

            return cleaned;
        }

        /// <summary>Null for a line too short to carry a node.</summary>
        private static PiecePlan PlanPieces(PathPrimitive prim, bool alone, PathPlanningOptions options)
        {
            LinePrimitive line = prim as LinePrimitive;
            if (line == null)
            {
                return PlanArcPieces((ArcPrimitive)prim, options);
            }

            if (line.Length < 1e-6)
            {
                return null;
            }

            // Ensure enough interior nodes so start/end ramp pieces stay monotonic and <= 4000 ms.
            double maxLineStepMm = Math.Max(1.0, Math.Min(options.FeedrateMmPerSec * 2.5, 25.0));
            int segments = Math.Max(1, (int)Math.Ceiling(line.Length / maxLineStepMm));
            if (alone && segments < 3 && line.Length > 0.5)
            {
                segments = 3;
            }
            return new PiecePlan
            {
                Primitive = line,
                PieceLengthMm = line.Length / segments,
                SpeedMmPerSec = options.FeedrateMmPerSec
            };
        }

        private static PiecePlan PlanArcPieces(ArcPrimitive arc, PathPlanningOptions options)
        {
            double absSweep = Math.Abs(arc.SweepAngleDeg);
            double ratio = Math.Min(0.5, options.MaxChordErrorMm / Math.Max(arc.Radius, 1e-6));
            double maxStepRad = 2.0 * Math.Acos(Math.Max(-1.0, 1.0 - ratio));
            double maxStepDeg = Math.Min(MaxArcStepDeg, Math.Max(1.0, maxStepRad * 180.0 / Math.PI));

            int minArcSegs = arc.IsFullCircle ? MinSegmentsPerFullCircle : Math.Max(2, (int)Math.Ceiling(absSweep / MaxArcStepDeg));
            int segments = Math.Max(minArcSegs, (int)Math.Ceiling(absSweep / maxStepDeg));

            // Also ensure individual arc sub-segments never require T > 4000 ms even at curvature-limited speed.
            double curvSpeed = Math.Max(0.5, Math.Min(options.FeedrateMmPerSec, Math.Sqrt(options.MaxAccelMmPerSec2 * arc.Radius)));
            int timeSegs = (int)Math.Ceiling((arc.Length / curvSpeed) / 3.0);
            if (timeSegs > segments)
            {
                segments = timeSegs;
            }

            // PMAC calculates each PVT piece on the fly: keep piece time at or above the safe minimum
            // whenever the arc is long enough to allow it (tiny arcs keep their geometric subdivision).
            int floorSegs = (int)Math.Floor((arc.Length / curvSpeed) / (TrajectoryKinematics.MinimumSafeBlockMs / 1000.0));
            if (floorSegs >= 2 && floorSegs < segments)
            {
                segments = floorSegs;
            }

            return new PiecePlan
            {
                Primitive = arc,
                PieceLengthMm = arc.Length / segments,
                SpeedMmPerSec = curvSpeed
            };
        }

        private static void BlendCorner(PiecePlan before, PiecePlan after, double crossTrack)
        {
            PathPrimitive first = before.Primitive;
            PathPrimitive second = after.Primitive;
            GeoPoint a = first.TangentAtEnd();
            GeoPoint b = second.TangentAtStart();
            double turnRad = TrajectoryKinematics.TurningAngleDeg(a, b) * Math.PI / 180.0;
            if (turnRad <= 0.0)
            {
                return;
            }

            // The chord over the two pieces parts the turn as their lengths do, but stays inside the turn: curved pieces send it astray.
            double turnSign = a.X * b.Y - a.Y * b.X >= 0.0 ? 1.0 : -1.0;
            GeoPoint p = first.EvaluateAtDistance(first.Length - before.PieceLengthMm);
            GeoPoint q = second.EvaluateAtDistance(after.PieceLengthMm);
            double cx = q.X - p.X;
            double cy = q.Y - p.Y;
            double chordLen = Math.Sqrt(cx * cx + cy * cy);
            double along = cx * a.X + cy * a.Y;
            double across = turnSign * (cy * a.X - cx * a.Y);
            double shareRad = 0.0;
            if (chordLen > 1e-9 && along / chordLen < 0.999)
            {
                shareRad = Math.Max(0.0, Math.Min(turnRad, Math.Atan2(across, along)));
            }

            if (before.PieceLengthMm * Math.Sin(shareRad) > crossTrack || after.PieceLengthMm * Math.Sin(turnRad - shareRad) > crossTrack)
            {
                // Too long for its share of the turn as laid out: share the turn alike instead.
                shareRad = 0.5 * turnRad;
                before.EndLimitMm = crossTrack / Math.Sin(shareRad);
                after.StartLimitMm = before.EndLimitMm;
            }

            if (shareRad > 0.0)
            {
                double cos = Math.Cos(shareRad);
                double sin = turnSign * Math.Sin(shareRad);
                before.JunctionTangent = new GeoPoint(cos * a.X - sin * a.Y, cos * a.Y + sin * a.X);
            }
        }

        private static List<double> NodeDistances(PiecePlan piece)
        {
            double length = piece.Primitive.Length;
            double head = piece.StartLimitMm < piece.PieceLengthMm ? piece.StartLimitMm : 0.0;
            double tail = piece.EndLimitMm < piece.PieceLengthMm ? piece.EndLimitMm : 0.0;

            // Neither shortened piece may take more room than leaves a piece as long as itself between them.
            if (head > 0.0 && tail > 0.0 && length > 2.0 * Math.Min(head, tail))
            {
                head = Math.Min(head, length / 3.0);
                tail = Math.Min(tail, length / 3.0);
            }
            else
            {
                head = Math.Min(head, length / 2.0);
                tail = Math.Min(tail, length / 2.0);
            }

            double rest = length - head - tail;
            int middle = rest > 1e-9 ? Math.Max(1, (int)Math.Ceiling(rest / piece.PieceLengthMm)) : 0;
            List<double> distances = new List<double>(middle + 3) { 0.0 };
            if (head > 0.0)
            {
                distances.Add(head);
            }
            for (int k = 1; k <= middle; k++)
            {
                distances.Add(head + rest * k / middle);
            }
            if (tail > 0.0)
            {
                distances.Add(length);
            }
            return distances;
        }

        private static double[] ComputeVelocityProfile(List<PvtNode> nodes, PathPlanningOptions options)
        {
            int n = nodes.Count;
            double[] v = new double[n];
            double aMax = options.MaxAccelMmPerSec2;
            double minSec = MinPvtSegmentMs / 1000.0;

            for (int i = 0; i < n; i++)
            {
                v[i] = nodes[i].MaxSpeedMmPerSec;
            }

            // Cap local speeds so every segment satisfies T >= MinPvtSegmentMs without breaking C1 continuity.
            double[] ds = new double[n - 1];
            for (int i = 0; i < n - 1; i++)
            {
                ds[i] = PathPrimitive.Distance(nodes[i].Point, nodes[i + 1].Point);
                double segSpeedCap = ds[i] / minSec;
                if (segSpeedCap < v[i]) v[i] = segSpeedCap;
                if (segSpeedCap < v[i + 1]) v[i + 1] = segSpeedCap;
            }

            // Exact stop at both ends of every smooth sub-chain.
            v[0] = 0.0;
            v[n - 1] = 0.0;

            // Forward kinematic pass.
            for (int i = 1; i < n - 1; i++)
            {
                double vReachable = Math.Sqrt(v[i - 1] * v[i - 1] + 2.0 * aMax * ds[i - 1]);
                if (vReachable < v[i])
                {
                    v[i] = vReachable;
                }
            }

            // Backward kinematic pass.
            for (int i = n - 2; i >= 1; i--)
            {
                double vReachable = Math.Sqrt(v[i + 1] * v[i + 1] + 2.0 * aMax * ds[i]);
                if (vReachable < v[i])
                {
                    v[i] = vReachable;
                }
            }

            // Anti-overshoot pass: cap speed transitions across gentle bends so cubic Hermite stays within chord envelope.
            for (int i = 1; i < n - 1; i++)
            {
                double turnRad = TrajectoryKinematics.TurningAngleDeg(nodes[i - 1].Tangent, nodes[i].Tangent) * Math.PI / 180.0;
                if (turnRad > 0.02)
                {
                    double localMinStep = Math.Min(ds[i - 1], ds[i]);
                    double effectiveRadius = localMinStep / (2.0 * Math.Sin(turnRad * 0.5));
                    double cornerCap = Math.Sqrt(aMax * Math.Max(0.1, effectiveRadius));
                    if (cornerCap < v[i])
                    {
                        v[i] = cornerCap;
                    }
                }
            }

            // Re-run forward/backward pass after corner caps.
            for (int i = 1; i < n - 1; i++)
            {
                double vReachable = Math.Sqrt(v[i - 1] * v[i - 1] + 2.0 * aMax * ds[i - 1]);
                if (vReachable < v[i]) v[i] = vReachable;
            }
            for (int i = n - 2; i >= 1; i--)
            {
                double vReachable = Math.Sqrt(v[i + 1] * v[i + 1] + 2.0 * aMax * ds[i]);
                if (vReachable < v[i]) v[i] = vReachable;
            }

            return v;
        }

        private static void EmitChainPvtBlocks(
            List<PvtNode> nodes,
            double[] speeds,
            int contourIndex,
            PathPlanningOptions options,
            List<MotionBlock> blocks,
            List<TrajectorySample> samples,
            ref double currentTimeMs,
            ref double shortestPieceMs)
        {
            int lastIdx = nodes.Count - 1;

            for (int i = 0; i < lastIdx; i++)
            {
                GeoPoint p0 = nodes[i].Point;
                GeoPoint p1 = nodes[i + 1].Point;
                double ds = PathPrimitive.Distance(p0, p1);
                if (ds < 1e-7)
                {
                    continue;
                }

                double v0Mag = speeds[i];
                double v1Mag = speeds[i + 1];
                GeoPoint v0 = new GeoPoint(nodes[i].Tangent.X * v0Mag, nodes[i].Tangent.Y * v0Mag);
                GeoPoint v1 = new GeoPoint(nodes[i + 1].Tangent.X * v1Mag, nodes[i + 1].Tangent.Y * v1Mag);

                double tSec;
                double vAvg = 0.5 * (v0Mag + v1Mag);
                if (vAvg < 1e-6)
                {
                    // Single rest-to-rest span: satisfy both feedrate and acceleration bounds for cubic Hermite.
                    double tForFeed = 1.5 * ds / Math.Max(0.5, options.FeedrateMmPerSec);
                    double tForAccel = Math.Sqrt(6.0 * ds / Math.Max(1.0, options.MaxAccelMmPerSec2));
                    tSec = Math.Max(tForFeed, tForAccel);
                }
                else
                {
                    tSec = ds / vAvg;
                }

                double tMs = Math.Max(MinPvtSegmentMs, tSec * 1000.0);
                bool isLastSpan = (i == lastIdx - 1);

                // Guarantee PMAC piece time cap T <= 4000 ms by exact Hermite subdivision if needed.
                int subCount = tMs > MaxPvtSegmentMs ? (int)Math.Ceiling(tMs / 3500.0) : 1;
                double subDtMs = tMs / subCount;
                if (subDtMs < shortestPieceMs)
                {
                    shortestPieceMs = subDtMs;
                }
                double totalSec = tMs / 1000.0;

                GeoPoint subStart = p0;
                GeoPoint subVStart = v0;
                for (int s = 1; s <= subCount; s++)
                {
                    double tauEnd = (double)s / subCount;
                    GeoPoint subEnd;
                    GeoPoint subVEnd;
                    if (s == subCount)
                    {
                        subEnd = p1;
                        subVEnd = isLastSpan ? new GeoPoint(0.0, 0.0) : v1;
                    }
                    else
                    {
                        double hx, hy, hvx, hvy, hacc;
                        TrajectoryKinematics.EvaluateCubicHermite(
                            p0, p1, v0, v1, totalSec, tauEnd,
                            out hx, out hy, out hvx, out hvy, out hacc);
                        subEnd = new GeoPoint(hx, hy);
                        subVEnd = new GeoPoint(hvx, hvy);
                    }

                    bool isChainEnd = isLastSpan && s == subCount;
                    blocks.Add(new PvtBlock(
                        contourIndex,
                        subStart,
                        subEnd,
                        subVStart,
                        subVEnd,
                        subDtMs,
                        isChainEnd));

                    TrajectoryKinematics.SampleCubicHermiteSegment(
                        subStart,
                        subEnd,
                        subVStart,
                        subVEnd,
                        subDtMs,
                        contourIndex,
                        samples,
                        ref currentTimeMs,
                        options.SimulationSampleIntervalMs);

                    subStart = subEnd;
                    subVStart = subVEnd;
                }
            }
        }
    }
}
