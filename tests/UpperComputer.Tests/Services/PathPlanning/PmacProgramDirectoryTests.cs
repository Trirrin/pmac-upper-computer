using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Services;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services.PathPlanning
{
    [TestClass]
    public class PmacProgramDirectoryTests
    {
        private static readonly string[] Pages = { "RHX:$003000,56", "RHX:$003038,56", "RHX:$003070,56", "RHX:$0030A8,56" };

        /// <summary>The table as the Clipper reports it: a used entry is FF followed by the program number, an unused one 000000.</summary>
        private static string Table(params int[] numbers)
        {
            IEnumerable<int> entries = numbers.Concat(Enumerable.Repeat(-1, PmacProgramDirectory.TableEntries - numbers.Length));
            return string.Join(" ", entries.Select(number => number < 0 ? "000000" : "FF" + number.ToString("X4", CultureInfo.InvariantCulture)).ToArray());
        }

        /// <summary>Answers each paged read with the words the controller holds at that address.</summary>
        private static Func<string, string> PagedTable(params int[] numbers)
        {
            string[] words = Table(numbers).Split(' ');
            return command =>
            {
                Match page = Regex.Match(command, @"^RHX:\$([0-9A-F]{6}),(\d+)$");
                int first = Convert.ToInt32(page.Groups[1].Value, 16) - 0x003000;
                return string.Join(" ", words, first, int.Parse(page.Groups[2].Value, CultureInfo.InvariantCulture));
            };
        }

        [TestMethod]
        public void Read_SendsTheTableInPages_AndReportsARejectedPage()
        {
            // A reply longer than about 1400 characters does not come back whole from the Clipper (measured
            // 2026-12-15), so the whole table is not asked for at once.
            FakePmacService service = new FakePmacService { IsConnected = true };
            service.CommandHandler = PagedTable(10, 3);

            ProgramDirectory directory = PmacProgramDirectory.Read(service);

            Assert.IsTrue(directory.IsRead, directory.Error);
            CollectionAssert.AreEqual(Pages, service.SentCommands);
            CollectionAssert.AreEqual(new[] { 3, 10 }, directory.StoredPrograms.ToArray());

            service.SentCommands.Clear();
            service.RejectedCommands.Add(Pages[2]);
            directory = PmacProgramDirectory.Read(service);

            Assert.IsFalse(directory.IsRead);
            Assert.AreEqual("读取控制器程序表失败：ERR003：数据错误或无法识别的命令", directory.Error);
            Assert.IsEmpty(directory.StoredPrograms);
            CollectionAssert.AreEqual(Pages.Take(3).ToArray(), service.SentCommands);
        }

        [TestMethod]
        public void Read_WhenAPageComesBackShort_ReportsTheTableAsNotRead()
        {
            // The second page stops after ten words, as a reply that lost characters did on 2026-12-15.
            FakePmacService service = new FakePmacService { IsConnected = true };
            Func<string, string> paged = PagedTable(10);
            service.CommandHandler = command => command == Pages[1] ? paged(command).Remove(7 * 10) : paged(command);

            ProgramDirectory directory = PmacProgramDirectory.Read(service);

            Assert.IsFalse(directory.IsRead);
            Assert.AreEqual("读取控制器程序表失败：应答含 178 个值，应为 224 个", directory.Error);
            Assert.IsEmpty(directory.StoredPrograms);
        }

        [TestMethod]
        public void Read_WithoutAConnection_ReportsItAndSendsNothing()
        {
            FakePmacService service = new FakePmacService { IsConnected = false };

            ProgramDirectory directory = PmacProgramDirectory.Read(service);

            Assert.IsFalse(directory.IsRead);
            Assert.AreEqual("未连接控制器", directory.Error);
            Assert.IsEmpty(service.SentCommands);
            Assert.IsFalse(PmacProgramDirectory.Read(null).IsRead);
        }

        [TestMethod]
        public void Parse_KeepsTheProgramNumbersOfUsedEntriesInAscendingOrder()
        {
            // 00000A: a plain entry; 010064: entry status set in the high 8 bits; 000000 / FFFFFF: unused;
            // 008000 and 00FFFF: outside the 1..32767 range of a motion-program number.
            string reply = "00000A 010064 000000 FFFFFF\r\n008000 000003 FFFFFF 00FFFF 00000A " +
                string.Join(" ", Enumerable.Repeat("000000", PmacProgramDirectory.TableEntries - 9));

            ProgramDirectory directory = PmacProgramDirectory.Parse(reply);

            Assert.IsTrue(directory.IsRead, directory.Error);
            CollectionAssert.AreEqual(new[] { 3, 10, 100 }, directory.StoredPrograms.ToArray());
        }

        [TestMethod]
        public void Parse_OfAnEmptyTable_ReportsNoProgram()
        {
            ProgramDirectory blank = PmacProgramDirectory.Parse(Table());
            ProgramDirectory zeroed = PmacProgramDirectory.Parse(
                string.Join("\r\n", Enumerable.Repeat("000000", PmacProgramDirectory.TableEntries).ToArray()));

            Assert.IsTrue(blank.IsRead, blank.Error);
            Assert.IsEmpty(blank.StoredPrograms);
            Assert.IsTrue(zeroed.IsRead, zeroed.Error);
            Assert.IsEmpty(zeroed.StoredPrograms);
        }

        [TestMethod]
        public void Parse_OfATruncatedOrMalformedReply_IsNotRead()
        {
            ProgramDirectory shortReply = PmacProgramDirectory.Parse(Table(10).Remove(Table(10).Length - 7));
            ProgramDirectory extra = PmacProgramDirectory.Parse(Table() + " 00000A");
            ProgramDirectory malformed = PmacProgramDirectory.Parse(Table().Replace("000000", "FFFFFFF"));
            ProgramDirectory garbage = PmacProgramDirectory.Parse(Table().Replace("000000", "00G001"));
            ProgramDirectory empty = PmacProgramDirectory.Parse("  \r\n");

            Assert.IsFalse(shortReply.IsRead);
            Assert.AreEqual("读取控制器程序表失败：应答含 223 个值，应为 224 个", shortReply.Error);
            Assert.AreEqual("读取控制器程序表失败：应答含 225 个值，应为 224 个", extra.Error);
            Assert.AreEqual("读取控制器程序表失败：应答含无法解析的值「FFFFFFF」", malformed.Error);
            Assert.AreEqual("读取控制器程序表失败：应答含无法解析的值「00G001」", garbage.Error);
            Assert.AreEqual("读取控制器程序表失败：控制器无应答", empty.Error);
            Assert.IsFalse(PmacProgramDirectory.Parse(null).IsRead);
        }

        [TestMethod]
        public void FakeController_ListsStoredProgramsAndSkipsEmptiedOnes()
        {
            FakePmacService service = new FakePmacService { IsConnected = true };
            FakePmacController controller = new FakePmacController(service);
            controller.SetProgram(1000, "RAPID", "X 5 Y 5");
            controller.SetProgram(3, "X 1");
            controller.SetProgram(7);

            ProgramDirectory directory = PmacProgramDirectory.Read(service);

            Assert.IsTrue(directory.IsRead, directory.Error);
            CollectionAssert.AreEqual(new[] { 3, 1000 }, directory.StoredPrograms.ToArray());
            CollectionAssert.AreEqual(Pages, service.SentCommands);
        }
    }
}
