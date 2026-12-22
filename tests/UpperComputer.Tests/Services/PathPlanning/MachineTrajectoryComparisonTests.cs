using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning;

namespace UpperComputer.Tests.Services.PathPlanning
{
    [TestClass]
    public class MachineTrajectoryComparisonTests
    {
        // The drawings lie where they are drawn: anchored to the machine origin, Y not flipped.
        private static MotionPlan Plan(params GeoShape[] shapes)
        {
            List<GeoShape> list = new List<GeoShape>(shapes);
            return PathPlanningPipeline.CreateDefault().Plan(list, StageBounds.DefaultSoftLimits, new PathPlanningOptions
            {
                Mapping = new WorkspaceMappingOptions
                {
                    Mode = WorkspaceMappingMode.AnchorToMachineOrigin,
                    InvertY = false
                }
            });
        }

        private static MotionPlan LinePlan()
        {
            return Plan(new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(40, 0) });
        }

        private static MachineTrajectorySample At(
            double timeMs,
            double xMm,
            double yMm,
            bool isRapid = false,
            double? commandedXMm = null,
            double? commandedYMm = null)
        {
            return new MachineTrajectorySample(
                timeMs, xMm, yMm, commandedXMm ?? xMm, commandedYMm ?? yMm, isRapid);
        }

        private static MachineTrajectoryReport Compare(MotionPlan plan, params MachineTrajectorySample[] samples)
        {
            MachineTrajectoryRecord record = new MachineTrajectoryRecord(
                plan, 10, new DateTime(2026, 12, 16, 20, 0, 0), true, samples, 2.0, false, 0);
            return MachineTrajectoryComparison.Compare(plan, record);
        }

        [TestMethod]
        public void Circle_SampledHalfAMillimeterOutsideThePath_DeviatesHalfAMillimeter()
        {
            MotionPlan plan = Plan(new CircleShape { Center = new GeoPoint(50, 50), Radius = 20 });
            List<MachineTrajectorySample> samples = new List<MachineTrajectorySample>();
            for (int degree = 0; degree < 360; degree += 15)
            {
                double rad = degree * Math.PI / 180.0;
                samples.Add(At(degree, 50 + 20.5 * Math.Cos(rad), 50 + 20.5 * Math.Sin(rad)));
            }

            MachineTrajectoryReport report = Compare(plan, samples.ToArray());

            Assert.AreEqual(0.5, report.Overall.MaxErrorMm, 1e-6);
            Assert.AreEqual(0.5, report.Overall.MeanErrorMm, 1e-6);
            Assert.AreEqual(0.5, report.Overall.RmsErrorMm, 1e-6);
            Assert.AreEqual(0.5, report.Overall.P95ErrorMm, 1e-6);
            Assert.AreEqual(24, report.Overall.CuttingSampleCount);
            Assert.AreEqual(24, report.OnArcs.CuttingSampleCount);
            Assert.AreEqual(0, report.OnLines.CuttingSampleCount);
            Assert.AreEqual(0, report.RapidSampleCount);
            Assert.AreEqual(0.0, report.FollowingError.MaxErrorMm, 1e-9);
            Assert.IsNotNull(report.Worst);
            Assert.IsTrue(report.Worst.OnArc);
            Assert.AreEqual(20.0, Math.Sqrt(
                Math.Pow(report.Worst.NearestPoint.X - 50, 2) + Math.Pow(report.Worst.NearestPoint.Y - 50, 2)), 1e-9);
        }

        [TestMethod]
        public void LinesAndArcs_AreSummarizedSeparately_AndRapidPositionsTakeNoPart()
        {
            MotionPlan plan = Plan(
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(40, 0) },
                new CircleShape { Center = new GeoPoint(80, 0), Radius = 10 });
            List<MachineTrajectorySample> samples = new List<MachineTrajectorySample>();
            for (double x = 5; x <= 35; x += 5)
            {
                samples.Add(At(samples.Count * 2.0, x, 0.1));
            }
            samples.Add(At(samples.Count * 2.0, 60, 30, true));
            for (int degree = 0; degree < 360; degree += 36)
            {
                double rad = degree * Math.PI / 180.0;
                samples.Add(At(samples.Count * 2.0, 80 + 9.8 * Math.Cos(rad), 9.8 * Math.Sin(rad)));
            }

