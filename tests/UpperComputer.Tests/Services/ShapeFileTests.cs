using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class ShapeFileTests
    {
        [TestMethod]
        public void SaveAndLoad_RoundTripsAllShapes()
        {
            using (TempDirectory temp = new TempDirectory())
            {
                string dxfPath = CadTestFixtures.WriteSampleDxf(temp);
                string ucgPath = temp.GetPath("project.ucg");
                List<GeoShape> shapes = new DxfParser().ParseFile(dxfPath);

                ShapeFile.Save(ucgPath, shapes);
                List<GeoShape> reloaded = ShapeFile.Load(ucgPath);

                Assert.IsNotEmpty(reloaded);
                Assert.HasCount(shapes.Count, reloaded);
            }
        }
    }
}
