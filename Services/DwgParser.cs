using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using CSMath;
using System.Text;
using UpperComputer.Models;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using AcColor = ACadSharp.Color;
using Color = System.Drawing.Color;

namespace UpperComputer.Services
{
    /// <summary>
    /// DWG 解析器：基于 ACadSharp（MIT，纯托管）直接读 AutoCAD 二进制 DWG，
    /// 版本覆盖 R14 / 2000 / 2004 / 2007 / 2010 / 2013 / 2018。
    /// 实体映射与 DXF 链路完全一致：LINE / CIRCLE / ARC / LWPOLYLINE / POLYLINE /
    /// SPLINE(采样) / ELLIPSE(采样) / INSERT(就地展开)，坐标统一换算成毫米。
    /// 不含任何 AutoCAD 安装依赖，交付到没有 CAD 的机器也能跑。
    /// </summary>
    public class DwgParser : ICadParser
    {
        private int _seq;
        private int _skipped;
        private double _unit = 1.0;
        private readonly Dictionary<string, AcColor> _layerColors =
            new Dictionary<string, AcColor>(StringComparer.OrdinalIgnoreCase);

        /// <summary>不支持的实体个数（三维实体、标注、填充等）。</summary>
        public int SkippedCount { get { return _skipped; } }

        /// <summary>未识别实体的类型分布，如 “MTEXT 30、DIMENSION 12”。</summary>
        public string SkippedSummary
        {
            get
            {
                if (_skippedTypes.Count == 0)
                {
                    return string.Empty;
                }
                List<string> parts = new List<string>();
                foreach (KeyValuePair<string, int> kv in _skippedTypes)
                {
                    parts.Add(kv.Key + " " + kv.Value);
                }
                parts.Sort();
                return string.Join("、", parts.ToArray());
            }
        }

        private readonly Dictionary<string, int> _skippedTypes = new Dictionary<string, int>();

        private void CountSkipped(Entity e)
        {
            _skipped++;
            string name = e == null ? "null"
                : (string.IsNullOrEmpty(e.ObjectName) ? e.GetType().Name : e.ObjectName);
            int n;
            _skippedTypes.TryGetValue(name, out n);
            _skippedTypes[name] = n + 1;
        }

        /// <summary>块定义个数。</summary>
        public int BlockCount { get; private set; }

        /// <summary>成功展开的块引用次数（含阵列展开后的份数）。</summary>
        public int InsertCount { get; private set; }

        /// <summary>带行列阵列的块引用个数（DWG 独有信息，DXF 常常丢失）。</summary>
        public int ArrayInsertCount { get; private set; }

        /// <summary>DWG 版本标记，如 AC1032（AutoCAD 2018）。</summary>
        public string Version { get; private set; }

        public List<GeoShape> ParseFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                throw new FileNotFoundException("图形文件不存在", path);
            }

            ResetState();
            Version = ReadVersionTag(path);

            CadDocument doc;
            try
            {
                doc = DwgReader.Read(path, new DwgReaderConfiguration(), null);
            }
            catch (Exception ex)
            {
                throw new NotSupportedException("DWG 读取失败（" + (Version == null ? "未知版本" : Version) + "）："
                    + ex.Message + "。可尝试在 CAD 中另存为 DXF 后导入。", ex);
            }
            if (doc == null)
            {
                throw new NotSupportedException("DWG 解析结果为空，请确认文件未加密或未损坏");
            }

