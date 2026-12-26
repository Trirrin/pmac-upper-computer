using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services.PathPlanning
{
    [TestClass]
    public class PmacProgramInstallerTests
    {
        private const string Program =
            "; UpperComputer Motion Program (ASCII)\r\n" +
            "\r\n" +
            "CLOSE\r\n" +
            "&1\r\n" +
            "UNDEFINE ALL\r\n" +
            "#1->1000X\r\n" +
            "#2->1000Y\r\n" +
            "I42=0\r\n" +
            "OPEN PROG 10 CLEAR\r\n" +
            "ABS\r\n" +
            "INC(R)\r\n" +
            "FRAX(X,Y)\r\n" +
            "LINEAR\r\n" +
            "F 25\r\n" +
            "X 10.5 Y -3\r\n" +
            "DWELL 0\r\n" +
            "CLOSE\r\n";

        private static readonly string[] Statements =
        {
            "CLOSE", "&1", "UNDEFINE ALL", "#1->1000X", "#2->1000Y", "I42=0", "OPEN PROG 10 CLEAR",
            "ABS", "INC(R)", "FRAX(X,Y)", "LINEAR", "F 25", "X 10.5 Y -3", "DWELL 0", "CLOSE"
        };

        private static readonly string[] Body =
        {
            "ABS", "INC(R)", "FRAX(X,Y)", "LINEAR", "F 25", "X 10.5 Y -3", "DWELL 0"
        };

        [TestMethod]
        public void Parse_SkipsBlankAndCommentLinesAndKeepsSourceLineNumbers()
        {
            IReadOnlyList<ProgramStatement> statements = PmacProgramText.Parse(Program).Statements;

            CollectionAssert.AreEqual(Statements, statements.Select(s => s.Text).ToArray());
            Assert.AreEqual(3, statements[0].LineNumber);
            Assert.AreEqual(17, statements[statements.Count - 1].LineNumber);
            Assert.IsEmpty(PmacProgramText.Parse(null).Statements);
            Assert.IsEmpty(PmacProgramText.Parse("\r\n; comment\r\n  \r\n").Statements);
        }

        [TestMethod]
        public void Parse_SeparatesTheHeaderFromTheStatementsStoredInTheBuffer()
        {
            ProgramStructure structure = PmacProgramText.Parse(Program);

            Assert.IsTrue(structure.IsValid, structure.Error);
            Assert.AreEqual(10, structure.ProgramNumber);
            Assert.AreEqual(1, structure.CoordinateSystem);
            Assert.AreEqual(6, structure.OpenIndex);
            CollectionAssert.AreEqual(Body, structure.Body.Select(s => s.Text).ToArray());
            Assert.AreEqual("ABSINC(R)FRAX(X,Y)LINF25X10.5Y-3DWE0", PmacProgramText.CanonicalBody(structure));
        }

        [TestMethod]
        public void Parse_FollowsTheSelectedCoordinateSystemAndTheFirstClose()
        {
            ProgramStructure structure = PmacProgramText.Parse("&3\r\nOPEN PROG 5 CLEAR\r\nX 1\r\nCLOSE\r\n#1J/\r\n");

            Assert.IsTrue(structure.IsValid, structure.Error);
            Assert.AreEqual(3, structure.CoordinateSystem);
            Assert.AreEqual(5, structure.ProgramNumber);
            CollectionAssert.AreEqual(new[] { "X 1" }, structure.Body.Select(s => s.Text).ToArray());
        }

        [TestMethod]
        public void Parse_WithoutOpenProgOrClose_IsInvalid()
        {
            ProgramStructure noOpen = PmacProgramText.Parse("CLOSE\r\n&1\r\n");
            Assert.IsFalse(noOpen.IsValid);
            StringAssert.Contains(noOpen.Error, "OPEN PROG");

            ProgramStructure noClose = PmacProgramText.Parse("OPEN PROG 1 CLEAR\r\nABS\r\n");
            Assert.IsFalse(noClose.IsValid);
            StringAssert.Contains(noClose.Error, "CLOSE");
        }

        [TestMethod]
        public void Canonicalize_IgnoresWhitespaceCaseAndControlCharactersAndSpellsKeywordsAsListed()
        {
            Assert.AreEqual("X10Y-3", PmacProgramText.Canonicalize("x 10\r\nY -3\t"));
            Assert.AreEqual(string.Empty, PmacProgramText.Canonicalize(null));
            Assert.AreEqual("LINRPDDWECIR1CIR2NRMK-1RET", PmacProgramText.Canonicalize("LINEAR RAPID DWELL CIRCLE1 CIRCLE2\nnormal k-1 return"));
            Assert.AreEqual(PmacProgramText.Canonicalize("LINEAR\r\nDWELL 0"), PmacProgramText.Canonicalize("lin\ndwe0"));
            // A listing packs the parts of a statement, also when I9 makes it report the long forms.
            Assert.AreEqual("LINX10Y10DWE0", PmacProgramText.Canonicalize("LINEARX10Y10\nDWELL0"));
        }

        [TestMethod]
        public void Agree_TakesTheNumbersOfAListingAsSent_WhenTheyDifferOnlyByThePrecisionPMACKeepsThemIn()
        {
            // LIST ROTARY of the Clipper, 2026-12-26, for what was sent.
            const string sent = "PVT484.362X53.2781:25Y47.2746:0PVT242.181X67.2581:7.725Y41.5164:-23.776";
            const string listed = "PVT484.3619995X53.2781:25Y47.2746:0PVT242.18099976X67.2581:7.725000381Y41.5164:-23.77600098";

            Assert.IsTrue(PmacProgramText.Agree(sent, listed));
            Assert.IsTrue(PmacProgramText.Agree(sent, sent));
            Assert.IsTrue(PmacProgramText.Agree(string.Empty, string.Empty));
            Assert.IsFalse(PmacProgramText.Agree(sent, listed.Replace("X53.2781", "X53.29")), "A position that differs");
            Assert.IsFalse(PmacProgramText.Agree(sent, listed.Replace(":25Y", ":26Y")), "A velocity that differs");
            Assert.IsFalse(PmacProgramText.Agree(sent, listed.Replace("PVT242", "LIN242")), "Another word");
            Assert.IsFalse(PmacProgramText.Agree(sent, listed + "DWE0"), "A statement more");
            Assert.IsFalse(PmacProgramText.Agree(sent + "DWE0", listed), "A statement missing");
            Assert.IsFalse(PmacProgramText.Agree("NRMK-1", "NRMK1"));
        }

        [TestMethod]
        public void WithoutAppendedReturn_DropsOnlyTheReturnThatCloseAppends()
        {
            // Layout of a LIST PROG reply from the Clipper, 2026-12-15: one statement per line, ending with RET.
            Assert.AreEqual("ABS\nX10.5Y-3", PmacProgramText.WithoutAppendedReturn("ABS\nX10.5Y-3\nRET\n"));
            Assert.AreEqual("ABS\nRET", PmacProgramText.WithoutAppendedReturn("ABS\nRET\nRET\n"));
            Assert.AreEqual(string.Empty, PmacProgramText.WithoutAppendedReturn("RET\n"));
            Assert.AreEqual("ABS\n", PmacProgramText.WithoutAppendedReturn("ABS\n"));
            Assert.AreEqual(string.Empty, PmacProgramText.WithoutAppendedReturn(null));
        }

        [TestMethod]
        public void FindForeignLines_NamesTheLinesTheBodyDoesNotHold_WhenTheBodyIsOtherwiseIntact()
        {
            string body = PmacProgramText.CanonicalBody(PmacProgramText.Parse(Program));
            string intact = "ABS\nINC(R)\nFRAX(X,Y)\nLIN\nF25\nX10.5Y-3\nDWE0\nRET\n";

            // Recorded from the Clipper on 2026-12-15: another client polled while the buffer was open.
            string[] foreign = PmacProgramText.FindForeignLines(
                body,
                "ABS\nINC(R)\nFRAX(X,Y)\nM145M245\nLIN\nM145\nF25\nX10.5Y-3\nDWE0\nRET\n");

            CollectionAssert.AreEqual(new[] { "M145M245", "M145" }, foreign);
            Assert.IsNull(PmacProgramText.FindForeignLines(body, intact), "Nothing foreign");
            Assert.IsNull(PmacProgramText.FindForeignLines(body, intact.Replace("FRAX(X,Y)\n", string.Empty)), "A statement is missing");
            Assert.IsNull(PmacProgramText.FindForeignLines(body, intact.Replace("X10.5", "X99")), "A statement is changed");
        }

        [TestMethod]
        public void FindForeignLines_OnAListingRecordedFromTheClipper_FindsEveryCommandAnotherClientLeft()
        {
            // LIST PROG 10 as the Clipper reported it on 2026-12-15 after a download during which another
            // client polled the controller.
            string[] recorded =
            {
                "ABS", "INC(R)", "FRAX(X,Y)", "NRMK-1", "TA100", "TS50", "F25", "I192=0", "RPD",
                "X57.3604Y6.8604", "DWE0", "CIR1", "X31Y70.5I63.6396J63.6396", "X111Y70.5I40J0",
                "X84.6396Y6.8604I-90J0", "LIN", "X84.2425Y6.4396", "CIR1", "X57.7575Y6.4396I-13.2425J11.7924",
                "LIN", "X57.3604Y6.8604", "DWE0", "RPD", "X68.1629Y2.9473", "DWE0", "CIR2",
                "X72.2743Y2.0372I2.1527J-0.0166", "X82.3148Y29.611I-169.6794J77.4006", "CIR1",
                "X84.9518Y31.1139I2.0746J-0.5752", "CIR2", "X89.0216Y49.3037I2.437J9.0049", "CIR1",
                "M145M245", "X90.9772Y64.2301I1.3188J7.4185", "M145", "CIR2", "X90.5598Y82.7762I0.7883J9.2955",
                "CIR1", "X84.9411Y88.4905I-0.6492J4.9811", "CIR2", "X84.943Y97.6411I-31.0558J4.5818",
                "X73.4143Y108.153I-9.7719J0.8607", "DWE0", "LIN", "X70.8846Y109.9188", "CIR2",
                "X69.767Y109.4541I-0.4107J-0.5884", "LIN", "X69.2141Y106.2958", "DWE0", "CIR2",
                "X67.5508Y104.6794I5.9569J-7.794", "LIN", "X64.8513Y100.2342", "CIR1",
                "X62.6748Y99.9031I-1.2267J0.745", "LIN", "X58.872Y103.2596", "CIR2",
                "X57.6827Y102.654I-0.4749J-0.538", "LIN", "X58.0458Y98.8163", "CIR1",
                "X56.1335Y97.3298I-1.4288J-0.1352", "CIR2", "X47.7008Y95.202I-2.6299J-7.3512", "DWE0", "CIR2",
                "X36.6379Y87.2633I-3.3035J-7.0742", "DWE0", "CIR2", "X37.2217Y76.314I5.8428J-5.1787", "DWE0",
                "CIR2", "X46.7143Y67.6341I7.7333J-1.0733", "DWE0", "CIR2", "X59.0949Y35.148I35.4023J-5.1102",
                "CIR1", "X64.7003Y26.6766I-11.5466J-13.7304", "X68.1629Y2.9473I-75.4069J-23.1208",
                "M145M245", "DWE0", "M145", "RPD", "X69.5108Y93.8691", "DWE0", "CIR1",
                "X69.5108Y93.8691I0.0296J1.9998", "DWE0", "RET"
            };
            string[] foreign = { "M145M245", "M145", "M145M245", "M145" };

            StringBuilder body = new StringBuilder();
            foreach (string line in recorded)
            {
                if (Array.IndexOf(foreign, line) < 0 && line != "RET")
                {
                    body.Append(PmacProgramText.Canonicalize(line));
                }
            }

            CollectionAssert.AreEqual(foreign, PmacProgramText.FindForeignLines(body.ToString(), string.Join("\n", recorded) + "\n"));
        }

        [TestMethod]
        public void DescribeMismatch_NamesTheStatementWhereTheReadBackFirstDiffers()
        {
            IReadOnlyList<ProgramStatement> body = PmacProgramText.Parse(Program).Body;
            string expected = PmacProgramText.CanonicalBody(PmacProgramText.Parse(Program));

            string changed = PmacProgramText.DescribeMismatch(expected, "ABSINC(R)FRAX(X,Y)LINF25X99Y-3DWE0", body);
            StringAssert.Contains(changed, "自第 6 个语句「X 10.5 Y -3」起：应为 …10.5Y-3DWE0…，实为 …99Y-3DWE0…");

            StringAssert.Contains(PmacProgramText.DescribeMismatch(expected, string.Empty, body), "回读内容为空");
            StringAssert.Contains(PmacProgramText.DescribeMismatch(expected, expected + "ENDPROG", body), "多出");
            StringAssert.Contains(PmacProgramText.DescribeMismatch(expected, "ABSINC(R)", body), "（结束）");
        }

        [TestMethod]
        public void FindForeignLines_AndDescribeMismatch_SeePastThePrecisionPMACKeepsNumbersIn()
        {
            string body = PmacProgramText.CanonicalBody(PmacProgramText.Parse(Program));
            string asListed = "ABS\nINC(R)\nFRAX(X,Y)\nLIN\nF25\nX10.4999995Y-2.9999998\nDWE0\nRET\n";

            Assert.IsNull(PmacProgramText.FindForeignLines(body, asListed), "The same statements");
            CollectionAssert.AreEqual(
                new[] { "M145" },
                PmacProgramText.FindForeignLines(body, asListed.Replace("LIN\n", "LIN\nM145\n")));
            StringAssert.Contains(
                PmacProgramText.DescribeMismatch(body, "ABSINC(R)FRAX(X,Y)LINF25X10.4999995Y99DWE0", PmacProgramText.Parse(Program).Body),
                "自第 6 个语句「X 10.5 Y -3」起：应为 …-3DWE0…，实为 …99DWE0…");
        }

        [TestMethod]
        public void Install_EntersTheStatementsInOrderWithoutCommentsAndReadsThemBack()
        {
            // No PROG 10 yet: the controller refuses the first page with ERR003, which is an empty slot.
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsTrue(result.Success, result.Message);
            Assert.IsFalse(result.SlotOccupied);
            Assert.AreEqual(10, result.ProgramNumber);
            Assert.AreEqual(1, result.CoordinateSystem);
            StringAssert.Contains(result.Message, "7 条语句");
            StringAssert.Contains(result.Message, "已下载");

            // The eight stored lines take 13 of the 64 words asked for, so one page holds them all; the page
            // then repeated from its last line brings nothing more. Before anything is entered SIZE says
            // whether the words of the program fit.
            List<string> expected = new List<string> { "LIST PROG 10,0,64", "SIZE" };
            expected.AddRange(Statements);
            expected.AddRange(new[] { "LIST PROG 10,0,64", "LIST PROG 10,12,64" });
            CollectionAssert.AreEqual(expected, service.SentCommands);
            CollectionAssert.AreEqual(Body, controller.GetProgram(10).Take(Body.Length).ToArray());
        }

        [TestMethod]
        public void Install_WhenTheWordsOfTheProgramExceedTheFreeMemory_IsNotEntered_AndReportedAsNotFitting()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            controller.FreeWords = 20;

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsFalse(result.Success);
            Assert.IsTrue(result.DoesNotFit);
            Assert.AreEqual(10, result.ProgramNumber);
            StringAssert.Contains(result.Message, "7 条语句占 8 字");
            StringAssert.Contains(result.Message, "只有 20 字空闲内存");
            CollectionAssert.DoesNotContain(service.SentCommands, "OPEN PROG 10 CLEAR");
            Assert.IsNull(controller.GetProgram(10));
        }

        [TestMethod]
        public void Install_WhenTheProgramCannotBeCounted_LeavesTheRoomToTheController()
        {
            // A line with an expression has no known size, so nothing is decided from SIZE.
            string program = Program.Replace("X 10.5 Y -3", "X(P884+0.5) Y 0");
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            controller.FreeWords = 20;

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(program, false);

            Assert.IsTrue(result.Success, result.Message);
            CollectionAssert.Contains(service.SentCommands, "OPEN PROG 10 CLEAR");
        }

        [TestMethod]
        public void Install_WhenSIZEAnswersNegative_LeavesTheRoomToTheController()
        {
            // PMAC reports SIZE negative while a buffer is open, which says nothing of the room for a program.
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            Func<string, string> inner = service.CommandHandler;
            service.CommandHandler = c => c == "SIZE" ? "-64\r\n" : inner(c);

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsTrue(result.Success, result.Message);
        }

        [TestMethod]
        public void Install_WhenTheSlotHoldsAProgramToBeReplaced_CountsItsWordsAsFree()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            controller.SetProgram(10, "DWELL 1", "DWELL 1", "DWELL 1", "DWELL 1", "DWELL 1", "DWELL 1", "DWELL 1", "DWELL 1", "DWELL 1", "DWELL 1");
            controller.FreeWords = 20;

            // 20 free words are too few for 8, but the ten words of the old program are free once it is replaced.
            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, true);

            Assert.IsTrue(result.Success, result.Message);
            CollectionAssert.AreEqual(Body, controller.GetProgram(10).Take(Body.Length).ToArray());
        }

        [TestMethod]
        public void Install_WhenALineIsRefusedForRoom_ReportsThatTheProgramDoesNotFit()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            Func<string, string> inner = service.CommandHandler;
            service.CommandHandler = c => c == "X 10.5 Y -3" ? "\aERR006\r\n" : inner(c);

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsFalse(result.Success);
            Assert.IsTrue(result.DoesNotFit);
            StringAssert.Contains(result.Message, "第 15 行");
            StringAssert.Contains(result.Message, "ERR006");
            StringAssert.Contains(result.Message, "已清空 PROG 10");
        }

        [TestMethod]
        public void Install_WhenTheListingUsesLongKeywords_IsStillTheSameProgram()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);

            // I9 = 1 or 3 makes PMAC report the long forms.
            controller.ListingTransform = listed => listed.Replace("LIN", "LINEAR").Replace("DWE", "DWELL");

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsTrue(result.Success, result.Message);
        }

        [TestMethod]
        public void Install_WhenTheProgramIsMissingAfterEntry_ReportsAnEmptyReadBack()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            controller.ListErrorReply = "\aERR003\r\n";

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsFalse(result.Success);
            Assert.IsFalse(result.SlotOccupied);
            Assert.AreEqual("PROG 10 回读内容为空，控制器没有保存下载的程序", result.Message);
        }

        [TestMethod]
        public void Install_WhenTheSlotAlreadyHoldsThisProgram_DoesNotEnterItAgain()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            new FakePmacController(service);
            PmacProgramInstaller installer = new PmacProgramInstaller(service);
            Assert.IsTrue(installer.Install(Program, false).Success);
            service.SentCommands.Clear();

            ProgramInstallResult again = installer.Install(Program, false);

            Assert.IsTrue(again.Success, again.Message);
            StringAssert.Contains(again.Message, "未重新下载");
            AssertOnlyListingPages(service, 10);
        }

        private static void AssertOnlyListingPages(FakePmacService service, int programNumber)
        {
            Assert.IsTrue(service.SentCommands.Count > 0, "No page of the listing was asked for");
            Assert.IsTrue(
                service.SentCommands.All(command => command.StartsWith("LIST PROG " + programNumber + ",", StringComparison.Ordinal)),
                "Asked for: " + string.Join(" | ", service.SentCommands));
        }

        [TestMethod]
        public void Install_WhenAnotherProgramOccupiesTheSlot_RequiresPermissionToReplaceIt()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            controller.SetProgram(10, "RAPID", "X 5 Y 5", "RETURN");
            PmacProgramInstaller installer = new PmacProgramInstaller(service);

            ProgramInstallResult refused = installer.Install(Program, false);

            Assert.IsFalse(refused.Success);
            Assert.IsTrue(refused.SlotOccupied);
            StringAssert.Contains(refused.Message, "PROG 10");
            StringAssert.Contains(refused.Message, "2 行");
            AssertOnlyListingPages(service, 10);
            CollectionAssert.AreEqual(new[] { "RAPID", "X 5 Y 5", "RETURN" }, controller.GetProgram(10));

            ProgramInstallResult replaced = installer.Install(Program, true);

            Assert.IsTrue(replaced.Success, replaced.Message);
            CollectionAssert.AreEqual(Body, controller.GetProgram(10).Take(Body.Length).ToArray());
        }

        [TestMethod]
        public void Install_WhenTheListingRunsPastOneTransferBlock_ReadsItBackPageByPage()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(LongProgram(400), false);

            Assert.IsTrue(result.Success, result.Message);
            StringAssert.Contains(result.Message, "403 条语句");
            Assert.IsTrue(service.SentCommands.Where(command => command.StartsWith("LIST PROG")).All(command => command.StartsWith("LIST PROG 10,")),
                "Every read of the listing asks for a page");
            CollectionAssert.AreEqual(LongProgramBody(400).Concat(new[] { "RETURN" }).ToArray(), controller.GetProgram(10));
        }

        [TestMethod]
        public void Install_WhenTheSlotHoldsAProgramLongerThanOneTransferBlock_ReportsItOccupied()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            string[] stored = Enumerable.Range(1, 400).Select(i => "X " + i + " Y " + -i).ToArray();
            controller.SetProgram(10, stored);
            PmacProgramInstaller installer = new PmacProgramInstaller(service);

            ProgramInstallResult refused = installer.Install(LongProgram(300), false);

            Assert.IsFalse(refused.Success);
            Assert.IsTrue(refused.SlotOccupied, refused.Message);
            StringAssert.Contains(refused.Message, "400 行");
            Assert.IsFalse(service.SentCommands.Contains("OPEN PROG 10 CLEAR"));
            CollectionAssert.AreEqual(stored, controller.GetProgram(10));

            ProgramInstallResult replaced = installer.Install(LongProgram(300), true);

            Assert.IsTrue(replaced.Success, replaced.Message);
        }

        /// <summary>A program of <paramref name="moves"/> straight moves; a few hundred make a listing longer than one transfer block.</summary>
        private static string LongProgram(int moves)
        {
            return "&1\r\nOPEN PROG 10 CLEAR\r\n" + string.Join("\r\n", LongProgramBody(moves)) + "\r\nCLOSE\r\n";
        }

        private static string[] LongProgramBody(int moves)
        {
            List<string> body = new List<string> { "LINEAR", "F 25" };
            for (int i = 1; i <= moves; i++)
            {
                body.Add("X " + i + " Y " + -i);
            }
            body.Add("DWELL 0");
            return body.ToArray();
        }

        [TestMethod]
        public void Install_TreatsListingLayoutDifferencesAsTheSameProgram()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            controller.ListingTransform = listed => listed.ToLowerInvariant().Replace(" ", string.Empty);

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsTrue(result.Success, result.Message);
        }

        [TestMethod]
        public void Install_WhenAStatementIsRejected_ClearsTheBufferAndReportsTheLine()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            controller.RejectedStatement = "X 10.5 Y -3";

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.Message, "第 15 行");
            StringAssert.Contains(result.Message, "X 10.5 Y -3");
            StringAssert.Contains(result.Message, "ERR003");
            StringAssert.Contains(result.Message, "已清空 PROG 10");

            List<string> statements = Statements.Take(12).ToList();
            statements.Add("X 10.5 Y -3");
            // The slot is empty, so one refused page is all the read before the entry.
            List<string> expected = new List<string> { "LIST PROG 10,0,64", "SIZE" };
            expected.AddRange(statements);
            expected.AddRange(new[] { "CLOSE", "OPEN PROG 10 CLEAR", "CLOSE" });
            CollectionAssert.AreEqual(expected, service.SentCommands);

            // The slot now holds nothing that could need overwriting.
            controller.RejectedStatement = null;
            ProgramInstallResult retry = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsTrue(retry.Success, retry.Message);
            Assert.IsFalse(retry.SlotOccupied);
        }

        [TestMethod]
        public void Install_WhenAHeaderStatementIsRejected_ReportsTheLineWithoutOpeningTheBuffer()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            controller.RejectedStatement = "UNDEFINE ALL";

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.Message, "第 5 行");
            StringAssert.Contains(result.Message, "PROG 未改动");
            Assert.IsFalse(service.SentCommands.Contains("OPEN PROG 10 CLEAR"));
            Assert.IsNull(controller.GetProgram(10));
            Assert.AreEqual("CLOSE", service.SentCommands[service.SentCommands.Count - 1]);
        }

        [TestMethod]
        public void Install_WhenTheReadBackDiffers_FailsAndKeepsTheListing()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            controller.ListingTransform = listed => listed.Replace("X10.5", "X99");

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsFalse(result.Success);
            Assert.IsFalse(result.SlotOccupied);
            StringAssert.Contains(result.Message, "第 6 个语句");
            StringAssert.Contains(result.ReadbackText, "X99");
        }

        [TestMethod]
        public void Install_WhenTheListingReportsANumberAsPMACKeptIt_ReadsTheProgramBackEqual_AndSeesItThereTheNextTime()
        {
            // A listing of the Clipper reports numbers within 1e-6 of those sent (2026-12-26); the fake repeats
            // them as sent, so its listing is rewritten here the way the controller reports them.
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            controller.ListingTransform = listed => listed.Replace("X10.5Y-3", "X10.4999995Y-2.9999998");

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsTrue(result.Success, result.Message);
            service.SentCommands.Clear();

            result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsTrue(result.Success, result.Message);
            Assert.IsFalse(result.SlotOccupied, "The program is there, so the PROG is not reported as taken by another.");
            CollectionAssert.DoesNotContain(service.SentCommands, "OPEN PROG 10 CLEAR");
        }

        [TestMethod]
        public void Install_WhenAnotherClientPolledDuringEntry_NamesTheCommandsItLeftInTheProgram()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            controller.Intruders.Add(2, "M145 M245");
            controller.Intruders.Add(3, "M145");

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsFalse(result.Success);
            Assert.IsFalse(result.SlotOccupied);
            StringAssert.Contains(result.Message, "PROG 10");
            StringAssert.Contains(result.Message, "不属于本程序的命令");
            StringAssert.Contains(result.Message, "「M145M245」「M145」");
            StringAssert.Contains(result.Message, "其他客户端");
            StringAssert.Contains(result.ReadbackText, "M145M245");
        }

        [TestMethod]
        public void Install_WhenDisconnectedOrWhileMoving_EntersNothing()
        {
            FakePmacService service = new FakePmacService();
            PmacProgramInstaller installer = new PmacProgramInstaller(service);

            ProgramInstallResult offline = installer.Install(Program, false);

            Assert.IsFalse(offline.Success);
            Assert.AreEqual("未连接控制器", offline.Message);
            Assert.IsEmpty(service.SentCommands);

            FakeStage.SetStage(service, 0, 0);
            FakeStage.SetMoving(service, true);
            ProgramInstallResult moving = installer.Install(Program, false);

            Assert.IsFalse(moving.Success);
            StringAssert.Contains(moving.Message, "轴正在运动");
            Assert.IsEmpty(service.SentCommands);
        }

        [TestMethod]
        public void Install_WhenTheSlotCannotBeListed_ReportsTheControllerError()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 0, 0);
            FakePmacController controller = new FakePmacController(service);
            controller.ListErrorReply = "\aERR015\r\n";

            ProgramInstallResult result = new PmacProgramInstaller(service).Install(Program, false);

            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.Message, "读取 PROG 10 失败");
            StringAssert.Contains(result.Message, "ERR015");
            Assert.IsFalse(service.SentCommands.Contains("OPEN PROG 10 CLEAR"));
        }

        [TestMethod]
        public void Install_WithoutAProgramBufferEntry_ReportsTheTextProblem()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };

            ProgramInstallResult result = new PmacProgramInstaller(service).Install("CLOSE\r\n&1\r\n", false);

            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.Message, "OPEN PROG");
            Assert.IsEmpty(service.SentCommands);
        }
    }
}
