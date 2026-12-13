using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>
    /// 把图元表转成 PMAC 运动程序文本（&amp;1 坐标系下 ABS + LINEAR 逐点走）。
    /// 圆弧与整圆按弦高容差离散为短直线段，避免依赖 CIRCLE 指令的 I/J 语义，
    /// 便于在任意轴配置下直接下载运行。进给速度按 mm/min 换算为每段 TM（毫秒）。
    /// </summary>
    public static class NcProgramWriter
    {
        public static string Build(IEnumerable<GeoShape> shapes, double toleranceMm, double feedMmPerMin)
        {
            if (toleranceMm <= 0)
            {
                toleranceMm = 0.02;
            }
            if (feedMmPerMin <= 0)
            {
                feedMmPerMin = 600;
            }

            List<GeoPoint> path = new List<GeoPoint>();
            foreach (GeoShape s in shapes)
            {
                AppendPath(path, s, toleranceMm);
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("; 由上位机自动生成，请核对行程与软限位后再下载");
            sb.AppendLine("&1");
            sb.AppendLine("CLOSE");
            sb.AppendLine("OPEN PROG 10 CLEAR");
            sb.AppendLine("ABS");
            sb.AppendLine("LINEAR");
            sb.AppendLine("TA 100");
            sb.AppendLine("TS 0");
            GeoPoint prev = path.Count > 0 ? path[0] : new GeoPoint(0, 0);
            sb.AppendLine(FormatMove(prev, 0));
            for (int i = 1; i < path.Count; i++)
            {
                double len = Math.Sqrt(Math.Pow(path[i].X - prev.X, 2) + Math.Pow(path[i].Y - prev.Y, 2));
                double tm = Math.Max(2.0, len / feedMmPerMin * 60000.0);
                sb.AppendLine(FormatMove(path[i], tm));
                prev = path[i];
            }
            sb.AppendLine("CLOSE");
            return sb.ToString();
        }

        private static string FormatMove(GeoPoint p, double tm)
        {
            StringBuilder sb = new StringBuilder();
            if (tm > 0)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "TM {0:F0}{1}", tm, Environment.NewLine);
            }
            sb.AppendFormat(CultureInfo.InvariantCulture, "X{0:F3} Y{1:F3}", p.X, p.Y);
            return sb.ToString();
        }

        private static void AppendPath(List<GeoPoint> path, GeoShape s, double tol)
        {
            switch (s.Type)
            {
                case ShapeType.Line:
                {
                    LineShape l = (LineShape)s;
                    path.Add(l.Start);
                    path.Add(l.End);
                    break;
                }
                case ShapeType.Circle:
                {
                    CircleShape c = (CircleShape)s;
                    int n = ArcSegments(c.Radius, 360, tol);
                    for (int i = 0; i <= n; i++)
                    {
                        double t = 2 * Math.PI * i / n;
                        path.Add(new GeoPoint(c.Center.X + c.Radius * Math.Cos(t),
                                              c.Center.Y + c.Radius * Math.Sin(t)));
                    }
                    break;
                }
                case ShapeType.Arc:
                {
                    ArcShape a = (ArcShape)s;
                    double sweep = a.EndAngle - a.StartAngle;
                    if (sweep <= 0)
                    {
                        sweep += 360;
                    }
                    int n = ArcSegments(a.Radius, sweep, tol);
                    for (int i = 0; i <= n; i++)
                    {
                        double t = (a.StartAngle + sweep * i / n) * Math.PI / 180;
                        path.Add(new GeoPoint(a.Center.X + a.Radius * Math.Cos(t),
                                              a.Center.Y + a.Radius * Math.Sin(t)));
                    }
                    break;
                }
                case ShapeType.Polyline:
                {
                    PolylineShape p = (PolylineShape)s;
                    path.AddRange(p.Points);
                    break;
                }
                case ShapeType.Rectangle:
                {
                    RectangleShape r = (RectangleShape)s;
                    GeoPoint[] c = r.Corners();
                    // 逆时针一圈并闭合，保证刀具沿外形走完整轮廓
                    path.AddRange(c);
                    path.Add(c[0]);
                    break;
                }
            }
        }

        /// <summary>由弦高容差反算分段数：n = ceil(sweep / (2·acos(1 − tol/R)))。</summary>
        private static int ArcSegments(double radius, double sweepDeg, double tol)
        {
            if (radius <= tol)
            {
                return 8;
            }
            double dTheta = 2 * Math.Acos(1 - tol / radius);
            if (dTheta < 1e-6)
            {
                return 720;
            }
            int n = (int)Math.Ceiling(sweepDeg * Math.PI / 180 / dTheta);
            return Math.Max(6, Math.Min(n, 720));
        }

        /// <summary>路径长度统计，用于界面显示与报告数据。</summary>
        public static double PathLength(IEnumerable<GeoShape> shapes, double tol)
        {
            List<GeoPoint> path = new List<GeoPoint>();
            foreach (GeoShape s in shapes)
            {
                AppendPath(path, s, tol);
            }
            double total = 0;
            for (int i = 1; i < path.Count; i++)
            {
                total += Math.Sqrt(Math.Pow(path[i].X - path[i - 1].X, 2) + Math.Pow(path[i].Y - path[i - 1].Y, 2));
            }
            return total;
        }
    }
}
