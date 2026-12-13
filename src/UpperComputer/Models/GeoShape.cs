using System.Drawing;

namespace UpperComputer.Models
{
    public enum ShapeType
    {
        Line = 0,
        Arc = 1,
        Polyline = 2,
        Circle = 3,
        Rectangle = 4
    }

    /// <summary>图元抽象基类：直线 / 圆弧 / 折线统一模型。</summary>
    public abstract class GeoShape
    {
        public string Id { get; set; }

        public ShapeType Type { get; protected set; }

        public string Layer { get; set; }

        public Color Color { get; set; }

        /// <summary>
        /// 来源块实例；散图元为 null。同一块实例展开出的图元共享同一个对象，
        /// 导出时按它分组把图元还原成 BLOCK + INSERT。
        /// </summary>
        public BlockRef Block { get; set; }

        protected GeoShape()
        {
            Layer = "0";
            Color = Color.Black;
        }
    }
}
