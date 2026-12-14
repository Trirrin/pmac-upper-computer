using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;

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

        [TestMethod]
        public void ReadMachineStatus_WhenConnected_ReadsPositionAndHomedState()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            service.VariableResponses["#1P #2P"] = "12500 -4500";
            service.VariableResponses["M145 M245"] = "1 1";

            MachineStatus status = PmacStageTelemetry.ReadMachineStatus(service);

            Assert.AreEqual("PcommServer 已连接", status.ConnectionText);
            Assert.IsNotNull(status.PosX);
            Assert.IsNotNull(status.PosY);
            Assert.AreEqual(12.5, status.PosX.Value, 1e-6);
            Assert.AreEqual(-4.5, status.PosY.Value, 1e-6);
            Assert.AreEqual(true, status.IsHomed);
        }

        [TestMethod]
        public void ReadMachineStatus_WhenOnlyOneAxisHomed_ReportsNotHomed()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            service.VariableResponses["#1P #2P"] = "0 0";
            service.VariableResponses["M145 M245"] = "1 0";

            MachineStatus status = PmacStageTelemetry.ReadMachineStatus(service);

            Assert.AreEqual(false, status.IsHomed);
        }
    }
}
