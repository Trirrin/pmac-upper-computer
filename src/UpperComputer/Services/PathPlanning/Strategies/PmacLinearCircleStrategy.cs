using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning.Strategies
{
    /// <summary>PMAC native LINEAR + CIRCLE1/CIRCLE2 interpolation with exact-stop dwells at sharp corners.</summary>
    public sealed class PmacLinearCircleStrategy : IInterpolationStrategy
    {
        public string Id { get { return "pmac-linear-circle"; } }
        public string DisplayName { get { return "PMAC 直线/圆弧 (LINEAR/CIRCLE)"; } }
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

            GeoPoint currentPos = new GeoPoint(options.StartPositionMm.X, options.StartPositionMm.Y);
            double currentTimeMs = 0.0;

            for (int c = 0; c < orderedContours.Count; c++)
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

                List<SmoothSubChain> subChains = TrajectoryKinematics.SplitSmoothSubChains(
                    contour,
                    options.CornerExactStopAngleDeg);

                for (int sIdx = 0; sIdx < subChains.Count; sIdx++)
                {
                    SmoothSubChain chain = subChains[sIdx];
                    for (int pIdx = 0; pIdx < chain.Primitives.Count; pIdx++)
                    {
                        PathPrimitive prim = chain.Primitives[pIdx];
                        LinePrimitive line = prim as LinePrimitive;
                        if (line != null)
                        {
                            blocks.Add(new LinearBlock(
                                contour.Index,
                                line.Start,
                                line.End,
                                options.FeedrateMmPerSec));
                        }
                        else
                        {
                            ArcPrimitive arc = (ArcPrimitive)prim;
                            blocks.Add(new ArcBlock(
                                contour.Index,
                                arc.Start,
                                arc.End,
                                arc.Center,
                                arc.Radius,
                                arc.StartAngleDeg,
                                arc.SweepAngleDeg,
                                arc.IsClockwiseInMachine,
                                options.FeedrateMmPerSec));
                        }
                    }

                    // Exact-stop dwell between sharp corners and at the end of every contour.
                    blocks.Add(new DwellBlock(contour.Index, chain.EndPoint, 0.0));

                    double cruiseSpeed = chain.GetMaxCruiseSpeed(options.FeedrateMmPerSec, options.MaxAccelMmPerSec2);
                    ArcLengthVelocityProfile profile = TrajectoryKinematics.CreateBlendedMoveProfile(chain, options, cruiseSpeed);

                    TrajectoryKinematics.SampleSmoothSubChain(
                        chain,
                        profile,
                        samples,
                        ref currentTimeMs,
                        options.SimulationSampleIntervalMs);

                    currentPos = chain.EndPoint;
                }
            }

            return new InterpolationResult(blocks, samples, diagnostics);
        }
    }
}
