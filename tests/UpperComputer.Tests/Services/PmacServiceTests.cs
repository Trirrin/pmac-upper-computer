using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class PmacServiceTests
    {
        [TestMethod]
        public void GetStatus_BeforeConnect_ReportsNoPositionOrHomedState()
        {
            IPmacService service = new PmacPcommService();

            MachineStatus status = service.GetStatus();

            Assert.IsFalse(service.IsConnected);
            Assert.IsNull(status.PosX);
            Assert.IsNull(status.PosY);
            Assert.IsNull(status.IsHomed);
        }
    }
}
