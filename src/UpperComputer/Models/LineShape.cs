namespace UpperComputer.Models
{
    /// <summary>直线图元：起点 + 终点（机床坐标）。</summary>
    public class LineShape : GeoShape
    {
        public GeoPoint Start { get; set; }
        public GeoPoint End { get; set; }

        public LineShape()
        {
            Type = ShapeType.Line;
        }
    }
}
