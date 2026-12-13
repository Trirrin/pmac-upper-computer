using System;
using System.Collections.Generic;
using System.IO;
using UpperComputer.Models;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using ACadSharp.Types.Units;
using CSMath;

namespace UpperComputer.Services
{
    /// <summary>
    /// 图元 → DWG 的出口：用 ACadSharp 的 DwgWriter 写 AutoCAD 2018（AC1032）二进制 DWG，
    /// 坐标单位毫米（$INSUNITS=4）。写出的实体只有 LINE / CIRCLE / ARC / LWPOLYLINE，
    /// 矩形按闭合多段线写盘，因此 AutoCAD、中望、CAXA 都能直接打开并继续编辑。
    /// </summary>
    public static class DwgWriterEx
    {
        public static void Save(string path, List<GeoShape> shapes)
        {
            CadDocument doc = BuildDocument(shapes, ACadVersion.AC1032);
            DwgWriter.Write(path, doc, new DwgWriterConfiguration(), null);
        }

        internal static CadDocument BuildDocument(List<GeoShape> shapes, ACadVersion version)
        {
            CadDocument doc = new CadDocument(version);
            doc.Header.InsUnits = UnitsType.Millimeters;

            double l, b, r, t;
            if (DxfWriter.Bounds(shapes, out l, out b, out r, out t))
            {
                doc.Header.ModelSpaceExtMin = new XYZ(l, b, 0);
                doc.Header.ModelSpaceExtMax = new XYZ(r, t, 0);
            }

            // 先重建块：完整的块实例写成 BLOCK 定义 + INSERT，其余图元散写
            List<BlockBuilder.Instance> instances = BlockBuilder.Collect(shapes);
            HashSet<GeoShape> members = BlockBuilder.MemberSet(instances);
            Dictionary<string, BlockRecord> records =
                new Dictionary<string, BlockRecord>(StringComparer.OrdinalIgnoreCase);

            foreach (BlockBuilder.Instance inst in instances)
            {
                string name = BlockBuilder.CleanName(inst.Ref.Name);
                BlockRecord record;
                if (!records.TryGetValue(name, out record))
                {
                    record = new BlockRecord(name);
                    doc.BlockRecords.Add(record);
                    foreach (GeoShape def in BlockBuilder.ToBlockCoordinates(inst))
                    {
                        Entity be = ToEntity(def);
                        if (be != null)
                        {
                            be.Layer = EnsureLayer(doc, def.Layer);
                            be.Color = new ACadSharp.Color((short)ToAci(def.Color));
                            record.Entities.Add(be);
                        }
                    }
                    records[name] = record;
                }

                Insert ins = new Insert(record);
                ins.Layer = EnsureLayer(doc, "0");
                ins.InsertPoint = new XYZ(inst.Ref.Tx, inst.Ref.Ty, 0);
                ins.Rotation = inst.Ref.Rot * Math.PI / 180.0; // ACadSharp 的角度是弧度
                ins.XScale = inst.Ref.Sx;
                ins.YScale = inst.Ref.Sy;
                ins.Color = new ACadSharp.Color((short)ToAci(inst.Shapes[0].Color));
                doc.Entities.Add(ins);
            }

            foreach (GeoShape s in shapes)
            {
                if (members.Contains(s))
                {
                    continue;
                }
                Entity e = ToEntity(s);
                if (e != null)
                {
                    e.Layer = EnsureLayer(doc, s.Layer);
                    e.Color = new ACadSharp.Color((short)ToAci(s.Color));
                    doc.Entities.Add(e);
                }
            }
            return doc;
        }

        private static Layer EnsureLayer(CadDocument doc, string layerName)
        {
            string name = string.IsNullOrEmpty(layerName) ? "0" : layerName;
            Layer layer;
            if (!doc.Layers.TryGetValue(name, out layer))
            {
                layer = new Layer(name);
                doc.Layers.Add(layer);
            }
            return layer;
        }

        /// <summary>Counts block instances that can be restored as INSERT entities.</summary>
        public static int CountRestorableBlocks(List<GeoShape> shapes)
        {
            return BlockBuilder.Collect(shapes).Count;
        }

        /// <summary>图元颜色反查最接近的 ACI 索引（1~9），让 CAD 里的图层/颜色观感与上位机一致。</summary>
        private static int ToAci(System.Drawing.Color c)
        {
            int[] aci = { 1, 2, 3, 4, 5, 6, 7, 8 };
            System.Drawing.Color[] palette =
            {
                System.Drawing.Color.FromArgb(200, 40, 40), System.Drawing.Color.FromArgb(190, 160, 20),
                System.Drawing.Color.FromArgb(40, 140, 60), System.Drawing.Color.FromArgb(40, 150, 160),
                System.Drawing.Color.FromArgb(40, 80, 190), System.Drawing.Color.FromArgb(160, 50, 160),
                System.Drawing.Color.FromArgb(30, 30, 30), System.Drawing.Color.Gray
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
            return bestD > 120 * 120 ? 7 : best;
        }

        private static Entity ToEntity(GeoShape s)
        {
            if (s.Type == ShapeType.Line)
            {
                LineShape l = (LineShape)s;
                return new Line
                {
                    StartPoint = new XYZ(l.Start.X, l.Start.Y, 0),
                    EndPoint = new XYZ(l.End.X, l.End.Y, 0)
                };
            }
            if (s.Type == ShapeType.Circle)
            {
                CircleShape c = (CircleShape)s;
                if (c.Radius <= 0)
                {
                    return null;
                }
                return new Circle
                {
                    Center = new XYZ(c.Center.X, c.Center.Y, 0),
                    Radius = c.Radius
                };
            }
            if (s.Type == ShapeType.Arc)
            {
                ArcShape a = (ArcShape)s;
                if (a.Radius <= 0)
                {
                    return null;
                }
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
                return new Arc
                {
                    Center = new XYZ(a.Center.X, a.Center.Y, 0),
                    Radius = a.Radius,
                    // ACadSharp 的角度一律是弧度，导出时从度换算
                    StartAngle = start * Math.PI / 180.0,
                    EndAngle = (start + sweep) * Math.PI / 180.0
                };
            }
            if (s.Type == ShapeType.Rectangle)
            {
                RectangleShape rc = (RectangleShape)s;
                GeoPoint[] corners = rc.Corners();
                LwPolyline pl = new LwPolyline();
                foreach (GeoPoint p in corners)
                {
                    pl.Vertices.Add(new LwPolyline.Vertex { Location = new XY(p.X, p.Y) });
                }
                pl.IsClosed = true;
                return pl;
            }
            if (s.Type == ShapeType.Polyline)
            {
                PolylineShape ps = (PolylineShape)s;
                if (ps.Points.Count < 2)
                {
                    return null;
                }
                bool closed = ps.Points.Count > 2
                    && Math.Abs(ps.Points[0].X - ps.Points[ps.Points.Count - 1].X) < 1e-9
                    && Math.Abs(ps.Points[0].Y - ps.Points[ps.Points.Count - 1].Y) < 1e-9;
                LwPolyline pl = new LwPolyline();
                int last = closed ? ps.Points.Count - 1 : ps.Points.Count;
                for (int i = 0; i < last; i++)
                {
                    pl.Vertices.Add(new LwPolyline.Vertex { Location = new XY(ps.Points[i].X, ps.Points[i].Y) });
                }
                pl.IsClosed = closed;
                return pl;
            }
            return null;
        }
    }
}
