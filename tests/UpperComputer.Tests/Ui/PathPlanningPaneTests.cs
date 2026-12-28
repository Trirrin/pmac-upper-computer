using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class PathPlanningPaneTests
    {
        [TestMethod]
        public void MainWindow_PlanningPaneIsAlwaysThere_AndRefreshesLimitsOnConnect()
        {
            FakePmacService pmac = new FakePmacService();
            pmac.VariableResponses["I113 I114 I213 I214"] = "250000 -100000 150000 -40000";

            using (TestMainForm form = new TestMainForm(pmac))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                form.Canvas.AddShapeCommand(new CircleShape { Center = new GeoPoint(40, 40), Radius = 15 });

                // The planning pane is part of the window: it is there as soon as the window is shown.
                PathPlanningPane first = form.ActivePathPlanningPane;
                Assert.IsNotNull(first);
                Assert.IsFalse(first.IsDisposed);

                // Connecting refreshes controller soft limits inside the work pane.
                form.ClickToolbarButton("连接");
                Assert.IsTrue(first.CurrentPlan.ActiveBounds.FromController);
                Assert.AreEqual(250.0, first.CurrentPlan.ActiveBounds.XMaxMm, 1e-6);
                Assert.AreEqual(-100.0, first.CurrentPlan.ActiveBounds.XMinMm, 1e-6);
            }
        }

        [TestMethod]
        public void Canvas_ScaleFollowsThePlan_AndPointsPlusYDown()
        {
            using (TestMainForm form = new TestMainForm(new FakePmacService()))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                form.Canvas.AddShapeCommand(new CircleShape { Center = new GeoPoint(40, 40), Radius = 15 });

                // The canvas shows the plan's machine frame, so its scale reads machine coordinates.
                PathPlanningPane pane = form.ActivePathPlanningPane;
                Affine2D expected = Affine2D.FromPointMap(pane.CurrentPlan.Transform.TransformPoint);
                Affine2D model = form.Canvas.Mapper.Config.Model;
                Assert.AreEqual(expected.Mxx, model.Mxx, 1e-9);
                Assert.AreEqual(expected.Mxy, model.Mxy, 1e-9);
                Assert.AreEqual(expected.Myx, model.Myx, 1e-9);
                Assert.AreEqual(expected.Myy, model.Myy, 1e-9);
                Assert.AreEqual(expected.Tx, model.Tx, 1e-9);
                Assert.AreEqual(expected.Ty, model.Ty, 1e-9);

                Assert.IsFalse(form.Canvas.Mapper.Config.YFlip);
                GeoPoint axesOrigin = form.Canvas.Mapper.ViewToPixel(new GeoPoint(0, 0));
                Assert.IsTrue(form.Canvas.Mapper.ViewToPixel(new GeoPoint(0, 10)).Y > axesOrigin.Y, "+Y runs down the screen.");

                // The tool at the machine origin sits where the axes cross.
                GeoPoint machineZero = form.Canvas.Mapper.MachineToPixel(
                    pane.CurrentPlan.Transform.InverseTransformPoint(new GeoPoint(0, 0)));
                Assert.AreEqual(axesOrigin.X, machineZero.X, 1e-9);
                Assert.AreEqual(axesOrigin.Y, machineZero.Y, 1e-9);
            }
        }

        [TestMethod]
        public void AnchorMode_PutsTheDrawingsTopLeftCornerWhereTheAxesCross()
        {
            using (TestMainForm form = new TestMainForm(new FakePmacService()))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                // Placed the way heart.dxf is: off its own origin, up and to the right of it.
                form.Canvas.AddShapeCommand(new RectangleShape { Corner1 = new GeoPoint(20, 13.85), Corner2 = new GeoPoint(100, 86.15) });

                PathPlanningPane pane = form.ActivePathPlanningPane;
                pane.ModeCombo.SelectedIndex = 2;
                WorkspaceTransform transform = pane.CurrentPlan.Transform;
                Assert.AreEqual(0.0, transform.MappedBounds.MinX, 1e-9);
                Assert.AreEqual(0.0, transform.MappedBounds.MinY, 1e-9);

                // The canvas reads the plan's machine frame, so the corner lies where the axes cross.
                GeoPoint axesOrigin = form.Canvas.Mapper.ViewToPixel(new GeoPoint(0, 0));
                GeoPoint corner = form.Canvas.Mapper.MachineToPixel(new GeoPoint(20, 86.15));
                Assert.AreEqual(axesOrigin.X, corner.X, 1e-6);
                Assert.AreEqual(axesOrigin.Y, corner.Y, 1e-6);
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

                PathPlanningPane child = form.ActivePathPlanningPane;
                Assert.IsNotNull(child);

                form.Close();
                Assert.IsTrue(child.IsDisposed, "Closing the main window must dispose the hosted path-planning pane.");
            }
        }

        [TestMethod]
        public void CanvasShapeChange_TriggersAutomaticReplan()
        {
            FakePmacService pmac = new FakePmacService();
            using (TestMainForm form = new TestMainForm(pmac))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                form.LoadFile(SampleRepository.GetSamplePath("sample.dxf"));
                Assert.AreEqual(9, form.Canvas.Shapes.Count);

                PathPlanningPane workbench = form.ActivePathPlanningPane;
                Assert.AreEqual(6, workbench.CurrentPlan.OrderedContours.Count);

                form.Canvas.AddShapeCommand(new CircleShape { Center = new GeoPoint(120, 40), Radius = 8 });
                Assert.AreEqual(7, workbench.CurrentPlan.OrderedContours.Count, "ShapesChanged must replan the hosted pane.");

                Assert.IsTrue(workbench.CanvasHost.Controls.OfType<CanvasPanel>().Contains(form.Canvas),
                    "The canvas must sit inside the pane's host area.");
            }
        }

        [TestMethod]
        public void Pane_CompareStrategiesTogglePreCompAndBlockOutOfBoundsExport()
        {
            FakePmacService pmac = new FakePmacService();
            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Center = new GeoPoint(50, 50), Radius = 20 },
                new RectangleShape { Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(100, 80) }
            };

            using (TempDirectory settings = new TempDirectory())
            using (PathPlanningPane pane = new PathPlanningPane(
                delegate { return shapes; },
                pmac,
                machineSettingsPath: settings.GetPath(MachineSettingsStore.FileName)))
            using (new PaneHost(pane))
            {
                Assert.IsNotNull(pane.CurrentPlan);
                Assert.IsTrue(pane.CurrentPlan.Validation.IsValid);
                Assert.IsTrue(pane.ExportPmcButton.Enabled);
                Assert.Contains("#1->1000X", pane.CodeTextBox.Text);

                pane.RunStrategyComparison();
                Assert.HasCount(3, pane.ComparisonRows);
                Assert.AreEqual(3, pane.ComparisonGrid.Rows.Count);

                // Switch to SPLINE1 (index 2) and toggle 5-point pre-compensation.
                pane.StrategyCombo.SelectedIndex = 2;
                Assert.AreEqual("pmac-spline1", pane.CurrentPlan.StrategyId);
                Assert.IsTrue(pane.PreCompCheckBox.Enabled);
                double rawErr = pane.CurrentPlan.Accuracy.MaxErrorMm;

                pane.PreCompCheckBox.Checked = true;
                double compErr = pane.CurrentPlan.Accuracy.MaxErrorMm;
                Assert.IsLessThan(rawErr, compErr, "Enabling 5-point pre-compensation should reduce contour error.");

                // Switch to Manual mode (index 3) and push X offset past soft limit (+260 mm).
                pane.ModeCombo.SelectedIndex = 3;
                pane.OffsetXInput.Value = 300m;
                Assert.IsFalse(pane.CurrentPlan.Validation.IsValid);
                Assert.IsFalse(pane.ExportPmcButton.Enabled, "Out-of-bounds manual offset must disable .pmc export.");
            }
        }

        [TestMethod]
        public void CanvasOverlay_RenderAcrossEmptyValidOverlayAndOutOfBoundsStatesWithoutError()
        {
            FakePmacService pmac = new FakePmacService();
            List<GeoShape> shapes = new List<GeoShape>();

            using (TempDirectory settings = new TempDirectory())
            using (CanvasPanel canvas = new CanvasPanel { Mapper = new CoordinateMapper(new MapConfig()) })
            using (PathPlanningPane pane = new PathPlanningPane(
                delegate { return shapes; },
                pmac,
                canvas,
                machineSettingsPath: settings.GetPath(MachineSettingsStore.FileName)))
            using (new PaneHost(pane))
            {
                canvas.Dock = DockStyle.Fill;
                pane.CanvasHost.Controls.Add(canvas);
                canvas.ResetView();

                // Empty state render.
                RenderControlToBitmap(canvas);
                RenderControlToBitmap(pane.ProfileChart);

                // Valid plan + comparison overlay + both chart modes.
                shapes.Add(new CircleShape { Center = new GeoPoint(40, 40), Radius = 18 });
                shapes.Add(new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(80, 60) });
                canvas.Shapes.AddRange(shapes);
                canvas.FitToView();
                pane.Replan();
                pane.RunStrategyComparison();

                RenderControlToBitmap(canvas);
                pane.ProfileChart.Mode = ProfileChartMode.Speed;
                RenderControlToBitmap(pane.ProfileChart);
                pane.ProfileChart.Mode = ProfileChartMode.ContourError;
                RenderControlToBitmap(pane.ProfileChart);

                // Out-of-bounds render.
                pane.ModeCombo.SelectedIndex = 3;
                pane.OffsetXInput.Value = 320m;
                RenderControlToBitmap(canvas);
            }
        }

        [TestMethod]
        public void Pane_CodeTab_OpensUnhighlightedAndSurfacesHardwareWarnings()
        {
            FakePmacService pmac = new FakePmacService();
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(40, 0) }
            };

            using (TempDirectory settings = new TempDirectory())
            using (PathPlanningPane pane = new PathPlanningPane(
                delegate { return shapes; },
                pmac,
                machineSettingsPath: settings.GetPath(MachineSettingsStore.FileName)))
            using (new PaneHost(pane))
            {
                pane.Tabs.SelectedIndex = 2;
                Application.DoEvents();
                Application.DoEvents();
                Assert.AreEqual(0, pane.CodeTextBox.SelectionLength, "The read-only code view must not open with the whole program selected.");
                Assert.Contains("7-bit ASCII 校验通过", pane.CodeStatusLabel.Text);
                Assert.Contains("I5192=0", pane.CodeTextBox.Text);

                // SPLINE1 with a 5 ms segment time: a hardware risk warning, shown but not blocking export.
                pane.StrategyCombo.SelectedIndex = 2;
                pane.StrategyParamInput.Value = 5m;
                Assert.IsTrue(pane.CurrentPlan.Diagnostics.Any(d => d.Code == "SHORT_BLOCK_TIME" && d.Severity == DiagnosticSeverity.Warning));
                Assert.Contains("警告 1 条", pane.CodeStatusLabel.Text);
                Assert.Contains("; WARNING [SHORT_BLOCK_TIME]:", pane.CodeTextBox.Text);
                Assert.IsTrue(pane.ExportPmcButton.Enabled);
                Assert.Contains("TM 5", pane.CodeTextBox.Text);
            }
        }

        [TestMethod]
        public void CanvasOverlay_ShowsThePartOfThePathTravelledSoFarInGreen()
        {
            FakePmacService pmac = new FakePmacService();
            List<GeoShape> shapes = new List<GeoShape> { new CircleShape { Center = new GeoPoint(40, 40), Radius = 15 } };

            using (TempDirectory settings = new TempDirectory())
            using (CanvasPanel canvas = new CanvasPanel { Mapper = new CoordinateMapper(new MapConfig()) })
            using (PathPlanningPane pane = new PathPlanningPane(
                delegate { return shapes; },
                pmac,
                canvas,
                machineSettingsPath: settings.GetPath(MachineSettingsStore.FileName)))
            using (new PaneHost(pane))
            {
                canvas.Dock = DockStyle.Fill;
                pane.CanvasHost.Controls.Add(canvas);
                // The overlay folds machine points back onto the shapes, so the view must fit the shapes
                // for the planned path to land inside the visible canvas area.
                canvas.Shapes.AddRange(shapes);
                canvas.FitToView();

                PathOverlay overlay = pane.Overlay;
                WorkspaceTransform transform = pane.CurrentPlan.Transform;
                List<TrajectorySample> cutting = pane.CurrentPlan.SimulatedTrajectory.Where(s => !s.IsRapid).ToList();
                TrajectorySample quarter = cutting[cutting.Count / 4];
                TrajectorySample half = cutting[cutting.Count / 2];
                TrajectorySample threeQuarters = cutting[cutting.Count * 3 / 4];

                AssertPathColour(canvas, transform, quarter, false, "The plan has just been made.");
                AssertPathColour(canvas, transform, threeQuarters, false, "The plan has just been made.");

                overlay.CurrentSample = half;
                AssertPathColour(canvas, transform, quarter, true, "The playhead is half way.");
                AssertPathColour(canvas, transform, threeQuarters, false, "The playhead is half way.");

                overlay.CurrentSample = pane.CurrentPlan.SimulatedTrajectory[0];
                AssertPathColour(canvas, transform, quarter, false, "The playhead is back at the start.");
                AssertPathColour(canvas, transform, threeQuarters, false, "The playhead is back at the start.");

                overlay.CurrentSample = cutting[cutting.Count - 1];
                AssertPathColour(canvas, transform, quarter, true, "The playhead is at the end.");
                AssertPathColour(canvas, transform, threeQuarters, true, "The playhead is at the end.");
            }
        }

        [TestMethod]
        public void Canvas_ShowsWhereTheAxesAre_BeforeAnythingIsDrawn_AndOnlyWhileNothingRunsThePlan()
        {
            FakePmacService pmac = new FakePmacService();

            using (TempDirectory settings = new TempDirectory())
            using (CanvasPanel canvas = new CanvasPanel { Mapper = new CoordinateMapper(new MapConfig()) })
            using (PathPlanningPane pane = new PathPlanningPane(
                delegate { return new GeoShape[0]; },
                pmac,
                canvas,
                machineSettingsPath: settings.GetPath(MachineSettingsStore.FileName)))
            using (new PaneHost(pane))
            {
                canvas.Dock = DockStyle.Fill;
                pane.CanvasHost.Controls.Add(canvas);
                canvas.FitToView();

                WorkspaceTransform transform = pane.CurrentPlan.Transform;
                Assert.IsNotNull(transform, "Even an empty drawing is mapped onto the stage.");

                // Disconnected: there is no position to show.
                Assert.IsNull(pane.Overlay.LivePosition);
                Assert.IsFalse(HasMarkerAt(canvas, transform, 60, 25));

                pane.SetLivePosition(60, 25);
                Assert.IsTrue(pane.Overlay.FollowLivePosition, "Nothing runs the plan, so the marker is the axes'.");
                Assert.IsTrue(HasMarkerAt(canvas, transform, 60, 25));

                // A jog moves the axes, and the marker with them.
                pane.SetLivePosition(100, 120);
                Assert.IsFalse(HasMarkerAt(canvas, transform, 60, 25));
                Assert.IsTrue(HasMarkerAt(canvas, transform, 100, 120));

                // While a run or the simulation moves the tool along the plan, that is what is shown.
                pane.Overlay.FollowLivePosition = false;
                Assert.IsFalse(HasMarkerAt(canvas, transform, 100, 120));

                pane.SetLivePosition(null, null);
                Assert.IsNull(pane.Overlay.LivePosition);
            }
        }

        // The tool marker is a dark ring with a cross; the frame and the axes around it are lighter grey.
        private static bool HasMarkerAt(CanvasPanel canvas, WorkspaceTransform transform, double xMm, double yMm)
        {
            GeoPoint drawing = transform.InverseTransformPoint(new GeoPoint(xMm, yMm));
            GeoPoint mapped = canvas.Mapper.MachineToPixel(drawing);
            using (Bitmap bmp = new Bitmap(Math.Max(1, canvas.Width), Math.Max(1, canvas.Height)))
            {
                canvas.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                return HasColourNear(bmp, new PointF((float)mapped.X, (float)mapped.Y), c => c.R < 70 && c.G < 70 && c.B < 70);
            }
        }

        // The sample must be well away from the tool: the marker is drawn over the path there. The machine
        // point folds back through the plan's inverse transform, exactly how the canvas draws the overlay.
        // Only the green is looked for: on the shared canvas the drawing's own outline is dark underneath
        // the path, so "no dark pixel nearby" no longer says "not travelled" the way it did on the white
        // background of the former stage viewport.
        internal static void AssertPathColour(CanvasPanel canvas, WorkspaceTransform transform, TrajectorySample sample, bool travelled, string because)
        {
            GeoPoint drawing = transform.InverseTransformPoint(new GeoPoint(sample.XMm, sample.YMm));
            GeoPoint mapped = canvas.Mapper.MachineToPixel(drawing);
            PointF px = new PointF((float)mapped.X, (float)mapped.Y);
            using (Bitmap bmp = new Bitmap(Math.Max(1, canvas.Width), Math.Max(1, canvas.Height)))
            {
                canvas.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                string where = string.Format(
                    CultureInfo.InvariantCulture,
                    "The path at ({0:0.##}, {1:0.##}) mm must be {2}. {3}",
                    sample.XMm,
                    sample.YMm,
                    travelled ? "green" : "not green",
                    because);
                Assert.AreEqual(travelled, HasColourNear(bmp, px, IsTravelledGreen), where);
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
