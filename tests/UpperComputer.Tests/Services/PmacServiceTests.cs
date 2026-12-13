using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class PmacServiceTests
    {
        [TestMethod]
        public void Connect_ReturnsTrue()
        {
            IPmacService service = new MockPmacService();

            bool connected = service.Connect();

            Assert.IsTrue(connected, "MockPmacService.Connect() should succeed.");
            Assert.IsTrue(service.IsConnected);
        }

        [TestMethod]
        public void GetStatus_AfterConnect_ReturnsReadableStatus()
        {
            IPmacService service = new MockPmacService();
            Assert.IsTrue(service.Connect());

            MachineStatus status = service.GetStatus();

            Assert.IsNotNull(status);
            Assert.IsTrue(status.IsHomed);
            Assert.IsFalse(string.IsNullOrEmpty(status.ConnectionText));
        }
    }
}
