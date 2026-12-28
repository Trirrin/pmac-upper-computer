using System.Linq;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class CoordinateInputPanelTests
    {
        [TestMethod]
        public void TryBuild_AllFiveShapeTypes_SucceedsAndRejectsNegativeRadius()
        {
            GeoShape shape;
            string error;

            Assert.IsTrue(CoordinateInputPanel.TryBuild(0, new double[] { 0, 0, 50, 0 }, out shape, out error));
            Assert.AreEqual(ShapeType.Line, shape.Type);

            Assert.IsTrue(CoordinateInputPanel.TryBuild(1, new double[] { 0, 0, 60, 40 }, out shape, out error));
            Assert.AreEqual(ShapeType.Rectangle, shape.Type);
            Assert.AreEqual(60.0, ((RectangleShape)shape).Width, 1e-9);

            Assert.IsTrue(CoordinateInputPanel.TryBuild(2, new double[] { 0, 0, 20 }, out shape, out error));
            Assert.AreEqual(ShapeType.Circle, shape.Type);

            Assert.IsTrue(CoordinateInputPanel.TryBuild(3, new double[] { 0, 0, 20, 0, 90 }, out shape, out error));
            Assert.AreEqual(ShapeType.Arc, shape.Type);
            Assert.AreEqual(90.0, ((ArcShape)shape).EndAngle, 1e-9);

            Assert.IsTrue(CoordinateInputPanel.TryBuild(4, new double[] { 0, 0, 60, 0, 60, 40, 0, 40 }, out shape, out error));
            Assert.AreEqual(ShapeType.Polyline, shape.Type);
            Assert.HasCount(4, ((PolylineShape)shape).Points);

            string badReason;
            Assert.IsFalse(CoordinateInputPanel.TryBuild(2, new double[] { 0, 0, -5 }, out shape, out badReason));
            Assert.IsFalse(string.IsNullOrEmpty(badReason));
        }

        [TestMethod]
        public void TryParseNumbers_SupportsCompactDotsSpacesCommasAndRejectsWrongCount()
        {
            double[] values;
            string error;

            Assert.IsTrue(CoordinateInputPanel.TryParseNumbers("12.53.12.45", 0, out values, out error));
            Assert.HasCount(4, values);
            Assert.AreEqual(12.0, values[0], 1e-9);
            Assert.AreEqual(45.0, values[3], 1e-9);

            Assert.IsTrue(CoordinateInputPanel.TryParseNumbers("12.5 34.2, 50 0", 0, out values, out error));
            Assert.HasCount(4, values);
            Assert.AreEqual(12.5, values[0], 1e-9);
            Assert.AreEqual(34.2, values[1], 1e-9);

            Assert.IsTrue(CoordinateInputPanel.TryParseNumbers("0 0 60 0 60 40", 4, out values, out error));
            Assert.HasCount(6, values);

            Assert.IsFalse(CoordinateInputPanel.TryParseNumbers("1 2 3", 0, out values, out error));
        }

        [TestMethod]
        public void ArcInputNormalization_AndNarrowSplitLayout_StayValidAndNonOverlapping()
        {
            GeoShape s1;
            GeoShape s2;
            string error;

            Assert.IsTrue(CoordinateInputPanel.TryBuild(3, new double[] { 0, 0, 20, 0, 720 }, out s1, out error));
            Assert.IsTrue(CoordinateInputPanel.TryBuild(3, new double[] { 0, 0, 20, 0, 450 }, out s2, out error));
            Assert.AreEqual(360.0, ((ArcShape)s1).EndAngle - ((ArcShape)s1).StartAngle, 1e-6);
            Assert.AreEqual(90.0, ((ArcShape)s2).EndAngle - ((ArcShape)s2).StartAngle, 1e-6);

            using (CoordinateInputPanel panel = new CoordinateInputPanel())
            {
                panel.Width = 700;
                ComboBox combo = panel.Controls.OfType<ComboBox>().First();
                Button splitButton = panel.Controls.OfType<Button>().First(btn => btn.Text == "分项");
                Button addButton = panel.Controls.OfType<Button>().First(btn => btn.Text == "添加");

                splitButton.PerformClick();
                combo.SelectedIndex = 3;

                int maxBoxRight = panel.Controls.OfType<TextBox>()
                    .Where(tb => tb.Visible)
                    .Max(tb => tb.Right);
                Assert.IsLessThanOrEqualTo(addButton.Left - 4, maxBoxRight);
            }
        }

        [TestMethod]
        public void TryBuild_Star_SucceedsAndRejectsInvalidRadiiOrPointCount()
        {
            GeoShape shape;
            string error;

            Assert.IsTrue(CoordinateInputPanel.TryBuild(5, new double[] { 10, 20, 25, 10, 5 }, out shape, out error));
            PolylineShape star5 = shape as PolylineShape;
            Assert.IsNotNull(star5);
            Assert.HasCount(11, star5.Points);
            Assert.AreEqual(10.0, star5.Points[0].X, 1e-6);
            // The numbers are read with +Y down the screen, so the tip that stands the star upright is at -Y.
            Assert.AreEqual(-5.0, star5.Points[0].Y, 1e-6);
            Assert.AreEqual(star5.Points[0].X, star5.Points[10].X, 1e-9);
            Assert.AreEqual(star5.Points[0].Y, star5.Points[10].Y, 1e-9);

            Assert.IsTrue(CoordinateInputPanel.TryBuild(5, new double[] { 0, 0, 30, 12, 6 }, out shape, out error));
            Assert.HasCount(13, ((PolylineShape)shape).Points);

            Assert.IsFalse(CoordinateInputPanel.TryBuild(5, new double[] { 0, 0, 0, 5, 5 }, out shape, out error));
            Assert.IsFalse(CoordinateInputPanel.TryBuild(5, new double[] { 0, 0, 20, 0, 5 }, out shape, out error));
            Assert.IsFalse(CoordinateInputPanel.TryBuild(5, new double[] { 0, 0, 20, 20, 5 }, out shape, out error));
            Assert.IsFalse(CoordinateInputPanel.TryBuild(5, new double[] { 0, 0, 20, 10, 2 }, out shape, out error));
            Assert.IsFalse(CoordinateInputPanel.TryBuild(5, new double[] { 0, 0, 20, 10, 4.5 }, out shape, out error));
            Assert.IsFalse(CoordinateInputPanel.TryBuild(5, new double[] { 0, 0, 20, 10, 101 }, out shape, out error));
        }

        [TestMethod]
        public void TryParseNumbers_StarCompactAndSplitLayout_FitsNarrowPanel()
        {
            double[] values;
            string error;

            Assert.IsTrue(CoordinateInputPanel.TryParseNumbers("10 20 25 10 5", 5, out values, out error));
            Assert.HasCount(5, values);
            Assert.AreEqual(25.0, values[2], 1e-9);

            Assert.IsTrue(CoordinateInputPanel.TryParseNumbers("10.20.25.10.5", 5, out values, out error));
            Assert.HasCount(5, values);

            Assert.IsFalse(CoordinateInputPanel.TryParseNumbers("10 20 25", 5, out values, out error));

            using (CoordinateInputPanel panel = new CoordinateInputPanel())
            {
                panel.Width = 700;
                ComboBox combo = panel.Controls.OfType<ComboBox>().First();
                Button splitButton = panel.Controls.OfType<Button>().First(btn => btn.Text == "分项");
                Button addButton = panel.Controls.OfType<Button>().First(btn => btn.Text == "添加");

                Assert.AreEqual("星形", combo.Items[5].ToString());
                splitButton.PerformClick();
                combo.SelectedIndex = 5;

                int maxBoxRight = panel.Controls.OfType<TextBox>()
                    .Where(tb => tb.Visible)
                    .Max(tb => tb.Right);
                Assert.IsLessThanOrEqualTo(addButton.Left - 4, maxBoxRight);
            }
        }
    }
}
