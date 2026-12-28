using System;
using System.Drawing;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class CanvasSnapTests
    {
        [TestMethod]
        public void EndpointSnap_WithGridEnabled_PrioritizesVertexAndCentersMarker()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.SnapToGrid = true;
                canvas.GridStepMm = 1.0;

                PolylineShape nearby = new PolylineShape { Id = "P20", Layer = "0" };
                nearby.Points.Add(new GeoPoint(2696.0807, 2366.9026));
                nearby.Points.Add(new GeoPoint(2705.0807, 2366.9026));

                GeoPoint corner = new GeoPoint(2705.1091, 2366.9026);
                PolylineShape target = new PolylineShape { Id = "P21", Layer = "0" };
                target.Points.Add(new GeoPoint(2696.1091, 2366.9026));
                target.Points.Add(corner);
                target.Points.Add(new GeoPoint(2705.1091, 2347.4026));

                canvas.SetShapes(new GeoShape[] { nearby, target });
                // SetView takes the frame the scale reads; the corner is stored in the drawing's, +Y up.
                GeoPoint cornerView = canvas.Mapper.DrawingToView(corner);
                canvas.SetView(cornerView.X, cornerView.Y, 84.5);
                canvas.Tool = ToolMode.Line;

                GeoPoint cornerPx = canvas.Mapper.MachineToPixel(corner);
                int hx = (int)Math.Round(cornerPx.X);
                int hy = (int)Math.Round(cornerPx.Y);
                canvas.PressMove(hx, hy);
                Assert.Contains("端点", canvas.Notice);

                double sumX = 0;
                double sumY = 0;
                int markerPixels = 0;
                using (Bitmap bmp = new Bitmap(400, 300))
                {
                    canvas.DrawToBitmap(bmp, new Rectangle(0, 0, 400, 300));
                    for (int y = 0; y < 300; y++)
                    {
                        for (int x = 0; x < 400; x++)
                        {
                            Color p = bmp.GetPixel(x, y);
                            if (p.R > 200 && p.G < 120 && p.B < 80)
                            {
                                sumX += x;
                                sumY += y;
                                markerPixels++;
                            }
                        }
                    }
                }
                Assert.IsGreaterThanOrEqualTo(16, markerPixels);
                double markerDx = (sumX / markerPixels) - cornerPx.X;
                double markerDy = (sumY / markerPixels) - cornerPx.Y;
                Assert.IsLessThanOrEqualTo(1.0, Math.Abs(markerDx));
                Assert.IsLessThanOrEqualTo(1.0, Math.Abs(markerDy));

                canvas.PressLeft(hx, hy);
                canvas.PressMove(hx + 80, hy + 40);
                canvas.ReleaseLeft(hx + 80, hy + 40);
                LineShape drawn = canvas.Shapes.OfType<LineShape>().LastOrDefault();
                Assert.IsNotNull(drawn);
                Assert.AreEqual(corner.X, drawn.Start.X, 1e-4);
                Assert.AreEqual(corner.Y, drawn.Start.Y, 1e-4);
            }

            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 500;
                canvas.Height = 400;
                canvas.Mapper = new CoordinateMapper(new MapConfig { OriginX = 50, OriginY = 350, Scale = 10, YFlip = true });
                canvas.SnapToGrid = true;
                canvas.GridStepMm = 1.0;
                canvas.Tool = ToolMode.Rectangle;

                GeoPoint c1Px = canvas.Mapper.MachineToPixel(new GeoPoint(10, 10));
                GeoPoint c2Px = canvas.Mapper.MachineToPixel(new GeoPoint(30, 25));
                canvas.PressLeft((int)Math.Round(c1Px.X), (int)Math.Round(c1Px.Y));
                canvas.ReleaseLeft((int)Math.Round(c2Px.X), (int)Math.Round(c2Px.Y));

                canvas.Tool = ToolMode.Line;
                int nearX = (int)Math.Round(c2Px.X);
                int nearY = (int)Math.Round(c2Px.Y) - 6;
                canvas.PressMove(nearX, nearY);
                canvas.PressLeft(nearX, nearY);
                canvas.PressMove(nearX + 60, nearY);
                canvas.ReleaseLeft(nearX + 60, nearY);

                LineShape drawn = canvas.Shapes.OfType<LineShape>().LastOrDefault();
                Assert.IsNotNull(drawn);
                Assert.AreEqual(30.0, drawn.Start.X, 1e-4);
                Assert.AreEqual(25.0, drawn.Start.Y, 1e-4);
            }
        }

        [TestMethod]
        public void EndpointSnap_FreshClickAndPolylineClose_SnapsAndClearsNotice()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.SnapToGrid = true;
                canvas.GridStepMm = 1.0;
                GeoPoint tip = new GeoPoint(12.35, 18.65);
                canvas.SetShapes(new GeoShape[] { CadTestFixtures.MakeLine(0, 0, tip.X, tip.Y) });
                GeoPoint tipView = canvas.Mapper.DrawingToView(tip);
                canvas.SetView(tipView.X, tipView.Y, 25.0);
                canvas.Tool = ToolMode.Line;

                GeoPoint tipPx = canvas.Mapper.MachineToPixel(tip);
                int tx = (int)Math.Round(tipPx.X);
                int ty = (int)Math.Round(tipPx.Y);
                canvas.PressLeft(tx, ty);
                canvas.ReleaseLeft(tx + 50, ty);

                LineShape drawn = canvas.Shapes.OfType<LineShape>().LastOrDefault();
                Assert.IsNotNull(drawn);
                Assert.AreEqual(tip.X, drawn.Start.X, 1e-4);
                Assert.AreEqual(tip.Y, drawn.Start.Y, 1e-4);
            }

            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.SnapToGrid = false;
                GeoPoint areaCentre = canvas.Mapper.DrawingToView(new GeoPoint(15, 15));
                canvas.SetView(areaCentre.X, areaCentre.Y, 25.0);
                canvas.Tool = ToolMode.Polyline;

                GeoPoint p0Px = canvas.Mapper.MachineToPixel(new GeoPoint(10.3, 10.4));
                GeoPoint p1Px = canvas.Mapper.MachineToPixel(new GeoPoint(20.3, 10.4));
                GeoPoint p2Px = canvas.Mapper.MachineToPixel(new GeoPoint(20.3, 18.4));
                canvas.PressLeft((int)Math.Round(p0Px.X), (int)Math.Round(p0Px.Y));
                canvas.PressLeft((int)Math.Round(p1Px.X), (int)Math.Round(p1Px.Y));
                canvas.PressLeft((int)Math.Round(p2Px.X), (int)Math.Round(p2Px.Y));

                int closeX = (int)Math.Round(p0Px.X) + 4;
                int closeY = (int)Math.Round(p0Px.Y) - 3;
                canvas.PressMove(closeX, closeY);
                canvas.PressLeft(closeX, closeY);
                canvas.PressRight(closeX, closeY);

                Assert.IsTrue(string.IsNullOrEmpty(canvas.Notice), "Finishing polyline should clear snap notice.");
                PolylineShape polyline = canvas.Shapes.OfType<PolylineShape>().LastOrDefault();
                Assert.IsNotNull(polyline);
                Assert.HasCount(4, polyline.Points);
                Assert.AreEqual(polyline.Points[0].X, polyline.Points[3].X, 1e-4);
                Assert.AreEqual(polyline.Points[0].Y, polyline.Points[3].Y, 1e-4);
            }
        }
    }
}
