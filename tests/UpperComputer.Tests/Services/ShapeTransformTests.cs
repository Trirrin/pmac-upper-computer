using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class ShapeTransformTests
    {
        [TestMethod]
        public void Apply_MirroredArcsAndNonUniformRotatedCircle_ProducesExpectedGeometry()
        {
            List<GeoShape> yMirrored = new List<GeoShape>
            {
                new ArcShape { Id = "A1", Center = new GeoPoint(0, 0), Radius = 10, StartAngle = 0, EndAngle = 90 }
            };
            ShapeTransform.Apply(yMirrored, 0, 0, 1, -1, 0);
            ArcShape arcY = (ArcShape)yMirrored[0];
            Assert.AreEqual(270.0, arcY.StartAngle, 0.01);
            Assert.AreEqual(360.0, arcY.EndAngle, 0.01);

            List<GeoShape> xyNegative = new List<GeoShape>
            {
                new ArcShape { Id = "A2", Center = new GeoPoint(0, 0), Radius = 10, StartAngle = 0, EndAngle = 90 }
            };
            ShapeTransform.Apply(xyNegative, 0, 0, -1, -1, 0);
            ArcShape arcXY = (ArcShape)xyNegative[0];
            Assert.AreEqual(180.0, arcXY.StartAngle, 0.01);
            Assert.AreEqual(270.0, arcXY.EndAngle, 0.01);

            List<GeoShape> xMirrored = new List<GeoShape>
            {
                new ArcShape { Id = "A3", Center = new GeoPoint(0, 0), Radius = 10, StartAngle = 0, EndAngle = 90 }
            };
            ShapeTransform.Apply(xMirrored, 0, 0, -1, 1, 0);
            ArcShape arcX = (ArcShape)xMirrored[0];
            Assert.AreEqual(90.0, arcX.StartAngle, 0.01);
            Assert.AreEqual(180.0, arcX.EndAngle, 0.01);

            List<GeoShape> ellipse = new List<GeoShape>
            {
                new CircleShape { Id = "C1", Center = new GeoPoint(0, 0), Radius = 10 }
            };
            ShapeTransform.Apply(ellipse, 0, 0, 2, 1, 90);
            double left, bottom, right, top;
            DxfWriter.Bounds(ellipse, out left, out bottom, out right, out top);
            Assert.AreEqual(10.0, right, 0.1);
            Assert.AreEqual(20.0, top, 0.1);
        }
    }
}
