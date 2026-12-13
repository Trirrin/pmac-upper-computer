using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>
    /// 把图元列表写成 AutoCAD 2000 (AC1015) ASCII DXF，坐标一律毫米（$INSUNITS=4）。
    /// 导出前会把块、圆弧离散等已展开的图元写成 LINE / CIRCLE / ARC / LWPOLYLINE，
    /// 因此任何主流 CAD（AutoCAD、中望、CAXA、DraftSight）都能直接打开并继续编辑。
    /// </summary>
    public static class DxfWriter
    {
        public static void Save(string path, List<GeoShape> shapes)
        {
            File.WriteAllText(path, Build(shapes), new UTF8Encoding(false));
        }

        public static string Build(List<GeoShape> shapes)
        {
            StringBuilder sb = new StringBuilder();
            List<BlockBuilder.Instance> instances = BlockBuilder.Collect(shapes);
            HashSet<GeoShape> members = BlockBuilder.MemberSet(instances);

            sb.AppendLine("999");
            sb.AppendLine("UpperComputer DXF export");

            // -------- HEADER --------
            sb.AppendLine("0"); sb.AppendLine("SECTION");
            sb.AppendLine("2"); sb.AppendLine("HEADER");
            sb.AppendLine("9"); sb.AppendLine("$ACADVER");
            sb.AppendLine("1"); sb.AppendLine("AC1015");
            sb.AppendLine("9"); sb.AppendLine("$INSUNITS");
            sb.AppendLine("70"); sb.AppendLine("4");
            double l, b, r, t;
            if (Bounds(shapes, out l, out b, out r, out t))
            {
                sb.AppendLine("9"); sb.AppendLine("$EXTMIN");
                sb.AppendLine("10"); sb.AppendLine(Num(l));
                sb.AppendLine("20"); sb.AppendLine(Num(b));
                sb.AppendLine("30"); sb.AppendLine("0.0");
                sb.AppendLine("9"); sb.AppendLine("$EXTMAX");
                sb.AppendLine("10"); sb.AppendLine(Num(r));
                sb.AppendLine("20"); sb.AppendLine(Num(t));
                sb.AppendLine("30"); sb.AppendLine("0.0");
            }
            sb.AppendLine("0"); sb.AppendLine("ENDSEC");

            // -------- TABLES（图层表） --------
            List<string> layers = CollectLayers(shapes, instances);
            sb.AppendLine("0"); sb.AppendLine("SECTION");
            sb.AppendLine("2"); sb.AppendLine("TABLES");
            sb.AppendLine("0"); sb.AppendLine("TABLE");
            sb.AppendLine("2"); sb.AppendLine("LAYER");
            sb.AppendLine("70"); sb.AppendLine(layers.Count.ToString(CultureInfo.InvariantCulture));
            foreach (string layer in layers)
            {
                sb.AppendLine("0"); sb.AppendLine("LAYER");
                sb.AppendLine("2"); sb.AppendLine(layer);
                sb.AppendLine("70"); sb.AppendLine("0");
                sb.AppendLine("62"); sb.AppendLine("7");
                sb.AppendLine("6"); sb.AppendLine("CONTINUOUS");
            }
            sb.AppendLine("0"); sb.AppendLine("ENDTAB");
            sb.AppendLine("0"); sb.AppendLine("ENDSEC");

            // -------- 块重建：完整的块实例还原成 BLOCK + INSERT，其余散写 --------
            if (instances.Count > 0)
            {
                sb.AppendLine("0"); sb.AppendLine("SECTION");
                sb.AppendLine("2"); sb.AppendLine("BLOCKS");
                HashSet<string> written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (BlockBuilder.Instance inst in instances)
                {
                    string blockName = BlockBuilder.CleanName(inst.Ref.Name);
                    if (!written.Add(blockName))
                    {
                        continue;
                    }
                    sb.AppendLine("0"); sb.AppendLine("BLOCK");
                    sb.AppendLine("8"); sb.AppendLine("0");
                    sb.AppendLine("2"); sb.AppendLine(blockName);
                    sb.AppendLine("70"); sb.AppendLine("0");
                    sb.AppendLine("10"); sb.AppendLine("0.0");
                    sb.AppendLine("20"); sb.AppendLine("0.0");
                    sb.AppendLine("30"); sb.AppendLine("0.0");
                    sb.AppendLine("3"); sb.AppendLine(blockName);
                    sb.AppendLine("1"); sb.AppendLine("");
                    foreach (GeoShape def in BlockBuilder.ToBlockCoordinates(inst))
                    {
                        WriteShape(sb, def);
                    }
                    sb.AppendLine("0"); sb.AppendLine("ENDBLK");
                    sb.AppendLine("8"); sb.AppendLine("0");
                }
                sb.AppendLine("0"); sb.AppendLine("ENDSEC");
            }

            // -------- ENTITIES --------
            sb.AppendLine("0"); sb.AppendLine("SECTION");
            sb.AppendLine("2"); sb.AppendLine("ENTITIES");
            foreach (BlockBuilder.Instance inst in instances)
            {
                sb.AppendLine("0"); sb.AppendLine("INSERT");
                sb.AppendLine("8"); sb.AppendLine("0");
                sb.AppendLine("2"); sb.AppendLine(BlockBuilder.CleanName(inst.Ref.Name));
                Code(sb, 10, Num(inst.Ref.Tx));
                Code(sb, 20, Num(inst.Ref.Ty));
                Code(sb, 30, "0.0");
                Code(sb, 41, Num(inst.Ref.Sx));
                Code(sb, 42, Num(inst.Ref.Sy));
                Code(sb, 43, "1.0");
                Code(sb, 50, Num(inst.Ref.Rot));
            }
            foreach (GeoShape s in shapes)
            {
                if (members.Contains(s))
                {
                    continue;
                }
                WriteShape(sb, s);
            }
            sb.AppendLine("0"); sb.AppendLine("ENDSEC");
            sb.AppendLine("0"); sb.AppendLine("EOF");
            return sb.ToString();
        }

        private static void WriteShape(StringBuilder sb, GeoShape s)
        {
            string layer = string.IsNullOrEmpty(s.Layer) ? "0" : s.Layer;
            int aci = ToAci(s.Color);

            if (s.Type == ShapeType.Line)
            {
                LineShape ln = (LineShape)s;
                Head(sb, "LINE", layer, aci);
                Code(sb, 10, Num(ln.Start.X)); Code(sb, 20, Num(ln.Start.Y)); Code(sb, 30, "0.0");
                Code(sb, 11, Num(ln.End.X)); Code(sb, 21, Num(ln.End.Y)); Code(sb, 31, "0.0");
            }
            else if (s.Type == ShapeType.Circle)
            {
                CircleShape c = (CircleShape)s;
                Head(sb, "CIRCLE", layer, aci);
                Code(sb, 10, Num(c.Center.X)); Code(sb, 20, Num(c.Center.Y)); Code(sb, 30, "0.0");
                Code(sb, 40, Num(c.Radius));
            }
            else if (s.Type == ShapeType.Arc)
            {
                ArcShape a = (ArcShape)s;
                double sweep = a.EndAngle - a.StartAngle;
                if (sweep <= 0)
                {
                    sweep += 360;
                }
                double start = a.StartAngle % 360;
                if (start < 0)
                {
                    start += 360;
                }
                Head(sb, "ARC", layer, aci);
                Code(sb, 10, Num(a.Center.X)); Code(sb, 20, Num(a.Center.Y)); Code(sb, 30, "0.0");
                Code(sb, 40, Num(a.Radius));
                Code(sb, 50, Num(start));
                Code(sb, 51, Num(start + sweep));
            }
            else if (s.Type == ShapeType.Rectangle)
            {
                RectangleShape rc = (RectangleShape)s;
                GeoPoint[] pts = rc.Corners();
                WriteLwPolyline(sb, layer, aci, pts, true);
            }
            else if (s.Type == ShapeType.Polyline)
            {
                PolylineShape p = (PolylineShape)s;
                if (p.Points.Count < 2)
                {
                    return;
                }
                bool closed = p.Points.Count > 2 &&
                    Math.Abs(p.Points[0].X - p.Points[p.Points.Count - 1].X) < 1e-9 &&
                    Math.Abs(p.Points[0].Y - p.Points[p.Points.Count - 1].Y) < 1e-9;
                GeoPoint[] pts = p.Points.ToArray();
                if (closed)
                {
                    Array.Resize(ref pts, pts.Length - 1);
                }
                WriteLwPolyline(sb, layer, aci, pts, closed);
            }
        }

        private static void WriteLwPolyline(StringBuilder sb, string layer, int aci, GeoPoint[] pts, bool closed)
        {
            Head(sb, "LWPOLYLINE", layer, aci);
            Code(sb, 90, pts.Length.ToString(CultureInfo.InvariantCulture));
            Code(sb, 70, closed ? "1" : "0");
            foreach (GeoPoint p in pts)
            {
                Code(sb, 10, Num(p.X));
                Code(sb, 20, Num(p.Y));
            }
        }

        private static void Head(StringBuilder sb, string type, string layer, int aci)
        {
            sb.AppendLine("0"); sb.AppendLine(type);
            sb.AppendLine("8"); sb.AppendLine(layer);
            if (aci > 0 && aci != 7)
            {
                sb.AppendLine("62"); sb.AppendLine(aci.ToString(CultureInfo.InvariantCulture));
            }
        }

        private static void Code(StringBuilder sb, int code, string value)
        {
            sb.AppendLine(code.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine(value);
        }

        private static string Num(double v)
        {
            if (Math.Abs(v) < 1e-12)
            {
                v = 0;
            }
            return v.ToString("0.############", CultureInfo.InvariantCulture);
        }

        private static List<string> CollectLayers(List<GeoShape> shapes, List<BlockBuilder.Instance> instances)
        {
            List<string> list = new List<string>();
            foreach (GeoShape s in shapes)
            {
                string name = string.IsNullOrEmpty(s.Layer) ? "0" : s.Layer;
                if (!list.Contains(name))
                {
                    list.Add(name);
                }
            }
            // 块定义里用到的图层也要登记，否则 CAD 打开时会提示图层缺失
            foreach (BlockBuilder.Instance inst in instances)
            {
                foreach (GeoShape s in inst.Shapes)
                {
                    string name = string.IsNullOrEmpty(s.Layer) ? "0" : s.Layer;
                    if (!list.Contains(name))
                    {
                        list.Add(name);
                    }
                }
            }
            if (list.Count == 0)
            {
                list.Add("0");
            }
            else if (!list.Contains("0"))
            {
                list.Insert(0, "0");
            }
            return list;
        }

        /// <summary>颜色反查最接近的 ACI 索引（1~9），白色/黑色统一按 7 处理。</summary>
        private static int ToAci(Color c)
        {
            int[] aci = { 1, 2, 3, 4, 5, 6, 7, 8 };
            Color[] palette =
            {
                Color.FromArgb(200, 40, 40), Color.FromArgb(190, 160, 20), Color.FromArgb(40, 140, 60),
                Color.FromArgb(40, 150, 160), Color.FromArgb(40, 80, 190), Color.FromArgb(160, 50, 160),
                Color.FromArgb(30, 30, 30), Color.Gray
            };
            int best = 7;
            double bestD = double.MaxValue;
            for (int i = 0; i < palette.Length; i++)
            {
                double dr = c.R - palette[i].R;
                double dg = c.G - palette[i].G;
                double db = c.B - palette[i].B;
                double d = dr * dr + dg * dg + db * db;
                if (d < bestD)
                {
                    bestD = d;
                    best = aci[i];
                }
            }
            if (bestD > 120 * 120)
            {
                best = 7;
            }
            return best;
        }

        /// <summary>包围盒，供 HEADER 的 $EXTMIN / $EXTMAX 与调用方校验使用。</summary>
        public static bool Bounds(List<GeoShape> shapes, out double left, out double bottom, out double right, out double top)
        {
            left = double.MaxValue;
            bottom = double.MaxValue;
            right = double.MinValue;
            top = double.MinValue;
            bool any = false;
            foreach (GeoShape s in shapes)
            {
                any = true;
                if (s.Type == ShapeType.Line)
                {
                    LineShape l = (LineShape)s;
                    left = Math.Min(left, Math.Min(l.Start.X, l.End.X));
                    right = Math.Max(right, Math.Max(l.Start.X, l.End.X));
                    bottom = Math.Min(bottom, Math.Min(l.Start.Y, l.End.Y));
                    top = Math.Max(top, Math.Max(l.Start.Y, l.End.Y));
                }
                else if (s.Type == ShapeType.Circle || s.Type == ShapeType.Arc)
                {
                    GeoPoint c = s.Type == ShapeType.Circle ? ((CircleShape)s).Center : ((ArcShape)s).Center;
                    double rad = s.Type == ShapeType.Circle ? ((CircleShape)s).Radius : ((ArcShape)s).Radius;
                    left = Math.Min(left, c.X - rad);
                    right = Math.Max(right, c.X + rad);
                    bottom = Math.Min(bottom, c.Y - rad);
                    top = Math.Max(top, c.Y + rad);
                }
                else if (s.Type == ShapeType.Rectangle)
                {
                    RectangleShape rc = (RectangleShape)s;
                    left = Math.Min(left, rc.Left);
                    right = Math.Max(right, rc.Right);
                    bottom = Math.Min(bottom, rc.Bottom);
                    top = Math.Max(top, rc.Top);
                }
                else
                {
                    PolylineShape p = (PolylineShape)s;
                    foreach (GeoPoint q in p.Points)
                    {
                        left = Math.Min(left, q.X);
                        right = Math.Max(right, q.X);
                        bottom = Math.Min(bottom, q.Y);
                        top = Math.Max(top, q.Y);
                    }
                }
            }
            return any;
        }
    }
}
