using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class NcProgramWriterTests
    {
        [TestMethod]
        public void Build_SampleDxf_GeneratesLinearMovesAndPositivePathLength()
        {
            using (TempDirectory temp = new TempDirectory())
            {
                string dxfPath = CadTestFixtures.WriteSampleDxf(temp);
                List<GeoShape> shapes = new DxfParser().ParseFile(dxfPath);

                string code = NcProgramWriter.Build(shapes, 0.02, 600);
                double pathLength = NcProgramWriter.PathLength(shapes, 0.02);

                Assert.Contains("LINEAR", code);
                Assert.Contains("X", code);
                Assert.IsGreaterThan(5, code.Split('\n').Length);
                Assert.IsGreaterThan(0.0, pathLength);
            }
        }
    }
}
