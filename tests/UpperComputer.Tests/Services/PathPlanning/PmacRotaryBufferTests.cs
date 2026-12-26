using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services.PathPlanning
{
    [TestClass]
    public class PmacRotaryBufferTests
    {
        private const int BufferWords = 100;

        // A failed assertion must not leave the port closed to questions for the tests that follow.
        [TestCleanup]
        public void LeaveNoRotaryBufferOpenForTheOtherTests()
        {
            PmacRotaryBuffer.Discard(new FakePmacService { IsConnected = true }, 1);
        }

        /// <summary>The statements between OPEN PROG and CLOSE of a program text; the first is on line 5 of it.</summary>
        private static IReadOnlyList<ProgramStatement> Body(params string[] statements)
        {
            StringBuilder text = new StringBuilder("CLOSE\r\n&1\r\nUNDEFINE ALL\r\nOPEN PROG 10 CLEAR\r\n");
            for (int i = 0; i < statements.Length; i++)
            {
                text.Append(statements[i]).Append("\r\n");
            }
            return PmacProgramText.Parse(text.Append("CLOSE\r\n").ToString()).Body;
        }

        /// <summary>21 statements of 41 words: more than the 36 words a buffer of 100 leaves for lines.</summary>
        private static List<string> LongerThanTheBuffer()
        {
            List<string> program = new List<string> { "ABS", "NORMAL K-1", "PVT 50", "X 1.5:0.5 Y 2:0", "DWELL 0" };
            for (int i = 0; i < 13; i++)
            {
                program.Add(string.Format(CultureInfo.InvariantCulture, "X {0} Y {1}", i, i + 1));
            }
            program.Add("DWELL 0");
            program.Add("X 1:2 Y 3:4");
            program.Add("ABS");
            return program;
        }

        /// <summary>A plan and its program text: a RAPID move to the start of a line, then the cut along it.</summary>
        private static void LineProgram(out MotionPlan plan, out string programText)
        {
            PathPlanningOptions options = new PathPlanningOptions
            {
                Mapping = new WorkspaceMappingOptions
                {
                    Mode = WorkspaceMappingMode.AnchorToMachineOrigin,
                    InvertY = false
                }
            };
            List<GeoShape> shapes = new List<GeoShape>
            {
                new LineShape { Start = new GeoPoint(10, 0), End = new GeoPoint(110, 0) }
            };
            plan = PathPlanningPipeline.CreateDefault().Plan(shapes, StageBounds.DefaultSoftLimits, options);
            programText = new PmacProgramEmitter().Emit(plan, options.Emit).ProgramText;
        }

        /// <summary>One rotary buffer of <see cref="BufferWords"/> words on a controller at rest at (12, 34) mm.</summary>
        private sealed class Rig
        {
            public readonly FakePmacService Service = new FakePmacService();
            public readonly FakePmacController Controller;
            public readonly PmacRotaryBuffer Buffer;

            public Rig(int words = BufferWords)
            {
                FakeStage.SetStage(Service, 12, 34);
                Controller = new FakePmacController(Service);
                Buffer = new PmacRotaryBuffer(Service, 1, words);
            }

            /// <summary>Defines and opens the buffer for a program of these statements, and sizes its feeder.</summary>
            public PmacRotaryFeeder Open(params string[] statements)
            {
                Assert.IsNull(Buffer.Define());
                Assert.IsNull(Buffer.Open());

                PmacRotaryFeeder feeder;
                string not = PmacRotaryFeeder.Size(Body(statements), Controller.RotaryWords(1), out feeder);
                Assert.IsNull(not);
                return feeder;
            }

            public string LastCommand
            {
                get { return Service.SentCommands[Service.SentCommands.Count - 1]; }
            }
        }

        /// <summary>From now on the controller answers <paramref name="command"/> with <paramref name="reply"/> instead of handling it.</summary>
        private static void AnswerWith(FakePmacService service, string command, string reply)
        {
            Func<string, string> inner = service.CommandHandler;
            service.CommandHandler = c => c == command ? reply : inner(c);
        }

        // Longer than one transfer block: the reply does not come back whole, so the command goes unanswered.
        private static readonly string CutReply = new string(' ', 1500);

        [TestMethod]
        public void Define_ReservesTheWords_AndIsRefusedWhileAGatherBufferExists()
        {
            Rig rig = new Rig(400);
            int size = rig.Controller.Size;

            Assert.IsNull(rig.Buffer.Define());

            Assert.AreEqual("&1 DEFINE ROT 400", rig.LastCommand);
            Assert.AreEqual(400, rig.Controller.RotaryWords(1));
            Assert.AreEqual(size - 400, rig.Controller.Size, "The words come out of what SIZE reports as free.");
            Assert.IsTrue(rig.Buffer.IsDefined);
            Assert.IsFalse(PmacRotaryBuffer.IsOpenOnPort, "A buffer that is only defined keeps no command.");

            FakePmacService gathering = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(gathering);
            string ignored;
            Assert.IsTrue(gathering.TrySendCommand("DEFINE GATHER 100", out ignored));

            string refused = new PmacRotaryBuffer(gathering, 1, 400).Define();

            StringAssert.Contains(refused, "&1 DEFINE ROT 400");
            StringAssert.Contains(refused, "ERR003");
            Assert.AreEqual(0, controller.RotaryWords(1));
        }

        [TestMethod]
        public void Open_PointsTheCoordinateSystemAtItsProgram_ClosesWhateverWasOpen_AndOpensTheBufferForEntry()
        {
            Rig rig = new Rig();
            Assert.IsNull(rig.Buffer.Define());
            rig.Service.SentCommands.Clear();

            Assert.IsNull(rig.Buffer.Open());

            // The scale of the position registers is asked for first: once the buffer is open, an I-variable is kept as a program line.
            CollectionAssert.AreEqual(new[] { "I108 I208", "&1B0", "CLOSE", "OPEN ROT" }, rig.Service.SentCommands);
            CollectionAssert.AreEqual(new double[] { 3072.0, 3072.0 }, PmacRotaryBuffer.PositionRegisterUnitsPerCount);
            Assert.IsTrue(rig.Controller.IsRotaryOpen);
            Assert.IsTrue(rig.Buffer.IsOpen);
            Assert.IsTrue(PmacRotaryBuffer.IsOpenOnPort);
        }

        [TestMethod]
        public void Open_WhenTheScaleOfThePositionRegistersIsNotAnswered_OpensTheBufferAllTheSame_AndThePositionStaysUnread()
        {
            Rig rig = new Rig();
            rig.Service.RejectedCommands.Add("I108 I208");
            Assert.IsNull(rig.Buffer.Define());

            Assert.IsNull(rig.Buffer.Open());

            Assert.IsTrue(rig.Buffer.IsOpen);
            Assert.IsNull(PmacRotaryBuffer.PositionRegisterUnitsPerCount);
            double xMm;
            double yMm;
            Assert.IsFalse(PmacStageTelemetry.TryReadPosition(rig.Service, out xMm, out yMm));
            Assert.AreEqual("OPEN ROT", rig.LastCommand, "A position that cannot be converted is not asked for either.");
        }

        [TestMethod]
        public void Open_WhenTheControllerRefuses_OpenRotLeavesNothingOpen_AndTheWordsCanBeGivenBack()
        {
            Rig rig = new Rig();
            Assert.IsNull(rig.Buffer.Define());
            AnswerWith(rig.Service, "OPEN ROT", "\aERR007\r\n");

            string refused = rig.Buffer.Open();

            StringAssert.Contains(refused, "OPEN ROT");
            StringAssert.Contains(refused, "ERR007");
            Assert.IsFalse(rig.Buffer.IsOpen);
            Assert.IsFalse(rig.Controller.IsRotaryOpen);
            Assert.IsFalse(PmacRotaryBuffer.IsOpenOnPort);

            Assert.IsNull(rig.Buffer.Delete());
            Assert.AreEqual(0, rig.Controller.RotaryWords(1));
        }

        [TestMethod]
        public void Fill_SendsInOrderEveryLineThatFits_AndNotOneBeyondTheWordsOfTheBuffer()
        {
            Rig rig = new Rig();
            List<string> program = LongerThanTheBuffer();
            PmacRotaryFeeder feeder = rig.Open(program.ToArray());
            rig.Service.SentCommands.Clear();

            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));

            Assert.AreEqual(0, refused);
            // 1 + 2 + 1 + 4 + 1 words, 13 moves of two, then a dwell: the 36 words left of the buffer by its reserve.
            Assert.AreEqual(19, feeder.SentCount);
            Assert.AreEqual(36, feeder.BufferedWords);
            Assert.AreEqual(36, rig.Controller.RotaryWordsInUse(1));
            Assert.AreEqual(36, feeder.SentWords, "The words sent are what the storage pointer will have moved by.");
            Assert.IsFalse(feeder.AllSent);
            Assert.IsFalse(feeder.CaughtUp);
            Assert.IsNull(feeder.Next(), "The move of four words does not fit, and the line after it is not sent ahead of it.");

            CollectionAssert.AreEqual(program.Take(19).ToArray(), rig.Controller.RotaryLines(1).ToArray());
            CollectionAssert.Contains(rig.Service.SentCommands, "&1 X 1.5:0.5 Y 2:0");
            CollectionAssert.DoesNotContain(rig.Service.SentCommands, "&1 X 1:2 Y 3:4");
        }

        [TestMethod]
        public void Fill_AfterTheControllerHasCalculatedWhatItWasGiven_ReleasesThoseWords_SeesThatItHadCaughtUp_AndSendsTheRest()
        {
            Rig rig = new Rig();
            List<string> program = LongerThanTheBuffer();
            PmacRotaryFeeder feeder = rig.Open(program.ToArray());
            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));
            Assert.AreEqual(19, feeder.SentCount);

            // The controller has calculated the 19 lines, long before the axes have run them.
            rig.Controller.CalculateRotaryLines(1, 19);
            Assert.AreEqual(0, rig.Controller.RotaryWordsInUse(1));

            Assert.IsNull(rig.Buffer.Fill(feeder, true, out refused));

            Assert.IsTrue(feeder.CaughtUp, "At that PR nothing sent was left to calculate, although lines were still to come.");
            Assert.AreEqual(19, feeder.CalculatedCount);
            Assert.IsTrue(feeder.AllSent);
            Assert.AreEqual(5, feeder.BufferedWords);
            Assert.AreEqual(41, feeder.SentWords);
            CollectionAssert.AreEqual(program.ToArray(), rig.Controller.RotaryLines(1).ToArray());
        }

        [TestMethod]
        public void Fill_WhenTheControllerRefusesALine_NamesIt_AndDoesNotCountItAsSent()
        {
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS", "X 1 Y 2", "DWELL 5", "X 3 Y 4");
            rig.Controller.RejectedStatement = "&1 DWELL 5";

            int refused;
            string failure = rig.Buffer.Fill(feeder, false, out refused);

            StringAssert.Contains(failure, "控制器拒绝第 7 行「DWELL 5」");
            StringAssert.Contains(failure, "ERR003");
            Assert.AreEqual(0, refused);
            Assert.AreEqual(2, feeder.SentCount);
            CollectionAssert.AreEqual(new[] { "ABS", "X 1 Y 2" }, rig.Controller.RotaryLines(1).ToArray());
        }

        [TestMethod]
        public void Fill_BeforeTheProgramRuns_WhenALineIsRefusedForRoom_IsAFailure()
        {
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS", "X 1 Y 2", "DWELL 5", "X 3 Y 4");
            AnswerWith(rig.Service, "&1 DWELL 5", "\aERR006\r\n");

            int refused;
            string failure = rig.Buffer.Fill(feeder, false, out refused);

            StringAssert.Contains(failure, "控制器拒绝第 7 行「DWELL 5」");
            StringAssert.Contains(failure, "ERR006");
            Assert.AreEqual(2, feeder.SentCount, "Nothing had freed words, so the count of words is wrong somewhere.");
        }

        [TestMethod]
        public void Fill_WhileTheProgramRuns_WhenALineIsRefusedForRoom_SaysWhich_AndOffersItAgainLater()
        {
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS", "X 1 Y 2", "DWELL 5", "X 3 Y 4");
            AnswerWith(rig.Service, "&1 DWELL 5", "\aERR006\r\n");

            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, true, out refused), "While the program runs the words may not be free yet; the line is kept for the next fill.");

            Assert.AreEqual(7, refused, "The line the controller would not take.");
            Assert.AreEqual(2, feeder.SentCount);
            CollectionAssert.AreEqual(new[] { "ABS", "X 1 Y 2" }, rig.Controller.RotaryLines(1).ToArray());

            Func<string, string> inner = rig.Service.CommandHandler;
            rig.Service.CommandHandler = c => c == "&1 DWELL 5" ? string.Empty : inner(c);
            Assert.IsNull(rig.Buffer.Fill(feeder, true, out refused));

            Assert.AreEqual(0, refused);
            Assert.IsTrue(feeder.AllSent);
        }

        [TestMethod]
        public void Fill_WhenPRIsNotAnswered_SendsNothingAndSaysSo()
        {
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS", "X 1 Y 2");
            AnswerWith(rig.Service, "&1PR", CutReply);

            int refused;
            string failure = rig.Buffer.Fill(feeder, false, out refused);

            StringAssert.Contains(failure, "PR");
            Assert.AreEqual(0, feeder.SentCount);
            Assert.IsEmpty(rig.Controller.RotaryLines(1));
        }

        [TestMethod]
        public void Fill_WhenTheBufferHoldsALineThisProgramDidNotSend_ReportsItAndSendsNoMore()
        {
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS", "X 1 Y 2", "X 3 Y 4", "X 5 Y 6");
            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));
            Assert.AreEqual(4, feeder.SentCount);

            // Another client's command reaches the port while the buffer is open.
            rig.Service.SendCommand("DWELL 100");

            string failure = rig.Buffer.Fill(feeder, true, out refused);

            StringAssert.Contains(failure, "5 行尚未计算");
            StringAssert.Contains(failure, "已送入的 4 行");
            Assert.AreEqual(4, feeder.SentCount);
        }

        [TestMethod]
        public void Observe_WhenUncalculatedLinesGrowAgain_ReportsIt()
        {
            PmacRotaryFeeder feeder;
            Assert.IsNull(PmacRotaryFeeder.Size(Body("ABS", "X 1 Y 2", "DWELL 5"), BufferWords, out feeder));
            while (feeder.Next() != null)
            {
                feeder.Sent();
            }

            Assert.IsNull(feeder.Observe(1));
            Assert.AreEqual(2, feeder.CalculatedCount);
            Assert.AreEqual(1, feeder.BufferedWords);
            Assert.IsFalse(feeder.CaughtUp);

            StringAssert.Contains(feeder.Observe(3), "PR");
        }

        [TestMethod]
        public void Size_RefusesAProgramWithALineOfUnknownSize_OrWithOneTooLargeForTheBuffer()
        {
            PmacRotaryFeeder feeder;
            string not = PmacRotaryFeeder.Size(Body("ABS", "X(P884+0.5) Y 0"), BufferWords, out feeder);
            StringAssert.Contains(not, "无法估计第 6 行「X(P884+0.5) Y 0」");
            Assert.IsNull(feeder);

            IReadOnlyList<ProgramStatement> move = Body("ABS", "X 1:2 Y 3:4");
            not = PmacRotaryFeeder.Size(move, PmacRotaryBuffer.ReserveWords + 3, out feeder);
            StringAssert.Contains(not, "放不下第 6 行「X 1:2 Y 3:4」");
            Assert.IsNull(feeder);

            Assert.IsNull(PmacRotaryFeeder.Size(move, PmacRotaryBuffer.ReserveWords + 4, out feeder));
            Assert.IsNotNull(feeder);
            Assert.AreEqual(5, feeder.TotalWords);

            // A line no longer than the reserve keeps the preload away from the end of the buffer, whatever the buffer's size.
            StringBuilder longLine = new StringBuilder("X 1 Y 2");
            for (int i = 0; i < 70; i++)
            {
                longLine.Append(" Z ").Append(i);
            }
            not = PmacRotaryFeeder.Size(Body(longLine.ToString()), 1500, out feeder);
            StringAssert.Contains(not, "占 72 字");
            Assert.IsNull(feeder);
        }

        // The Clipper, 2026-12-25: PMAC stores no line in the last word of a buffer, frees the words of a line
        // once it is calculated, and lets the storage pointer turn over calculated lines.
        [TestMethod]
        public void TheBufferTakesNoLineInItsLastWord_FreesWordsOnceCalculated_AndTurnsOverCalculatedLines()
        {
            Rig rig = new Rig(20);
            Assert.IsNull(rig.Buffer.Define());
            Assert.IsNull(rig.Buffer.Open());
            string answer;
            for (int i = 0; i < 19; i++)
            {
                Assert.IsTrue(rig.Service.TrySendCommand("&1 DWELL 1000", out answer));
            }

            Assert.IsFalse(rig.Service.TrySendCommand("&1 DWELL 1000", out answer), "The last word of the buffer takes no line.");
            StringAssert.Contains(answer, "ERR006");
            Assert.AreEqual(19, rig.Controller.RotaryPointerWords(), "The pointer stands on the last word.");

            rig.Controller.CalculateRotaryLines(1, 19);
            Assert.IsTrue(rig.Service.TrySendCommand("&1 DWELL 1000", out answer), "Once calculated, a line no longer holds its words.");
            Assert.AreEqual(1, rig.Controller.RotaryPointerWords(), "The line went back to the start of the buffer.");

            for (int i = 0; i < 18; i++)
            {
                Assert.IsTrue(rig.Service.TrySendCommand("&1 DWELL 1000", out answer));
            }
            Assert.IsFalse(rig.Service.TrySendCommand("&1 DWELL 1000", out answer));
            Assert.AreEqual(19, rig.Controller.RotaryPointerWords());
            Assert.IsTrue(rig.Service.TrySendCommand("LIST ROTARY", out answer));
            StringAssert.Contains(answer, "DWE1000");
        }

        [TestMethod]
        public void ALineThatDoesNotFitBeforeTheLastWord_IsStoredWholeAtTheStartOfTheBuffer()
        {
            Rig rig = new Rig(20);
            Assert.IsNull(rig.Buffer.Define());
            Assert.IsNull(rig.Buffer.Open());
            string answer;
            for (int i = 0; i < 17; i++)
            {
                Assert.IsTrue(rig.Service.TrySendCommand("&1 DWELL 500", out answer));
            }
            rig.Controller.CalculateRotaryLines(1, 17);

            // Three words, with two slots left before the last word of the buffer.
            Assert.IsTrue(rig.Service.TrySendCommand("&1 X 1:2 Y 3", out answer));

            Assert.AreEqual(3, rig.Controller.RotaryPointerWords());
            Assert.AreEqual(3, rig.Controller.RotaryWordsInUse(1));
            CollectionAssert.AreEqual(new[] { "X 1:2 Y 3" }, rig.Controller.RotaryLines(1).ToArray(), "The lines before the pointer belong to the turn that is over.");
        }

        [TestMethod]
        public void WhileTheBufferIsOpen_ThePositionComesFromTheRegisters_AndNothingElseIsAsked_UntilItIsClosed()
        {
            // A read of M145 M245 or of the soft limits would be kept as a line of the program, and #1P #2P is refused.
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS");
            FakeStage.SetPosition(rig.Service, 70.9995, -69.8245);
            rig.Service.ReadQueries.Clear();
            rig.Service.SentCommands.Clear();

            MachineStatus status = rig.Service.GetStatus();
            double xMm;
            double yMm;
            bool xMoving;
            bool yMoving;
            bool xInPosition;
            bool yInPosition;
            bool position = PmacStageTelemetry.TryReadPosition(rig.Service, out xMm, out yMm);
            bool flags = PmacStageTelemetry.TryReadMotionFlags(rig.Service, out xMoving, out yMoving, out xInPosition, out yInPosition);
            bool homed;
            bool home = PmacStageTelemetry.TryReadHomed(rig.Service, out homed);
            int homingState;
            bool homing = PmacStageTelemetry.TryReadHomingState(rig.Service, out homingState);
            double speedX;
            double speedY;
            bool speeds = PmacStageTelemetry.TryReadJogSpeeds(rig.Service, out speedX, out speedY);
            double motor1;
            double motor2;
            bool selectors = PmacStageTelemetry.TryReadRapidSpeedSelect(rig.Service, out motor1, out motor2);
            StageBounds limits = PmacStageTelemetry.ReadSoftLimits(rig.Service);

            CollectionAssert.AreEqual(
                new[] { "RHL:$00008B,1", "RHL:$00010B,1", "RHL:$00008B,1", "RHL:$00010B,1" },
                rig.Service.SentCommands,
                "Only the two position registers are read, once for the status and once for the position.");
            Assert.IsEmpty(rig.Service.ReadQueries);
            Assert.AreEqual("PcommServer 已连接", status.ConnectionText);
            Assert.AreEqual(70.9995, status.PosX.Value, 1e-6);
            Assert.AreEqual(-69.8245, status.PosY.Value, 1e-6);
            Assert.IsNull(status.IsHomed);
            Assert.IsNull(status.HomingState);
            Assert.IsTrue(position);
            Assert.AreEqual(70.9995, xMm, 1e-6);
            Assert.AreEqual(-69.8245, yMm, 1e-6);
            Assert.IsFalse(flags);
            Assert.IsFalse(home);
            Assert.IsFalse(homing);
            Assert.IsFalse(speeds);
            Assert.IsFalse(selectors);
            Assert.IsFalse(limits.FromController);

            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));
            Assert.AreEqual(1, feeder.SentCount, "The buffer itself is still fed meanwhile.");
            CollectionAssert.AreEqual(new[] { "ABS" }, rig.Controller.RotaryLines(1).ToArray(), "The line is kept; none of the reads is.");

            Assert.IsNull(rig.Buffer.Close());
            rig.Service.ReadQueries.Clear();
            status = rig.Service.GetStatus();

            Assert.AreEqual(70.9995, status.PosX.Value, 1e-6);
            Assert.AreEqual(-69.8245, status.PosY.Value, 1e-6);
            Assert.IsTrue(status.IsHomed);
            Assert.IsTrue(PmacStageTelemetry.TryReadMotionFlags(rig.Service, out xMoving, out yMoving, out xInPosition, out yInPosition));
            Assert.IsTrue(PmacStageTelemetry.ReadSoftLimits(rig.Service).FromController);
        }

        // The Clipper answers &n?? while a rotary buffer is open, and it is then the one report of the coordinate system.
        [TestMethod]
        public void WhileTheBufferIsOpen_TheStatusOfTheCoordinateSystemIsAnswered_AndNotKeptAsALine()
        {
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS", "DWELL 5");
            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));

            PmacCoordinateStatus status;
            Assert.IsTrue(rig.Buffer.TryReadStatus(out status));
            Assert.IsFalse(status.RunningProgram);
            Assert.IsTrue(status.InPosition);
            Assert.IsTrue(status.RotaryBufferRequest, "Two lines are ahead of what has been calculated.");
            Assert.IsFalse(status.RunTimeError);

            string ignored;
            Assert.IsTrue(rig.Service.TrySendCommand("&1R", out ignored));
            FakeStage.SetMoving(rig.Service, true);
            Assert.IsTrue(rig.Buffer.TryReadStatus(out status));
            Assert.IsTrue(status.RunningProgram);
            Assert.IsFalse(status.InPosition);

            rig.Controller.RuntimeErrorWord = 12;
            Assert.IsTrue(rig.Buffer.TryReadStatus(out status));
            Assert.IsTrue(status.RunTimeError);
            Assert.AreEqual(12, PmacCoordinateStatus.ReadErrorWord(rig.Service, 1));

            string lines;
            Assert.IsTrue(rig.Service.TrySendCommand("&1PR", out lines));
            Assert.AreEqual("2", lines.Trim(), "The status queries were answered, not entered.");
        }

        [TestMethod]
        public void Verify_BeforeTheProgramStarts_RequiresTheLinesTheirWordsAndTheListingToAgree()
        {
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS", "INC(R)", "NORMAL K-1", "X 1.5 Y 2");
            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));

            Assert.IsNull(rig.Buffer.Verify(feeder));
            rig.Service.SentCommands.Clear();

            Assert.IsNull(rig.Buffer.Verify(feeder));
            CollectionAssert.AreEqual(new[] { "&1PR", "RHX:$003141,1", "RHY:$003141,1", "LIST ROTARY" }, rig.Service.SentCommands);
        }

        [TestMethod]
        public void Verify_WhenAnotherClientsLineWasKept_ReportsIt()
        {
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS", "INC(R)", "NORMAL K-1", "X 1.5 Y 2");
            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));
            rig.Service.SendCommand("DWELL 100");

            string not = rig.Buffer.Verify(feeder);

            StringAssert.Contains(not, "PR 回 5 行，与送入的 4 行不一致");
        }

        [TestMethod]
        public void Verify_WhenTheControllerTookOtherWordsThanCounted_ReportsIt()
        {
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS", "INC(R)", "NORMAL K-1", "X 1.5 Y 2");
            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));
            AnswerWith(rig.Service, "RHY:$003141,1", "0107FF\r\n");

            string not = rig.Buffer.Verify(feeder);

            StringAssert.Contains(not, "预载的 4 行在控制器里占");
            StringAssert.Contains(not, "字数规则与这台控制器不符");
        }

        [TestMethod]
        public void Verify_WhenTheListingDiffers_KeepsItForDiagnosis()
        {
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS", "INC(R)", "NORMAL K-1", "X 1.5 Y 2");
            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));
            rig.Controller.RotaryListingTransform = listing => listing.Replace("NRMK-1", "NRMK1");

            string not = rig.Buffer.Verify(feeder);

            StringAssert.Contains(not, "LIST ROTARY 与送入的行不一致");
            StringAssert.Contains(rig.Buffer.LastListing, "NRMK1");
        }

        [TestMethod]
        public void Verify_WhenTheListingReportsNumbersAsPMACKeptThem_Agrees()
        {
            // LIST ROTARY of the Clipper, 2026-12-26, for these four lines.
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("PVT 484.362", "X 53.2781:25 Y 47.2746:0", "PVT 242.181", "X 67.2581:7.725 Y 41.5164:-23.776");
            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));
            rig.Controller.RotaryListingTransform = listing => listing
                .Replace("PVT484.362", "PVT484.3619995")
                .Replace("PVT242.181", "PVT242.18099976")
                .Replace("7.725", "7.725000381")
                .Replace("-23.776", "-23.77600098");

            Assert.IsNull(rig.Buffer.Verify(feeder));
        }

        [TestMethod]
        public void Verify_WhenTheListingIsTooLongToComeBackWhole_DoesNotAskForIt()
        {
            // 70 PVT points are some 2000 characters of listing: more than one transfer block.
            Rig rig = new Rig(400);
            List<string> program = new List<string> { "ABS", "PVT 100" };
            for (int i = 0; i < 70; i++)
            {
                program.Add(string.Format(CultureInfo.InvariantCulture, "X {0:0.####}:12.5 Y {1:0.####}:-7.25", 10 + i * 0.37, 20 + i * 0.61));
            }
            PmacRotaryFeeder feeder = rig.Open(program.ToArray());
            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));
            Assert.IsTrue(feeder.AllSent);
            rig.Service.SentCommands.Clear();

            Assert.IsNull(rig.Buffer.Verify(feeder));

            CollectionAssert.Contains(rig.Service.SentCommands, "&1PR");
            CollectionAssert.Contains(rig.Service.SentCommands, "RHY:$003141,1");
            CollectionAssert.DoesNotContain(rig.Service.SentCommands, "LIST ROTARY");
        }

        [TestMethod]
        public void Close_LiftsTheGate_AndLeavesTheLinesAndTheirWordsAsTheyAre()
        {
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS", "X 1 Y 2");
            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));

            Assert.IsNull(rig.Buffer.Close());
            Assert.IsNull(rig.Buffer.Close(), "Closing again changes nothing.");

            Assert.AreEqual("CLOSE", rig.LastCommand);
            CollectionAssert.AreEqual(new[] { "ABS", "X 1 Y 2" }, rig.Controller.RotaryLines(1).ToArray(), "The RETURN that ends the program is not listed and takes no word.");
            Assert.AreEqual(3, rig.Controller.RotaryPointerWords());
            Assert.IsFalse(rig.Controller.IsRotaryOpen);
            Assert.IsFalse(rig.Buffer.IsOpen);
            Assert.IsFalse(PmacRotaryBuffer.IsOpenOnPort);
        }

        [TestMethod]
        public void Close_WhenTheControllerDoesNotAnswer_KeepsThePortClosedToQuestions_UntilADiscardIsAnswered()
        {
            Rig rig = new Rig();
            rig.Open("ABS");
            Func<string, string> inner = rig.Service.CommandHandler;
            AnswerWith(rig.Service, "CLOSE", CutReply);

            string left = rig.Buffer.Close();

            StringAssert.Contains(left, "未能确认关闭");
            Assert.IsTrue(rig.Buffer.IsOpen);
            Assert.IsTrue(PmacRotaryBuffer.IsOpenOnPort);
            Assert.AreEqual(12.0, rig.Service.GetStatus().PosX, "The position registers are answered all the same.");

            rig.Service.CommandHandler = inner;
            Assert.IsNull(PmacRotaryBuffer.Discard(rig.Service, 1));

            Assert.IsFalse(PmacRotaryBuffer.IsOpenOnPort);
            Assert.AreEqual(12.0, rig.Service.GetStatus().PosX);
            Assert.AreEqual(0, rig.Controller.RotaryWords(1));
        }

        [TestMethod]
        public void Close_WhenTheControllerAnswersERR009_TakesTheBufferAsClosed()
        {
            Rig rig = new Rig();
            rig.Open("ABS");
            Func<string, string> inner = rig.Service.CommandHandler;
            rig.Service.CommandHandler = c =>
            {
                string answer = inner(c);
                return c == "CLOSE" ? "\aERR009\r\n" : answer;
            };

            Assert.IsNull(rig.Buffer.Close());

            Assert.IsFalse(rig.Buffer.IsOpen);
            Assert.IsFalse(PmacRotaryBuffer.IsOpenOnPort);
        }

        [TestMethod]
        public void Delete_IsRefusedWhileTheBufferIsOpenOrAGatherBufferExists_AndOtherwiseGivesTheWordsBack()
        {
            Rig rig = new Rig();
            rig.Open("ABS");

            StringAssert.Contains(rig.Buffer.Delete(), "ERR003");
            Assert.IsTrue(rig.Buffer.IsDefined);

            Assert.IsNull(rig.Buffer.Close());
            string ignored;
            Assert.IsTrue(rig.Service.TrySendCommand("DEFINE GATHER 100", out ignored));
            StringAssert.Contains(rig.Buffer.Delete(), "ERR003");
            Assert.AreEqual(BufferWords, rig.Controller.RotaryWords(1));

            Assert.IsTrue(rig.Service.TrySendCommand("DELETE GATHER", out ignored));
            Assert.IsNull(rig.Buffer.Delete());

            Assert.AreEqual("&1 DELETE ROT", rig.LastCommand);
            Assert.AreEqual(0, rig.Controller.RotaryWords(1));
            Assert.IsFalse(rig.Buffer.IsDefined);
        }

        // The Clipper, 2026-12-25: a rotary program is executing until A, through its last line and the
        // RETURN of a CLOSE, and PMAC refuses to delete its buffer meanwhile.
        [TestMethod]
        public void Delete_IsRefusedWhileTheProgramIsStillExecuting_UntilItIsAborted()
        {
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS", "X 1 Y 2", "DWELL 5");
            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));
            Assert.IsNull(rig.Buffer.Close());
            string ignored;
            Assert.IsTrue(rig.Service.TrySendCommand("&1R", out ignored));
            rig.Controller.CalculateRotaryLines(1, 3);

            StringAssert.Contains(rig.Buffer.Delete(), "ERR001");
            Assert.IsTrue(rig.Buffer.IsDefined);

            Assert.IsNull(rig.Buffer.Abort());
            Assert.AreEqual("&1A", rig.LastCommand);
            Assert.IsNull(rig.Buffer.Delete());
            Assert.AreEqual(0, rig.Controller.RotaryWords(1));
        }

        [TestMethod]
        public void Discard_ClosesAndDeletesWhatWasLeftBehind_AndIsHarmlessWhenThereIsNothing()
        {
            Rig rig = new Rig();
            rig.Open("ABS", "X 1 Y 2");

            Assert.IsNull(PmacRotaryBuffer.Discard(rig.Service, 1));

            Assert.IsFalse(rig.Controller.IsRotaryOpen);
            Assert.IsFalse(PmacRotaryBuffer.IsOpenOnPort);
            Assert.AreEqual(0, rig.Controller.RotaryWords(1));

            Rig clean = new Rig();
            clean.Service.SentCommands.Clear();
            Assert.IsNull(PmacRotaryBuffer.Discard(clean.Service, 1));
            CollectionAssert.AreEqual(new[] { "CLOSE", "&1 DELETE ROT" }, clean.Service.SentCommands);
            Assert.IsFalse(PmacRotaryBuffer.IsOpenOnPort);

            FakePmacService offline = new FakePmacService();
            Assert.IsNull(PmacRotaryBuffer.Discard(offline, 1));
            Assert.IsEmpty(offline.SentCommands);
        }

        [TestMethod]
        public void Discard_WhenTheProgramLeftBehindIsStillExecuting_AbortsItBeforeTheBufferIsDeleted()
        {
            Rig rig = new Rig();
            PmacRotaryFeeder feeder = rig.Open("ABS", "DWELL 5");
            int refused;
            Assert.IsNull(rig.Buffer.Fill(feeder, false, out refused));
            Assert.IsNull(rig.Buffer.Close());
            string ignored;
            Assert.IsTrue(rig.Service.TrySendCommand("&1R", out ignored));
            rig.Service.SentCommands.Clear();

            Assert.IsNull(PmacRotaryBuffer.Discard(rig.Service, 1));

            CollectionAssert.AreEqual(new[] { "CLOSE", "&1 DELETE ROT", "&1A", "&1 DELETE ROT" }, rig.Service.SentCommands);
            Assert.AreEqual(0, rig.Controller.RotaryWords(1));
        }

        [TestMethod]
        public void AProgramLargerThanTheBufferIsFedWithEveryLineArrivingOnceInOrder_AndTheBufferNeverOverfilled()
        {
            Rig rig = new Rig(200);
            List<string> program = new List<string> { "ABS", "NORMAL K-1", "TA 50", "F 25", "PVT 120" };
            for (int i = 0; i < 60; i++)
            {
                program.Add(string.Format(CultureInfo.InvariantCulture, "X {0:0.###}:0.5 Y {1:0.###}:-0.25", i * 0.37, i * 0.61));
            }
            program.Add("DWELL 0");
            program.Add("LINEAR");
            for (int i = 0; i < 400; i++)
            {
                program.Add(string.Format(CultureInfo.InvariantCulture, "X {0:0.#} Y {1:0.##}", i * 0.1, -i * 0.05));
            }
            program.Add("DWELL 0");
            PmacRotaryFeeder feeder = rig.Open(program.ToArray());

            // 1049 words through 200: each poll tops the buffer up, then the controller calculates on by 0 to 8 lines.
            int polls = 0;
            int mostWordsHeld = 0;
            while (!feeder.AllSent)
            {
                int refused;
                Assert.IsNull(rig.Buffer.Fill(feeder, true, out refused));

                polls++;
                int held = rig.Controller.RotaryWordsInUse(1);
                mostWordsHeld = Math.Max(mostWordsHeld, held);
                Assert.IsLessThanOrEqualTo(200, held);
                Assert.AreEqual(feeder.BufferedWords, held, "The controller and the feeder count the same words.");
                Assert.AreEqual(0, refused, "The count of words never lets a line be refused.");
                Assert.IsTrue(polls < 1000);
                rig.Controller.CalculateRotaryLines(1, polls % 9);
            }

            Assert.IsGreaterThanOrEqualTo(100, mostWordsHeld, "The buffer is kept as full as its words allow.");
            Assert.AreEqual(1049, feeder.SentWords, "The program is 1049 words.");
            Assert.IsFalse(feeder.CaughtUp, "The axes never ran out of lines.");
            Assert.IsNull(rig.Buffer.Close());

            // The buffer turned several times: what it holds is the end of the program, the lines a turn wrote over are gone.
            List<string> heldLines = rig.Controller.RotaryLines(1).ToList();
            Assert.IsLessThan(program.Count, heldLines.Count);
            CollectionAssert.AreEqual(program.Skip(program.Count - heldLines.Count).ToArray(), heldLines.ToArray());
        }

        [TestMethod]
        public void Install_ClosesAndDeletesARotaryBufferThatWasLeftBehind_BeforeItTouchesTheProgram()
        {
            MotionPlan plan;
            string programText;
            LineProgram(out plan, out programText);
            Rig rig = new Rig();
            PmacMotionExecutor executor = new PmacMotionExecutor(rig.Service, () => 0L);

            // What a streamed run leaves when this program was closed while it ran.
            PmacRotaryBuffer leftover = new PmacRotaryBuffer(rig.Service, 1, 1500);
            Assert.IsNull(leftover.Define());
            Assert.IsNull(leftover.Open());
            rig.Service.SentCommands.Clear();

            Assert.IsTrue(executor.Install(plan, programText, null), executor.StatusMessage);

            List<string> commands = rig.Service.SentCommands;
            Assert.AreEqual("ENDGATHER", commands[0]);
            Assert.AreEqual("DELETE GATHER", commands[1]);
            Assert.AreEqual("CLOSE", commands[2]);
            Assert.AreEqual("&1 DELETE ROT", commands[3]);
            Assert.AreEqual(0, rig.Controller.RotaryWords(1));
            Assert.IsFalse(rig.Controller.IsRotaryOpen);
            Assert.IsFalse(PmacRotaryBuffer.IsOpenOnPort);
            Assert.IsTrue(executor.IsInstalledFor(plan, programText));
        }

        [TestMethod]
        public void Install_WhenTheRotaryBufferLeftBehindCannotBeClosed_InstallsNothingAndSaysWhy()
        {
            Rig rig = new Rig();
            MotionPlan plan;
            string programText;
            LineProgram(out plan, out programText);
            PmacMotionExecutor executor = new PmacMotionExecutor(rig.Service, () => 0L);
            PmacRotaryBuffer leftover = new PmacRotaryBuffer(rig.Service, 1, 1500);
            Assert.IsNull(leftover.Define());
            Assert.IsNull(leftover.Open());
            rig.Service.SentCommands.Clear();
            AnswerWith(rig.Service, "CLOSE", CutReply);

            Assert.IsFalse(executor.Install(plan, programText, null));

            Assert.IsTrue(executor.StatusIsError);
            StringAssert.Contains(executor.StatusMessage, "未能确认关闭");
            Assert.IsFalse(executor.IsInstalled);
            Assert.IsTrue(PmacRotaryBuffer.IsOpenOnPort);
            CollectionAssert.AreEqual(new[] { "ENDGATHER", "DELETE GATHER", "CLOSE" }, rig.Service.SentCommands);
        }
    }
}
