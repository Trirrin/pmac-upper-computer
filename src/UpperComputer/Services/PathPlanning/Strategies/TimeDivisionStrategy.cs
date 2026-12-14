using System;
using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning.Strategies
{
    /// <summary>Self-written CNC time-division (data-sampling) interpolator emitting TM-timed LINEAR micro-segments.</summary>
    public sealed class TimeDivisionStrategy : IInterpolationStrategy
    {
        public string Id { get { return "self-time-division"; } }
        public string DisplayName { get { return "自写插补：时间分割法"; } }
        public InterpolationCapabilities Capabilities { get; } = new InterpolationCapabilities(false);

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

            double cycleMs = Math.Max(1.0, Math.Min(50.0, options.SelfInterpCycleMs));
            double cycleSec = cycleMs / 1000.0;
            // Every emitted block is exactly one interpolation cycle; PMAC must calculate each block on the fly.
            TrajectoryKinematics.AddShortBlockTimeWarning(diagnostics, cycleMs, "时间分割插补周期");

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

                    int stepCount = Math.Max(1, (int)Math.Ceiling(profile.TotalTimeSec / cycleSec - 1e-9));
                    GeoPoint prevPt = chain.StartPoint;
                    double prevVx = 0.0;
                    double prevVy = 0.0;

                    if (samples.Count == 0)
                    {
                        samples.Add(new TrajectorySample(currentTimeMs, prevPt.X, prevPt.Y, 0, 0, 0, false, contour.Index));
                    }

                    for (int k = 1; k <= stepCount; k++)
                    {
                        bool isLast = k == stepCount;
                        double tSec = isLast ? profile.TotalTimeSec : k * cycleSec;
                        double s;
                        profile.Evaluate(tSec, out s, out _, out _);
                        GeoPoint nextPt = isLast ? chain.EndPoint : chain.EvaluatePosition(s);

                        // The last cycle absorbs the sub-cycle remainder: same block time, slightly shorter step.
                        blocks.Add(new LinearBlock(
                            contour.Index,
                            prevPt,
                            nextPt,
                            options.FeedrateMmPerSec,
                            cycleMs));

                        double segVx = (nextPt.X - prevPt.X) / cycleSec;
                        double segVy = (nextPt.Y - prevPt.Y) / cycleSec;
                        double segAccel = Math.Sqrt((segVx - prevVx) * (segVx - prevVx) + (segVy - prevVy) * (segVy - prevVy)) / cycleSec;

                        // Sub-sample each chord so chord error at segment midpoints is visible in comparison metrics.
                        int subSamples = Math.Max(2, (int)Math.Ceiling(cycleMs / options.SimulationSampleIntervalMs));
                        for (int m = 1; m <= subSamples; m++)
                        {
                            double u = (double)m / subSamples;
                            double sx = prevPt.X + (nextPt.X - prevPt.X) * u;
                            double sy = prevPt.Y + (nextPt.Y - prevPt.Y) * u;
                            samples.Add(new TrajectorySample(
                                currentTimeMs + cycleMs * u,
                                sx,
                                sy,
                                segVx,
                                segVy,
                                m == 1 ? segAccel : 0.0,
                                false,
                                contour.Index));
                        }

                        currentTimeMs += cycleMs;
                        prevPt = nextPt;
                        prevVx = segVx;
                        prevVy = segVy;
                    }

                    blocks.Add(new DwellBlock(contour.Index, chain.EndPoint, 0.0));
                    currentPos = chain.EndPoint;
                }
            }

            return new InterpolationResult(blocks, samples, diagnostics);
        }
    }
}
