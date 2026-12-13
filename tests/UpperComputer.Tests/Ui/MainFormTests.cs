using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class MainFormTests
    {
        [TestMethod]
        public void DocumentLoad_ClearsUndoAndViewOperationsKeepDocumentClean()
        {
            using (TempDirectory temp = new TempDirectory())
            using (TestMainForm form = new TestMainForm())
            {
                string samplePath = CadTestFixtures.WriteSampleDxf(temp);

                form.Canvas.AddShapeCommand(CadTestFixtures.MakeLine(0, 0, 20, 0));
                Assert.EndsWith("*", form.Text);

                form.LoadFile(samplePath);
                Assert.IsFalse(form.Canvas.CanUndo);
                Assert.IsFalse(form.Text.EndsWith("*"));

                form.ClickMenuItem("新建");
                Assert.IsEmpty(form.Canvas.Shapes);
                Assert.IsFalse(form.Canvas.CanUndo);

                form.LoadFile(samplePath);
                form.ClickToolbarButton("适应");
                form.ClickMenuItem("放大");
                form.ClickMenuItem("缩小");
                form.ClickMenuItem("复位视图");
                form.SimulateCanvasClick();
                Assert.IsFalse(form.Text.EndsWith("*"));

                Assert.IsTrue(form.HasMenuItem("打开 CAD 图纸…"));
            }
        }

        [TestMethod]
        public void InputShortcuts_DeleteAndCtrlZ_StayInFocusedTextBox()
        {
            using (TestMainForm form = new TestMainForm())
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                form.Canvas.AddShapeCommand(CadTestFixtures.MakeLine(0, 0, 50, 0));
                form.Canvas.AddShapeCommand(CadTestFixtures.MakeLine(0, 20, 50, 20));

                TextBox inputBox = form.FocusInputTextBox();
                Assert.IsNotNull(inputBox);
                Assert.AreSame(inputBox, form.ActiveControl);

                Assert.IsFalse(form.SendCmdKey(Keys.Delete));
                Assert.IsFalse(form.SendKeyDown(Keys.Delete));
                Assert.HasCount(2, form.Canvas.Shapes);

                Assert.IsFalse(form.SendCmdKey(Keys.Control | Keys.Z));
                Assert.IsFalse(form.SendKeyDown(Keys.Control | Keys.Z));
                Assert.HasCount(2, form.Canvas.Shapes);

                form.Canvas.Focus();
                form.SendCmdKey(Keys.Delete);
                Assert.HasCount(1, form.Canvas.Shapes);

                form.SendCmdKey(Keys.Control | Keys.Z);
                Assert.HasCount(2, form.Canvas.Shapes);
            }
        }

        [TestMethod]
        public void ProductionUi_DoesNotExposeSelfTestControls()
        {
            using (TestMainForm form = new TestMainForm())
            {
                Assert.IsFalse(form.HasToolbarButton("自检"));
                Assert.IsFalse(form.HasMenuItem("自检"));
                Assert.IsFalse(form.HasTopLevelMenu("帮助"));
            }
        }

        [TestMethod]
        public void DisconnectedStartup_DisplaysNAInStatusPanel()
        {
            using (TestMainForm form = new TestMainForm())
            {
                Label posLabel = form.FindStatusValueLabel("当前坐标");
                Label homeLabel = form.FindStatusValueLabel("回零状态");

                Assert.IsNotNull(posLabel);
                Assert.IsNotNull(homeLabel);
                Assert.AreEqual("N/A", posLabel.Text);
                Assert.AreEqual("N/A", homeLabel.Text);
            }
        }
    }
}
