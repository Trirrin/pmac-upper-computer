using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services.PathPlanning
{
    [TestClass]
    public class WorkspaceMapperTests
    {
        private static readonly StageBounds DefaultBounds = StageBounds.DefaultSoftLimits;

        [TestMethod]
        public void FitPreserveScale_NormalDrawing_PreservesOneToOneScaleAndCentersInSafeBox()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new RectangleShape { Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(160, 100) }
            };

            WorkspaceMapper mapper = new WorkspaceMapper();
            WorkspaceTransform tf = mapper.ComputeTransform(shapes, DefaultBounds, new WorkspaceMappingOptions());

            Assert.AreEqual(1.0, tf.Scale, 1e-9);
            Assert.IsFalse(tf.WasAutoScaledDown);
            Assert.IsTrue(tf.InvertY);
            Assert.AreEqual(160.0, tf.MappedBounds.Width, 1e-6);
            Assert.AreEqual(100.0, tf.MappedBounds.Height, 1e-6);
            Assert.AreEqual(tf.SafeBounds.Center.X, tf.MappedBounds.Center.X, 1e-6);
            Assert.AreEqual(tf.SafeBounds.Center.Y, tf.MappedBounds.Center.Y, 1e-6);
        }

        [TestMethod]
        public void FitPreserveScale_OversizedDrawing_ScalesDownUniformlyIntoSafeBounds()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new RectangleShape { Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(800, 400) }
            };

            WorkspaceMapper mapper = new WorkspaceMapper();
            WorkspaceMappingOptions options = new WorkspaceMappingOptions { MarginMm = 5.0 };
            WorkspaceTransform tf = mapper.ComputeTransform(shapes, DefaultBounds, options);

            Assert.IsTrue(tf.WasAutoScaledDown);
            Assert.IsLessThan(1.0, tf.Scale);
            Assert.IsGreaterThanOrEqualTo(tf.SafeBounds.MinX - 1e-6, tf.MappedBounds.MinX);
            Assert.IsLessThanOrEqualTo(tf.SafeBounds.MaxX + 1e-6, tf.MappedBounds.MaxX);
            Assert.IsGreaterThanOrEqualTo(tf.SafeBounds.MinY - 1e-6, tf.MappedBounds.MinY);
            Assert.IsLessThanOrEqualTo(tf.SafeBounds.MaxY + 1e-6, tf.MappedBounds.MaxY);
        }

        [TestMethod]
        public void InvertY_MapsDrawingPlusYToMachineMinusYAndReversesArcSweep()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new ArcShape { Center = new GeoPoint(0, 0), Radius = 20, StartAngle = 0, EndAngle = 90 }
            };

            // Manual mode keeps the drawing's own origin as the reference, so the arc stays about it.
            WorkspaceMapper mapper = new WorkspaceMapper();
            WorkspaceTransform tfInvert = mapper.ComputeTransform(
                shapes,
                DefaultBounds,
                new WorkspaceMappingOptions { Mode = WorkspaceMappingMode.Manual, InvertY = true });

            GeoPoint topInDrawing = new GeoPoint(0, 20);
            GeoPoint mappedTop = tfInvert.TransformPoint(topInDrawing);
            Assert.AreEqual(0.0, mappedTop.X, 1e-9);
            Assert.AreEqual(-20.0, mappedTop.Y, 1e-9);

            ArcPrimitive arcInvert = tfInvert.TransformArc(new GeoPoint(0, 0), 20, 0, 90);
            Assert.AreEqual(-90.0, arcInvert.SweepAngleDeg, 1e-9);
            Assert.IsTrue(arcInvert.IsClockwiseInMachine);
            Assert.AreEqual(20.0, arcInvert.Start.X, 1e-9);
            Assert.AreEqual(0.0, arcInvert.Start.Y, 1e-9);
            Assert.AreEqual(0.0, arcInvert.End.X, 1e-9);
            Assert.AreEqual(-20.0, arcInvert.End.Y, 1e-9);

            WorkspaceTransform tfNoInvert = mapper.ComputeTransform(
                shapes,
                DefaultBounds,
                new WorkspaceMappingOptions { Mode = WorkspaceMappingMode.Manual, InvertY = false });
            ArcPrimitive arcNoInvert = tfNoInvert.TransformArc(new GeoPoint(0, 0), 20, 0, 90);
            Assert.AreEqual(90.0, arcNoInvert.SweepAngleDeg, 1e-9);
            Assert.IsFalse(arcNoInvert.IsClockwiseInMachine);
        }

        [TestMethod]
        public void AnchorToMachineOrigin_PutsTheDrawingsTopLeftCornerOnTheMachineOrigin_WithYInverted()
        {
            // Placed the way heart.dxf is: off its own origin, up and to the right of it.
            List<GeoShape> shapes = HeartRectangle();
            WorkspaceMapper mapper = new WorkspaceMapper();
            WorkspaceTransform tf = mapper.ComputeTransform(
                shapes,
                DefaultBounds,
                new WorkspaceMappingOptions { Mode = WorkspaceMappingMode.AnchorToMachineOrigin, InvertY = true });

            Assert.AreEqual(1.0, tf.Scale, 1e-9);
            Assert.AreEqual(0.0, tf.MappedBounds.MinX, 1e-9);
            Assert.AreEqual(0.0, tf.MappedBounds.MinY, 1e-9);
            Assert.AreEqual(80.0, tf.MappedBounds.Width, 1e-9);
            Assert.AreEqual(72.3, tf.MappedBounds.Height, 1e-9);
            // Upright on the stage: the drawing's top-left corner is the machine origin.
            AssertPoint(tf, new GeoPoint(20, 86.15), 0, 0);
            AssertPoint(tf, new GeoPoint(100, 13.85), 80, 72.3);

            WorkspaceTransform moved = mapper.ComputeTransform(
                shapes,
                DefaultBounds,
                new WorkspaceMappingOptions
                {
                    Mode = WorkspaceMappingMode.AnchorToMachineOrigin,
                    InvertY = true,
                    OffsetXMm = 10,
                    OffsetYMm = 5
                });
            Assert.AreEqual(10.0, moved.MappedBounds.MinX, 1e-9);
            Assert.AreEqual(5.0, moved.MappedBounds.MinY, 1e-9);
        }

        [TestMethod]
        public void AnchorToMachineOrigin_WithoutYInverted_MirrorsTheDrawingButStillHangsItBelowTheOrigin()
        {
            List<GeoShape> shapes = HeartRectangle();
            WorkspaceMapper mapper = new WorkspaceMapper();
            WorkspaceTransform tf = mapper.ComputeTransform(
                shapes,
                DefaultBounds,
                new WorkspaceMappingOptions { Mode = WorkspaceMappingMode.AnchorToMachineOrigin, InvertY = false });

            Assert.AreEqual(0.0, tf.MappedBounds.MinX, 1e-9);
            Assert.AreEqual(0.0, tf.MappedBounds.MinY, 1e-9);
            // Mirrored, so the drawing's bottom-left corner is the one on the machine origin.
            AssertPoint(tf, new GeoPoint(20, 13.85), 0, 0);
            AssertPoint(tf, new GeoPoint(100, 86.15), 80, 72.3);
        }

        [TestMethod]
        public void AnchorToMachineOrigin_TurnsTheDrawingFirst_AndAnchorsTheTurnedCorner()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new RectangleShape { Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(240, 60) }
            };
            WorkspaceMapper mapper = new WorkspaceMapper();
            WorkspaceTransform tf = mapper.ComputeTransform(
                shapes,
                DefaultBounds,
                new WorkspaceMappingOptions
                {
                    Mode = WorkspaceMappingMode.AnchorToMachineOrigin,
                    InvertY = true,
                    RotationDeg = 90
                });

            Assert.AreEqual(60.0, tf.MappedBounds.Width, 1e-9);
            Assert.AreEqual(240.0, tf.MappedBounds.Height, 1e-9);
            Assert.AreEqual(0.0, tf.MappedBounds.MinX, 1e-9);
            Assert.AreEqual(0.0, tf.MappedBounds.MinY, 1e-9);
        }

        [TestMethod]
        public void ManualMode_KeepsTheDrawingsOriginAsTheReference()
        {
            List<GeoShape> shapes = HeartRectangle();
            WorkspaceMapper mapper = new WorkspaceMapper();
            WorkspaceTransform tf = mapper.ComputeTransform(
                shapes,
                DefaultBounds,
                new WorkspaceMappingOptions
                {
                    Mode = WorkspaceMappingMode.Manual,
                    InvertY = true,
                    OffsetYMm = 100
                });

            // The drawing hangs the old way, above its own origin, which lies below it on the stage.
            AssertPoint(tf, new GeoPoint(0, 0), 0, 100);
            Assert.AreEqual(20.0, tf.MappedBounds.MinX, 1e-9);
            Assert.AreEqual(13.85, tf.MappedBounds.MinY, 1e-9);
            Assert.AreEqual(86.15, tf.MappedBounds.MaxY, 1e-9);
        }

        private static List<GeoShape> HeartRectangle()
        {
            return new List<GeoShape>
            {
                new RectangleShape { Corner1 = new GeoPoint(20, 13.85), Corner2 = new GeoPoint(100, 86.15) }
            };
        }

        private static void AssertPoint(WorkspaceTransform tf, GeoPoint drawing, double x, double y)
        {
            GeoPoint mapped = tf.TransformPoint(drawing);
            Assert.AreEqual(x, mapped.X, 1e-9);
            Assert.AreEqual(y, mapped.Y, 1e-9);
        }

        [TestMethod]
        public void InverseTransformPoint_RoundTripsWithRotationScaleOffsetAndInvertY()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(-10, 5), End = new GeoPoint(45, 70) }
            };

            WorkspaceMapper mapper = new WorkspaceMapper();
            WorkspaceTransform tf = mapper.ComputeTransform(
                shapes,
                DefaultBounds,
                new WorkspaceMappingOptions
                {
                    Mode = WorkspaceMappingMode.Manual,
                    Scale = 1.75,
                    RotationDeg = 37.5,
                    OffsetXMm = 23.4,
                    OffsetYMm = -11.2,
                    InvertY = true
                });

            GeoPoint original = new GeoPoint(19.25, -42.75);
            GeoPoint machine = tf.TransformPoint(original);
            GeoPoint restored = tf.InverseTransformPoint(machine);

            Assert.AreEqual(original.X, restored.X, 1e-9);
            Assert.AreEqual(original.Y, restored.Y, 1e-9);
        }

        [TestMethod]
        public void DegenerateInputs_EmptyAndExcessiveMargin_NeverThrow()
        {
            WorkspaceMapper mapper = new WorkspaceMapper();
            List<PlanDiagnostic> diags = new List<PlanDiagnostic>();

            WorkspaceTransform emptyTf = mapper.ComputeTransform(
                new GeoShape[0],
                DefaultBounds,
                new WorkspaceMappingOptions { MarginMm = 500.0 },
                diags);

            Assert.IsTrue(emptyTf.DrawingBounds.IsEmpty);
            Assert.AreEqual(1.0, emptyTf.Scale, 1e-9);
            Assert.IsNotEmpty(diags);

            List<GeoShape> zeroArea = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(10, 10), End = new GeoPoint(10, 10) }
            };
            WorkspaceTransform pointTf = mapper.ComputeTransform(zeroArea, DefaultBounds, new WorkspaceMappingOptions());
            Assert.AreEqual(1.0, pointTf.Scale, 1e-9);
        }

        [TestMethod]
        public void FitPreserveScale_RotatedOversizedDrawing_StaysWithinSafeBounds()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new RectangleShape { Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(240, 60) }
            };

            WorkspaceMapper mapper = new WorkspaceMapper();
            WorkspaceTransform tf = mapper.ComputeTransform(
                shapes,
                DefaultBounds,
                new WorkspaceMappingOptions { RotationDeg = 90.0, MarginMm = 5.0 });

            Assert.IsTrue(tf.WasAutoScaledDown, "240 mm rotated 90 deg exceeds 199 mm safe Y height and must scale down.");
            Assert.IsGreaterThanOrEqualTo(tf.SafeBounds.MinY - 1e-6, tf.MappedBounds.MinY);
            Assert.IsLessThanOrEqualTo(tf.SafeBounds.MaxY + 1e-6, tf.MappedBounds.MaxY);
        }

        [TestMethod]
        public void FitPreserveScale_RealSampleDxf_KeepsExactOneToOneScale()
        {
            string samplePath = SampleRepository.GetSamplePath("sample.dxf");

            List<GeoShape> shapes = CadFileParser.Parse(samplePath);
            WorkspaceMapper mapper = new WorkspaceMapper();
            WorkspaceTransform tf = mapper.ComputeTransform(shapes, DefaultBounds, new WorkspaceMappingOptions());

            Assert.AreEqual(1.0, tf.Scale, 1e-9);
            Assert.IsFalse(tf.WasAutoScaledDown);
        }
    }
}
