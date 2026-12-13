using System;
using System.Collections.Generic;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>
    /// 导出时的块重建：解析阶段把块引用就地展开成普通图元，导出时如果这一组图元仍然完整、
    /// 且当初的变换可逆（均匀正缩放），就把它们逆变换回块坐标系，重新写成 BLOCK 定义 + INSERT。
    /// 这样在 AutoCAD 里打开仍是块，能用块编辑器统一改；不满足条件的实例退回散实体，
    /// 不会因为追求结构而丢失或错位任何一段几何。
    /// </summary>
    public static class BlockBuilder
    {
        public sealed class Instance
        {
            public BlockRef Ref;
            public List<GeoShape> Shapes;
        }

        /// <summary>按块实例分组，筛出可以还原的实例（图元数对得上、变换可逆）。</summary>
        public static List<Instance> Collect(List<GeoShape> shapes)
        {
            List<Instance> result = new List<Instance>();
            if (shapes == null)
            {
                return result;
            }

            Dictionary<BlockRef, List<GeoShape>> map = new Dictionary<BlockRef, List<GeoShape>>();
            List<BlockRef> order = new List<BlockRef>();
            foreach (GeoShape s in shapes)
            {
                if (s == null || s.Block == null)
                {
                    continue;
                }
                List<GeoShape> list;
                if (!map.TryGetValue(s.Block, out list))
                {
                    list = new List<GeoShape>();
                    map[s.Block] = list;
                    order.Add(s.Block);
                }
                list.Add(s);
            }

            foreach (BlockRef r in order)
            {
                List<GeoShape> list = map[r];
                if (!r.IsRestorable || list.Count != r.Count)
                {
                    continue;
                }
                result.Add(new Instance { Ref = r, Shapes = list });
            }
            return result;
        }

        /// <summary>把可还原实例里的图元挑出来，导出散实体时跳过它们。</summary>
        public static HashSet<GeoShape> MemberSet(List<Instance> instances)
        {
            HashSet<GeoShape> set = new HashSet<GeoShape>();
            foreach (Instance i in instances)
            {
                foreach (GeoShape s in i.Shapes)
                {
                    set.Add(s);
                }
            }
            return set;
        }

        /// <summary>块定义所用的图元：实例图元逆变换回块坐标系（副本，不改动画布上的数据）。</summary>
        public static List<GeoShape> ToBlockCoordinates(Instance instance)
        {
            return ShapeTransform.Reverse(instance.Shapes, instance.Ref.Tx, instance.Ref.Ty,
                instance.Ref.Sx, instance.Ref.Sy, instance.Ref.Rot);
        }

        /// <summary>
        /// 块名清洗：DXF/DWG 的块名不允许出现 &lt; &gt; / \ " : ; ? * | , = 与前后空白。
        /// 非法字符替换成下划线，空名退化为 BLOCK。
        /// </summary>
        public static string CleanName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "BLOCK";
            }
            char[] bad = { '<', '>', '/', '\\', '"', ':', ';', '?', '*', '|', ',', '=', '\t', '\r', '\n' };
            char[] chars = name.Trim().ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(bad, chars[i]) >= 0)
                {
                    chars[i] = '_';
                }
            }
            string cleaned = new string(chars);
            return cleaned.Length == 0 ? "BLOCK" : cleaned;
        }
    }
}
