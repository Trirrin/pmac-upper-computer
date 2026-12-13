using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ACadSharp.Entities;
using CSMath;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Ui;

namespace UpperComputer.Tests
{
    public class SelfTestResult
    {
        public string Name { get; set; }
        public bool Pass { get; set; }
        public string Detail { get; set; }
    }

    /// <summary>
    /// 轻量自检：不依赖单元测试框架，覆盖 通信 / 解析 / 坐标映射 / 状态读取 /
    /// DXF 实体识别 / 工程文件往返 / PMAC 程序导出 七条链路。
    /// 主窗体“帮助 → 自检”或工具栏“自检”按钮调用。
    /// </summary>
    public static class SelfTest
    {
        public static List<SelfTestResult> Run(IPmacService service, ICadParser parser, IMapper mapper)
        {
            var results = new List<SelfTestResult>();

            bool connected = service.Connect();
            results.Add(Make("通信连接", connected, connected ? "已建立连接" : "连接失败"));

            List<GeoShape> mockShapes = parser.ParseFile(MakeSampleDxf());
            results.Add(Make("图形解析", mockShapes.Count >= 5, string.Format("解析出 {0} 个图元", mockShapes.Count)));

            GeoPoint pixel = new GeoPoint(123.4, 56.7);
            GeoPoint machine = mapper.PixelToMachine(pixel);
            GeoPoint back = mapper.MachineToPixel(machine);
            double err = Math.Abs(pixel.X - back.X) + Math.Abs(pixel.Y - back.Y);
            results.Add(Make("坐标映射往返", err < 1e-6, string.Format("往返误差 {0:E2}", err)));

            MachineStatus status = service.GetStatus();
            results.Add(Make("状态读取", status != null, status == null
                ? "未取得状态"
                : string.Format("X={0}, Y={1}, 回零={2}", status.PosX, status.PosY, status.IsHomed)));

            results.Add(TestDxfEntities());
            results.Add(TestMechanicalLayers());
            results.Add(TestShapeFile());
            results.Add(TestNcExport());
            results.Add(TestInteractiveDraw());
            results.Add(TestThreePointArc());
            results.Add(TestFitToViewCentered());
            results.Add(TestRectangleDraw());
            results.Add(TestTangentSnap());
            results.Add(TestCollinearNotice());
            results.Add(TestEndpointSnapWithGridEnabled());
            results.Add(TestEndpointSnapFreshClickAndPolylineClose());
            results.Add(TestPreviewRendering());
            results.Add(TestCoordinateInput());
            results.Add(TestInputPanelBuild());
            results.Add(TestCompactNumberInput());
            results.Add(TestAxisAndReadout());
            results.Add(TestTickStep());
            results.Add(TestPanBy());
            results.Add(TestBlockInsert());
            results.Add(TestSplineEllipse());
            results.Add(TestDxfRoundTrip());
            results.Add(TestDwgRoundTrip());
            results.Add(TestBlockDxfRestore());
            results.Add(TestBlockDwgRestore());
            results.Add(TestDocumentLoadClearsUndoAndViewKeepsClean());
            results.Add(TestInputShortcutsDoNotHijackCanvas());
            results.Add(TestBlockUnitScaleAndBasePoint());
            results.Add(TestBlockTransformMirroredArcAndRotatedEllipse());
            results.Add(TestEnclosingTangentLabel());
            results.Add(TestArcInputNormalizationAndSplitLayout());
            results.Add(TestArcExactBoundsAndHandlesAndYFlipFalse());
            results.Add(TestUserBlockCountExcludesAnonymousBlocks());

            return results;
        }

        /// <summary>底部输入条：五类图元都能由数值构造，非法参数必须被拒绝并给出原因。</summary>
        private static SelfTestResult TestInputPanelBuild()
        {
            try
            {
                GeoShape s;
                string err;
                int pass = 0;

                if (CoordinateInputPanel.TryBuild(0, new double[] { 0, 0, 50, 0 }, out s, out err) && s.Type == ShapeType.Line) pass++;
                if (CoordinateInputPanel.TryBuild(1, new double[] { 0, 0, 60, 40 }, out s, out err)
                    && s.Type == ShapeType.Rectangle && Math.Abs(((RectangleShape)s).Width - 60) < 1e-9) pass++;
                if (CoordinateInputPanel.TryBuild(2, new double[] { 0, 0, 20 }, out s, out err) && s.Type == ShapeType.Circle) pass++;
                if (CoordinateInputPanel.TryBuild(3, new double[] { 0, 0, 20, 0, 90 }, out s, out err)
                    && s.Type == ShapeType.Arc && Math.Abs(((ArcShape)s).EndAngle - 90) < 1e-9) pass++;
                if (CoordinateInputPanel.TryBuild(4, new double[] { 0, 0, 60, 0, 60, 40, 0, 40 }, out s, out err)
                    && s.Type == ShapeType.Polyline && ((PolylineShape)s).Points.Count == 4) pass++;

                string badReason;
                bool reject = !CoordinateInputPanel.TryBuild(2, new double[] { 0, 0, -5 }, out s, out badReason);

                bool ok = pass == 5 && reject;
                return Make("坐标输入条", ok,
                    string.Format("五类构造 {0}/5 通过；负半径被拒绝并提示“{1}”", pass, badReason));
            }
            catch (Exception ex)
            {
                return Make("坐标输入条", false, ex.Message);
            }
        }

        /// <summary>纯数字输入：点号连写与空格/逗号分隔都要能解析，数量不符要报错。</summary>
        private static SelfTestResult TestCompactNumberInput()
        {
            try
            {
                double[] v;
                string err;
                bool a = CoordinateInputPanel.TryParseNumbers("12.53.12.45", 0, out v, out err)
                         && v.Length == 4 && Math.Abs(v[0] - 12) < 1e-9 && Math.Abs(v[3] - 45) < 1e-9;
                bool b = CoordinateInputPanel.TryParseNumbers("12.5 34.2, 50 0", 0, out v, out err)
                         && v.Length == 4 && Math.Abs(v[0] - 12.5) < 1e-9 && Math.Abs(v[1] - 34.2) < 1e-9;
                bool c = CoordinateInputPanel.TryParseNumbers("0 0 60 0 60 40", 4, out v, out err) && v.Length == 6;
                bool d = !CoordinateInputPanel.TryParseNumbers("1 2 3", 0, out v, out err);
                bool ok = a && b && c && d;
                return Make("纯数字输入", ok, string.Format("点号连写 {0}、空格逗号 {1}、折线 6 值 {2}、数量不符拒绝 {3}",
                    a ? "通过" : "失败", b ? "通过" : "失败", c ? "通过" : "失败", d ? "通过" : "失败"));
            }
            catch (Exception ex)
            {
                return Make("纯数字输入", false, ex.Message);
            }
        }

        /// <summary>坐标输入：五种图元由数值构造后经统一入口入图，Id 前缀与数量须正确。</summary>
        private static SelfTestResult TestCoordinateInput()
        {
            try
            {
                using (TestCanvas c = new TestCanvas())
                {
                    c.Width = 400;
                    c.Height = 300;
                    c.Mapper = new CoordinateMapper(new MapConfig());

                    LineShape l = new LineShape();
                    l.Start = new GeoPoint(0, 0);
                    l.End = new GeoPoint(50, 0);
                    c.AddShapeCommand(l);

                    RectangleShape r = new RectangleShape();
                    r.Corner1 = new GeoPoint(0, 10);
                    r.Corner2 = new GeoPoint(60, 40);
                    c.AddShapeCommand(r);

                    CircleShape ci = new CircleShape();
                    ci.Center = new GeoPoint(30, 70);
                    ci.Radius = 8;
                    c.AddShapeCommand(ci);

                    ArcShape a = new ArcShape();
                    a.Center = new GeoPoint(80, 70);
                    a.Radius = 10;
                    a.StartAngle = 0;
                    a.EndAngle = 90;
                    c.AddShapeCommand(a);

                    PolylineShape p = new PolylineShape();
                    p.Points.Add(new GeoPoint(0, 100));
                    p.Points.Add(new GeoPoint(40, 120));
                    p.Points.Add(new GeoPoint(80, 100));
                    c.AddShapeCommand(p);

                    bool ids = l.Id != null && l.Id.StartsWith("L") &&
                               r.Id.StartsWith("R") && ci.Id.StartsWith("C") &&
                               a.Id.StartsWith("A") && p.Id.StartsWith("P");
                    bool ok = c.Shapes.Count == 5 && ids && Math.Abs(r.Width - 60) < 1e-9;
                    return Make("坐标输入图元", ok,
                        string.Format("5 类图元入图，Id {0}/{1}/{2}/{3}/{4}，矩形 {5:F1}×{6:F1}",
                            l.Id, r.Id, ci.Id, a.Id, p.Id, r.Width, r.Height));
                }
            }
            catch (Exception ex)
            {
                return Make("坐标输入图元", false, ex.Message);
            }
        }

        /// <summary>预览渲染：折线/圆弧/矩形在多步未完成状态下必须真的画出蓝色虚线预览。</summary>
        private static SelfTestResult TestPreviewRendering()
        {
            try
            {
                int poly = CountPreviewPixels(ToolMode.Polyline);
                int arc = CountPreviewPixels(ToolMode.Arc);
                int rect = CountPreviewPixels(ToolMode.Rectangle);
                bool ok = poly > 50 && arc > 50 && rect > 50;
                return Make("绘制预览渲染", ok,
                    string.Format("折线 {0} px、圆弧 {1} px、矩形 {2} px 的预览像素", poly, arc, rect));
            }
            catch (Exception ex)
            {
                return Make("绘制预览渲染", false, ex.Message);
            }
        }

