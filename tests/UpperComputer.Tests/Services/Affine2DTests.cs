using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class Affine2DTests
    {
        private static readonly GeoPoint[] Samples =
        {
            new GeoPoint(0, 0), new GeoPoint(12.3, -45.6), new GeoPoint(-7, 0.25)
        };

        [TestMethod]
        public void Inverse_SendsEveryPointBack_WithOrWithoutAMirror()
        {
            double c = Math.Cos(0.7);
            double s = Math.Sin(0.7);
            Affine2D[] frames =
            {
                Affine2D.Identity,
                Affine2D.MirrorY,
                new Affine2D(2, 0, 0, -2, 10.5, -3.25),
                Affine2D.FromPointMap(p => new GeoPoint(0.5 * (p.X * c - p.Y * s) - 4, 0.5 * (p.X * s + p.Y * c) + 9))
            };
            foreach (Affine2D frame in frames)
            {
                foreach (GeoPoint p in Samples)
                {
                    GeoPoint back = frame.Inverse.Apply(frame.Apply(p));
                    Assert.AreEqual(p.X, back.X, 1e-9);
                    Assert.AreEqual(p.Y, back.Y, 1e-9);
                }
            }
        }

        [TestMethod]
        public void FromPointMap_ReadsScaleRotationAndMirrorOffAPlanTransform()
        {
            WorkspaceTransform plan = new WorkspaceTransform(
                new GeoPoint(3, -2), new GeoPoint(71, 55.5), 0.5, 30.0, true,
                GeoBounds.Empty, GeoBounds.Empty, GeoBounds.Empty, false);

            Affine2D frame = Affine2D.FromPointMap(plan.TransformPoint);

            Assert.AreEqual(0.5, frame.Scale, 1e-12);
            // The plan mirrors after it turns, so the drawing's +X ends up at -30 in the machine's math.
            Assert.AreEqual(-30.0, frame.RotationDeg, 1e-9);
            Assert.IsTrue(frame.ReversesOrientation);
            foreach (GeoPoint p in Samples)
            {
                GeoPoint expected = plan.TransformPoint(p);
                GeoPoint actual = frame.Apply(p);
                Assert.AreEqual(expected.X, actual.X, 1e-9);
                Assert.AreEqual(expected.Y, actual.Y, 1e-9);
            }
        }

        [TestMethod]
        public void Mapper_ModelPutsTheDrawingInTheFrameTheScaleReads()
        {
            MapConfig config = new MapConfig { OriginX = 200, OriginY = 150, Scale = 10, YFlip = false, Model = Affine2D.MirrorY };
            CoordinateMapper mapper = new CoordinateMapper(config);

            // The drawing point (12, 7) reads as (12, -7) on a scale whose +Y runs down the screen.
            GeoPoint read = mapper.DrawingToView(new GeoPoint(12, 7));
            Assert.AreEqual(12.0, read.X, 1e-12);
            Assert.AreEqual(-7.0, read.Y, 1e-12);
            GeoPoint pixel = mapper.MachineToPixel(new GeoPoint(12, 7));
            Assert.AreEqual(200 + 120, pixel.X, 1e-9);
            Assert.AreEqual(150 - 70, pixel.Y, 1e-9);
            Assert.AreEqual(10.0, mapper.PixelsPerDrawingMm, 1e-12);

            GeoPoint back = mapper.PixelToMachine(pixel);
            Assert.AreEqual(12.0, back.X, 1e-9);
            Assert.AreEqual(7.0, back.Y, 1e-9);
        }

        [TestMethod]
        public void Mapper_APlanThatScalesTheDrawingDown_TakesFewerPixelsPerDrawingMillimetre()
        {
            MapConfig config = new MapConfig
            {
                OriginX = 0,
                OriginY = 0,
                Scale = 10,
                YFlip = false,
                Model = new Affine2D(0.5, 0, 0, -0.5, 20, 30)
            };
            CoordinateMapper mapper = new CoordinateMapper(config);

            Assert.AreEqual(5.0, mapper.PixelsPerDrawingMm, 1e-12);
            GeoPoint pixel = mapper.MachineToPixel(new GeoPoint(4, 6));
            Assert.AreEqual(220.0, pixel.X, 1e-9);
            Assert.AreEqual(270.0, pixel.Y, 1e-9);
            GeoPoint machine = mapper.ViewToDrawing(new GeoPoint(22, 27));
            Assert.AreEqual(4.0, machine.X, 1e-9);
            Assert.AreEqual(6.0, machine.Y, 1e-9);
        }

        [TestMethod]
        public void ShapeSimilarity_Mirror_TurnsArcsInsideOutAndKeepsEveryType()
        {
            List<GeoShape> shapes = Shapes();
            shapes.Add(new RectangleShape { Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(4, 2) });

            ShapeSimilarity.Apply(shapes, Affine2D.MirrorY);

            LineShape line = (LineShape)shapes[0];
            Assert.AreEqual(1.0, line.Start.X, 1e-12);
            Assert.AreEqual(-2.0, line.Start.Y, 1e-12);
            Assert.AreEqual(-4.0, line.End.Y, 1e-12);
            CircleShape circle = (CircleShape)shapes[1];
            Assert.AreEqual(5.0, circle.Center.X, 1e-12);
            Assert.AreEqual(-6.0, circle.Center.Y, 1e-12);
            Assert.AreEqual(2.0, circle.Radius, 1e-12);
            ArcShape arc = (ArcShape)shapes[2];
            Assert.AreEqual(270.0, arc.StartAngle, 1e-9);
            Assert.AreEqual(360.0, arc.EndAngle, 1e-9);
            RectangleShape rectangle = (RectangleShape)shapes[3];
            Assert.AreEqual(0.0, rectangle.Left, 1e-12);
            Assert.AreEqual(4.0, rectangle.Right, 1e-12);
            Assert.AreEqual(-2.0, rectangle.Bottom, 1e-12);
            Assert.AreEqual(0.0, rectangle.Top, 1e-12);
        }

        [TestMethod]
        public void ShapeSimilarity_QuarterTurnWithScale_TurnsArcsWithTheFrame()
        {
            List<GeoShape> shapes = Shapes();

            // A quarter turn, doubled, then moved: a direction at angle t goes to 90 + t.
            Affine2D frame = Affine2D.FromPointMap(p => new GeoPoint(-2 * p.Y + 1, 2 * p.X + 3));
            ShapeSimilarity.Apply(shapes, frame);

            CircleShape circle = (CircleShape)shapes[1];
            Assert.AreEqual(-11.0, circle.Center.X, 1e-9);
            Assert.AreEqual(13.0, circle.Center.Y, 1e-9);
            Assert.AreEqual(4.0, circle.Radius, 1e-9);
            ArcShape arc = (ArcShape)shapes[2];
            Assert.AreEqual(90.0, arc.StartAngle, 1e-9);
            Assert.AreEqual(180.0, arc.EndAngle, 1e-9);

            shapes.Add(new RectangleShape { Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(4, 2) });
            ShapeSimilarity.Apply(shapes, frame);
            // Turned off the axes, a rectangle is no longer a rectangle.
            PolylineShape turned = (PolylineShape)shapes[3];
            Assert.HasCount(5, turned.Points);
        }

        private static List<GeoShape> Shapes()
        {
            return new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(1, 2), End = new GeoPoint(3, 4) },
                new CircleShape { Center = new GeoPoint(5, 6), Radius = 2 },
                new ArcShape { Center = new GeoPoint(0, 0), Radius = 1, StartAngle = 0, EndAngle = 90 }
            };
        }
    }
}
