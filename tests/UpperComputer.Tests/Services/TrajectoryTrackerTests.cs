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

        private static TrajectorySample Sample(double timeMs, int xmm)
        {
            return new TrajectorySample(timeMs, xmm, 0, 0, 0, 0, false, -1);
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
    }
}
