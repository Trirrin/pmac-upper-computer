namespace UpperComputer.Models
{
    /// <summary>整圆图元：圆心 + 半径（机床坐标）。</summary>
    public class CircleShape : GeoShape
    {
        public GeoPoint Center { get; set; }

        public double Radius { get; set; }

        public CircleShape()
        {
            Type = ShapeType.Circle;
        }
    }
}
