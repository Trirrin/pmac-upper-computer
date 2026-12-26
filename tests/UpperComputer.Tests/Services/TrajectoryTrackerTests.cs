using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class TrajectoryTrackerTests
    {
        // x runs 0..10 over indices 0..10, then back 9..0 over indices 11..20; one sample per 100 ms.
        private static TrajectorySample[] OutAndBack()
        {
            List<TrajectorySample> samples = new List<TrajectorySample>();
            for (int i = 0; i <= 10; i++)
            {
                samples.Add(Sample(i * 100.0, i));
            }
            for (int i = 9; i >= 0; i--)
            {
                samples.Add(Sample((20 - i) * 100.0, i));
            }
            return samples.ToArray();
        }

        // x runs 0..10 cutting, then back 9..0 by a RAPID move on a line 0.02 mm beside it, as the last
        // traverse of dp-stool.dxf runs along a contour; one sample per 100 ms.
        private static TrajectorySample[] CutOutAndRapidBack()
        {
            List<TrajectorySample> samples = new List<TrajectorySample>();
            for (int i = 0; i <= 10; i++)
            {
                samples.Add(Sample(i * 100.0, i, 0.0, false));
            }
            for (int i = 9; i >= 0; i--)
            {
                samples.Add(Sample((20 - i) * 100.0, i, 0.02, true));
            }
            return samples.ToArray();
        }

        private static TrajectorySample Sample(double timeMs, int xmm)
        {
            return Sample(timeMs, xmm, 0.0, false);
        }

        private static TrajectorySample Sample(double timeMs, double xmm, double ymm, bool isRapid)
        {
            return new TrajectorySample(timeMs, xmm, ymm, 0, 0, 0, isRapid, -1);
        }

        [TestMethod]
        public void WithoutSamples_ReturnsMinusIndexAndNoTotalTime()
        {
            TrajectoryTracker tracker = new TrajectoryTracker(null);

            Assert.AreEqual(-1, tracker.Advance(0, 0, 1000));
            Assert.AreEqual(0.0, tracker.TotalTimeMs);
        }

        [TestMethod]
        public void Advance_MatchesTheNearestSampleNoLaterThanTheTimeGate()
        {
            TrajectoryTracker tracker = new TrajectoryTracker(OutAndBack());

            // The axes are already at the far end, but only the first 300 ms of the plan may be matched.
            Assert.AreEqual(3, tracker.Advance(10, 0, 0));
            Assert.AreEqual(5, tracker.Advance(5, 0, 250));
            Assert.AreEqual(10, tracker.Advance(10, 0, 900));
            Assert.AreEqual(2000.0, tracker.TotalTimeMs);
        }

        [TestMethod]
        public void Advance_NeverMovesBackToAnEarlierSample()
        {
            TrajectoryTracker tracker = new TrajectoryTracker(OutAndBack());

            Assert.AreEqual(5, tracker.Advance(5, 0, 250));
            Assert.AreEqual(5, tracker.Advance(0, 0, 300));
        }

        [TestMethod]
        public void Advance_PrefersTheEarliestOfEquallyDistantSamples()
        {
            TrajectoryTracker tracker = new TrajectoryTracker(OutAndBack());

            // x = 0 is both the first and the last sample; the outbound pass is the current one.
            Assert.AreEqual(0, tracker.Advance(0, 0, 5000));
            Assert.AreEqual(10, tracker.Advance(10, 0, 5000));
            Assert.AreEqual(20, tracker.Advance(0, 0, 5000));
        }

        [TestMethod]
        public void Advance_KeepsToThePassTheAxesAreOn_WhenALaterRapidRunsBesideIt()
        {
            TrajectoryTracker tracker = new TrajectoryTracker(CutOutAndRapidBack());

            // The axes cut out along the line, 0.1 mm beside it: nearer to the RAPID move that comes back
            // along it than to the samples of the cutting pass, for all that the time gate can tell.
            Assert.AreEqual(0, tracker.Advance(0, 0, 0));
            for (int i = 1; i <= 5; i++)
            {
                Assert.AreEqual(i, tracker.Advance(i + 0.2, 0.1, 5000), "The axes are on the cutting pass.");
            }

            // The axes stand still: the match waits with them.
            Assert.AreEqual(5, tracker.Advance(5.2, 0.1, 30000));
            for (int i = 6; i <= 10; i++)
            {
                Assert.AreEqual(i, tracker.Advance(i + 0.2, 0.1, 30000), "The axes are on the cutting pass.");
            }

            // The axes come back by the RAPID move.
            Assert.AreEqual(11, tracker.Advance(9, 0.02, 31000));
            Assert.AreEqual(15, tracker.Advance(5, 0.02, 32000));
            Assert.AreEqual(20, tracker.Advance(0, 0.02, 33000));
        }

        [TestMethod]
        public void Advance_WhenSamplesWereLost_LetsThePlanAdvanceAsFarAsTheAxesTravelled()
        {
            TrajectoryTracker tracker = new TrajectoryTracker(CutOutAndRapidBack());

            Assert.AreEqual(0, tracker.Advance(0, 0, 0));

            // Nothing was read for 900 ms, while the axes cut on to the end of the line.
            Assert.AreEqual(10, tracker.Advance(10, 0, 900));

            // Nor for a second, while they came back by the RAPID move.
            Assert.AreEqual(20, tracker.Advance(0, 0.02, 1900));
        }
    }
}
