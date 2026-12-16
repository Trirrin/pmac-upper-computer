using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Services;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class PmacHomingCycleTests
    {
        private static readonly int[] EveryFaultCode =
        {
            1, 2, 3, 4, 5, 11, 12, 13, 14, 15, 16, 21, 22, 23, 24, 25, 26, 40, 41
        };

        [TestMethod]
        public void EveryFaultThePlcIssues_HasAReason()
        {
            foreach (int code in EveryFaultCode)
            {
                string reason = PmacHomingCycle.DescribeFault(code);

                Assert.IsFalse(string.IsNullOrWhiteSpace(reason), "fault " + code);
                Assert.IsFalse(reason.Contains("未知"), "fault " + code);
            }
        }

        [TestMethod]
        public void FaultsSharedByBothAxes_DifferOnlyInTheAxis()
        {
            for (int fault = 1; fault <= 6; fault++)
            {
                string x = PmacHomingCycle.DescribeFault(10 + fault);
                string y = PmacHomingCycle.DescribeFault(20 + fault);

                Assert.IsTrue(x.StartsWith("X "), "fault " + (10 + fault));
                Assert.AreEqual("Y" + x.Substring(1), y, "fault " + (20 + fault));
            }
        }

        [TestMethod]
        public void RefusedStarts_SayThatHomingDidNotStart()
        {
            for (int code = 1; code <= 5; code++)
            {
                StringAssert.Contains(PmacHomingCycle.DescribeFault(code), "回零未启动", "fault " + code);
            }
        }

        [TestMethod]
        public void FaultThePlcDoesNotIssue_IsCalledUnknown()
        {
            Assert.IsTrue(PmacHomingCycle.DescribeFault(30).Contains("未知"));
            Assert.IsTrue(PmacHomingCycle.DescribeFault(0).Contains("未知"));
        }

        [TestMethod]
        public void TryGetFaultCode_AStateOf900OrMoreCarriesItsFaultCode()
        {
            int code;

            Assert.IsTrue(PmacHomingCycle.TryGetFaultCode(916, out code));
            Assert.AreEqual(16, code);
            Assert.IsTrue(PmacHomingCycle.TryGetFaultCode(999, out code));
            Assert.AreEqual(99, code);
        }

        [TestMethod]
        public void TryGetFaultCode_OtherStatesCarryNoFault()
        {
            foreach (int state in new[] { 0, 1, 10, 100, 899, 1000 })
            {
                int code;

                Assert.IsFalse(PmacHomingCycle.TryGetFaultCode(state, out code), "state " + state);
            }
        }

        [TestMethod]
        public void IsInProgress_HoldsFromTheStartRequestUntilThePlcReportsAnOutcome()
        {
            Assert.IsTrue(PmacHomingCycle.IsInProgress(1));
            Assert.IsTrue(PmacHomingCycle.IsInProgress(10));

            foreach (int state in new[] { 0, 100, 916 })
            {
                Assert.IsFalse(PmacHomingCycle.IsInProgress(state), "state " + state);
            }
        }
    }
}
