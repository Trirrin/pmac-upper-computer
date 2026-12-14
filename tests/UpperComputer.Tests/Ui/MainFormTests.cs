using System.Collections.Generic;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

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

        [TestMethod]
        public void DrawingTools_StarAndFreehand_SelectableFromToolbarAndEditMenu()
        {
            using (TestMainForm form = new TestMainForm())
            {
                Assert.IsTrue(form.HasToolbarButton("星形"));
                Assert.IsTrue(form.HasToolbarButton("自由曲线"));
                Assert.IsTrue(form.HasMenuItem("星形工具"));
                Assert.IsTrue(form.HasMenuItem("自由曲线工具"));

                form.ClickToolbarButton("星形");
                Assert.AreEqual(ToolMode.Star, form.Canvas.Tool);
                Assert.IsTrue(form.IsToolbarButtonChecked("星形"));
                Assert.IsTrue(form.IsMenuItemChecked("星形工具"));
                Assert.IsFalse(form.IsToolbarButtonChecked("选择"));

                form.ClickToolbarButton("自由曲线");
                Assert.AreEqual(ToolMode.Freehand, form.Canvas.Tool);
                Assert.IsTrue(form.IsToolbarButtonChecked("自由曲线"));
                Assert.IsTrue(form.IsMenuItemChecked("自由曲线工具"));
                Assert.IsFalse(form.IsToolbarButtonChecked("星形"));

                form.ClickMenuItem("星形工具");
                Assert.AreEqual(ToolMode.Star, form.Canvas.Tool);
                Assert.IsTrue(form.IsToolbarButtonChecked("星形"));

                form.ClickMenuItem("自由曲线工具");
                Assert.AreEqual(ToolMode.Freehand, form.Canvas.Tool);
                Assert.IsTrue(form.IsToolbarButtonChecked("自由曲线"));
            }
        }

        [TestMethod]
        public void MotionMenuItems_RemainDisabledEvenAfterConnect()
        {
            StubConnectedPmacService stub = new StubConnectedPmacService();
            using (TestMainForm form = new TestMainForm(stub))
            {
                IList<ToolStripMenuItem> motionItems = form.GetDropDownMenuItems("运动");
                Assert.HasCount(4, motionItems);
                foreach (ToolStripMenuItem item in motionItems)
                {
                    Assert.IsFalse(item.Enabled, "Motion menu item should stay disabled before connect: " + item.Text);
                }

                form.ClickToolbarButton("连接");
                Assert.IsTrue(stub.IsConnected);
                Assert.IsFalse(form.IsToolbarButtonEnabled("连接"));
                Assert.IsTrue(form.IsToolbarButtonEnabled("断开"));

                foreach (ToolStripMenuItem item in motionItems)
                {
                    Assert.IsFalse(item.Enabled, "Unimplemented motion menu item must remain disabled after connect: " + item.Text);
                }
            }
        }

        private sealed class StubConnectedPmacService : IPmacService
        {
            public bool IsConnected { get; private set; }

            public bool Connect()
            {
                IsConnected = true;
                return true;
            }

            public void Disconnect()
            {
                IsConnected = false;
            }

            public string SendCommand(string command)
            {
                return string.Empty;
            }

            public string ReadVariable(string variable)
            {
                return string.Empty;
            }

            public MachineStatus GetStatus()
            {
                return new MachineStatus
                {
                    ConnectionText = IsConnected ? "PcommServer 已连接" : "未连接"
                };
            }
        }
    }
}
