using System;
using System.Collections.Generic;
using System.Drawing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class ShapeBuilderTests
    {
        [TestMethod]
        public void BuildStarPoints_FivePointStar_AlternatesOuterAndInnerRadiiAndClosesLoop()
        {
            GeoPoint center = new GeoPoint(10, 20);
            double outerR = 30.0;
            double innerR = outerR * ShapeBuilder.RegularPentagramInnerRatio;

            List<GeoPoint> pts = ShapeBuilder.BuildStarPoints(center, outerR, innerR, 5, Math.PI / 2.0);

            Assert.IsNotNull(pts);
            Assert.HasCount(11, pts);
            Assert.AreEqual(center.X, pts[0].X, 1e-6);
            Assert.AreEqual(center.Y + outerR, pts[0].Y, 1e-6);
            Assert.AreEqual(pts[0].X, pts[10].X, 1e-9);
            Assert.AreEqual(pts[0].Y, pts[10].Y, 1e-9);

            for (int i = 0; i < 10; i++)
            {
                double expectedR = (i % 2 == 0) ? outerR : innerR;
                double actualR = GeometryAdvisor.Dist(center, pts[i]);
                Assert.AreEqual(expectedR, actualR, 1e-6);
            }
        }

        [TestMethod]
        public void BuildStarPoints_InvalidParameters_ReturnsNull()
        {
            GeoPoint center = new GeoPoint(0, 0);

            Assert.IsNull(ShapeBuilder.BuildStarPoints(null, 20, 8, 5, 0));
            Assert.IsNull(ShapeBuilder.BuildStarPoints(center, 0, 8, 5, 0));
            Assert.IsNull(ShapeBuilder.BuildStarPoints(center, 20, 0, 5, 0));
            Assert.IsNull(ShapeBuilder.BuildStarPoints(center, 20, 20, 5, 0));
            Assert.IsNull(ShapeBuilder.BuildStarPoints(center, 20, 25, 5, 0));
            Assert.IsNull(ShapeBuilder.BuildStarPoints(center, 20, 8, 2, 0));
        }

        [TestMethod]
        public void SimplifyPolyline_RemovesCollinearNoiseWhilePreservingCorners()
        {
            List<GeoPoint> raw = new List<GeoPoint>
            {
                new GeoPoint(0, 0),
                new GeoPoint(5, 0.05),
                new GeoPoint(10, -0.05),
                new GeoPoint(20, 0),
                new GeoPoint(20, 15),
                new GeoPoint(20.04, 25),
                new GeoPoint(20, 40)
            };

            List<GeoPoint> simplified = ShapeBuilder.SimplifyPolyline(raw, 0.2);

            Assert.HasCount(3, simplified);
            Assert.AreEqual(0.0, simplified[0].X, 1e-9);
            Assert.AreEqual(0.0, simplified[0].Y, 1e-9);
            Assert.AreEqual(20.0, simplified[1].X, 1e-9);
            Assert.AreEqual(0.0, simplified[1].Y, 1e-9);
            Assert.AreEqual(20.0, simplified[2].X, 1e-9);
            Assert.AreEqual(40.0, simplified[2].Y, 1e-9);
        }

        [TestMethod]
        public void SimplifyPolyline_ClosedLoop_PreservesLoopGeometry()
        {
            List<GeoPoint> loop = new List<GeoPoint>
            {
                new GeoPoint(0, 0),
                new GeoPoint(10, 0),
                new GeoPoint(10, 10),
                new GeoPoint(0, 10),
                new GeoPoint(0, 0)
            };

            List<GeoPoint> simplified = ShapeBuilder.SimplifyPolyline(loop, 0.2);

            Assert.HasCount(5, simplified);
            Assert.AreEqual(0.0, simplified[0].X, 1e-9);
            Assert.AreEqual(0.0, simplified[0].Y, 1e-9);
            Assert.AreEqual(0.0, simplified[4].X, 1e-9);
            Assert.AreEqual(0.0, simplified[4].Y, 1e-9);
        }

        [TestMethod]
        public void StarAndFreehandPolylines_RoundTripThroughUcgDxfAndDwg()
        {
            PolylineShape star = ShapeBuilder.CreateStar(
                new GeoPoint(30, 30), 20, 8, 5, Math.PI / 2.0, "手工", Color.FromArgb(30, 30, 30));
            PolylineShape curve = new PolylineShape
            {
                Id = "P2",
                Layer = "手工",
                Color = Color.FromArgb(30, 30, 30)
            };
            curve.Points.Add(new GeoPoint(60, 10));
            curve.Points.Add(new GeoPoint(72, 24));
            curve.Points.Add(new GeoPoint(85, 18));
            curve.Points.Add(new GeoPoint(95, 35));

            List<GeoShape> shapes = new List<GeoShape> { star, curve };
            double origL, origB, origR, origT;
            Assert.IsTrue(DxfWriter.Bounds(shapes, out origL, out origB, out origR, out origT));

            using (TempDirectory temp = new TempDirectory())
            {
                string ucgPath = temp.GetPath("stage2.ucg");
                string dxfPath = temp.GetPath("stage2.dxf");
                string dwgPath = temp.GetPath("stage2.dwg");

                ShapeFile.Save(ucgPath, shapes);
                DxfWriter.Save(dxfPath, shapes);
                DwgWriterEx.Save(dwgPath, shapes);

                foreach (List<GeoShape> loaded in new[]
                {
                    ShapeFile.Load(ucgPath),
                    CadFileParser.Parse(dxfPath),
                    CadFileParser.Parse(dwgPath)
                })
                {
                    Assert.HasCount(2, loaded);
                    PolylineShape loadedStar = loaded[0] as PolylineShape;
                    PolylineShape loadedCurve = loaded[1] as PolylineShape;
                    Assert.IsNotNull(loadedStar);
                    Assert.IsNotNull(loadedCurve);
                    Assert.HasCount(11, loadedStar.Points);
                    Assert.AreEqual(loadedStar.Points[0].X, loadedStar.Points[10].X, 1e-6);
                    Assert.AreEqual(loadedStar.Points[0].Y, loadedStar.Points[10].Y, 1e-6);
                    Assert.HasCount(4, loadedCurve.Points);

                    double l, b, r, t;
                    Assert.IsTrue(DxfWriter.Bounds(loaded, out l, out b, out r, out t));
                    Assert.AreEqual(origL, l, 1e-4);
                    Assert.AreEqual(origB, b, 1e-4);
                    Assert.AreEqual(origR, r, 1e-4);
                    Assert.AreEqual(origT, t, 1e-4);
                }
            }
        }
    }
}
