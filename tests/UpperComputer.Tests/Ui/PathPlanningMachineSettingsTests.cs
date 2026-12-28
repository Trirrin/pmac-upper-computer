using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class PathPlanningMachineSettingsTests
    {
        private static readonly Color ErrorRed = Color.FromArgb(175, 45, 45);

        /// <summary>A workbench on one circle whose machine settings live in a folder of their own.</summary>
        private sealed class Bench : IDisposable
        {
            public readonly FakePmacService Pmac = new FakePmacService();
            public readonly string SettingsPath;
            private readonly TempDirectory _folder = new TempDirectory();

            public Bench()
            {
                SettingsPath = _folder.GetPath(MachineSettingsStore.FileName);
            }

            public PathPlanningPane Open()
            {
                List<GeoShape> shapes = new List<GeoShape> { new CircleShape { Center = new GeoPoint(40, 40), Radius = 15 } };
                return new PathPlanningPane(delegate { return shapes; }, Pmac, machineSettingsPath: SettingsPath);
            }

            public void Save(string json)
            {
                File.WriteAllText(SettingsPath, json);
            }

            public void Dispose()
            {
                _folder.Dispose();
            }
        }

        [TestMethod]
        public void MachineInputs_StartFromTheSavedSettings_AndThePlanUsesThem()
        {
            using (Bench bench = new Bench())
            {
                bench.Save("{\"InvertY\":false,\"MaxAccelMmPerSec2\":400,\"AccelTimeMs\":10,\"SCurveTimeMs\":5,\"SegmentationTimeMs\":7}");

                using (PathPlanningPane pane = bench.Open())
                using (new PaneHost(pane))
                {
                    MachineSettings shown = pane.MachineSettingsOnScreen;
                    Assert.AreEqual(false, shown.InvertY);
                    Assert.AreEqual(400.0, shown.MaxAccelMmPerSec2);
                    Assert.AreEqual(10, shown.AccelTimeMs);
                    Assert.AreEqual(5, shown.SCurveTimeMs);
                    Assert.AreEqual(7.0, shown.SegmentationTimeMs);
                    Assert.AreEqual("修改后自动保存", pane.MachineSettingsNote.Text);

                    PathPlanningOptions plan = pane.CurrentPlan.Options;
                    Assert.IsFalse(plan.Mapping.InvertY);
                    Assert.AreEqual(400.0, plan.MaxAccelMmPerSec2);
                    Assert.AreEqual(10, plan.AccelTimeMs);
                    Assert.AreEqual(5, plan.SCurveTimeMs);
                    Assert.AreEqual(7.0, plan.SegmentationTimeMs);
                }
            }
        }

        [TestMethod]
        public void ChangingAMachineInput_SavesItForTheNextWorkbench()
        {
            using (Bench bench = new Bench())
            {
                using (PathPlanningPane pane = bench.Open())
                using (new PaneHost(pane))
                {
                    Assert.IsFalse(File.Exists(bench.SettingsPath), "Opening the workbench alone must not write the file.");
                    pane.AccelTimeInput.Value = 30m;
                    Assert.AreEqual(30, MachineSettingsStore.Load(bench.SettingsPath).Settings.AccelTimeMs);
                }

                using (PathPlanningPane reopened = bench.Open())
                using (new PaneHost(reopened))
                {
                    Assert.AreEqual(30, reopened.MachineSettingsOnScreen.AccelTimeMs);
                    Assert.AreEqual(30, reopened.CurrentPlan.Options.AccelTimeMs);
                }
            }
        }

        [TestMethod]
        public void DrawingInputs_AreNotSaved_AndStartOverWithTheNextWorkbench()
        {
            using (Bench bench = new Bench())
            {
                using (PathPlanningPane pane = bench.Open())
                using (new PaneHost(pane))
                {
                    pane.ModeCombo.SelectedIndex = 3;
                    pane.OffsetXInput.Value = 20m;
                    pane.FeedInput.Value = 40m;
                    pane.StrategyCombo.SelectedIndex = 1;
                    pane.StrategyParamInput.Value = 0.05m;
                    pane.ProgramSlotCombo.Text = "77";

                    Assert.IsFalse(File.Exists(bench.SettingsPath), "Only the machine settings are kept between workbenches.");
                }

                using (PathPlanningPane reopened = bench.Open())
                using (new PaneHost(reopened))
                {
                    Assert.AreEqual(0, reopened.ModeCombo.SelectedIndex);
                    Assert.AreEqual(0m, reopened.OffsetXInput.Value);
                    Assert.AreEqual(25m, reopened.FeedInput.Value);
                    Assert.AreEqual("pmac-linear-circle", reopened.CurrentPlan.StrategyId);
                    Assert.AreEqual(10, reopened.ProgramNumber);
                }
            }
        }

        [TestMethod]
        public void SegmentationTime_IsWrittenByTheProgramOfEveryStrategy()
        {
            using (Bench bench = new Bench())
            using (PathPlanningPane pane = bench.Open())
                using (new PaneHost(pane))
            {
                pane.SegmentationTimeInput.Value = 7m;

                for (int i = 0; i < pane.StrategyCombo.Items.Count; i++)
                {
                    pane.StrategyCombo.SelectedIndex = i;
                    Assert.IsTrue(pane.ExportPmcButton.Enabled, pane.CurrentPlan.StrategyId + ": " + pane.CodeStatusLabel.Text);
                    Assert.Contains("I5113=7", pane.CodeTextBox.Text);
                }
            }
        }

        [TestMethod]
        public void StrategyParamRow_IsThereOnlyForStrategiesThatHaveOne()
        {
            using (Bench bench = new Bench())
            using (PathPlanningPane pane = bench.Open())
                using (new PaneHost(pane))
            {
                Assert.AreEqual("pmac-linear-circle", pane.CurrentPlan.StrategyId);
                Assert.IsFalse(pane.StrategyParamInput.Visible, "LINEAR/CIRCLE has no parameter of its own.");

                for (int i = 1; i < pane.StrategyCombo.Items.Count; i++)
                {
                    pane.StrategyCombo.SelectedIndex = i;
                    Assert.IsTrue(pane.StrategyParamInput.Visible, pane.CurrentPlan.StrategyId);
                }
            }
        }

        [TestMethod]
        public void SavedValuesOutsideWhatTheInputsHold_AreHeldToTheInputRanges()
        {
            using (Bench bench = new Bench())
            {
                bench.Save("{\"MaxAccelMmPerSec2\":0.001,\"AccelTimeMs\":99999,\"SCurveTimeMs\":-5,\"SegmentationTimeMs\":1000}");

                using (PathPlanningPane pane = bench.Open())
                using (new PaneHost(pane))
                {
                    MachineSettings shown = pane.MachineSettingsOnScreen;
                    Assert.AreEqual(5.0, shown.MaxAccelMmPerSec2);
                    Assert.AreEqual(2000, shown.AccelTimeMs);
                    Assert.AreEqual(0, shown.SCurveTimeMs);
                    Assert.AreEqual(50.0, shown.SegmentationTimeMs);
                }
            }
        }

        [TestMethod]
        public void UnreadableSettings_StartFromTheDefaults_AndSaySoUntilTheyAreSaved()
        {
            using (Bench bench = new Bench())
            {
                bench.Save("{\"AccelTimeMs\":\"fast\"}");

                using (PathPlanningPane pane = bench.Open())
                using (new PaneHost(pane))
                {
                    Assert.AreEqual(100, pane.MachineSettingsOnScreen.AccelTimeMs);
                    Assert.AreEqual(ErrorRed, pane.MachineSettingsNote.ForeColor);
                    StringAssert.Contains(pane.MachineSettingsNote.Text, "读取失败");

                    pane.AccelTimeInput.Value = 15m;

                    Assert.AreEqual("修改后自动保存", pane.MachineSettingsNote.Text);
                    Assert.AreEqual(SystemColors.GrayText, pane.MachineSettingsNote.ForeColor);
                }

                Assert.AreEqual(15, MachineSettingsStore.Load(bench.SettingsPath).Settings.AccelTimeMs);
            }
        }

        [TestMethod]
        public void WhenTheSettingsCannotBeSaved_ThePlanStillFollowsTheInput_AndTheNoteSaysSo()
        {
            using (Bench bench = new Bench())
            {
                // A folder stands where the file should be, so the file cannot be written.
                Directory.CreateDirectory(bench.SettingsPath);

                using (PathPlanningPane pane = bench.Open())
                using (new PaneHost(pane))
                {
                    pane.AccelTimeInput.Value = 15m;

                    Assert.AreEqual(15, pane.CurrentPlan.Options.AccelTimeMs);
                    Assert.AreEqual(ErrorRed, pane.MachineSettingsNote.ForeColor);
                    StringAssert.Contains(pane.MachineSettingsNote.Text, "未能保存");
                }
            }
        }

        [TestMethod]
        public void PaneOfTheMainWindow_KeepsItsSettingsWhereTheMainWindowPutsThem()
        {
            FakePmacService pmac = new FakePmacService();
            using (TestMainForm form = new TestMainForm(pmac))
            {
                // The pane is part of the window and reads the settings when the window is shown.
                File.WriteAllText(form.MachineSettingsPath, "{\"AccelTimeMs\":33}");
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();

                PathPlanningPane workbench = form.ActivePathPlanningPane;
                Assert.IsNotNull(workbench);
                Assert.AreEqual(33, workbench.MachineSettingsOnScreen.AccelTimeMs);

                workbench.AccelTimeInput.Value = 12m;
                Assert.AreEqual(12, MachineSettingsStore.Load(form.MachineSettingsPath).Settings.AccelTimeMs);
            }
        }
    }
}
