using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class CanvasDrawingTests
    {
        [TestMethod]
        public void InteractiveDraw_LineCircleAndPolyline_CreatesExpectedShapes()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.Mapper = new CoordinateMapper(new MapConfig());

                canvas.Tool = ToolMode.Line;
                canvas.PressLeft(10, 10);
                canvas.ReleaseLeft(110, 10);

                canvas.Tool = ToolMode.Circle;
                canvas.PressLeft(200, 150);
                canvas.ReleaseLeft(250, 150);

                canvas.Tool = ToolMode.Polyline;
                canvas.PressLeft(20, 200);
                canvas.PressLeft(60, 200);
                canvas.PressLeft(60, 240);
                canvas.PressRight(60, 240);

                Assert.AreEqual(1, canvas.Shapes.Count(s => s.Type == ShapeType.Line));
                Assert.AreEqual(1, canvas.Shapes.Count(s => s.Type == ShapeType.Circle));
                Assert.AreEqual(1, canvas.Shapes.Count(s => s.Type == ShapeType.Polyline));
                Assert.HasCount(3, canvas.Shapes);
            }
        }

        [TestMethod]
        public void ThreePointArc_ComputesRadiusAndSweep()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.Mapper = new CoordinateMapper(new MapConfig());
                canvas.Tool = ToolMode.Arc;

                canvas.PressLeft(10, 10);
                canvas.PressLeft(110, 10);
                canvas.PressLeft(60, 60);

                ArcShape arc = canvas.Shapes.Count > 0 ? canvas.Shapes[0] as ArcShape : null;
                Assert.IsNotNull(arc, "Expected three clicks in Arc mode to create an ArcShape.");
                double sweep = arc.EndAngle - arc.StartAngle;
                Assert.AreEqual(5.0, arc.Radius, 0.2);
                Assert.AreEqual(180.0, sweep, 1.0);
            }
        }

        [TestMethod]
        public void RectangleDraw_CreatesExpectedDimensions()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.Mapper = new CoordinateMapper(new MapConfig());
                canvas.Tool = ToolMode.Rectangle;

                canvas.PressLeft(100, 100);
                canvas.ReleaseLeft(300, 250);

                RectangleShape rect = canvas.Shapes.Count > 0 ? canvas.Shapes[0] as RectangleShape : null;
                Assert.IsNotNull(rect, "Expected drag in Rectangle mode to create a RectangleShape.");
                Assert.AreEqual(20.0, rect.Width, 0.01);
                Assert.AreEqual(15.0, rect.Height, 0.01);
            }
        }

        [TestMethod]
        public void AddShapeCommand_AllFiveShapeTypes_AssignsExpectedIdPrefixes()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.Mapper = new CoordinateMapper(new MapConfig());

                LineShape line = new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(50, 0) };
                RectangleShape rect = new RectangleShape { Corner1 = new GeoPoint(0, 10), Corner2 = new GeoPoint(60, 40) };
                CircleShape circle = new CircleShape { Center = new GeoPoint(30, 70), Radius = 8 };
                ArcShape arc = new ArcShape { Center = new GeoPoint(80, 70), Radius = 10, StartAngle = 0, EndAngle = 90 };
                PolylineShape polyline = new PolylineShape();
                polyline.Points.Add(new GeoPoint(0, 100));
                polyline.Points.Add(new GeoPoint(40, 120));
                polyline.Points.Add(new GeoPoint(80, 100));

                canvas.AddShapeCommand(line);
                canvas.AddShapeCommand(rect);
                canvas.AddShapeCommand(circle);
                canvas.AddShapeCommand(arc);
                canvas.AddShapeCommand(polyline);

                Assert.HasCount(5, canvas.Shapes);
                Assert.IsNotNull(line.Id);
                Assert.StartsWith("L", line.Id);
                Assert.StartsWith("R", rect.Id);
                Assert.StartsWith("C", circle.Id);
                Assert.StartsWith("A", arc.Id);
                Assert.StartsWith("P", polyline.Id);
                Assert.AreEqual(60.0, rect.Width, 1e-9);
            }
        }

        [TestMethod]
        public void StarDraw_DragFromCenter_CreatesClosedFivePointStarAndSupportsUndo()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.Mapper = new CoordinateMapper(new MapConfig { OriginX = 200, OriginY = 150, Scale = 10, YFlip = true });
                canvas.SnapToGrid = false;
                canvas.Tool = ToolMode.Star;

                canvas.PressLeft(200, 150);
                canvas.PressMove(200, 50);
                canvas.ReleaseLeft(200, 50);

                PolylineShape star = canvas.Shapes.Count == 1 ? canvas.Shapes[0] as PolylineShape : null;
                Assert.IsNotNull(star, "Expected drag in Star mode to create a PolylineShape.");
                Assert.HasCount(11, star.Points);
                Assert.AreEqual(0.0, star.Points[0].X, 1e-6);
                Assert.AreEqual(10.0, star.Points[0].Y, 1e-6);
                Assert.AreEqual(star.Points[0].X, star.Points[10].X, 1e-9);
                Assert.AreEqual(star.Points[0].Y, star.Points[10].Y, 1e-9);

                GeoPoint center = new GeoPoint(0, 0);
                double expectedInner = 10.0 * ShapeBuilder.RegularPentagramInnerRatio;
                for (int i = 0; i < 10; i++)
                {
                    double expectedR = (i % 2 == 0) ? 10.0 : expectedInner;
                    Assert.AreEqual(expectedR, GeometryAdvisor.Dist(center, star.Points[i]), 1e-6);
                }

                canvas.Undo();
                Assert.IsEmpty(canvas.Shapes);
            }
        }

        [TestMethod]
        public void StarDraw_TooSmallDrag_DoesNotAddShape()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.Mapper = new CoordinateMapper(new MapConfig { OriginX = 200, OriginY = 150, Scale = 10, YFlip = true });
                canvas.Tool = ToolMode.Star;

                canvas.PressLeft(200, 150);
                canvas.ReleaseLeft(201, 150);

                Assert.IsEmpty(canvas.Shapes);
            }
        }

        [TestMethod]
        public void FreehandDraw_ContinuousDrag_PreservesSmoothCurveWithoutGridSnap()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.Mapper = new CoordinateMapper(new MapConfig { OriginX = 0, OriginY = 300, Scale = 10, YFlip = true });
                canvas.SnapToGrid = true;
                canvas.GridStepMm = 5.0;
                canvas.SetShapes(new GeoShape[] { CadTestFixtures.MakeLine(0, 15, 40, 15) });

                canvas.Tool = ToolMode.Freehand;
                canvas.PressLeft(13, 146);
                canvas.PressMove(47, 132);
                canvas.PressMove(83, 158);
                canvas.PressMove(124, 121);
                canvas.ReleaseLeft(162, 144);

                Assert.HasCount(2, canvas.Shapes);
                PolylineShape curve = canvas.Shapes[1] as PolylineShape;
                Assert.IsNotNull(curve);
                Assert.IsGreaterThanOrEqualTo(4, curve.Points.Count);
                Assert.AreEqual(1.3, curve.Points[0].X, 1e-6);
                Assert.AreEqual(15.4, curve.Points[0].Y, 1e-6);
                Assert.AreEqual(16.2, curve.Points[curve.Points.Count - 1].X, 1e-6);
                Assert.AreEqual(15.6, curve.Points[curve.Points.Count - 1].Y, 1e-6);
                Assert.IsTrue(string.IsNullOrEmpty(canvas.Notice));
            }
        }

        [TestMethod]
        public void FreehandDraw_ClosedLoopIsCommittedAndSingleClickIsIgnored()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.Mapper = new CoordinateMapper(new MapConfig { OriginX = 0, OriginY = 300, Scale = 10, YFlip = true });
                canvas.Tool = ToolMode.Freehand;

                canvas.PressLeft(100, 100);
                canvas.ReleaseLeft(100, 100);
                Assert.IsEmpty(canvas.Shapes);

                canvas.PressLeft(100, 100);
                canvas.PressMove(150, 100);
                canvas.PressMove(150, 150);
                canvas.PressMove(100, 150);
                canvas.ReleaseLeft(100, 100);

                Assert.HasCount(1, canvas.Shapes);
                PolylineShape loop = canvas.Shapes[0] as PolylineShape;
                Assert.IsNotNull(loop);
                Assert.IsGreaterThanOrEqualTo(4, loop.Points.Count);
                Assert.AreEqual(loop.Points[0].X, loop.Points[loop.Points.Count - 1].X, 1e-6);
                Assert.AreEqual(loop.Points[0].Y, loop.Points[loop.Points.Count - 1].Y, 1e-6);
            }
        }

        [TestMethod]
        public void CancelCurrent_AbortsInProgressStarAndFreehand()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.Mapper = new CoordinateMapper(new MapConfig());

                canvas.Tool = ToolMode.Star;
                canvas.PressLeft(150, 150);
                canvas.PressMove(150, 80);
                canvas.CancelCurrent();
                canvas.ReleaseLeft(150, 80);

                canvas.Tool = ToolMode.Freehand;
                canvas.PressLeft(20, 20);
                canvas.PressMove(80, 60);
                canvas.CancelCurrent();
                canvas.ReleaseLeft(120, 90);

                Assert.IsEmpty(canvas.Shapes);
            }
        }
    }
}
