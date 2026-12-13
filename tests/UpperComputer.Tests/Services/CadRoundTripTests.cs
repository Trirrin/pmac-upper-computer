using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class CadRoundTripTests
    {
        [TestMethod]
        public void DxfRoundTrip_PreservesShapeCountAndBounds()
        {
            List<GeoShape> src = BuildFiveShapeSet();

            using (TempDirectory temp = new TempDirectory())
            {
                string path = temp.GetPath("roundtrip.dxf");
                DxfWriter.Save(path, src);
                List<GeoShape> back = new DxfParser().ParseFile(path);

                double l1, b1, r1, t1, l2, b2, r2, t2;
                DxfWriter.Bounds(src, out l1, out b1, out r1, out t1);
                DxfWriter.Bounds(back, out l2, out b2, out r2, out t2);
                double error = Math.Max(
                    Math.Max(Math.Abs(l1 - l2), Math.Abs(r1 - r2)),
                    Math.Max(Math.Abs(b1 - b2), Math.Abs(t1 - t2)));

                Assert.HasCount(src.Count, back);
                Assert.IsLessThan(0.01, error, string.Format("Bounds error was {0:F4} mm.", error));
            }
        }

        [TestMethod]
        public void DwgRoundTrip_WritesAc1032AndPreservesShapeCountAndBounds()
        {
            List<GeoShape> src = BuildFiveShapeSet();

            using (TempDirectory temp = new TempDirectory())
            {
                string path = temp.GetPath("roundtrip.dwg");
                DwgWriterEx.Save(path, src);

                byte[] header = new byte[6];
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                {
                    int read = fs.Read(header, 0, 6);
                    Assert.AreEqual(6, read);
                }
                string magic = Encoding.ASCII.GetString(header);

                DwgParser parser = new DwgParser();
                List<GeoShape> back = parser.ParseFile(path);

                double l1, b1, r1, t1, l2, b2, r2, t2;
                DxfWriter.Bounds(src, out l1, out b1, out r1, out t1);
                DxfWriter.Bounds(back, out l2, out b2, out r2, out t2);
                double error = Math.Max(
                    Math.Max(Math.Abs(l1 - l2), Math.Abs(r1 - r2)),
                    Math.Max(Math.Abs(b1 - b2), Math.Abs(t1 - t2)));

                Assert.AreEqual("AC1032", magic);
                Assert.AreEqual("AC1032", parser.Version);
                Assert.HasCount(src.Count, back);
                Assert.IsLessThan(0.02, error, string.Format("Bounds error was {0:F4} mm.", error));
            }
        }

        [TestMethod]
        public void DxfBlockExport_RestoresBlocksSectionInsertsAndTransformedGeometry()
        {
            using (TempDirectory temp = new TempDirectory())
            {
                string srcPath = temp.WriteAscii("block_src.dxf", CadTestFixtures.BuildBlockDxf());
                List<GeoShape> src = new DxfParser().ParseFile(srcPath);

                string outPath = temp.GetPath("block_out.dxf");
                DxfWriter.Save(outPath, src);
                string text = File.ReadAllText(outPath);
                string nl = text.Contains("\r\n") ? "\r\n" : "\n";

                int inserts = CadTestFixtures.CountToken(text, nl + "INSERT" + nl);
                bool hasBlock = CadTestFixtures.CountToken(text, nl + "BLOCK" + nl) > 0;
                bool hasBlockSection = CadTestFixtures.CountToken(text, nl + "BLOCKS" + nl) > 0;

                DxfParser reader = new DxfParser();
                List<GeoShape> back = reader.ParseFile(outPath);
                CircleShape scaledCircle = back.OfType<CircleShape>()
                    .FirstOrDefault(c => Math.Abs(c.Center.X - 180) < 0.01);

                Assert.IsTrue(hasBlock, "Expected BLOCK definition in exported DXF.");
                Assert.IsTrue(hasBlockSection, "Expected BLOCKS section in exported DXF.");
                Assert.AreEqual(2, inserts);
                Assert.HasCount(src.Count, back);
                Assert.IsNotNull(scaledCircle);
                Assert.AreEqual(16.0, scaledCircle.Radius, 0.01);
            }
        }

        [TestMethod]
        public void DwgBlockExport_RestoresInsertAndArcAngles()
        {
            BlockRef reference = new BlockRef
            {
                Name = "PART",
                Tx = 100,
                Ty = 50,
                Sx = 2,
                Sy = 2,
                Rot = 90,
                Count = 2
            };
            List<GeoShape> src = new List<GeoShape>
            {
                new LineShape
                {
                    Id = "L1",
                    Layer = "0",
                    Color = Color.Red,
                    Block = reference,
                    Start = new GeoPoint(100, 50),
                    End = new GeoPoint(100, 70)
                },
                new ArcShape
                {
                    Id = "A1",
                    Layer = "0",
                    Color = Color.Green,
                    Block = reference,
                    Center = new GeoPoint(80, 60),
                    Radius = 10,
                    StartAngle = 90,
                    EndAngle = 180
                }
            };

            using (TempDirectory temp = new TempDirectory())
            {
                string path = temp.GetPath("block_rt.dwg");
                DwgWriterEx.Save(path, src);

                DwgParser parser = new DwgParser();
                List<GeoShape> back = parser.ParseFile(path);

                LineShape line = back.OfType<LineShape>().FirstOrDefault();
                ArcShape arc = back.OfType<ArcShape>().FirstOrDefault();

                Assert.HasCount(2, back);
                Assert.IsGreaterThanOrEqualTo(1, parser.BlockCount);
                Assert.AreEqual(1, parser.InsertCount);
                Assert.IsNotNull(line);
                Assert.AreEqual(100.0, line.Start.X, 0.01);
                Assert.AreEqual(50.0, line.Start.Y, 0.01);
                Assert.AreEqual(100.0, line.End.X, 0.01);
                Assert.AreEqual(70.0, line.End.Y, 0.01);

                Assert.IsNotNull(arc);
                Assert.AreEqual(80.0, arc.Center.X, 0.01);
                Assert.AreEqual(60.0, arc.Center.Y, 0.01);
                Assert.AreEqual(10.0, arc.Radius, 0.01);
                Assert.AreEqual(90.0, arc.StartAngle, 0.01);
                Assert.AreEqual(180.0, arc.EndAngle, 0.01);
            }
        }

        private static List<GeoShape> BuildFiveShapeSet()
        {
            PolylineShape polyline = new PolylineShape { Id = "P5", Layer = "0" };
            polyline.Points.Add(new GeoPoint(0, 120));
            polyline.Points.Add(new GeoPoint(40, 150));
            polyline.Points.Add(new GeoPoint(90, 110));

            return new List<GeoShape>
            {
                new LineShape { Id = "L1", Layer = "0", Start = new GeoPoint(0, 0), End = new GeoPoint(100, 50) },
                new CircleShape { Id = "C2", Layer = "0", Center = new GeoPoint(30, 30), Radius = 12 },
                new ArcShape
                {
                    Id = "A3",
                    Layer = "0",
                    Center = new GeoPoint(60, 20),
                    Radius = 15,
                    StartAngle = 30,
                    EndAngle = 200
                },
                new RectangleShape { Id = "R4", Layer = "0", Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(160, 100) },
                polyline
            };
        }
    }
}
