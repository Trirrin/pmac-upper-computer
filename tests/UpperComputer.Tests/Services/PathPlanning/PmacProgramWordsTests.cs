using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Services.PathPlanning;

namespace UpperComputer.Tests.Services.PathPlanning
{
    [TestClass]
    public class PmacProgramWordsTests
    {
        [TestMethod]
        public void TryCount_CountsAStatementAsTheClipperStoresIt()
        {
            // Each statement as this program writes it, spaced, and the words it took in a program stored
            // on the Clipper, from the word addresses of its listing of 2026-12-16.
            KeyValuePair<string, int>[] measured =
            {
                new KeyValuePair<string, int>("X 25:0 Y 0:0", 4),
                new KeyValuePair<string, int>("X -24.96067038:0.420152545 Y 1.40176118:7.481509209", 4),
                new KeyValuePair<string, int>("PVT 187.06866455", 1),
                new KeyValuePair<string, int>("X 35.4708 Y 26.9754", 2),
                new KeyValuePair<string, int>("X 31 Y 70.5 I 63.6396 J 63.6396", 4),
                new KeyValuePair<string, int>("X 69.767 Y 109.4541 I -0.4107 J -0.5884", 4),
                new KeyValuePair<string, int>("NORMAL K-1", 2),
                new KeyValuePair<string, int>("DWELL 0", 1),
                new KeyValuePair<string, int>("TA 100", 1),
                new KeyValuePair<string, int>("TS 0", 1),
                new KeyValuePair<string, int>("F 25", 1),
                new KeyValuePair<string, int>("TM 20", 1),
                new KeyValuePair<string, int>("ABS", 1),
                new KeyValuePair<string, int>("INC(R)", 1),
                new KeyValuePair<string, int>("FRAX(X,Y)", 1),
                new KeyValuePair<string, int>("RAPID", 1),
                new KeyValuePair<string, int>("LINEAR", 1),
                new KeyValuePair<string, int>("CIRCLE1", 1),
                new KeyValuePair<string, int>("CIRCLE2", 1),
                new KeyValuePair<string, int>("SPLINE1", 1)
            };

            foreach (KeyValuePair<string, int> statement in measured)
            {
                int words;
                Assert.IsTrue(PmacProgramWords.TryCount(statement.Key, out words), statement.Key);
                Assert.AreEqual(statement.Value, words, statement.Key);
            }
        }

        [TestMethod]
        public void TryCount_SumsToTheAddressesOfAStoredProgram()
        {
            // The start of PROG 20 as the Clipper lists it: the word address of every statement.
            KeyValuePair<string, int>[] listed =
            {
                new KeyValuePair<string, int>("ABS", 0),
                new KeyValuePair<string, int>("PVT 50.00050354", 1),
                new KeyValuePair<string, int>("X 25:0 Y 0:0", 2),
                new KeyValuePair<string, int>("DWELL 0", 6),
                new KeyValuePair<string, int>("PVT 187.06866455", 7),
                new KeyValuePair<string, int>("X 24.96067038:-0.420152545 Y 1.40176118:7.481509209", 8),
                new KeyValuePair<string, int>("PVT 187.06866455", 12),
                new KeyValuePair<string, int>("X 24.84280525:-0.8389831781 Y 2.7991119:7.446181297", 13),
                new KeyValuePair<string, int>("PVT 187.06866455", 17)
            };

            int address = 0;
            foreach (KeyValuePair<string, int> statement in listed)
            {
                Assert.AreEqual(statement.Value, address, statement.Key);
                int words;
                Assert.IsTrue(PmacProgramWords.TryCount(statement.Key, out words), statement.Key);
                address += words;
            }
        }

        [TestMethod]
        public void TryCount_KnowsNoSizeForAStatementOfAnyOtherForm()
        {
            string[] unknown =
            {
                "X(P884+0.00098506):0.02940300107 Y(P885+0):0",
                "X(P884-0.000289502) Y(P885-0.000890995)",
                "PVT(P2563)",
                "P2568=0",
                "I192=0",
                "IF(P2573<0)",
                "WHILE(P2568=0)",
                "IF(P851!=1 OR P701!=8)",
                "LIN ABS TM100 X0 Y0",
                "x 1 y 2",
                "X",
                "TA 50 60",
                "X 1:2:3 Y 4",
                ""
            };

            foreach (string statement in unknown)
            {
                int words;
                Assert.IsFalse(PmacProgramWords.TryCount(statement, out words), "[" + statement + "]");
            }
        }
    }
}
