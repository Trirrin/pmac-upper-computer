using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class GeometryAdvisorTests
    {
        [TestMethod]
        public void TryTangent_ExternalCircle_SnapsToExactTangentRadius()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Id = "C1", Layer = "0", Center = new GeoPoint(30, 0), Radius = 15 }
            };

            double snapped;
            string notice;
            bool hit = GeometryAdvisor.TryTangent(new GeoPoint(0, 0), 14.8, shapes, 0.5, out snapped, out notice);

            Assert.IsTrue(hit);
            Assert.AreEqual(15.0, snapped, 1e-6);
            Assert.IsFalse(string.IsNullOrEmpty(notice));
        }

        [TestMethod]
        public void Probe_CollinearExtension_SnapsToHorizontalAndVerticalLines()
        {
            List<GeoShape> horizontal = new List<GeoShape> { CadTestFixtures.MakeLine(0, 50, 100, 50) };
            SnapResult snapY = GeometryAdvisor.Probe(new GeoPoint(120, 52), horizontal, 3.0);
            Assert.IsTrue(snapY.HasPoint);
            Assert.AreEqual(50.0, snapY.Point.Y, 1e-6);

            List<GeoShape> vertical = new List<GeoShape> { CadTestFixtures.MakeLine(100, 0, 100, 100) };
            SnapResult snapX = GeometryAdvisor.Probe(new GeoPoint(102, 120), vertical, 3.0);
            Assert.IsTrue(snapX.HasPoint);
            Assert.AreEqual(100.0, snapX.Point.X, 1e-6);
        }

        [TestMethod]
        public void TryTangent_EnclosingCircle_LabelsInternalTangency()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new CircleShape { Id = "C1", Layer = "0", Center = new GeoPoint(0, 0), Radius = 10 }
            };

            double snapped;
            string notice;
            bool hit = GeometryAdvisor.TryTangent(new GeoPoint(5, 0), 14.9, shapes, 1.0, out snapped, out notice);

            Assert.IsTrue(hit);
            Assert.AreEqual(15.0, snapped, 1e-6);
            Assert.IsNotNull(notice);
            Assert.Contains("内切", notice);
        }
    }
}
