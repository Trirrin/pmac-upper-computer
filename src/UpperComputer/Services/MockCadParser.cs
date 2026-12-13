using System.Collections.Generic;
using System.Drawing;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>Mock 解析器：生成示例直线 / 圆弧 / 折线，验证画布与数据链路。</summary>
    public class MockCadParser : ICadParser
    {
        public List<GeoShape> ParseFile(string path)
        {
            var shapes = new List<GeoShape>
            {
                new LineShape
                {
                    Id = "L1",
                    Layer = "轮廓",
                    Color = Color.Blue,
                    Start = new GeoPoint(0, 0),
                    End = new GeoPoint(30, 0)
                },
                new ArcShape
                {
                    Id = "A1",
                    Layer = "轮廓",
                    Color = Color.DarkGreen,
                    Center = new GeoPoint(15, 12),
                    Radius = 12,
                    StartAngle = 180,
                    EndAngle = 360
                },
                new PolylineShape
                {
                    Id = "P1",
                    Layer = "辅助",
                    Color = Color.Gray,
                    Points = new List<GeoPoint>
                    {
                        new GeoPoint(0, 0),
                        new GeoPoint(0, 12),
                        new GeoPoint(12, 18)
                    }
                }
            };
            return shapes;
        }
    }
}
