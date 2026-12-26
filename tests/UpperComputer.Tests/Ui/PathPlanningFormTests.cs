using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class PathPlanningFormTests
    {
        [TestMethod]
        public void MainForm_PathMenuAndToolbar_OpensSingleModelessWorkbenchAndRefreshesLimitsOnConnect()
        {
            FakePmacService pmac = new FakePmacService();
            pmac.VariableResponses["I113 I114 I213 I214"] = "250000 -100000 150000 -40000";

            using (TestMainForm form = new TestMainForm(pmac))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                form.Canvas.AddShapeCommand(new CircleShape { Center = new GeoPoint(40, 40), Radius = 15 });

                Assert.IsTrue(form.HasTopLevelMenu("路径"));
                Assert.IsTrue(form.HasMenuItem("路径规划与仿真…"));
                Assert.IsTrue(form.HasToolbarButton("路径规划"));

                form.ClickMenuItem("路径规划与仿真…");
                PathPlanningForm first = form.ActivePathPlanningForm;
                Assert.IsNotNull(first);
                Assert.IsFalse(first.IsDisposed);

                // Clicking toolbar button reuses the same single modeless instance.
                form.ClickToolbarButton("路径规划");
                Assert.AreSame(first, form.ActivePathPlanningForm);

                // Connecting refreshes controller soft limits inside the open workbench.
                form.ClickToolbarButton("连接");
                Assert.IsTrue(first.CurrentPlan.ActiveBounds.FromController);
                Assert.AreEqual(250.0, first.CurrentPlan.ActiveBounds.XMaxMm, 1e-6);
                Assert.AreEqual(-100.0, first.CurrentPlan.ActiveBounds.XMinMm, 1e-6);

                first.Close();
                Assert.IsNull(form.ActivePathPlanningForm);
            }
        }

        [TestMethod]
        public void MainForm_Closing_DisposesOpenPathPlanningWorkbench()
        {
            using (TestMainForm form = new TestMainForm(new FakePmacService()))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();

                form.ClickMenuItem("路径规划与仿真…");
                PathPlanningForm child = form.ActivePathPlanningForm;
                Assert.IsNotNull(child);

                form.Close();
                Assert.IsTrue(child.IsDisposed, "Closing the main window must close the owned path-planning workbench.");
                Assert.IsNull(form.ActivePathPlanningForm);
            }
        }

        [TestMethod]
        public void PathPlanningForm_CanvasShapeChange_TriggersAutomaticReplan()
        {
            FakePmacService pmac = new FakePmacService();
            using (TestMainForm form = new TestMainForm(pmac))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                form.LoadFile(SampleRepository.GetSamplePath("sample.dxf"));
                Assert.AreEqual(9, form.Canvas.Shapes.Count);

                form.ClickMenuItem("路径规划与仿真…");
                PathPlanningForm workbench = form.ActivePathPlanningForm;
                Assert.AreEqual(6, workbench.CurrentPlan.OrderedContours.Count);

                form.Canvas.AddShapeCommand(new CircleShape { Center = new GeoPoint(120, 40), Radius = 8 });
                Assert.AreEqual(7, workbench.CurrentPlan.OrderedContours.Count, "ShapesChanged must replan the open workbench.");

                workbench.Close();
            }
        }

        [TestMethod]
        public void PathPlanningForm_CompareStrategiesTogglePreCompAndBlockOutOfBoundsExport()
        {
            FakePmacService pmac = new FakePmacService();
            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Center = new GeoPoint(50, 50), Radius = 20 },
                new RectangleShape { Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(100, 80) }
            };

            using (TempDirectory settings = new TempDirectory())
            using (PathPlanningForm form = new PathPlanningForm(
                delegate { return shapes; },
                pmac,
                machineSettingsPath: settings.GetPath(MachineSettingsStore.FileName)))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();

                Assert.IsNotNull(form.CurrentPlan);
                Assert.IsTrue(form.CurrentPlan.Validation.IsValid);
                Assert.IsTrue(form.ExportPmcButton.Enabled);
                Assert.Contains("#1->1000X", form.CodeTextBox.Text);

                form.RunStrategyComparison();
                Assert.HasCount(3, form.ComparisonRows);
                Assert.AreEqual(3, form.ComparisonGrid.Rows.Count);

                // Switch to SPLINE1 (index 2) and toggle 5-point pre-compensation.
                form.StrategyCombo.SelectedIndex = 2;
                Assert.AreEqual("pmac-spline1", form.CurrentPlan.StrategyId);
                Assert.IsTrue(form.PreCompCheckBox.Enabled);
                double rawErr = form.CurrentPlan.Accuracy.MaxErrorMm;

                form.PreCompCheckBox.Checked = true;
                double compErr = form.CurrentPlan.Accuracy.MaxErrorMm;
                Assert.IsLessThan(rawErr, compErr, "Enabling 5-point pre-compensation should reduce contour error.");

                // Switch to Manual mode (index 3) and push X offset past soft limit (+260 mm).
                form.ModeCombo.SelectedIndex = 3;
                form.OffsetXInput.Value = 300m;
                Assert.IsFalse(form.CurrentPlan.Validation.IsValid);
                Assert.IsFalse(form.ExportPmcButton.Enabled, "Out-of-bounds manual offset must disable .pmc export.");
            }
        }

        [TestMethod]
        public void ViewportAndProfileChart_RenderAcrossEmptyValidOverlayAndOutOfBoundsStatesWithoutError()
        {
            FakePmacService pmac = new FakePmacService();
            List<GeoShape> shapes = new List<GeoShape>();

            using (TempDirectory settings = new TempDirectory())
            using (PathPlanningForm form = new PathPlanningForm(
                delegate { return shapes; },
                pmac,
                machineSettingsPath: settings.GetPath(MachineSettingsStore.FileName)))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();

                // Empty state render.
                RenderControlToBitmap(form.Viewport);
                RenderControlToBitmap(form.ProfileChart);

                // Valid plan + comparison overlay + both chart modes.
                shapes.Add(new CircleShape { Center = new GeoPoint(40, 40), Radius = 18 });
                shapes.Add(new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(80, 60) });
                form.Replan();
                form.RunStrategyComparison();

                RenderControlToBitmap(form.Viewport);
                form.ProfileChart.Mode = ProfileChartMode.Speed;
                RenderControlToBitmap(form.ProfileChart);
                form.ProfileChart.Mode = ProfileChartMode.ContourError;
                RenderControlToBitmap(form.ProfileChart);

                // Out-of-bounds render.
                form.ModeCombo.SelectedIndex = 3;
                form.OffsetXInput.Value = 320m;
                RenderControlToBitmap(form.Viewport);
            }
        }

        [TestMethod]
        public void PathPlanningForm_CodeTab_OpensUnhighlightedAndSurfacesHardwareWarnings()
        {
            FakePmacService pmac = new FakePmacService();
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(40, 0) }
            };

            using (TempDirectory settings = new TempDirectory())
            using (PathPlanningForm form = new PathPlanningForm(
                delegate { return shapes; },
                pmac,
                machineSettingsPath: settings.GetPath(MachineSettingsStore.FileName)))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();

                form.Tabs.SelectedIndex = 2;
                Application.DoEvents();
                Application.DoEvents();
                Assert.AreEqual(0, form.CodeTextBox.SelectionLength, "The read-only code view must not open with the whole program selected.");
                Assert.Contains("7-bit ASCII 校验通过", form.CodeStatusLabel.Text);
                Assert.Contains("I5192=0", form.CodeTextBox.Text);

                // SPLINE1 with a 5 ms segment time: a hardware risk warning, shown but not blocking export.
                form.StrategyCombo.SelectedIndex = 2;
                form.StrategyParamInput.Value = 5m;
                Assert.IsTrue(form.CurrentPlan.Diagnostics.Any(d => d.Code == "SHORT_BLOCK_TIME" && d.Severity == DiagnosticSeverity.Warning));
                Assert.Contains("警告 1 条", form.CodeStatusLabel.Text);
                Assert.Contains("; WARNING [SHORT_BLOCK_TIME]:", form.CodeTextBox.Text);
                Assert.IsTrue(form.ExportPmcButton.Enabled);
                Assert.Contains("TM 5", form.CodeTextBox.Text);
            }
        }

        [TestMethod]
        public void Viewport_ShowsThePartOfThePathTravelledSoFarInGreen()
        {
            FakePmacService pmac = new FakePmacService();
            List<GeoShape> shapes = new List<GeoShape> { new CircleShape { Center = new GeoPoint(40, 40), Radius = 15 } };

            using (TempDirectory settings = new TempDirectory())
            using (PathPlanningForm form = new PathPlanningForm(
                delegate { return shapes; },
                pmac,
                machineSettingsPath: settings.GetPath(MachineSettingsStore.FileName)))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();

                PathViewportControl viewport = form.Viewport;
                List<TrajectorySample> cutting = form.CurrentPlan.SimulatedTrajectory.Where(s => !s.IsRapid).ToList();
                TrajectorySample quarter = cutting[cutting.Count / 4];
                TrajectorySample half = cutting[cutting.Count / 2];
                TrajectorySample threeQuarters = cutting[cutting.Count * 3 / 4];

                AssertPathColour(viewport, quarter, false, "The plan has just been made.");
                AssertPathColour(viewport, threeQuarters, false, "The plan has just been made.");

                viewport.CurrentSample = half;
                AssertPathColour(viewport, quarter, true, "The playhead is half way.");
                AssertPathColour(viewport, threeQuarters, false, "The playhead is half way.");

                viewport.CurrentSample = form.CurrentPlan.SimulatedTrajectory[0];
                AssertPathColour(viewport, quarter, false, "The playhead is back at the start.");
                AssertPathColour(viewport, threeQuarters, false, "The playhead is back at the start.");

                viewport.CurrentSample = cutting[cutting.Count - 1];
                AssertPathColour(viewport, quarter, true, "The playhead is at the end.");
                AssertPathColour(viewport, threeQuarters, true, "The playhead is at the end.");
            }
        }

        // The sample must be well away from the tool: the marker is drawn over the path there.
        internal static void AssertPathColour(PathViewportControl viewport, TrajectorySample sample, bool travelled, string because)
        {
            StageMapLayout layout = StageMapControl.ComputeLayout(viewport.ClientSize, viewport.SoftLimits, viewport.HardLimits);
            PointF px = layout.MachineToPixel(sample.XMm, sample.YMm);
            using (Bitmap bmp = new Bitmap(viewport.Width, viewport.Height))
            {
                viewport.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                string where = string.Format(
                    CultureInfo.InvariantCulture,
                    "The path at ({0:0.##}, {1:0.##}) mm must be {2}. {3}",
                    sample.XMm,
                    sample.YMm,
                    travelled ? "green" : "dark",
                    because);
                Assert.AreEqual(travelled, HasColourNear(bmp, px, IsTravelledGreen), where);
                Assert.AreEqual(!travelled, HasColourNear(bmp, px, IsPathDark), where);
            }
        }

        private static bool HasColourNear(Bitmap bmp, PointF centre, Func<Color, bool> isColour)
        {
            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    int x = (int)Math.Round(centre.X) + dx;
                    int y = (int)Math.Round(centre.Y) + dy;
                    if (x >= 0 && y >= 0 && x < bmp.Width && y < bmp.Height && isColour(bmp.GetPixel(x, y)))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsTravelledGreen(Color c)
        {
            return c.G > c.R + 40 && c.G > c.B + 40;
        }

        private static bool IsPathDark(Color c)
        {
            return c.R < 110 && c.G < 110 && c.B < 110;
        }

        internal static void RenderControlToBitmap(Control control)
        {
            int w = control.Width > 20 ? control.Width : 400;
            int h = control.Height > 20 ? control.Height : 220;
            using (Bitmap bmp = new Bitmap(w, h))
            {
                control.DrawToBitmap(bmp, new Rectangle(0, 0, w, h));
                Assert.AreEqual(w, bmp.Width);
                Assert.AreEqual(h, bmp.Height);
            }
        }
    }
}
