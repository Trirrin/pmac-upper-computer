using System;
using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning.Strategies
{
    /// <summary>Classic 4-step CNC point-by-point comparison interpolator for line and circular-arc staircase error benchmarking.</summary>
    public sealed class PointByPointStrategy : IInterpolationStrategy
    {
        public const int MaxPulseSteps = 200000;

        public string Id { get { return "self-point-by-point"; } }
        public string DisplayName { get { return "自写插补：逐点比较法"; } }

        // Staircase steps must not be corner-blended by PMAC, so the emitted program disables move blending.
        public InterpolationCapabilities Capabilities { get; } =
            new InterpolationCapabilities(supportsPreCompensation: false, requiresBlendDisable: true);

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

            double stepMm = Math.Max(0.01, Math.Min(2.0, options.PulseStepMm));
            double feed = Math.Max(0.5, options.FeedrateMmPerSec);
            int totalPulseCount = 0;
            bool limitExceeded = false;

            GeoPoint currentPos = new GeoPoint(options.StartPositionMm.X, options.StartPositionMm.Y);
            double currentTimeMs = 0.0;

            for (int c = 0; c < orderedContours.Count && !limitExceeded; c++)
            {
                PathContour contour = orderedContours[c];
                if (contour.Primitives.Count == 0)
                {
                    continue;
                }

                TrajectoryKinematics.AppendRapidMove(
                    blocks,
                    samples,
                    ref currentTimeMs,
                    ref currentPos,
                    contour.StartPoint,
                    contour.Index,
                    options);

                if (samples.Count == 0)
                {
                    samples.Add(new TrajectorySample(currentTimeMs, currentPos.X, currentPos.Y, 0, 0, 0, false, contour.Index));
                }

                for (int p = 0; p < contour.Primitives.Count && !limitExceeded; p++)
                {
                    PathPrimitive prim = contour.Primitives[p];
                    List<GeoPoint> stepPoints;

                    LinePrimitive line = prim as LinePrimitive;
                    if (line != null)
                    {
                        stepPoints = InterpolateLine(line.Start, line.End, stepMm, MaxPulseSteps - totalPulseCount, out limitExceeded);
                    }
                    else
                    {
                        ArcPrimitive arc = (ArcPrimitive)prim;
                        stepPoints = InterpolateArc(arc, stepMm, MaxPulseSteps - totalPulseCount, out limitExceeded);
                    }

                    if (limitExceeded)
                    {
                        diagnostics.Add(new PlanDiagnostic(
                            DiagnosticSeverity.Error,
                            "PULSE_STEP_LIMIT_EXCEEDED",
                            string.Format("逐点比较法步数超过上限 {0} 步，请增大脉冲步长（当前 {1:0.###} mm）。", MaxPulseSteps, stepMm)));
                        break;
                    }

                    EmitStepSequence(
                        stepPoints,
                        contour.Index,
                        feed,
                        blocks,
                        samples,
                        ref currentTimeMs,
                        ref currentPos,
                        ref totalPulseCount);
                }

                if (!limitExceeded)
                {
                    blocks.Add(new DwellBlock(contour.Index, contour.EndPoint, 0.0));
                    currentPos = contour.EndPoint;
                }
            }

            return new InterpolationResult(blocks, samples, diagnostics);
        }

        internal static List<GeoPoint> InterpolateLine(
            GeoPoint start,
            GeoPoint end,
            double delta,
            int remainingBudget,
            out bool budgetExceeded)
        {
            budgetExceeded = false;
            List<GeoPoint> pts = new List<GeoPoint> { new GeoPoint(start.X, start.Y) };

            double dx = end.X - start.X;
            double dy = end.Y - start.Y;
            double dxAbs = Math.Abs(dx);
            double dyAbs = Math.Abs(dy);
            int sx = dx >= 0.0 ? 1 : -1;
            int sy = dy >= 0.0 ? 1 : -1;

            int nx = (int)Math.Floor(dxAbs / delta);
            int ny = (int)Math.Floor(dyAbs / delta);
            int totalSteps = nx + ny;

            if (totalSteps + 1 > remainingBudget)
            {
                budgetExceeded = true;
                return pts;
            }

            double curX = start.X;
            double curY = start.Y;
            double f = 0.0;
            int stepX = 0;
            int stepY = 0;

            for (int i = 0; i < totalSteps; i++)
            {
                bool chooseX;
                if (stepX >= nx)
                {
                    chooseX = false;
                }
                else if (stepY >= ny)
                {
                    chooseX = true;
                }
                else
                {
                    chooseX = f >= 0.0;
                }

                if (chooseX)
                {
                    curX += sx * delta;
                    f -= dyAbs;
                    stepX++;
                }
                else
                {
                    curY += sy * delta;
                    f += dxAbs;
                    stepY++;
                }

                pts.Add(new GeoPoint(curX, curY));
            }

            if (PathPrimitive.Distance(pts[pts.Count - 1], end) > 1e-9)
            {
                pts.Add(new GeoPoint(end.X, end.Y));
            }

            return pts;
        }

        internal static List<GeoPoint> InterpolateArc(
            ArcPrimitive arc,
            double delta,
            int remainingBudget,
            out bool budgetExceeded)
        {
            budgetExceeded = false;
            List<GeoPoint> pts = new List<GeoPoint> { arc.Start };

            List<ArcSubSpan> spans = SplitArcByQuadrants(arc);
            int budget = remainingBudget;

            for (int i = 0; i < spans.Count; i++)
            {
                bool exceeded;
                List<GeoPoint> subPts = InterpolateSingleQuadrantArc(
                    arc.Center,
                    arc.Radius,
                    spans[i],
                    delta,
                    budget,
                    out exceeded);

                if (exceeded)
                {
                    budgetExceeded = true;
                    return pts;
                }

                for (int k = 1; k < subPts.Count; k++)
                {
                    pts.Add(subPts[k]);
                }
                budget -= Math.Max(0, subPts.Count - 1);
            }

            return pts;
        }

        private struct ArcSubSpan
        {
            public double StartAngleDeg;
            public double SweepDeg;
            public int Quadrant; // 0: Q1 (+,+), 1: Q2 (-,+), 2: Q3 (-,-), 3: Q4 (+,-)
        }

        private static List<ArcSubSpan> SplitArcByQuadrants(ArcPrimitive arc)
        {
            List<ArcSubSpan> spans = new List<ArcSubSpan>();
            double current = arc.StartAngleDeg;
            double remaining = arc.SweepAngleDeg;
            bool ccw = remaining > 0.0;

            while (Math.Abs(remaining) > 1e-7)
            {
                double norm = WorkspaceTransform.NormalizeAngle360(current);
                int quad;
                double distToBoundary;

                if (ccw)
                {
                    quad = (int)Math.Floor(norm / 90.0) % 4;
                    double nextBoundary = (quad + 1) * 90.0;
                    distToBoundary = nextBoundary - norm;
                    if (distToBoundary <= 1e-7)
                    {
                        quad = (quad + 1) % 4;
                        distToBoundary = 90.0;
                    }
                    double step = Math.Min(remaining, distToBoundary);
                    spans.Add(new ArcSubSpan { StartAngleDeg = current, SweepDeg = step, Quadrant = quad });
                    current += step;
                    remaining -= step;
                }
                else
                {
                    // Moving CW decreases angle: angle 90 enters Q1 (0..90), angle 0 enters Q4 (270..360).
                    double shifted = norm <= 1e-7 ? 360.0 : norm;
                    quad = ((int)Math.Ceiling(shifted / 90.0) - 1) % 4;
                    double nextBoundary = quad * 90.0;
                    distToBoundary = shifted - nextBoundary;
                    if (distToBoundary <= 1e-7)
                    {
                        quad = (quad + 3) % 4;
                        distToBoundary = 90.0;
                    }
                    double step = Math.Min(-remaining, distToBoundary);
                    spans.Add(new ArcSubSpan { StartAngleDeg = current, SweepDeg = -step, Quadrant = quad });
                    current -= step;
                    remaining += step;
                }
            }

            return spans;
        }

        private static List<GeoPoint> InterpolateSingleQuadrantArc(
            GeoPoint center,
            double radius,
            ArcSubSpan span,
            double delta,
            int remainingBudget,
            out bool budgetExceeded)
        {
            budgetExceeded = false;
            double startRad = span.StartAngleDeg * Math.PI / 180.0;
            double endRad = (span.StartAngleDeg + span.SweepDeg) * Math.PI / 180.0;
            GeoPoint start = new GeoPoint(center.X + radius * Math.Cos(startRad), center.Y + radius * Math.Sin(startRad));
            GeoPoint end = new GeoPoint(center.X + radius * Math.Cos(endRad), center.Y + radius * Math.Sin(endRad));

            List<GeoPoint> pts = new List<GeoPoint> { start };

            double dx = end.X - start.X;
            double dy = end.Y - start.Y;
            int sx = dx >= 0.0 ? 1 : -1;
            int sy = dy >= 0.0 ? 1 : -1;

            int nx = (int)Math.Floor(Math.Abs(dx) / delta);
            int ny = (int)Math.Floor(Math.Abs(dy) / delta);
            int totalSteps = nx + ny;

            if (totalSteps + 1 > remainingBudget)
            {
                budgetExceeded = true;
                return pts;
            }

            // In each quadrant (quadXSign, quadYSign), the axis whose step sign opposes quadrant sign moves inward (reduces r^2).
            int quadXSign = (span.Quadrant == 0 || span.Quadrant == 3) ? 1 : -1;
            bool inwardIsX = (quadXSign * sx < 0);

            double x = start.X - center.X;
            double y = start.Y - center.Y;
            double f = x * x + y * y - radius * radius;
            int stepX = 0;
            int stepY = 0;

            for (int i = 0; i < totalSteps; i++)
            {
                bool chooseX;
                if (stepX >= nx)
                {
                    chooseX = false;
                }
                else if (stepY >= ny)
                {
                    chooseX = true;
                }
                else
                {
                    // F >= 0 (outside/on circle) -> step inward; F < 0 (inside circle) -> step outward.
                    chooseX = (f >= 0.0) ? inwardIsX : !inwardIsX;
                }

                if (chooseX)
                {
                    f += 2.0 * x * sx * delta + delta * delta;
                    x += sx * delta;
                    stepX++;
                }
                else
                {
                    f += 2.0 * y * sy * delta + delta * delta;
                    y += sy * delta;
                    stepY++;
                }

                pts.Add(new GeoPoint(center.X + x, center.Y + y));
            }

            if (PathPrimitive.Distance(pts[pts.Count - 1], end) > 1e-9)
            {
                pts.Add(end);
            }

            return pts;
        }

        private static void EmitStepSequence(
            List<GeoPoint> stepPoints,
            int contourIndex,
            double feedMmPerSec,
            List<MotionBlock> blocks,
            List<TrajectorySample> samples,
            ref double currentTimeMs,
            ref GeoPoint currentPos,
            ref int totalPulseCount)
        {
            for (int i = 1; i < stepPoints.Count; i++)
            {
                GeoPoint a = stepPoints[i - 1];
                GeoPoint b = stepPoints[i];
                double dist = PathPrimitive.Distance(a, b);
                if (dist < 1e-9)
                {
                    continue;
                }

                // Each pulse step is one PMAC block, so it never gets less than the safe minimum block time.
                double dtMs = Math.Max(dist / feedMmPerSec * 1000.0, TrajectoryKinematics.MinimumSafeBlockMs);
                double dtSec = dtMs / 1000.0;
                double vx = (b.X - a.X) / dtSec;
                double vy = (b.Y - a.Y) / dtSec;

                blocks.Add(new LinearBlock(contourIndex, a, b, feedMmPerSec, dtMs));
                samples.Add(new TrajectorySample(currentTimeMs + dtMs, b.X, b.Y, vx, vy, 0.0, false, contourIndex));
                currentTimeMs += dtMs;

                currentPos = b;
                totalPulseCount++;
            }
        }
    }
}
