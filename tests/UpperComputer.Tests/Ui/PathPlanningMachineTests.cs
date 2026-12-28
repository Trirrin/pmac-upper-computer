using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class PathPlanningMachineTests
    {
        private static readonly Color ErrorRed = Color.FromArgb(175, 45, 45);

        // The Clipper's servo interrupt of 0.443 ms (I10 = 3713991): I5049 of them pass between two gathered samples.
        private const double ServoMs = 3713991.0 / 8388608.0;

        private sealed class Workbench : IDisposable
        {
            public readonly FakePmacService Pmac = new FakePmacService();
            public readonly List<GeoShape> Shapes = new List<GeoShape>();
            public readonly PathPlanningPane Form;
            public readonly PaneHost Host;
            /// <summary>The shared canvas the main window would host inside the pane; overlays render here.</summary>
            public readonly CanvasPanel Canvas = new CanvasPanel { Mapper = new CoordinateMapper(new MapConfig()) };
            public FakePmacController Controller;
            public List<string> OverwritePrompts;
            public long NowMs;
            private readonly TempDirectory _settings = new TempDirectory();

            public Workbench(Func<string, bool> confirmOverwrite)
            {
                Controller = new FakePmacController(Pmac);
                OverwritePrompts = new List<string>();
                // The canvas goes into the pane the way MainForm puts it there, so the overlay is wired
                // through the production path and the green/dark path assertions read what it draws.
                Form = new PathPlanningPane(
                    delegate { return Shapes; },
                    Pmac,
                    Canvas,
                    null,
                    message =>
                    {
                        OverwritePrompts.Add(message);
                        return confirmOverwrite(message);
                    },
                    _settings.GetPath(MachineSettingsStore.FileName),
                    () => NowMs);
                Host = new PaneHost(Form);
                Canvas.Dock = DockStyle.Fill;
                Form.CanvasHost.Controls.Add(Canvas);
                Shapes.Add(new CircleShape { Center = new GeoPoint(40, 40), Radius = 15 });
                Form.Replan();
                // The overlay draws where the shapes are; fit the view so it lands inside the canvas.
                Canvas.Shapes.AddRange(Shapes);
                Canvas.FitToView();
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

            public double TotalTimeMs
            {
                get
                {
                    IReadOnlyList<TrajectorySample> samples = Form.CurrentPlan.SimulatedTrajectory;
                    return samples[samples.Count - 1].TimeMs;
                }
            }

            /// <summary>The sampling period the controller was given for the run, in milliseconds.</summary>
            public double SamplePeriodMs
            {
                get { return int.Parse(Controller.GatherSetting("I5049"), CultureInfo.InvariantCulture) * ServoMs; }
            }

            /// <summary>Plan time up to which the controller has been given gathered samples.</summary>
            public double GatheredUntilMs { get; private set; }

            /// <summary>Downloads the program and starts it from the plan's start point.</summary>
            public void StartProgram()
            {
                Form.InstallButton.PerformClick();
                Assert.IsTrue(Form.MachineRunButton.Enabled, Form.MachineStatusLabel.Text);
                Form.MachineRunButton.PerformClick();
                Assert.IsTrue(Form.IsMachineMotionActive, Form.MachineStatusLabel.Text);
                GatheredUntilMs = 0;

                // The controller takes its first sample where the axes are when gathering starts.
                IReadOnlyList<TrajectorySample> samples = Form.CurrentPlan.SimulatedTrajectory;
                Controller.AddGatheredSample(samples[0].XMm, samples[0].YMm, samples[0].XMm, samples[0].YMm);
            }

            /// <summary>
            /// Puts the axes where the plan has them at planTimeMs and runs one machine-timer tick. Before
            /// that the controller has gathered the plan's positions up to the clock's time, each offset
            /// from the plan by what the axes are to have got wrong.
            /// </summary>
            public void AdvanceTo(double planTimeMs, double offsetXMm = 0.0, double offsetYMm = 0.0)
            {
                IReadOnlyList<TrajectorySample> samples = Form.CurrentPlan.SimulatedTrajectory;
                TrajectorySample sample = samples[0];
                for (int i = 1; i < samples.Count && samples[i].TimeMs <= planTimeMs; i++)
                {
                    sample = samples[i];
                }
                FakeStage.SetPosition(Pmac, sample.XMm, sample.YMm);
                FakeStage.SetMoving(Pmac, planTimeMs < TotalTimeMs);
                NowMs = (long)Math.Round(planTimeMs);
                double periodMs = SamplePeriodMs;
                while (GatheredUntilMs + periodMs <= NowMs)
                {
                    GatheredUntilMs += periodMs;
                    TrajectorySample gathered = samples[0];
                    for (int i = 1; i < samples.Count && samples[i].TimeMs <= GatheredUntilMs; i++)
                    {
                        gathered = samples[i];
                    }
                    Controller.AddGatheredSample(gathered.XMm + offsetXMm, gathered.YMm + offsetYMm, gathered.XMm, gathered.YMm);
                }
                Form.PollMachine();
            }

            /// <summary>Runs the plan to its end on the model's schedule.</summary>
            public void RunToTheEnd(double offsetXMm = 0.0, double offsetYMm = 0.0)
            {
                for (double t = 100; t < TotalTimeMs; t += 100)
                {
                    AdvanceTo(t, offsetXMm, offsetYMm);
                }
                AdvanceTo(TotalTimeMs + 200, offsetXMm, offsetYMm);
            }

            public void Dispose()
            {
                Host.Dispose();
                _settings.Dispose();
            }
        }

        // Esc moved to ProcessCmdKey when the workbench became a UserControl: a UserControl has no
        // KeyPreview, so the command-key pass is the reliable interception point.
        private static bool PressEscape(ContainerControl control)
        {
            MethodInfo processCmdKey = typeof(Control).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic);
            Message msg = new Message
            {
                HWnd = control.ActiveControl != null ? control.ActiveControl.Handle : control.Handle,
                Msg = 0x0100, // WM_KEYDOWN
                WParam = (IntPtr)Keys.Escape
            };
            object[] args = { msg, Keys.Escape };
            return (bool)processCmdKey.Invoke(control, args);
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
                List<string> commands = bench.Pmac.SentCommands;
                Assert.AreEqual("ENDGATHER", commands[0], "A gather buffer would hold memory the program needs.");
                Assert.AreEqual("DELETE GATHER", commands[1]);
                Assert.AreEqual("CLOSE", commands[2], "What a streamed run left open would keep the commands that follow.");
                Assert.AreEqual("&1 DELETE ROT", commands[3]);
                Assert.IsTrue(commands.Skip(4).All(command => command.StartsWith("LIST PROG 10,", StringComparison.Ordinal)));
                StringAssert.Contains(bench.Form.MachineStatusLabel.Text, "未重新下载");
            }
        }

        [TestMethod]
        public void MeasuredTab_HasNothingToShowUntilARunHasEnded()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                Assert.AreEqual(4, bench.Form.Tabs.TabPages.Count);
                Assert.AreEqual("实机对比", bench.Form.Tabs.TabPages[3].Text);
                Assert.IsNull(bench.Form.MachineReport);
                Assert.AreEqual(0, bench.Form.MachineComparisonGrid.Rows.Count);
                Assert.IsFalse(bench.Form.ExportMachineCsvButton.Enabled);
                StringAssert.Contains(bench.Form.RunInfoLabel.Text, "尚无实机轨迹");
                Assert.AreEqual(string.Empty, bench.Form.SamplingLabel.Text);
                Assert.AreEqual(string.Empty, bench.Form.WorstDeviationLabel.Text);
                Assert.IsNull(bench.Form.Overlay.MeasuredTrajectory);

                bench.Connect();
                bench.StartProgram();

                Assert.IsNull(bench.Form.MachineReport, "The record is sealed when the run ends.");
                Assert.IsNull(bench.Form.Overlay.MeasuredTrajectory);
                Assert.IsTrue(bench.Controller.IsGathering);

                FakeStage.SetMoving(bench.Pmac, false);
                bench.Form.MachineStopButton.PerformClick();

                Assert.IsNotNull(bench.Form.MachineReport, bench.Form.MachineStatusLabel.Text);
                Assert.IsFalse(bench.Form.MachineReport.Record.CompletedNormally);
                StringAssert.Contains(bench.Form.RunInfoLabel.Text, "提前结束");
                Assert.IsFalse(bench.Controller.IsGathering);
                Assert.AreEqual(0, bench.Controller.GatherBufferWords);
                Assert.AreEqual("$8000A5", bench.Controller.GatherSetting("I5001"));
            }
        }

        [TestMethod]
        public void Run_RecordsWhatTheControllerGathered_AndSetsItAgainstThePlan()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Shapes.Clear();
                bench.Shapes.Add(new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(60, 0) });
                bench.Form.Replan();
                bench.Connect();

                // The axes ran 0.04 mm beside the line.
                bench.StartProgram();
                bench.RunToTheEnd(0, 0.04);

                MachineTrajectoryReport report = bench.Form.MachineReport;
                Assert.IsNotNull(report, bench.Form.MachineStatusLabel.Text);
                Assert.IsTrue(report.Record.CompletedNormally);
                Assert.AreNotEqual(ErrorRed, bench.Form.MachineStatusLabel.ForeColor);
                Assert.AreEqual(0.04, report.Overall.MaxErrorMm, 1e-6);
                Assert.AreEqual(0.04, report.Overall.MeanErrorMm, 1e-6);
                Assert.AreEqual(0.04, report.Overall.P95ErrorMm, 1e-6);
                Assert.AreEqual(0.04, report.FollowingError.MaxErrorMm, 1e-9, "The axes ran beside the command by the offset.");
                Assert.IsGreaterThan(100, report.Overall.CuttingSampleCount);
                Assert.AreEqual(0, report.OnArcs.CuttingSampleCount);
                Assert.IsFalse(bench.Controller.IsGathering);
                Assert.AreEqual("$8000A5", bench.Controller.GatherSetting("I5001"));

                DataGridView grid = bench.Form.MachineComparisonGrid;
                Assert.HasCount(4, grid.Rows);
                Assert.AreEqual("加工全程", grid.Rows[0].Cells[0].Value);
                Assert.AreEqual(report.Overall.CuttingSampleCount, grid.Rows[0].Cells[1].Value);
                Assert.AreEqual("0.04", grid.Rows[0].Cells[2].Value);
                Assert.AreEqual("直线段", grid.Rows[1].Cells[0].Value);
                Assert.AreEqual("圆弧段", grid.Rows[2].Cells[0].Value);
                StringAssert.Contains((string)grid.Rows[3].Cells[0].Value, "跟随误差");

                StringAssert.Contains(bench.Form.RunInfoLabel.Text, "运行完成");
                StringAssert.Contains(bench.Form.RunInfoLabel.Text, "PROG 10");
                StringAssert.Contains(bench.Form.SamplingLabel.Text, string.Format(CultureInfo.InvariantCulture, "采样 {0} 点，周期 {1:0.###} ms", report.Record.Samples.Count, report.Record.SamplePeriodMs));
                StringAssert.Contains(bench.Form.SamplingLabel.Text, "空移");
                StringAssert.Contains(bench.Form.WorstDeviationLabel.Text, "最大偏差 0.04 mm");
                StringAssert.Contains(bench.Form.WorstDeviationLabel.Text, "直线");
                Assert.IsTrue(bench.Form.ExportMachineCsvButton.Enabled);

                Assert.AreSame(report.Record.Samples, bench.Form.Overlay.MeasuredTrajectory);
                Assert.AreSame(report.Deviations, bench.Form.MachineComparisonChart.MeasuredDeviations);
                Assert.AreSame(report.Record.Plan, bench.Form.MachineComparisonChart.Plan);
                PathPlanningPaneTests.RenderControlToBitmap(bench.Canvas);
                PathPlanningPaneTests.RenderControlToBitmap(bench.Form.MachineComparisonChart);
            }
        }

        [TestMethod]
        public void StreamCheckBox_MakesTheWorkbenchRunTheProgramFromTheRotaryBuffer_AndSaysSoInTheMeasuredTab()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                Assert.IsFalse(bench.Form.StreamCheckBox.Checked, "Off, a program goes to its PROG unless that cannot hold it.");
                bench.Connect();
                bench.Form.StreamCheckBox.Checked = true;

                bench.StartProgram();

                Assert.IsTrue(bench.Controller.IsRotaryProgramLive(1));
                Assert.IsNull(bench.Controller.GetProgram(10), "No PROG was written.");
                StringAssert.Contains(bench.Form.MachineStatusLabel.Text, "已送入 ", "The label says how far the program has been sent.");
                Assert.IsFalse(bench.Form.StreamCheckBox.Enabled, "The choice is fixed while the program runs.");

                // Once every line is sent the buffer is closed, and the label says so at the next poll.
                bench.AdvanceTo(100);
                Assert.IsFalse(bench.Controller.IsRotaryOpen);
                Assert.AreEqual("流式程序运行中", bench.Form.MachineStatusLabel.Text);

                bench.RunToTheEnd();

                MachineTrajectoryReport report = bench.Form.MachineReport;
                Assert.IsNotNull(report, bench.Form.MachineStatusLabel.Text);
                Assert.IsTrue(report.Record.IsStreamed);
                StringAssert.Contains(bench.Form.RunInfoLabel.Text, "流式下发");
                Assert.IsFalse(bench.Form.RunInfoLabel.Text.Contains("PROG"), bench.Form.RunInfoLabel.Text);
                Assert.AreEqual(0, bench.Controller.RotaryWords(1));
                Assert.IsFalse(bench.Controller.IsGathering);
            }
        }

        [TestMethod]
        public void Replanning_KeepsTheRecordOfTheLastRun_ButTakesItsPathOffThePlanOnScreen()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Connect();
                bench.StartProgram();
                bench.RunToTheEnd();
                MachineTrajectoryReport report = bench.Form.MachineReport;
                Assert.IsNotNull(report, bench.Form.MachineStatusLabel.Text);
                MotionPlan ran = report.Record.Plan;

                bench.Form.FeedInput.Value = bench.Form.FeedInput.Value + 1;

                Assert.AreSame(report, bench.Form.MachineReport);
                Assert.AreNotSame(ran, bench.Form.CurrentPlan);
                Assert.IsNull(bench.Form.Overlay.MeasuredTrajectory);
                Assert.AreSame(ran, bench.Form.MachineComparisonChart.Plan, "The chart keeps showing the plan that was run.");
                StringAssert.Contains(bench.Form.RunInfoLabel.Text, "当前规划已变更");
                Assert.IsTrue(bench.Form.ExportMachineCsvButton.Enabled);
            }
        }

        [TestMethod]
        public void MeasuredPath_IsDrawnOnTheCanvasOnlyWhileTheCheckBoxIsSet()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Connect();
                bench.StartProgram();
                bench.RunToTheEnd();
                MachineTrajectoryReport report = bench.Form.MachineReport;
                Assert.IsNotNull(report, bench.Form.MachineStatusLabel.Text);
                Assert.AreSame(report.Record.Samples, bench.Form.Overlay.MeasuredTrajectory);

                bench.Form.MeasuredOverlayCheckBox.Checked = false;
                Assert.IsNull(bench.Form.Overlay.MeasuredTrajectory);

                bench.Form.MeasuredOverlayCheckBox.Checked = true;
                Assert.AreSame(report.Record.Samples, bench.Form.Overlay.MeasuredTrajectory);
            }
        }

        [TestMethod]
        public void Canvas_ShowsInGreenHowFarTheAxesHaveGotAlongThePlan_AndKeepsItWhereTheyStopped()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                List<TrajectorySample> cutting = bench.Form.CurrentPlan.SimulatedTrajectory.Where(s => !s.IsRapid).ToList();
                TrajectorySample quarter = cutting[cutting.Count / 4];
                TrajectorySample threeQuarters = cutting[cutting.Count * 3 / 4];
                WorkspaceTransform transform = bench.Form.CurrentPlan.Transform;

                bench.Connect();
                bench.StartProgram();
                PathPlanningPaneTests.AssertPathColour(bench.Canvas, transform, quarter, false, "The program has just started.");

                bench.AdvanceTo(cutting[cutting.Count / 2].TimeMs);
                PathPlanningPaneTests.AssertPathColour(bench.Canvas, transform, quarter, true, "The axes are half way along the plan.");
                PathPlanningPaneTests.AssertPathColour(bench.Canvas, transform, threeQuarters, false, "The axes are half way along the plan.");

                FakeStage.SetMoving(bench.Pmac, false);
                bench.Form.MachineStopButton.PerformClick();
                Assert.IsFalse(bench.Form.IsMachineMotionActive, bench.Form.MachineStatusLabel.Text);
                PathPlanningPaneTests.AssertPathColour(bench.Canvas, transform, quarter, true, "The program stopped half way.");
                PathPlanningPaneTests.AssertPathColour(bench.Canvas, transform, threeQuarters, false, "The program stopped half way.");
            }
        }

        [TestMethod]
        public void Canvas_ShowsTheWholePathInGreenOnceARunHasEnded()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Connect();
                bench.StartProgram();
                bench.RunToTheEnd();
                MachineTrajectoryReport report = bench.Form.MachineReport;
                Assert.IsNotNull(report, bench.Form.MachineStatusLabel.Text);
                Assert.IsTrue(report.Record.CompletedNormally);

                List<TrajectorySample> cutting = bench.Form.CurrentPlan.SimulatedTrajectory.Where(s => !s.IsRapid).ToList();
                WorkspaceTransform transform = bench.Form.CurrentPlan.Transform;
                PathPlanningPaneTests.AssertPathColour(bench.Canvas, transform, cutting[cutting.Count / 4], true, "The run is over.");
                PathPlanningPaneTests.AssertPathColour(bench.Canvas, transform, cutting[cutting.Count * 3 / 4], true, "The run is over.");
            }
        }

        [TestMethod]
        public void StoppingTheProgram_KeepsWhatWasGatheredUpToTheStop()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Connect();
                bench.StartProgram();
                bench.AdvanceTo(bench.TotalTimeMs / 2);
                FakeStage.SetMoving(bench.Pmac, false);
                bench.Form.MachineStopButton.PerformClick();

                MachineTrajectoryReport report = bench.Form.MachineReport;
                Assert.IsNotNull(report, bench.Form.MachineStatusLabel.Text);
                Assert.IsFalse(report.Record.CompletedNormally);
                Assert.IsGreaterThan(0, report.Record.Samples.Count);
                Assert.IsLessThan(bench.TotalTimeMs, report.Record.DurationMs + bench.SamplePeriodMs * 2);
                StringAssert.Contains(bench.Form.RunInfoLabel.Text, "提前结束");
                Assert.AreSame(report.Record.Samples, bench.Form.Overlay.MeasuredTrajectory);
                Assert.IsFalse(bench.Controller.IsGathering);
                Assert.AreEqual(0, bench.Controller.GatherBufferWords);
            }
        }

        [TestMethod]
        public void ErrorAnalysis_CannotBeSwitchedWhileTheProgramRuns()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Connect();
                Assert.IsTrue(bench.Form.ErrorAnalysisCheckBox.Checked);
                Assert.IsTrue(bench.Form.ErrorAnalysisCheckBox.Enabled);

                bench.StartProgram();

                Assert.IsFalse(bench.Form.ErrorAnalysisCheckBox.Enabled);

                FakeStage.SetMoving(bench.Pmac, false);
                bench.Form.MachineStopButton.PerformClick();

                Assert.IsTrue(bench.Form.ErrorAnalysisCheckBox.Enabled);
            }
        }

        [TestMethod]
        public void ErrorAnalysis_SwitchedOff_RunsWithoutGathering_AndKeepsTheReportOfTheLastRecordedRun()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Connect();
                bench.StartProgram();
                bench.RunToTheEnd();
                MachineTrajectoryReport report = bench.Form.MachineReport;
                Assert.IsNotNull(report, bench.Form.MachineStatusLabel.Text);

                bench.Form.ErrorAnalysisCheckBox.Checked = false;
                bench.Pmac.SentCommands.Clear();

                // The axes are back at the position the program starts from.
                FakeStage.SetPosition(bench.Pmac, 0, 0);
                bench.StartProgram();
                bench.RunToTheEnd();

                Assert.IsFalse(bench.Pmac.SentCommands.Contains("GATHER"), "Gathering is not started for the run.");
                Assert.IsFalse(bench.Pmac.SentCommands.Any(c => c.StartsWith("DEFINE GATHER", StringComparison.Ordinal)));
                Assert.IsFalse(bench.Pmac.SentCommands.Any(c => c.StartsWith("I50", StringComparison.Ordinal)), "The gather settings are not written.");
                Assert.AreSame(report, bench.Form.MachineReport, "A run that was not recorded leaves the last record as it was.");
                Assert.AreNotEqual(ErrorRed, bench.Form.MachineStatusLabel.ForeColor);
                Assert.IsTrue(bench.Form.ExportMachineCsvButton.Enabled);
                Assert.AreSame(report.Record.Samples, bench.Form.Overlay.MeasuredTrajectory);
                Assert.IsFalse(bench.Controller.IsGathering);
                Assert.AreEqual("$8000A5", bench.Controller.GatherSetting("I5001"));
            }
        }

        [TestMethod]
        public void ErrorAnalysis_SwitchedOff_WithNoRecordYet_TheTabSaysTheRunWasNotRecorded()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                bench.Form.ErrorAnalysisCheckBox.Checked = false;
                StringAssert.Contains(bench.Form.RunInfoLabel.Text, "未采集实机轨迹");

                bench.Connect();
                bench.StartProgram();
                bench.RunToTheEnd();

                Assert.IsNull(bench.Form.MachineReport, bench.Form.MachineStatusLabel.Text);
                Assert.AreNotEqual(ErrorRed, bench.Form.MachineStatusLabel.ForeColor);
                Assert.IsFalse(bench.Form.ExportMachineCsvButton.Enabled);
                Assert.IsNull(bench.Form.Overlay.MeasuredTrajectory);
                StringAssert.Contains(bench.Form.RunInfoLabel.Text, "未采集实机轨迹");
                StringAssert.Contains(bench.Form.RunInfoLabel.Text, "误差分析");
            }
        }

        [TestMethod]
        public void Run_LongerThanOneBuffer_IsRecordedWhole_AndTheTabSaysNothingIsMissing()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                // A line that takes 50 s at 5 mm/s, with buffer memory for 58 samples, so that the buffer's
                // pointer goes round about every 0.6 s of the run.
                bench.Controller.FreeWords = 400;
                bench.Shapes.Clear();
                bench.Shapes.Add(new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(250, 0) });
                bench.Form.FeedInput.Value = 5;
                bench.Form.Replan();
                bench.Connect();
                bench.StartProgram();

                bench.RunToTheEnd();

                MachineTrajectoryReport report = bench.Form.MachineReport;
                Assert.IsNotNull(report, bench.Form.MachineStatusLabel.Text);
                Assert.AreNotEqual(ErrorRed, bench.Form.MachineStatusLabel.ForeColor);
                Assert.IsTrue(report.Record.CompletedNormally);
                Assert.IsFalse(report.Record.IsTruncated);
                Assert.AreEqual(0, report.Record.LostSamples);
                // The workbench maps 1:1 about the middle of the stage, so the end is where the plan has it.
                IReadOnlyList<TrajectorySample> planned = bench.Form.CurrentPlan.SimulatedTrajectory;
                MachineTrajectorySample last = report.Record.Samples[report.Record.Samples.Count - 1];
                Assert.AreEqual(planned[planned.Count - 1].XMm, last.XMm, 1e-9);
                Assert.AreEqual(planned[planned.Count - 1].YMm, last.YMm, 1e-9);
                Assert.IsGreaterThan(planned[planned.Count - 1].TimeMs / 1000.0 - 0.5, last.TimeMs / 1000.0);
                StringAssert.StartsWith(bench.Form.SamplingLabel.Text, "采样 ");
                Assert.IsFalse(bench.Form.SamplingLabel.Text.Contains("缺"), bench.Form.SamplingLabel.Text);
                Assert.AreEqual(4, bench.Form.MachineComparisonGrid.Rows.Count);
                Assert.AreSame(report.Deviations, bench.Form.MachineComparisonChart.MeasuredDeviations);
                Assert.AreSame(report.Record.Samples, bench.Form.Overlay.MeasuredTrajectory);
                Assert.IsFalse(bench.Controller.IsGathering);
                Assert.AreEqual("$8000A5", bench.Controller.GatherSetting("I5001"));
                PathPlanningPaneTests.RenderControlToBitmap(bench.Form.MachineComparisonChart);
                PathPlanningPaneTests.RenderControlToBitmap(bench.Canvas);
            }
        }

        [TestMethod]
        public void Run_WhenSamplesWereWrittenOverBeforeTheyWereRead_TheTabSaysHowManyAreMissing()
        {
            using (Workbench bench = new Workbench(message => true))
            {
                // As above: the buffer's pointer goes round about every 0.6 s.
                bench.Controller.FreeWords = 400;
                bench.Shapes.Clear();
                bench.Shapes.Add(new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(250, 0) });
                bench.Form.FeedInput.Value = 5;
                bench.Form.Replan();
                bench.Connect();
                bench.StartProgram();
                bench.AdvanceTo(1000);

                // Ten seconds pass without a poll, as while the program is held or the window cannot read:
                // nothing is read meanwhile, so the pointer goes round over samples that were not read.
                for (double t = 11100; t < bench.TotalTimeMs; t += 100)
                {
                    bench.AdvanceTo(t);
                }
                bench.AdvanceTo(bench.TotalTimeMs + 200);

                MachineTrajectoryReport report = bench.Form.MachineReport;
                Assert.IsNotNull(report, bench.Form.MachineStatusLabel.Text);
                Assert.AreNotEqual(ErrorRed, bench.Form.MachineStatusLabel.ForeColor);
                Assert.IsTrue(report.Record.CompletedNormally);
                Assert.IsFalse(report.Record.IsTruncated);
                Assert.IsGreaterThan(0, report.Record.LostSamples);
                StringAssert.Contains(
                    bench.Form.SamplingLabel.Text,
                    string.Format(CultureInfo.InvariantCulture, "缺 {0} 个样本", report.Record.LostSamples));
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
                // The selectors go back first; what the controller gathered is read after them.
                CollectionAssert.AreEqual(new[] { "I190=0", "I290=0" }, commands.Skip(abort + 1).Take(2).ToList());
                Assert.AreEqual("ENDGATHER", commands[abort + 3]);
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
