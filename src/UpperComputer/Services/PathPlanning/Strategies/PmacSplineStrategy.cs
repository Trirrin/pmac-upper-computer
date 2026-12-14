using System;
using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning.Strategies
{
    /// <summary>PMAC uniform cubic B-spline (SPLINE1) strategy with optional 5-point pre-compensation and exact PMAC B-spline simulation.</summary>
    public sealed class PmacSplineStrategy : IInterpolationStrategy
    {
        public string Id { get { return "pmac-spline1"; } }
        public string DisplayName { get { return "PMAC SPLINE1 均匀三次 B 样条"; } }
        public InterpolationCapabilities Capabilities { get; } = new InterpolationCapabilities(true);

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

            double segTimeMs = Math.Max(5.0, Math.Min(4000.0, options.SplineSegmentTimeMs));
            double segTimeSec = segTimeMs / 1000.0;
            bool preComp = options.EnableSplinePreCompensation;
            // PMAC calculates each spline segment on the fly, so the constant TM is also the block time.
            TrajectoryKinematics.AddShortBlockTimeWarning(diagnostics, segTimeMs, "SPLINE1 段时 TM");

            GeoPoint currentPos = new GeoPoint(options.StartPositionMm.X, options.StartPositionMm.Y);
            double currentTimeMs = 0.0;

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

                    double cruiseSpeed = chain.GetMaxCruiseSpeed(options.FeedrateMmPerSec, options.MaxAccelMmPerSec2);
                    ArcLengthVelocityProfile profile = new ArcLengthVelocityProfile(
                        chain.TotalLengthMm,
                        cruiseSpeed,
                        options.MaxAccelMmPerSec2,
                        options.AccelTimeMs,
                        options.SCurveTimeMs);

                    int m = Math.Max(3, (int)Math.Ceiling(profile.TotalTimeSec / segTimeSec));
                    List<GeoPoint> nominal = new List<GeoPoint>(m + 1);
                    for (int k = 0; k <= m; k++)
                    {
                        double tProfile = profile.TotalTimeSec * k / m;
                        double s, v, a;
                        profile.Evaluate(tProfile, out s, out v, out a);
                        nominal.Add(chain.EvaluatePosition(s));
                    }
                    nominal[0] = chain.StartPoint;
                    nominal[m] = chain.EndPoint;

                    List<GeoPoint> programmed = preComp ? ApplyFivePointPreCompensation(nominal) : nominal;

                    for (int k = 1; k <= m; k++)
                    {
                        blocks.Add(new SplineBlock(
                            contour.Index,
                            nominal[k - 1],
                            nominal[k],
                            programmed[k],
                            segTimeMs,
                            preComp));
                    }

                    blocks.Add(new DwellBlock(contour.Index, chain.EndPoint, 0.0));

                    SimulatePmacSpline1Chain(
                        programmed,
                        segTimeMs,
                        contour.Index,
                        samples,
                        ref currentTimeMs,
                        options.SimulationSampleIntervalMs);

                    currentPos = chain.EndPoint;
                }
            }

            return new InterpolationResult(blocks, samples, diagnostics);
        }

        /// <summary>Turbo PMAC User Manual p.290 5-point pre-compensation: P'_i = (-P_{i-1} + 8*P_i - P_{i+1}) / 6.</summary>
        internal static List<GeoPoint> ApplyFivePointPreCompensation(IReadOnlyList<GeoPoint> nominal)
        {
            int count = nominal.Count;
            List<GeoPoint> comp = new List<GeoPoint>(count);
            for (int i = 0; i < count; i++)
            {
                if (i == 0 || i == count - 1)
                {
                    comp.Add(new GeoPoint(nominal[i].X, nominal[i].Y));
                }
                else
                {
                    GeoPoint prev = nominal[i - 1];
                    GeoPoint curr = nominal[i];
                    GeoPoint next = nominal[i + 1];
                    double px = (-prev.X + 8.0 * curr.X - next.X) / 6.0;
                    double py = (-prev.Y + 8.0 * curr.Y - next.Y) / 6.0;
                    comp.Add(new GeoPoint(px, py));
                }
            }
            return comp;
        }

        /// <summary>
        /// Evaluates PMAC's exact uniform cubic B-spline trajectory:
        /// automatic zero-distance start/end knots (triple-clamped endpoints for rest-to-rest S-curve ramp),
        /// waypoint WP_i = (Q_{i-1} + 4*Q_i + Q_{i+1}) / 6, velocity V_i = (Q_{i+1} - Q_{i-1}) / (2*T).
        /// </summary>
        internal static void SimulatePmacSpline1Chain(
            IReadOnlyList<GeoPoint> programmedKnots,
            double segmentTimeMs,
            int contourIndex,
            List<TrajectorySample> samples,
            ref double currentTimeMs,
            double sampleIntervalMs)
        {
            if (programmedKnots == null || programmedKnots.Count < 2)
            {
                return;
            }

            int m = programmedKnots.Count - 1;
            // Extend with two repeated boundary knots at both ends so start/end waypoints equal Q_0 / Q_m with V = 0.
            List<GeoPoint> q = new List<GeoPoint>(programmedKnots.Count + 4);
            q.Add(programmedKnots[0]);
            q.Add(programmedKnots[0]);
            for (int i = 0; i < programmedKnots.Count; i++)
            {
                q.Add(programmedKnots[i]);
            }
            q.Add(programmedKnots[m]);
            q.Add(programmedKnots[m]);

            double tSec = segmentTimeMs / 1000.0;
            int wpCount = q.Count - 2; // indices 1 .. q.Count - 2
            GeoPoint[] waypoints = new GeoPoint[wpCount];
            GeoPoint[] velocities = new GeoPoint[wpCount];

            for (int i = 0; i < wpCount; i++)
            {
                GeoPoint qPrev = q[i];
                GeoPoint qCurr = q[i + 1];
                GeoPoint qNext = q[i + 2];

                waypoints[i] = new GeoPoint(
                    (qPrev.X + 4.0 * qCurr.X + qNext.X) / 6.0,
                    (qPrev.Y + 4.0 * qCurr.Y + qNext.Y) / 6.0);

                velocities[i] = new GeoPoint(
                    (qNext.X - qPrev.X) / (2.0 * tSec),
                    (qNext.Y - qPrev.Y) / (2.0 * tSec));
            }

            for (int span = 0; span < wpCount - 1; span++)
            {
                TrajectoryKinematics.SampleCubicHermiteSegment(
                    waypoints[span],
                    waypoints[span + 1],
                    velocities[span],
                    velocities[span + 1],
                    segmentTimeMs,
                    contourIndex,
                    samples,
                    ref currentTimeMs,
                    sampleIntervalMs);
            }
        }
    }
}
