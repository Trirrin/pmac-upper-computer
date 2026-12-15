using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class PathPlanningProgramSlotTests
    {
        private sealed class Bench : IDisposable
        {
            public readonly FakePmacService Pmac = new FakePmacService();
            public readonly FakePmacController Controller;
            public readonly PathPlanningForm Form;
            private readonly TempDirectory _settings = new TempDirectory();

            public Bench()
            {
                Controller = new FakePmacController(Pmac);
                Form = new PathPlanningForm(
                    delegate { return new List<GeoShape> { new CircleShape { Center = new GeoPoint(40, 40), Radius = 15 } }; },
                    Pmac,
                    machineSettingsPath: _settings.GetPath(MachineSettingsStore.FileName));
                Form.ShowInTaskbar = false;
                Form.Opacity = 0;
                Form.Show();
            }

            public int[] ListedNumbers
            {
                get { return Form.ProgramSlotCombo.Items.Cast<PathPlanningForm.ProgramSlotItem>().Select(slot => slot.Number).ToArray(); }
            }

            public string StatusOf(int number)
            {
                return Form.ProgramSlotCombo.Items.Cast<PathPlanningForm.ProgramSlotItem>()
                    .Where(slot => slot.Number == number)
                    .Select(slot => slot.Status)
                    .FirstOrDefault();
            }

            /// <summary>Connects without telling the form, as if the list is first opened after the connect.</summary>
            public void ConnectController()
            {
                FakeStage.SetStage(Pmac, 0, 0);
            }

            public void OpenSlotList()
            {
                typeof(ComboBox).GetMethod("OnDropDown", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(Form.ProgramSlotCombo, new object[] { EventArgs.Empty });
            }

            public void Dispose()
            {
                Form.Dispose();
                _settings.Dispose();
            }
        }

        private static int[] LowestNumbers
        {
            get { return Enumerable.Range(1, 32).ToArray(); }
        }

        [TestMethod]
        public void SlotList_WhenDisconnected_OffersTheLowestNumbersWithoutASlotStatus()
        {
            using (Bench bench = new Bench())
            {
                CollectionAssert.AreEqual(LowestNumbers, bench.ListedNumbers);
                Assert.AreEqual(string.Empty, bench.StatusOf(10));
                Assert.IsEmpty(bench.Pmac.SentCommands);
            }
        }

        [TestMethod]
        public void SlotList_OnOpening_ReadsTheProgramTableAndMarksTheStoredPrograms()
        {
            using (Bench bench = new Bench())
            {
                bench.ConnectController();
                bench.Controller.SetProgram(1000, "RAPID");
                bench.Controller.SetProgram(3, "X 1");

                bench.OpenSlotList();

                CollectionAssert.AreEqual(LowestNumbers.Concat(new[] { 1000 }).ToArray(), bench.ListedNumbers);
                Assert.AreEqual("占用", bench.StatusOf(3));
                Assert.AreEqual("占用", bench.StatusOf(1000));
                Assert.AreEqual("空", bench.StatusOf(10));
                Assert.AreEqual("空", bench.StatusOf(1));
                CollectionAssert.AreEqual(new[] { "RHX:$003000,56", "RHX:$003038,56", "RHX:$003070,56", "RHX:$0030A8,56" }, bench.Pmac.SentCommands);
            }
        }

        [TestMethod]
        public void SlotList_WhenTheProgramTableCannotBeRead_MarksTheStatusesUnknown()
        {
            using (Bench bench = new Bench())
            {
                bench.ConnectController();
                bench.Pmac.RejectedCommands.Add("RHX:$003038,56");

                bench.OpenSlotList();

                CollectionAssert.AreEqual(LowestNumbers, bench.ListedNumbers);
                Assert.AreEqual("未知", bench.StatusOf(10));
                Assert.AreEqual("未知", bench.StatusOf(32));
            }
        }

        [TestMethod]
        public void SlotList_KeepsTheTypedNumberListed()
        {
            using (Bench bench = new Bench())
            {
                bench.ConnectController();
                bench.Controller.SetProgram(777, "X 1");

                bench.Form.ProgramSlotCombo.Text = "777";
                bench.OpenSlotList();

                Assert.AreEqual(777, bench.Form.ProgramNumber);
                Assert.AreEqual("占用", bench.StatusOf(777));
                CollectionAssert.AreEqual(LowestNumbers.Concat(new[] { 777 }).ToArray(), bench.ListedNumbers);
            }
        }

        [TestMethod]
        public void ChoosingASlot_SetsTheProgramNumberOfTheEmittedProgram()
        {
            using (Bench bench = new Bench())
            {
                bench.Form.ProgramSlotCombo.SelectedItem = bench.Form.ProgramSlotCombo.Items
                    .Cast<PathPlanningForm.ProgramSlotItem>()
                    .Single(slot => slot.Number == 12);

                Assert.AreEqual("12", bench.Form.ProgramSlotCombo.Text);
                Assert.AreEqual(12, bench.Form.ProgramNumber);
                StringAssert.Contains(bench.Form.CodeTextBox.Text, "OPEN PROG 12 CLEAR");
            }
        }

        [TestMethod]
        public void TypedProgramNumber_IsUsedWhileValid_AndCommittedByClampingOrRestoring()
        {
            using (Bench bench = new Bench())
            {
                ComboBox combo = bench.Form.ProgramSlotCombo;

                combo.Text = "5";
                Assert.AreEqual(5, bench.Form.ProgramNumber);
                StringAssert.Contains(bench.Form.CodeTextBox.Text, "OPEN PROG 5 CLEAR");

                // Incomplete or invalid text leaves the plan alone while the user is still typing.
                combo.Text = "0";
                combo.Text = "abc";
                combo.Text = "20000";
                Assert.AreEqual(5, bench.Form.ProgramNumber);

                bench.Form.CommitProgramNumber();
                Assert.AreEqual(9999, bench.Form.ProgramNumber);
                Assert.AreEqual("9999", combo.Text);
                StringAssert.Contains(bench.Form.CodeTextBox.Text, "OPEN PROG 9999 CLEAR");

                combo.Text = string.Empty;
                bench.Form.CommitProgramNumber();
                Assert.AreEqual(9999, bench.Form.ProgramNumber);
                Assert.AreEqual("9999", combo.Text);
            }
        }
    }
}
