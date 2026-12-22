using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning;

namespace UpperComputer.Tests.Services.PathPlanning
{
    [TestClass]
    public class TrajectoryComparerAndStreamingTests
    {
        [TestMethod]
        public void TrajectoryComparer_ExactAndPerturbedSamples_IncludingUntaggedHardwareLogs()
        {
            PathContour circleContour = new PathContour(
                0,
                new PathPrimitive[] { new ArcPrimitive(new GeoPoint(0, 0), 20.0, 0.0, 360.0) },
                true);
            IReadOnlyList<PathContour> refs = new PathContour[] { circleContour };

            List<TrajectorySample> exactSamples = new List<TrajectorySample>();
            List<TrajectorySample> perturbedUntagged = new List<TrajectorySample>();
            for (int deg = 0; deg < 360; deg += 15)
            {
                double rad = deg * Math.PI / 180.0;
                exactSamples.Add(new TrajectorySample(deg, 20.0 * Math.Cos(rad), 20.0 * Math.Sin(rad), 0, 0, 0, false, 0));
                // ContourIndex = -1 simulates Stage 4 live #1P/#2P encoder readback without contour tags.
                perturbedUntagged.Add(new TrajectorySample(deg, 20.5 * Math.Cos(rad), 20.5 * Math.Sin(rad), 0, 0, 0, false, -1));
            }

            TrajectoryComparisonService comparer = new TrajectoryComparisonService();
            TrajectoryComparisonReport exactReport = comparer.Compare(refs, exactSamples);
            Assert.AreEqual(0.0, exactReport.MaxErrorMm, 1e-9);
            Assert.AreEqual(0.0, exactReport.RmsErrorMm, 1e-9);

            TrajectoryComparisonReport perturbedReport = comparer.Compare(refs, perturbedUntagged);
            Assert.AreEqual(0.5, perturbedReport.MaxErrorMm, 1e-6);
            Assert.AreEqual(0.5, perturbedReport.RmsErrorMm, 1e-6);
            Assert.AreEqual(0.5, perturbedReport.P95ErrorMm, 1e-6);
        }

