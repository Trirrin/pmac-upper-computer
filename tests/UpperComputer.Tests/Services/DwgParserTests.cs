using System.Collections.Generic;
using System.Linq;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.Tables;
using ACadSharp.Types.Units;
using CSMath;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class DwgParserTests
    {
        [TestMethod]
        public void ParseDocument_MechanicalDrawingLayers_FiltersAnnotationsAndKeepsStandaloneThin()
        {
            CadDocument doc = new CadDocument();
            Layer thin = new Layer("细实线");
            Layer thick = new Layer("粗实线");
            Layer axis = new Layer("中心线");
            doc.Entities.Add(new Line { Layer = thin });
            doc.Entities.Add(new DimensionAligned { Layer = thin });

            DwgParser parser = new DwgParser();
            List<GeoShape> standaloneShapes = parser.ParseDocument(doc);
            Assert.AreEqual(thin.Name, standaloneShapes.Single().Layer);

            doc.Entities.Add(new Line { Layer = thick });
            doc.Entities.Add(new Line { Layer = axis });
            doc.Entities.Add(new Line());

            // Two identical profiles; only the first has a thin annotation leader.
            foreach (int x in new[] { 0, 20 })
            {
                XYZ left = new XYZ(x, 4, 0);
                XYZ tip = new XYZ(x + 2, 0.5, 0);
                doc.Entities.Add(new Line(left, tip) { Layer = thick });
                doc.Entities.Add(new Line(tip, new XYZ(x + 6, 7.5, 0)) { Layer = thick });
                doc.Entities.Add(new Line(left, new XYZ(x + 4, 4, 0)) { Layer = thick });
            }

            LwPolyline leader = new LwPolyline { Layer = thin };
            leader.Vertices.Add(new LwPolyline.Vertex(6, 7.5));
            leader.Vertices.Add(new LwPolyline.Vertex(16, 7.5));
            doc.Entities.Add(leader);

            List<GeoShape> shapes = parser.ParseDocument(doc);

            Assert.HasCount(5, shapes);
            Assert.AreEqual(3, shapes.OfType<LineShape>().Count(s => s.Start.X >= 20));
            Assert.IsTrue(shapes.Any(s => s.Layer == "0"));
            Assert.AreEqual(7, parser.SkippedCount);
        }

        [TestMethod]
        public void ParseDocument_InchBlockInsert_ScalesInsertArrayAndSubtractsBasePoint()
        {
            CadDocument doc = new CadDocument();
            doc.Header.InsUnits = UnitsType.Inches;
            BlockRecord blockRecord = new BlockRecord("INCH_B");
            blockRecord.BlockEntity.BasePoint = new XYZ(1, 2, 0);
            doc.BlockRecords.Add(blockRecord);
            blockRecord.Entities.Add(new Line(new XYZ(1, 2, 0), new XYZ(2, 2, 0)));

            Insert insert = new Insert(blockRecord)
            {
                InsertPoint = new XYZ(10, 20, 0),
                ColumnCount = 2,
                ColumnSpacing = 5
            };
            doc.Entities.Add(insert);

            DwgParser parser = new DwgParser();
            List<LineShape> lines = parser.ParseDocument(doc).OfType<LineShape>().ToList();

            Assert.HasCount(2, lines);
            Assert.AreEqual(254.0, lines[0].Start.X, 0.01);
            Assert.AreEqual(508.0, lines[0].Start.Y, 0.01);
            Assert.AreEqual(279.4, lines[0].End.X, 0.01);
            Assert.AreEqual(381.0, lines[1].Start.X, 0.01);
            Assert.AreEqual(406.4, lines[1].End.X, 0.01);
        }

        [TestMethod]
        public void ParseDocument_UserBlockCount_ExcludesAnonymousBlocks()
        {
            CadDocument doc = new CadDocument();
            doc.BlockRecords.Add(new BlockRecord("USER_BLK"));
            doc.BlockRecords.Add(new BlockRecord("*D1"));
            doc.BlockRecords.Add(new BlockRecord("*U2"));

            DwgParser parser = new DwgParser();
            parser.ParseDocument(doc);

            Assert.AreEqual(1, parser.BlockCount);
        }
    }
}
