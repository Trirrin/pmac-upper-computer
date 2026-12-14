using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Services.PathPlanning.Strategies;

namespace UpperComputer.Tests.Services.PathPlanning
{
    [TestClass]
    public class InterpolationStrategiesTests
    {
        private static readonly StageBounds Bounds = StageBounds.DefaultSoftLimits;

        [TestMethod]
        public void PmacLinearCircle_ArcDirectionAndCenterOffsets_MatchInvertYSetting()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new ArcShape { Center = new GeoPoint(40, 20), Radius = 15, StartAngle = 0, EndAngle = 90 }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();

            // preserve-order isolates the pure Y-flip direction mapping from nearest-neighbor open-contour reversal.
            PathPlanningOptions invertOpt = new PathPlanningOptions
            {
                StrategyId = "pmac-linear-circle",
                SequencerId = "preserve-order",
                Mapping = new WorkspaceMappingOptions { Mode = WorkspaceMappingMode.AnchorToMachineOrigin, InvertY = true }
            };
            MotionPlan planInvert = pipeline.Plan(shapes, Bounds, invertOpt);
            ArcBlock arcInvert = planInvert.Blocks.OfType<ArcBlock>().Single();
            Assert.IsTrue(arcInvert.IsClockwiseInMachine, "CCW drawing arc under InvertY=true must emit CW (CIRCLE1) in machine XY.");
            Assert.AreEqual(15.0, Math.Sqrt(arcInvert.CenterOffsetI * arcInvert.CenterOffsetI + arcInvert.CenterOffsetJ * arcInvert.CenterOffsetJ), 1e-6);
            Assert.IsLessThan(1e-6, planInvert.Accuracy.MaxErrorMm);

            PathPlanningOptions directOpt = new PathPlanningOptions
            {
                StrategyId = "pmac-linear-circle",
                SequencerId = "preserve-order",
                Mapping = new WorkspaceMappingOptions { Mode = WorkspaceMappingMode.AnchorToMachineOrigin, InvertY = false }
            };
            MotionPlan planDirect = pipeline.Plan(shapes, Bounds, directOpt);
            ArcBlock arcDirect = planDirect.Blocks.OfType<ArcBlock>().Single();
            Assert.IsFalse(arcDirect.IsClockwiseInMachine, "CCW drawing arc under InvertY=false must emit CCW (CIRCLE2) in machine XY.");
        }

        [TestMethod]
        public void PmacLinearCircle_InsertsDwellAtSharpCorners()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new RectangleShape { Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(40, 20) }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            MotionPlan plan = pipeline.Plan(shapes, Bounds, new PathPlanningOptions { StrategyId = "pmac-linear-circle" });

