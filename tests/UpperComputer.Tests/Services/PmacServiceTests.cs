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
            Assert.IsNull(status.HomingState);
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

        [TestMethod]
        public void ReadMachineStatus_WhenConnected_ReportsTheStateOfTheHomingPlc()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            service.VariableResponses["P3000"] = "916";

            MachineStatus status = PmacStageTelemetry.ReadMachineStatus(service);

            Assert.AreEqual(916, status.HomingState);
            CollectionAssert.Contains(service.ReadQueries, "P3000");
        }

        [TestMethod]
        public void ReadMachineStatus_WhenTheHomingPlcStateIsNotAWholeNumber_LeavesItUnread()
        {
            foreach (string answer in new[] { "", "ERR003", "9.5", "-1" })
            {
                FakePmacService service = new FakePmacService { IsConnected = true };
                service.VariableResponses["P3000"] = answer;

                MachineStatus status = PmacStageTelemetry.ReadMachineStatus(service);

                Assert.IsNull(status.HomingState, "P3000 answered " + answer);
            }
        }
    }
}
