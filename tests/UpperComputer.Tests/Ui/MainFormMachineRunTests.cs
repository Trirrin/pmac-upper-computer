using System;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class MainFormMachineRunTests
    {
        /// <summary>Main window connected to a fake controller, with a drawing loaded and the workbench open.</summary>
        private sealed class RunningApp : IDisposable
        {
            public readonly FakePmacService Pmac = new FakePmacService();
            public readonly TestMainForm MainForm;
            public readonly FakePmacController Controller;

            public RunningApp()
            {
                Controller = new FakePmacController(Pmac);
                MainForm = new TestMainForm(Pmac);
                MainForm.ShowInTaskbar = false;
                MainForm.Opacity = 0;
                MainForm.Show();
                // Loading a file leaves the document clean, so closing never asks to save.
                MainForm.LoadFile(SampleRepository.GetSamplePath("sample.dxf"));
                FakeStage.SetStage(Pmac, 5, 5);
                MainForm.ClickToolbarButton("连接");
                MainForm.ClickMenuItem("路径规划与仿真…");
            }

            public PathPlanningForm Workbench
            {
                get { return MainForm.ActivePathPlanningForm; }
            }

            /// <summary>Downloads the program and starts it from the plan's start point.</summary>
            public void StartProgram()
            {
                Workbench.InstallButton.PerformClick();
                FakeStage.SetPosition(Pmac, 0, 0);
                Workbench.MachineRunButton.PerformClick();
                Assert.IsTrue(Workbench.IsMachineMotionActive, Workbench.MachineStatusLabel.Text);
            }

            public void Dispose()
            {
                MainForm.Dispose();
            }
        }

        [TestMethod]
        public void StopButton_WhileAProgramRuns_StopsItBeforeTheJogStop()
        {
            using (RunningApp app = new RunningApp())
            {
                app.StartProgram();
                app.Pmac.SentCommands.Clear();

                MainFormTests.FindButton(app.MainForm, "停止").PerformClick();

                CollectionAssert.Contains(app.Pmac.SentCommands, "&1\\");
                CollectionAssert.Contains(app.Pmac.SentCommands, "#1J/ #2J/");
                Assert.IsLessThan(
                    app.Pmac.SentCommands.IndexOf("#1J/ #2J/"),
                    app.Pmac.SentCommands.IndexOf("&1\\"));
                Assert.IsFalse(app.Workbench.IsMachineMotionActive);
            }
        }

        [TestMethod]
        public void Disconnect_WhileAProgramRuns_StopsItFirst()
        {
            using (RunningApp app = new RunningApp())
            {
                app.StartProgram();
                app.Pmac.SentCommands.Clear();

                app.MainForm.ClickToolbarButton("断开");

                CollectionAssert.Contains(app.Pmac.SentCommands, "&1\\");
                // The stop comes first, so the rapid-speed selectors are back to what they were before the link is dropped.
                CollectionAssert.Contains(app.Pmac.SentCommands, "I190=0");
                Assert.AreEqual("0 0", app.Pmac.VariableResponses["I190 I290"]);
                Assert.IsFalse(app.Workbench.IsMachineMotionActive);
                Assert.IsFalse(app.Pmac.IsConnected);
            }
        }

        [TestMethod]
        public void ClosingTheMainWindow_WhileAProgramRuns_StopsItBeforeDisconnecting()
        {
            using (RunningApp app = new RunningApp())
            {
                app.StartProgram();
                app.Pmac.SentCommands.Clear();

                app.MainForm.Close();

                CollectionAssert.Contains(app.Pmac.SentCommands, "&1\\");
                Assert.IsFalse(app.Pmac.IsConnected);
            }
        }

        [TestMethod]
        public void MotionControls_StayLockedWhileAProgramRuns()
        {
            using (RunningApp app = new RunningApp())
            {
                Button home = MainFormTests.FindButton(app.MainForm, "回零");
                Button goZero = MainFormTests.FindButton(app.MainForm, "回到零点");
                Button manual = MainFormTests.FindButton(app.MainForm, "手动控制");
                Assert.IsTrue(goZero.Enabled);
                Assert.IsTrue(manual.Enabled);

                app.StartProgram();

                Assert.IsFalse(home.Enabled);
                Assert.IsFalse(goZero.Enabled);
                Assert.IsFalse(manual.Enabled);

                manual.PerformClick();
                Assert.IsNull(app.MainForm.ActiveJogDebugForm, "Jogging must stay closed while a motion program owns the axes.");

                FakeStage.SetPosition(app.Pmac, 5, 5);
                app.Workbench.MachineStopButton.PerformClick();

                Assert.IsTrue(manual.Enabled);
                Assert.IsTrue(goZero.Enabled);
            }
        }

        [TestMethod]
        public void OpenJogWindow_IsLockedWhileAProgramRuns()
        {
            using (RunningApp app = new RunningApp())
            {
                MainFormTests.FindButton(app.MainForm, "手动控制").PerformClick();
                JogDebugForm jog = app.MainForm.ActiveJogDebugForm;
                Assert.IsNotNull(jog);
                JogDebugFormTests.TriggerActivated(jog);

                app.StartProgram();
                app.Pmac.SentCommands.Clear();

                Assert.IsTrue(jog.JogLocked);
                JogDebugFormTests.SendCmdKey(jog, Keys.Right);
                CollectionAssert.DoesNotContain(app.Pmac.SentCommands, "#1J+");

                app.Workbench.MachineStopButton.PerformClick();

                Assert.IsFalse(jog.JogLocked);
                JogDebugFormTests.SendCmdKey(jog, Keys.Right);
                CollectionAssert.Contains(app.Pmac.SentCommands, "#1J+");
            }
        }

        [TestMethod]
        public void LockedJogWindow_IgnoresArrowKeysButStillStopsOnEscape()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            pmac.VariableResponses["I113 I114 I213 I214"] = "260000 -118000 160000 -49000";
            using (JogDebugForm form = new JogDebugForm(pmac))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                JogDebugFormTests.TriggerActivated(form);
                Assert.IsTrue(form.StageMap.KeyboardActive);

                form.JogLocked = true;

                Assert.IsFalse(form.StageMap.KeyboardActive);
                JogDebugFormTests.SendCmdKey(form, Keys.Right);
                Assert.IsEmpty(pmac.SentCommands);

                JogDebugFormTests.SendCmdKey(form, Keys.Escape);
                CollectionAssert.Contains(pmac.SentCommands, "#1J/");
            }
        }
    }
}
