using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class PathPlanningMachineTests
    {
        private static readonly Color ErrorRed = Color.FromArgb(175, 45, 45);

        private sealed class Workbench : IDisposable
        {
            public readonly FakePmacService Pmac = new FakePmacService();
            public readonly List<GeoShape> Shapes = new List<GeoShape>();
            public readonly PathPlanningForm Form;
            public FakePmacController Controller;
            public List<string> OverwritePrompts;
            private readonly TempDirectory _settings = new TempDirectory();

            public Workbench(Func<string, bool> confirmOverwrite)
            {
                Controller = new FakePmacController(Pmac);
                OverwritePrompts = new List<string>();
                Form = new PathPlanningForm(
                    delegate { return Shapes; },
                    Pmac,
                    null,
                    null,
                    message =>
                    {
                        OverwritePrompts.Add(message);
                        return confirmOverwrite(message);
                    },
                    _settings.GetPath(MachineSettingsStore.FileName));
                Form.ShowInTaskbar = false;
                Form.Opacity = 0;
                Form.Show();
                Shapes.Add(new CircleShape { Center = new GeoPoint(40, 40), Radius = 15 });
                Form.Replan();
            }

            /// <summary>Connects with the axes homed, idle, and at the plan's start point.</summary>
            public void Connect()
            {
                FakeStage.SetStage(Pmac, 0, 0);
                Form.OnConnectionChanged();
            }

            public string LastCommand
            {
                get { return Pmac.SentCommands[Pmac.SentCommands.Count - 1]; }
            }

            public void Dispose()
            {
                Form.Dispose();
                _settings.Dispose();
            }
        }

        private static void PressEscape(Form form)
        {
            MethodInfo onKeyDown = typeof(Form).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
            onKeyDown.Invoke(form, new object[] { new KeyEventArgs(Keys.Escape) });
        }

        [TestMethod]
        public void MachineBar_StaysDisabledUntilConnected_AndTheRunNeedsTheCurrentProgramInstalled()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                Assert.IsFalse(bench.Form.InstallButton.Enabled);
                Assert.IsFalse(bench.Form.MachineRunButton.Enabled);
                Assert.IsFalse(bench.Form.MachineStopButton.Enabled);
                Assert.AreEqual("尚未下载校验", bench.Form.MachineStatusLabel.Text);

                bench.Connect();
                Assert.IsTrue(bench.Form.InstallButton.Enabled);
                Assert.IsFalse(bench.Form.MachineRunButton.Enabled);

                bench.Form.InstallButton.PerformClick();
                Assert.IsTrue(bench.Form.MachineRunButton.Enabled);
                StringAssert.Contains(bench.Form.MachineStatusLabel.Text, "已下载");
                Assert.IsNotNull(bench.Controller.GetProgram(10));

                // A changed parameter makes another program; it has to be downloaded again before it may run.
                bench.Form.FeedInput.Value = bench.Form.FeedInput.Value + 1;
                Assert.IsFalse(bench.Form.MachineRunButton.Enabled);
                StringAssert.Contains(bench.Form.MachineStatusLabel.Text, "重新下载校验");
                Assert.IsTrue(bench.Form.InstallButton.Enabled);
            }
        }

        [TestMethod]
        public void Install_WhenTheSlotHoldsAnotherProgram_FollowsTheOverwriteAnswer()
        {
            bool allowOverwrite = false;
            using (Workbench bench = new Workbench(message => allowOverwrite))
            {
                bench.Connect();
                bench.Controller.SetProgram(10, "RAPID", "X 5 Y 5");

                bench.Form.InstallButton.PerformClick();
                Assert.IsFalse(bench.Form.MachineRunButton.Enabled);
                StringAssert.Contains(bench.Form.MachineStatusLabel.Text, "已取消");
                CollectionAssert.AreEqual(new[] { "RAPID", "X 5 Y 5" }, bench.Controller.GetProgram(10));
                StringAssert.Contains(bench.OverwritePrompts[0], "PROG 10 已存有其他程序（2 行）");

                allowOverwrite = true;
                bench.Form.InstallButton.PerformClick();
                Assert.HasCount(2, bench.OverwritePrompts);
                Assert.IsTrue(bench.Form.MachineRunButton.Enabled);
                Assert.IsTrue(bench.Controller.GetProgram(10).Count > 2);

                // The slot now holds this very program: no prompt, nothing entered again.
                bench.Pmac.SentCommands.Clear();
                bench.Form.InstallButton.PerformClick();
                Assert.HasCount(2, bench.OverwritePrompts);
                Assert.IsTrue(bench.Pmac.SentCommands.All(command => command.StartsWith("LIST PROG 10,", StringComparison.Ordinal)));
                StringAssert.Contains(bench.Form.MachineStatusLabel.Text, "未重新下载");
            }
        }

        [TestMethod]
        public void Install_WhenTheControllerRejectsAStatement_ShowsTheErrorAndKeepsRunDisabled()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Connect();
                bench.Controller.RejectedStatement = "ABS";

                bench.Form.InstallButton.PerformClick();

                Assert.IsFalse(bench.Form.MachineRunButton.Enabled);
                Assert.AreEqual(ErrorRed, bench.Form.MachineStatusLabel.ForeColor);
                StringAssert.Contains(bench.Form.MachineStatusLabel.Text, "ERR003");
                Assert.IsFalse(bench.Pmac.SentCommands.Contains("&1B10R"));
            }
        }

        [TestMethod]
        public void Install_WhileAnotherInstanceOfThisProgramRuns_ShowsItAndWritesNothing()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Connect();
                bench.Form.OtherInstances = delegate { return new[] { 4321 }; };

                bench.Form.InstallButton.PerformClick();

                Assert.IsFalse(bench.Form.MachineRunButton.Enabled);
                Assert.AreEqual(ErrorRed, bench.Form.MachineStatusLabel.ForeColor);
                StringAssert.Contains(bench.Form.MachineStatusLabel.Text, "PID 4321");
                Assert.IsEmpty(bench.Pmac.SentCommands);
            }
        }

        [TestMethod]
        public void Run_WhenTheAxesAreNotHomed_ShowsTheReasonAndDoesNotStart()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Connect();
                bench.Form.InstallButton.PerformClick();
                bench.Pmac.VariableResponses["M145 M245"] = "0 0";

                bench.Form.MachineRunButton.PerformClick();

                Assert.IsFalse(bench.Form.IsMachineMotionActive);
                Assert.IsFalse(bench.Pmac.SentCommands.Contains("&1B10R"));
                Assert.AreEqual("运行", bench.Form.MachineRunButton.Text);
                Assert.AreEqual(ErrorRed, bench.Form.MachineStatusLabel.ForeColor);
                StringAssert.Contains(bench.Form.MachineStatusLabel.Text, "尚未回零");
            }
        }

        [TestMethod]
        public void Run_ExecutesTheProgramAndLocksPlanningUntilStopped()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Connect();
                bench.Form.InstallButton.PerformClick();
                int stateChanges = 0;
                bench.Form.MachineStateChanged += () => stateChanges++;
                MotionPlan running = bench.Form.CurrentPlan;

                bench.Form.MachineRunButton.PerformClick();

                Assert.IsTrue(bench.Form.IsMachineMotionActive);
                Assert.AreEqual("&1B10R", bench.LastCommand);
                Assert.AreEqual("1 1", bench.Pmac.VariableResponses["I190 I290"], "Running switches the selectors to the program's rapid speed.");
                Assert.AreEqual("暂停", bench.Form.MachineRunButton.Text);
                Assert.IsTrue(bench.Form.MachineStopButton.Enabled);
                Assert.IsFalse(bench.Form.InstallButton.Enabled);
                Assert.IsFalse(bench.Form.PlayButton.Enabled);
                Assert.IsFalse(bench.Form.PlanInputs.Enabled);
                Assert.AreEqual(1, stateChanges);

                // Planning inputs stay inert while the controller runs the plan they describe.
                bench.Form.ModeCombo.SelectedIndex = 3;
                Assert.AreSame(running, bench.Form.CurrentPlan);

                bench.Form.MachineRunButton.PerformClick();
                Assert.AreEqual("&1H", bench.LastCommand);
                Assert.AreEqual("继续", bench.Form.MachineRunButton.Text);

                bench.Form.MachineRunButton.PerformClick();
                Assert.AreEqual("&1R", bench.LastCommand);
                Assert.AreEqual("暂停", bench.Form.MachineRunButton.Text);

                bench.Form.MachineStopButton.PerformClick();
                List<string> commands = bench.Pmac.SentCommands;
                int abort = commands.IndexOf("&1A");
                Assert.AreEqual("&1\\", commands[abort - 1]);
                CollectionAssert.AreEqual(new[] { "I190=0", "I290=0" }, commands.Skip(abort + 1).ToList());
                Assert.AreEqual("0 0", bench.Pmac.VariableResponses["I190 I290"]);
                Assert.IsFalse(bench.Form.IsMachineMotionActive);
                Assert.AreEqual("运行", bench.Form.MachineRunButton.Text);
                Assert.IsFalse(bench.Form.MachineStopButton.Enabled);
                Assert.IsTrue(bench.Form.PlayButton.Enabled);
                Assert.IsTrue(bench.Form.PlanInputs.Enabled);
                Assert.AreEqual(2, stateChanges);

                // The parameter change made during the run takes effect once the run has ended.
                Assert.AreNotSame(running, bench.Form.CurrentPlan);
            }
        }

        [TestMethod]
        public void ClosingTheWorkbench_WhileRunning_StopsTheProgram()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Connect();
                bench.Form.InstallButton.PerformClick();
                bench.Form.MachineRunButton.PerformClick();

                bench.Form.Close();

                CollectionAssert.Contains(bench.Pmac.SentCommands, "&1\\");
                CollectionAssert.Contains(bench.Pmac.SentCommands, "&1A");
                Assert.AreEqual("0 0", bench.Pmac.VariableResponses["I190 I290"]);
                Assert.IsFalse(bench.Form.IsMachineMotionActive);
            }
        }

        [TestMethod]
        public void Stop_WhenASelectorCannotBeRestored_ShowsInRedWhatToRestoreByHand()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Connect();
                bench.Form.InstallButton.PerformClick();
                bench.Form.MachineRunButton.PerformClick();
                Assert.AreEqual("1 1", bench.Pmac.VariableResponses["I190 I290"]);
                bench.Pmac.RejectedCommands.Add("I190=0");

                bench.Form.MachineStopButton.PerformClick();

                Assert.IsFalse(bench.Form.IsMachineMotionActive);
                Assert.AreEqual("1 0", bench.Pmac.VariableResponses["I190 I290"], "I290 is written back; I190 is the one the controller refused.");
                Assert.AreEqual(ErrorRed, bench.Form.MachineStatusLabel.ForeColor);
                StringAssert.Contains(bench.Form.MachineStatusLabel.Text, "I190=0 I290=0");
            }
        }

        [TestMethod]
        public void Escape_WhileRunning_StopsTheProgram()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Connect();
                bench.Form.InstallButton.PerformClick();
                bench.Form.MachineRunButton.PerformClick();

                PressEscape(bench.Form);

                CollectionAssert.Contains(bench.Pmac.SentCommands, "&1\\");
                Assert.IsFalse(bench.Form.IsMachineMotionActive);

                PressEscape(bench.Form);
                Assert.AreEqual(1, bench.Pmac.SentCommands.Count(c => c == "&1\\"));
            }
        }
    }
}