            MachineTrajectoryReport report = Compare(plan, samples.ToArray());

            Assert.AreEqual(0.1, report.OnLines.MaxErrorMm, 1e-6);
            Assert.AreEqual(7, report.OnLines.CuttingSampleCount);
            Assert.AreEqual(0.2, report.OnArcs.MaxErrorMm, 1e-6);
            Assert.AreEqual(10, report.OnArcs.CuttingSampleCount);
            Assert.AreEqual(0.2, report.Overall.MaxErrorMm, 1e-6);
            Assert.AreEqual(17, report.Overall.CuttingSampleCount);
            Assert.AreEqual(1, report.RapidSampleCount);
            Assert.HasCount(17, report.Deviations);
            Assert.IsFalse(report.Deviations[0].OnArc);
            Assert.IsTrue(report.Deviations[16].OnArc);
        }

        [TestMethod]
        public void PositionsSampledWhileTheAxesRest_AreCountedOnce()
        {
            MotionPlan plan = LinePlan();

            MachineTrajectoryReport report = Compare(
                plan,
                At(0, 10, 0),
                At(2, 10, 0),
                At(4, 10, 0),
                At(6, 10.01, 0));

            Assert.AreEqual(2, report.Overall.CuttingSampleCount);
            Assert.HasCount(4, report.Deviations);
            Assert.IsTrue(report.Deviations[0].IsCounted);
            Assert.IsFalse(report.Deviations[1].IsCounted);
            Assert.IsFalse(report.Deviations[2].IsCounted);
            Assert.IsTrue(report.Deviations[3].IsCounted);
        }

        [TestMethod]
        public void Speed_IsTheDistanceSinceThePreviousPositionOnTheDrawing_OverTheTimeBetweenThem()
        {
            MotionPlan plan = LinePlan();

            MachineTrajectoryReport report = Compare(
                plan,
                At(0, 0, 0),
                At(2, 0.01, 0),
                At(4, 0.01, 0));

            Assert.IsNull(report.Deviations[0].SpeedMmPerSec);
            Assert.AreEqual(5.0, report.Deviations[1].SpeedMmPerSec.Value, 1e-9);
            Assert.AreEqual(0.0, report.Deviations[2].SpeedMmPerSec.Value, 1e-9);
        }

        [TestMethod]
        public void Speed_IsNotMeasuredAcrossARapidMove()
        {
            MotionPlan plan = LinePlan();

            MachineTrajectoryReport report = Compare(
                plan,
                At(0, 5, 0),
                At(500, 10, 0),
                At(600, 60, 30, true),
                At(1100, 20, 0),
                At(1600, 25, 0));

            Assert.IsNull(report.Deviations[2].SpeedMmPerSec, "A RAPID move lies between this position and the one before it on the drawing.");
            Assert.AreEqual(10.0, report.Deviations[1].SpeedMmPerSec.Value, 1e-9);
            Assert.AreEqual(10.0, report.Deviations[3].SpeedMmPerSec.Value, 1e-9, "The speed is measured again from the next position on.");
            Assert.AreEqual(4, report.Overall.CuttingSampleCount);
        }

        [TestMethod]
        public void FollowingError_IsHowFarTheAxesWereFromWhereTheyWereCommanded()
        {
            MotionPlan plan = LinePlan();

            MachineTrajectoryReport report = Compare(
                plan,
                At(0, 10, 0, false, 10, 0.02),
                At(2, 20, 0, false, 20, 0));

            Assert.AreEqual(0.02, report.Deviations[0].FollowingErrorMm, 1e-9);
            Assert.AreEqual(0.02, report.FollowingError.MaxErrorMm, 1e-9);
            Assert.AreEqual(0.0, report.Overall.MaxErrorMm, 1e-9, "The axes were on the path; the command was not.");
        }

        [TestMethod]
        public void OnlyRapidPositions_LeaveNothingToCompare()
        {
            MotionPlan plan = LinePlan();

            MachineTrajectoryReport report = Compare(plan, At(0, 0, 0, true), At(2, 5, 0, true));

            Assert.AreEqual(2, report.RapidSampleCount);
            Assert.IsEmpty(report.Deviations);
            Assert.IsNull(report.Worst);
            Assert.AreEqual(0, report.Overall.CuttingSampleCount);
            Assert.AreEqual(0.0, report.Overall.MaxErrorMm);
        }
    }
}
