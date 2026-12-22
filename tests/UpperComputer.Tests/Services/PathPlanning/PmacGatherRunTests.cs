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
        // The Clipper's servo interrupt of 0.443 ms (I10 = 3713991) and its 6329 free words of 2026-12-16,
        // with the top of the free buffer memory at $1077C.
        private const double ServoMs = 3713991.0 / 8388608.0;
        private const int BufferWords = 6329 - 64;

        // A small buffer, so that one wraps within a test: 336 words, 58 samples of five.
        private const int SmallFreeWords = 400;
        private const int SmallBufferWords = SmallFreeWords - 64;
        private const int SmallCapacityWords = 290;

        private const int Page = 95;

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
                controller.GatherSetting("I5003"), controller.GatherSetting("I5004"), controller.GatherSetting("I5005"),
                controller.GatherSetting("I5049"), controller.GatherSetting("I5050")
            };
        }

        private static readonly string[] SettingsAsFound = { "0", "$8000A5", "$80008B", "$800125", "$80010B", "$0", "10", "$F" };

        /// <summary>Sample i lies at x = i mm, as the plan would have the axes on a line along X.</summary>
        private static void AddSamples(FakePmacController controller, int count)
        {
            for (int i = 0; i < count; i++)
            {
                controller.AddGatheredSample(i, 0, i, 0);
            }
        }

        private static int Period(FakePmacController controller)
        {
            return int.Parse(controller.GatherSetting("I5049"), CultureInfo.InvariantCulture);
        }

        /// <summary>The command that reads <paramref name="count"/> words from word <paramref name="first"/> of a buffer of <paramref name="bufferWords"/>.</summary>
        private static string Read(int first, int count, int bufferWords = BufferWords)
        {
            return string.Format(CultureInfo.InvariantCulture, "RHL:${0:X6},{1}", 0x1077C - bufferWords + first, count);
        }

        private static List<string> PagesRead(FakePmacService service)
        {
            return service.SentCommands.FindAll(c => c.StartsWith("RHL:", StringComparison.Ordinal));
        }

        [TestMethod]
        public void TryPlan_TakesTheShortestPeriodWhoseSamplesCoverTheRun()
        {
            int period;

            // 1243 samples fit; 700 ms at every second servo cycle takes 791 of them.
            Assert.IsTrue(PmacGatherRun.TryPlan(700.0, BufferWords, ServoMs, out period));
            Assert.AreEqual(2, period);
            Assert.IsTrue(PmacGatherRun.TryPlan(500.0, BufferWords, ServoMs, out period));
            Assert.AreEqual(1, period);

            Assert.IsTrue(PmacGatherRun.TryPlan(15400.0, BufferWords, ServoMs, out period));
            Assert.AreEqual(28, period);
        }

        [TestMethod]
        public void TryPlan_ARunTooLongForOneBuffer_TakesTheLongestPeriod()
        {
            int period;

            // 200 s takes 2008 samples even at the longest period, more than the 1243 that fit.
            Assert.IsTrue(PmacGatherRun.TryPlan(200000.0, BufferWords, ServoMs, out period));
            Assert.AreEqual(225, period, "The most servo cycles in 100 ms.");
        }

        [TestMethod]
        public void TryPlan_RefusesABufferTooSmallForAFewSamples()
        {
            int period;

            Assert.IsFalse(PmacGatherRun.TryPlan(1000.0, 80, ServoMs, out period));
            Assert.IsFalse(PmacGatherRun.TryPlan(1000.0, BufferWords, 0.0, out period));
        }

        [TestMethod]
        public void CapacityWords_IsWholeSamplesUpToWhereFewerThan48WordsRemain()
        {
            // As the Clipper filled 400 words with 71 samples on 2026-12-22, leaving 45.
            Assert.AreEqual(355, PmacGatherRun.CapacityWords(400));
            Assert.AreEqual(SmallCapacityWords, PmacGatherRun.CapacityWords(SmallBufferWords));
            Assert.AreEqual(6220, PmacGatherRun.CapacityWords(BufferWords));
        }

        [TestMethod]
        public void Begin_SetsTheSourcesAndTheBuffer_AndGathersBothPositionsOfBothAxes()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            PmacGatherRun run = new PmacGatherRun();

            string failure = run.Begin(service, 700.0);

            Assert.IsNull(failure);
            Assert.AreEqual("1", controller.GatherSetting("I5000"), "The buffer wraps.");
            Assert.AreEqual("$80008B", controller.GatherSetting("I5001"), "X actual position");
            Assert.AreEqual("$80010B", controller.GatherSetting("I5002"), "Y actual position");
            Assert.AreEqual("$800088", controller.GatherSetting("I5003"), "X commanded position");
            Assert.AreEqual("$800108", controller.GatherSetting("I5004"), "Y commanded position");
            Assert.AreEqual("$800000", controller.GatherSetting("I5005"), "The servo counter");
            Assert.AreEqual("2", controller.GatherSetting("I5049"));
            Assert.AreEqual("$1F", controller.GatherSetting("I5050"));
            Assert.AreEqual(BufferWords, controller.GatherBufferWords);
            Assert.AreEqual(64, controller.Size, "The buffer takes what the controller has free.");
            Assert.IsTrue(controller.IsGathering);

            List<string> commands = service.SentCommands;
            int written = commands.IndexOf("I5001=$80008B");
            int define = commands.IndexOf("DEFINE GATHER " + BufferWords.ToString(CultureInfo.InvariantCulture));
            int counter = commands.IndexOf("RHX:$000000,1");
            int pointer = commands.IndexOf("RHY:$003120,1");
            Assert.IsLessThan(define, written);
            Assert.IsLessThan(pointer, define);
            Assert.IsLessThan(counter, pointer);
            Assert.IsLessThan(commands.IndexOf("GATHER"), counter);
        }

        [TestMethod]
        public void Begin_WhenTheRunIsTooLongForOneBuffer_GathersAtTheLongestPeriod()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            PmacGatherRun run = new PmacGatherRun();

            Assert.IsNull(run.Begin(service, 600000.0));

            Assert.AreEqual("225", controller.GatherSetting("I5049"));
            Assert.AreEqual(BufferWords, controller.GatherBufferWords);
            Assert.IsTrue(controller.IsGathering);
        }

        [TestMethod]
        public void Begin_WhenTheFreeMemoryCannotHoldAFewSamples_RefusesWithoutTouchingTheController()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service) { FreeWords = 100 };
            PmacGatherRun run = new PmacGatherRun();

            string failure = run.Begin(service, 700.0);

            StringAssert.Contains(failure, "GATHER");
            Assert.AreEqual(0, controller.GatherBufferWords);
            CollectionAssert.AreEqual(SettingsAsFound, RestoredSettings(controller));
            Assert.IsFalse(service.SentCommands.Any(c => c.StartsWith("I5001=", StringComparison.Ordinal)));
        }

        [TestMethod]
        public void Finish_DecodesTheSamples_AndLeavesTheControllerAsItWasFound()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            MotionPlan plan = LinePlan();
            PmacGatherRun run = new PmacGatherRun();
            Assert.IsNull(run.Begin(service, 700.0));
            int period = Period(controller);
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
            Assert.AreEqual(period * ServoMs, record.SamplePeriodMs, 1e-12);
            Assert.HasCount(6, record.Samples);
            for (int i = 0; i < 6; i++)
            {
                MachineTrajectorySample sample = record.Samples[i];
                Assert.AreEqual(-1.5 + i * 0.25, sample.XMm, 1e-9, "A negative position decodes as a signed 48-bit value.");
                Assert.AreEqual(2.25, sample.YMm, 1e-9);
                Assert.AreEqual(sample.XMm, sample.CommandedXMm, 1e-9);
                Assert.AreEqual(sample.YMm, sample.CommandedYMm, 1e-9);
                Assert.AreEqual(i * period * ServoMs, sample.TimeMs, 1e-9, "By the servo counter, from where it was before GATHER.");
                Assert.IsFalse(sample.IsRapid);
            }
            Assert.AreEqual(5 * period * ServoMs, record.DurationMs, 1e-9);
            Assert.AreEqual(0, record.LostSamples);

            Assert.IsFalse(controller.IsGathering);
            Assert.AreEqual(0, controller.GatherBufferWords);
            Assert.AreEqual(6329, controller.FreeWords);
            CollectionAssert.AreEqual(SettingsAsFound, RestoredSettings(controller));
            List<string> commands = service.SentCommands;
            int read = commands.IndexOf(Read(0, 30));
            Assert.IsLessThan(read, commands.LastIndexOf("ENDGATHER"));
            Assert.IsLessThan(commands.IndexOf("DELETE GATHER"), read);
            Assert.IsFalse(commands.Any(c => c.StartsWith("LIST GATHER", StringComparison.Ordinal)), "LIST GATHER is refused while such a buffer is gathered into.");
        }

        [TestMethod]
        public void Finish_WhenAPageDoesNotComeBackWhole_ReportsIt_AndStillDeletesTheBufferAndRestoresTheSettings()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service)
            {
                GatherPageTransform = page => page.Substring(0, page.Length / 2)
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
        public void Finish_WhenTheLastPageDoesNotComeBackWhole_KeepsThePagesBeforeIt_AndSaysWhereTheRecordStops()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            // 100 samples fill five pages and 25 words of a sixth, which does not come back whole.
            int whole = 5;
            FakePmacController controller = new FakePmacController(service)
            {
                GatherPageTransform = page => whole-- > 0 ? page : page.Substring(0, page.Length / 2)
            };
            MotionPlan plan = LinePlan();
            PmacGatherRun run = new PmacGatherRun();
            Assert.IsNull(run.Begin(service, 700.0));
            AddSamples(controller, 100);

            string left;
            MachineTrajectoryRecord record = run.Finish(service, plan, 10, DateTime.Now, true, out left);

            Assert.IsNotNull(record, "The pages that came back whole are kept.");
            Assert.HasCount(95, record.Samples);
            Assert.AreEqual(94, record.Samples[94].XMm, 1e-9);
            Assert.IsTrue(record.IsTruncated);
            StringAssert.Contains(left, "实机轨迹只记录到");
            StringAssert.Contains(left, "第 6 页应答不完整");
            Assert.AreEqual(0, record.LostSamples);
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
        public void Begin_WhenTheServoCounterCannotBeRead_ReportsIt_AndAbandonPutsEverythingBack()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            service.RejectedCommands.Add("RHX:$000000,1");
            PmacGatherRun run = new PmacGatherRun();

            string failure = run.Begin(service, 700.0);

            StringAssert.Contains(failure, "伺服计数器");
            Assert.IsFalse(controller.IsGathering, "Without the counter there are no times to give the samples.");
            Assert.IsNull(run.Abandon(service, true));
            Assert.AreEqual(0, controller.GatherBufferWords);
            CollectionAssert.AreEqual(SettingsAsFound, RestoredSettings(controller));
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

        [TestMethod]
        public void Poll_TakesThePagesThatHaveFilled_WhileGatheringGoesOn()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            MotionPlan plan = LinePlan();
            PmacGatherRun run = new PmacGatherRun();
            Assert.IsNull(run.Begin(service, 700.0));
            AddSamples(controller, 53);
            int before = service.SentCommands.Count;

            run.Poll(service);

            Assert.IsTrue(controller.IsGathering);
            CollectionAssert.AreEqual(
                new[] { "RHY:$003120,1", Read(0, Page), Read(Page, Page), Read(2 * Page, 75) },
                service.SentCommands.Skip(before).ToList());
            Assert.HasCount(1, service.SentCommands.FindAll(c => c == "ENDGATHER"));
            Assert.HasCount(1, service.SentCommands.FindAll(c => c.StartsWith("DEFINE GATHER", StringComparison.Ordinal)));

            string left;
            MachineTrajectoryRecord record = run.Finish(service, plan, 10, DateTime.Now, true, out left);

            Assert.IsNull(left);
            Assert.HasCount(53, record.Samples);
            Assert.AreEqual(52, record.Samples[52].XMm, 1e-9);
            Assert.AreEqual(0, record.LostSamples);
            Assert.IsFalse(record.IsTruncated);
        }

        [TestMethod]
        public void Poll_TakesNoMoreThanThreePagesAtATime()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            PmacGatherRun run = new PmacGatherRun();
            Assert.IsNull(run.Begin(service, 700.0));
            AddSamples(controller, 120);

            run.Poll(service);
            CollectionAssert.AreEqual(new[] { Read(0, Page), Read(Page, Page), Read(2 * Page, Page) }, PagesRead(service));

            service.SentCommands.Clear();
            run.Poll(service);
            CollectionAssert.AreEqual(
                new[] { Read(3 * Page, Page), Read(4 * Page, Page), Read(5 * Page, Page) },
                PagesRead(service));
        }

        [TestMethod]
        public void Poll_WhenThePointerHasWrapped_ReadsTheEndOfTheBufferAndThenItsStart()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service) { FreeWords = SmallFreeWords };
            MotionPlan plan = LinePlan();
            PmacGatherRun run = new PmacGatherRun();
            Assert.IsNull(run.Begin(service, 5000.0));
            double periodMs = Period(controller) * ServoMs;

            // 58 samples fill the buffer; three pages of them are read; then three samples are written
            // over the first ones.
            AddSamples(controller, 58);
            service.SentCommands.Clear();
            run.Poll(service);
            CollectionAssert.AreEqual(
                new[] { Read(0, Page, SmallBufferWords), Read(Page, Page, SmallBufferWords), Read(2 * Page, Page, SmallBufferWords) },
                PagesRead(service));

            controller.AddGatheredSample(58, 0, 58, 0);
            controller.AddGatheredSample(59, 0, 59, 0);
            controller.AddGatheredSample(60, 0, 60, 0);
            Assert.AreEqual(15, controller.GatherPosition);
            service.SentCommands.Clear();
            run.Poll(service);
            CollectionAssert.AreEqual(new[] { Read(285, 5, SmallBufferWords), Read(0, 15, SmallBufferWords) }, PagesRead(service));

            string left;
            MachineTrajectoryRecord record = run.Finish(service, plan, 10, DateTime.Now, true, out left);

            Assert.IsNull(left);
            Assert.HasCount(61, record.Samples);
            Assert.AreEqual(57, record.Samples[57].XMm, 1e-9, "The end of the buffer comes first.");
            Assert.AreEqual(58, record.Samples[58].XMm, 1e-9, "Then what was written over its start.");
            Assert.AreEqual(record.Samples[57].TimeMs + periodMs, record.Samples[58].TimeMs, 1e-12, "With no break in time.");
            Assert.AreEqual(record.Samples[58].TimeMs + periodMs, record.Samples[59].TimeMs, 1e-12);
            Assert.AreEqual(0, record.LostSamples);
            Assert.IsFalse(record.IsTruncated);
        }

        [TestMethod]
        public void Poll_WhenThePointerWentRoundOverUnreadSamples_ResumesWithTheNewestOnes_AndTheCounterSaysHowManyAreMissing()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            MotionPlan plan = LinePlan();
            PmacGatherRun run = new PmacGatherRun();
            Assert.IsNull(run.Begin(service, 600000.0));

            // Three pages are read. Then 1500 samples come in before anything is read again, more than the
            // 1244 the buffer holds: the pointer writes over the rest of what was not read, and over itself.
            AddSamples(controller, 100);
            run.Poll(service);
            // Labels start again at 0 here, so sample 1301 is labelled 1201.
            AddSamples(controller, 1500);
            run.Poll(service);

            string left;
            MachineTrajectoryRecord record = run.Finish(service, plan, 10, DateTime.Now, true, out left);

            Assert.IsNull(left);
            Assert.HasCount(57 + 299, record.Samples);
            Assert.AreEqual(56, record.Samples[56].XMm, 1e-9);
            Assert.AreEqual(1201, record.Samples[57].XMm, 1e-9, "Reading goes on with the newest words, those at the pointer: sample 1301.");
            Assert.AreEqual(1499, record.Samples[record.Samples.Count - 1].XMm, 1e-9, "Sample 1599.");
            Assert.AreEqual(1244, record.LostSamples, "Samples 57 to 1300 were written over before they were read.");
            Assert.IsFalse(record.IsTruncated);
            Assert.AreEqual(0, controller.GatherBufferWords);
            CollectionAssert.AreEqual(SettingsAsFound, RestoredSettings(controller));
        }

        [TestMethod]
        public void Poll_WhenAPageDoesNotComeBackWhole_AsksForItAgainAtTheNextPoll()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            int damaged = 1;
            FakePmacController controller = new FakePmacController(service)
            {
                GatherPageTransform = page => damaged-- > 0 ? page.Substring(0, page.Length / 2) : page
            };
            MotionPlan plan = LinePlan();
            PmacGatherRun run = new PmacGatherRun();
            Assert.IsNull(run.Begin(service, 700.0));
            AddSamples(controller, 30);

            run.Poll(service);
            Assert.IsTrue(controller.IsGathering);
            CollectionAssert.AreEqual(new[] { Read(0, Page) }, PagesRead(service));

            run.Poll(service);
            CollectionAssert.AreEqual(
                new[] { Read(0, Page), Read(0, Page), Read(Page, 55) },
                PagesRead(service),
                "The page is asked for again.");

            string left;
            MachineTrajectoryRecord record = run.Finish(service, plan, 10, DateTime.Now, true, out left);

            Assert.IsNull(left);
            Assert.HasCount(30, record.Samples);
            Assert.IsFalse(record.IsTruncated);
        }
    }
}
