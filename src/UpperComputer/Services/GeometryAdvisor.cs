using System;
using System.Collections.Generic;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    public enum SnapKind
    {
        None = 0,
        KeyPoint = 1,
        OnEdge = 2,
        SameX = 3,
        SameY = 4,
        Tangent = 5
    }

    /// <summary>几何提示结果：吸附点 + 一句话说明（用于状态栏与画布提示）。</summary>
    public class SnapResult
    {
        public bool HasPoint { get; set; }

        public GeoPoint Point { get; set; }

        public SnapKind Kind { get; set; }

        public string Notice { get; set; }

        public bool HasRadius { get; set; }

        public double Radius { get; set; }

        public SnapResult(GeoPoint p)
        {
            Point = p;
            Kind = SnapKind.None;
            Notice = string.Empty;
        }
    }

    /// <summary>
    /// 几何关系顾问：绘制过程中判断新点与已有图元的关系——
    /// 端点/圆心吸附、落到既有边上、同一坐标线（共线对齐）、圆与圆相切。
    /// 只做判断与建议，不修改图元；是否采纳由画布决定。
    /// </summary>
    public static class GeometryAdvisor
    {
        /// <param name="toDisplay">Puts points into the frame the canvas scale reads for the notices; null quotes them as given.</param>
        public static SnapResult Probe(GeoPoint cursor, IList<GeoShape> shapes, double tolMm, Func<GeoPoint, GeoPoint> toDisplay = null)
        {
            SnapResult r = new SnapResult(cursor);
            if (shapes == null || shapes.Count == 0 || tolMm <= 0)
            {
                return r;
            }

            // 1. 关键点吸附（端点、圆心、矩形角点）
            double bestD = tolMm;
            GeoPoint bestKey = null;
            string bestKeyLabel = null;
            foreach (GeoShape s in shapes)
            {
                foreach (GeoPoint kp in KeyPoints(s))
                {
                    double d = Dist(cursor, kp);
                    if (d <= bestD)
                    {
                        bestD = d;
                        bestKey = kp;
                        bestKeyLabel = LabelOf(s);
                    }
                }
            }
            if (bestKey != null)
            {
                r.Point = bestKey;
                r.HasPoint = true;
                r.Kind = SnapKind.KeyPoint;
                r.Notice = string.Format("吸附到{0}的端点/圆心", bestKeyLabel);
                return r;
            }

            // 2. 落在既有图元的边上
            double bestEdge = tolMm;
            GeoPoint bestEdgePoint = null;
            string bestEdgeLabel = null;
            foreach (GeoShape s in shapes)
            {
                GeoPoint q = ClosestOnShape(s, cursor);
                if (q == null)
                {
                    continue;
                }
                double d = Dist(cursor, q);
                if (d < bestEdge)
                {
                    bestEdge = d;
                    bestEdgePoint = q;
                    bestEdgeLabel = LabelOf(s);
                }
            }
            if (bestEdgePoint != null)
            {
                r.Point = bestEdgePoint;
                r.HasPoint = true;
                r.Kind = SnapKind.OnEdge;
                r.Notice = string.Format("落在{0}的边上", bestEdgeLabel);
                return r;
            }

            // 3. 同一坐标线（共线对齐）
            double xHit = double.NaN, yHit = double.NaN;
            string xLabel = null, yLabel = null;
            double dxBest = tolMm, dyBest = tolMm;
            foreach (GeoShape s in shapes)
            {
                double[] xs, ys;
                ExtremeLines(s, out xs, out ys);
                for (int i = 0; i < xs.Length; i++)
                {
                    double d = Math.Abs(cursor.X - xs[i]);
                    if (d < dxBest)
                    {
                        dxBest = d;
                        xHit = xs[i];
                        xLabel = LabelOf(s);
                    }
                }
                for (int i = 0; i < ys.Length; i++)
                {
                    double d = Math.Abs(cursor.Y - ys[i]);
                    if (d < dyBest)
                    {
                        dyBest = d;
                        yHit = ys[i];
                        yLabel = LabelOf(s);
                    }
                }
            }
            double Xof(double x, double y)
            {
                return toDisplay != null ? toDisplay(new GeoPoint(x, y)).X : x;
            }

            double Yof(double x, double y)
            {
                return toDisplay != null ? toDisplay(new GeoPoint(x, y)).Y : y;
            }

            if (!double.IsNaN(xHit) && !double.IsNaN(yHit))
            {
                r.Point = new GeoPoint(xHit, yHit);
                r.HasPoint = true;
                r.Kind = SnapKind.SameX;
                r.Notice = string.Format("与{0}同一条 X={1:F2} 线，与{2}同一条 Y={3:F2} 线", xLabel, Xof(xHit, yHit), yLabel, Yof(xHit, yHit));
                return r;
            }
            if (!double.IsNaN(xHit))
            {
                r.Point = new GeoPoint(xHit, cursor.Y);
                r.HasPoint = true;
                r.Kind = SnapKind.SameX;
                r.Notice = string.Format("与{0}在同一竖直线上（X={1:F2}）", xLabel, Xof(xHit, cursor.Y));
                return r;
            }
            if (!double.IsNaN(yHit))
            {
                r.Point = new GeoPoint(cursor.X, yHit);
                r.HasPoint = true;
                r.Kind = SnapKind.SameY;
                r.Notice = string.Format("与{0}在同一水平线上（Y={1:F2}）", yLabel, Yof(cursor.X, yHit));
                return r;
            }
            return r;
        }

        /// <summary>
        /// 判断正在拖出的圆与已有圆/弧是否相切。相切时给出精确半径，
        /// 让用户松开鼠标即得到严格相切（误差小于 tol）。
        /// </summary>
        public static bool TryTangent(GeoPoint center, double radius, IList<GeoShape> shapes, double tol,
            out double snappedRadius, out string notice)
        {
            snappedRadius = radius;
            notice = null;
            if (shapes == null || radius <= 0)
            {
                return false;
            }
            double bestDiff = tol;
            for (int i = 0; i < shapes.Count; i++)
            {
                double r2;
                GeoPoint c2;
                if (!TryGetCircle(shapes[i], out c2, out r2))
                {
                    continue;
                }
                double d = Dist(center, c2);
                double[] cand = new double[] { d - r2, d + r2, r2 - d };
                for (int k = 0; k < cand.Length; k++)
                {
                    if (cand[k] <= 1e-6)
                    {
                        continue;
                    }
                    double diff = Math.Abs(cand[k] - radius);
                    if (diff < bestDiff)
                    {
                        bestDiff = diff;
                        snappedRadius = cand[k];
                        string kind = k == 0 ? "外切" : "内切";
                        notice = string.Format("与{0}相切（{1}，R={2:F2}）", LabelOf(shapes[i]), kind, cand[k]);
                    }
                }
            }
            return notice != null;
        }

        public static string LabelOf(GeoShape s)
        {
            string name;
            switch (s.Type)
            {
                case ShapeType.Line: name = "直线"; break;
                case ShapeType.Circle: name = "圆"; break;
                case ShapeType.Arc: name = "圆弧"; break;
                case ShapeType.Rectangle: name = "矩形"; break;
                default: name = "折线"; break;
            }
            return string.IsNullOrEmpty(s.Id) ? name : name + " " + s.Id;
        }

        // ---------------- 几何内核 ----------------

        public static double Dist(GeoPoint a, GeoPoint b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        public static IEnumerable<GeoPoint> KeyPoints(GeoShape s)
        {
            switch (s.Type)
            {
                case ShapeType.Line:
                {
                    LineShape l = (LineShape)s;
                    yield return l.Start;
                    yield return l.End;
                    break;
                }
                case ShapeType.Circle:
                {
                    yield return ((CircleShape)s).Center;
                    break;
                }
                case ShapeType.Arc:
                {
                    ArcShape a = (ArcShape)s;
                    yield return a.Center;
                    yield return PointOnArc(a, a.StartAngle);
                    yield return PointOnArc(a, a.EndAngle);
                    break;
                }
                case ShapeType.Rectangle:
                {
                    foreach (GeoPoint p in ((RectangleShape)s).Corners())
                    {
                        yield return p;
                    }
                    break;
                }
                default:
                {
                    PolylineShape pl = (PolylineShape)s;
                    for (int i = 0; i < pl.Points.Count; i++)
                    {
                        yield return pl.Points[i];
                    }
                    break;
                }
            }
        }

        public static GeoPoint PointOnArc(ArcShape a, double degRadBase)
        {
            double t = degRadBase * Math.PI / 180;
            return new GeoPoint(a.Center.X + a.Radius * Math.Cos(t), a.Center.Y + a.Radius * Math.Sin(t));
        }

        /// <summary>取图元所有特征坐标线：竖直边/端点的 X 集合、水平边/端点的 Y 集合。</summary>
        private static void ExtremeLines(GeoShape s, out double[] xs, out double[] ys)
        {
            switch (s.Type)
            {
                case ShapeType.Line:
                {
                    LineShape l = (LineShape)s;
                    xs = new double[] { l.Start.X, l.End.X };
                    ys = new double[] { l.Start.Y, l.End.Y };
                    break;
                }
                case ShapeType.Circle:
                {
                    CircleShape c = (CircleShape)s;
                    xs = new double[] { c.Center.X - c.Radius, c.Center.X + c.Radius, c.Center.X };
                    ys = new double[] { c.Center.Y - c.Radius, c.Center.Y + c.Radius, c.Center.Y };
                    break;
                }
                case ShapeType.Arc:
                {
                    ArcShape a = (ArcShape)s;
                    xs = new double[] { a.Center.X - a.Radius, a.Center.X + a.Radius, a.Center.X };
                    ys = new double[] { a.Center.Y - a.Radius, a.Center.Y + a.Radius, a.Center.Y };
                    break;
                }
                case ShapeType.Rectangle:
                {
                    RectangleShape rc = (RectangleShape)s;
                    xs = new double[] { rc.Left, rc.Right };
                    ys = new double[] { rc.Bottom, rc.Top };
                    break;
                }
                default:
                {
                    PolylineShape pl = (PolylineShape)s;
                    List<double> lx = new List<double>();
                    List<double> ly = new List<double>();
                    foreach (GeoPoint p in pl.Points)
                    {
                        lx.Add(p.X);
                        ly.Add(p.Y);
                    }
                    xs = lx.ToArray();
                    ys = ly.ToArray();
                    break;
                }
            }
        }

        public static GeoPoint ClosestOnShape(GeoShape s, GeoPoint p)
        {
            switch (s.Type)
            {
                case ShapeType.Line:
                {
                    LineShape l = (LineShape)s;
                    return ClosestOnSegment(p, l.Start, l.End);
                }
                case ShapeType.Circle:
                {
                    CircleShape c = (CircleShape)s;
                    double d = Dist(c.Center, p);
                    if (d < 1e-9)
                    {
                        return c.Center;
                    }
                    double k = c.Radius / d;
                    return new GeoPoint(c.Center.X + (p.X - c.Center.X) * k, c.Center.Y + (p.Y - c.Center.Y) * k);
                }
                case ShapeType.Arc:
                {
                    ArcShape a = (ArcShape)s;
                    double ang = Math.Atan2(p.Y - a.Center.Y, p.X - a.Center.X) * 180 / Math.PI;
                    double rel = Norm360(ang - a.StartAngle);
                    double sweep = SweepOf(a);
                    if (rel <= sweep)
                    {
                        double k = a.Radius / Math.Max(Dist(a.Center, p), 1e-9);
                        return new GeoPoint(a.Center.X + (p.X - a.Center.X) * k, a.Center.Y + (p.Y - a.Center.Y) * k);
                    }
                    GeoPoint p1 = PointOnArc(a, a.StartAngle);
                    GeoPoint p2 = PointOnArc(a, a.EndAngle);
                    return Dist(p, p1) <= Dist(p, p2) ? p1 : p2;
                }
                case ShapeType.Rectangle:
                {
                    RectangleShape rc = (RectangleShape)s;
                    GeoPoint[] c = rc.Corners();
                    GeoPoint best = null;
                    double bestD = double.MaxValue;
                    for (int i = 0; i < c.Length; i++)
                    {
                        GeoPoint q = ClosestOnSegment(p, c[i], c[(i + 1) % c.Length]);
                        double d = Dist(p, q);
                        if (d < bestD)
                        {
                            bestD = d;
                            best = q;
                        }
                    }
                    return best;
                }
                default:
                {
                    PolylineShape pl = (PolylineShape)s;
                    if (pl.Points.Count == 1)
                    {
                        return pl.Points[0];
                    }
                    GeoPoint best = null;
                    double bestD = double.MaxValue;
                    for (int i = 0; i + 1 < pl.Points.Count; i++)
                    {
                        GeoPoint q = ClosestOnSegment(p, pl.Points[i], pl.Points[i + 1]);
                        double d = Dist(p, q);
                        if (d < bestD)
                        {
                            bestD = d;
                            best = q;
                        }
                    }
                    return best;
                }
            }
        }

        public static double DistanceToShape(GeoShape s, GeoPoint p)
        {
            GeoPoint q = ClosestOnShape(s, p);
            return q == null ? double.MaxValue : Dist(p, q);
        }

        public static GeoPoint ClosestOnSegment(GeoPoint p, GeoPoint a, GeoPoint b)
        {
            double vx = b.X - a.X;
            double vy = b.Y - a.Y;
            double len2 = vx * vx + vy * vy;
            if (len2 < 1e-12)
            {
                return a;
            }
            double t = ((p.X - a.X) * vx + (p.Y - a.Y) * vy) / len2;
            t = Math.Max(0, Math.Min(1, t));
            return new GeoPoint(a.X + t * vx, a.Y + t * vy);
        }

        public static double SweepOf(ArcShape a)
        {
            double sweep = a.EndAngle - a.StartAngle;
            if (sweep <= 0)
            {
                sweep += 360;
            }
            return sweep;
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

        public static bool TryGetCircle(GeoShape s, out GeoPoint center, out double radius)
        {
            if (s.Type == ShapeType.Circle)
            {
                CircleShape c = (CircleShape)s;
                center = c.Center;
                radius = c.Radius;
                return true;
            }
            if (s.Type == ShapeType.Arc)
            {
                ArcShape a = (ArcShape)s;
                center = a.Center;
                radius = a.Radius;
                return true;
            }
            center = null;
            radius = 0;
            return false;
        }

        private static readonly double[] CardinalAngles = { 0.0, 90.0, 180.0, 270.0 };

        /// <summary>Tight axis-aligned bounding box in machine coordinates.</summary>
        public static void GetBounds(GeoShape shape, out double left, out double bottom, out double right, out double top)
        {
            switch (shape.Type)
            {
                case ShapeType.Line:
                {
                    LineShape l = (LineShape)shape;
                    left = Math.Min(l.Start.X, l.End.X);
                    right = Math.Max(l.Start.X, l.End.X);
                    bottom = Math.Min(l.Start.Y, l.End.Y);
                    top = Math.Max(l.Start.Y, l.End.Y);
                    return;
                }
                case ShapeType.Circle:
                {
                    CircleShape c = (CircleShape)shape;
                    left = c.Center.X - c.Radius;
                    right = c.Center.X + c.Radius;
                    bottom = c.Center.Y - c.Radius;
                    top = c.Center.Y + c.Radius;
                    return;
                }
                case ShapeType.Arc:
                {
                    ArcShape a = (ArcShape)shape;
                    double sweep = SweepOf(a);
                    GeoPoint p1 = PointOnArc(a, a.StartAngle);
                    GeoPoint p2 = PointOnArc(a, a.StartAngle + sweep);
                    left = Math.Min(p1.X, p2.X);
                    right = Math.Max(p1.X, p2.X);
                    bottom = Math.Min(p1.Y, p2.Y);
                    top = Math.Max(p1.Y, p2.Y);
                    for (int i = 0; i < CardinalAngles.Length; i++)
                    {
                        double rel = Norm360(CardinalAngles[i] - a.StartAngle);
                        if (rel <= sweep + 1e-9)
                        {
                            GeoPoint cp = PointOnArc(a, CardinalAngles[i]);
                            left = Math.Min(left, cp.X);
                            right = Math.Max(right, cp.X);
                            bottom = Math.Min(bottom, cp.Y);
                            top = Math.Max(top, cp.Y);
                        }
                    }
                    return;
                }
                case ShapeType.Rectangle:
                {
                    RectangleShape rc = (RectangleShape)shape;
                    left = rc.Left;
                    right = rc.Right;
                    bottom = rc.Bottom;
                    top = rc.Top;
                    return;
                }
                default:
                {
                    PolylineShape pl = (PolylineShape)shape;
                    if (pl.Points.Count == 0)
                    {
                        left = right = bottom = top = 0;
                        return;
                    }
                    left = double.MaxValue;
                    right = double.MinValue;
                    bottom = double.MaxValue;
                    top = double.MinValue;
                    foreach (GeoPoint p in pl.Points)
                    {
                        left = Math.Min(left, p.X);
                        right = Math.Max(right, p.X);
                        bottom = Math.Min(bottom, p.Y);
                        top = Math.Max(top, p.Y);
                    }
                    return;
                }
            }
        }
    }
}
