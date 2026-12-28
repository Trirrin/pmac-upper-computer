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
            }

            public PathPlanningPane Workbench
            {
                get { return MainForm.ActivePathPlanningPane; }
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

                app.MainForm.FindMotionButton("停止").PerformClick();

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
                CollectionAssert.Contains(app.Pmac.SentCommands, "&1A");
                // The rapid-speed selectors are written back before the link is dropped.
                Assert.AreEqual("0 0", app.Pmac.VariableResponses["I190 I290"]);
                Assert.IsFalse(app.Workbench.IsMachineMotionActive);
                Assert.IsFalse(app.Pmac.IsConnected);
            }
        }

        [TestMethod]
        public void MotionControls_StayLockedWhileAProgramRuns()
        {
            using (RunningApp app = new RunningApp())
            {
                Button home = app.MainForm.FindMotionButton("回零");
                Button goZero = app.MainForm.FindMotionButton("回到零点");
                Button[] jogPad = app.MainForm.JogPad();
                Assert.IsTrue(goZero.Enabled);
                foreach (Button b in jogPad)
                {
                    Assert.IsTrue(b.Enabled, b.Text);
                }

                app.StartProgram();

                Assert.IsFalse(home.Enabled);
                Assert.IsFalse(goZero.Enabled);
                foreach (Button b in jogPad)
                {
                    Assert.IsFalse(b.Enabled, b.Text);
                }

                // Even a press that reaches the handler must not move an axis the program owns.
                app.Pmac.SentCommands.Clear();
                app.MainForm.PressJogButton(UpperComputer.Services.JogKey.Right);
                CollectionAssert.DoesNotContain(app.Pmac.SentCommands, "#1J+");

                FakeStage.SetPosition(app.Pmac, 5, 5);
                app.Workbench.MachineStopButton.PerformClick();

                Assert.IsTrue(goZero.Enabled);
                foreach (Button b in jogPad)
                {
                    Assert.IsTrue(b.Enabled, b.Text);
                }
            }
        }

    }
}