            int dwellCount = plan.Blocks.Count(b => b.Kind == MotionBlockKind.Dwell);
            // 1 dwell after initial rapid + 4 exact-stop dwells at the 4 90-degree corners.
            Assert.IsGreaterThanOrEqualTo(4, dwellCount);
        }

        [TestMethod]
        public void PmacPvt_ExactWaypointPassThrough_ZeroChainEndVelocities_AndTimeCap()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(120, 0) },
                new CircleShape { Center = new GeoPoint(60, 40), Radius = 20 }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            PathPlanningOptions opt = new PathPlanningOptions
            {
                StrategyId = "pmac-pvt",
                FeedrateMmPerSec = 5.0 // Slow feedrate exercises long-move T <= 4000 ms subdivision
            };
            MotionPlan plan = pipeline.Plan(shapes, Bounds, opt);

            List<PvtBlock> pvtBlocks = plan.Blocks.OfType<PvtBlock>().ToList();
            Assert.IsNotEmpty(pvtBlocks);

            foreach (PvtBlock b in pvtBlocks)
            {
                Assert.IsGreaterThan(0.0, b.TimeMs);
                Assert.IsLessThanOrEqualTo(4000.0, b.TimeMs, "Every PVT piece must stay within <= 4000 ms.");

                double x0, y0, vx0, vy0, a0;
                TrajectoryKinematics.EvaluateCubicHermite(
                    b.Start, b.End, b.StartVelocityMmPerSec, b.EndVelocityMmPerSec, b.TimeMs / 1000.0, 0.0,
                    out x0, out y0, out vx0, out vy0, out a0);
                Assert.AreEqual(b.Start.X, x0, 1e-9);
                Assert.AreEqual(b.Start.Y, y0, 1e-9);

                double x1, y1, vx1, vy1, a1;
                TrajectoryKinematics.EvaluateCubicHermite(
                    b.Start, b.End, b.StartVelocityMmPerSec, b.EndVelocityMmPerSec, b.TimeMs / 1000.0, 1.0,
                    out x1, out y1, out vx1, out vy1, out a1);
                Assert.AreEqual(b.End.X, x1, 1e-9);
                Assert.AreEqual(b.End.Y, y1, 1e-9);
            }

            List<PvtBlock> chainEnds = pvtBlocks.Where(b => b.IsChainEnd).ToList();
            Assert.IsGreaterThanOrEqualTo(2, chainEnds.Count);
            foreach (PvtBlock endBlock in chainEnds)
            {
                Assert.AreEqual(0.0, endBlock.EndVelocityMmPerSec.X, 1e-9);
                Assert.AreEqual(0.0, endBlock.EndVelocityMmPerSec.Y, 1e-9);
            }

            Assert.IsLessThan(0.05, plan.Accuracy.MaxErrorMm, "PVT circle + line error should stay tightly bounded.");
        }

        [TestMethod]
        public void PmacSpline1_FivePointPreCompensation_MeasurablyReducesCircleError()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Center = new GeoPoint(50, 50), Radius = 25 }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            PathPlanningOptions rawOpt = new PathPlanningOptions
            {
                StrategyId = "pmac-spline1",
                SplineSegmentTimeMs = 80.0,
                FeedrateMmPerSec = 25.0,
                EnableSplinePreCompensation = false
            };
            PathPlanningOptions compOpt = rawOpt.Clone();
            compOpt.EnableSplinePreCompensation = true;

            MotionPlan rawPlan = pipeline.Plan(shapes, Bounds, rawOpt);
            MotionPlan compPlan = pipeline.Plan(shapes, Bounds, compOpt);

            Assert.IsGreaterThan(0.001, rawPlan.Accuracy.MaxErrorMm, "Raw SPLINE1 must exhibit real B-spline inward shrinkage on a circle.");
            Assert.IsLessThan(rawPlan.Accuracy.MaxErrorMm * 0.5, compPlan.Accuracy.MaxErrorMm, "5-point pre-compensation must significantly cut max error.");
            Assert.IsLessThan(rawPlan.Accuracy.RmsErrorMm * 0.5, compPlan.Accuracy.RmsErrorMm, "5-point pre-compensation must significantly cut RMS error.");
        }

        [TestMethod]
        public void TimeDivision_CircleAccuracy_MatchesTheoreticalChordErrorBound()
        {
            double radius = 25.0;
            double feed = 25.0;
            double cycleMs = 40.0;

            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Center = new GeoPoint(40, 40), Radius = radius }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            MotionPlan plan = pipeline.Plan(shapes, Bounds, new PathPlanningOptions
            {
                StrategyId = "self-time-division",
                FeedrateMmPerSec = feed,
                SelfInterpCycleMs = cycleMs,
                SimulationSampleIntervalMs = 5.0
            });

            List<LinearBlock> linearBlocks = plan.Blocks.OfType<LinearBlock>().ToList();
            Assert.IsNotEmpty(linearBlocks);
            Assert.IsTrue(linearBlocks.All(b => b.MoveTimeMs.HasValue && b.MoveTimeMs.Value > 0.0));
            Assert.IsTrue(linearBlocks.All(b => b.MoveTimeMs.Value == cycleMs), "Every time-division block is exactly one interpolation cycle, including the remainder step.");

            double maxStepLen = feed * (cycleMs / 1000.0);
            double theoreticalMaxChordErr = radius - Math.Sqrt(radius * radius - (maxStepLen * 0.5) * (maxStepLen * 0.5));
            Assert.IsLessThanOrEqualTo(theoreticalMaxChordErr + 1e-4, plan.Accuracy.MaxErrorMm);
            Assert.IsGreaterThan(0.0, plan.Accuracy.MaxErrorMm);
        }

        [TestMethod]
        public void PointByPoint_LineAndFullCircle_ReachEndpointsWithinPulseStepTolerance()
        {
            double step = 0.25;
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(23.3, 17.7) },
                new CircleShape { Center = new GeoPoint(60, 40), Radius = 12.0 }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            MotionPlan plan = pipeline.Plan(shapes, Bounds, new PathPlanningOptions
            {
                StrategyId = "self-point-by-point",
                PulseStepMm = step
            });

            Assert.IsFalse(plan.HasErrors);
            Assert.IsLessThanOrEqualTo(step + 1e-4, plan.Accuracy.MaxErrorMm, "Point-by-point contour error must stay <= PulseStepMm.");
            Assert.IsGreaterThan(step * 0.2, plan.Accuracy.MaxErrorMm, "Staircase quantization error should be measurable.");
        }

        [TestMethod]
        public void PointByPoint_EveryPulseBlockGetsAtLeastTheSafeMinimumBlockTime()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Center = new GeoPoint(50, 50), Radius = 12.0 }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            MotionPlan plan = pipeline.Plan(shapes, Bounds, new PathPlanningOptions
            {
                StrategyId = "self-point-by-point",
                PulseStepMm = 0.1,
                FeedrateMmPerSec = 25.0
            });

            List<LinearBlock> steps = plan.Blocks.OfType<LinearBlock>().ToList();
            Assert.IsNotEmpty(steps);
            Assert.IsTrue(steps.All(b => b.MoveTimeMs.HasValue), "Pulse steps must be TM-timed so PMAC cannot stretch or shrink them via TA or F.");
            Assert.IsGreaterThanOrEqualTo(TrajectoryKinematics.MinimumSafeBlockMs, steps.Min(b => b.MoveTimeMs.Value));
            Assert.IsTrue(plan.RequiresBlendDisable, "Staircase steps need PMAC move blending disabled.");
            double stepSec = steps.Sum(b => b.MoveTimeMs.Value) / 1000.0;
            double initialRapidSec = plan.SimulatedTrajectory.Where(s => s.IsRapid).Max(s => s.TimeMs) / 1000.0;
            Assert.AreEqual(stepSec + initialRapidSec, plan.Statistics.EstimatedDurationSec, 1e-6);
        }

        [TestMethod]
        public void TimeDivision_ShortCycle_RecordsWarningAndEmbedsAsciiCommentWithoutBlockingExport()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(40, 0) }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            PathPlanningOptions opt = new PathPlanningOptions { StrategyId = "self-time-division", SelfInterpCycleMs = 4.0 };
            MotionPlan plan = pipeline.Plan(shapes, Bounds, opt);

            Assert.IsFalse(plan.HasErrors, "A short cycle is a hardware risk warning, not a planning error.");
            Assert.IsTrue(plan.Diagnostics.Any(d => d.Code == "SHORT_BLOCK_TIME" && d.Severity == DiagnosticSeverity.Warning));

            ProgramEmitResult emit = new PmacProgramEmitter().Emit(plan, opt.Emit);
            Assert.IsTrue(emit.Success, string.Join("; ", emit.Errors));
            Assert.Contains("; WARNING [SHORT_BLOCK_TIME]:", emit.ProgramText);
            Assert.IsTrue(emit.ProgramText.All(ch => ch <= 127), "The embedded warning must stay 7-bit ASCII.");
        }

        [TestMethod]
        public void PmacLinearCircle_DensePolyline_RespectsMinimumTimePerBlendedSegment()
        {
            // 20 collinear 0.5 mm segments = 10 mm: geometrically fast, but PMAC gives every blended segment >= max(TA, 2*TS).
            PolylineShape dense = new PolylineShape();
            for (int i = 0; i <= 20; i++)
            {
                dense.Points.Add(new GeoPoint(i * 0.5, 0));
            }

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            PathPlanningOptions opt = new PathPlanningOptions { StrategyId = "pmac-linear-circle", AccelTimeMs = 100, SCurveTimeMs = 50 };
            MotionPlan plan = pipeline.Plan(new GeoShape[] { dense }, Bounds, opt);

            Assert.IsGreaterThanOrEqualTo(20 * 100.0 / 1000.0 - 1e-6, plan.Statistics.EstimatedDurationSec);
            double cuttingPeak = plan.SimulatedTrajectory.Where(s => !s.IsRapid).Max(s => s.SpeedMmPerSec);
            Assert.IsLessThanOrEqualTo(opt.FeedrateMmPerSec + 1e-6, cuttingPeak);
        }

        [TestMethod]
        public void PointByPoint_CoarseStepOnSmallCircle_KeepsErrorWithinPulseStep()
        {
            const double step = 1.0;
            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Center = new GeoPoint(50, 50), Radius = 10.0 }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            MotionPlan plan = pipeline.Plan(shapes, Bounds, new PathPlanningOptions
            {
                StrategyId = "self-point-by-point",
                PulseStepMm = step
            });

            Assert.IsFalse(plan.HasErrors);
            Assert.IsLessThanOrEqualTo(step + 1e-6, plan.Accuracy.MaxErrorMm, "Even a coarse staircase must stay within one pulse step of the arc.");
        }

        [TestMethod]
        public void PointByPoint_ExceedingStepLimit_RecordsErrorDiagnosticCleanly()
        {
            // 20 squares of 100 mm sides = 8000 mm, i.e. 800,000 pulse steps at 0.01 mm: over MaxPulseSteps.
            List<GeoShape> shapes = new List<GeoShape>();
            for (int i = 0; i < 20; i++)
            {
                shapes.Add(new RectangleShape { Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(100, 100) });
            }

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            MotionPlan plan = pipeline.Plan(shapes, Bounds, new PathPlanningOptions
            {
                StrategyId = "self-point-by-point",
                PulseStepMm = 0.01
            });

            Assert.IsTrue(plan.HasErrors);
            Assert.IsTrue(plan.Diagnostics.Any(d => d.Code == "PULSE_STEP_LIMIT_EXCEEDED"));
        }

        [TestMethod]
        public void CompareStrategies_EvaluatesAllFiveBuiltInStrategiesOnIdenticalContours()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Center = new GeoPoint(50, 50), Radius = 20 },
                new RectangleShape { Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(100, 80) }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            IReadOnlyList<StrategyComparisonRow> rows = pipeline.CompareStrategies(shapes, Bounds, new PathPlanningOptions());

            Assert.HasCount(5, rows);
            foreach (StrategyComparisonRow row in rows)
            {
                Assert.IsTrue(row.IsWithinBounds, row.StrategyId + " should stay within stage bounds.");
                Assert.IsTrue(row.CanExport, row.StrategyId + " should be exportable.");
                Assert.IsGreaterThan(0.0, row.EstimatedDurationSec);
                Assert.IsGreaterThan(0, row.BlockCount);
            }
        }
    }
}
