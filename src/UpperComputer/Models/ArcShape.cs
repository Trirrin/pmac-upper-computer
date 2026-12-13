namespace UpperComputer.Models
{
    /// <summary>圆弧图元：圆心 + 半径 + 起止角（度，GDI+ 坐标系）。</summary>
    public class ArcShape : GeoShape
    {
        public GeoPoint Center { get; set; }
        public double Radius { get; set; }
        public double StartAngle { get; set; }
        public double EndAngle { get; set; }

        public ArcShape()
        {
            Type = ShapeType.Arc;
        }
    }
}
