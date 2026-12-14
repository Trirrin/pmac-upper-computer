using System;
using System.Collections.Generic;
using System.Drawing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class CanvasViewAndRenderingTests
    {
        [TestMethod]
        public void FitToView_CentersBoundingBoxInsideCanvas()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 800;
                canvas.Height = 500;
                canvas.Mapper = new CoordinateMapper(new MapConfig());
                canvas.SetShapes(new List<GeoShape>
                {
                    CadTestFixtures.MakeLine(0, 0, 160, 0),
                    CadTestFixtures.MakeLine(0, 0, 0, 130),
                    CadTestFixtures.MakeLine(160, 0, 160, 130),
                    CadTestFixtures.MakeLine(0, 130, 160, 130)
                });

                canvas.FitToView();

                GeoPoint mid = canvas.Mapper.MachineToPixel(new GeoPoint(80, 65));
                GeoPoint topLeft = canvas.Mapper.MachineToPixel(new GeoPoint(0, 130));
                Assert.AreEqual(400.0, mid.X, 2.0);
                Assert.AreEqual(250.0, mid.Y, 2.0);
                Assert.IsTrue(topLeft.X >= 0 && topLeft.Y >= 0 && topLeft.X <= 800 && topLeft.Y <= 500);
            }
        }

        [TestMethod]
        public void PreviewRendering_InProgressPolylineArcAndRectangle_DrawsBluePreview()
        {
            Assert.IsGreaterThan(50, CountPreviewPixels(ToolMode.Polyline));
            Assert.IsGreaterThan(50, CountPreviewPixels(ToolMode.Arc));
            Assert.IsGreaterThan(50, CountPreviewPixels(ToolMode.Rectangle));
        }

        [TestMethod]
        public void PreviewRendering_InProgressStarAndFreehand_DrawsBluePreview()
        {
            Assert.IsGreaterThan(50, CountPreviewPixels(ToolMode.Star));
            Assert.IsGreaterThan(50, CountPreviewPixels(ToolMode.Freehand));
        }

        [TestMethod]
        public void AxesAndMouseReadout_RendersAxisLineAndReadoutText()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                CoordinateMapper mapper = new CoordinateMapper(new MapConfig());
                mapper.Config.OriginX = 200;
                mapper.Config.OriginY = 150;
                canvas.Mapper = mapper;
                canvas.ShowAxes = true;
                canvas.ShowMouseReadout = true;

                int axisPixels = 0;
                using (Bitmap bmp = new Bitmap(400, 300))
                {
                    canvas.DrawToBitmap(bmp, new Rectangle(0, 0, 400, 300));
                    for (int x = 0; x < 400; x++)
                    {
                        Color p = bmp.GetPixel(x, 150);
                        if (Math.Abs(p.R - 110) < 40 && Math.Abs(p.G - 110) < 40 && Math.Abs(p.B - 110) < 40)
                        {
                            axisPixels++;
                        }
                    }
                }

                canvas.PressMove(300, 220);
                int readoutPixels = 0;
                using (Bitmap bmp = new Bitmap(400, 300))
                {
                    canvas.DrawToBitmap(bmp, new Rectangle(0, 0, 400, 300));
                    for (int y = 228; y < 272; y++)
                    {
                        for (int x = 150; x < 400; x++)
                        {
                            Color p = bmp.GetPixel(x, y);
                            if (p.R < 90 && p.G < 90 && p.B < 90)
                            {
                                readoutPixels++;
                            }
                        }
                    }
                }

                Assert.IsGreaterThan(300, axisPixels);
                Assert.IsGreaterThan(30, readoutPixels);
            }
        }

        [TestMethod]
        public void TickStepFor_DecreasesMonotonicallyAndKeepsPixelSpacingInRange()
        {
            double coarse = CanvasPanel.TickStepFor(0.5, 58);
            double mid = CanvasPanel.TickStepFor(2, 58);
            double fine = CanvasPanel.TickStepFor(10, 58);
            double micro = CanvasPanel.TickStepFor(50, 58);

            Assert.IsGreaterThan(mid, coarse);
            Assert.IsGreaterThan(fine, mid);
            Assert.IsGreaterThan(micro, fine);
            AssertTickSpacingInRange(coarse, 0.5);
            AssertTickSpacingInRange(mid, 2);
            AssertTickSpacingInRange(fine, 10);
            AssertTickSpacingInRange(micro, 50);
        }

        [TestMethod]
        public void PanBy_UpdatesOriginPreservesScaleAndShiftsMappedPixels()
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.Mapper = new CoordinateMapper(new MapConfig());
                canvas.Mapper.Config.OriginX = 100;
                canvas.Mapper.Config.OriginY = 250;
                canvas.Mapper.Config.Scale = 4;

                double initialScale = canvas.Mapper.Config.Scale;
                canvas.PanBy(48, -24);
                canvas.PanBy(48, -24);

                Assert.AreEqual(196.0, canvas.Mapper.Config.OriginX, 1e-9);
                Assert.AreEqual(202.0, canvas.Mapper.Config.OriginY, 1e-9);
                Assert.AreEqual(initialScale, canvas.Mapper.Config.Scale, 1e-9);

                GeoPoint mapped = canvas.Mapper.MachineToPixel(new GeoPoint(10, 10));
                Assert.AreEqual(100 + 40 + 96, mapped.X, 1e-9);
                Assert.AreEqual(250 - 40 - 48, mapped.Y, 1e-9);
            }
        }

        [TestMethod]
        public void ArcExactBoundsSelectionHandlesAndYFlipFalseRectangle_RenderCorrectly()
        {
            ArcShape shallow = new ArcShape
            {
                Id = "A1",
                Layer = "0",
                Color = Color.Black,
                Center = new GeoPoint(0, 0),
                Radius = 100,
                StartAngle = 85,
                EndAngle = 95
            };
            double left, bottom, right, top;
            DxfWriter.Bounds(new List<GeoShape> { shallow }, out left, out bottom, out right, out top);
            Assert.IsGreaterThan(-9.0, left);
            Assert.IsLessThan(9.0, right);
            Assert.IsGreaterThan(99.0, bottom);
            Assert.IsLessThanOrEqualTo(100.01, top);

            int handleBluePixels = 0;
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 300;
                canvas.Height = 300;
                canvas.Mapper = new CoordinateMapper(new MapConfig { OriginX = 150, OriginY = 150, Scale = 2, YFlip = true });
                ArcShape arc = new ArcShape
                {
                    Id = "A2",
                    Layer = "0",
                    Color = Color.Black,
                    Center = new GeoPoint(0, 0),
                    Radius = 40,
                    StartAngle = 0,
                    EndAngle = 90
                };
                canvas.SetShapes(new GeoShape[] { arc });
                canvas.Tool = ToolMode.Select;
                GeoPoint hitPx = canvas.Mapper.MachineToPixel(new GeoPoint(40, 0));
                canvas.PressLeft((int)Math.Round(hitPx.X), (int)Math.Round(hitPx.Y));
                canvas.ReleaseLeft((int)Math.Round(hitPx.X), (int)Math.Round(hitPx.Y));

                using (Bitmap bmp = new Bitmap(300, 300))
                {
                    canvas.DrawToBitmap(bmp, new Rectangle(0, 0, 300, 300));
                    for (int y = 0; y < 300; y++)
                    {
                        for (int x = 0; x < 300; x++)
                        {
                            Color p = bmp.GetPixel(x, y);
                            if (p.B > 200 && p.R < 80 && p.G > 100)
                            {
                                handleBluePixels++;
                            }
                        }
                    }
                }
            }
            Assert.IsGreaterThanOrEqualTo(20, handleBluePixels);

            int rectDarkPixels = 0;
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 300;
                canvas.Height = 300;
                canvas.ShowGrid = false;
                canvas.ShowAxes = false;
                canvas.Mapper = new CoordinateMapper(new MapConfig { OriginX = 50, OriginY = 50, Scale = 2, YFlip = false });
                canvas.SetShapes(new GeoShape[]
                {
                    new RectangleShape
                    {
                        Id = "R1",
                        Layer = "0",
                        Color = Color.Black,
                        Corner1 = new GeoPoint(10, 10),
                        Corner2 = new GeoPoint(60, 40)
                    }
                });
                using (Bitmap bmp = new Bitmap(300, 300))
                {
                    canvas.DrawToBitmap(bmp, new Rectangle(0, 0, 300, 300));
                    for (int y = 0; y < 300; y++)
                    {
                        for (int x = 0; x < 300; x++)
                        {
                            Color p = bmp.GetPixel(x, y);
                            if (p.R < 50 && p.G < 50 && p.B < 50)
                            {
                                rectDarkPixels++;
                            }
                        }
                    }
                }
            }
            Assert.IsGreaterThan(100, rectDarkPixels);
        }

        private static void AssertTickSpacingInRange(double step, double scale)
        {
            double px = step * scale;
            Assert.IsGreaterThanOrEqualTo(20.0, px);
            Assert.IsLessThanOrEqualTo(120.0, px);
        }

        private static int CountPreviewPixels(ToolMode mode)
        {
            using (TestCanvas canvas = new TestCanvas())
            {
                canvas.Width = 400;
                canvas.Height = 300;
                canvas.Mapper = new CoordinateMapper(new MapConfig());
                canvas.Tool = mode;
                canvas.PressLeft(120, 120);
                if (mode == ToolMode.Arc)
                {
                    canvas.PressLeft(260, 120);
                }
                canvas.PressMove(210, 210);

                using (Bitmap bmp = new Bitmap(400, 300))
                {
                    canvas.DrawToBitmap(bmp, new Rectangle(0, 0, 400, 300));
                    int count = 0;
                    for (int y = 0; y < 300; y += 2)
                    {
                        for (int x = 0; x < 400; x += 2)
                        {
                            Color p = bmp.GetPixel(x, y);
                            if (p.B > 150 && p.R < 130 && p.G > 90 && p.G < 210)
                            {
                                count++;
                            }
                        }
                    }
                    return count;
                }
            }
        }
    }
}