        /// <summary>坐标轴与光标读数：轴线穿过原点整行可测，鼠标移动后出现深色读数文字。</summary>
        private static SelfTestResult TestAxisAndReadout()
        {
            try
            {
                using (TestCanvas c = new TestCanvas())
                {
                    c.Width = 400;
                    c.Height = 300;
                    CoordinateMapper mapper = new CoordinateMapper(new MapConfig());
                    mapper.Config.OriginX = 200;
                    mapper.Config.OriginY = 150;
                    c.Mapper = mapper;
                    c.ShowAxes = true;
                    c.ShowMouseReadout = true;

                    int axis = 0;
                    using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(400, 300))
                    {
                        c.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, 400, 300));
                        for (int x = 0; x < 400; x++)
                        {
                            System.Drawing.Color p = bmp.GetPixel(x, 150);
                            if (Math.Abs(p.R - 110) < 40 && Math.Abs(p.G - 110) < 40 && Math.Abs(p.B - 110) < 40)
                            {
                                axis++;
                            }
                        }
                    }

                    c.PressMove(300, 220);
                    int text = 0;
                    using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(400, 300))
                    {
                        c.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, 400, 300));
                        for (int y = 228; y < 272; y++)
                        {
                            for (int x = 150; x < 400; x++)
                            {
                                System.Drawing.Color p = bmp.GetPixel(x, y);
                                if (p.R < 90 && p.G < 90 && p.B < 90)
                                {
                                    text++;
                                }
                            }
                        }
                    }

                    bool ok = axis > 300 && text > 30;
                    return Make("坐标轴与光标读数", ok,
                        string.Format("X 轴灰线 {0} px、读数深色像素 {1} px", axis, text));
                }
            }
            catch (Exception ex)
            {
                return Make("坐标轴与光标读数", false, ex.Message);
            }
        }

        /// <summary>轴刻度自适应：比例越大步长越小，且步长×比例落在 20~120 px 之间。</summary>
        private static SelfTestResult TestTickStep()
        {
            try
            {
                double coarse = CanvasPanel.TickStepFor(0.5, 58);
                double mid = CanvasPanel.TickStepFor(2, 58);
                double fine = CanvasPanel.TickStepFor(10, 58);
                double micro = CanvasPanel.TickStepFor(50, 58);

                bool monotonic = coarse > mid && mid > fine && fine > micro;
                bool spacing = InRange(coarse, 0.5) && InRange(mid, 2) && InRange(fine, 10) && InRange(micro, 50);
                bool ok = monotonic && spacing;
                return Make("轴刻度自适应", ok, string.Format(
                    "0.5→{0:0.###}mm、2→{1:0.###}mm、10→{2:0.###}mm、50→{3:0.###}mm（步长×比例均在 20~120px）",
                    coarse, mid, fine, micro));
            }
            catch (Exception ex)
            {
                return Make("轴刻度自适应", false, ex.Message);
            }
        }

        private static bool InRange(double step, double scale)
        {
            double px = step * scale;
            return px >= 20 && px <= 120;
        }

        /// <summary>视图平移：PanBy 只改原点不动比例，左键拖动与 WASD 共用这一条路径。</summary>
        private static SelfTestResult TestPanBy()
        {
            try
            {
                using (TestCanvas c = new TestCanvas())
                {
                    c.Width = 400;
                    c.Height = 300;
                    c.Mapper = new CoordinateMapper(new MapConfig());
                    c.Mapper.Config.OriginX = 100;
                    c.Mapper.Config.OriginY = 250;
                    c.Mapper.Config.Scale = 4;

                    double scale0 = c.Mapper.Config.Scale;
                    c.PanBy(48, -24);
                    c.PanBy(48, -24);

                    bool origin = Math.Abs(c.Mapper.Config.OriginX - 196) < 1e-9
                                  && Math.Abs(c.Mapper.Config.OriginY - 202) < 1e-9;
                    bool scaleKept = Math.Abs(c.Mapper.Config.Scale - scale0) < 1e-9;

                    // 平移后同一机床坐标的像素位置应整体位移 (96, -48)
                    GeoPoint p = c.Mapper.MachineToPixel(new GeoPoint(10, 10));
                    bool mapping = Math.Abs(p.X - (100 + 40 + 96)) < 1e-9
                                   && Math.Abs(p.Y - (250 - 40 - 48)) < 1e-9;

                    bool ok = origin && scaleKept && mapping;
                    return Make("视图平移", ok, string.Format(
                        "两次 PanBy 后原点 ({0:0.#},{1:0.#})，比例保持 {2:0.##}，机床点像素随之偏移",
                        c.Mapper.Config.OriginX, c.Mapper.Config.OriginY, c.Mapper.Config.Scale));
                }
            }
            catch (Exception ex)
            {
                return Make("视图平移", false, ex.Message);
            }
        }

        private static int CountPreviewPixels(ToolMode mode)
        {
            using (TestCanvas c = new TestCanvas())
            {
                c.Width = 400;
                c.Height = 300;
                c.Mapper = new CoordinateMapper(new MapConfig());
                c.Tool = mode;
                c.PressLeft(120, 120);
                if (mode == ToolMode.Arc)
                {
                    c.PressLeft(260, 120);
                }
                c.PressMove(210, 210);
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(400, 300))
                {
                    c.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, 400, 300));
                    int count = 0;
                    for (int y = 0; y < 300; y += 2)
                    {
                        for (int x = 0; x < 400; x += 2)
                        {
                            System.Drawing.Color p = bmp.GetPixel(x, y);
                            if (p.B > 150 && p.R < 130 && p.G > 90 && p.G < 210)
                            {
                                count++;
                            }
                        }
                    }
                    return count;
                }
            }
        }

        /// <summary>矩形工具：两个对角点拖出，尺寸应等于两点差。</summary>
        private static SelfTestResult TestRectangleDraw()
        {
            try
            {
                using (TestCanvas c = new TestCanvas())
                {
                    c.Width = 400;
                    c.Height = 300;
                    c.Mapper = new CoordinateMapper(new MapConfig());
                    c.Tool = ToolMode.Rectangle;
                    c.PressLeft(100, 100);
                    c.ReleaseLeft(300, 250);
                    RectangleShape r = c.Shapes.Count > 0 ? c.Shapes[0] as RectangleShape : null;
                    if (r == null)
                    {
                        return Make("矩形绘制", false, "未生成矩形");
                    }
                    bool ok = Math.Abs(r.Width - 20.0) < 0.01 && Math.Abs(r.Height - 15.0) < 0.01;
                    return Make("矩形绘制", ok,
                        string.Format("生成 1 个矩形，{0:F2} × {1:F2} mm，四角 ({2:F1},{3:F1})",
                            r.Width, r.Height, r.Left, r.Bottom));
                }
            }
            catch (Exception ex)
            {
                return Make("矩形绘制", false, ex.Message);
            }
        }

        /// <summary>相切检测：光标差 0.2 mm 时吸附到精确相切半径。</summary>
        private static SelfTestResult TestTangentSnap()
        {
            try
            {
                List<GeoShape> shapes = new List<GeoShape>();
                CircleShape c1 = new CircleShape();
                c1.Id = "C1";
                c1.Layer = "0";
                c1.Center = new GeoPoint(30, 0);
                c1.Radius = 15;
                shapes.Add(c1);

                double snapped;
                string notice;
                bool hit = GeometryAdvisor.TryTangent(new GeoPoint(0, 0), 14.8, shapes, 0.5, out snapped, out notice);
                bool ok = hit && Math.Abs(snapped - 15.0) < 1e-6;
                return Make("圆相切吸附", ok,
                    string.Format("圆心距 30、已有 R15，拖到 R14.80 → 吸附 R{0:F2}；{1}", snapped, notice));
            }
            catch (Exception ex)
            {
                return Make("圆相切吸附", false, ex.Message);
            }
        }

        /// <summary>共线提示：光标落在既有边的延长线上时给出同 X / 同 Y 提示。</summary>
        private static SelfTestResult TestCollinearNotice()
        {
            try
            {
                List<GeoShape> shapes = new List<GeoShape>();
                LineShape h = MakeLine(0, 50, 100, 50);
                shapes.Add(h);
                SnapResult s = GeometryAdvisor.Probe(new GeoPoint(120, 52), shapes, 3.0);
                bool okY = s.HasPoint && Math.Abs(s.Point.Y - 50) < 1e-6;

                List<GeoShape> shapes2 = new List<GeoShape>();
                shapes2.Add(MakeLine(100, 0, 100, 100));
                SnapResult s2 = GeometryAdvisor.Probe(new GeoPoint(102, 120), shapes2, 3.0);
                bool okX = s2.HasPoint && Math.Abs(s2.Point.X - 100) < 1e-6;

                return Make("共线提示", okY && okX,
                    string.Format("水平延长线吸附 Y={0:F2}，竖直延长线吸附 X={1:F2}",
                        s.HasPoint ? s.Point.Y : double.NaN, s2.HasPoint ? s2.Point.X : double.NaN));
            }
            catch (Exception ex)
            {
                return Make("共线提示", false, ex.Message);
            }
        }

        private static SelfTestResult TestEndpointSnapWithGridEnabled()
        {
            const string name = "Endpoint snap with grid enabled";
            try
            {
                bool nonIntSnapOk;
                bool markerCenteredOk;
                bool noticeOk;
                double markerDx = double.NaN, markerDy = double.NaN;
                GeoPoint capturedStart = null;
                using (TestCanvas c = new TestCanvas())
                {
                    c.Width = 400;
                    c.Height = 300;
                    c.SnapToGrid = true;
                    c.GridStepMm = 1.0;

                    PolylineShape nearby = new PolylineShape { Id = "P20", Layer = "0" };
                    nearby.Points.Add(new GeoPoint(2696.0807, 2366.9026));
                    nearby.Points.Add(new GeoPoint(2705.0807, 2366.9026));

                    GeoPoint corner = new GeoPoint(2705.1091, 2366.9026);
                    PolylineShape target = new PolylineShape { Id = "P21", Layer = "0" };
                    target.Points.Add(new GeoPoint(2696.1091, 2366.9026));
                    target.Points.Add(corner);
                    target.Points.Add(new GeoPoint(2705.1091, 2347.4026));

                    c.SetShapes(new GeoShape[] { nearby, target });
                    c.SetView(corner.X, corner.Y, 84.5);
                    c.Tool = ToolMode.Line;

                    GeoPoint cornerPx = c.Mapper.MachineToPixel(corner);
                    int hx = (int)Math.Round(cornerPx.X);
                    int hy = (int)Math.Round(cornerPx.Y);
                    c.PressMove(hx, hy);
                    noticeOk = c.Notice.Contains("端点");

                    double sumX = 0, sumY = 0;
                    int redCount = 0;
                    using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(400, 300))
                    {
                        c.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, 400, 300));
                        for (int y = 0; y < 300; y++)
                        {
                            for (int x = 0; x < 400; x++)
                            {
                                System.Drawing.Color p = bmp.GetPixel(x, y);
                                if (p.R > 200 && p.G < 120 && p.B < 80)
                                {
                                    sumX += x;
                                    sumY += y;
                                    redCount++;
                                }
                            }
                        }
                    }
                    if (redCount > 0)
                    {
                        markerDx = (sumX / redCount) - cornerPx.X;
                        markerDy = (sumY / redCount) - cornerPx.Y;
                    }
                    markerCenteredOk = redCount >= 16 && Math.Abs(markerDx) <= 1.0 && Math.Abs(markerDy) <= 1.0;

                    c.PressLeft(hx, hy);
                    c.PressMove(hx + 80, hy + 40);
                    c.ReleaseLeft(hx + 80, hy + 40);
                    LineShape drawn = c.Shapes.OfType<LineShape>().LastOrDefault();
                    capturedStart = drawn == null ? null : drawn.Start;
                    nonIntSnapOk = capturedStart != null
                        && Math.Abs(capturedStart.X - corner.X) < 1e-4
                        && Math.Abs(capturedStart.Y - corner.Y) < 1e-4;
                }

                bool drawnCornerOk;
                using (TestCanvas c = new TestCanvas())
                {
                    c.Width = 500;
                    c.Height = 400;
                    c.Mapper = new CoordinateMapper(new MapConfig { OriginX = 50, OriginY = 350, Scale = 10, YFlip = true });
                    c.SnapToGrid = true;
                    c.GridStepMm = 1.0;
                    c.Tool = ToolMode.Rectangle;

                    GeoPoint c1Px = c.Mapper.MachineToPixel(new GeoPoint(10, 10));
                    GeoPoint c2Px = c.Mapper.MachineToPixel(new GeoPoint(30, 25));
                    c.PressLeft((int)Math.Round(c1Px.X), (int)Math.Round(c1Px.Y));
                    c.ReleaseLeft((int)Math.Round(c2Px.X), (int)Math.Round(c2Px.Y));

                    c.Tool = ToolMode.Line;
                    int nearX = (int)Math.Round(c2Px.X);
                    int nearY = (int)Math.Round(c2Px.Y) - 6;
                    c.PressMove(nearX, nearY);
                    c.PressLeft(nearX, nearY);
                    c.PressMove(nearX + 60, nearY);
                    c.ReleaseLeft(nearX + 60, nearY);

                    LineShape drawn = c.Shapes.OfType<LineShape>().LastOrDefault();
                    drawnCornerOk = drawn != null
                        && Math.Abs(drawn.Start.X - 30.0) < 1e-4
                        && Math.Abs(drawn.Start.Y - 25.0) < 1e-4;
                }

                bool ok = nonIntSnapOk && markerCenteredOk && noticeOk && drawnCornerOk;
                return Make(name, ok, string.Format(
                    "nonInt={0} ({1}), markerCenter={2} (dx={3:F2}, dy={4:F2}), notice={5}, drawnCorner={6}",
                    nonIntSnapOk,
                    capturedStart == null ? "null" : string.Format("{0:F4},{1:F4}", capturedStart.X, capturedStart.Y),
                    markerCenteredOk, markerDx, markerDy, noticeOk, drawnCornerOk));
            }
            catch (Exception ex)
            {
                return Make(name, false, ex.Message);
            }
        }

        private static SelfTestResult TestEndpointSnapFreshClickAndPolylineClose()
        {
            const string name = "Fresh-click snap and polyline close";
            try
            {
                bool freshClickOk;
                using (TestCanvas c = new TestCanvas())
                {
                    c.Width = 400;
                    c.Height = 300;
                    c.SnapToGrid = true;
                    c.GridStepMm = 1.0;
                    GeoPoint tip = new GeoPoint(12.35, 18.65);
                    c.SetShapes(new GeoShape[] { MakeLine(0, 0, tip.X, tip.Y) });
                    c.SetView(tip.X, tip.Y, 25.0);
                    c.Tool = ToolMode.Line;

                    GeoPoint tipPx = c.Mapper.MachineToPixel(tip);
                    int tx = (int)Math.Round(tipPx.X);
                    int ty = (int)Math.Round(tipPx.Y);
                    c.PressLeft(tx, ty);
                    c.ReleaseLeft(tx + 50, ty);

                    LineShape drawn = c.Shapes.OfType<LineShape>().LastOrDefault();
                    freshClickOk = drawn != null
                        && Math.Abs(drawn.Start.X - tip.X) < 1e-4
                        && Math.Abs(drawn.Start.Y - tip.Y) < 1e-4;
                }

                bool polyCloseOk;
                bool finishClearOk;
                using (TestCanvas c = new TestCanvas())
                {
                    c.Width = 400;
                    c.Height = 300;
                    c.SnapToGrid = false;
                    c.SetView(15, 15, 25.0);
                    c.Tool = ToolMode.Polyline;

                    GeoPoint p0Px = c.Mapper.MachineToPixel(new GeoPoint(10.3, 10.4));
                    GeoPoint p1Px = c.Mapper.MachineToPixel(new GeoPoint(20.3, 10.4));
                    GeoPoint p2Px = c.Mapper.MachineToPixel(new GeoPoint(20.3, 18.4));
                    c.PressLeft((int)Math.Round(p0Px.X), (int)Math.Round(p0Px.Y));
                    c.PressLeft((int)Math.Round(p1Px.X), (int)Math.Round(p1Px.Y));
                    c.PressLeft((int)Math.Round(p2Px.X), (int)Math.Round(p2Px.Y));

                    int closeX = (int)Math.Round(p0Px.X) + 4;
                    int closeY = (int)Math.Round(p0Px.Y) - 3;
                    c.PressMove(closeX, closeY);
                    c.PressLeft(closeX, closeY);
                    c.PressRight(closeX, closeY);
                    finishClearOk = string.IsNullOrEmpty(c.Notice);

                    PolylineShape pl = c.Shapes.OfType<PolylineShape>().LastOrDefault();
                    polyCloseOk = pl != null && pl.Points.Count == 4
                        && Math.Abs(pl.Points[3].X - pl.Points[0].X) < 1e-4
                        && Math.Abs(pl.Points[3].Y - pl.Points[0].Y) < 1e-4;
                }

                bool ok = freshClickOk && polyCloseOk && finishClearOk;
                return Make(name, ok, string.Format("freshClick={0}, polyClose={1}, finishClear={2}",
                    freshClickOk, polyCloseOk, finishClearOk));
            }
            catch (Exception ex)
            {
                return Make(name, false, ex.Message);
            }
        }

        private static LineShape MakeLine(double x1, double y1, double x2, double y2)
        {
            LineShape l = new LineShape();
            l.Start = new GeoPoint(x1, y1);
            l.End = new GeoPoint(x2, y2);
            l.Layer = "0";
            return l;
        }

        /// <summary>适应窗口后，图形包围盒中心应落在画布中心（容差 2px），且图形不超出画布。</summary>
        private static SelfTestResult TestFitToViewCentered()
        {
            try
            {
                using (TestCanvas c = new TestCanvas())
                {
                    c.Width = 800;
                    c.Height = 500;
                    c.Mapper = new CoordinateMapper(new MapConfig());
                    List<GeoShape> list = new List<GeoShape>();
                    list.Add(MakeLine(0, 0, 160, 0));
                    list.Add(MakeLine(0, 0, 0, 130));
                    list.Add(MakeLine(160, 0, 160, 130));
                    list.Add(MakeLine(0, 130, 160, 130));
                    c.SetShapes(list);
                    c.FitToView();

                    GeoPoint mid = c.Mapper.MachineToPixel(new GeoPoint(80, 65));
                    GeoPoint p00 = c.Mapper.MachineToPixel(new GeoPoint(0, 130));
                    double dx = Math.Abs(mid.X - 400);
                    double dy = Math.Abs(mid.Y - 250);
                    bool inside = p00.X >= 0 && p00.Y >= 0 && p00.X <= 800 && p00.Y <= 500;
                    bool ok = dx <= 2 && dy <= 2 && inside;
                    return Make("适应窗口居中", ok,
                        string.Format("中心偏差 dx={0:F2} dy={1:F2}px，比例 {2:F3} px/mm", dx, dy, c.Mapper.Config.Scale));
                }
            }
            catch (Exception ex)
            {
                return Make("适应窗口居中", false, ex.Message);
            }
        }

        /// <summary>模拟鼠标事件，验证直线、圆、折线三种交互绘制链路。</summary>
        private static SelfTestResult TestInteractiveDraw()
        {
            try
            {
                using (TestCanvas c = new TestCanvas())
                {
                    c.Width = 400;
                    c.Height = 300;
                    c.Mapper = new CoordinateMapper(new MapConfig());
                    c.Tool = ToolMode.Line;
                    c.PressLeft(10, 10);
                    c.ReleaseLeft(110, 10);

                    c.Tool = ToolMode.Circle;
                    c.PressLeft(200, 150);
                    c.ReleaseLeft(250, 150);

                    c.Tool = ToolMode.Polyline;
                    c.PressLeft(20, 200);
                    c.PressLeft(60, 200);
                    c.PressLeft(60, 240);
                    c.PressRight(60, 240);

                    int lines = 0, circles = 0, polys = 0;
                    foreach (GeoShape s in c.Shapes)
                    {
                        if (s.Type == ShapeType.Line) lines++;
                        else if (s.Type == ShapeType.Circle) circles++;
                        else if (s.Type == ShapeType.Polyline) polys++;
                    }
                    bool ok = lines == 1 && circles == 1 && polys == 1;
                    return Make("交互绘制", ok,
                        string.Format("直线 {0}、圆 {1}、折线 {2}，共 {3} 个图元", lines, circles, polys, c.Shapes.Count));
                }
            }
            catch (Exception ex)
            {
                return Make("交互绘制", false, ex.Message);
            }
        }

        /// <summary>三点定弧：验证圆心、半径与包含角计算。</summary>
        private static SelfTestResult TestThreePointArc()
        {
            try
            {
                using (TestCanvas c = new TestCanvas())
                {
                    c.Width = 400;
                    c.Height = 300;
                    c.Mapper = new CoordinateMapper(new MapConfig());
                    c.Tool = ToolMode.Arc;
                    c.PressLeft(10, 10);
                    c.PressLeft(110, 10);
                    c.PressLeft(60, 60);
                    ArcShape arc = c.Shapes.Count > 0 ? c.Shapes[0] as ArcShape : null;
                    if (arc == null)
                    {
                        return Make("三点定弧", false, "未生成圆弧");
                    }
                    double sweep = arc.EndAngle - arc.StartAngle;
                    bool ok = Math.Abs(arc.Radius - 5.0) < 0.2 && Math.Abs(sweep - 180) < 1.0;
                    return Make("三点定弧", ok,
                        string.Format("R={0:F2}，包含角 {1:F1}°，圆心({2:F2},{3:F2})",
                            arc.Radius, sweep, arc.Center.X, arc.Center.Y));
                }
            }
            catch (Exception ex)
            {
                return Make("三点定弧", false, ex.Message);
            }
        }

        private static SelfTestResult TestMechanicalLayers()
        {
            const string name = "Mechanical drawing layers";
            try
            {
                var doc = new ACadSharp.CadDocument();
                var thin = new ACadSharp.Tables.Layer("\u7ec6\u5b9e\u7ebf");
                var thick = new ACadSharp.Tables.Layer("\u7c97\u5b9e\u7ebf");
                var axis = new ACadSharp.Tables.Layer("\u4e2d\u5fc3\u7ebf");
                doc.Entities.Add(new Line { Layer = thin });
                doc.Entities.Add(new DimensionAligned { Layer = thin });
                var parser = new DwgParser();
                bool standalone = parser.ParseDocument(doc).Single().Layer == thin.Name;
                doc.Entities.Add(new Line { Layer = thick });
                doc.Entities.Add(new Line { Layer = axis });
                doc.Entities.Add(new Line());
                // Two identical profiles, only the first has a thin annotation leader.
                foreach (int x in new[] { 0, 20 })
                {
                    var left = new XYZ(x, 4, 0);
                    var tip = new XYZ(x + 2, 0.5, 0);
                    doc.Entities.Add(new Line(left, tip) { Layer = thick });
                    doc.Entities.Add(new Line(tip, new XYZ(x + 6, 7.5, 0)) { Layer = thick });
                    doc.Entities.Add(new Line(left, new XYZ(x + 4, 4, 0)) { Layer = thick });
                }
                var leader = new LwPolyline { Layer = thin };
                leader.Vertices.Add(new LwPolyline.Vertex(6, 7.5));
                leader.Vertices.Add(new LwPolyline.Vertex(16, 7.5));
                doc.Entities.Add(leader);
                var shapes = parser.ParseDocument(doc);
                bool ok = standalone && shapes.Count == 5
                    && shapes.OfType<LineShape>().Count(s => s.Start.X >= 20) == 3
                    && shapes.Any(s => s.Layer == "0") && parser.SkippedCount == 7;
                return Make(name, ok, "Retained shapes: " + shapes.Count);
            }
            catch (Exception ex)
            {
                return Make(name, false, ex.Message);
            }
        }

        private static SelfTestResult TestDxfEntities()
        {
            try
            {
                DxfParser p = new DxfParser();
                List<GeoShape> shapes = p.ParseFile(MakeSampleDxf());
                int lines = shapes.Count(s => s.Type == ShapeType.Line);
                int circles = shapes.Count(s => s.Type == ShapeType.Circle);
                int arcs = shapes.Count(s => s.Type == ShapeType.Arc);
                int polys = shapes.Count(s => s.Type == ShapeType.Polyline);
                CircleShape c = shapes.OfType<CircleShape>().FirstOrDefault(x => Math.Abs(x.Radius - 20) < 0.01);
                ArcShape a90 = shapes.OfType<ArcShape>().FirstOrDefault(x =>
                    Math.Abs((x.EndAngle - x.StartAngle) - 90) < 0.5
                    && Math.Abs(x.Center.X - 60) < 0.01
                    && Math.Abs(x.Center.Y - 40) < 0.01);
                bool ok = lines >= 1 && circles >= 1 && arcs >= 1 && polys >= 1 && c != null && a90 != null;
                return Make("DXF 实体识别", ok,
                    string.Format("直线 {0}、圆 {1}、圆弧 {2}、折线 {3}；圆半径 {4:F2}，90° 弧 {5}",
                        lines, circles, arcs, polys, c == null ? -1 : c.Radius, a90 == null ? "缺失" : "存在"));
            }
            catch (Exception ex)
            {
                return Make("DXF 实体识别", false, ex.Message);
            }
        }

        private static SelfTestResult TestShapeFile()
        {
            string path = Path.Combine(Path.GetTempPath(), "uc_selftest.ucg");
            try
            {
                List<GeoShape> shapes = new DxfParser().ParseFile(MakeSampleDxf());
                ShapeFile.Save(path, shapes);
                List<GeoShape> back = ShapeFile.Load(path);
                bool ok = back.Count == shapes.Count && back.Count > 0;
                return Make("工程文件往返", ok, string.Format("写入 {0} 个，读回 {1} 个", shapes.Count, back.Count));
            }
            catch (Exception ex)
            {
                return Make("工程文件往返", false, ex.Message);
            }
            finally
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        private static SelfTestResult TestNcExport()
        {
            try
            {
                List<GeoShape> shapes = new DxfParser().ParseFile(MakeSampleDxf());
                string code = NcProgramWriter.Build(shapes, 0.02, 600);
                double len = NcProgramWriter.PathLength(shapes, 0.02);
                bool ok = code.Contains("LINEAR") && code.Contains("X") && code.Split('\n').Length > 5;
                return Make("PMAC 程序导出", ok, string.Format("程序 {0} 行，路径长 {1:F2} mm",
                    code.Split('\n').Length, len));
            }
            catch (Exception ex)
            {
                return Make("PMAC 程序导出", false, ex.Message);
            }
        }

        // ---------------- CAD 适配：块引用 / 样条 / 椭圆 / DXF 往返 ----------------

        private static SelfTestResult TestBlockInsert()
        {
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "uc_block.dxf");
                File.WriteAllText(path, MakeBlockDxf(), Encoding.ASCII);

                DxfParser p = new DxfParser();
                List<GeoShape> shapes = p.ParseFile(path);
                CircleShape rotated = null;
                bool layerColor = false;
                foreach (GeoShape s in shapes)
                {
                    if (s.Type == ShapeType.Circle && Math.Abs(((CircleShape)s).Center.X - 180) < 0.01)
                    {
                        rotated = (CircleShape)s;
                    }
                    if (s.Type == ShapeType.Line && s.Color.R > 150 && s.Color.G < 100)
                    {
                        layerColor = true;
                    }
                }
                bool ok = shapes.Count == 5 && p.BlockCount == 1 && rotated != null
                    && Math.Abs(rotated.Radius - 16) < 0.01 && Math.Abs(rotated.Center.Y - 90) < 0.01 && layerColor;
                return Make("CAD 块引用展开", ok, string.Format(
                    "{0} 图元 / 块定义 {1} 个，旋转缩放后 R{2:F2}@({3:F1},{4:F1})，ByLayer 色{5}",
                    shapes.Count, p.BlockCount,
                    rotated == null ? 0 : rotated.Radius,
                    rotated == null ? 0 : rotated.Center.X,
                    rotated == null ? 0 : rotated.Center.Y,
                    layerColor ? "已取层色" : "丢失"));
            }
            catch (Exception ex)
            {
                return Make("CAD 块引用展开", false, ex.Message);
            }
        }

        private static SelfTestResult TestSplineEllipse()
        {
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "uc_spline.dxf");
                File.WriteAllText(path, string.Join("\r\n", new string[]
                {
                    "0", "SECTION", "2", "HEADER", "9", "$INSUNITS", "70", "4", "0", "ENDSEC",
                    "0", "SECTION", "2", "ENTITIES",
                    "0", "SPLINE", "8", "S", "70", "0", "71", "3",
                    "40", "0.0", "40", "0.0", "40", "0.0", "40", "0.0",
                    "40", "1.0", "40", "1.0", "40", "1.0", "40", "1.0",
                    "10", "0.0", "20", "0.0", "10", "30.0", "20", "60.0",
                    "10", "70.0", "20", "-10.0", "10", "100.0", "20", "30.0",
                    "0", "ELLIPSE", "8", "E", "10", "0.0", "20", "-120.0",
                    "11", "50.0", "21", "0.0", "40", "0.5", "41", "0.0", "42", "6.283185307179586",
                    "0", "ENDSEC", "0", "EOF"
                }), Encoding.ASCII);

                List<GeoShape> shapes = new DxfParser().ParseFile(path);
                PolylineShape spline = null;
                PolylineShape ellipse = null;
                foreach (GeoShape s in shapes)
                {
                    if (s.Type != ShapeType.Polyline)
                    {
                        continue;
                    }
                    if (s.Layer == "S")
                    {
                        spline = (PolylineShape)s;
                    }
                    else if (s.Layer == "E")
                    {
                        ellipse = (PolylineShape)s;
                    }
                }
                bool endsOk = false;
                if (spline != null && spline.Points.Count >= 32)
                {
                    GeoPoint a = spline.Points[0];
                    GeoPoint b = spline.Points[spline.Points.Count - 1];
                    endsOk = Math.Abs(a.X) < 0.01 && Math.Abs(a.Y) < 0.01
                        && Math.Abs(b.X - 100) < 0.01 && Math.Abs(b.Y - 30) < 0.01;
                }
                double l = 0, bo = 0, r = 0, t = 0;
                bool boxOk = false;
                if (ellipse != null)
                {
                    DxfWriter.Bounds(new List<GeoShape> { ellipse }, out l, out bo, out r, out t);
                    boxOk = Math.Abs(l + 50) < 0.05 && Math.Abs(r - 50) < 0.05
                        && Math.Abs(bo + 145) < 0.05 && Math.Abs(t + 95) < 0.05;
                }
                bool ok = endsOk && boxOk;
                return Make("样条与椭圆采样", ok, string.Format("样条 {0} 点、端点{1}；椭圆 {2:F1}×{3:F1} 半轴 50/25",
                    spline == null ? 0 : spline.Points.Count, endsOk ? "贴合" : "不贴合",
                    boxOk ? (r - l) / 2 : 0, boxOk ? (t - bo) / 2 : 0));
            }
            catch (Exception ex)
            {
                return Make("样条与椭圆采样", false, ex.Message);
            }
        }

        private static SelfTestResult TestDxfRoundTrip()
        {
            try
            {
                List<GeoShape> src = new List<GeoShape>();
                src.Add(new LineShape { Id = "L1", Layer = "0", Start = new GeoPoint(0, 0), End = new GeoPoint(100, 50) });
                src.Add(new CircleShape { Id = "C2", Layer = "0", Center = new GeoPoint(30, 30), Radius = 12 });
                ArcShape arc = new ArcShape { Id = "A3", Layer = "0", Center = new GeoPoint(60, 20), Radius = 15, StartAngle = 30, EndAngle = 200 };
                src.Add(arc);
                src.Add(new RectangleShape { Id = "R4", Layer = "0", Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(160, 100) });
                PolylineShape pl = new PolylineShape { Id = "P5", Layer = "0" };
                pl.Points.Add(new GeoPoint(0, 120));
                pl.Points.Add(new GeoPoint(40, 150));
                pl.Points.Add(new GeoPoint(90, 110));
                src.Add(pl);

                string path = Path.Combine(Path.GetTempPath(), "uc_roundtrip.dxf");
                DxfWriter.Save(path, src);
                List<GeoShape> back = new DxfParser().ParseFile(path);

                double l1, b1, r1, t1, l2, b2, r2, t2;
                DxfWriter.Bounds(src, out l1, out b1, out r1, out t1);
                DxfWriter.Bounds(back, out l2, out b2, out r2, out t2);
                double err = Math.Max(Math.Max(Math.Abs(l1 - l2), Math.Abs(r1 - r2)),
                    Math.Max(Math.Abs(b1 - b2), Math.Abs(t1 - t2)));
                bool ok = back.Count == src.Count && err < 0.01;
                return Make("DXF 导出往返", ok, string.Format("{0}→{1} 图元，包围盒误差 {2:F3} mm，文件 {3} 行",
                    src.Count, back.Count, err, File.ReadAllLines(path).Length));
            }
            catch (Exception ex)
            {
                return Make("DXF 导出往返", false, ex.Message);
            }
        }

        private static SelfTestResult TestDwgRoundTrip()
        {
            try
            {
                List<GeoShape> src = new List<GeoShape>();
                src.Add(new LineShape { Id = "L1", Layer = "0", Start = new GeoPoint(0, 0), End = new GeoPoint(100, 50) });
                src.Add(new CircleShape { Id = "C2", Layer = "0", Center = new GeoPoint(30, 30), Radius = 12 });
                src.Add(new ArcShape
                {
                    Id = "A3", Layer = "0", Center = new GeoPoint(60, 20), Radius = 15,
                    StartAngle = 30, EndAngle = 200
                });
                src.Add(new RectangleShape { Id = "R4", Layer = "0", Corner1 = new GeoPoint(0, 0), Corner2 = new GeoPoint(160, 100) });
                PolylineShape pl = new PolylineShape { Id = "P5", Layer = "0" };
                pl.Points.Add(new GeoPoint(0, 120));
                pl.Points.Add(new GeoPoint(40, 150));
                pl.Points.Add(new GeoPoint(90, 110));
                src.Add(pl);

                string path = Path.Combine(Path.GetTempPath(), "uc_roundtrip.dwg");
                DwgWriterEx.Save(path, src);

                byte[] head = new byte[6];
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                {
                    fs.Read(head, 0, 6);
                }
                string magic = Encoding.ASCII.GetString(head);

                DwgParser parser = new DwgParser();
                List<GeoShape> back = parser.ParseFile(path);

                double l1, b1, r1, t1, l2, b2, r2, t2;
                DxfWriter.Bounds(src, out l1, out b1, out r1, out t1);
                DxfWriter.Bounds(back, out l2, out b2, out r2, out t2);
                double err = Math.Max(Math.Max(Math.Abs(l1 - l2), Math.Abs(r1 - r2)),
                    Math.Max(Math.Abs(b1 - b2), Math.Abs(t1 - t2)));

                bool ok = magic == "AC1032" && back.Count == src.Count && err < 0.02
                    && string.Equals(parser.Version, "AC1032", StringComparison.Ordinal);
                return Make("DWG 读写往返", ok, string.Format("{0} 图元 → DWG {1} {2} KB → 读回 {3} 图元，包围盒误差 {4:F3} mm",
                    src.Count, magic, new FileInfo(path).Length / 1024, back.Count, err));
            }
            catch (Exception ex)
            {
                return Make("DWG 读写往返", false, ex.Message);
            }
        }

        /// <summary>带两处块引用（其中一处旋转 90°、放大 2 倍）的最小 DXF，块与角度测试共用。</summary>
        private static string MakeBlockDxf()
        {
            return string.Join("\r\n", new string[]
            {
                "0", "SECTION", "2", "HEADER", "9", "$INSUNITS", "70", "4", "0", "ENDSEC",
                "0", "SECTION", "2", "TABLES",
                "0", "TABLE", "2", "LAYER", "70", "1",
                "0", "LAYER", "2", "RED", "70", "0", "62", "1", "6", "CONTINUOUS",
                "0", "ENDTAB", "0", "ENDSEC",
                "0", "SECTION", "2", "BLOCKS",
                "0", "BLOCK", "8", "0", "2", "PART", "70", "0", "10", "0.0", "20", "0.0", "30", "0.0",
                "0", "LWPOLYLINE", "8", "0", "90", "4", "70", "1",
                "10", "0.0", "20", "0.0", "10", "40.0", "20", "0.0",
                "10", "40.0", "20", "20.0", "10", "0.0", "20", "20.0",
                "0", "CIRCLE", "8", "0", "10", "20.0", "20", "10.0", "30", "0.0", "40", "8.0",
                "0", "ENDBLK", "8", "0", "0", "ENDSEC",
                "0", "SECTION", "2", "ENTITIES",
                "0", "INSERT", "8", "0", "2", "PART",
                "10", "100.0", "20", "50.0", "41", "1.0", "42", "1.0", "50", "0.0",
                "0", "INSERT", "8", "0", "2", "PART",
                "10", "200.0", "20", "50.0", "41", "2.0", "42", "2.0", "50", "90.0",
                "0", "LINE", "8", "RED", "10", "-100.0", "20", "-100.0", "11", "-60.0", "21", "-100.0",
                "0", "ENDSEC", "0", "EOF"
            });
        }

        private static int CountToken(string text, string token)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(token, i, StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += token.Length;
            }
            return n;
        }

        /// <summary>DXF 导出后块结构是否还在：BLOCKS 段有 PART，ENTITIES 里有 2 个 INSERT。</summary>
        private static SelfTestResult TestBlockDxfRestore()
        {
            try
            {
                string srcPath = Path.Combine(Path.GetTempPath(), "uc_block_src.dxf");
                File.WriteAllText(srcPath, MakeBlockDxf(), Encoding.ASCII);
                List<GeoShape> src = new DxfParser().ParseFile(srcPath);

                string outPath = Path.Combine(Path.GetTempPath(), "uc_block_out.dxf");
                DxfWriter.Save(outPath, src);
                string text = File.ReadAllText(outPath);
                string nl = text.Contains("\r\n") ? "\r\n" : "\n";
                int inserts = CountToken(text, nl + "INSERT" + nl);
                bool hasBlock = CountToken(text, nl + "BLOCK" + nl) > 0;
                bool hasBlockSection = CountToken(text, nl + "BLOCKS" + nl) > 0;

                DxfParser reader = new DxfParser();
                List<GeoShape> back = reader.ParseFile(outPath);
                CircleShape big = null;
                foreach (GeoShape s in back)
                {
                    if (s.Type == ShapeType.Circle && Math.Abs(((CircleShape)s).Center.X - 180) < 0.01)
                    {
                        big = (CircleShape)s;
                    }
                }
                bool ok = hasBlock && hasBlockSection && inserts == 2
                    && back.Count == src.Count && big != null && Math.Abs(big.Radius - 16) < 0.01;
                return Make("块定义导出还原（DXF）", ok, string.Format(
                    "写入 BLOCKS 段{0}，INSERT {1} 处，读回 {2} 图元、块 {3} 个，旋转块内圆 R{4:F2}",
                    hasBlock ? "有" : "无", inserts, back.Count, reader.BlockCount,
                    big == null ? 0 : big.Radius));
            }
            catch (Exception ex)
            {
                return Make("块定义导出还原（DXF）", false, ex.Message);
            }
        }

        /// <summary>
        /// DWG 往返同时校验两件事：块实例能还原成 INSERT，且角度在"度↔弧度"之间换算正确。
        /// 块内一条 (0,0)-(10,0) 直线 + 一段 0°→90° 圆弧，实例平移 (100,50)、放大 2 倍、旋转 90°。
        /// </summary>
        private static SelfTestResult TestBlockDwgRestore()
        {
            try
            {
                BlockRef reference = new BlockRef
                {
                    Name = "PART", Tx = 100, Ty = 50, Sx = 2, Sy = 2, Rot = 90, Count = 2
                };
                // 图元按"已经展开到画布"的世界坐标给出，与解析器的输出形态一致：
                // 块内直线 (0,0)-(10,0) 经 放大2倍+旋转90°+平移到(100,50) 后就是 (100,50)-(100,70)
                List<GeoShape> src = new List<GeoShape>();
                src.Add(new LineShape
                {
                    Id = "L1", Layer = "0", Color = System.Drawing.Color.Red, Block = reference,
                    Start = new GeoPoint(100, 50), End = new GeoPoint(100, 70)
                });
                src.Add(new ArcShape
                {
                    Id = "A1", Layer = "0", Color = System.Drawing.Color.Green, Block = reference,
                    Center = new GeoPoint(80, 60), Radius = 10, StartAngle = 90, EndAngle = 180
                });

                string path = Path.Combine(Path.GetTempPath(), "uc_block_rt.dwg");
                DwgWriterEx.Save(path, src);
                DwgParser parser = new DwgParser();
                List<GeoShape> back = parser.ParseFile(path);

                LineShape line = null;
                ArcShape arc = null;
                foreach (GeoShape s in back)
                {
                    if (s.Type == ShapeType.Line)
                    {
                        line = (LineShape)s;
                    }
                    else if (s.Type == ShapeType.Arc)
                    {
                        arc = (ArcShape)s;
                    }
                }

                bool lineOk = line != null
                    && Math.Abs(line.Start.X - 100) < 0.01 && Math.Abs(line.Start.Y - 50) < 0.01
                    && Math.Abs(line.End.X - 100) < 0.01 && Math.Abs(line.End.Y - 70) < 0.01;
                bool arcOk = arc != null
                    && Math.Abs(arc.Center.X - 80) < 0.01 && Math.Abs(arc.Center.Y - 60) < 0.01
                    && Math.Abs(arc.Radius - 10) < 0.01
                    && Math.Abs(arc.StartAngle - 90) < 0.01
                    && Math.Abs(arc.EndAngle - 180) < 0.01;
                bool blockOk = parser.BlockCount >= 1 && parser.InsertCount == 1;

                bool ok = lineOk && arcOk && blockOk && back.Count == 2;
                return Make("块还原与角度往返（DWG）", ok, string.Format(
                    "块 1 个 / INSERT {0} 处，直线 ({1:F1},{2:F1})→({3:F1},{4:F1})，圆弧 R{5:F1} {6:F1}°→{7:F1}°",
                    parser.InsertCount,
                    line == null ? 0 : line.Start.X, line == null ? 0 : line.Start.Y,
                    line == null ? 0 : line.End.X, line == null ? 0 : line.End.Y,
                    arc == null ? 0 : arc.Radius, arc == null ? 0 : arc.StartAngle,
                    arc == null ? 0 : arc.EndAngle));
            }
            catch (Exception ex)
            {
                return Make("块还原与角度往返（DWG）", false, ex.Message);
            }
        }

        private static SelfTestResult TestDocumentLoadClearsUndoAndViewKeepsClean()
        {
            const string name = "Document load clears undo and view ops stay clean";
            try
            {
                using (TestMainForm form = new TestMainForm())
                {
                    form.Canvas.AddShapeCommand(MakeLine(0, 0, 20, 0));
                    bool dirtyAfterEdit = form.Text.EndsWith("*");

                    form.LoadFile(MakeSampleDxf());
                    bool undoClearedOnLoad = !form.Canvas.CanUndo;
                    bool cleanAfterLoad = !form.Text.EndsWith("*");

                    bool newClearedShapes = false;
                    bool undoClearedOnNew = false;
                    if (cleanAfterLoad)
                    {
                        form.ClickMenuItem("新建");
                        newClearedShapes = form.Canvas.Shapes.Count == 0;
                        undoClearedOnNew = !form.Canvas.CanUndo;
                    }

                    form.LoadFile(MakeSampleDxf());
                    form.ClickToolbarButton("适应");
                    form.ClickMenuItem("放大");
                    form.ClickMenuItem("缩小");
                    form.ClickMenuItem("复位视图");
                    form.SimulateCanvasClick();
                    bool cleanAfterViewOps = !form.Text.EndsWith("*");

                    bool hasCadOpenMenu = form.HasMenuItem("打开 CAD 图纸…");

                    bool ok = dirtyAfterEdit && undoClearedOnLoad && cleanAfterLoad
                        && cleanAfterViewOps && newClearedShapes && undoClearedOnNew && hasCadOpenMenu;
                    return Make(name, ok, string.Format(
                        "dirtyEdit={0}, undoLoad={1}, cleanLoad={2}, cleanView={3}, newEmpty={4}, undoNew={5}, cadMenu={6}",
                        dirtyAfterEdit, undoClearedOnLoad, cleanAfterLoad, cleanAfterViewOps,
                        newClearedShapes, undoClearedOnNew, hasCadOpenMenu));
                }
            }
            catch (Exception ex)
            {
                return Make(name, false, ex.Message);
            }
        }

        private static SelfTestResult TestInputShortcutsDoNotHijackCanvas()
        {
            const string name = "Input box Delete and Ctrl+Z stay in textbox";
            try
            {
                using (TestMainForm form = new TestMainForm())
                {
                    form.ShowInTaskbar = false;
                    form.Opacity = 0;
                    form.Show();
                    form.Canvas.AddShapeCommand(MakeLine(0, 0, 50, 0));
                    form.Canvas.AddShapeCommand(MakeLine(0, 20, 50, 20));

                    System.Windows.Forms.TextBox inputBox = form.FocusInputTextBox();
                    bool focusedText = inputBox != null && form.ActiveControl == inputBox;
                    bool delCmdSwallowed = form.SendCmdKey(System.Windows.Forms.Keys.Delete);
                    bool delKeyHandled = form.SendKeyDown(System.Windows.Forms.Keys.Delete);
                    bool keptAfterDel = form.Canvas.Shapes.Count == 2;
                    bool undoCmdSwallowed = form.SendCmdKey(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Z);
                    bool undoKeyHandled = form.SendKeyDown(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Z);
                    bool keptAfterUndo = form.Canvas.Shapes.Count == 2;

                    form.Canvas.Focus();
                    form.SendCmdKey(System.Windows.Forms.Keys.Delete);
                    bool deletedOnCanvas = form.Canvas.Shapes.Count == 1;
                    form.SendCmdKey(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Z);
                    bool undoneOnCanvas = form.Canvas.Shapes.Count == 2;

                    bool ok = focusedText && !delCmdSwallowed && !undoCmdSwallowed
                        && !delKeyHandled && !undoKeyHandled && keptAfterDel && keptAfterUndo
                        && deletedOnCanvas && undoneOnCanvas;
                    return Make(name, ok, string.Format(
                        "focused={0}, cmdDel={1}, cmdUndo={2}, kdDel={3}, kdUndo={4}, keptDel={5}, keptUndo={6}, delCanvas={7}, undoCanvas={8}",
                        focusedText, delCmdSwallowed, undoCmdSwallowed, delKeyHandled, undoKeyHandled,
                        keptAfterDel, keptAfterUndo, deletedOnCanvas, undoneOnCanvas));
                }
            }
            catch (Exception ex)
            {
                return Make(name, false, ex.Message);
            }
        }

        private static SelfTestResult TestBlockUnitScaleAndBasePoint()
        {
            const string name = "Block insert unit scaling and base point";
            try
            {
                ACadSharp.CadDocument doc = new ACadSharp.CadDocument();
                doc.Header.InsUnits = ACadSharp.Types.Units.UnitsType.Inches;
                ACadSharp.Tables.BlockRecord br = new ACadSharp.Tables.BlockRecord("INCH_B");
                br.BlockEntity.BasePoint = new XYZ(1, 2, 0);
                doc.BlockRecords.Add(br);
                br.Entities.Add(new Line(new XYZ(1, 2, 0), new XYZ(2, 2, 0)));

                Insert ins = new Insert(br);
                ins.InsertPoint = new XYZ(10, 20, 0);
                ins.ColumnCount = 2;
                ins.ColumnSpacing = 5;
                doc.Entities.Add(ins);

                DwgParser parser = new DwgParser();
                List<GeoShape> shapes = parser.ParseDocument(doc);
                List<LineShape> lines = shapes.OfType<LineShape>().ToList();
                bool ok = lines.Count == 2
                    && Math.Abs(lines[0].Start.X - 254.0) < 0.01
                    && Math.Abs(lines[0].Start.Y - 508.0) < 0.01
                    && Math.Abs(lines[0].End.X - 279.4) < 0.01
                    && Math.Abs(lines[1].Start.X - 381.0) < 0.01
                    && Math.Abs(lines[1].End.X - 406.4) < 0.01;
                string detail = lines.Count == 0
                    ? "no lines"
                    : string.Format("L0=({0:F1},{1:F1})->({2:F1},{3:F1}), L1=({4:F1},{5:F1})->({6:F1},{7:F1})",
                        lines[0].Start.X, lines[0].Start.Y, lines[0].End.X, lines[0].End.Y,
                        lines.Count > 1 ? lines[1].Start.X : 0, lines.Count > 1 ? lines[1].Start.Y : 0,
                        lines.Count > 1 ? lines[1].End.X : 0, lines.Count > 1 ? lines[1].End.Y : 0);
                return Make(name, ok, detail);
            }
            catch (Exception ex)
            {
                return Make(name, false, ex.Message);
            }
        }

        private static SelfTestResult TestBlockTransformMirroredArcAndRotatedEllipse()
        {
            const string name = "Block transform mirrored arc and rotated ellipse";
            try
            {
                List<GeoShape> yMir = new List<GeoShape>
                {
                    new ArcShape { Id = "A1", Center = new GeoPoint(0, 0), Radius = 10, StartAngle = 0, EndAngle = 90 }
                };
                ShapeTransform.Apply(yMir, 0, 0, 1, -1, 0);
                ArcShape aY = (ArcShape)yMir[0];
                bool yOk = Math.Abs(aY.StartAngle - 270) < 0.01 && Math.Abs(aY.EndAngle - 360) < 0.01;

                List<GeoShape> xyNeg = new List<GeoShape>
                {
                    new ArcShape { Id = "A2", Center = new GeoPoint(0, 0), Radius = 10, StartAngle = 0, EndAngle = 90 }
                };
                ShapeTransform.Apply(xyNeg, 0, 0, -1, -1, 0);
                ArcShape aXY = (ArcShape)xyNeg[0];
                bool xyOk = Math.Abs(aXY.StartAngle - 180) < 0.01 && Math.Abs(aXY.EndAngle - 270) < 0.01;

                List<GeoShape> xMir = new List<GeoShape>
                {
                    new ArcShape { Id = "A3", Center = new GeoPoint(0, 0), Radius = 10, StartAngle = 0, EndAngle = 90 }
                };
                ShapeTransform.Apply(xMir, 0, 0, -1, 1, 0);
                ArcShape aX = (ArcShape)xMir[0];
                bool xOk = Math.Abs(aX.StartAngle - 90) < 0.01 && Math.Abs(aX.EndAngle - 180) < 0.01;

                List<GeoShape> ell = new List<GeoShape>
                {
                    new CircleShape { Id = "C1", Center = new GeoPoint(0, 0), Radius = 10 }
                };
                ShapeTransform.Apply(ell, 0, 0, 2, 1, 90);
                double l, b, r, t;
                DxfWriter.Bounds(ell, out l, out b, out r, out t);
                bool ellOk = Math.Abs(r - 10) < 0.1 && Math.Abs(t - 20) < 0.1;

                bool ok = yOk && xyOk && xOk && ellOk;
                return Make(name, ok, string.Format(
                    "yMir={0:F0}..{1:F0}, xyNeg={2:F0}..{3:F0}, xMir={4:F0}..{5:F0}, ell=({6:F1},{7:F1})",
                    aY.StartAngle, aY.EndAngle, aXY.StartAngle, aXY.EndAngle, aX.StartAngle, aX.EndAngle, r, t));
            }
            catch (Exception ex)
            {
                return Make(name, false, ex.Message);
            }
        }

        private static SelfTestResult TestEnclosingTangentLabel()
        {
            const string name = "Enclosing circle tangent label";
            try
            {
                List<GeoShape> shapes = new List<GeoShape>
                {
                    new CircleShape { Id = "C1", Layer = "0", Center = new GeoPoint(0, 0), Radius = 10 }
                };
                double snapped;
                string notice;
                bool hit = GeometryAdvisor.TryTangent(new GeoPoint(5, 0), 14.9, shapes, 1.0, out snapped, out notice);
                bool ok = hit && Math.Abs(snapped - 15.0) < 1e-6 && notice != null && notice.Contains("内切");
                return Make(name, ok, string.Format("hit={0}, R={1:F2}, notice={2}", hit, snapped, notice));
            }
            catch (Exception ex)
            {
                return Make(name, false, ex.Message);
            }
        }

        private static SelfTestResult TestArcInputNormalizationAndSplitLayout()
        {
            const string name = "Arc input sweep normalization and narrow split layout";
            try
            {
                GeoShape s1, s2;
                string err;
                bool b1 = CoordinateInputPanel.TryBuild(3, new double[] { 0, 0, 20, 0, 720 }, out s1, out err);
                bool b2 = CoordinateInputPanel.TryBuild(3, new double[] { 0, 0, 20, 0, 450 }, out s2, out err);
                double sw1 = b1 ? ((ArcShape)s1).EndAngle - ((ArcShape)s1).StartAngle : -1;
                double sw2 = b2 ? ((ArcShape)s2).EndAngle - ((ArcShape)s2).StartAngle : -1;
                bool sweepOk = b1 && b2 && Math.Abs(sw1 - 360) < 1e-6 && Math.Abs(sw2 - 90) < 1e-6;

                bool layoutOk = false;
                int maxBoxRight = 0, addLeft = 0;
                using (CoordinateInputPanel panel = new CoordinateInputPanel())
                {
                    panel.Width = 700;
                    System.Windows.Forms.ComboBox cb = panel.Controls.OfType<System.Windows.Forms.ComboBox>().First();
                    System.Windows.Forms.Button swBtn = panel.Controls.OfType<System.Windows.Forms.Button>()
                        .First(btn => btn.Text == "分项");
                    System.Windows.Forms.Button addBtn = panel.Controls.OfType<System.Windows.Forms.Button>()
                        .First(btn => btn.Text == "添加");
                    swBtn.PerformClick();
                    cb.SelectedIndex = 3;
                    addLeft = addBtn.Left;
                    maxBoxRight = panel.Controls.OfType<System.Windows.Forms.TextBox>()
                        .Where(tb => tb.Visible).Max(tb => tb.Right);
                    layoutOk = maxBoxRight <= addLeft - 4;
                }

                bool ok = sweepOk && layoutOk;
                return Make(name, ok, string.Format("sw720={0:F1}, sw450={1:F1}, maxBoxRight={2}, addLeft={3}",
                    sw1, sw2, maxBoxRight, addLeft));
            }
            catch (Exception ex)
            {
                return Make(name, false, ex.Message);
            }
        }

        private static SelfTestResult TestArcExactBoundsAndHandlesAndYFlipFalse()
        {
            const string name = "Arc exact bounds, selection handles, and YFlip=false rectangle";
            try
            {
                ArcShape shallow = new ArcShape
                {
                    Id = "A1", Layer = "0", Color = System.Drawing.Color.Black,
                    Center = new GeoPoint(0, 0), Radius = 100, StartAngle = 85, EndAngle = 95
                };
                double l, b, r, t;
                DxfWriter.Bounds(new List<GeoShape> { shallow }, out l, out b, out r, out t);
                bool boundsOk = l > -9.0 && r < 9.0 && b > 99.0 && t <= 100.01;

                int handleBluePx = 0;
                using (TestCanvas c = new TestCanvas())
                {
                    c.Width = 300;
                    c.Height = 300;
                    c.Mapper = new CoordinateMapper(new MapConfig { OriginX = 150, OriginY = 150, Scale = 2, YFlip = true });
                    ArcShape arc = new ArcShape
                    {
                        Id = "A2", Layer = "0", Color = System.Drawing.Color.Black,
                        Center = new GeoPoint(0, 0), Radius = 40, StartAngle = 0, EndAngle = 90
                    };
                    c.SetShapes(new GeoShape[] { arc });
                    c.Tool = ToolMode.Select;
                    GeoPoint hitPx = c.Mapper.MachineToPixel(new GeoPoint(40, 0));
                    c.PressLeft((int)Math.Round(hitPx.X), (int)Math.Round(hitPx.Y));
                    c.ReleaseLeft((int)Math.Round(hitPx.X), (int)Math.Round(hitPx.Y));
                    using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(300, 300))
                    {
                        c.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, 300, 300));
                        for (int y = 0; y < 300; y++)
                        {
                            for (int x = 0; x < 300; x++)
                            {
                                System.Drawing.Color p = bmp.GetPixel(x, y);
                                if (p.B > 200 && p.R < 80 && p.G > 100)
                                {
                                    handleBluePx++;
                                }
                            }
                        }
                    }
                }
                bool handlesOk = handleBluePx >= 20;

                int rectDarkPx = 0;
                using (TestCanvas c = new TestCanvas())
                {
                    c.Width = 300;
                    c.Height = 300;
                    c.ShowGrid = false;
                    c.ShowAxes = false;
                    c.Mapper = new CoordinateMapper(new MapConfig { OriginX = 50, OriginY = 50, Scale = 2, YFlip = false });
                    c.SetShapes(new GeoShape[]
                    {
                        new RectangleShape
                        {
                            Id = "R1", Layer = "0", Color = System.Drawing.Color.Black,
                            Corner1 = new GeoPoint(10, 10), Corner2 = new GeoPoint(60, 40)
                        }
                    });
                    using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(300, 300))
                    {
                        c.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, 300, 300));
                        for (int y = 0; y < 300; y++)
                        {
                            for (int x = 0; x < 300; x++)
                            {
                                System.Drawing.Color p = bmp.GetPixel(x, y);
                                if (p.R < 50 && p.G < 50 && p.B < 50)
                                {
                                    rectDarkPx++;
                                }
                            }
                        }
                    }
                }
                bool yFlipRectOk = rectDarkPx > 100;

                bool ok = boundsOk && handlesOk && yFlipRectOk;
                return Make(name, ok, string.Format(
                    "bounds=({0:F2}..{1:F2},{2:F2}..{3:F2}), handlesBlue={4}, yFlipFalseRectPx={5}",
                    l, r, b, t, handleBluePx, rectDarkPx));
            }
            catch (Exception ex)
            {
                return Make(name, false, ex.Message);
            }
        }

        private static SelfTestResult TestUserBlockCountExcludesAnonymousBlocks()
        {
            const string name = "Block count excludes anonymous blocks";
            try
            {
                ACadSharp.CadDocument doc = new ACadSharp.CadDocument();
                doc.BlockRecords.Add(new ACadSharp.Tables.BlockRecord("USER_BLK"));
                doc.BlockRecords.Add(new ACadSharp.Tables.BlockRecord("*D1"));
                doc.BlockRecords.Add(new ACadSharp.Tables.BlockRecord("*U2"));
                DwgParser parser = new DwgParser();
                parser.ParseDocument(doc);
                bool ok = parser.BlockCount == 1;
                return Make(name, ok, "BlockCount=" + parser.BlockCount);
            }
            catch (Exception ex)
            {
                return Make(name, false, ex.Message);
            }
        }

        private static SelfTestResult Make(string name, bool pass, string detail)
        {
            return new SelfTestResult { Name = name, Pass = pass, Detail = detail };
        }

        /// <summary>生成一份最小 DXF（含直线、圆、90° 圆弧、闭合折线、带凸度折线）。</summary>
        private static string MakeSampleDxf()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0").AppendLine("SECTION").AppendLine("2").AppendLine("HEADER");
            sb.AppendLine("9").AppendLine("$ACADVER").AppendLine("1").AppendLine("AC1015");
            sb.AppendLine("9").AppendLine("$INSUNITS").AppendLine("70").AppendLine("4");
            sb.AppendLine("0").AppendLine("ENDSEC");
            sb.AppendLine("0").AppendLine("SECTION").AppendLine("2").AppendLine("ENTITIES");

            sb.AppendLine("0").AppendLine("LINE").AppendLine("100").AppendLine("AcDbEntity").AppendLine("8").AppendLine("轮廓");
            sb.AppendLine("100").AppendLine("AcDbLine");
            sb.AppendLine("10").AppendLine("0.0").AppendLine("20").AppendLine("0.0");
            sb.AppendLine("11").AppendLine("120.0").AppendLine("21").AppendLine("80.0");

            sb.AppendLine("0").AppendLine("CIRCLE").AppendLine("100").AppendLine("AcDbEntity").AppendLine("8").AppendLine("轮廓");
            sb.AppendLine("100").AppendLine("AcDbCircle");
            sb.AppendLine("10").AppendLine("60.0").AppendLine("20").AppendLine("40.0");
            sb.AppendLine("40").AppendLine("20.0");

            sb.AppendLine("0").AppendLine("ARC").AppendLine("100").AppendLine("AcDbEntity").AppendLine("8").AppendLine("轮廓");
            sb.AppendLine("100").AppendLine("AcDbCircle");
            sb.AppendLine("10").AppendLine("60.0").AppendLine("20").AppendLine("40.0");
            sb.AppendLine("40").AppendLine("32.0");
            sb.AppendLine("100").AppendLine("AcDbArc");
            sb.AppendLine("50").AppendLine("0.0").AppendLine("51").AppendLine("90.0");

            sb.AppendLine("0").AppendLine("LWPOLYLINE").AppendLine("100").AppendLine("AcDbEntity").AppendLine("8").AppendLine("边框");
            sb.AppendLine("100").AppendLine("AcDbPolyline");
            sb.AppendLine("90").AppendLine("4").AppendLine("70").AppendLine("1");
            sb.AppendLine("10").AppendLine("0.0").AppendLine("20").AppendLine("0.0");
            sb.AppendLine("10").AppendLine("120.0").AppendLine("20").AppendLine("0.0");
            sb.AppendLine("10").AppendLine("120.0").AppendLine("20").AppendLine("80.0");
            sb.AppendLine("10").AppendLine("0.0").AppendLine("20").AppendLine("80.0");

            sb.AppendLine("0").AppendLine("LWPOLYLINE").AppendLine("100").AppendLine("AcDbEntity").AppendLine("8").AppendLine("槽");
            sb.AppendLine("100").AppendLine("AcDbPolyline");
            sb.AppendLine("90").AppendLine("2").AppendLine("70").AppendLine("0");
            sb.AppendLine("10").AppendLine("20.0").AppendLine("20").AppendLine("60.0");
            sb.AppendLine("42").AppendLine("0.4142");
            sb.AppendLine("10").AppendLine("50.0").AppendLine("20").AppendLine("60.0");

            sb.AppendLine("0").AppendLine("ENDSEC");
            sb.AppendLine("0").AppendLine("EOF");

            string path = Path.Combine(Path.GetTempPath(), "uc_selftest.dxf");
            File.WriteAllText(path, sb.ToString(), Encoding.ASCII);
            return path;
        }

        public static string Format(List<SelfTestResult> results)
        {
            return string.Join(Environment.NewLine,
                results.Select(r => string.Format("[{0}] {1}：{2}", r.Pass ? "PASS" : "FAIL", r.Name, r.Detail)));
        }

        public static bool AllPass(List<SelfTestResult> results)
        {
            return results.All(r => r.Pass);
        }
        }

    /// <summary>测试用画布：把受保护的鼠标入口暴露出来，便于无窗口环境验证交互逻辑。</summary>
    internal class TestCanvas : UpperComputer.Ui.CanvasPanel
    {
        public void PressLeft(int x, int y)
        {
            OnMouseDown(new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left, 1, x, y, 0));
        }

        public void ReleaseLeft(int x, int y)
        {
            OnMouseUp(new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left, 1, x, y, 0));
        }

        public void PressRight(int x, int y)
        {
            OnMouseDown(new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Right, 1, x, y, 0));
        }

        public void PressMove(int x, int y)
        {
            OnMouseMove(new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.None, 0, x, y, 0));
        }
    }

    internal class TestMainForm : UpperComputer.Ui.MainForm
    {
        public void ClickToolbarButton(string text)
        {
            foreach (System.Windows.Forms.ToolStrip ts in Controls.OfType<System.Windows.Forms.ToolStrip>())
            {
                if (ts is System.Windows.Forms.MenuStrip || ts is System.Windows.Forms.StatusStrip)
                {
                    continue;
                }
                foreach (System.Windows.Forms.ToolStripItem item in ts.Items)
                {
                    if (item.Text == text)
                    {
                        item.PerformClick();
                        return;
                    }
                }
            }
        }

        public void ClickMenuItem(string text)
        {
            System.Windows.Forms.ToolStripMenuItem item = FindMenuItem(text);
            if (item != null)
            {
                item.PerformClick();
            }
        }

        public bool HasMenuItem(string text)
        {
            return FindMenuItem(text) != null;
        }

        private System.Windows.Forms.ToolStripMenuItem FindMenuItem(string text)
        {
            if (MainMenuStrip == null)
            {
                return null;
            }
            foreach (System.Windows.Forms.ToolStripMenuItem top in MainMenuStrip.Items.OfType<System.Windows.Forms.ToolStripMenuItem>())
            {
                foreach (System.Windows.Forms.ToolStripMenuItem sub in top.DropDownItems.OfType<System.Windows.Forms.ToolStripMenuItem>())
                {
                    if (sub.Text == text)
                    {
                        return sub;
                    }
                }
            }
            return null;
        }

        public void SimulateCanvasClick()
        {
            System.Reflection.MethodInfo m = typeof(System.Windows.Forms.Control).GetMethod(
                "OnMouseClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            m.Invoke(Canvas, new object[]
            {
                new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left, 1, 10, 10, 0)
            });
        }

        public System.Windows.Forms.TextBox FocusInputTextBox()
        {
            CoordinateInputPanel panel = Controls.OfType<CoordinateInputPanel>().FirstOrDefault();
            if (panel == null)
            {
                return null;
            }
            panel.FocusFirstBox();
            return panel.Controls.OfType<System.Windows.Forms.TextBox>().FirstOrDefault(t => t.Visible);
        }

        public bool SendCmdKey(System.Windows.Forms.Keys keyData)
        {
            System.Windows.Forms.Message msg = new System.Windows.Forms.Message();
            msg.HWnd = ActiveControl != null ? ActiveControl.Handle : Handle;
            msg.Msg = 0x0100; // WM_KEYDOWN
            msg.WParam = (IntPtr)(keyData & System.Windows.Forms.Keys.KeyCode);
            return ProcessCmdKey(ref msg, keyData);
        }

        public bool SendKeyDown(System.Windows.Forms.Keys keyData)
        {
            System.Windows.Forms.KeyEventArgs e = new System.Windows.Forms.KeyEventArgs(keyData);
            OnKeyDown(e);
            return e.Handled;
        }
    }
}