        [TestMethod]
        public void TrajectoryCsvExporter_BuildsValidInvariantCultureCsv()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(30, 0) }
            };
            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            IReadOnlyList<StrategyComparisonRow> rows = pipeline.CompareStrategies(shapes, StageBounds.DefaultSoftLimits, new PathPlanningOptions());

            string trajCsv = TrajectoryCsvExporter.BuildTrajectoryCsv(rows[0].Plan);
            Assert.StartsWith("time_ms,x_mm,y_mm,vx_mm_s,vy_mm_s,speed_mm_s,accel_mm_s2,is_rapid,contour_idx,contour_error_mm", trajCsv);
            Assert.IsGreaterThan(2, trajCsv.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Length);

            string summaryCsv = TrajectoryCsvExporter.BuildComparisonCsv(rows);
            Assert.StartsWith("strategy_id,display_name,block_count,duration_sec,max_error_mm,rms_error_mm,p95_error_mm,peak_speed_mm_s,within_bounds,can_export", summaryCsv);
            Assert.AreEqual(4, summaryCsv.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Length);
        }

        [TestMethod]
        public void TrajectoryCsvExporter_BuildsOneRowPerGatheredPosition()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(50, 0) }
            };
            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            MotionPlan plan = pipeline.Plan(shapes, StageBounds.DefaultSoftLimits, new PathPlanningOptions
            {
                Mapping = new WorkspaceMappingOptions
                {
                    Mode = WorkspaceMappingMode.AnchorToMachineOrigin,
                    InvertY = false
                }
            });
            MachineTrajectoryRecord record = new MachineTrajectoryRecord(
                plan,
                10,
                new DateTime(2026, 12, 16, 20, 1, 2),
                true,
                new[]
                {
                    new MachineTrajectorySample(0, 0, 0, 0, 0, true),
                    new MachineTrajectorySample(2.2, 5, 0, 5, 0.02, false),
                    new MachineTrajectorySample(4.4, 5.5, 0, 5.5, 0.02, false)
                },
                2.2,
                false,
                0);
            MachineTrajectoryReport report = MachineTrajectoryComparison.Compare(plan, record);

            string[] lines = TrajectoryCsvExporter.BuildMachineTrajectoryCsv(report)
                .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);

            Assert.StartsWith("time_ms,x_mm,y_mm,cmd_x_mm,cmd_y_mm,follow_err_mm,is_rapid,speed_mm_s,deviation_mm,ref_x_mm,ref_y_mm,on_arc,counted", lines[0]);
            Assert.HasCount(4, lines);
            Assert.AreEqual("0,0,0,0,0,,1,,,,,", lines[1].TrimEnd('\r'), "A RAPID position has no deviation columns.");
            Assert.AreEqual("2.2,5,0,5,0.02,0.02,0,,0,5,0,0,1", lines[2].TrimEnd('\r'));
            Assert.AreEqual("4.4,5.5,0,5.5,0.02,0.02,0,227.27,0,5.5,0,0,1", lines[3].TrimEnd('\r'));
        }

        [TestMethod]
        public void SimulatedMotionExecutor_PlaysPausesSeeksAndCompletesDeterministically()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(50, 0) }
            };
            PathPlanningPipeline pipeline = PathPlanningPipeline.CreateDefault();
            MotionPlan plan = pipeline.Plan(shapes, StageBounds.DefaultSoftLimits, new PathPlanningOptions());

            SimulatedMotionExecutor exec = new SimulatedMotionExecutor();
            bool completedFired = false;
            exec.Completed += delegate { completedFired = true; };

            exec.Load(plan);
            Assert.AreEqual(MotionExecutorState.Idle, exec.State);
            Assert.IsGreaterThan(0.0, exec.TotalTimeMs);

            exec.PlaybackSpeed = 2.0;
            exec.Start();
            Assert.AreEqual(MotionExecutorState.Running, exec.State);

            exec.AdvanceByRealMs(100.0);
            Assert.AreEqual(200.0, exec.CurrentTimeMs, 1e-6);

            exec.Pause();
            Assert.AreEqual(MotionExecutorState.Paused, exec.State);
            exec.AdvanceByRealMs(100.0);
            Assert.AreEqual(200.0, exec.CurrentTimeMs, 1e-6);

            exec.SeekToTimeMs(exec.TotalTimeMs * 0.5);
            Assert.AreEqual(exec.TotalTimeMs * 0.5, exec.CurrentTimeMs, 1e-6);

            exec.Resume();
            exec.AdvanceByRealMs(exec.TotalTimeMs + 1000.0);
            Assert.AreEqual(MotionExecutorState.Completed, exec.State);
            Assert.IsTrue(completedFired);
        }

        [TestMethod]
        public void IncrementalPvtStreamPlanner_ProducesBoundedSmoothBlocksAndFlushesZeroEndVelocity()
        {
            WorkspaceTransform tf = new WorkspaceTransform(
                new GeoPoint(0, 0),
                new GeoPoint(0, 0),
                1.0,
                0.0,
                true,
                GeoBounds.Empty,
                GeoBounds.Empty,
                GeoBounds.FromStageBounds(StageBounds.DefaultSoftLimits),
                false);

            IncrementalPvtStreamPlanner planner = new IncrementalPvtStreamPlanner();
            planner.BeginStream(tf, StageBounds.DefaultSoftLimits, new StreamingOptions
            {
                MinStepMm = 0.5,
                MaxSpeedMmPerSec = 25.0,
                ClampToBounds = true
            });

            List<PvtBlock> emitted = new List<PvtBlock>();
            // Simulate curved freehand stroke including a jitter point and an out-of-bounds excursion.
            GeoPoint[] stroke =
            {
                new GeoPoint(0, 0),
                new GeoPoint(0.1, 0.05),   // micro-jitter filtered
                new GeoPoint(5, 2),
                new GeoPoint(12, 6),
                new GeoPoint(20, 12),
                new GeoPoint(300, 15),     // outside XMax = 260 -> clamped
                new GeoPoint(40, 20)
            };

            double t = 0.0;
            for (int i = 0; i < stroke.Length; i++)
            {
                t += 80.0;
                emitted.AddRange(planner.PushPoint(stroke[i], t));
            }
            emitted.AddRange(planner.EndStream());

            Assert.IsFalse(planner.IsStreaming);
            Assert.AreEqual(1, planner.BoundsClampCount);
            Assert.IsNotEmpty(emitted);

            foreach (PvtBlock b in emitted)
            {
                Assert.IsGreaterThan(0.0, b.TimeMs);
                Assert.IsLessThanOrEqualTo(4000.0, b.TimeMs);
                Assert.IsTrue(StageBounds.DefaultSoftLimits.Contains(b.End.X, b.End.Y));
            }

            PvtBlock last = emitted[emitted.Count - 1];
            Assert.IsTrue(last.IsChainEnd);
            Assert.AreEqual(0.0, last.EndVelocityMmPerSec.X, 1e-9);
            Assert.AreEqual(0.0, last.EndVelocityMmPerSec.Y, 1e-9);
        }
    }
}
