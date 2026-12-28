using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    /// <summary>
    /// The canvas shows +Y downwards and reads its scale in the stage frame: the plan's machine
    /// coordinates once there is a plan, the drawing turned the stage's way up before.
    /// </summary>
    [STATestClass]
    public class CanvasStageFrameTests
    {
        private static readonly GeoPoint[] RectangleCorners =
        {
            new GeoPoint(0, 0), new GeoPoint(100, 0), new GeoPoint(100, 50), new GeoPoint(0, 50)
        };

        [TestMethod]
        public void Canvas_DrawsPlusYDown_AndLeavesTheDrawingWhereItWas()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                // A Y-up mapper shows the drawing point (12, 7) 70 px above the origin row.
                CoordinateMapper yUp = new CoordinateMapper(new MapConfig { OriginX = 200, OriginY = 150, Scale = 10, YFlip = true });
                GeoPoint yUpPixel = yUp.MachineToPixel(new GeoPoint(12, 7));

                canvas.Mapper = new CoordinateMapper(new MapConfig { OriginX = 200, OriginY = 150, Scale = 10, YFlip = true });

                Assert.IsFalse(canvas.Mapper.Config.YFlip);
                GeoPoint pixel = canvas.Mapper.MachineToPixel(new GeoPoint(12, 7));
                Assert.AreEqual(yUpPixel.X, pixel.X, 1e-9);
                Assert.AreEqual(yUpPixel.Y, pixel.Y, 1e-9);

                // The scale runs downwards: ten millimetres up it lie 100 px further down the screen.
                GeoPoint zero = canvas.Mapper.ViewToPixel(new GeoPoint(0, 0));
                GeoPoint ten = canvas.Mapper.ViewToPixel(new GeoPoint(0, 10));
                Assert.AreEqual(zero.X, ten.X, 1e-9);
                Assert.AreEqual(100.0, ten.Y - zero.Y, 1e-9);

                // and the drawing point (12, 7) is read as (12, -7).
                GeoPoint read = canvas.Mapper.DrawingToView(new GeoPoint(12, 7));
                Assert.AreEqual(12.0, read.X, 1e-12);
                Assert.AreEqual(-7.0, read.Y, 1e-12);
            }
        }

        [TestMethod]
        public void PlanOverlay_MakesTheScaleReadMachineCoordinates_AndMovesNothingOnScreen()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 800;
                canvas.Height = 600;
                // Before a plan the scale is the drawing with +Y down: this centres the drawing point (50, 30).
                canvas.SetView(50, -30, 4);
                MotionPlan plan = CentredPlan();
                WorkspaceTransform transform = plan.Transform;

                GeoPoint[] before = RectangleCorners.Select(c => canvas.Mapper.MachineToPixel(c)).ToArray();
                // What the canvas showed before the plan: the same pixels, drawn with +Y up.
                CoordinateMapper beforePlan = new CoordinateMapper(new MapConfig
                {
                    OriginX = canvas.Mapper.Config.OriginX,
                    OriginY = canvas.Mapper.Config.OriginY,
                    Scale = canvas.Mapper.Config.Scale,
                    YFlip = true
                });

                PathOverlay overlay = new PathOverlay { Plan = plan };
                canvas.SetPlanOverlay(overlay);

                // The drawing keeps its place.
                for (int i = 0; i < RectangleCorners.Length; i++)
                {
                    GeoPoint after = canvas.Mapper.MachineToPixel(RectangleCorners[i]);
                    Assert.AreEqual(before[i].X, after.X, 1e-9);
                    Assert.AreEqual(before[i].Y, after.Y, 1e-9);
                }

                // The scale now reads machine coordinates: every drawing point reads as where the plan puts it.
                foreach (GeoPoint corner in RectangleCorners)
                {
                    GeoPoint read = canvas.Mapper.DrawingToView(corner);
                    GeoPoint machine = transform.TransformPoint(corner);
                    Assert.AreEqual(machine.X, read.X, 1e-9);
                    Assert.AreEqual(machine.Y, read.Y, 1e-9);
                }

                // The stage and the tool land where the old fold-back into the drawing put them.
                foreach (GeoPoint machine in new[] { new GeoPoint(0, 0), new GeoPoint(-118, -49), new GeoPoint(260, 160), new GeoPoint(33.3, 44.4) })
                {
                    GeoPoint shown = canvas.Mapper.ViewToPixel(machine);
                    GeoPoint folded = beforePlan.MachineToPixel(transform.InverseTransformPoint(machine));
                    Assert.AreEqual(folded.X, shown.X, 1e-9);
                    Assert.AreEqual(folded.Y, shown.Y, 1e-9);
                }

                // One zero: the axes cross where the tool is at machine (0, 0). The drawing's own origin
                // is a different point on the stage, so it is no longer marked as one.
                GeoPoint axesOrigin = canvas.Mapper.ViewToPixel(new GeoPoint(0, 0));
                GeoPoint toolAtMachineZero = canvas.Mapper.MachineToPixel(transform.InverseTransformPoint(new GeoPoint(0, 0)));
                Assert.AreEqual(toolAtMachineZero.X, axesOrigin.X, 1e-9);
                Assert.AreEqual(toolAtMachineZero.Y, axesOrigin.Y, 1e-9);
                GeoPoint drawingOrigin = canvas.Mapper.MachineToPixel(new GeoPoint(0, 0));
                Assert.AreNotEqual(axesOrigin.X, drawingOrigin.X, 1e-6);
                Assert.AreNotEqual(axesOrigin.Y, drawingOrigin.Y, 1e-6);
            }
        }

        [TestMethod]
        public void StageBounds_AreGivenInMachineMillimetres_AndFitTheViewWhenNothingIsDrawn()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 900;
                canvas.Height = 500;
                MotionPlan plan = CentredPlan();
                PathOverlay overlay = new PathOverlay();
                double minX, minY, maxX, maxY;
                Assert.IsFalse(overlay.TryGetStageBounds(out minX, out minY, out maxX, out maxY));

                overlay.Plan = plan;
                Assert.IsTrue(overlay.TryGetStageBounds(out minX, out minY, out maxX, out maxY));
                Assert.AreEqual(plan.ActiveBounds.XMinMm, minX, 1e-9);
                Assert.AreEqual(plan.ActiveBounds.YMinMm, minY, 1e-9);
                Assert.AreEqual(plan.ActiveBounds.XMaxMm, maxX, 1e-9);
                Assert.AreEqual(plan.ActiveBounds.YMaxMm, maxY, 1e-9);

                canvas.SetPlanOverlay(overlay);
                canvas.FitToView();
                GeoPoint topLeft = canvas.Mapper.ViewToPixel(new GeoPoint(minX, minY));
                GeoPoint bottomRight = canvas.Mapper.ViewToPixel(new GeoPoint(maxX, maxY));
                Assert.IsTrue(topLeft.X >= 0 && topLeft.Y >= 0, "The stage's top-left corner is on the canvas.");
                Assert.IsTrue(bottomRight.X <= 900 && bottomRight.Y <= 500, "The stage's bottom-right corner is on the canvas.");
                Assert.IsTrue(topLeft.X > 20 && topLeft.Y > 20 && bottomRight.X < 880 && bottomRight.Y < 480, "The stage fills the canvas with its margin.");
            }
        }

        [TestMethod]
        public void CoordinateInput_IsReadInTheFrameTheScaleShows()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                // Without a plan the scale is the drawing turned +Y down.
                LineShape line = new LineShape { Start = new GeoPoint(0, 10), End = new GeoPoint(20, 10) };
                canvas.AddShapeFromCoordinateInput(line);
                Assert.AreEqual(0.0, line.Start.X, 1e-9);
                Assert.AreEqual(-10.0, line.Start.Y, 1e-9);
                Assert.AreEqual(-10.0, line.End.Y, 1e-9);
                Assert.IsTrue(canvas.Mapper.MachineToPixel(line.Start).Y > canvas.Mapper.ViewToPixel(new GeoPoint(0, 0)).Y,
                    "Ten millimetres up the scale lie below the X axis on the screen.");

                // An arc from 0 to 90 runs from +X towards +Y, which is down the screen.
                ArcShape arc = new ArcShape { Center = new GeoPoint(0, 0), Radius = 10, StartAngle = 0, EndAngle = 90 };
                canvas.AddShapeFromCoordinateInput(arc);
                Assert.AreEqual(270.0, arc.StartAngle, 1e-9);
                Assert.AreEqual(360.0, arc.EndAngle, 1e-9);
                // The mirror swaps the ends: the stored arc starts where the typed one ends.
                AssertScalePoint(canvas, GeometryAdvisor.PointOnArc(arc, arc.StartAngle), 0, 10);
                AssertScalePoint(canvas, GeometryAdvisor.PointOnArc(arc, arc.EndAngle), 10, 0);

                // With a plan the scale reads machine coordinates, and so does the input.
                MotionPlan plan = CentredPlan();
                canvas.SetPlanOverlay(new PathOverlay { Plan = plan });
                LineShape typed = new LineShape { Start = new GeoPoint(5, 5), End = new GeoPoint(25, 5) };
                canvas.AddShapeFromCoordinateInput(typed);
                GeoPoint start = plan.Transform.TransformPoint(typed.Start);
                Assert.AreEqual(5.0, start.X, 1e-9);
                Assert.AreEqual(5.0, start.Y, 1e-9);
                GeoPoint end = plan.Transform.TransformPoint(typed.End);
                Assert.AreEqual(25.0, end.X, 1e-9);
                Assert.AreEqual(5.0, end.Y, 1e-9);
            }
        }

        [TestMethod]
        public void GridSnap_LandsOnTheGridTheScaleDraws()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.SnapToGrid = true;
                canvas.GridStepMm = 5;
                // A frame whose origin is off the drawing's own grid lines.
                canvas.Mapper.Config.Model = new Affine2D(1, 0, 0, -1, 0.3, 0.7);
                canvas.Tool = ToolMode.Line;

                canvas.PressLeft(123, 77);
                canvas.PressMove(211, 133);
                canvas.ReleaseLeft(211, 133);

                LineShape drawn = canvas.Shapes.OfType<LineShape>().Last();
                foreach (GeoPoint end in new[] { drawn.Start, drawn.End })
                {
                    GeoPoint read = canvas.Mapper.DrawingToView(end);
                    Assert.AreEqual(0.0, read.X % 5, 1e-9);
                    Assert.AreEqual(0.0, read.Y % 5, 1e-9);
                }
            }
        }

        [TestMethod]
        public void SnapNotice_QuotesTheScaleFrame()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                // A circle's centre line is reachable without being near the circle itself.
                canvas.SetShapes(new GeoShape[] { new CircleShape { Center = new GeoPoint(100, 50), Radius = 20 } });
                canvas.Tool = ToolMode.Line;

                GeoPoint cursor = canvas.Mapper.MachineToPixel(new GeoPoint(95, 50.5));
                canvas.PressMove((int)Math.Round(cursor.X), (int)Math.Round(cursor.Y));

                Assert.Contains("Y=-50.00", canvas.Notice);
            }
        }

        [TestMethod]
        public void DrawingTurnedOnTheStage_IsShownTurned_AndTheStageStaysSquare()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 600;
                canvas.Height = 600;
                PathPlanningOptions options = new PathPlanningOptions
                {
                    Mapping = new WorkspaceMappingOptions
                    {
                        Mode = WorkspaceMappingMode.AnchorToMachineOrigin,
                        InvertY = true,
                        RotationDeg = 90
                    }
                };
                List<GeoShape> shapes = new List<GeoShape>
                {
                    new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(40, 0) }
                };
                MotionPlan plan = PathPlanningPipeline.CreateDefault().Plan(shapes, StageBounds.DefaultSoftLimits, options);
                canvas.SetPlanOverlay(new PathOverlay { Plan = plan });
                canvas.FitToView();

                // A quarter turn turns the drawing counter-clockwise on the screen: its +X goes up.
                GeoPoint origin = canvas.Mapper.MachineToPixel(new GeoPoint(0, 0));
                GeoPoint end = canvas.Mapper.MachineToPixel(new GeoPoint(40, 0));
                Assert.AreEqual(origin.X, end.X, 1e-9);
                Assert.IsTrue(end.Y < origin.Y);
                Assert.AreEqual(40 * canvas.Mapper.PixelsPerDrawingMm, origin.Y - end.Y, 1e-6);

                // while the stage keeps its axes.
                StageBounds soft = plan.ActiveBounds;
                GeoPoint topLeft = canvas.Mapper.ViewToPixel(new GeoPoint(soft.XMinMm, soft.YMinMm));
                GeoPoint topRight = canvas.Mapper.ViewToPixel(new GeoPoint(soft.XMaxMm, soft.YMinMm));
                GeoPoint bottomRight = canvas.Mapper.ViewToPixel(new GeoPoint(soft.XMaxMm, soft.YMaxMm));
                Assert.AreEqual(topLeft.Y, topRight.Y, 1e-9);
                Assert.AreEqual(topRight.X, bottomRight.X, 1e-9);
            }
        }

        private static void AssertScalePoint(CanvasPanel canvas, GeoPoint drawing, double x, double y)
        {
            GeoPoint read = canvas.Mapper.DrawingToView(drawing);
            Assert.AreEqual(x, read.X, 1e-9);
            Assert.AreEqual(y, read.Y, 1e-9);
        }

        private static MotionPlan CentredPlan()
        {
            PathPlanningOptions options = new PathPlanningOptions
            {
                Mapping = new WorkspaceMappingOptions { Mode = WorkspaceMappingMode.FitPreserveScale, InvertY = true }
            };
            List<GeoShape> shapes = new List<GeoShape>
            {
                new RectangleShape { Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(100, 50) }
            };
            return PathPlanningPipeline.CreateDefault().Plan(shapes, StageBounds.DefaultSoftLimits, options);
        }
    }
}
