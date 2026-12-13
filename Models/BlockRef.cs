using System;

namespace UpperComputer.Models
{
    /// <summary>
    /// 一次块引用（INSERT）的原始参数。解析时块内实体已被就地展开到画布坐标，
    /// 这个对象被同一实例展开出的所有图元共享，导出时据此把图元逆变换回块坐标系、
    /// 重建 BLOCK 定义 + INSERT，从而在 AutoCAD 里仍可用块编辑器修改。
    /// 散图元（未从块展开）的 Block 为 null。
    /// </summary>
    public class BlockRef
    {
        public BlockRef()
        {
            Sx = 1;
            Sy = 1;
        }

        /// <summary>块名（与图纸中的块定义同名，导出时沿用）。</summary>
        public string Name { get; set; }

        /// <summary>插入点 X（图纸坐标，毫米）。</summary>
        public double Tx { get; set; }

        /// <summary>插入点 Y（图纸坐标，毫米）。</summary>
        public double Ty { get; set; }

        /// <summary>X 方向比例。</summary>
        public double Sx { get; set; }

        /// <summary>Y 方向比例。</summary>
        public double Sy { get; set; }

        /// <summary>旋转角（度，顺时针为正，与 DXF 的组码 50 一致）。</summary>
        public double Rot { get; set; }

        /// <summary>该实例展开出的图元数。导出前核对，数量不符说明用户改动过，放弃重建。</summary>
        public int Count { get; set; }

        /// <summary>
        /// 能否在导出时还原成 INSERT：均匀正缩放（负缩放是镜像，圆与弧的角度要翻转）。
        /// 非均匀缩放的圆在展开时已退化成椭圆折线，逆变换回不去真正的圆，故一并放弃。
        /// </summary>
        public bool IsRestorable
        {
            get
            {
                return !string.IsNullOrEmpty(Name)
                    && Count > 1
                    && Sx > 1e-9
                    && Sy > 1e-9
                    && Math.Abs(Sx - Sy) <= 1e-9 * Math.Max(1.0, Math.Abs(Sx));
            }
        }
    }
}
