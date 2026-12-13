using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>按 MapConfig 完成像素与机床坐标互算。</summary>
    public class CoordinateMapper : IMapper
    {
        public MapConfig Config { get; }

        public CoordinateMapper(MapConfig config)
        {
            Config = config ?? new MapConfig();
        }

        public GeoPoint PixelToMachine(GeoPoint pixel)
        {
            double mx = (pixel.X - Config.OriginX) / Config.Scale;
            double my = Config.YFlip
                ? (Config.OriginY - pixel.Y) / Config.Scale
                : (pixel.Y - Config.OriginY) / Config.Scale;
            return new GeoPoint(mx, my);
        }

        public GeoPoint MachineToPixel(GeoPoint machine)
        {
            double px = machine.X * Config.Scale + Config.OriginX;
            double py = Config.YFlip
                ? Config.OriginY - machine.Y * Config.Scale
                : machine.Y * Config.Scale + Config.OriginY;
            return new GeoPoint(px, py);
        }
    }
}
