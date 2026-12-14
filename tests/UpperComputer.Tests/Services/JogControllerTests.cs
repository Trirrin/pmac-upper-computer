using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class JogControllerTests
    {
        [TestMethod]
        public void PressRightAndRelease_WritesXSpeedStartsPositiveJogAndStops()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            JogController controller = new JogController(pmac);

            controller.HandleKeyDown(JogKey.Right);
            Assert.AreEqual(JogDirection.Positive, controller.XDirection);
            Assert.AreEqual(JogDirection.None, controller.YDirection);
            Assert.IsTrue(controller.IsMoving);

            controller.HandleKeyUp(JogKey.Right);
            Assert.AreEqual(JogDirection.None, controller.XDirection);
            Assert.IsFalse(controller.IsMoving);

            CollectionAssert.AreEqual(
                new[] { "I122=10", "#1J+", "#1J/" },
                pmac.SentCommands);
        }

        [TestMethod]
        public void PressLeftAndRelease_StartsNegativeXJogAndStops()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            JogController controller = new JogController(pmac);

            controller.HandleKeyDown(JogKey.Left);
            controller.HandleKeyUp(JogKey.Left);

            CollectionAssert.AreEqual(
                new[] { "I122=10", "#1J-", "#1J/" },
                pmac.SentCommands);
        }

        [TestMethod]
        public void PressUpAndDown_ControlsMotor2NegativeForUpAndPositiveForDownWithoutRewritingSpeed()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            JogController controller = new JogController(pmac);

            controller.HandleKeyDown(JogKey.Up);
            Assert.AreEqual(JogDirection.Negative, controller.YDirection);
            controller.HandleKeyUp(JogKey.Up);

            controller.HandleKeyDown(JogKey.Down);
            Assert.AreEqual(JogDirection.Positive, controller.YDirection);
            controller.HandleKeyUp(JogKey.Down);

            CollectionAssert.AreEqual(
                new[] { "I222=10", "#2J-", "#2J/", "#2J+", "#2J/" },
                pmac.SentCommands);
        }

        [TestMethod]
        public void RepeatedKeyDownWhileHeld_DoesNotResendCommands()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            JogController controller = new JogController(pmac);

            controller.HandleKeyDown(JogKey.Right);
            controller.HandleKeyDown(JogKey.Right);
            controller.HandleKeyDown(JogKey.Right);

            CollectionAssert.AreEqual(
                new[] { "I122=10", "#1J+" },
                pmac.SentCommands);
        }

        [TestMethod]
        public void SimultaneousRightAndUp_JogsBothAxesAndStopsEachIndependently()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            JogController controller = new JogController(pmac);

            controller.HandleKeyDown(JogKey.Right);
            controller.HandleKeyDown(JogKey.Up);
            Assert.AreEqual(JogDirection.Positive, controller.XDirection);
            Assert.AreEqual(JogDirection.Negative, controller.YDirection);

            controller.HandleKeyUp(JogKey.Right);
            Assert.AreEqual(JogDirection.None, controller.XDirection);
            Assert.AreEqual(JogDirection.Negative, controller.YDirection);

            controller.HandleKeyUp(JogKey.Up);
            Assert.AreEqual(JogDirection.None, controller.YDirection);
            Assert.IsFalse(controller.IsMoving);

            CollectionAssert.AreEqual(
                new[] { "I122=10", "#1J+", "I222=10", "#2J-", "#1J/", "#2J/" },
                pmac.SentCommands);
        }

        [TestMethod]
        public void OppositeKeysOnSameAxis_StopsAxisDuringOverlapAndResumesRemainingKey()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            JogController controller = new JogController(pmac);

            controller.HandleKeyDown(JogKey.Right);
            controller.HandleKeyDown(JogKey.Left);
            Assert.AreEqual(JogDirection.None, controller.XDirection);

            controller.HandleKeyUp(JogKey.Right);
            Assert.AreEqual(JogDirection.Negative, controller.XDirection);

            controller.HandleKeyUp(JogKey.Left);
            Assert.AreEqual(JogDirection.None, controller.XDirection);

            CollectionAssert.AreEqual(
                new[] { "I122=10", "#1J+", "#1J/", "#1J-", "#1J/" },
                pmac.SentCommands);
        }

        [TestMethod]
        public void SetSpeed_ClampsBoundsAndAppliesNewSpeedOnNextJog()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            JogController controller = new JogController(pmac);

            Assert.AreEqual(JogController.MinSpeedMmPerSec, controller.SetSpeed(0.1), 1e-6);
            Assert.AreEqual(JogController.MaxSpeedMmPerSec, controller.SetSpeed(120.0), 1e-6);
            Assert.AreEqual(2.5, controller.SetSpeed(2.5), 1e-6);

            controller.HandleKeyDown(JogKey.Right);
            controller.HandleKeyUp(JogKey.Right);

            controller.SetSpeed(25.0);
            controller.HandleKeyDown(JogKey.Right);
            controller.HandleKeyUp(JogKey.Right);

            CollectionAssert.AreEqual(
                new[] { "I122=2.5", "#1J+", "#1J/", "I122=25", "#1J+", "#1J/" },
                pmac.SentCommands);
        }

        [TestMethod]
        public void DisconnectedService_IgnoresKeyDownAndKeyUpWithoutSendingCommands()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = false };
            JogController controller = new JogController(pmac);

            controller.HandleKeyDown(JogKey.Right);
            controller.HandleKeyUp(JogKey.Right);

            Assert.IsEmpty(pmac.SentCommands);
            Assert.IsFalse(controller.IsMoving);
        }

        [TestMethod]
        public void KeyUpWhenIdle_DoesNotSendSpuriousStop()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            JogController controller = new JogController(pmac);

            controller.HandleKeyUp(JogKey.Right);
            controller.HandleKeyUp(JogKey.Up);

            Assert.IsEmpty(pmac.SentCommands);
        }

        [TestMethod]
        public void StopAll_DefaultStopsOnlyActiveAxes_ForceStopStopsBothAxes()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            JogController controller = new JogController(pmac);

            controller.StopAll(false);
            Assert.IsEmpty(pmac.SentCommands);

            controller.HandleKeyDown(JogKey.Up);
            controller.StopAll(false);
            CollectionAssert.AreEqual(new[] { "I222=10", "#2J-", "#2J/" }, pmac.SentCommands);

            pmac.SentCommands.Clear();
            controller.StopAll(true);
            CollectionAssert.AreEqual(new[] { "#1J/", "#2J/" }, pmac.SentCommands);
        }

        [TestMethod]
        public void SpeedWriteError_AbortsJogAndRecordsError()
        {
            FakePmacService pmac = new FakePmacService
            {
                IsConnected = true,
                CommandHandler = cmd => cmd.StartsWith("I122=") ? "\u0007ERR003" : string.Empty
            };
            JogController controller = new JogController(pmac);

            controller.HandleKeyDown(JogKey.Right);

            Assert.AreEqual(JogDirection.None, controller.XDirection);
            Assert.IsFalse(controller.IsMoving);
            Assert.IsFalse(string.IsNullOrEmpty(controller.LastError));
            CollectionAssert.AreEqual(new[] { "I122=10" }, pmac.SentCommands);
        }

        [TestMethod]
        public void OnConnectionChanged_ClearsSpeedCacheSoReconnectReappliesSpeed()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            JogController controller = new JogController(pmac);

            controller.HandleKeyDown(JogKey.Right);
            controller.HandleKeyUp(JogKey.Right);

            pmac.IsConnected = false;
            controller.OnConnectionChanged();
            pmac.IsConnected = true;
            controller.OnConnectionChanged();

            controller.HandleKeyDown(JogKey.Right);
            controller.HandleKeyUp(JogKey.Right);

            Assert.AreEqual(2, pmac.SentCommands.Count(c => c == "I122=10"));
        }

        [TestMethod]
        public void Telemetry_TryReadPosition_ParsesBatchResponseWithControlChars()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            pmac.VariableResponses["#1P #2P"] = "12345.5\r-6789.0\r\x06";

            double xMm;
            double yMm;
            bool ok = PmacStageTelemetry.TryReadPosition(pmac, out xMm, out yMm);

            Assert.IsTrue(ok);
            Assert.AreEqual(12.3455, xMm, 1e-6);
            Assert.AreEqual(-6.789, yMm, 1e-6);
        }

        [TestMethod]
        public void Telemetry_TryReadPosition_FallsBackToSeparateQueries()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            pmac.VariableResponses["#1P #2P"] = "ERR";
            pmac.VariableResponses["#1P"] = "25000";
            pmac.VariableResponses["#2P"] = "-15000";

            double xMm;
            double yMm;
            bool ok = PmacStageTelemetry.TryReadPosition(pmac, out xMm, out yMm);

            Assert.IsTrue(ok);
            Assert.AreEqual(25.0, xMm, 1e-6);
            Assert.AreEqual(-15.0, yMm, 1e-6);
        }

        [TestMethod]
        public void Telemetry_ReadSoftLimits_UsesControllerValuesWhenValidAndFallsBackWhenDisabled()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            pmac.VariableResponses["I113 I114 I213 I214"] = "250000\r-100000\r150000\r-40000\r";

            StageBounds bounds = PmacStageTelemetry.ReadSoftLimits(pmac);
            Assert.IsTrue(bounds.FromController);
            Assert.AreEqual(-100.0, bounds.XMinMm, 1e-6);
            Assert.AreEqual(250.0, bounds.XMaxMm, 1e-6);
            Assert.AreEqual(-40.0, bounds.YMinMm, 1e-6);
            Assert.AreEqual(150.0, bounds.YMaxMm, 1e-6);

            pmac.VariableResponses["I113 I114 I213 I214"] = "0\r0\r0\r0\r";
            StageBounds fallback = PmacStageTelemetry.ReadSoftLimits(pmac);
            Assert.IsFalse(fallback.FromController);
            Assert.AreEqual(StageBounds.DefaultSoftLimits.XMinMm, fallback.XMinMm, 1e-6);
            Assert.AreEqual(StageBounds.DefaultSoftLimits.XMaxMm, fallback.XMaxMm, 1e-6);
            Assert.AreEqual(StageBounds.DefaultSoftLimits.YMinMm, fallback.YMinMm, 1e-6);
            Assert.AreEqual(StageBounds.DefaultSoftLimits.YMaxMm, fallback.YMaxMm, 1e-6);
        }
    }
}
