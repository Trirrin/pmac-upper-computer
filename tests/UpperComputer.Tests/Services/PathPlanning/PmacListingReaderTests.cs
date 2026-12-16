using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services.PathPlanning
{
    [TestClass]
    public class PmacListingReaderTests
    {
        /// <summary>A connected service that answers each command from the table and no other.</summary>
        private static FakePmacService Service(IDictionary<string, string> replies)
        {
            return new FakePmacService { IsConnected = true, CommandHandler = command => replies[command] };
        }

        private static string Page(params string[] lines)
        {
            return string.Join("\n", lines) + "\n";
        }

        [TestMethod]
        public void Read_AsksFor64WordsAtATime_AndStartsEachPageWhereTheOneBeforeEnded()
        {
            // The first page ends inside its last statement; the next repeats that statement whole.
            Dictionary<string, string> replies = new Dictionary<string, string>
            {
                { "LIST PROG 10,0,64", Page("0:ABS", "1:LIN", "2:X10.5") },
                { "LIST PROG 10,2,64", Page("2:X10.5Y-3", "4:DWE0", "5:RET") },
                { "LIST PROG 10,5,64", Page("5:RET") },
            };
            FakePmacService service = Service(replies);
            string listed;

            string error = PmacListingReader.Read(service, 10, out listed);

            Assert.IsNull(error);
            Assert.AreEqual("ABS\nLIN\nX10.5Y-3\nDWE0\nRET\n", listed);
            CollectionAssert.AreEqual(
                new[] { "LIST PROG 10,0,64", "LIST PROG 10,2,64", "LIST PROG 10,5,64" },
                service.SentCommands);
        }

        [TestMethod]
        public void Read_ForAProgramThatDoesNotExist_ReportsAnEmptyListing()
        {
            // Reply recorded from the Clipper on 2026-12-15: LIST PROGRAM reports a missing program with ERR003.
            FakePmacService service = Service(new Dictionary<string, string> { { "LIST PROG 10,0,64", "\aERR003\r\n" } });
            string listed;

            string error = PmacListingReader.Read(service, 10, out listed);

            Assert.IsNull(error);
            Assert.AreEqual(string.Empty, listed);
            CollectionAssert.AreEqual(new[] { "LIST PROG 10,0,64" }, service.SentCommands);
        }

        [TestMethod]
        public void Read_ForAnEmptyProgram_ReportsAnEmptyListing()
        {
            FakePmacService service = Service(new Dictionary<string, string> { { "LIST PROG 10,0,64", string.Empty } });
            string listed;

            string error = PmacListingReader.Read(service, 10, out listed);

            Assert.IsNull(error);
            Assert.AreEqual(string.Empty, listed);
        }

        [TestMethod]
        public void Read_WhenTheControllerRefusesAPage_ReportsWhy()
        {
            string listed;
            FakePmacService refused = Service(new Dictionary<string, string> { { "LIST PROG 10,0,64", "\aERR015\r\n" } });

            StringAssert.Contains(PmacListingReader.Read(refused, 10, out listed), "读取 PROG 10 失败：ERR015");
            Assert.AreEqual(string.Empty, listed);

            // A page past the last word of a program is refused the same way, so this means the program
            // changed while it was being read.
            FakePmacService changed = Service(new Dictionary<string, string>
            {
                { "LIST PROG 10,0,64", Page("0:ABS", "1:LIN") },
                { "LIST PROG 10,1,64", "\aERR003\r\n" },
            });

            StringAssert.Contains(PmacListingReader.Read(changed, 10, out listed), "读取 PROG 10 失败：ERR003");
            Assert.AreEqual(string.Empty, listed);
        }

        [TestMethod]
        public void Read_WhenAPageIsDamaged_FailsInsteadOfTrustingIt()
        {
            List<IDictionary<string, string>> damaged = new List<IDictionary<string, string>>
            {
                // The characters a longer reply loses on the way from the Clipper (2026-12-16) leave a line without an address.
                new Dictionary<string, string> { { "LIST PROG 10,0,64", "0:ABS\n000001000800\n2:RET\n" } },
                new Dictionary<string, string> { { "LIST PROG 10,0,64", Page("0:ABS", "5:RET", "3:LIN") } },
                new Dictionary<string, string>
                {
                    { "LIST PROG 10,0,64", Page("0:ABS", "1:LIN", "2:X10.5") },
                    { "LIST PROG 10,2,64", Page("9:DWE0", "10:RET") },
                },
            };

            foreach (IDictionary<string, string> replies in damaged)
            {
                string listed;

                string error = PmacListingReader.Read(Service(replies), 10, out listed);

                StringAssert.Contains(error, "读取 PROG 10 失败：第 ");
                StringAssert.Contains(error, " 页的应答格式异常");
                Assert.AreEqual(string.Empty, listed);
            }

            string ignored;
            StringAssert.Contains(
                PmacListingReader.Read(Service(damaged[2]), 10, out ignored), "第 2 页");
        }

        [TestMethod]
        public void Read_OnPagesRecordedFromTheClipper_RebuildsTheListingItSentWhole()
        {
            // PROG 128 of the Clipper on 2026-12-16 (firmware 1.947, I9 = 2): its three pages of 64 words and
            // the listing LIST PROG 128 sent whole. The first page ends inside the statement at 61, and the
            // page after it begins with that statement.
            FakePmacService service = Service(new Dictionary<string, string>
            {
                {
                    "LIST PROG 128,0,64",
                    Page(
                        "0:IF(P2517!=1ORP701!=8ORP2514!=2)",
                        "7:RET",
                        "8:ENDI",
                        "9:ABS",
                        "10:PVT(P2519/4)",
                        "13:X(P2515+0.15625*(P2510-P2515)):(1.125*(P2510-P2515)*1000/P2519)Y(P2516+0.15625*(P2511-P2516)):(1.125*(P2511-P2516)*1000/P2519)",
                        "29:X(P2515+0.5*(P2510-P2515)):(1.5*(P2510-P2515)*1000/P2519)Y(P2516+0.5*(P2511-P2516)):(1.5*(P2511-P2516)*1000/P2519)",
                        "45:X(P2515+0.84375*(P2510-P2515)):(1.125*(P2510-P2515)*1000/P2519)Y(P2516+0.84375*(P2511-P2516)):(1.125*(P2511-P2516)*1000/P2519)",
                        "61:X(P2515+1*(P2510-P2515))")
                },
                {
                    "LIST PROG 128,61,64",
                    Page(
                        "61:X(P2515+1*(P2510-P2515)):(0*(P2510-P2515)*1000/P2519)Y(P2516+1*(P2511-P2516)):(0*(P2511-P2516)*1000/P2519)",
                        "77:DWE0",
                        "78:RET")
                },
                { "LIST PROG 128,78,64", Page("78:RET") },
            });
            string listed;

            string error = PmacListingReader.Read(service, 128, out listed);

            Assert.IsNull(error);
            Assert.AreEqual(
                Page(
                    "IF(P2517!=1ORP701!=8ORP2514!=2)",
                    "RET",
                    "ENDI",
                    "ABS",
                    "PVT(P2519/4)",
                    "X(P2515+0.15625*(P2510-P2515)):(1.125*(P2510-P2515)*1000/P2519)Y(P2516+0.15625*(P2511-P2516)):(1.125*(P2511-P2516)*1000/P2519)",
                    "X(P2515+0.5*(P2510-P2515)):(1.5*(P2510-P2515)*1000/P2519)Y(P2516+0.5*(P2511-P2516)):(1.5*(P2511-P2516)*1000/P2519)",
                    "X(P2515+0.84375*(P2510-P2515)):(1.125*(P2510-P2515)*1000/P2519)Y(P2516+0.84375*(P2511-P2516)):(1.125*(P2511-P2516)*1000/P2519)",
                    "X(P2515+1*(P2510-P2515)):(0*(P2510-P2515)*1000/P2519)Y(P2516+1*(P2511-P2516)):(0*(P2511-P2516)*1000/P2519)",
                    "DWE0",
                    "RET"),
                listed);
        }
    }
}
