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

        /// <summary>Pixels one millimetre of drawing takes: the view scale times the model's own.</summary>
        public double PixelsPerDrawingMm
        {
            get { return Config.Scale * Config.Model.Scale; }
        }

        // View coordinates are the frame the scale reads (MapConfig.Model): its origin is where the axes cross.
        public GeoPoint ViewToPixel(GeoPoint view)
        {
            double px = view.X * Config.Scale + Config.OriginX;
            double py = Config.YFlip
                ? Config.OriginY - view.Y * Config.Scale
                : view.Y * Config.Scale + Config.OriginY;
            return new GeoPoint(px, py);
        }

        public GeoPoint PixelToView(GeoPoint pixel)
        {
            double vx = (pixel.X - Config.OriginX) / Config.Scale;
            double vy = Config.YFlip
                ? (Config.OriginY - pixel.Y) / Config.Scale
                : (pixel.Y - Config.OriginY) / Config.Scale;
            return new GeoPoint(vx, vy);
        }

        public GeoPoint DrawingToView(GeoPoint drawing)
        {
            return Config.Model.Apply(drawing);
        }

        public GeoPoint ViewToDrawing(GeoPoint view)
        {
            return Config.Model.Inverse.Apply(view);
        }

        // Historic names: "machine" is a drawing point here, and the pixel goes through the model like
        // everything else the canvas draws.
        public GeoPoint PixelToMachine(GeoPoint pixel)
        {
            return ViewToDrawing(PixelToView(pixel));
        }

        public GeoPoint MachineToPixel(GeoPoint machine)
        {
            return ViewToPixel(DrawingToView(machine));
        }
    }
}
