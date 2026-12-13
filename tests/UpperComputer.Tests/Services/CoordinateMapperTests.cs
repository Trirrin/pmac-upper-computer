using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;

namespace UpperComputer.Tests.Services
{
    [TestClass]
    public class CoordinateMapperTests
    {
        [TestMethod]
        public void PixelToMachine_AndBack_RoundTripsWithinTolerance()
        {
            IMapper mapper = new CoordinateMapper(new MapConfig());
            GeoPoint pixel = new GeoPoint(123.4, 56.7);

            GeoPoint machine = mapper.PixelToMachine(pixel);
            GeoPoint back = mapper.MachineToPixel(machine);

            double error = Math.Abs(pixel.X - back.X) + Math.Abs(pixel.Y - back.Y);
            Assert.IsLessThan(1e-6, error, string.Format("Round-trip error was {0:E2}.", error));
        }
    }
}
