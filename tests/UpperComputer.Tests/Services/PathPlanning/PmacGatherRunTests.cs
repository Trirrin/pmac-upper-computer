using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services.PathPlanning
{
    [TestClass]
    public class PmacGatherRunTests
    {
        // The Clipper's servo interrupt of 0.443 ms (I10 = 3713991) and its 6329 free words of 2026-12-16.
        private const double ServoMs = 3713991.0 / 8388608.0;
        private const int BufferWords = 6329 - 64;

        private static MotionPlan LinePlan()
        {
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(0, 0), End = new GeoPoint(50, 0) }
            };
            return PathPlanningPipeline.CreateDefault().Plan(shapes, StageBounds.DefaultSoftLimits, new PathPlanningOptions
            {
                Mapping = new WorkspaceMappingOptions
                {
                    Mode = WorkspaceMappingMode.AnchorToMachineOrigin,
                    InvertY = false
                }
            });
        }

        private static string[] RestoredSettings(FakePmacController controller)
        {
            return new[]
            {
                controller.GatherSetting("I5000"), controller.GatherSetting("I5001"), controller.GatherSetting("I5002"),
                controller.GatherSetting("I5003"), controller.GatherSetting("I5004"), controller.GatherSetting("I5049"),
                controller.GatherSetting("I5050")
            };
        }

        private static readonly string[] SettingsAsFound = { "0", "$8000A5", "$80008B", "$800125", "$80010B", "10", "$F" };

        [TestMethod]
        public void TryPlan_TakesTheShortestPeriodWhoseSamplesCoverTheRun()
        {
            int period;

            // 1554 samples fit; 700 ms at every servo cycle would take 1582.
            Assert.IsTrue(PmacGatherRun.TryPlan(700.0, BufferWords, ServoMs, out period));
            Assert.AreEqual(2, period);
            Assert.IsTrue(PmacGatherRun.TryPlan(600.0, BufferWords, ServoMs, out period));
            Assert.AreEqual(1, period);

            Assert.IsTrue(PmacGatherRun.TryPlan(15400.0, BufferWords, ServoMs, out period));
            Assert.AreEqual(23, period);
        }

        [TestMethod]
        public void TryPlan_RefusesARunTooLongForTheLongestPeriod_AndABufferTooSmallForAFewSamples()
        {
            int period;

            Assert.IsFalse(PmacGatherRun.TryPlan(200000.0, BufferWords, ServoMs, out period));
            Assert.IsFalse(PmacGatherRun.TryPlan(1000.0, 80, ServoMs, out period));
            Assert.IsFalse(PmacGatherRun.TryPlan(1000.0, BufferWords, 0.0, out period));
        }

        [TestMethod]
        public void Begin_SetsTheSourcesAndTheBuffer_AndGathersBothPositionsOfBothAxes()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            PmacGatherRun run = new PmacGatherRun();

            string failure = run.Begin(service, 700.0);

            Assert.IsNull(failure);
            Assert.AreEqual("$80008B", controller.GatherSetting("I5001"), "X actual position");
            Assert.AreEqual("$80010B", controller.GatherSetting("I5002"), "Y actual position");
            Assert.AreEqual("$800088", controller.GatherSetting("I5003"), "X commanded position");
            Assert.AreEqual("$800108", controller.GatherSetting("I5004"), "Y commanded position");
            Assert.AreEqual("2", controller.GatherSetting("I5049"));
            Assert.AreEqual("$F", controller.GatherSetting("I5050"));
            Assert.AreEqual("0", controller.GatherSetting("I5000"));
            Assert.AreEqual(BufferWords, controller.GatherBufferWords);
            Assert.AreEqual(64, controller.Size, "The buffer takes what the controller has free.");
            Assert.IsTrue(controller.IsGathering);

            List<string> commands = service.SentCommands;
            int written = commands.IndexOf("I5001=$80008B");
            int define = commands.IndexOf("DEFINE GATHER " + BufferWords.ToString(CultureInfo.InvariantCulture));
            Assert.IsLessThan(define, written);
            Assert.IsLessThan(commands.IndexOf("GATHER"), define);
        }

        [TestMethod]
        public void Finish_DecodesTheSamples_AndLeavesTheControllerAsItWasFound()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            MotionPlan plan = LinePlan();
            PmacGatherRun run = new PmacGatherRun();
            Assert.IsNull(run.Begin(service, 700.0));
            for (int i = 0; i < 6; i++)
            {
                controller.AddGatheredSample(-1.5 + i * 0.25, 2.25, -1.5 + i * 0.25, 2.25);
            }
            DateTime startedAt = new DateTime(2026, 12, 16, 20, 1, 2);

            string left;
            MachineTrajectoryRecord record = run.Finish(service, plan, 10, startedAt, true, out left);

            Assert.IsNull(left);
            Assert.IsNotNull(record);
            Assert.AreSame(plan, record.Plan);
            Assert.AreEqual(10, record.ProgramNumber);
            Assert.AreEqual(startedAt, record.StartedAt);
            Assert.IsTrue(record.CompletedNormally);
            Assert.IsFalse(record.IsTruncated);
            Assert.AreEqual(2 * ServoMs, record.SamplePeriodMs, 1e-12);
            Assert.HasCount(6, record.Samples);
            for (int i = 0; i < 6; i++)
            {
                MachineTrajectorySample sample = record.Samples[i];
                Assert.AreEqual(-1.5 + i * 0.25, sample.XMm, 1e-9, "A negative position decodes as a signed 48-bit value.");
                Assert.AreEqual(2.25, sample.YMm, 1e-9);
                Assert.AreEqual(sample.XMm, sample.CommandedXMm, 1e-9);
                Assert.AreEqual(sample.YMm, sample.CommandedYMm, 1e-9);
                Assert.AreEqual(i * 2 * ServoMs, sample.TimeMs, 1e-9);
                Assert.IsFalse(sample.IsRapid);
            }
            Assert.AreEqual(5 * 2 * ServoMs, record.DurationMs, 1e-9);

            Assert.IsFalse(controller.IsGathering);
            Assert.AreEqual(0, controller.GatherBufferWords);
            Assert.AreEqual(6329, controller.FreeWords);
            CollectionAssert.AreEqual(SettingsAsFound, RestoredSettings(controller));
            List<string> commands = service.SentCommands;
            int listed = commands.IndexOf("LIST GATHER 0,24");
            Assert.IsLessThan(listed, commands.IndexOf("ENDGATHER"));
            Assert.IsLessThan(commands.IndexOf("DELETE GATHER"), listed);
        }

        [TestMethod]
        public void Finish_WhenTheBufferFilledBeforeTheRunEnded_MarksTheRecordAsTruncated()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service) { FreeWords = 200 };
            MotionPlan plan = LinePlan();
            PmacGatherRun run = new PmacGatherRun();
            Assert.IsNull(run.Begin(service, 5.0));
            Assert.AreEqual(1, int.Parse(controller.GatherSetting("I5049"), CultureInfo.InvariantCulture));
            // 136 words hold 23 samples of 4 words: the 24th would leave fewer than 48 words.
            for (int i = 0; i < 30; i++)
            {
                controller.AddGatheredSample(i * 0.1, 0, i * 0.1, 0);
            }

            string left;
            MachineTrajectoryRecord record = run.Finish(service, plan, 10, DateTime.Now, true, out left);

            Assert.IsNull(left);
            Assert.IsNotNull(record);
            Assert.IsTrue(record.IsTruncated);
            Assert.HasCount(23, record.Samples);
            Assert.AreEqual(0, controller.GatherBufferWords, "A truncated record still has its buffer deleted.");
        }

        [TestMethod]
        public void Finish_WhenAPageDoesNotComeBackWhole_ReportsIt_AndStillDeletesTheBufferAndRestoresTheSettings()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service)
            {
                GatherListingTransform = page => page.Substring(0, page.Length / 2)
            };
            MotionPlan plan = LinePlan();
            PmacGatherRun run = new PmacGatherRun();
            Assert.IsNull(run.Begin(service, 700.0));
            controller.AddGatheredSample(1, 0, 1, 0);

            string left;
            MachineTrajectoryRecord record = run.Finish(service, plan, 10, DateTime.Now, true, out left);

            Assert.IsNull(record);
            StringAssert.Contains(left, "实机轨迹没有读到");
            StringAssert.Contains(left, "应答不完整");
            Assert.AreEqual(0, controller.GatherBufferWords);
            CollectionAssert.AreEqual(SettingsAsFound, RestoredSettings(controller));
        }

        [TestMethod]
        public void Begin_WhenASettingIsRefused_ReportsIt_AndAbandonPutsTheSettingsBack()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            service.RejectedCommands.Add("I5049=2");
            PmacGatherRun run = new PmacGatherRun();

            string failure = run.Begin(service, 700.0);

            StringAssert.Contains(failure, "I5049");
            Assert.IsFalse(controller.IsGathering);
            Assert.IsNull(run.Abandon(service, true));
            CollectionAssert.AreEqual(SettingsAsFound, RestoredSettings(controller));
        }

        [TestMethod]
        public void Begin_WhenTheBufferCannotBeDefined_ReportsIt_AndAbandonPutsTheSettingsBack()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            service.RejectedCommands.Add("DEFINE GATHER " + BufferWords.ToString(CultureInfo.InvariantCulture));
            PmacGatherRun run = new PmacGatherRun();

            string failure = run.Begin(service, 700.0);

            StringAssert.Contains(failure, "DEFINE GATHER " + BufferWords.ToString(CultureInfo.InvariantCulture));
            Assert.AreEqual(0, controller.GatherBufferWords);
            Assert.IsNull(run.Abandon(service, true));
            CollectionAssert.AreEqual(SettingsAsFound, RestoredSettings(controller));
        }

        [TestMethod]
        public void Begin_WhenNoPeriodCoversTheRun_RefusesWithoutTouchingTheController()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            PmacGatherRun run = new PmacGatherRun();

            string failure = run.Begin(service, 600000.0);

            StringAssert.Contains(failure, "GATHER");
            Assert.AreEqual(0, controller.GatherBufferWords);
            CollectionAssert.AreEqual(SettingsAsFound, RestoredSettings(controller));
            Assert.IsFalse(service.SentCommands.Any(c => c.StartsWith("I5001=", StringComparison.Ordinal)));
        }

        [TestMethod]
        public void Abandon_WhileTheControllerNoLongerAnswers_NamesWhatWasLeft()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            PmacGatherRun run = new PmacGatherRun();
            Assert.IsNull(run.Begin(service, 700.0));

            string left = run.Abandon(service, false);

            StringAssert.Contains(left, "采集设置未还原");
            Assert.IsTrue(controller.IsGathering, "Nothing was sent: the controller was not asked to stop.");
            Assert.IsNull(run.Abandon(service, true));
            Assert.IsFalse(controller.IsGathering);
            CollectionAssert.AreEqual(SettingsAsFound, RestoredSettings(controller));
        }
    }
}
