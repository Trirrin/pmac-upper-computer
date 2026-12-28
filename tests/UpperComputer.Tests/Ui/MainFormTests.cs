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
                Assert.AreSame(inputBox, form.GetFocusedControl());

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
                Assert.IsFalse(form.HasTopLevelMenu("运动"));
            }
        }

        [TestMethod]
        public void ConnectedStatusAndMotionPanel_UpdatesReadoutAndDrivesMotionControls()
        {
            FakePmacService service = new FakePmacService();
            service.VariableResponses["#1P #2P"] = "25000 -10500";
            service.VariableResponses["M145 M245"] = "0 0";

            using (TestMainForm form = new TestMainForm(service))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();

                Button btnHome = form.FindMotionButton("回零");
                Button btnGoZero = form.FindMotionButton("回到零点");
                Button btnStop = form.FindMotionButton("停止");
                Button[] jogPad = form.JogPad();

                Assert.IsNotNull(btnHome);
                Assert.IsNotNull(btnGoZero);
                Assert.IsNotNull(btnStop);
                Assert.IsFalse(btnHome.Enabled);
                Assert.IsFalse(btnGoZero.Enabled);
                Assert.IsFalse(btnStop.Enabled);
                foreach (Button b in jogPad)
                {
                    Assert.IsFalse(b.Enabled, b.Text);
                }

                form.ClickToolbarButton("连接");

                Label posLabel = form.FindStatusValueLabel("当前坐标");
                Label homeLabel = form.FindStatusValueLabel("回零状态");
                Assert.AreEqual("X=25.00  Y=-10.50", posLabel.Text);
                Assert.AreEqual("未回零", homeLabel.Text);
                Assert.IsTrue(btnHome.Enabled);
                Assert.IsFalse(btnGoZero.Enabled);
                Assert.IsTrue(btnStop.Enabled);
                foreach (Button b in jogPad)
                {
                    Assert.IsTrue(b.Enabled, b.Text);
                }

                btnHome.PerformClick();
                CollectionAssert.Contains(service.SentCommands, "ENABLE PLC 14");
                CollectionAssert.Contains(service.SentCommands, "P3000=1");

                btnStop.PerformClick();
                CollectionAssert.Contains(service.SentCommands, "P3000=0");
                CollectionAssert.Contains(service.SentCommands, "#1J/ #2J/");

                service.VariableResponses["M145 M245"] = "1 1";
                service.VariableResponses["I122 I222"] = "15 12";
                form.ClickToolbarButton("断开");
                form.ClickToolbarButton("连接");
                Assert.AreEqual("已回零", homeLabel.Text);
                Assert.IsFalse(btnHome.Enabled);
                Assert.IsTrue(btnGoZero.Enabled);
                Assert.IsTrue(btnStop.Enabled);

                service.SentCommands.Clear();
                btnGoZero.PerformClick();
                CollectionAssert.Contains(service.SentCommands, "I122=30 I222=30");
                CollectionAssert.Contains(service.SentCommands, "#1J=0 #2J=0");

                service.VariableResponses["#1P #2P"] = "10 -20";
                form.ClickToolbarButton("断开");
                CollectionAssert.Contains(service.SentCommands, "I122=15 I222=12");
                form.ClickToolbarButton("连接");
                Assert.IsFalse(btnGoZero.Enabled);
            }
        }

        internal static Button FindButton(Control root, string text)
        {
            foreach (Control child in root.Controls)
            {
                Button btn = child as Button;
                if (btn != null && btn.Text == text)
                {
                    return btn;
                }
                Button nested = FindButton(child, text);
                if (nested != null)
                {
                    return nested;
                }
            }
            return null;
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
    }
}
