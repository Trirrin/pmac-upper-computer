namespace UpperComputer.Models
{
    /// <summary>像素 ↔ 机床坐标映射参数。</summary>
    public class MapConfig
    {
        /// <summary>机床原点在画布中的像素 X。</summary>
        public double OriginX { get; set; }

        /// <summary>机床原点在画布中的像素 Y。</summary>
        public double OriginY { get; set; }

        /// <summary>比例：1 mm 对应多少像素。</summary>
        public double Scale { get; set; }

        /// <summary>Y 轴是否翻转（机床 Y 向上、画布 Y 向下时为 true）。</summary>
        public bool YFlip { get; set; }

        /// <summary>Drawing coordinates to the frame the scale reads; the canvas sets MirrorY with no plan and the plan's drawing-to-machine map with one.</summary>
        public Affine2D Model { get; set; }

        public MapConfig()
        {
            OriginX = 100;
            OriginY = 300;
            Scale = 10;
            YFlip = true;
            Model = Affine2D.Identity;
        }
    }
}
