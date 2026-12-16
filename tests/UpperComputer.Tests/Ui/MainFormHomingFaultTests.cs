using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class MainFormHomingFaultTests
    {
        private static readonly Color FaultRed = Color.FromArgb(175, 45, 45);
        private const string ZPhaseLost = "916 X 轴在精搜距离内未找到 Z 相索引脉冲";
        private const string HomeNotFound = "913 X 轴在搜索距离内未找到 HOME 开关";

        /// <summary>Main window connected to a controller whose homing PLC answers P3000 as the test tells it to.</summary>
        private sealed class HomingApp : IDisposable
        {
            public readonly FakePmacService Pmac = new FakePmacService();
            public readonly TestMainForm MainForm;

            public HomingApp(string homingState)
            {
                Pmac.VariableResponses["#1P #2P"] = "0 0";
                Pmac.VariableResponses["M145 M245"] = "0 0";
                Pmac.VariableResponses["P3000"] = homingState;
                MainForm = new TestMainForm(Pmac);
                MainForm.ShowInTaskbar = false;
                MainForm.Opacity = 0;
                MainForm.Show();
                MainForm.ClickToolbarButton("连接");
            }

            public Label FaultLabel
            {
                get { return MainForm.FindStatusValueLabel("回零故障"); }
            }

            public string CanvasNotice
            {
                get { return MainForm.Canvas.Notice; }
            }

            /// <summary>Only the PLC writes P3000, so the test sets what the next poll reads.</summary>
            public void PlcAnswers(string homingState)
            {
                Pmac.VariableResponses["P3000"] = homingState;
            }

            public void Dispose()
            {
                MainForm.Dispose();
            }
        }

        [TestMethod]
        public void DisconnectedStartup_ShowsNAForTheFault()
        {
            using (TestMainForm form = new TestMainForm())
            {
                Label fault = form.FindStatusValueLabel("回零故障");

                Assert.IsNotNull(fault);
                Assert.AreEqual("N/A", fault.Text);
                Assert.AreEqual(SystemColors.ControlText, fault.ForeColor);
            }
        }

        [TestMethod]
        public void FaultLatchedOnTheController_IsShownWithItsReason_AndClearsWhenThePlcStateLeavesIt()
        {
            using (HomingApp app = new HomingApp("916"))
            {
                Label fault = app.FaultLabel;

                Assert.IsNotNull(fault);
                Assert.AreEqual(ZPhaseLost, fault.Text);
                Assert.AreEqual(FaultRed, fault.ForeColor);
                Assert.IsFalse(app.CanvasNotice.StartsWith("回零故障"),
                    "a fault latched before this window started a cycle is not news");

                // 停止 writes P3000=0, which is how the PLC clears a latched fault.
                MainFormTests.FindButton(app.MainForm, "停止").PerformClick();
                CollectionAssert.Contains(app.Pmac.SentCommands, "P3000=0");
                app.PlcAnswers("0");
                app.MainForm.TickStatusTimer();

                Assert.AreEqual("无", fault.Text);
                Assert.AreEqual(SystemColors.ControlText, fault.ForeColor);
            }
        }

        [TestMethod]
        [DataRow("901", "901 X 轴放大器未使能，回零未启动")]
        [DataRow("904", "904 运动轴尚未停止，回零未启动")]
        [DataRow("912", "912 X 轴碰到 PLIM，或反向后再次碰到 MLIM")]
        [DataRow("923", "923 Y 轴在搜索距离内未找到 HOME 开关")]
        [DataRow("940", "940 操作员中止了回零")]
        [DataRow("941", "941 回零途中运动轴被其他 PLC 占用")]
        [DataRow("995", "995 未知故障码")]
        public void HomingStartedHere_Fails_TheReasonIsAnnouncedAndKept(string homingState, string reason)
        {
            using (HomingApp app = new HomingApp("0"))
            {
                MainFormTests.FindButton(app.MainForm, "回零").PerformClick();
                Assert.AreEqual("已启动回零", app.CanvasNotice);

                app.PlcAnswers(homingState);
                app.MainForm.TickStatusTimer();

                Assert.AreEqual("回零故障 " + reason, app.CanvasNotice);
                Assert.AreEqual(reason, app.FaultLabel.Text);
                Assert.AreEqual(FaultRed, app.FaultLabel.ForeColor);
            }
        }

        [TestMethod]
        public void AnnouncedFault_IsNotAnnouncedAgainWhileItStaysLatched()
        {
            using (HomingApp app = new HomingApp("0"))
            {
                MainFormTests.FindButton(app.MainForm, "回零").PerformClick();
                app.PlcAnswers("913");
                app.MainForm.TickStatusTimer();

                // The notice expires after three seconds; the ticks after that must not bring it back.
                for (int tick = 0; tick < 31; tick++)
                {
                    app.MainForm.TickStatusTimer();
                }

                Assert.AreEqual(string.Empty, app.CanvasNotice);
                Assert.AreEqual(HomeNotFound, app.FaultLabel.Text);
            }
        }

        [TestMethod]
        public void HomingStartedHere_WaitsForThePlcToReportHowTheCycleEnds()
        {
            using (HomingApp app = new HomingApp("0"))
            {
                MainFormTests.FindButton(app.MainForm, "回零").PerformClick();

                // The PLC picks the start up on a later scan, so P3000 can still read 1, or already 10, when polled.
                app.PlcAnswers("1");
                app.MainForm.TickStatusTimer();
                app.PlcAnswers("10");
                app.MainForm.TickStatusTimer();

                Assert.AreEqual("无", app.FaultLabel.Text);
                Assert.AreEqual("已启动回零", app.CanvasNotice);

                app.PlcAnswers("913");
                app.MainForm.TickStatusTimer();

                Assert.AreEqual("回零故障 " + HomeNotFound, app.CanvasNotice);
            }
        }

        [TestMethod]
        public void NewCycle_GivesWayToTheFaultOfTheCycleBefore_AndCompletionAnnouncesNothing()
        {
            using (HomingApp app = new HomingApp("913"))
            {
                Assert.AreEqual(HomeNotFound, app.FaultLabel.Text);

                MainFormTests.FindButton(app.MainForm, "回零").PerformClick();
                app.PlcAnswers("10");
                app.MainForm.TickStatusTimer();
                Assert.AreEqual("无", app.FaultLabel.Text);

                app.PlcAnswers("100");
                app.MainForm.TickStatusTimer();

                Assert.AreEqual("无", app.FaultLabel.Text);
                Assert.AreEqual("已启动回零", app.CanvasNotice);
            }
        }

        [TestMethod]
        public void Disconnect_ShowsNAForTheFault()
        {
            using (HomingApp app = new HomingApp("916"))
            {
                Assert.AreEqual(ZPhaseLost, app.FaultLabel.Text);

                app.MainForm.ClickToolbarButton("断开");

                Assert.AreEqual("N/A", app.FaultLabel.Text);
                Assert.AreEqual(SystemColors.ControlText, app.FaultLabel.ForeColor);
            }
        }

        [TestMethod]
        public void HomingStartedHere_BeforeADisconnect_IsShownAfterReconnectingButNotAnnounced()
        {
            using (HomingApp app = new HomingApp("0"))
            {
                MainFormTests.FindButton(app.MainForm, "回零").PerformClick();
                app.MainForm.ClickToolbarButton("断开");
                app.PlcAnswers("916");
                app.MainForm.ClickToolbarButton("连接");

                Assert.AreEqual(ZPhaseLost, app.FaultLabel.Text);
                Assert.AreEqual("已启动回零", app.CanvasNotice);
            }
        }

        [TestMethod]
        public void UnreadableHomingState_KeepsWhatWasLastRead()
        {
            using (HomingApp app = new HomingApp("913"))
            {
                Label fault = app.FaultLabel;
                Assert.AreEqual(HomeNotFound, fault.Text);

                app.PlcAnswers(string.Empty);
                app.MainForm.TickStatusTimer();

                Assert.AreEqual(HomeNotFound, fault.Text);
                Assert.AreEqual(FaultRed, fault.ForeColor);
            }
        }

        [TestMethod]
        public void FaultRow_LeavesTheRowsBelowItWhole_AndEveryReasonFitsInTheLabel()
        {
            using (TestMainForm form = new TestMainForm())
            {
                List<Label> rows = ((GroupBox)form.FindStatusValueLabel("回零故障").Parent).Controls.OfType<Label>().ToList();
                int faultTitle = rows.FindIndex(label => label.Text == "回零故障");
                Label fault = rows[faultTitle + 1];
                Label nextTitle = rows[faultTitle + 2];

                Assert.AreEqual("图元数量", nextTitle.Text);
                Assert.IsFalse(fault.AutoSize);
                Assert.IsLessThanOrEqualTo(nextTitle.Top, fault.Bottom);
                Assert.IsLessThanOrEqualTo(
                    ((GroupBox)fault.Parent).ClientSize.Height,
                    rows[rows.Count - 1].Bottom);

                for (int code = 0; code < 100; code++)
                {
                    Size needed = TextRenderer.MeasureText(
                        (900 + code) + " " + PmacHomingCycle.DescribeFault(code),
                        fault.Font,
                        new Size(fault.Width, int.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);

                    Assert.IsLessThanOrEqualTo(fault.Height, needed.Height, "fault " + code);
                }
            }
        }
    }
}
