using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class DxfParserTests
    {
        [TestMethod]
        public void ParseFile_SampleDxf_ReturnsAtLeastFiveShapes()
        {
            using (TempDirectory temp = new TempDirectory())
            {
                string path = CadTestFixtures.WriteSampleDxf(temp);
                ICadParser parser = new DxfParser();

                List<GeoShape> shapes = parser.ParseFile(path);

                Assert.IsGreaterThanOrEqualTo(5, shapes.Count);
            }
        }

        [TestMethod]
        public void ParseFile_SampleDxf_RecognizesLinesCirclesArcsAndPolylines()
        {
            using (TempDirectory temp = new TempDirectory())
            {
                string path = CadTestFixtures.WriteSampleDxf(temp);
                DxfParser parser = new DxfParser();

                List<GeoShape> shapes = parser.ParseFile(path);

                int lines = shapes.Count(s => s.Type == ShapeType.Line);
                int circles = shapes.Count(s => s.Type == ShapeType.Circle);
                int arcs = shapes.Count(s => s.Type == ShapeType.Arc);
                int polylines = shapes.Count(s => s.Type == ShapeType.Polyline);
                CircleShape circle = shapes.OfType<CircleShape>()
                    .FirstOrDefault(x => Math.Abs(x.Radius - 20) < 0.01);
                ArcShape arc90 = shapes.OfType<ArcShape>().FirstOrDefault(x =>
                    Math.Abs((x.EndAngle - x.StartAngle) - 90) < 0.5
                    && Math.Abs(x.Center.X - 60) < 0.01
                    && Math.Abs(x.Center.Y - 40) < 0.01);

                Assert.IsGreaterThanOrEqualTo(1, lines);
                Assert.IsGreaterThanOrEqualTo(1, circles);
                Assert.IsGreaterThanOrEqualTo(1, arcs);
                Assert.IsGreaterThanOrEqualTo(1, polylines);
                Assert.IsNotNull(circle, "Expected circle with radius 20.");
                Assert.IsNotNull(arc90, "Expected 90-degree arc centered at (60, 40).");
            }
        }

        [TestMethod]
        public void ParseFile_BlockInsert_ExpandsTransformsAndInheritsLayerColor()
        {
            using (TempDirectory temp = new TempDirectory())
            {
                string path = temp.WriteAscii("block.dxf", CadTestFixtures.BuildBlockDxf());
                DxfParser parser = new DxfParser();

                List<GeoShape> shapes = parser.ParseFile(path);

                CircleShape rotated = shapes.OfType<CircleShape>()
                    .FirstOrDefault(c => Math.Abs(c.Center.X - 180) < 0.01);
                bool hasLayerColor = shapes.OfType<LineShape>()
                    .Any(l => l.Color.R > 150 && l.Color.G < 100);

                Assert.HasCount(5, shapes);
                Assert.AreEqual(1, parser.BlockCount);
                Assert.IsNotNull(rotated, "Expected rotated and scaled circle at X=180.");
                Assert.AreEqual(16.0, rotated.Radius, 0.01);
                Assert.AreEqual(90.0, rotated.Center.Y, 0.01);
                Assert.IsTrue(hasLayerColor, "Expected line to inherit ByLayer RED color.");
            }
        }

        [TestMethod]
        public void ParseFile_SplineAndEllipse_SamplesEndpointsAndBounds()
        {
            using (TempDirectory temp = new TempDirectory())
            {
                string content = string.Join("\r\n", new string[]
                {
                    "0", "SECTION", "2", "HEADER", "9", "$INSUNITS", "70", "4", "0", "ENDSEC",
                    "0", "SECTION", "2", "ENTITIES",
                    "0", "SPLINE", "8", "S", "70", "0", "71", "3",
                    "40", "0.0", "40", "0.0", "40", "0.0", "40", "0.0",
                    "40", "1.0", "40", "1.0", "40", "1.0", "40", "1.0",
                    "10", "0.0", "20", "0.0", "10", "30.0", "20", "60.0",
                    "10", "70.0", "20", "-10.0", "10", "100.0", "20", "30.0",
                    "0", "ELLIPSE", "8", "E", "10", "0.0", "20", "-120.0",
                    "11", "50.0", "21", "0.0", "40", "0.5", "41", "0.0", "42", "6.283185307179586",
                    "0", "ENDSEC", "0", "EOF"
                });
                string path = temp.WriteAscii("spline.dxf", content);

                List<GeoShape> shapes = new DxfParser().ParseFile(path);

                PolylineShape spline = shapes.OfType<PolylineShape>().FirstOrDefault(s => s.Layer == "S");
                PolylineShape ellipse = shapes.OfType<PolylineShape>().FirstOrDefault(s => s.Layer == "E");

                Assert.IsNotNull(spline);
                Assert.IsGreaterThanOrEqualTo(32, spline.Points.Count);
                Assert.AreEqual(0.0, spline.Points[0].X, 0.01);
                Assert.AreEqual(0.0, spline.Points[0].Y, 0.01);
                Assert.AreEqual(100.0, spline.Points[spline.Points.Count - 1].X, 0.01);
                Assert.AreEqual(30.0, spline.Points[spline.Points.Count - 1].Y, 0.01);

                Assert.IsNotNull(ellipse);
                double left, bottom, right, top;
                DxfWriter.Bounds(new List<GeoShape> { ellipse }, out left, out bottom, out right, out top);
                Assert.AreEqual(-50.0, left, 0.05);
                Assert.AreEqual(50.0, right, 0.05);
                Assert.AreEqual(-145.0, bottom, 0.05);
                Assert.AreEqual(-95.0, top, 0.05);
            }
        }
    }
}
