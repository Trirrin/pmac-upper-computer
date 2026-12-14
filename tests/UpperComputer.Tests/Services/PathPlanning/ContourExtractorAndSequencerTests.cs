using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services.PathPlanning
{
    [TestClass]
    public class ContourExtractorAndSequencerTests
    {
        private static WorkspaceTransform IdentityTransform()
        {
            return new WorkspaceTransform(
                new GeoPoint(0, 0),
                new GeoPoint(0, 0),
                1.0,
                0.0,
                false,
                GeoBounds.Empty,
                GeoBounds.Empty,
                GeoBounds.FromStageBounds(StageBounds.DefaultSoftLimits),
                false);
        }

        [TestMethod]
        public void Extract_AllFiveShapeTypes_ProducesValidMachineContours()
        {
            PolylineShape star = ShapeBuilder.CreateStar(new GeoPoint(40, 40), 15, 7, 5, 0.0, "0", System.Drawing.Color.Black);
            PolylineShape freehand = new PolylineShape();
            freehand.Points.Add(new GeoPoint(-20, -10));
            freehand.Points.Add(new GeoPoint(-10, -5));
            freehand.Points.Add(new GeoPoint(0, -12));

            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(20, 0) },
                new RectangleShape { Corner1 = new GeoPoint(-50, 10), Corner2 = new GeoPoint(-30, 30) },
                new CircleShape { Center = new GeoPoint(80, 20), Radius = 10 },
                new ArcShape { Center = new GeoPoint(100, 50), Radius = 12, StartAngle = 0, EndAngle = 120 },
                star,
                freehand
            };

            ContourExtractor extractor = new ContourExtractor();
            IReadOnlyList<PathContour> contours = extractor.Extract(shapes, IdentityTransform(), 0.05);

            Assert.HasCount(6, contours);
            Assert.IsTrue(contours.Any(c => c.IsClosed && c.IsSingleFullCircle));
            Assert.IsTrue(contours.Any(c => c.IsClosed && c.Primitives.Count == 4));
            Assert.IsTrue(contours.Any(c => c.IsClosed && c.Primitives.Count == 10));
            Assert.IsTrue(contours.Any(c => !c.IsClosed && c.Primitives.Count == 2));
        }

        [TestMethod]
        public void Extract_SampleDxfSlot_ChainsTwoLinesAndTwoHalfArcsIntoOneClosedContour()
        {
            string samplePath = SampleRepository.GetSamplePath("sample.dxf");
            List<GeoShape> shapes = CadFileParser.Parse(samplePath);

            WorkspaceMapper mapper = new WorkspaceMapper();
            WorkspaceTransform tf = mapper.ComputeTransform(shapes, StageBounds.DefaultSoftLimits, new WorkspaceMappingOptions());
            ContourExtractor extractor = new ContourExtractor();
            IReadOnlyList<PathContour> contours = extractor.Extract(shapes, tf, 0.05);

            PathContour slot = contours.FirstOrDefault(c =>
                c.IsClosed
                && c.Primitives.Count == 4
                && c.Primitives.Count(p => p is LinePrimitive) == 2
                && c.Primitives.Count(p => p is ArcPrimitive) == 2);

            Assert.IsNotNull(slot, "Expected sample.dxf bulged slot to chain into one closed 2-line + 2-arc contour.");
        }

        [TestMethod]
        public void Extract_ChainingPrefersSmoothTangentAtFork()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(10, 0) },
                new LineShape { Start = new GeoPoint(10, 0), End = new GeoPoint(10, 10) }, // 90 deg fork
                new LineShape { Start = new GeoPoint(10, 0), End = new GeoPoint(20, 0) }   // 0 deg smooth continuation
            };

            ContourExtractor extractor = new ContourExtractor();
            IReadOnlyList<PathContour> contours = extractor.Extract(shapes, IdentityTransform(), 0.05);

            Assert.HasCount(2, contours);
            PathContour chained = contours.First(c => c.Primitives.Count == 2);
            Assert.AreEqual(20.0, chained.EndPoint.X, 1e-6);
            Assert.AreEqual(0.0, chained.EndPoint.Y, 1e-6);
        }

        [TestMethod]
        public void NearestNeighborAndTwoOpt_ReduceRapidTravelAndRotateCircleStartAngle()
        {
            List<PathContour> scattered = new List<PathContour>
            {
                new PathContour(0, new PathPrimitive[] { new LinePrimitive(new GeoPoint(150, 80), new GeoPoint(160, 80)) }, false),
                new PathContour(1, new PathPrimitive[] { new LinePrimitive(new GeoPoint(10, 0), new GeoPoint(20, 0)) }, false),
                new PathContour(2, new PathPrimitive[] { new LinePrimitive(new GeoPoint(110, 60), new GeoPoint(100, 60)) }, false),
                new PathContour(3, new PathPrimitive[] { new LinePrimitive(new GeoPoint(50, 10), new GeoPoint(60, 10)) }, false),
                new PathContour(4, new PathPrimitive[] { new ArcPrimitive(new GeoPoint(80, 40), 10, 0, -360) }, true)
            };

            GeoPoint start = new GeoPoint(0, 0);
            double origRapid = NearestNeighborSequencer.ComputeTotalRapidDistance(scattered, start);

            NearestNeighborSequencer nn = new NearestNeighborSequencer();
            IReadOnlyList<PathContour> nnTour = nn.Sequence(scattered, start);
            double nnRapid = NearestNeighborSequencer.ComputeTotalRapidDistance(nnTour, start);

            TwoOptSequencer twoOpt = new TwoOptSequencer();
            IReadOnlyList<PathContour> twoOptTour = twoOpt.Sequence(scattered, start);
            double twoOptRapid = NearestNeighborSequencer.ComputeTotalRapidDistance(twoOptTour, start);

            Assert.IsLessThan(origRapid * 0.7, nnRapid, "NearestNeighbor should cut rapid travel significantly.");
            Assert.IsLessThanOrEqualTo(nnRapid + 1e-6, twoOptRapid, "TwoOpt must not worsen NearestNeighbor rapid travel.");

            PathContour circleContour = nnTour.First(c => c.IsSingleFullCircle);
            ArcPrimitive circleArc = (ArcPrimitive)circleContour.Primitives[0];
            Assert.AreNotEqual(0.0, circleArc.StartAngleDeg, 1.0, "Circle start angle should rotate toward incoming rapid point.");
        }

        private static List<PathContour> MakeScatteredSegments(int count, int seed)
        {
            Random rng = new Random(seed);
            List<PathContour> list = new List<PathContour>(count);
            for (int i = 0; i < count; i++)
            {
                double x = rng.NextDouble() * 300.0 - 100.0;
                double y = rng.NextDouble() * 180.0 - 40.0;
                double angle = rng.NextDouble() * 2.0 * Math.PI;
                double len = 4.0 + rng.NextDouble() * 12.0;
                list.Add(new PathContour(
                    i,
                    new PathPrimitive[]
                    {
                        new LinePrimitive(
                            new GeoPoint(x, y),
                            new GeoPoint(x + len * Math.Cos(angle), y + len * Math.Sin(angle)))
                    },
                    false));
            }
            return list;
        }

        [TestMethod]
        public void TwoOpt_OnScatteredOpenContours_NeverWorseThanNearestNeighborAndBeatsOriginalOrder()
        {
            List<PathContour> scattered = MakeScatteredSegments(120, 20261214);
            GeoPoint start = new GeoPoint(0, 0);

            double originalRapid = NearestNeighborSequencer.ComputeTotalRapidDistance(
                new PreserveOrderSequencer().Sequence(scattered, start), start);
            double nnRapid = NearestNeighborSequencer.ComputeTotalRapidDistance(
                new NearestNeighborSequencer().Sequence(scattered, start), start);
            IReadOnlyList<PathContour> twoOptTour = new TwoOptSequencer().Sequence(scattered, start);
            double twoOptRapid = NearestNeighborSequencer.ComputeTotalRapidDistance(twoOptTour, start);

            Assert.HasCount(scattered.Count, twoOptTour);
            Assert.AreEqual(scattered.Count, twoOptTour.Select(c => c.Index).Distinct().Count(), "Every contour must appear exactly once.");
            Assert.IsLessThan(originalRapid, nnRapid);
            Assert.IsLessThanOrEqualTo(nnRapid, twoOptRapid, "2-opt must not be worse than its nearest-neighbor baseline.");
            Assert.IsLessThan(nnRapid, twoOptRapid, "2-opt should strictly improve rapid travel on a scattered set.");
            for (int i = 0; i < twoOptTour.Count; i++)
            {
                Assert.AreEqual(i, twoOptTour[i].Index, "Tour positions must be re-indexed sequentially.");
            }
        }

        [TestMethod]
        public void TwoOpt_AtContourCap_HandlesFullCapAndFallsBackBeyondIt()
        {
            GeoPoint start = new GeoPoint(0, 0);
            NearestNeighborSequencer nn = new NearestNeighborSequencer();
            TwoOptSequencer twoOpt = new TwoOptSequencer();

            List<PathContour> atCap = MakeScatteredSegments(TwoOptSequencer.MaxTwoOptContours, 7);
            IReadOnlyList<PathContour> atCapTour = twoOpt.Sequence(atCap, start);
            Assert.HasCount(TwoOptSequencer.MaxTwoOptContours, atCapTour);
            Assert.IsLessThanOrEqualTo(
                NearestNeighborSequencer.ComputeTotalRapidDistance(nn.Sequence(atCap, start), start),
                NearestNeighborSequencer.ComputeTotalRapidDistance(atCapTour, start));

            List<PathContour> beyondCap = MakeScatteredSegments(TwoOptSequencer.MaxTwoOptContours + 1, 11);
            IReadOnlyList<PathContour> beyondTour = twoOpt.Sequence(beyondCap, start);
            IReadOnlyList<PathContour> nnBeyond = nn.Sequence(beyondCap, start);
            Assert.HasCount(TwoOptSequencer.MaxTwoOptContours + 1, beyondTour);
            Assert.AreEqual(
                NearestNeighborSequencer.ComputeTotalRapidDistance(nnBeyond, start),
                NearestNeighborSequencer.ComputeTotalRapidDistance(beyondTour, start),
                1e-6,
                "Beyond the cap, 2-opt must fall back to the plain nearest-neighbor tour.");
        }

        [TestMethod]
        public void Extract_ChainClosingWithArcSeam_SnapsArcEndExactlyOntoStart()
        {
            // Line from (10,0) to (30,0), then a CCW semicircle of R=10 whose end overshoots the line start by 0.02 deg (~0.0035 mm).
            ArcShape gappyArc = new ArcShape
            {
                Center = new GeoPoint(20, 0),
                Radius = 10.0,
                StartAngle = 0,
                EndAngle = 180.02
            };

            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(10, 0), End = new GeoPoint(30, 0) },
                gappyArc
            };

            ContourExtractor extractor = new ContourExtractor();
            IReadOnlyList<PathContour> contours = extractor.Extract(shapes, IdentityTransform(), 0.05);

            Assert.HasCount(1, contours);
            PathContour chain = contours[0];
            Assert.IsTrue(chain.IsClosed);
            Assert.IsTrue(chain.Primitives[0] is LinePrimitive);
            Assert.IsTrue(chain.Primitives[1] is ArcPrimitive);
            Assert.AreEqual(chain.StartPoint.X, chain.EndPoint.X, 1e-9, "Arc end must be snapped exactly onto the contour start.");
            Assert.AreEqual(chain.StartPoint.Y, chain.EndPoint.Y, 1e-9, "Arc end must be snapped exactly onto the contour start.");
            Assert.AreEqual(10.0, ((ArcPrimitive)chain.Primitives[1]).Radius, 1e-6, "Refit must preserve the arc radius.");

            // Disabling chaining (tolerance 0) leaves both primitives as separate open contours.
            IReadOnlyList<PathContour> unchained = extractor.Extract(shapes, IdentityTransform(), 0.0);
            Assert.HasCount(2, unchained);
            Assert.IsTrue(unchained.All(c => !c.IsClosed));
        }

        [TestMethod]
        public void Extract_SubTolerancePolyline_IsNotMistakenForClosedContour()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new PolylineShape()
            };
            ((PolylineShape)shapes[0]).Points.Add(new GeoPoint(0, 0));
            ((PolylineShape)shapes[0]).Points.Add(new GeoPoint(0.02, 0.01));
            ((PolylineShape)shapes[0]).Points.Add(new GeoPoint(0.03, 0.04));

            ContourExtractor extractor = new ContourExtractor();
            IReadOnlyList<PathContour> contours = extractor.Extract(shapes, IdentityTransform(), 0.05);

            Assert.HasCount(1, contours);
            Assert.IsFalse(contours[0].IsClosed, "A polyline shorter than two chain tolerances must stay open.");
            Assert.HasCount(2, contours[0].Primitives);
        }
    }
}
