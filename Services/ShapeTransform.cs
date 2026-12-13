using System;
using System.Collections.Generic;
using System.Drawing;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>
    /// 块引用（INSERT）展开时的坐标变换：先按 X/Y 比例缩放，再绕原点旋转，最后平移。
    /// 均匀缩放时圆与圆弧保持原类型；非均匀缩放时退化为椭圆折线；矩形旋转后改写成闭合折线。
    /// DXF 与 DWG 两条解析链路共用这一份实现，保证同一个块在两种文件里落点一致。
    /// </summary>
    public static class ShapeTransform
    {
        public static void Apply(List<GeoShape> shapes, double tx, double ty, double sx, double sy, double rotDeg)
        {
            double rad = rotDeg * Math.PI / 180;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            bool uniform = Math.Abs(Math.Abs(sx) - Math.Abs(sy)) < 1e-9;

            for (int i = 0; i < shapes.Count; i++)
            {
                GeoShape s = shapes[i];

                if (s.Type == ShapeType.Line)
                {
                    LineShape l = (LineShape)s;
                    l.Start = Map(l.Start, tx, ty, sx, sy, cos, sin);
                    l.End = Map(l.End, tx, ty, sx, sy, cos, sin);
                }
                else if (s.Type == ShapeType.Polyline)
                {
                    PolylineShape p = (PolylineShape)s;
                    for (int k = 0; k < p.Points.Count; k++)
                    {
                        p.Points[k] = Map(p.Points[k], tx, ty, sx, sy, cos, sin);
                    }
                }
                else if (s.Type == ShapeType.Rectangle)
                {
                    RectangleShape rc = (RectangleShape)s;
                    GeoPoint[] corners = rc.Corners();
                    PolylineShape p = new PolylineShape { Id = rc.Id, Layer = rc.Layer, Color = rc.Color };
                    for (int k = 0; k < corners.Length; k++)
                    {
                        p.Points.Add(Map(corners[k], tx, ty, sx, sy, cos, sin));
                    }
                    p.Points.Add(p.Points[0]);
                    shapes[i] = p;
                }
                else if (s.Type == ShapeType.Circle)
                {
                    CircleShape c = (CircleShape)s;
                    GeoPoint center = Map(c.Center, tx, ty, sx, sy, cos, sin);
                    if (uniform)
                    {
                        c.Center = center;
                        c.Radius = c.Radius * Math.Abs(sx);
                    }
                    else
                    {
                        shapes[i] = TransformedCircle(c, tx, ty, sx, sy, cos, sin);
                    }
                }
                else if (s.Type == ShapeType.Arc)
                {
                    ArcShape a = (ArcShape)s;
                    GeoPoint center = Map(a.Center, tx, ty, sx, sy, cos, sin);
                    if (uniform)
                    {
                        double sweep = a.EndAngle - a.StartAngle;
                        if (sweep <= 0)
                        {
                            sweep += 360;
                        }
                        double end = a.StartAngle + sweep;
                        double start;
                        if (sx < 0 && sy < 0)
                        {
                            start = a.StartAngle + 180;
                        }
                        else if (sx < 0)
                        {
                            start = 180 - end;
                        }
                        else if (sy < 0)
                        {
                            start = -end;
                        }
                        else
                        {
                            start = a.StartAngle;
                        }
                        a.Center = center;
                        a.Radius = a.Radius * Math.Abs(sx);
                        a.StartAngle = Norm360(start + rotDeg);
                        a.EndAngle = a.StartAngle + sweep;
                    }
                    else
                    {
                        shapes[i] = ArcPolyline(a, tx, ty, sx, sy, cos, sin);
                    }
                }
            }
        }

        public static GeoPoint Map(GeoPoint p, double tx, double ty, double sx, double sy, double cos, double sin)
        {
            double x = p.X * sx;
            double y = p.Y * sy;
            return new GeoPoint(tx + x * cos - y * sin, ty + x * sin + y * cos);
        }

        /// <summary>
        /// 逆变换：把已经展开到画布坐标的图元还原回块坐标系（副本，不改原对象）。
        /// 用于导出时重建 BLOCK 定义。调用方须保证 |sx| == |sy| 且为正，否则圆与圆弧无法还原。
        /// </summary>
        public static List<GeoShape> Reverse(List<GeoShape> shapes, double tx, double ty, double sx, double sy, double rotDeg)
        {
            double rad = -rotDeg * Math.PI / 180;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            double ax = Math.Abs(sx) < 1e-12 ? 1 : Math.Abs(sx);
            double ay = Math.Abs(sy) < 1e-12 ? 1 : Math.Abs(sy);
            double scale = ax;

            GeoPoint Inv(GeoPoint p)
            {
                double dx = p.X - tx;
                double dy = p.Y - ty;
                double u = dx * cos - dy * sin;
                double v = dx * sin + dy * cos;
                return new GeoPoint(u / ax, v / ay);
            }

            List<GeoShape> result = new List<GeoShape>();
            foreach (GeoShape s in shapes)
            {
                if (s.Type == ShapeType.Line)
                {
                    LineShape l = (LineShape)s;
                    result.Add(new LineShape
                    {
                        Id = l.Id, Layer = l.Layer, Color = l.Color,
                        Start = Inv(l.Start), End = Inv(l.End)
                    });
                }
                else if (s.Type == ShapeType.Polyline)
                {
                    PolylineShape p = (PolylineShape)s;
                    PolylineShape q = new PolylineShape { Id = p.Id, Layer = p.Layer, Color = p.Color };
                    foreach (GeoPoint pt in p.Points)
                    {
                        q.Points.Add(Inv(pt));
                    }
                    result.Add(q);
                }
                else if (s.Type == ShapeType.Rectangle)
                {
                    RectangleShape rc = (RectangleShape)s;
                    PolylineShape q = new PolylineShape { Id = rc.Id, Layer = rc.Layer, Color = rc.Color };
                    foreach (GeoPoint pt in rc.Corners())
                    {
                        q.Points.Add(Inv(pt));
                    }
                    q.Points.Add(q.Points[0]);
                    result.Add(q);
                }
                else if (s.Type == ShapeType.Circle)
                {
                    CircleShape c = (CircleShape)s;
                    result.Add(new CircleShape
                    {
                        Id = c.Id, Layer = c.Layer, Color = c.Color,
                        Center = Inv(c.Center), Radius = c.Radius / scale
                    });
                }
                else if (s.Type == ShapeType.Arc)
                {
                    ArcShape a = (ArcShape)s;
                    double sweep = a.EndAngle - a.StartAngle;
                    if (sweep <= 0)
                    {
                        sweep += 360;
                    }
                    double start = Norm360(a.StartAngle - rotDeg);
                    result.Add(new ArcShape
                    {
                        Id = a.Id, Layer = a.Layer, Color = a.Color,
                        Center = Inv(a.Center), Radius = a.Radius / scale,
                        StartAngle = start, EndAngle = start + sweep
                    });
                }
            }
            return result;
        }

        public static PolylineShape ArcPolyline(ArcShape a, double tx, double ty, double sx, double sy, double cos, double sin)
        {
            PolylineShape p = new PolylineShape { Id = a.Id, Layer = a.Layer, Color = a.Color };
            double sweep = a.EndAngle - a.StartAngle;
            if (sweep <= 0)
            {
                sweep += 360;
            }
            int steps = Math.Max(8, (int)(sweep / 4));
            for (int i = 0; i <= steps; i++)
            {
                double ang = (a.StartAngle + sweep * i / steps) * Math.PI / 180;
                GeoPoint q = new GeoPoint(a.Center.X + a.Radius * Math.Cos(ang), a.Center.Y + a.Radius * Math.Sin(ang));
                p.Points.Add(Map(q, tx, ty, sx, sy, cos, sin));
            }
            return p;
        }

        public static PolylineShape TransformedCircle(CircleShape c, double tx, double ty, double sx, double sy, double cos, double sin)
        {
            PolylineShape p = new PolylineShape { Id = c.Id, Layer = c.Layer, Color = c.Color };
            const int steps = 96;
            for (int i = 0; i <= steps; i++)
            {
                double t = 2 * Math.PI * i / steps;
                GeoPoint q = new GeoPoint(c.Center.X + c.Radius * Math.Cos(t), c.Center.Y + c.Radius * Math.Sin(t));
                p.Points.Add(Map(q, tx, ty, sx, sy, cos, sin));
            }
            return p;
        }

        public static double Norm360(double a)
        {
            a = a % 360;
            if (a < 0)
            {
                a += 360;
            }
            return a;
        }
    }
}
