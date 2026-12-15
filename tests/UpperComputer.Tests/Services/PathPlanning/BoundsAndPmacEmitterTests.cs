using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services.PathPlanning
{
    [TestClass]
    public class BoundsAndPmacEmitterTests
    {
        private static readonly StageBounds Bounds = StageBounds.DefaultSoftLimits;

        [TestMethod]
        public void BoundsValidator_DetectsArcCardinalExtremumExceedingBoundsEvenWhenEndpointsAreInside()
        {
            // Center at (250, 0), R = 20, arc from 270 deg (250, -20) CCW to 90 deg (250, +20):
            // Both endpoints have X = 250 <= 260, but cardinal 0 deg extremum is at X = 270 > 260!
            List<GeoShape> shapes = new List<GeoShape>
            {
                new ArcShape { Center = new GeoPoint(250, 0), Radius = 20, StartAngle = 270, EndAngle = 450 }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            MotionPlan plan = pipeline.Plan(shapes, Bounds, new PathPlanningOptions
            {
                StrategyId = "pmac-linear-circle",
                Mapping = new WorkspaceMappingOptions { Mode = WorkspaceMappingMode.AnchorToMachineOrigin, InvertY = false }
            });

            Assert.IsFalse(plan.Validation.IsValid);
            Assert.IsTrue(plan.Validation.Violations.Any(v => v.Source == "ArcExtremum" && v.Axis == "X"));

            PmacProgramEmitter emitter = new PmacProgramEmitter();
            ProgramEmitResult emit = emitter.Emit(plan, new PmacEmitOptions());
            Assert.IsFalse(emit.Success, "Out-of-bounds plan must be blocked from emitting .pmc.");
            Assert.IsNull(emit.ProgramText);
        }

        [TestMethod]
        public void BoundsValidator_DetectsSplinePreCompensationExcursion()
        {
            // Place a circle right against XMax = 260 so nominal knots are <= 260,
            // while 5-point pre-compensated points bulge slightly outside XMax = 260.
            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Center = new GeoPoint(240, 20), Radius = 20 }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            MotionPlan plan = pipeline.Plan(shapes, Bounds, new PathPlanningOptions
            {
                StrategyId = "pmac-spline1",
                SplineSegmentTimeMs = 120.0,
                EnableSplinePreCompensation = true,
                Mapping = new WorkspaceMappingOptions { Mode = WorkspaceMappingMode.AnchorToMachineOrigin, InvertY = false }
            });

            Assert.IsFalse(plan.Validation.IsValid);
            Assert.IsTrue(plan.Validation.Violations.Any(v => v.Source == "SplineProgrammedPoint"));

            ProgramEmitResult emit = new PmacProgramEmitter().Emit(plan, new PmacEmitOptions());
            Assert.IsFalse(emit.Success);
        }

        [TestMethod]
        public void PmacProgramEmitter_AllStrategiesOnAllRealSamples_PassStrictValidatorAndAsciiChecks()
        {
            string[] sampleFiles = { "sample.dxf", "blocks.dxf", "sample.dwg", "demo.ucg" };
            string[] strategyIds = { "pmac-linear-circle", "pmac-pvt", "pmac-spline1", "self-time-division", "self-point-by-point" };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            PmacProgramEmitter emitter = new PmacProgramEmitter();

            foreach (string file in sampleFiles)
            {
                string fullPath = SampleRepository.GetSamplePath(file);
                List<GeoShape> shapes = CadFileParser.Parse(fullPath);

                foreach (string strategyId in strategyIds)
                {
                    PathPlanningOptions opt = new PathPlanningOptions
                    {
                        StrategyId = strategyId,
                        PulseStepMm = file == "sample.dwg" ? 0.5 : 0.25
                    };
                    MotionPlan plan = pipeline.Plan(shapes, Bounds, opt);
                    Assert.IsTrue(plan.Validation.IsValid, file + " / " + strategyId + " should fit inside default soft limits.");

                    PmacEmitOptions emitOpt = new PmacEmitOptions { ProgramNumber = 10, EmitSetupHeader = true };
                    ProgramEmitResult emit = emitter.Emit(plan, emitOpt);
                    Assert.IsTrue(emit.Success, file + " / " + strategyId + " emit failed: " + string.Join("; ", emit.Errors));
                    Assert.IsNotNull(emit.ProgramText);

                    Assert.IsTrue(emit.ProgramText.All(ch => ch <= 127), "Non-ASCII char found for " + file + "/" + strategyId);
                    Assert.Contains("#1->1000X", emit.ProgramText);
                    Assert.Contains("#2->1000Y", emit.ProgramText);
                    Assert.DoesNotContain("1638.4", emit.ProgramText);

                    IReadOnlyList<string> checkErrors = PmacProgramValidator.Validate(emit.ProgramText, emitOpt);
                    Assert.IsEmpty(checkErrors, file + " / " + strategyId + " validator errors: " + string.Join("; ", checkErrors));
                }
            }
        }

        [TestMethod]
        public void BoundsValidator_DeduplicatesViolationsPerBlockAxisAndContour()
        {
            // One line entirely beyond XMax = 260: hundreds of trajectory samples are out of bounds, but the
            // report must stay compact (one entry per block/axis, one per contour/axis/side) to be readable.
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(280, 0), End = new GeoPoint(300, 20) }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            MotionPlan plan = pipeline.Plan(shapes, Bounds, new PathPlanningOptions
            {
                StrategyId = "pmac-linear-circle",
                Mapping = new WorkspaceMappingOptions { Mode = WorkspaceMappingMode.AnchorToMachineOrigin, InvertY = false }
            });

            Assert.IsFalse(plan.Validation.IsValid);
            Assert.IsTrue(plan.Validation.Violations.All(v => v.Axis == "X"), "Only X can violate on this line.");
            // 1 worst TrajectorySample for the out-of-bounds rapid (contour -1) + 1 for contour 0.
            Assert.HasCount(2, plan.Validation.Violations.Where(v => v.Source == "TrajectorySample").ToList());
            Assert.HasCount(4, plan.Validation.Violations.Where(v => v.Source != "TrajectorySample").ToList());
            Assert.AreEqual(300.0, plan.Validation.Violations.Max(v => v.OvershootMm + v.LimitMm), 1e-9);
        }

        [TestMethod]
        public void PmacProgramEmitter_TimeDivision_TaNeverExceedsTheCycleAndLeavesBlendingEnabled()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Center = new GeoPoint(50, 50), Radius = 20 }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            PathPlanningOptions opt = new PathPlanningOptions
            {
                StrategyId = "self-time-division",
                SelfInterpCycleMs = 10.0,
                AccelTimeMs = 100,
                SCurveTimeMs = 50
            };
            MotionPlan plan = pipeline.Plan(shapes, Bounds, opt);
            ProgramEmitResult emit = new PmacProgramEmitter().Emit(plan, opt.Emit);

            Assert.IsTrue(emit.Success, string.Join("; ", emit.Errors));
            Assert.IsFalse(plan.RequiresBlendDisable);
            Assert.Contains("TA 10", emit.ProgramText);
            Assert.Contains("TS 5", emit.ProgramText);
            Assert.Contains("I5192=0", emit.ProgramText);
            Assert.DoesNotContain("I5192=1", emit.ProgramText);
            Assert.IsEmpty(PmacProgramValidator.Validate(emit.ProgramText, opt.Emit));
        }

        [TestMethod]
        public void PmacProgramEmitter_PointByPoint_DisablesBlendingBeforeTheRunAndRestoresItAtTheEnd()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Center = new GeoPoint(50, 50), Radius = 12 }
            };

            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            PathPlanningOptions opt = new PathPlanningOptions
            {
                StrategyId = "self-point-by-point",
                PulseStepMm = 0.1,
                AccelTimeMs = 100,
                SCurveTimeMs = 50
            };
            MotionPlan plan = pipeline.Plan(shapes, Bounds, opt);
            ProgramEmitResult emit = new PmacProgramEmitter().Emit(plan, opt.Emit);

            Assert.IsTrue(emit.Success, string.Join("; ", emit.Errors));
            string[] lines = emit.ProgramText.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .ToArray();
            int openProg = Array.FindIndex(lines, l => l.StartsWith("OPEN PROG", StringComparison.OrdinalIgnoreCase));
            int close = Array.FindLastIndex(lines, l => l.Equals("CLOSE", StringComparison.OrdinalIgnoreCase));
            int enable = Array.FindIndex(lines, l => l == "I5192=1");
            int restore = Array.FindLastIndex(lines, l => l == "I5192=0");

            // TA 5 / TS 2: an exact-stop 10 ms block needs 2*TA <= TM (User Manual p.276).
            Assert.Contains("TA 5", emit.ProgramText);
            Assert.Contains("TS 2", emit.ProgramText);
            // SRM, Isx92: the setting is only acted on when R or S starts the program, so it has to be in the
            // setup that is entered before the run, not in the program itself.
            Assert.IsTrue(enable >= 0 && enable < openProg, "Blend disable must be set by the setup, before the program opens.");
            Assert.AreEqual(1, lines.Count(l => l == "I5192=1"), "The program body must not set it again.");
            Assert.IsTrue(restore > openProg && restore < close, "Blending must be restored at the end of the program.");
            Assert.AreEqual("DWELL 0", lines[restore - 1]);
            Assert.IsEmpty(PmacProgramValidator.Validate(emit.ProgramText, opt.Emit));
        }

        [TestMethod]
        public void PmacProgramEmitter_BlendSetting_AddressesTheCoordinateSystemNotMotor1()
        {
            // SRM, I-variable map: system 1's I-variables are I5100-I5199, so its blend disable (Isx92) is I5192.
            // I192 is motor 1's Ixx92, the jog move calculation time, which the SRM says must not be 0.
            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Center = new GeoPoint(50, 50), Radius = 12 }
            };
            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();

            foreach (string strategyId in new[] { "pmac-linear-circle", "self-point-by-point" })
            {
                PathPlanningOptions opt = new PathPlanningOptions { StrategyId = strategyId, PulseStepMm = 0.25 };
                MotionPlan plan = pipeline.Plan(shapes, Bounds, opt);
                ProgramEmitResult emit = new PmacProgramEmitter().Emit(plan, opt.Emit);

                Assert.IsTrue(emit.Success, strategyId + ": " + string.Join("; ", emit.Errors));
                Assert.IsEmpty(
                    emit.ProgramText.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("I192", StringComparison.Ordinal)).ToList(),
                    strategyId + " must not write motor 1's Ixx92.");
                Assert.Contains(plan.RequiresBlendDisable ? "I5192=1" : "I5192=0", emit.ProgramText);
            }
        }

        [TestMethod]
        public void PmacProgramEmitter_BlendSetting_FollowsTheCoordinateSystemAddressMap()
        {
            // Systems 1-9 live at I5xnn, systems 10-16 at I6(x-10)nn.
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(20, 20), End = new GeoPoint(80, 20) }
            };
            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();

            foreach (var pair in new[] { new KeyValuePair<int, string>(7, "I5792=0"), new KeyValuePair<int, string>(12, "I6292=0") })
            {
                MotionPlan plan = pipeline.Plan(shapes, Bounds, new PathPlanningOptions());
                ProgramEmitResult emit = new PmacProgramEmitter().Emit(
                    plan,
                    new PmacEmitOptions { CoordinateSystem = pair.Key });

                Assert.IsTrue(emit.Success, pair.Value + ": " + string.Join("; ", emit.Errors));
                Assert.Contains(pair.Value, emit.ProgramText);
            }
        }

        [TestMethod]
        public void PmacProgramEmitter_StrategyNeedingExactStops_IsRefusedWithoutTheSetupHeader()
        {
            // Nothing that runs before the program starts would be left to disable blending.
            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Center = new GeoPoint(50, 50), Radius = 12 }
            };
            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            MotionPlan plan = pipeline.Plan(shapes, Bounds, new PathPlanningOptions { StrategyId = "self-point-by-point", PulseStepMm = 0.25 });

            ProgramEmitResult emit = new PmacProgramEmitter().Emit(plan, new PmacEmitOptions { EmitSetupHeader = false });

            Assert.IsFalse(emit.Success);
            Assert.IsNull(emit.ProgramText);
            Assert.IsTrue(emit.Errors.Any(e => e.Contains("Isx92")), string.Join("; ", emit.Errors));
        }

        [TestMethod]
        public void PmacProgramValidator_RejectsLinearTmShorterThanAccelerationTime()
        {
            Func<string, string> build = ta => string.Join("\r\n", new[]
            {
                "CLOSE", "&1", "UNDEFINE ALL", "#1->1000X", "#2->1000Y", "I42=0", "I5190=1000", "I5113=10", "I5192=0",
                "OPEN PROG 10 CLEAR", "ABS", "INC(R)", "FRAX(X,Y)", "NORMAL K-1",
                "TA " + ta, "TS 50", "F 25",
                "RAPID", "X 0 Y 0", "DWELL 0",
                "LINEAR", "TM 10", "X 10 Y 0", "DWELL 0",
                "CLOSE"
            });

            IReadOnlyList<string> rejected = PmacProgramValidator.Validate(build("100"), new PmacEmitOptions());
            Assert.IsNotEmpty(rejected.Where(e => e.Contains("minimum move time")).ToList());

            IReadOnlyList<string> accepted = PmacProgramValidator.Validate(build("10"), new PmacEmitOptions());
            Assert.IsEmpty(accepted.Where(e => e.Contains("minimum move time")).ToList());
        }

        [TestMethod]
        public void PmacProgramEmitter_EmitGatherAndReturnToOrigin_EmitsExpectedDirectives()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(40, 0) }
            };
            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            MotionPlan plan = pipeline.Plan(shapes, Bounds, new PathPlanningOptions());

            PmacEmitOptions emitOpt = new PmacEmitOptions
            {
                ProgramNumber = 12,
                EmitSetupHeader = true,
                EmitGatherCommands = true,
                ReturnToOriginAtEnd = true
            };
            ProgramEmitResult emit = new PmacProgramEmitter().Emit(plan, emitOpt);

            Assert.IsTrue(emit.Success);
            Assert.Contains("OPEN PROG 12 CLEAR", emit.ProgramText);
            Assert.Contains("CMD \"DEL GAT\"", emit.ProgramText);
            Assert.Contains("CMD \"DEF GAT\"", emit.ProgramText);
            Assert.Contains("CMD \"GAT\"", emit.ProgramText);
            Assert.Contains("CMD \"END GAT\"", emit.ProgramText);
            Assert.Contains("X 0 Y 0", emit.ProgramText);
        }
    }
}
