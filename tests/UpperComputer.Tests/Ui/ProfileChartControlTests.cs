using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class ProfileChartControlTests
    {
        // Every picture of a test holds a position 0.2 mm off the line, so all are drawn to the same scale.
        private static MotionPlan LinePlan()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(40, 0) }
            };
            return PathPlanningPipeline.CreateDefault().Plan(shapes, StageBounds.DefaultSoftLimits, new PathPlanningOptions
            {
                Mapping = new WorkspaceMappingOptions
                {
                    Mode = WorkspaceMappingMode.AnchorToMachineOrigin,
                    InvertY = false
                }
            });
        }

        private static MachineTrajectorySample At(double timeMs, double xMm, double yMm, bool isRapid = false)
        {
            return new MachineTrajectorySample(timeMs, xMm, yMm, xMm, yMm, isRapid);
        }

        private static Bitmap RenderMeasured(MotionPlan plan, params MachineTrajectorySample[] samples)
        {
            MachineTrajectoryRecord record = new MachineTrajectoryRecord(
                plan, 10, new DateTime(2026, 12, 21, 12, 0, 0), true, samples, 10.0, false, 0);
            using (ProfileChartControl chart = new ProfileChartControl
            {
                Size = new Size(420, 220),
                Mode = ProfileChartMode.MeasuredError,
                ShowCursor = false,
                Plan = plan,
                MeasuredDeviations = MachineTrajectoryComparison.Compare(plan, record).Deviations
            })
            {
                Bitmap bitmap = new Bitmap(chart.Width, chart.Height);
                chart.DrawToBitmap(bitmap, new Rectangle(0, 0, chart.Width, chart.Height));
                return bitmap;
            }
        }

        private static byte[] Pixels(Bitmap bitmap)
        {
            BitmapData data = bitmap.LockBits(
                new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                byte[] bytes = new byte[data.Stride * data.Height];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                return bytes;
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }

        private static int DifferingPixels(Bitmap a, Bitmap b)
        {
            byte[] left = Pixels(a);
            byte[] right = Pixels(b);
            int differing = 0;
            for (int i = 0; i < left.Length; i += 4)
            {
                if (left[i] != right[i] || left[i + 1] != right[i + 1] || left[i + 2] != right[i + 2])
                {
                    differing++;
                }
            }
            return differing;
        }

        [TestMethod]
        public void MeasuredCurve_StartsAgainAfterARapidMove()
        {
            MotionPlan plan = LinePlan();
            IReadOnlyList<TrajectorySample> simulated = plan.SimulatedTrajectory;
            double step = simulated[simulated.Count - 1].TimeMs / 10.0;
            MachineTrajectorySample lone = At(0, 5, 0.2);
            MachineTrajectorySample move = At(step, 30, 20, true);
            MachineTrajectorySample first = At(2 * step, 20, 0.1);
            MachineTrajectorySample second = At(3 * step, 21, 0.2);

            using (Bitmap withLone = RenderMeasured(plan, lone, move, first, second))
            using (Bitmap withoutLone = RenderMeasured(plan, move, first, second))
            using (Bitmap noPair = RenderMeasured(plan, move, At(3 * step, 5, 0.2)))
            {
                Assert.AreEqual(
                    0,
                    DifferingPixels(withLone, withoutLone),
                    "A position on its own draws nothing, so the curve must not cross the move to reach what follows.");
                Assert.IsGreaterThan(0, DifferingPixels(withoutLone, noPair), "The two positions after the move are joined.");
            }
        }

        [TestMethod]
        public void MeasuredCurve_EndsAtARapidMove()
        {
            MotionPlan plan = LinePlan();
            IReadOnlyList<TrajectorySample> simulated = plan.SimulatedTrajectory;
            double step = simulated[simulated.Count - 1].TimeMs / 10.0;
            MachineTrajectorySample first = At(0, 5, 0.1);
            MachineTrajectorySample second = At(step, 6, 0.2);
            MachineTrajectorySample move = At(2 * step, 30, 20, true);
            MachineTrajectorySample lone = At(3 * step, 20, 0.2);

            using (Bitmap withLone = RenderMeasured(plan, first, second, move, lone))
            using (Bitmap withoutLone = RenderMeasured(plan, first, second))
            using (Bitmap noPair = RenderMeasured(plan, At(0, 5, 0.2)))
            {
                Assert.AreEqual(
                    0,
                    DifferingPixels(withLone, withoutLone),
                    "A position on its own draws nothing, so the curve must not cross the move to reach it.");
                Assert.IsGreaterThan(0, DifferingPixels(withoutLone, noPair), "The two positions before the move are joined.");
            }
        }
    }
}
