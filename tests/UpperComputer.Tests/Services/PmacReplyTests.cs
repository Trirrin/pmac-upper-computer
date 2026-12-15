using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class PmacReplyTests
    {
        [TestMethod]
        public void IsCleanAck_AcceptsOnlyAckTerminatedRepliesWithoutErrorReport()
        {
            // Status words recorded from the Clipper on 2026-12-10: COMM_EOT (0x80000000) plus the character count.
            Assert.IsTrue(PmacPcommService.IsCleanAck(-2147483637, "Turbo PMAC"));
            Assert.IsTrue(PmacPcommService.IsCleanAck(-2147483646, "1"));
            Assert.IsTrue(PmacPcommService.IsCleanAck(unchecked((int)0x80000000), string.Empty));
            Assert.IsTrue(PmacPcommService.IsCleanAck(unchecked((int)0x80000000), null));

            Assert.IsFalse(PmacPcommService.IsCleanAck(unchecked((int)0xC0000000), string.Empty), "COMM_TIMEOUT");
            Assert.IsFalse(PmacPcommService.IsCleanAck(unchecked((int)0xE0000000), string.Empty), "COMM_ERROR");
            Assert.IsFalse(PmacPcommService.IsCleanAck(0, string.Empty));
            Assert.IsFalse(PmacPcommService.IsCleanAck(unchecked((int)0x80000000), "\aERR003\r"), "Rejected command");
            Assert.IsFalse(PmacPcommService.IsCleanAck(unchecked((int)0x80000000), "ERR: boom"));
        }

        [TestMethod]
        public void Describe_TranslatesPmacErrorCodesAndFallsBackToCleanedText()
        {
            Assert.AreEqual("ERR003：数据错误或无法识别的命令", PmacCommandError.Describe("\aERR003\r\n"));
            Assert.AreEqual("ERR017：电机已离开停止位置，不能恢复运行", PmacCommandError.Describe("\aERR017"));
            Assert.AreEqual("ERR042", PmacCommandError.Describe("\aERR042\r"));
            Assert.AreEqual("ERR: 未连接", PmacCommandError.Describe("ERR: 未连接"));
            Assert.AreEqual("控制器无应答", PmacCommandError.Describe(null));
            Assert.AreEqual("控制器无应答", PmacCommandError.Describe("\r\n"));
        }

        [TestMethod]
        public void IsError_RecognisesTheReportedCode()
        {
            // Reply recorded from the Clipper on 2026-12-15 to LIST PROG 10, which did not exist.
            Assert.IsTrue(PmacCommandError.IsError("\aERR003\r\n", "003"));
            Assert.IsFalse(PmacCommandError.IsError("\aERR015\r\n", "003"));
            Assert.IsFalse(PmacCommandError.IsError(null, "003"));
        }

        [TestMethod]
        public void TryReadMotionFlags_ReadsTheBatchOrFallsBackToSingleVariables()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            service.VariableResponses["M137 M237 M140 M240"] = "1 0 0 1";
            bool xMoving;
            bool yMoving;
            bool xInPosition;
            bool yInPosition;

            Assert.IsTrue(PmacStageTelemetry.TryReadMotionFlags(service, out xMoving, out yMoving, out xInPosition, out yInPosition));
            Assert.IsTrue(xMoving);
            Assert.IsFalse(yMoving);
            Assert.IsFalse(xInPosition);
            Assert.IsTrue(yInPosition);

            service.VariableResponses.Remove("M137 M237 M140 M240");
            service.VariableResponses["M137"] = "0";
            service.VariableResponses["M237"] = "1";
            service.VariableResponses["M140"] = "1";
            service.VariableResponses["M240"] = "0";
            Assert.IsTrue(PmacStageTelemetry.TryReadMotionFlags(service, out xMoving, out yMoving, out xInPosition, out yInPosition));
            Assert.IsFalse(xMoving);
            Assert.IsTrue(yMoving);
            Assert.IsTrue(xInPosition);
            Assert.IsFalse(yInPosition);

            service.VariableResponses.Remove("M240");
            Assert.IsFalse(PmacStageTelemetry.TryReadMotionFlags(service, out xMoving, out yMoving, out xInPosition, out yInPosition));

            service.IsConnected = false;
            Assert.IsFalse(PmacStageTelemetry.TryReadMotionFlags(null, out xMoving, out yMoving, out xInPosition, out yInPosition));
        }

        [TestMethod]
        public void TryReadRapidSpeedSelect_ReadsBothSelectorsOrFails()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            service.VariableResponses["I190 I290"] = "1 0";
            double motor1;
            double motor2;

            Assert.IsTrue(PmacStageTelemetry.TryReadRapidSpeedSelect(service, out motor1, out motor2));
            Assert.AreEqual(1.0, motor1);
            Assert.AreEqual(0.0, motor2);

            service.VariableResponses.Remove("I190 I290");
            service.VariableResponses["I190"] = "1";
            Assert.IsFalse(PmacStageTelemetry.TryReadRapidSpeedSelect(service, out motor1, out motor2));
            Assert.AreEqual(0.0, motor1);
            Assert.AreEqual(0.0, motor2);
        }
    }
}
