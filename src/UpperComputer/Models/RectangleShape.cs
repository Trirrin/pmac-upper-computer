using System;
using System.Drawing;

namespace UpperComputer.Models
{
    /// <summary>矩形图元：由一对对角点定义，边始终平行于机床坐标轴。</summary>
    public class RectangleShape : GeoShape
    {
        public GeoPoint Corner1 { get; set; }

        public GeoPoint Corner2 { get; set; }

        public RectangleShape()
        {
            Type = ShapeType.Rectangle;
        }

        public double Left { get { return Math.Min(Corner1.X, Corner2.X); } }

        public double Right { get { return Math.Max(Corner1.X, Corner2.X); } }

        public double Bottom { get { return Math.Min(Corner1.Y, Corner2.Y); } }

        public double Top { get { return Math.Max(Corner1.Y, Corner2.Y); } }

        public double Width { get { return Right - Left; } }

        public double Height { get { return Top - Bottom; } }

        /// <summary>逆时针四角点，从左上角开始，供绘制与路径导出复用。</summary>
        public GeoPoint[] Corners()
        {
            return new GeoPoint[]
            {
                new GeoPoint(Left, Top),
                new GeoPoint(Right, Top),
                new GeoPoint(Right, Bottom),
                new GeoPoint(Left, Bottom)
            };
        }
    }
}
