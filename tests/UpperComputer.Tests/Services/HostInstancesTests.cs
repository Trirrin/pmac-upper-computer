using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Services;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class HostInstancesTests
    {
        [TestMethod]
        public void OtherThanCurrent_NeverListsTheCurrentProcess()
        {
            int current = Process.GetCurrentProcess().Id;

            CollectionAssert.DoesNotContain(HostInstances.OtherThanCurrent(), current);
        }
    }
}
