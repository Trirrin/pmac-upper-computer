namespace UpperComputer.Models
{
    /// <summary>二维点（像素坐标或机床坐标，按所在上下文区分）。</summary>
    public class GeoPoint
    {
        public double X { get; set; }
        public double Y { get; set; }

        public GeoPoint() { }

        public GeoPoint(double x, double y)
        {
            X = x;
            Y = y;
        }
    }
}
