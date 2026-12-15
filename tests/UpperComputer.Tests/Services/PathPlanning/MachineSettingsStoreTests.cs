using System;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services.PathPlanning
{
    [TestClass]
    public class MachineSettingsStoreTests
    {
        [TestMethod]
        public void Load_WithoutAFile_GivesThePlanOptionDefaults()
        {
            using (TempDirectory temp = new TempDirectory())
            {
                MachineSettingsLoadResult result = MachineSettingsStore.Load(temp.GetPath(MachineSettingsStore.FileName));

                AssertAreTheDefaults(result.Settings);
                Assert.IsNull(result.Error);
            }
        }

        [TestMethod]
        public void Save_ThenLoad_ReturnsEverySetting()
        {
            using (TempDirectory temp = new TempDirectory())
            {
                // The folder does not exist yet; saving creates it.
                string path = temp.GetPath(Path.Combine("UpperComputer", MachineSettingsStore.FileName));
                MachineSettings saved = new MachineSettings
                {
                    InvertY = false,
                    MaxAccelMmPerSec2 = 350.5,
                    AccelTimeMs = 20,
                    SCurveTimeMs = 5,
                    SegmentationTimeMs = 7.5
                };

                MachineSettingsStore.Save(saved, path);
                MachineSettingsLoadResult result = MachineSettingsStore.Load(path);

                Assert.IsNull(result.Error);
                Assert.AreEqual(false, result.Settings.InvertY);
                Assert.AreEqual(350.5, result.Settings.MaxAccelMmPerSec2);
                Assert.AreEqual(20, result.Settings.AccelTimeMs);
                Assert.AreEqual(5, result.Settings.SCurveTimeMs);
                Assert.AreEqual(7.5, result.Settings.SegmentationTimeMs);
            }
        }

        [TestMethod]
        public void Load_AFileWithoutASetting_KeepsTheDefaultOfThatSetting()
        {
            using (TempDirectory temp = new TempDirectory())
            {
                string path = temp.WriteAscii("settings.json", "{\"AccelTimeMs\":10}");

                MachineSettingsLoadResult result = MachineSettingsStore.Load(path);

                AssertAreTheDefaultsButForAccelTime(result.Settings);
                Assert.AreEqual(10, result.Settings.AccelTimeMs);
                Assert.IsNull(result.Error);
            }
        }

        [TestMethod]
        public void Load_AFileCutOffAfterACompleteSetting_KeepsThatSetting()
        {
            using (TempDirectory temp = new TempDirectory())
            {
                // What a program stopped in the middle of a save can leave behind.
                string path = temp.WriteAscii("settings.json", "{\"AccelTimeMs\":10");

                MachineSettingsLoadResult result = MachineSettingsStore.Load(path);

                AssertAreTheDefaultsButForAccelTime(result.Settings);
                Assert.AreEqual(10, result.Settings.AccelTimeMs);
                Assert.IsNull(result.Error);
            }
        }

        [TestMethod]
        public void Load_AFileWithASettingItDoesNotKnow_IgnoresThatSetting()
        {
            using (TempDirectory temp = new TempDirectory())
            {
                // As written by a later version of the program.
                string path = temp.WriteAscii("settings.json", "{\"AccelTimeMs\":10,\"FutureSetting\":true}");

                MachineSettingsLoadResult result = MachineSettingsStore.Load(path);

                AssertAreTheDefaultsButForAccelTime(result.Settings);
                Assert.AreEqual(10, result.Settings.AccelTimeMs);
                Assert.IsNull(result.Error);
            }
        }

        [TestMethod]
        public void Load_AFileEditedOutsideTheProgramWithAUtf8ByteOrderMark_ReadsIt()
        {
            using (TempDirectory temp = new TempDirectory())
            {
                string path = temp.GetPath("settings.json");
                File.WriteAllText(path, "{\"AccelTimeMs\":10}", new UTF8Encoding(true));

                MachineSettingsLoadResult result = MachineSettingsStore.Load(path);

                Assert.AreEqual(10, result.Settings.AccelTimeMs);
                Assert.IsNull(result.Error);
            }
        }

        [TestMethod]
        public void Load_AFileItCannotMakeSenseOf_GivesTheDefaultsAndSaysWhy()
        {
            string[] contents =
            {
                string.Empty,
                "not settings",
                "[10, 20]",
                "null",
                "{\"AccelTimeMs\":",
                "{\"AccelTimeMs\":\"fast\"}",
                "{\"AccelTimeMs\":1e400}",
                "{\"AccelTimeMs\":99999999999}"
            };

            using (TempDirectory temp = new TempDirectory())
            {
                for (int i = 0; i < contents.Length; i++)
                {
                    string path = temp.WriteAscii("settings-" + i + ".json", contents[i]);

                    MachineSettingsLoadResult result = MachineSettingsStore.Load(path);

                    AssertAreTheDefaults(result.Settings);
                    Assert.IsFalse(string.IsNullOrEmpty(result.Error), "Content: " + contents[i]);
                }
            }
        }

        [TestMethod]
        public void DefaultFilePath_IsInTheUsersLocalApplicationDataFolder()
        {
            string expected = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UpperComputer",
                MachineSettingsStore.FileName);

            Assert.AreEqual(expected, MachineSettingsStore.DefaultFilePath);
        }

        /// <summary>What a fresh installation starts from must stay what the pipeline uses when no options are given.</summary>
        private static void AssertAreTheDefaults(MachineSettings settings)
        {
            Assert.AreEqual(new PathPlanningOptions().AccelTimeMs, settings.AccelTimeMs);
            AssertAreTheDefaultsButForAccelTime(settings);
        }

        private static void AssertAreTheDefaultsButForAccelTime(MachineSettings settings)
        {
            PathPlanningOptions defaults = new PathPlanningOptions();
            Assert.AreEqual(defaults.Mapping.InvertY, settings.InvertY);
            Assert.AreEqual(defaults.MaxAccelMmPerSec2, settings.MaxAccelMmPerSec2);
            Assert.AreEqual(defaults.SCurveTimeMs, settings.SCurveTimeMs);
            Assert.AreEqual(defaults.SegmentationTimeMs, settings.SegmentationTimeMs);
        }
    }
}
