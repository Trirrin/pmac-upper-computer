using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests;
using UpperComputer.Ui;

namespace UpperComputer
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length > 0)
            {
                string cmd = args[0].ToLowerInvariant();
                if (cmd == "--selftest")
                {
                    Environment.ExitCode = RunSelfTest(args.Length > 1 ? args[1] : null);
                    return;
                }
                if (cmd == "--parse" && args.Length >= 3)
                {
                    Environment.ExitCode = RunParse(args[1], args[2]);
                    return;
                }
                if (cmd == "--nc" && args.Length >= 3)
                {
                    Environment.ExitCode = RunNc(args[1], args[2]);
                    return;
                }
                if (cmd == "--dxf" && args.Length >= 3)
                {
                    Environment.ExitCode = RunDxf(args[1], args[2]);
                    return;
                }
                if (cmd == "--dwg" && args.Length >= 3)
                {
                    Environment.ExitCode = RunDwgOut(args[1], args[2]);
                    return;
                }
                if (cmd == "--shot" && args.Length >= 3)
                {
                    // 可选参数：--shot <文件> <输出.png> [中心X 中心Y 比例]
                    double cx = 0, cy = 0, scale = 0;
                    bool located = args.Length >= 6
                        && double.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out cx)
                        && double.TryParse(args[4], NumberStyles.Float, CultureInfo.InvariantCulture, out cy)
                        && double.TryParse(args[5], NumberStyles.Float, CultureInfo.InvariantCulture, out scale);
                    Environment.ExitCode = RunShot(args[1], args[2], located, cx, cy, scale);
                    return;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            MainForm form = new MainForm();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--open")
                {
                    string openPath = args[i + 1];
                    // 等窗体完成布局与 DPI 缩放后再载入，保证 FitToView 用的是最终画布尺寸
                    form.Shown += delegate
                    {
                        form.BeginInvoke(new Action(delegate { form.LoadFile(openPath); }));
                    };
                }
            }
            Application.Run(form);
        }

        /// <summary>无人值守截图：启动界面、载入图形、把客户区渲染成 PNG 后自动退出（用于验收留证）。</summary>
        private static int RunShot(string openPath, string outPath, bool located, double cx, double cy, double scale)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            MainForm form = new MainForm();
            Timer timer = new Timer();
            timer.Interval = 1500;
            timer.Tick += delegate
            {
                timer.Stop();
                try
                {
                    if (!string.IsNullOrEmpty(openPath))
                    {
                        form.LoadFile(openPath);
                    }
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(400);
                    Application.DoEvents();
                    if (located && scale > 0)
                    {
                        form.Canvas.SetView(cx, cy, scale);
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(200);
                        Application.DoEvents();
                    }
                    int dpi = form.DeviceDpi <= 0 ? 96 : form.DeviceDpi;
                    int w = Math.Max(form.ClientSize.Width * dpi / 96, 400);
                    int h = Math.Max(form.ClientSize.Height * dpi / 96, 300);
                    using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(w, h))
                    {
                        form.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, w, h));
                        bmp.Save(outPath, System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                catch (Exception ex)
                {
                    File.WriteAllText(outPath + ".err", ex.ToString(), Encoding.UTF8);
                }
                finally
                {
                    form.Close();
                }
            };
            timer.Start();
            Application.Run(form);
            return File.Exists(outPath) ? 0 : 2;
        }

        private static int RunSelfTest(string outPath)        {
            List<SelfTestResult> results = SelfTest.Run(
                new MockPmacService(), new DxfParser(), new CoordinateMapper(new MapConfig()));
            string text = SelfTest.Format(results);
            if (!string.IsNullOrEmpty(outPath))
            {
                File.WriteAllText(outPath, text, Encoding.UTF8);
            }
            return SelfTest.AllPass(results) ? 0 : 1;
        }

        private static int RunParse(string dxfPath, string outPath)
        {
            try
            {
                List<GeoShape> shapes;
                int blocks = 0;
                int skipped = 0;
                string tag = "DXF";
                string skipDetail = null;
                string sbInsert = null;
                if (string.Equals(Path.GetExtension(dxfPath), ".dwg", StringComparison.OrdinalIgnoreCase))
                {
                    DwgParser dwg = new DwgParser();
                    shapes = dwg.ParseFile(dxfPath);
                    blocks = dwg.BlockCount;
                    skipped = dwg.SkippedCount;
                    tag = "DWG " + (dwg.Version ?? "?");
                    skipDetail = dwg.SkippedSummary;
                    sbInsert = string.Format("块引用 {0} 处（其中阵列 {1} 处）", dwg.InsertCount, dwg.ArrayInsertCount);
                }
                else
                {
                    DxfParser dxf = new DxfParser();
                    shapes = dxf.ParseFile(dxfPath);
                    blocks = dxf.BlockCount;
                    skipped = dxf.SkippedCount;
                }
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("文件：" + dxfPath);
                sb.AppendLine("格式：" + tag);
                sb.AppendLine("图元总数：" + shapes.Count);
                sb.AppendLine(string.Format("块定义 {0} 个，未识别实体 {1} 个", blocks, skipped));
                if (!string.IsNullOrEmpty(sbInsert))
                {
                    sb.AppendLine(sbInsert);
                }
                if (!string.IsNullOrEmpty(skipDetail))
                {
                    sb.AppendLine("未识别明细：" + skipDetail);
                }
                int line = 0, circle = 0, arc = 0, poly = 0, rect = 0;
                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                foreach (GeoShape s in shapes)
                {
                    if (s.Type == ShapeType.Line) line++;
                    else if (s.Type == ShapeType.Circle) circle++;
                    else if (s.Type == ShapeType.Arc) arc++;
                    else if (s.Type == ShapeType.Rectangle) rect++;
                    else poly++;
                    sb.AppendLine(string.Format("  {0,-9} 图层 {1,-4} {2}", s.Type, s.Layer, Describe(s)));
                    double l, b, r, t;
                    BoundsOf(s, out l, out b, out r, out t);
                    minX = Math.Min(minX, l); minY = Math.Min(minY, b);
                    maxX = Math.Max(maxX, r); maxY = Math.Max(maxY, t);
                }
                sb.AppendLine(string.Format("统计：直线 {0}、圆 {1}、圆弧 {2}、折线 {3}、矩形 {4}", line, circle, arc, poly, rect));
                if (shapes.Count > 0)
                {
                    sb.AppendLine(string.Format("包围盒：X {0:F2}~{1:F2}　Y {2:F2}~{3:F2}", minX, maxX, minY, maxY));
                }
                sb.AppendLine(string.Format("路径长度：{0:F2} mm", NcProgramWriter.PathLength(shapes, 0.02)));
                File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(outPath, "解析失败：" + ex.Message, Encoding.UTF8);
                return 2;
            }
        }

        private static int RunNc(string dxfPath, string outPath)        {
            try
            {
                List<GeoShape> shapes = CadFileParser.Parse(dxfPath);
                string code = NcProgramWriter.Build(shapes, 0.02, 600);
                File.WriteAllText(outPath, code, Encoding.ASCII);
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(outPath, "导出失败：" + ex.Message, Encoding.UTF8);
                return 2;
            }
        }

        /// <summary>CAD 适配的出口：把 DXF 或 .ucg 工程另存为毫米制 DXF，供 CAD 打开继续编辑。</summary>
        private static int RunDxf(string inPath, string outPath)
        {
            try
            {
                List<GeoShape> shapes = CadFileParser.Parse(inPath);
                DxfWriter.Save(outPath, shapes);
                double l, b, r, t;
                bool any = DxfWriter.Bounds(shapes, out l, out b, out r, out t);
                string text = string.Format("已导出 {0} 个图元", shapes.Count);
                if (any)
                {
                    text += string.Format("，包围盒 X {0:F2}~{1:F2}　Y {2:F2}~{3:F2}", l, r, b, t);
                }
                File.WriteAllText(outPath + ".txt", text, Encoding.UTF8);
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(outPath + ".err", ex.ToString(), Encoding.UTF8);
                return 2;
            }
        }

        /// <summary>把任意支持的图纸/工程另存为 DWG（AutoCAD 2018 格式，毫米制）。</summary>
        private static int RunDwgOut(string inPath, string outPath)
        {
            try
            {
                List<GeoShape> shapes = CadFileParser.Parse(inPath);
                DwgWriterEx.Save(outPath, shapes);
                double l, b, r, t;
                bool any = DxfWriter.Bounds(shapes, out l, out b, out r, out t);
                string text = string.Format("已导出 {0} 个图元，DWG {1} KB，还原块实例 {2} 处",
                    shapes.Count, Math.Max(1, new FileInfo(outPath).Length / 1024),
                    DwgWriterEx.CountRestorableBlocks(shapes));
                if (any)
                {
                    text += string.Format("，包围盒 X {0:F2}~{1:F2}　Y {2:F2}~{3:F2}", l, r, b, t);
                }
                File.WriteAllText(outPath + ".txt", text, Encoding.UTF8);
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(outPath + ".err", ex.ToString(), Encoding.UTF8);
                return 2;
            }
        }

        private static string Describe(GeoShape s)
        {
            switch (s.Type)
            {
                case ShapeType.Line:
                {
                    LineShape l = (LineShape)s;
                    return string.Format("({0:F1},{1:F1})→({2:F1},{3:F1})", l.Start.X, l.Start.Y, l.End.X, l.End.Y);
                }
                case ShapeType.Circle:
                {
                    CircleShape c = (CircleShape)s;
                    return string.Format("中心({0:F1},{1:F1}) R{2:F2}", c.Center.X, c.Center.Y, c.Radius);
                }
                case ShapeType.Arc:
                {
                    ArcShape a = (ArcShape)s;
                    return string.Format("中心({0:F1},{1:F1}) R{2:F2} {3:F1}°→{4:F1}°",
                        a.Center.X, a.Center.Y, a.Radius, a.StartAngle, a.EndAngle);
                }
                case ShapeType.Rectangle:
                {
                    RectangleShape r = (RectangleShape)s;
                    return string.Format("({0:F1},{1:F1})-({2:F1},{3:F1}) {4:F1}×{5:F1}",
                        r.Left, r.Bottom, r.Right, r.Top, r.Width, r.Height);
                }
                default:
                {
                    PolylineShape p = (PolylineShape)s;
                    return string.Format("{0} 个顶点", p.Points.Count);
                }
            }
        }

        private static void BoundsOf(GeoShape s, out double l, out double b, out double r, out double t)
        {
            if (s.Type == ShapeType.Line)
            {
                LineShape ln = (LineShape)s;
                l = Math.Min(ln.Start.X, ln.End.X); r = Math.Max(ln.Start.X, ln.End.X);
                b = Math.Min(ln.Start.Y, ln.End.Y); t = Math.Max(ln.Start.Y, ln.End.Y);
            }
            else if (s.Type == ShapeType.Circle || s.Type == ShapeType.Arc)
            {
                GeoPoint c = s.Type == ShapeType.Circle ? ((CircleShape)s).Center : ((ArcShape)s).Center;
                double rad = s.Type == ShapeType.Circle ? ((CircleShape)s).Radius : ((ArcShape)s).Radius;
                l = c.X - rad; r = c.X + rad; b = c.Y - rad; t = c.Y + rad;
            }
            else if (s.Type == ShapeType.Rectangle)
            {
                RectangleShape rc = (RectangleShape)s;
                l = rc.Left; r = rc.Right; b = rc.Bottom; t = rc.Top;
            }
            else
            {
                PolylineShape p = (PolylineShape)s;
                l = double.MaxValue; r = double.MinValue; b = double.MaxValue; t = double.MinValue;
                foreach (GeoPoint q in p.Points)
                {
                    l = Math.Min(l, q.X); r = Math.Max(r, q.X);
                    b = Math.Min(b, q.Y); t = Math.Max(t, q.Y);
                }
            }
        }
    }
}