            return ParseDocument(doc);
        }

        internal List<GeoShape> ParseDocument(CadDocument doc)
        {
            if (doc == null)
            {
                throw new ArgumentNullException("doc");
            }

            ResetState();
            _unit = UnitScale((int)doc.Header.InsUnits);

            _layerColors.Clear();
            foreach (Layer layer in doc.Layers)
            {
                if (layer != null && !string.IsNullOrEmpty(layer.Name))
                {
                    _layerColors[layer.Name] = layer.Color;
                }
            }
            BlockCount = CountUserBlocks(doc);

            var visible = doc.Entities.Where(e => e != null && !e.IsInvisible).ToList();
            var annotations = FindMechanicalAnnotations(visible);
            List<GeoShape> shapes = new List<GeoShape>();
            foreach (Entity e in visible)
            {
                if (annotations.Contains(e))
                {
                    CountSkipped(e);
                    continue;
                }
                Emit(e, shapes, 0);
            }
            return shapes;
        }

        private static int CountUserBlocks(CadDocument doc)
        {
            if (doc.BlockRecords == null)
            {
                return 0;
            }
            int count = 0;
            foreach (BlockRecord br in doc.BlockRecords)
            {
                if (br != null && br.Layout == null)
                {
                    count++;
                }
            }
            return count;
        }

        private void ResetState()
        {
            _seq = 0;
            _skipped = 0;
            _skippedTypes.Clear();
            BlockCount = 0;
            InsertCount = 0;
            ArrayInsertCount = 0;
        }

        // ---------------- 实体映射 ----------------

        private void Emit(Entity e, List<GeoShape> outShapes, int depth)
        {
            if (e == null || e.IsInvisible)
            {
                return;
            }

            if (IsNonPartLayer(LayerName(e)) || e is Dimension || e is Leader || e is MultiLeader
                || e is TextEntity || e is MText || e is AttributeDefinition || e is Tolerance)
            {
                CountSkipped(e);
                return;
            }

            if (e is Insert)
            {
                ExpandInsert((Insert)e, outShapes, depth);
                return;
            }

            if (e is Line)
            {
                Line ln = (Line)e;
                outShapes.Add(new LineShape
                {
                    Id = NextId("L"),
                    Layer = LayerName(e),
                    Color = ResolveColor(e),
                    Start = P(ln.StartPoint),
                    End = P(ln.EndPoint)
                });
                return;
            }

            if (e is Circle && !(e is Arc))
            {
                Circle c = (Circle)e;
                if (c.Radius > 0)
                {
                    outShapes.Add(new CircleShape
                    {
                        Id = NextId("C"),
                        Layer = LayerName(e),
                        Color = ResolveColor(e),
                        Center = P(c.Center),
                        Radius = c.Radius * _unit
                    });
                }
                return;
            }

            if (e is Arc)
            {
                Arc a = (Arc)e;
                if (a.Radius > 0)
                {
                    // ACadSharp 的角度一律是弧度，本程序内部一律是度
                    double a1 = a.StartAngle * 180.0 / Math.PI;
                    double a2 = a.EndAngle * 180.0 / Math.PI;
                    double sweep = a2 - a1;
                    if (sweep < 0)
                    {
                        sweep += 360.0;
                    }
                    if (sweep < 1e-9)
                    {
                        sweep = 360.0;
                    }
                    outShapes.Add(new ArcShape
                    {
                        Id = NextId("A"),
                        Layer = LayerName(e),
                        Color = ResolveColor(e),
                        Center = P(a.Center),
                        Radius = a.Radius * _unit,
                        StartAngle = ShapeTransform.Norm360(a1),
                        EndAngle = ShapeTransform.Norm360(a1) + sweep
                    });
                }
                return;
            }

            if (e is LwPolyline)
            {
                LwPolyline lw = (LwPolyline)e;
                List<GeoPoint> pts = new List<GeoPoint>();
                List<double> bulges = new List<double>();
                foreach (LwPolyline.Vertex v in lw.Vertices)
                {
                    pts.Add(new GeoPoint(v.Location.X * _unit, v.Location.Y * _unit));
                    bulges.Add(v.Bulge);
                }
                if (pts.Count >= 2)
                {
                    BuildFromVertices(outShapes, pts, bulges, lw.IsClosed, LayerName(e), ResolveColor(e));
                }
                return;
            }

            if (e is Spline)
            {
                AddSpline(outShapes, (Spline)e);
                return;
            }

            if (e is Ellipse)
            {
                AddEllipse(outShapes, (Ellipse)e);
                return;
            }

            if (e is ACadSharp.Entities.Point)
            {
                // 点实体画成一小段十字线，避免整张图少一个可见标记
                ACadSharp.Entities.Point pt = (ACadSharp.Entities.Point)e;
                GeoPoint p = P(pt.Location);
                double d = 0.5;
                outShapes.Add(new LineShape
                {
                    Id = NextId("L"), Layer = LayerName(e), Color = ResolveColor(e),
                    Start = new GeoPoint(p.X - d, p.Y), End = new GeoPoint(p.X + d, p.Y)
                });
                return;
            }

            // ---- 旧式 POLYLINE（2D/3D）：顶点 + 凸度，规则与 LWPOLYLINE 相同 ----
            if (e is Polyline2D || e is Polyline3D)
            {
                IPolyline pl = (IPolyline)e;
                List<GeoPoint> pts = new List<GeoPoint>();
                List<double> bulges = new List<double>();
                foreach (IVertex v in pl.Vertices)
                {
                    dynamic loc = v.Location;
                    pts.Add(new GeoPoint((double)loc.X * _unit, (double)loc.Y * _unit));
                    bulges.Add(v.Bulge);
                }
                if (pts.Count >= 2)
                {
                    BuildFromVertices(outShapes, pts, bulges, pl.IsClosed, LayerName(e), ResolveColor(e));
                }
                return;
            }

            // ---- HATCH：只取边界几何（填充花纹对加工无意义，画出来反而盖住轮廓）----
            if (e is Hatch)
            {
                AddHatchBoundary(outShapes, (Hatch)e);
                return;
            }

            // ---- MLINE：多线的每段中心线 ----
            if (e is MLine)
            {
                MLine ml = (MLine)e;
                List<GeoPoint> pts = new List<GeoPoint>();
                if (ml.Vertices != null)
                {
                    foreach (var v in ml.Vertices)
                    {
                        pts.Add(P(v.Position));
                    }
                }
                if (pts.Count >= 2)
                {
                    EmitPolyline(outShapes, pts, LayerName(e), ResolveColor(e));
                }
                return;
            }

            // ---- LEADER：引线折点 ----
            if (e is Leader)
            {
                Leader ld = (Leader)e;
                List<GeoPoint> pts = new List<GeoPoint>();
                if (ld.Vertices != null)
                {
                    foreach (var v in ld.Vertices)
                    {
                        pts.Add(P(v));
                    }
                }
                if (pts.Count >= 2)
                {
                    EmitPolyline(outShapes, pts, LayerName(e), ResolveColor(e));
                }
                return;
            }

            // ---- 尺寸标注：DWG 用它自己的匿名块（*D1…）存真实图形，直接展开最完整 ----
            if (e is Dimension)
            {
                Dimension dim = (Dimension)e;
                bool drew = false;
                if (dim.Block != null && dim.Block.Entities != null)
                {
                    foreach (Entity be in dim.Block.Entities)
                    {
                        int before = outShapes.Count;
                        Emit(be, outShapes, 1);
                        drew |= outShapes.Count > before;
                    }
                }
                if (!drew)
                {
                    AddDimensionFallback(outShapes, dim);
                }
                return;
            }

            // ---- SOLID / 3DFACE：四边形轮廓 ----
            if (e is Solid || e is Face3D)
            {
                AddQuad(outShapes, e);
                return;
            }

            // ---- 构造线 RAY / XLINE：按图纸尺度画成有限长直线 ----
            if (e is Ray || e is XLine)
            {
                AddInfiniteLine(outShapes, e);
                return;
            }

            // ---- 文字：画基线下划线，位置和长度按字高与字符数估算 ----
            if (e is TextEntity || e is MText || e is AttributeDefinition)
            {
                AddTextMark(outShapes, e);
                return;
            }

            // ---- 形位公差 / 形：小方框占位，避免整块区域留空 ----
            if (e is Tolerance || e is Shape)
            {
                AddBoxMarker(outShapes, e);
                return;
            }

            // ---- 光栅图 / 遮罩：画外框 ----
            if (e is RasterImage || e is Wipeout)
            {
                AddUnderlayBox(outShapes, e);
                return;
            }

            // ---- 多重引线：按每根引线的折点画线 ----
            if (e is MultiLeader)
            {
                MultiLeader ml = (MultiLeader)e;
                var ctx = ml.ContextData;
                if (ctx != null && ctx.LeaderRoots != null)
                {
                    foreach (var root in ctx.LeaderRoots)
                    {
                        if (root == null || root.Lines == null)
                        {
                            continue;
                        }
                        foreach (var line in root.Lines)
                        {
                            if (line == null || line.Points == null)
                            {
                                continue;
                            }
                            List<GeoPoint> pts = new List<GeoPoint>();
                            foreach (var p in line.Points)
                            {
                                pts.Add(P(p));
                            }
                            if (pts.Count >= 2)
                            {
                                EmitPolyline(outShapes, pts, LayerName(e), ResolveColor(e));
                            }
                        }
                    }
                }
                return;
            }

            // ---- 其余 POLYLINE 家族（网格多段线等）兜底 ----
            if (e.GetType().Name.StartsWith("Polyline", StringComparison.Ordinal))
            {
                dynamic d = e;
                List<GeoPoint> pts = new List<GeoPoint>();
                try
                {
                    foreach (var v in d.Vertices)
                    {
                        pts.Add(P(v.Location));
                    }
                }
                catch
                {
                    pts.Clear();
                }
                if (pts.Count >= 2)
                {
                    EmitPolyline(outShapes, pts, LayerName(e), ResolveColor(e));
                    return;
                }
            }

            CountSkipped(e);
        }

        private const string OutlineLayer = "\u7c97\u5b9e\u7ebf";
        private const string CenterLayer = "\u4e2d\u5fc3\u7ebf";
        private const string ThinLineLayer = "\u7ec6\u5b9e\u7ebf";

        private HashSet<Entity> FindMechanicalAnnotations(List<Entity> entities)
        {
            var skipped = new HashSet<Entity>();
            // Thin lines alone may define the part.
            if (!entities.Any(e => LayerName(e) == OutlineLayer &&
                    (e is Line || e is LwPolyline || e is Circle || e is Arc)) ||
                !entities.Any(e => LayerName(e) == ThinLineLayer &&
                    (e is Dimension || e is Leader || e is MultiLeader)))
                return skipped;

            skipped.UnionWith(entities.Where(e => LayerName(e) == ThinLineLayer));

            // A surface texture symbol may have only its horizontal shelf on the thin layer.
            var lines = entities.OfType<Line>().Where(l => LayerName(l) == OutlineLayer).ToList();
            var byRight = lines.ToLookup(l => new XY(Right(l).X, Right(l).Y));
            var byLeft = lines.ToLookup(l => Left(l));
            foreach (var shelf in skipped.OfType<LwPolyline>().ToList())
            {
                if (shelf.IsClosed || shelf.Vertices.Count != 2 || shelf.Vertices[0].Bulge != 0)
                    continue;
                var a = shelf.Vertices[0].Location;
                var b = shelf.Vertices[1].Location;
                if (Math.Abs(a.Y - b.Y) > 1e-6 || a.X == b.X) continue;
                foreach (var rise in byRight[a.X < b.X ? a : b])
                {
                    var tip = Left(rise);
                    double width = Right(rise).X - tip.X;
                    if (width <= 0 || Math.Abs((Right(rise).Y - tip.Y) / width - Math.Sqrt(3)) > 0.06)
                        continue;
                    foreach (var fall in byRight[new XY(tip.X, tip.Y)])
                    {
                        var start = Left(fall);
                        double half = tip.X - start.X;
                        if (Math.Abs(half / width - 0.5) > 0.03 ||
                            Math.Abs((start.Y - tip.Y) / half - Math.Sqrt(3)) > 0.06)
                            continue;
                        foreach (var bar in byLeft[start])
                        {
                            var end = Right(bar);
                            if (Math.Abs(end.Y - start.Y) > 1e-6 ||
                                Math.Abs((end.X - start.X) / width - 1) > 0.03) continue;
                            skipped.Add(rise);
                            skipped.Add(fall);
                            skipped.Add(bar);
                        }
                    }
                }
            }
            return skipped;
        }

        private static XYZ Left(Line line)
        {
            return line.StartPoint.X < line.EndPoint.X ? line.StartPoint : line.EndPoint;
        }

        private static XYZ Right(Line line)
        {
            return line.StartPoint.X < line.EndPoint.X ? line.EndPoint : line.StartPoint;
        }

        private static bool IsNonPartLayer(string layer)
        {
            string name = (layer ?? string.Empty).ToUpperInvariant();
            return name == CenterLayer || name.Contains("FRAME") || name.Contains("BORDER") || name.Contains("TITLE")
                || name.Contains("SHEET") || name.Contains("图框") || name.Contains("标题栏");
        }

        // ---------------- 扩展实体 ----------------

        private void AddHatchBoundary(List<GeoShape> outShapes, Hatch hatch)
        {
            string layer = LayerName(hatch);
            Color color = ResolveColor(hatch);
            if (hatch.Paths == null)
            {
                return;
            }
            foreach (Hatch.BoundaryPath path in hatch.Paths)
            {
                if (path.Edges != null)
                {
                    foreach (Hatch.BoundaryPath.Edge edge in path.Edges)
                    {
                        Hatch.BoundaryPath.Line le = edge as Hatch.BoundaryPath.Line;
                        if (le != null)
                        {
                            outShapes.Add(new LineShape
                            {
                                Id = NextId("L"), Layer = layer, Color = color,
                                Start = P(le.Start), End = P(le.End)
                            });
                            continue;
                        }
                        Hatch.BoundaryPath.Arc ae = edge as Hatch.BoundaryPath.Arc;
                        if (ae != null && ae.Radius > 0)
                        {
                            double a1 = ae.StartAngle * 180.0 / Math.PI;
                            double sweep = (ae.EndAngle - ae.StartAngle) * 180.0 / Math.PI;
                            if (sweep < 0)
                            {
                                sweep += 360.0;
                            }
                            double start = ShapeTransform.Norm360(a1);
                            outShapes.Add(new ArcShape
                            {
                                Id = NextId("A"), Layer = layer, Color = color,
                                Center = P(ae.Center), Radius = ae.Radius * _unit,
                                StartAngle = start, EndAngle = start + sweep
                            });
                            continue;
                        }
                        Hatch.BoundaryPath.Polyline pe = edge as Hatch.BoundaryPath.Polyline;
                        if (pe != null)
                        {
                            List<GeoPoint> pts = new List<GeoPoint>();
                            List<double> bulges = new List<double>();
                            if (pe.Vertices != null)
                            {
                                foreach (var v in pe.Vertices)
                                {
                                    pts.Add(new GeoPoint((double)v.X * _unit, (double)v.Y * _unit));
                                    bulges.Add(0);
                                }
                            }
                            if (pts.Count >= 2)
                            {
                                BuildFromVertices(outShapes, pts, bulges, pe.IsClosed, layer, color);
                            }
                        }
                    }
                }

                if (path.Entities != null)
                {
                    foreach (Entity be in path.Entities)
                    {
                        Emit(be, outShapes, 1);
                    }
                }
            }
        }

        /// <summary>尺寸标注没有匿名块时的兜底：尺寸线 + 两条界线。</summary>
        private void AddDimensionFallback(List<GeoShape> outShapes, Dimension dim)
        {
            string layer = LayerName(dim);
            Color color = ResolveColor(dim);
            GeoPoint def = P(dim.DefinitionPoint);
            GeoPoint text = P(dim.TextMiddlePoint);
            if (Dist(def, text) > 1e-6)
            {
                outShapes.Add(new LineShape
                {
                    Id = NextId("L"), Layer = layer, Color = color, Start = def, End = text
                });
            }
        }

        private void AddQuad(List<GeoShape> outShapes, Entity e)
        {
            dynamic d = e;
            GeoPoint a = P(d.FirstCorner);
            GeoPoint b = P(d.SecondCorner);
            GeoPoint c = P(d.ThirdCorner);
            GeoPoint dd = P(d.FourthCorner);
            PolylineShape pl = new PolylineShape
            {
                Id = NextId("P"), Layer = LayerName(e), Color = ResolveColor(e)
            };
            pl.Points.Add(a);
            pl.Points.Add(b);
            pl.Points.Add(c);
            if (Dist(c, dd) > 1e-9)
            {
                pl.Points.Add(dd);
            }
            pl.Points.Add(a);
            outShapes.Add(pl);
        }

        private void AddInfiniteLine(List<GeoShape> outShapes, Entity e)
        {
            dynamic d = e;
            GeoPoint p0;
            GeoPoint dir;
            Ray ray = e as Ray;
            if (ray != null)
            {
                p0 = P(ray.StartPoint);
                dir = new GeoPoint((double)ray.Direction.X, (double)ray.Direction.Y);
            }
            else
            {
                XLine xl = (XLine)e;
                p0 = P(xl.FirstPoint);
                dir = new GeoPoint((double)xl.Direction.X, (double)xl.Direction.Y);
            }
            double len = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
            if (len < 1e-12)
            {
                return;
            }
            double reach = 4000.0;
            double ux = dir.X / len * reach;
            double uy = dir.Y / len * reach;
            outShapes.Add(new LineShape
            {
                Id = NextId("L"), Layer = LayerName(e), Color = ResolveColor(e),
                Start = new GeoPoint(p0.X - ux, p0.Y - uy),
                End = new GeoPoint(p0.X + ux, p0.Y + uy)
            });
        }

        /// <summary>文字用一条基线表示：CAD 里文字对加工路径没有贡献，但留空会让图看着缺块。</summary>
        private void AddTextMark(List<GeoShape> outShapes, Entity e)
        {
            string content = null;
            double height = 2.5 * _unit;
            GeoPoint at;
            double rot = 0;

            TextEntity t = e as TextEntity;
            if (t != null)
            {
                content = t.Value;
                height = t.Height * _unit;
                at = P(t.InsertPoint);
                rot = t.Rotation * 180.0 / Math.PI;
            }
            else
            {
                MText m = e as MText;
                if (m != null)
                {
                    content = m.PlainText;
                    height = m.Height * _unit;
                    at = P(m.InsertPoint);
                    rot = m.Rotation * 180.0 / Math.PI;
                }
                else
                {
                    AttributeDefinition ad = (AttributeDefinition)e;
                    content = ad.Value;
                    height = ad.Height * _unit;
                    at = P(ad.InsertPoint);
                    rot = ad.Rotation * 180.0 / Math.PI;
                }
            }

            if (height <= 0)
            {
                height = 2.5 * _unit;
            }
            int chars = string.IsNullOrEmpty(content) ? 1 : Math.Min(content.Length, 60);
            double width = height * 0.62 * chars;
            double rad = rot * Math.PI / 180.0;
            double ux = Math.Cos(rad) * width;
            double uy = Math.Sin(rad) * width;
            outShapes.Add(new LineShape
            {
                Id = NextId("L"), Layer = LayerName(e), Color = ResolveColor(e),
                Start = new GeoPoint(at.X, at.Y - height * 0.25),
                End = new GeoPoint(at.X + ux, at.Y + uy - height * 0.25)
            });
        }

        private void AddBoxMarker(List<GeoShape> outShapes, Entity e)
        {
            dynamic d = e;
            GeoPoint at = P(d.InsertionPoint);
            double size = 8.0;
            Shape sh = e as Shape;
            if (sh != null && sh.Size > 0)
            {
                size = sh.Size * _unit;
            }
            PolylineShape pl = new PolylineShape
            {
                Id = NextId("P"), Layer = LayerName(e), Color = ResolveColor(e)
            };
            double w = Math.Max(size * 4, 4.0);
            double h = Math.Max(size, 2.0);
            pl.Points.Add(at);
            pl.Points.Add(new GeoPoint(at.X + w, at.Y));
            pl.Points.Add(new GeoPoint(at.X + w, at.Y + h));
            pl.Points.Add(new GeoPoint(at.X, at.Y + h));
            pl.Points.Add(at);
            outShapes.Add(pl);
        }

        private void AddUnderlayBox(List<GeoShape> outShapes, Entity e)
        {
            dynamic d = e;
            try
            {
                GeoPoint at = P(d.InsertionPoint);
                double w = 100.0;
                double h = 100.0;
                try
                {
                    w = (double)d.Size.X * _unit;
                    h = (double)d.Size.Y * _unit;
                }
                catch
                {
                }
                PolylineShape pl = new PolylineShape
                {
                    Id = NextId("P"), Layer = LayerName(e), Color = ResolveColor(e)
                };
                pl.Points.Add(at);
                pl.Points.Add(new GeoPoint(at.X + w, at.Y));
                pl.Points.Add(new GeoPoint(at.X + w, at.Y + h));
                pl.Points.Add(new GeoPoint(at.X, at.Y + h));
                pl.Points.Add(at);
                outShapes.Add(pl);
            }
            catch
            {
                CountSkipped(e);
            }
        }

        /// <summary>块引用：块内实体按 插入点/比例/旋转 变换后并入，支持行列阵列，嵌套最多 4 层。</summary>
        private void ExpandInsert(Insert ins, List<GeoShape> outShapes, int depth)
        {
            if (depth >= 4 || ins.Block == null)
            {
                CountSkipped(ins);
                return;
            }

            List<GeoShape> temp = new List<GeoShape>();
            foreach (Entity be in ins.Block.Entities)
            {
                Emit(be, temp, depth + 1);
            }
            if (temp.Count == 0)
            {
                return;
            }

            double sx = Math.Abs(ins.XScale) < 1e-12 ? 1 : ins.XScale;
            double sy = Math.Abs(ins.YScale) < 1e-12 ? sx : ins.YScale;
            // ACadSharp 的 Insert.Rotation 是弧度
            double rot = ins.Rotation * 180.0 / Math.PI;
            double rad = rot * Math.PI / 180;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);

            int cols = Math.Max(1, (int)ins.ColumnCount);
            int rows = Math.Max(1, (int)ins.RowCount);
            if (cols * rows > 1)
            {
                ArrayInsertCount++;
            }
            InsertCount += cols * rows;
            for (int c = 0; c < cols; c++)
            {
                for (int r = 0; r < rows; r++)
                {
                    double lx = c * ins.ColumnSpacing;
                    double ly = r * ins.RowSpacing;
                    double ox = lx * cos - ly * sin;
                    double oy = lx * sin + ly * cos;
                    List<GeoShape> copy = CloneShapes(temp);
                    ShapeTransform.Apply(copy, ins.InsertPoint.X + ox, ins.InsertPoint.Y + oy, sx, sy, rot);
                    // 只有顶层块引用才登记还原信息：内层嵌套的坐标已是外层变换后的复合结果，
                    // 单独逆变换会得到错误的块定义，因此嵌套层一律按散实体写出。
                    BlockRef reference = depth == 0
                        ? new BlockRef
                        {
                            Name = ins.Block.Name,
                            Tx = ins.InsertPoint.X + ox,
                            Ty = ins.InsertPoint.Y + oy,
                            Sx = sx,
                            Sy = sy,
                            Rot = rot,
                            Count = copy.Count
                        }
                        : null;
                    for (int k = 0; k < copy.Count; k++)
                    {
                        copy[k].Block = reference;
                    }
                    outShapes.AddRange(copy);
                }
            }
        }

        // ---------------- 曲线采样 ----------------

        private void AddSpline(List<GeoShape> outShapes, Spline sp)
        {
            List<GeoPoint> ctrl = new List<GeoPoint>();
            if (sp.ControlPoints != null)
            {
                foreach (var cp in sp.ControlPoints)
                {
                    ctrl.Add(P(cp));
                }
            }
            int degree = Math.Max(1, Math.Min(9, sp.Degree));
            if (ctrl.Count < degree + 1)
            {
                return;
            }

            List<double> knots = new List<double>();
            if (sp.Knots != null)
            {
                foreach (double k in sp.Knots)
                {
                    knots.Add(k);
                }
            }
            if (knots.Count < ctrl.Count + degree + 1)
            {
                // 缺节点向量时退化为均匀参数
                knots.Clear();
                int n = ctrl.Count;
                int total = n + degree + 1;
                for (int i = 0; i < total; i++)
                {
                    if (i <= degree)
                    {
                        knots.Add(0);
                    }
                    else if (i >= n)
                    {
                        knots.Add(1);
                    }
                    else
                    {
                        knots.Add((double)(i - degree) / (n - degree));
                    }
                }
            }

            List<double> weights = null;
            if (sp.Weights != null && sp.Weights.Count == ctrl.Count)
            {
                weights = new List<double>();
                foreach (double w in sp.Weights)
                {
                    weights.Add(w);
                }
            }

            double t0 = knots[degree];
            double t1 = knots[ctrl.Count];
            if (t1 <= t0)
            {
                return;
            }

            int samples = Math.Min(400, Math.Max(32, ctrl.Count * 16));
            PolylineShape pl = new PolylineShape
            {
                Id = NextId("P"),
                Layer = LayerName(sp),
                Color = ResolveColor(sp)
            };
            for (int s = 0; s <= samples; s++)
            {
                double t = t0 + (t1 - t0) * s / samples;
                GeoPoint p = DeBoor(degree, knots, ctrl, weights, t, t0, t1);
                if (pl.Points.Count == 0 || Dist(pl.Points[pl.Points.Count - 1], p) > 1e-6)
                {
                    pl.Points.Add(p);
                }
            }
            if (sp.IsClosed && pl.Points.Count > 2)
            {
                pl.Points.Add(pl.Points[0]);
            }
            if (pl.Points.Count >= 2)
            {
                outShapes.Add(pl);
            }
        }

        private void AddEllipse(List<GeoShape> outShapes, Ellipse el)
        {
            GeoPoint c = P(el.Center);
            double ax = el.MajorAxisEndPoint.X * _unit;
            double ay = el.MajorAxisEndPoint.Y * _unit;
            double major = Math.Sqrt(ax * ax + ay * ay);
            if (major < 1e-9)
            {
                return;
            }
            double ratio = el.RadiusRatio <= 0 ? 1 : el.RadiusRatio;
            double t1 = el.StartParameter;
            double t2 = el.EndParameter;
            if (el.IsFullEllipse)
            {
                t1 = 0;
                t2 = 2 * Math.PI;
            }
            if (t2 <= t1)
            {
                t2 += 2 * Math.PI;
            }
            bool closed = Math.Abs((t2 - t1) - 2 * Math.PI) < 1e-6;

            double bx = -ay * ratio;
            double by = ax * ratio;

            int samples = Math.Min(360, Math.Max(48, (int)(Math.Abs(t2 - t1) / (2 * Math.PI) * 96)));
            PolylineShape pl = new PolylineShape
            {
                Id = NextId("P"),
                Layer = LayerName(el),
                Color = ResolveColor(el)
            };
            for (int s = 0; s <= samples; s++)
            {
                double t = t1 + (t2 - t1) * s / samples;
                double px = c.X + ax * Math.Cos(t) + bx * Math.Sin(t);
                double py = c.Y + ay * Math.Cos(t) + by * Math.Sin(t);
                if (pl.Points.Count == 0 || Dist(pl.Points[pl.Points.Count - 1], new GeoPoint(px, py)) > 1e-6)
                {
                    pl.Points.Add(new GeoPoint(px, py));
                }
            }
            if (closed && pl.Points.Count > 2)
            {
                pl.Points.Add(pl.Points[0]);
            }
            if (pl.Points.Count >= 2)
            {
                outShapes.Add(pl);
            }
        }

        private static GeoPoint DeBoor(int degree, List<double> knots, List<GeoPoint> ctrl,
            List<double> weights, double t, double t0, double t1)
        {
            int n = ctrl.Count - 1;
            if (t <= t0)
            {
                return ctrl[0];
            }
            if (t >= t1)
            {
                return ctrl[n];
            }

            int k = degree;
            for (int i = degree; i <= n; i++)
            {
                double lo = knots[i];
                double hi = knots[i + 1];
                if (t >= lo && t < hi)
                {
                    k = i;
                    break;
                }
            }

            int count = degree + 1;
            double[] wx = new double[count];
            double[] wy = new double[count];
            double[] ww = new double[count];
            for (int j = 0; j < count; j++)
            {
                int idx = Math.Max(0, Math.Min(n, j + k - degree));
                double w = weights != null && idx < weights.Count && weights[idx] > 1e-12 ? weights[idx] : 1.0;
                wx[j] = ctrl[idx].X * w;
                wy[j] = ctrl[idx].Y * w;
                ww[j] = w;
            }
            for (int r = 1; r <= degree; r++)
            {
                for (int j = degree; j >= r; j--)
                {
                    int idx = j + k - degree;
                    double denom = knots[idx + degree - r + 1] - knots[idx];
                    double a = denom > 1e-12 ? (t - knots[idx]) / denom : 0;
                    wx[j] = (1 - a) * wx[j - 1] + a * wx[j];
                    wy[j] = (1 - a) * wy[j - 1] + a * wy[j];
                    ww[j] = (1 - a) * ww[j - 1] + a * ww[j];
                }
            }
            double den = Math.Abs(ww[degree]) > 1e-12 ? ww[degree] : 1.0;
            return new GeoPoint(wx[degree] / den, wy[degree] / den);
        }

        /// <summary>把顶点序列拆成直线折线段与带凸度的圆弧段（与 DXF 链路同一规则）。</summary>
        private void BuildFromVertices(List<GeoShape> outShapes, List<GeoPoint> pts, List<double> bulges,
            bool closed, string layer, Color color)
        {
            int segCount = closed ? pts.Count : pts.Count - 1;
            List<GeoPoint> run = new List<GeoPoint>();
            run.Add(pts[0]);
            for (int i = 0; i < segCount; i++)
            {
                GeoPoint p1 = pts[i];
                GeoPoint p2 = pts[(i + 1) % pts.Count];
                double b = i < bulges.Count ? bulges[i] : 0;
                if (Math.Abs(b) < 1e-9)
                {
                    run.Add(p2);
                    continue;
                }
                if (run.Count >= 2)
                {
                    EmitPolyline(outShapes, run, layer, color);
                }
                ArcShape arc = ArcFromBulge(p1, p2, b);
                if (arc != null)
                {
                    arc.Id = NextId("A");
                    arc.Layer = layer;
                    arc.Color = color;
                    outShapes.Add(arc);
                }
                run = new List<GeoPoint>();
                run.Add(p2);
            }
            if (run.Count >= 2)
            {
                EmitPolyline(outShapes, run, layer, color);
            }
        }

        private void EmitPolyline(List<GeoShape> outShapes, List<GeoPoint> pts, string layer, Color color)
        {
            PolylineShape pl = new PolylineShape { Id = NextId("P"), Layer = layer, Color = color };
            pl.Points.AddRange(pts);
            outShapes.Add(pl);
        }

        private static ArcShape ArcFromBulge(GeoPoint p1, GeoPoint p2, double bulge)
        {
            double theta = 4 * Math.Atan(bulge);
            double dx = p2.X - p1.X;
            double dy = p2.Y - p1.Y;
            double chord = Math.Sqrt(dx * dx + dy * dy);
            if (chord < 1e-9 || Math.Abs(theta) < 1e-9)
            {
                return null;
            }
            double r = chord / (2 * Math.Sin(Math.Abs(theta) / 2));
            double t = (chord / 2) / Math.Tan(theta / 2);
            double mx = (p1.X + p2.X) / 2;
            double my = (p1.Y + p2.Y) / 2;
            double nx = -dy / chord;
            double ny = dx / chord;
            double cx = mx + nx * t;
            double cy = my + ny * t;
            double a1 = Math.Atan2(p1.Y - cy, p1.X - cx) * 180 / Math.PI;
            double sweep = Math.Abs(theta) * 180 / Math.PI;
            double start = theta > 0 ? a1 : a1 - sweep;
            start = ShapeTransform.Norm360(start);
            return new ArcShape
            {
                Center = new GeoPoint(cx, cy),
                Radius = r,
                StartAngle = start,
                EndAngle = start + sweep
            };
        }

        // ---------------- 单位、颜色、工具 ----------------

        private static double UnitScale(int units)
        {
            switch (units)
            {
                case 1: return 25.4;
                case 2: return 304.8;
                case 4: return 1.0;
                case 5: return 10.0;
                case 6: return 1000.0;
                default: return 1.0;
            }
        }

        private string LayerName(Entity e)
        {
            if (e.Layer != null && !string.IsNullOrEmpty(e.Layer.Name))
            {
                return e.Layer.Name;
            }
            return "0";
        }

        private Color ResolveColor(Entity e)
        {
            AcColor c = e.Color;
            if (c.IsTrueColor)
            {
                int rgb = (int)c.TrueColor;
                return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            }
            if (c.IsByLayer || c.IsByBlock)
            {
                return LayerColor(e.Layer);
            }
            return AciToColor(c.Index);
        }

        private Color LayerColor(Layer layer)
        {
            if (layer == null)
            {
                return Color.FromArgb(30, 30, 30);
            }
            AcColor c;
            if (!string.IsNullOrEmpty(layer.Name) && _layerColors.TryGetValue(layer.Name, out c))
            {
                if (c.IsTrueColor)
                {
                    int rgb = (int)c.TrueColor;
                    return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
                }
                if (!c.IsByLayer && !c.IsByBlock)
                {
                    return AciToColor(c.Index);
                }
            }
            return Color.FromArgb(30, 30, 30);
        }

        public static Color AciToColor(int aci)
        {
            switch (aci)
            {
                case 1: return Color.FromArgb(200, 40, 40);
                case 2: return Color.FromArgb(190, 160, 20);
                case 3: return Color.FromArgb(40, 140, 60);
                case 4: return Color.FromArgb(40, 150, 160);
                case 5: return Color.FromArgb(40, 80, 190);
                case 6: return Color.FromArgb(160, 50, 160);
                case 8: return Color.Gray;
                case 9: return Color.FromArgb(170, 170, 170);
                default: return Color.FromArgb(30, 30, 30);
            }
        }

        private GeoPoint P(dynamic v)
        {
            return new GeoPoint((double)v.X * _unit, (double)v.Y * _unit);
        }

        private List<GeoShape> CloneShapes(List<GeoShape> src)
        {
            List<GeoShape> dst = new List<GeoShape>();
            foreach (GeoShape s in src)
            {
                if (s.Type == ShapeType.Line)
                {
                    LineShape l = (LineShape)s;
                    dst.Add(new LineShape { Id = l.Id, Layer = l.Layer, Color = l.Color, Start = l.Start, End = l.End });
                }
                else if (s.Type == ShapeType.Circle)
                {
                    CircleShape c = (CircleShape)s;
                    dst.Add(new CircleShape { Id = c.Id, Layer = c.Layer, Color = c.Color, Center = c.Center, Radius = c.Radius });
                }
                else if (s.Type == ShapeType.Arc)
                {
                    ArcShape a = (ArcShape)s;
                    dst.Add(new ArcShape
                    {
                        Id = a.Id, Layer = a.Layer, Color = a.Color, Center = a.Center,
                        Radius = a.Radius, StartAngle = a.StartAngle, EndAngle = a.EndAngle
                    });
                }
                else if (s.Type == ShapeType.Rectangle)
                {
                    RectangleShape r = (RectangleShape)s;
                    dst.Add(new RectangleShape { Id = r.Id, Layer = r.Layer, Color = r.Color, Corner1 = r.Corner1, Corner2 = r.Corner2 });
                }
                else
                {
                    PolylineShape p = (PolylineShape)s;
                    PolylineShape q = new PolylineShape { Id = p.Id, Layer = p.Layer, Color = p.Color };
                    q.Points.AddRange(p.Points);
                    dst.Add(q);
                }
            }
            return dst;
        }

        private string NextId(string prefix)
        {
            _seq++;
            return prefix + _seq.ToString();
        }

        private static double Dist(GeoPoint a, GeoPoint b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>从 DWG 文件头读出六字节版本标记（AC1015 / AC1032 等），无需真正解析。</summary>
        private static string ReadVersionTag(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    byte[] buf = new byte[6];
                    if (fs.Read(buf, 0, 6) != 6)
                    {
                        return null;
                    }
                    return Encoding.ASCII.GetString(buf);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
