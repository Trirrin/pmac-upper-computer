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
    }
}
