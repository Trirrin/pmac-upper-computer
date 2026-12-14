using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class PmacMotionExecutorTests
    {
        private sealed class Rig
        {
            public readonly FakePmacService Service = new FakePmacService();
            public readonly List<MotionExecutionCompleted> Completions = new List<MotionExecutionCompleted>();
            public readonly List<MotionExecutionProgress> Progress = new List<MotionExecutionProgress>();
            public readonly List<GeoShape> Shapes = new List<GeoShape>();

            public FakePmacController Controller;
            public MotionPlan Plan;
            public string ProgramText;
            public long NowMs;
            public PmacMotionExecutor Executor;
            public PathPlanningOptions Options { get; } = new PathPlanningOptions
            {
                Mapping = new WorkspaceMappingOptions
                {
                    Mode = WorkspaceMappingMode.AnchorToMachineOrigin,
                    InvertY = false
                }
            };

            public static Rig Create(GeoPoint lineStart, GeoPoint lineEnd)
            {
                Rig rig = new Rig();
                FakeStage.SetStage(rig.Service, 0, 0);
                rig.Controller = new FakePmacController(rig.Service);
                rig.Shapes.Add(new LineShape { Start = lineStart, End = lineEnd });
                rig.Plan = rig.Replan();
                rig.ProgramText = new PmacProgramEmitter().Emit(rig.Plan, rig.Options.Emit).ProgramText;
                rig.Executor = new PmacMotionExecutor(rig.Service, () => rig.NowMs);
                rig.Executor.Completed += rig.Completions.Add;
                rig.Executor.ProgressChanged += rig.Progress.Add;
                return rig;
            }

            public MotionPlan Replan()
            {
                return PathPlanningPipeline.CreateDefault().Plan(Shapes, StageBounds.DefaultSoftLimits, Options);
            }

            public double TotalTimeMs
            {
                get { return Plan.SimulatedTrajectory[Plan.SimulatedTrajectory.Count - 1].TimeMs; }
            }

            public string LastCommand
            {
                get { return Service.SentCommands[Service.SentCommands.Count - 1]; }
            }

            /// <summary>Puts the axes where the plan has them at planTimeMs (still moving unless the plan is over) and polls once.</summary>
            public void AdvanceTo(double planTimeMs)
            {
                IReadOnlyList<TrajectorySample> samples = Plan.SimulatedTrajectory;
                TrajectorySample sample = samples[0];
                for (int i = 1; i < samples.Count && samples[i].TimeMs <= planTimeMs; i++)
                {
                    sample = samples[i];
                }
                FakeStage.SetPosition(Service, sample.XMm, sample.YMm);
                FakeStage.SetMoving(Service, planTimeMs < TotalTimeMs);
                NowMs = (long)Math.Round(planTimeMs);
                Executor.Poll();
            }

            public void InstallAndStart()
            {
                Assert.IsTrue(Executor.Install(Plan, ProgramText, null), Executor.StatusMessage);
                Assert.IsNull(Executor.Start(), Executor.StatusMessage);
            }
        }

        private static Rig CreateRig()
        {
            Rig rig = Rig.Create(new GeoPoint(10, 0), new GeoPoint(110, 0));
            Assert.AreEqual(MotionBlockKind.Rapid, rig.Plan.Blocks[0].Kind);
            return rig;
        }

        [TestMethod]
        public void Install_BindsTheVerifiedProgramToThatPlanAndText()
        {
            Rig rig = CreateRig();
            bool asked = false;
            Assert.IsFalse(rig.Executor.IsInstalled);

            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, message => asked = true), rig.Executor.StatusMessage);

            Assert.IsFalse(asked, "An empty PROG must be used without asking.");
            Assert.IsTrue(rig.Executor.IsInstalled);
            Assert.AreEqual(MotionExecutorState.Idle, rig.Executor.State);
            Assert.IsFalse(rig.Executor.StatusIsError);
            Assert.IsTrue(rig.Executor.IsInstalledFor(rig.Plan, rig.ProgramText));
            Assert.IsFalse(rig.Executor.IsInstalledFor(rig.Plan, rig.ProgramText + "\r\n"));
            Assert.IsFalse(rig.Executor.IsInstalledFor(rig.Replan(), rig.ProgramText));
        }

        [TestMethod]
        public void Install_ReplacesAnotherProgramOnlyWhenPermitted()
        {
            Rig rig = CreateRig();
            rig.Controller.SetProgram(10, "RAPID", "X 5 Y 5");

            Assert.IsFalse(rig.Executor.Install(rig.Plan, rig.ProgramText, message => false));

            Assert.IsFalse(rig.Executor.IsInstalled);
            StringAssert.Contains(rig.Executor.StatusMessage, "已取消");
            CollectionAssert.AreEqual(new[] { "RAPID", "X 5 Y 5" }, rig.Controller.GetProgram(10));

            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, message => message.Contains("PROG 10")), rig.Executor.StatusMessage);

            Assert.IsTrue(rig.Executor.IsInstalled);
            Assert.IsTrue(rig.Controller.GetProgram(10).Count > 2);
        }

        [TestMethod]
        public void Install_WhileRunning_IsRefused()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();

            Assert.IsFalse(rig.Executor.Install(rig.Plan, rig.ProgramText, null));

            Assert.IsTrue(rig.Executor.StatusIsError);
            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);
        }

        [TestMethod]
        public void Start_RefusesWhileAnyPreconditionIsMissing()
        {
            Rig rig = CreateRig();

            AssertStartRefused(rig, "尚未下载校验程序");
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);

            rig.Service.IsConnected = false;
            AssertStartRefused(rig, "未连接控制器");
            rig.Service.IsConnected = true;

            rig.Service.VariableResponses["M145 M245"] = "0 1";
            AssertStartRefused(rig, "尚未回零");

            FakeStage.SetStage(rig.Service, 0, 0);
            FakeStage.SetMoving(rig.Service, true);
            AssertStartRefused(rig, "未处于静止状态");

            FakeStage.SetStage(rig.Service, 0, 0);
            FakeStage.SetPosition(rig.Service, 4.2, 0);
            AssertStartRefused(rig, "回到零点");

            FakeStage.SetStage(rig.Service, 0, 0);
            rig.Service.VariableResponses["I113 I114 I213 I214"] = "250000 -118000 160000 -49000";
            AssertStartRefused(rig, "软限位");

            FakeStage.SetStage(rig.Service, 0, 0);
            rig.Service.VariableResponses["I190 I290"] = "1 0";
            AssertStartRefused(rig, "I190/I290");

            rig.Service.VariableResponses["I190 I290"] = "0 1";
            AssertStartRefused(rig, "I190/I290 = 0/1");

            rig.Service.VariableResponses.Remove("I190 I290");
            AssertStartRefused(rig, "读取 I190/I290 失败");
        }

        private static void AssertStartRefused(Rig rig, string expected)
        {
            string error = rig.Executor.Start();

            Assert.IsNotNull(error);
            StringAssert.Contains(error, expected);
            Assert.AreEqual(MotionExecutorState.Idle, rig.Executor.State);
            Assert.IsTrue(rig.Executor.StatusIsError);
            Assert.IsFalse(rig.Service.SentCommands.Any(c => c.StartsWith("&1B", StringComparison.Ordinal)));
        }

        [TestMethod]
        public void Start_WithoutRapidMoves_DoesNotDependOnTheRapidSpeedSelect()
        {
            Rig rig = Rig.Create(new GeoPoint(0, 0), new GeoPoint(50, 0));
            Assert.IsFalse(rig.Plan.Blocks.Any(b => b.Kind == MotionBlockKind.Rapid));
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);
            rig.Service.VariableResponses["I190 I290"] = "0 0";

            Assert.IsNull(rig.Executor.Start(), rig.Executor.StatusMessage);

            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);
        }

        [TestMethod]
        public void Start_RunsTheProgramAndPollingFollowsTheAxesToTheEnd()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();

            Assert.AreEqual("&1B10R", rig.LastCommand);
            Assert.IsTrue(rig.Executor.IsActive);

            double lastTimeMs = -1.0;
            double lastXMm = double.NegativeInfinity;
            for (double t = 100; t < rig.TotalTimeMs; t += 100)
            {
                rig.AdvanceTo(t);
                MotionExecutionProgress progress = rig.Progress[rig.Progress.Count - 1];
                Assert.AreEqual(MotionExecutorState.Running, progress.State);
                Assert.IsTrue(progress.CurrentTimeMs >= lastTimeMs, "Progress time must not go backwards.");
                Assert.IsTrue(progress.CurrentSample.XMm >= lastXMm - 1e-9, "The marker must not move backwards along the line.");
                Assert.IsTrue(progress.CurrentTimeMs <= rig.TotalTimeMs + 1e-6);
                lastTimeMs = progress.CurrentTimeMs;
                lastXMm = progress.CurrentSample.XMm;
            }
            Assert.IsEmpty(rig.Completions);

            rig.AdvanceTo(rig.TotalTimeMs + 200);

            Assert.HasCount(1, rig.Completions);
            Assert.IsTrue(rig.Completions[0].CompletedNormally);
            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State);
            Assert.IsFalse(rig.Executor.IsActive);
            Assert.IsFalse(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Completions[0].Message, "运行完成");
        }

        [TestMethod]
        public void Poll_ReportsAnEarlyStopOnceTheAxesStayIdleBeforeTheEnd()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.AdvanceTo(1000);
            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);

            // The controller halts here: the axes report in position long before the plan ends.
            FakeStage.SetMoving(rig.Service, false);
            for (int i = 0; i < 15; i++)
            {
                rig.NowMs += 100;
                rig.Executor.Poll();
            }
            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);

            rig.NowMs += 100;
            rig.Executor.Poll();

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.HasCount(1, rig.Completions);
            Assert.IsFalse(rig.Completions[0].CompletedNormally);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Completions[0].Message, "到达终点前停止");
        }

        [TestMethod]
        public void Poll_CompletesWhenTheControllerReachesTheEndSoonerThanTheModel()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            IReadOnlyList<TrajectorySample> samples = rig.Plan.SimulatedTrajectory;
            TrajectorySample end = samples[samples.Count - 1];
            FakeStage.SetPosition(rig.Service, end.XMm, end.YMm);

            for (int i = 0; i < 16; i++)
            {
                rig.NowMs += 100;
                rig.Executor.Poll();
            }

            Assert.AreEqual(MotionExecutorState.Completed, rig.Executor.State);
            Assert.IsTrue(rig.Completions[0].CompletedNormally);
            Assert.IsFalse(rig.Executor.StatusIsError);
        }

        [TestMethod]
        public void Poll_AbortsTheProgramOnceTheAxesCannotBeRead()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.Service.VariableResponses.Remove("#1P #2P");

            for (int i = 0; i < 9; i++)
            {
                rig.NowMs += 100;
                rig.Executor.Poll();
            }
            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);
            Assert.IsFalse(rig.Service.SentCommands.Contains("&1A"));

            rig.NowMs += 100;
            rig.Executor.Poll();

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsTrue(rig.Service.SentCommands.Contains("&1A"));
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "连续读取轴状态失败");
        }

        [TestMethod]
        public void Poll_AfterADisconnect_EndsTheRunAsUnconfirmed()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();

            rig.Service.IsConnected = false;
            rig.Executor.Poll();

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "连接已断开");
        }

        [TestMethod]
        public void PauseAndResume_FeedHoldsTheProgramAndResumesIt()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.NowMs = 500;

            rig.Executor.Pause();

            Assert.AreEqual(MotionExecutorState.Paused, rig.Executor.State);
            Assert.AreEqual("&1H", rig.LastCommand);
            Assert.IsTrue(rig.Executor.IsActive);

            rig.NowMs += 60000;
            rig.Executor.Poll();
            Assert.AreEqual(MotionExecutorState.Paused, rig.Executor.State);
            Assert.IsEmpty(rig.Completions);

            rig.Executor.Resume();

            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);
            Assert.AreEqual("&1R", rig.LastCommand);
        }

        [TestMethod]
        public void Pause_WhenTheControllerRefuses_KeepsRunningAndReportsWhy()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.Service.RejectedCommands.Add("&1H");

            rig.Executor.Pause();

            Assert.AreEqual(MotionExecutorState.Running, rig.Executor.State);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "暂停失败");
            StringAssert.Contains(rig.Executor.StatusMessage, "ERR003");
        }

        [TestMethod]
        public void BeginStop_QuickStopsAlongThePathThenEndsTheProgramOnceTheAxesAreStill()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.NowMs = 800;
            FakeStage.SetMoving(rig.Service, true);

            rig.Executor.BeginStop();

            Assert.AreEqual("&1\\", rig.LastCommand);
            Assert.IsTrue(rig.Executor.IsActive);
            rig.NowMs += 100;
            Assert.IsFalse(rig.Executor.PollStop(rig.NowMs));
            Assert.IsFalse(rig.Service.SentCommands.Contains("&1A"));

            FakeStage.SetMoving(rig.Service, false);
            rig.NowMs += 100;
            Assert.IsTrue(rig.Executor.PollStop(rig.NowMs));

            Assert.AreEqual("&1A", rig.LastCommand);
            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.HasCount(1, rig.Completions);
            Assert.IsFalse(rig.Completions[0].CompletedNormally);
            Assert.IsFalse(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Completions[0].Message, "已停止");
        }

        [TestMethod]
        public void PollStop_ReportsWhenTheAxesAreStillButTheProgramCannotBeEnded()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.NowMs = 500;
            rig.Executor.BeginStop();
            rig.Service.RejectedCommands.Add("&1A");

            Assert.IsTrue(rig.Executor.PollStop(600));

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "轴已停止于");
            StringAssert.Contains(rig.Executor.StatusMessage, "结束程序的命令未被接受");
            StringAssert.Contains(rig.Executor.StatusMessage, "ERR003");
        }

        [TestMethod]
        public void BeginStop_EscalatesToAnAbortWhenAQuickStopDoesNotSettle()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            FakeStage.SetMoving(rig.Service, true);
            rig.NowMs = 1000;
            rig.Executor.BeginStop();

            Assert.IsFalse(rig.Executor.PollStop(1600));
            Assert.IsFalse(rig.Service.SentCommands.Contains("&1A"));

            Assert.IsFalse(rig.Executor.PollStop(1700));
            Assert.IsTrue(rig.Service.SentCommands.Contains("&1A"));

            FakeStage.SetMoving(rig.Service, false);
            Assert.IsTrue(rig.Executor.PollStop(1800));

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            StringAssert.Contains(rig.Completions[0].Message, "已中止");
        }

        [TestMethod]
        public void PollStop_ReportsAnUnconfirmedStopWhenTheAxesNeverSettle()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            FakeStage.SetMoving(rig.Service, true);
            rig.NowMs = 0;
            rig.Executor.BeginStop();

            Assert.IsFalse(rig.Executor.PollStop(2199));
            Assert.IsTrue(rig.Executor.PollStop(2200));

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsTrue(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Executor.StatusMessage, "未能确认轴已停止");
        }

        [TestMethod]
        public void BeginStop_WhilePaused_AbortsTheHeldProgram()
        {
            Rig rig = CreateRig();
            rig.InstallAndStart();
            rig.NowMs = 300;
            rig.Executor.Pause();

            rig.Executor.BeginStop();

            Assert.AreEqual("&1A", rig.LastCommand);
            Assert.IsFalse(rig.Service.SentCommands.Contains("&1\\"));
            rig.NowMs += 50;
            Assert.IsTrue(rig.Executor.PollStop(rig.NowMs));

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            Assert.IsFalse(rig.Executor.StatusIsError);
            StringAssert.Contains(rig.Completions[0].Message, "已停止");
        }

        [TestMethod]
        public void Stop_ReturnsOnceTheAxesAreStillAndIsHarmlessWhenNotRunning()
        {
            Rig rig = CreateRig();

            rig.Executor.Stop();

            Assert.AreEqual(MotionExecutorState.Idle, rig.Executor.State);
            Assert.IsEmpty(rig.Service.SentCommands);

            rig.InstallAndStart();
            rig.Executor.Stop();

            Assert.AreEqual(MotionExecutorState.Stopped, rig.Executor.State);
            StringAssert.Contains(rig.Executor.StatusMessage, "已停止");
        }

        [TestMethod]
        public void OnConnectionChanged_ForgetsTheVerifiedProgram()
        {
            Rig rig = CreateRig();
            Assert.IsTrue(rig.Executor.Install(rig.Plan, rig.ProgramText, null), rig.Executor.StatusMessage);

            rig.Executor.OnConnectionChanged();

            Assert.IsFalse(rig.Executor.IsInstalled);
            Assert.IsFalse(rig.Executor.IsInstalledFor(rig.Plan, rig.ProgramText));
        }
    }
}
