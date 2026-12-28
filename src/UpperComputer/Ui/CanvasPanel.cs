using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services;

namespace UpperComputer.Ui
{
    public enum ToolMode
    {
        Select,
        Line,
        Rectangle,
        Circle,
        Arc,
        Polyline,
        Star,
        Freehand
    }

    /// <summary>
    /// 双缓冲绘图画布：图元绘制、鼠标交互绘制、选取与删除、缩放与平移。
    /// 所有图元坐标均为机床坐标（Y 向上），显示时经 CoordinateMapper 映射到像素。
    /// </summary>
    public class CanvasPanel : Panel
    {
        public List<GeoShape> Shapes { get; } = new List<GeoShape>();

        private CoordinateMapper _mapper = new CoordinateMapper(new MapConfig());
        private bool _stageFlipsY = true;

        /// <summary>
        /// The pixel mapping. The canvas draws +Y downwards whatever the config says, turning a Y-up
        /// mapper over without moving any drawing point.
        /// </summary>
        public CoordinateMapper Mapper
        {
            get { return _mapper; }
            set
            {
                _mapper = value ?? new CoordinateMapper(new MapConfig());
                AdoptMapper();
                Invalidate();
            }
        }

        // The planning pane's overlay, drawn over the shapes; fitting the view takes the stage in.
        private PathOverlay _planOverlay;

        /// <summary>
        /// Whether the stage's +Y lies where the drawing's -Y does, so an unplanned drawing is shown
        /// the stage's way up already; a plan decides this itself through its mapping.
        /// </summary>
        public bool StageFlipsY
        {
            get { return _stageFlipsY; }
            set
            {
                _stageFlipsY = value;
                ShowStageFrame(true);
                Invalidate();
            }
        }

        /// <summary>
        /// The frame the scale reads: the plan's drawing-to-machine map, so the axes cross at the machine
        /// origin and the ticks agree with the limit frames and the tool; without a plan only the stage's
        /// way up.
        /// </summary>
        private Affine2D ScaleFrame()
        {
            MotionPlan plan = _planOverlay != null ? _planOverlay.Plan : null;
            WorkspaceTransform transform = plan != null ? plan.Transform : null;
            if (transform != null)
            {
                return Affine2D.FromPointMap(transform.TransformPoint);
            }
            return _stageFlipsY ? Affine2D.MirrorY : Affine2D.Identity;
        }

        /// <summary>
        /// Puts the drawing into the frame the scale reads, keeping the drawing point at the view centre
        /// where it is, so a new plan moves the stage frame and not the drawing under the cursor.
        /// </summary>
        private void ShowStageFrame(bool keepDrawingInPlace)
        {
            GeoPoint held = keepDrawingInPlace && Width > 0 && Height > 0
                ? _mapper.PixelToMachine(new GeoPoint(Width / 2.0, Height / 2.0))
                : null;
            _mapper.Config.Model = ScaleFrame();
            if (held != null)
            {
                CentreViewOn(_mapper.DrawingToView(held));
            }
        }

        // A mapper from elsewhere brings its own idea of which way +Y points; the canvas answers that
        // itself, and the stage frame takes the place of whatever model it carried.
        private void AdoptMapper()
        {
            _mapper.Config.YFlip = false;
            ShowStageFrame(false);
        }

        private void CentreViewOn(GeoPoint view)
        {
            Mapper.Config.OriginX = Width / 2.0 - view.X * Mapper.Config.Scale;
            Mapper.Config.OriginY = Height / 2.0 - view.Y * Mapper.Config.Scale;
        }

        public void SetPlanOverlay(PathOverlay overlay)
        {
            if (_planOverlay != null)
            {
                _planOverlay.Changed -= PlanOverlayChanged;
            }
            _planOverlay = overlay;
            if (_planOverlay != null)
            {
                _planOverlay.Changed += PlanOverlayChanged;
            }
            ShowStageFrame(true);
            Invalidate();
        }

        private void PlanOverlayChanged()
        {
            ShowStageFrame(true);
            Invalidate();
        }

        public bool ShowGrid { get; set; }

        /// <summary>是否绘制坐标轴（X/Y 轴、箭头、原点标记）。</summary>
        public bool ShowAxes { get; set; }

        /// <summary>是否在光标旁实时显示机床坐标读数。</summary>
        public bool ShowMouseReadout { get; set; }

        public bool SnapToGrid { get; set; }

        public double GridStepMm { get; set; }

        public event Action SelectionChanged;

        public event Action ShapesChanged;

        public event Action<string> HintChanged;

        /// <summary>绘制过程中的几何关系提示（吸附、共线、相切），空串表示无提示。</summary>
        public event Action<string> NoticeChanged;

        private ToolMode _tool = ToolMode.Select;
        private GeoShape _selected;
        private bool _dragging;
        private Point _dragStartPx;
        private GeoPoint _dragStartMm;
        private GeoPoint _dragCurMm;
        private bool _panning;
        private Point _panLastPx;
        private readonly List<GeoPoint> _polyPoints = new List<GeoPoint>();
        private readonly List<GeoPoint> _arcPoints = new List<GeoPoint>();
        private readonly List<GeoPoint> _freehandPoints = new List<GeoPoint>();
        private readonly List<List<GeoShape>> _undo = new List<List<GeoShape>>();
        private int _seq;
        private bool _hasSnap;
        private GeoPoint _snapMm;
        private string _notice = string.Empty;
        private Point _cursorPx;
        private bool _mouseInside;
        private bool _selectArmed;
        private Point _selectDownPx;
        private GeoShape _pendingSelect;

        private static readonly Font AxisFont = new Font("Consolas", 9f);
        private static readonly Font TickFont = new Font("Consolas", 7.5f);
        private static readonly Font ReadoutFont = new Font("Consolas", 9f);

        private const int NoticeHoldTicks = 30;
        private int _noticeHoldTicks;

        public CanvasPanel()
        {
            DoubleBuffered = true;
            BackColor = Color.White;
            ResizeRedraw = true;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            Mapper = new CoordinateMapper(new MapConfig());
            ShowGrid = true;
            ShowAxes = true;
            ShowMouseReadout = true;
            SnapToGrid = true;
            GridStepMm = 1.0;
        }

        public ToolMode Tool
        {
            get { return _tool; }
            set
            {
                _tool = value;
                CancelCurrent();
                Cursor = value == ToolMode.Select ? Cursors.Default : Cursors.Cross;
                RaiseHint();
                Invalidate();
            }
        }

        public GeoShape Selected
        {
            get { return _selected; }
        }

        /// <summary>当前几何关系提示文本，无提示时为空串。</summary>
        public string Notice
        {
            get { return _notice; }
        }

        public bool CanUndo
        {
            get { return _undo.Count > 0; }
        }

        public void RefreshShapes()
        {
            Invalidate();
        }

        public void SetShapes(IEnumerable<GeoShape> shapes)
        {
            PushUndo();
            ReplaceShapes(shapes);
        }

        /// <summary>Replaces all shapes and clears undo history.</summary>
        public void ResetDocument(IEnumerable<GeoShape> shapes)
        {
            CancelCurrent();
            _undo.Clear();
            ReplaceShapes(shapes);
        }

        private void ReplaceShapes(IEnumerable<GeoShape> shapes)
        {
            Shapes.Clear();
            if (shapes != null)
            {
                Shapes.AddRange(shapes);
            }
            _selected = null;
            _seq = Shapes.Count;
            Invalidate();
            RaiseShapesChanged();
            RaiseSelectionChanged();
        }

        public void ClearAll()
        {
            if (Shapes.Count == 0)
            {
                return;
            }
            PushUndo();
            Shapes.Clear();
            _selected = null;
            Invalidate();
            RaiseShapesChanged();
            RaiseSelectionChanged();
        }

        public void DeleteSelected()
        {
            if (_selected == null)
            {
                return;
            }
            PushUndo();
            Shapes.Remove(_selected);
            _selected = null;
            Invalidate();
            RaiseShapesChanged();
            RaiseSelectionChanged();
        }

        public void Undo()
        {
            if (_undo.Count == 0)
            {
                return;
            }
            List<GeoShape> last = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            Shapes.Clear();
            Shapes.AddRange(last);
            _selected = null;
            Invalidate();
            RaiseShapesChanged();
            RaiseSelectionChanged();
        }

        public void CancelCurrent()
        {
            bool dirty = _dragging || _polyPoints.Count > 0 || _arcPoints.Count > 0 || _freehandPoints.Count > 0;
            _dragging = false;
            _polyPoints.Clear();
            _arcPoints.Clear();
            _freehandPoints.Clear();
            ClearNotice();
            if (dirty)
            {
                Invalidate();
            }
        }

        public void Zoom(double factor)
        {
            Point center = new Point(Width / 2, Height / 2);
            ZoomAt(center, factor);
        }

        /// <summary>把指定的机器坐标放到视图正中，并设定比例（px/mm）。验收截图和演示定位用。</summary>
        public void SetView(double cx, double cy, double scale)
        {
            Mapper.Config.Scale = Math.Max(0.001, Math.Min(scale, 500));
            CentreViewOn(new GeoPoint(cx, cy));
            RefreshSnapAfterViewChange();
            Invalidate();
        }

        /// <summary>
        /// Fits the drawing into the view, the stage on an empty canvas, so the limit frames are in sight
        /// from the start; with neither it restores the default view.
        /// </summary>
        public void FitToView()
        {
            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;
            bool any = false;
            // The bounds are taken in the frame the scale reads, so a drawing turned on the stage still fits.
            foreach (GeoShape s in Shapes)
            {
                double l, b, r, t;
                GeometryAdvisor.GetBounds(s, out l, out b, out r, out t);
                IncludeInView(l, b, ref minX, ref minY, ref maxX, ref maxY);
                IncludeInView(r, b, ref minX, ref minY, ref maxX, ref maxY);
                IncludeInView(r, t, ref minX, ref minY, ref maxX, ref maxY);
                IncludeInView(l, t, ref minX, ref minY, ref maxX, ref maxY);
                any = true;
            }
            if (!any)
            {
                double sxMin, syMin, sxMax, syMax;
                if (_planOverlay == null || !_planOverlay.TryGetStageBounds(out sxMin, out syMin, out sxMax, out syMax))
                {
                    ResetView();
                    return;
                }
                minX = sxMin;
                minY = syMin;
                maxX = sxMax;
                maxY = syMax;
            }
            double w = Math.Max(maxX - minX, 1e-6);
            double h = Math.Max(maxY - minY, 1e-6);
            double margin = 40.0;
            double availW = Math.Max(Width - margin * 2, 50);
            double availH = Math.Max(Height - margin * 2, 50);
            double scale = Math.Min(availW / w, availH / h);
            // 下限放到 0.001 px/mm：真实工厂图纸常有上万毫米跨度，钳在 0.05 会只显示中间一小块
            scale = Math.Max(0.001, Math.Min(scale, 500));
            Mapper.Config.Scale = scale;
            CentreViewOn(new GeoPoint((minX + maxX) / 2.0, (minY + maxY) / 2.0));
            RefreshSnapAfterViewChange();
            Invalidate();
        }

        private void IncludeInView(double x, double y, ref double minX, ref double minY, ref double maxX, ref double maxY)
        {
            GeoPoint v = Mapper.DrawingToView(new GeoPoint(x, y));
            minX = Math.Min(minX, v.X);
            minY = Math.Min(minY, v.Y);
            maxX = Math.Max(maxX, v.X);
            maxY = Math.Max(maxY, v.Y);
        }

        public void ResetView()
        {
            Mapper.Config.Scale = 10;
            Mapper.Config.OriginX = 80;
            Mapper.Config.OriginY = Math.Max(Height - 80, 120);
            RefreshSnapAfterViewChange();
            Invalidate();
        }

        private void ZoomAt(Point px, double factor)
        {
            GeoPoint before = Mapper.PixelToView(new GeoPoint(px.X, px.Y));
            double s = Mapper.Config.Scale * factor;
            s = Math.Max(0.001, Math.Min(s, 500));
            Mapper.Config.Scale = s;
            Mapper.Config.OriginX = px.X - before.X * s;
            Mapper.Config.OriginY = px.Y - before.Y * s;
            RefreshSnapAfterViewChange();
            Invalidate();
        }

        private void PushUndo()
        {
            _undo.Add(new List<GeoShape>(Shapes));
            if (_undo.Count > 100)
            {
                _undo.RemoveAt(0);
            }
        }

        private void RaiseShapesChanged()
        {
            if (ShapesChanged != null)
            {
                ShapesChanged();
            }
        }

        private void RaiseSelectionChanged()
        {
            if (SelectionChanged != null)
            {
                SelectionChanged();
            }
        }

        private void RaiseHint()
        {
            if (HintChanged == null)
            {
                return;
            }
            switch (_tool)
            {
                case ToolMode.Line:
                    HintChanged("直线：按住左键从起点拖到终点");
                    break;
                case ToolMode.Rectangle:
                    HintChanged("矩形：按住左键从一角拖到对角，边自动平行于坐标轴");
                    break;
                case ToolMode.Circle:
                    HintChanged("圆：按住左键从圆心向外拖出半径，靠近相切时会自动吸附");
                    break;
                case ToolMode.Arc:
                    HintChanged("圆弧：依次点击起点、终点、弧上一点（三点定弧）");
                    break;
                case ToolMode.Polyline:
                    HintChanged("折线：逐点单击，右键或双击结束");
                    break;
                case ToolMode.Star:
                    HintChanged("星形：按住左键从中心向外拖出五角星大小与朝向");
                    break;
                case ToolMode.Freehand:
                    HintChanged("自由曲线：按住左键自由拖动绘制，松开结束");
                    break;
                default:
                    HintChanged("选择：单击图元选中，Delete 删除；滚轮缩放，中键平移");
                    break;
            }
        }

        // ---------------- 鼠标交互 ----------------

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();

            if (e.Button == MouseButtons.Middle)
            {
                _panning = true;
                _panLastPx = e.Location;
                Cursor = Cursors.SizeAll;
                return;
            }
            if (e.Button == MouseButtons.Right)
            {
                if (_tool == ToolMode.Polyline && _polyPoints.Count >= 2)
                {
                    FinishPolyline();
                }
                else
                {
                    CancelCurrent();
                }
                return;
            }
            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            GeoPoint m = ToMachine(e.Location);
            switch (_tool)
            {
                case ToolMode.Select:
                    // 左键先记录，松开时若没拖动才算点选，拖动则平移画布
                    _selectArmed = true;
                    _selectDownPx = e.Location;
                    _pendingSelect = HitTest(e.Location);
                    break;
                case ToolMode.Line:
                case ToolMode.Rectangle:
                case ToolMode.Circle:
                case ToolMode.Star:
                    _dragging = true;
                    _dragStartPx = e.Location;
                    _dragStartMm = m;
                    _dragCurMm = m;
                    break;
                case ToolMode.Freehand:
                {
                    GeoPoint exact = Mapper.PixelToMachine(new GeoPoint(e.X, e.Y));
                    _dragging = true;
                    _dragStartPx = e.Location;
                    _dragStartMm = exact;
                    _dragCurMm = exact;
                    _freehandPoints.Clear();
                    _freehandPoints.Add(exact);
                    Invalidate();
                    break;
                }
                case ToolMode.Arc:
                    _arcPoints.Add(m);
                    if (_arcPoints.Count == 3)
                    {
                        ArcShape arc = BuildArcFromThreePoints(_arcPoints[0], _arcPoints[1], _arcPoints[2]);
                        if (arc != null)
                        {
                            PushUndo();
                            AddShape(arc);
                        }
                        _arcPoints.Clear();
                    }
                    Invalidate();
                    break;
                case ToolMode.Polyline:
                    _polyPoints.Add(m);
                    Invalidate();
                    break;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_panning)
            {
                int dx = e.X - _panLastPx.X;
                int dy = e.Y - _panLastPx.Y;
                Mapper.Config.OriginX += dx;
                Mapper.Config.OriginY += dy;
                _panLastPx = e.Location;
                Invalidate();
                return;
            }

            _cursorPx = e.Location;
            if (!_mouseInside)
            {
                _mouseInside = true;
            }

            // 选择工具下按住左键拖动：超过 4 px 即转为平移画布（不改变选中）
            if (_selectArmed && e.Button == MouseButtons.Left)
            {
                int mx = e.X - _selectDownPx.X;
                int my = e.Y - _selectDownPx.Y;
                if (Math.Abs(mx) + Math.Abs(my) >= 4)
                {
                    _selectArmed = false;
                    _panning = true;
                    // 从当前位置开始累计，避免把已产生的位移重复加一次
                    _panLastPx = e.Location;
                    Cursor = Cursors.SizeAll;
                    return;
                }
            }

            bool snapChanged = UpdateAdvisor(e.Location);

            if (_tool == ToolMode.Freehand && _dragging)
            {
                double minStepMm = 3.0 / Math.Max(Mapper.PixelsPerDrawingMm, 1e-6);
                if (_freehandPoints.Count == 0 || Distance(_freehandPoints[_freehandPoints.Count - 1], _dragCurMm) >= minStepMm)
                {
                    _freehandPoints.Add(_dragCurMm);
                }
            }

            if (snapChanged || ShowMouseReadout || _dragging || _polyPoints.Count > 0 || _arcPoints.Count > 0)
            {
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _mouseInside = false;
            Invalidate();
        }

        /// <summary>Probe geometry snap against the exact cursor position before falling back to grid snap.</summary>
        private bool UpdateAdvisor(Point px)
        {
            bool prevHasSnap = _hasSnap;
            GeoPoint prevSnap = _snapMm;
            string prevNotice = _notice;

            if (_tool == ToolMode.Freehand)
            {
                _hasSnap = false;
                _dragCurMm = Mapper.PixelToMachine(new GeoPoint(px.X, px.Y));
                if (_noticeHoldTicks == 0)
                {
                    SetNotice(string.Empty);
                }
                return prevHasSnap || _notice != prevNotice;
            }

            GeoPoint exactMm;
            SnapResult snap = ProbeAt(px, out exactMm);

            if (snap.HasPoint)
            {
                _snapMm = snap.Point;
                _hasSnap = true;
                _dragCurMm = snap.Point;
                _noticeHoldTicks = 0;
                SetNotice(snap.Notice);
            }
            else
            {
                _hasSnap = false;
                _dragCurMm = ApplyGridSnap(exactMm);
                if (_noticeHoldTicks == 0)
                {
                    SetNotice(string.Empty);
                }
            }

            if (_tool == ToolMode.Circle && _dragging)
            {
                double r = Distance(_dragStartMm, _dragCurMm);
                string notice;
                double snapped;
                if (GeometryAdvisor.TryTangent(_dragStartMm, r, Shapes, SnapToleranceMm(), out snapped, out notice))
                {
                    _dragCurMm = PointAlong(_dragStartMm, _dragCurMm, snapped);
                    _hasSnap = false;
                    _noticeHoldTicks = 0;
                    SetNotice(notice);
                }
            }

            bool snapChanged = _hasSnap != prevHasSnap || _notice != prevNotice;
            if (!snapChanged && _hasSnap)
            {
                snapChanged = Math.Abs(_snapMm.X - prevSnap.X) > 1e-9 || Math.Abs(_snapMm.Y - prevSnap.Y) > 1e-9;
            }
            return snapChanged;
        }

        private void RefreshSnapAfterViewChange()
        {
            if (_mouseInside)
            {
                UpdateAdvisor(_cursorPx);
            }
            else if (_hasSnap)
            {
                ClearNotice();
            }
        }

        private static GeoPoint PointAlong(GeoPoint from, GeoPoint toward, double length)
        {
            double d = Distance(from, toward);
            if (d < 1e-9)
            {
                return toward;
            }
            double k = length / d;
            return new GeoPoint(from.X + (toward.X - from.X) * k, from.Y + (toward.Y - from.Y) * k);
        }

        private void SetNotice(string text)
        {
            if (_notice == text)
            {
                return;
            }
            _notice = text ?? string.Empty;
            if (NoticeChanged != null)
            {
                NoticeChanged(_notice);
            }
        }

        private void ClearNotice()
        {
            _hasSnap = false;
            SetNotice(string.Empty);
        }

        /// <summary>临时消息（操作结果、输入错误等）：画到右下提示牌上，由 <see cref="TickNotice"/> 到期清除。</summary>
        public void FlashNotice(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            _hasSnap = false;
            _noticeHoldTicks = NoticeHoldTicks;
            SetNotice(text);
            Invalidate();
        }

        /// <summary>由主窗体定时器驱动（100 ms 一次），倒数计满后自动清掉临时消息。</summary>
        public void TickNotice()
        {
            if (_noticeHoldTicks <= 0)
            {
                return;
            }
            _noticeHoldTicks--;
            if (_noticeHoldTicks == 0)
            {
                SetNotice(string.Empty);
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Middle && _panning)
            {
                _panning = false;
                Cursor = _tool == ToolMode.Select ? Cursors.Default : Cursors.Cross;
                return;
            }
            if (e.Button == MouseButtons.Left && _selectArmed)
            {
                _selectArmed = false;
                _selected = _pendingSelect;
                Invalidate();
                RaiseSelectionChanged();
                return;
            }
            if (e.Button == MouseButtons.Left && _panning)
            {
                _panning = false;
                Cursor = _tool == ToolMode.Select ? Cursors.Default : Cursors.Cross;
                return;
            }
            if (e.Button != MouseButtons.Left || !_dragging)
            {
                return;
            }

            _dragging = false;
            GeoPoint end = _tool == ToolMode.Freehand
                ? Mapper.PixelToMachine(new GeoPoint(e.X, e.Y))
                : ToMachine(e.Location);
            if (_tool == ToolMode.Line)
            {
                double d = Distance(_dragStartMm, end);
                if (d * Mapper.PixelsPerDrawingMm > 3)
                {
                    PushUndo();
                    AddShape(new LineShape
                    {
                        Id = NextId("L"),
                        Layer = "手工",
                        Color = Color.FromArgb(30, 30, 30),
                        Start = _dragStartMm,
                        End = end
                    });
                }
            }
            else if (_tool == ToolMode.Rectangle)
            {
                if (Math.Abs(end.X - _dragStartMm.X) * Mapper.PixelsPerDrawingMm > 3 &&
                    Math.Abs(end.Y - _dragStartMm.Y) * Mapper.PixelsPerDrawingMm > 3)
                {
                    PushUndo();
                    AddShape(new RectangleShape
                    {
                        Id = NextId("R"),
                        Layer = "手工",
                        Color = Color.FromArgb(30, 30, 30),
                        Corner1 = _dragStartMm,
                        Corner2 = end
                    });
                }
            }
            else if (_tool == ToolMode.Circle)
            {
                double r = Distance(_dragStartMm, end);
                string notice;
                double snapped;
                if (GeometryAdvisor.TryTangent(_dragStartMm, r, Shapes, 8.0 / Math.Max(Mapper.PixelsPerDrawingMm, 1e-6), out snapped, out notice))
                {
                    r = snapped;
                    SetNotice(notice);
                }
                if (r * Mapper.PixelsPerDrawingMm > 3)
                {
                    PushUndo();
                    AddShape(new CircleShape
                    {
                        Id = NextId("C"),
                        Layer = "手工",
                        Color = Color.FromArgb(30, 30, 30),
                        Center = _dragStartMm,
                        Radius = r
                    });
                }
            }
            else if (_tool == ToolMode.Star)
            {
                double outerR = Distance(_dragStartMm, end);
                if (outerR * Mapper.PixelsPerDrawingMm > 3)
                {
                    double startAngle = Math.Atan2(end.Y - _dragStartMm.Y, end.X - _dragStartMm.X);
                    PolylineShape star = ShapeBuilder.CreateStar(
                        _dragStartMm,
                        outerR,
                        outerR * ShapeBuilder.RegularPentagramInnerRatio,
                        ShapeBuilder.DefaultStarPoints,
                        startAngle,
                        "手工",
                        Color.FromArgb(30, 30, 30));
                    if (star != null)
                    {
                        star.Id = NextId("P");
                        PushUndo();
                        AddShape(star);
                    }
                }
            }
            else if (_tool == ToolMode.Freehand)
            {
                if (_freehandPoints.Count == 0 || Distance(_freehandPoints[_freehandPoints.Count - 1], end) > 1e-6)
                {
                    _freehandPoints.Add(end);
                }
                if (_freehandPoints.Count >= 2 && PathLength(_freehandPoints) * Mapper.PixelsPerDrawingMm > 3)
                {
                    double epsMm = 0.75 / Math.Max(Mapper.PixelsPerDrawingMm, 1e-6);
                    PushUndo();
                    PolylineShape pl = new PolylineShape
                    {
                        Id = NextId("P"),
                        Layer = "手工",
                        Color = Color.FromArgb(30, 30, 30)
                    };
                    pl.Points.AddRange(ShapeBuilder.SimplifyPolyline(_freehandPoints, epsMm));
                    AddShape(pl);
                }
                _freehandPoints.Clear();
            }
            ClearNotice();
            Invalidate();
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (_tool == ToolMode.Polyline && _polyPoints.Count >= 2)
            {
                FinishPolyline();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ZoomAt(e.Location, e.Delta > 0 ? 1.15 : 1 / 1.15);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                CancelCurrent();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>整体平移视图：dx/dy 为内容位移的像素量（正数表示内容向右/向下）。</summary>
        public void PanBy(int dx, int dy)
        {
            Mapper.Config.OriginX += dx;
            Mapper.Config.OriginY += dy;
            RefreshSnapAfterViewChange();
            Invalidate();
        }

        private void FinishPolyline()
        {
            if (_polyPoints.Count >= 2)
            {
                PushUndo();
                PolylineShape pl = new PolylineShape
                {
                    Id = NextId("P"),
                    Layer = "手工",
                    Color = Color.FromArgb(30, 30, 30)
                };
                pl.Points.AddRange(_polyPoints);
                AddShape(pl);
            }
            _polyPoints.Clear();
            ClearNotice();
            Invalidate();
        }

        private void AddShape(GeoShape shape)
        {
            Shapes.Add(shape);
            RaiseShapesChanged();
        }

        /// <summary>供坐标输入等"非鼠标"入口追加图元：统一补 Id、压栈、选中，并保证新图元在视野内。</summary>
        public void AddShapeCommand(GeoShape shape)
        {
            if (shape == null)
            {
                return;
            }
            PushUndo();
            shape.Id = NextId(PrefixOf(shape.Type));
            if (string.IsNullOrEmpty(shape.Layer))
            {
                shape.Layer = "输入";
            }
            Shapes.Add(shape);
            _selected = shape;
            EnsureVisible(shape);
            Invalidate();
            RaiseShapesChanged();
            RaiseSelectionChanged();
        }

        /// <summary>
        /// Adds a shape typed into the coordinate input: its numbers are in the frame the scale reads, so
        /// it is folded back into drawing coordinates first.
        /// </summary>
        public void AddShapeFromCoordinateInput(GeoShape shape)
        {
            List<GeoShape> folded = new List<GeoShape> { shape };
            ShapeSimilarity.Apply(folded, Mapper.Config.Model.Inverse);
            AddShapeCommand(folded[0]);
        }

        private static string PrefixOf(ShapeType type)
        {
            switch (type)
            {
                case ShapeType.Line: return "L";
                case ShapeType.Rectangle: return "R";
                case ShapeType.Circle: return "C";
                case ShapeType.Arc: return "A";
                default: return "P";
            }
        }

        /// <summary>新图元若落在画布可视区之外，自动适应窗口，避免"输入完看不见"。</summary>
        public void EnsureVisible(GeoShape shape)
        {
            double l, b, r, t;
            GeometryAdvisor.GetBounds(shape, out l, out b, out r, out t);
            GeoPoint p1 = Mapper.MachineToPixel(new GeoPoint(l, t));
            GeoPoint p2 = Mapper.MachineToPixel(new GeoPoint(r, b));
            double top = Math.Min(p1.Y, p2.Y);
            double bottom = Math.Max(p1.Y, p2.Y);
            if (p1.X < 8 || top < 8 || p2.X > Width - 8 || bottom > Height - 8)
            {
                FitToView();
            }
        }

        private string NextId(string prefix)
        {
            _seq++;
            return prefix + _seq.ToString();
        }

        private double SnapToleranceMm()
        {
            return 8.0 / Math.Max(Mapper.PixelsPerDrawingMm, 1e-6);
        }

        // The grid is drawn in the frame the scale reads, so the snap rounds the point there.
        private GeoPoint ApplyGridSnap(GeoPoint m)
        {
            if (SnapToGrid && GridStepMm > 0)
            {
                GeoPoint v = Mapper.DrawingToView(m);
                return Mapper.ViewToDrawing(new GeoPoint(
                    Math.Round(v.X / GridStepMm) * GridStepMm,
                    Math.Round(v.Y / GridStepMm) * GridStepMm));
            }
            return m;
        }

        private SnapResult ProbeAt(Point px, out GeoPoint exactMm)
        {
            exactMm = Mapper.PixelToMachine(new GeoPoint(px.X, px.Y));
            double tolMm = SnapToleranceMm();
            // The notices quote the line the point snaps to, in the numbers the scale shows.
            SnapResult snap = GeometryAdvisor.Probe(exactMm, Shapes, tolMm, Mapper.DrawingToView);

            if (_tool == ToolMode.Polyline && _polyPoints.Count >= 2)
            {
                double bestD = snap.HasPoint && snap.Kind == SnapKind.KeyPoint
                    ? Distance(exactMm, snap.Point)
                    : tolMm;
                GeoPoint best = null;
                for (int i = 0; i < _polyPoints.Count - 1; i++)
                {
                    double d = Distance(exactMm, _polyPoints[i]);
                    if (d <= bestD)
                    {
                        bestD = d;
                        best = _polyPoints[i];
                    }
                }
                if (best != null)
                {
                    snap = new SnapResult(new GeoPoint(best.X, best.Y))
                    {
                        HasPoint = true,
                        Kind = SnapKind.KeyPoint,
                        Notice = "吸附到当前折线的端点"
                    };
                }
            }
            return snap;
        }

        private GeoPoint ToMachine(Point px)
        {
            if (_tool != ToolMode.Select)
            {
                GeoPoint exactMm;
                SnapResult snap = ProbeAt(px, out exactMm);
                if (snap.HasPoint)
                {
                    return new GeoPoint(snap.Point.X, snap.Point.Y);
                }
                return ApplyGridSnap(exactMm);
            }
            return ApplyGridSnap(Mapper.PixelToMachine(new GeoPoint(px.X, px.Y)));
        }

        private static double Distance(GeoPoint a, GeoPoint b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static double PathLength(IList<GeoPoint> points)
        {
            double total = 0;
            for (int i = 0; i + 1 < points.Count; i++)
            {
                total += Distance(points[i], points[i + 1]);
            }
            return total;
        }

        private ArcShape BuildArcFromThreePoints(GeoPoint p1, GeoPoint p2, GeoPoint p3)
        {
            double ax = p1.X, ay = p1.Y;
            double bx = p2.X, by = p2.Y;
            double cx = p3.X, cy = p3.Y;
            double d = 2 * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by));
            if (Math.Abs(d) < 1e-9)
            {
                return null;
            }
            double ux = ((ax * ax + ay * ay) * (by - cy) + (bx * bx + by * by) * (cy - ay) + (cx * cx + cy * cy) * (ay - by)) / d;
            double uy = ((ax * ax + ay * ay) * (cx - bx) + (bx * bx + by * by) * (ax - cx) + (cx * cx + cy * cy) * (bx - ax)) / d;
            double r = Math.Sqrt((ax - ux) * (ax - ux) + (ay - uy) * (ay - uy));
            if (r * Mapper.PixelsPerDrawingMm < 3)
            {
                return null;
            }
            double a1 = Math.Atan2(ay - uy, ax - ux) * 180 / Math.PI;
            double a2 = Math.Atan2(by - uy, bx - ux) * 180 / Math.PI;
            double am = Math.Atan2(cy - uy, cx - ux) * 180 / Math.PI;
            double sweepCcw = Norm360(a2 - a1);
            bool ccw = Norm360(am - a1) < sweepCcw;
            double start;
            double end;
            if (ccw)
            {
                start = a1;
                end = a1 + sweepCcw;
            }
            else
            {
                start = a2;
                end = a1;
                if (end <= start)
                {
                    end += 360;
                }
            }
            return new ArcShape
            {
                Id = NextId("A"),
                Layer = "手工",
                Color = Color.FromArgb(30, 30, 30),
                Center = new GeoPoint(ux, uy),
                Radius = r,
                StartAngle = Norm360(start),
                EndAngle = Norm360(start) + Norm360(end - start)
            };
        }

        private static double Norm360(double a)
        {
            a = a % 360;
            if (a < 0)
            {
                a += 360;
            }
            return a;
        }

        // ---------------- 命中测试 ----------------

        private GeoShape HitTest(Point px)
        {
            double tolMm = 7.0 / Math.Max(Mapper.PixelsPerDrawingMm, 1e-6);
            GeoPoint m = Mapper.PixelToMachine(new GeoPoint(px.X, px.Y));
            GeoShape best = null;
            double bestD = double.MaxValue;
            for (int i = Shapes.Count - 1; i >= 0; i--)
            {
                double d = DistanceToShape(Shapes[i], m);
                if (d < tolMm && d < bestD)
                {
                    bestD = d;
                    best = Shapes[i];
                }
            }
            return best;
        }

        private double DistanceToShape(GeoShape shape, GeoPoint p)
        {
            switch (shape.Type)
            {
                case ShapeType.Line:
                {
                    LineShape l = (LineShape)shape;
                    return DistancePointSegment(p, l.Start, l.End);
                }
                case ShapeType.Circle:
                {
                    CircleShape c = (CircleShape)shape;
                    return Math.Abs(Distance(c.Center, p) - c.Radius);
                }
                case ShapeType.Arc:
                {
                    ArcShape a = (ArcShape)shape;
                    double ang = Math.Atan2(p.Y - a.Center.Y, p.X - a.Center.X) * 180 / Math.PI;
                    double rel = Norm360(ang - a.StartAngle);
                    double sweep = a.EndAngle - a.StartAngle;
                    if (sweep <= 0)
                    {
                        sweep += 360;
                    }
                    if (rel <= sweep)
                    {
                        return Math.Abs(Distance(a.Center, p) - a.Radius);
                    }
                    return Math.Min(Distance(p, PointOnArc(a, a.StartAngle)), Distance(p, PointOnArc(a, a.EndAngle)));
                }
                case ShapeType.Polyline:
                {
                    PolylineShape pl = (PolylineShape)shape;
                    double best = double.MaxValue;
                    for (int i = 0; i < pl.Points.Count - 1; i++)
                    {
                        best = Math.Min(best, DistancePointSegment(p, pl.Points[i], pl.Points[i + 1]));
                    }
                    if (pl.Points.Count == 1)
                    {
                        best = Distance(p, pl.Points[0]);
                    }
                    return best;
                }
                case ShapeType.Rectangle:
                {
                    return GeometryAdvisor.DistanceToShape(shape, p);
                }
            }
            return double.MaxValue;
        }

        private static GeoPoint PointOnArc(ArcShape a, double deg)
        {
            double rad = deg * Math.PI / 180;
            return new GeoPoint(a.Center.X + a.Radius * Math.Cos(rad), a.Center.Y + a.Radius * Math.Sin(rad));
        }

        private static double DistancePointSegment(GeoPoint p, GeoPoint a, GeoPoint b)
        {
            double vx = b.X - a.X;
            double vy = b.Y - a.Y;
            double wx = p.X - a.X;
            double wy = p.Y - a.Y;
            double len2 = vx * vx + vy * vy;
            if (len2 < 1e-12)
            {
                return Distance(p, a);
            }
            double t = (wx * vx + wy * vy) / len2;
            t = Math.Max(0, Math.Min(1, t));
            double px = a.X + t * vx;
            double py = a.Y + t * vy;
            return Math.Sqrt((p.X - px) * (p.X - px) + (p.Y - py) * (p.Y - py));
        }

        // ---------------- 绘制 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (ShowGrid)
            {
                DrawGrid(g);
            }
            if (ShowAxes)
            {
                DrawAxes(g);
            }
            foreach (GeoShape shape in Shapes)
            {
                DrawShape(g, shape, shape == _selected);
            }
            DrawPlanOverlay(g);
            DrawPreview(g);
            if (ShowMouseReadout && _mouseInside)
            {
                DrawMouseReadout(g);
            }
        }

        /// <summary>
        /// Draws the planning pane's overlay over the shapes. The scale frame is the plan's machine frame,
        /// so machine millimetres go straight to pixels.
        /// </summary>
        private void DrawPlanOverlay(Graphics g)
        {
            if (_planOverlay == null || _planOverlay.Plan == null || _planOverlay.Plan.Transform == null)
            {
                return;
            }
            CoordinateMapper mapper = Mapper;
            _planOverlay.Draw(
                g,
                new RectangleF(0f, 0f, Width, Height),
                (mx, my) =>
                {
                    GeoPoint px = mapper.ViewToPixel(new GeoPoint(mx, my));
                    return new PointF((float)px.X, (float)px.Y);
                });
        }

        /// <summary>坐标轴：X/Y 轴、箭头、原点 O 标记，以及随缩放自适应的刻度与刻度值。</summary>
        private void DrawAxes(Graphics g)
        {
            CoordinateMapper mapper = Mapper;
            GeoPoint origin = mapper.ViewToPixel(new GeoPoint(0, 0));
            float ox = (float)origin.X;
            float oy = (float)origin.Y;
            bool hasX = oy >= -1 && oy <= Height + 1;
            bool hasY = ox >= -1 && ox <= Width + 1;
            if (!hasX && !hasY)
            {
                return;
            }

            double step = NiceStep(58);
            GeoPoint lo = mapper.PixelToView(new GeoPoint(0, Height));
            GeoPoint hi = mapper.PixelToView(new GeoPoint(Width, 0));
            double xmin = Math.Min(lo.X, hi.X);
            double xmax = Math.Max(lo.X, hi.X);
            double ymin = Math.Min(lo.Y, hi.Y);
            double ymax = Math.Max(lo.Y, hi.Y);

            Color c = Color.FromArgb(110, 110, 110);
            Color tc = Color.FromArgb(130, 130, 130);
            using (Pen axis = new Pen(c, 1.6f))
            using (Pen thin = new Pen(c, 1f))
            using (Pen tick = new Pen(tc, 1f))
            using (Brush label = new SolidBrush(Color.FromArgb(80, 80, 80)))
            using (Brush tickLabel = new SolidBrush(tc))
            {
                if (hasX)
                {
                    g.DrawLine(axis, 0, oy, Width - 1, oy);
                    g.DrawLine(thin, Width - 1, oy, Width - 10, oy - 4.5f);
                    g.DrawLine(thin, Width - 1, oy, Width - 10, oy + 4.5f);
                    float ty = oy - 20;
                    if (ty < 2)
                    {
                        ty = oy + 5;
                    }
                    g.DrawString("X", AxisFont, label, Width - 22, ty);

                    // X 轴刻度：短线 + 数值，轴下方放不下就放上方
                    for (double v = Math.Ceiling(xmin / step) * step; v <= xmax + 1e-9; v += step)
                    {
                        if (Math.Abs(v) < step * 1e-6)
                        {
                            continue;
                        }
                        float px = (float)mapper.ViewToPixel(new GeoPoint(v, 0)).X;
                        g.DrawLine(tick, px, oy, px, oy - 5);
                        string s = FormatTick(v, step);
                        if (s.Length == 0)
                        {
                            continue;
                        }
                        SizeF sz = g.MeasureString(s, TickFont);
                        float y = oy + 5;
                        if (y + sz.Height > Height - 1)
                        {
                            y = oy - sz.Height - 5;
                        }
                        g.DrawString(s, TickFont, tickLabel, px - sz.Width / 2, y);
                    }
                }
                if (hasY)
                {
                    g.DrawLine(axis, ox, 0, ox, Height - 1);
                    // +Y runs down the canvas: the arrow follows it and the letter sits at the bottom.
                    bool yDown = !mapper.Config.YFlip;
                    if (yDown)
                    {
                        g.DrawLine(thin, ox, Height - 1, ox - 4.5f, Height - 10);
                        g.DrawLine(thin, ox, Height - 1, ox + 4.5f, Height - 10);
                    }
                    else
                    {
                        g.DrawLine(thin, ox, 0, ox - 4.5f, 10);
                        g.DrawLine(thin, ox, 0, ox + 4.5f, 10);
                    }
                    g.DrawString("Y", AxisFont, label, ox + 7, yDown ? Height - 20 : 4);

                    // Y 轴刻度：短线向右 + 数值，右侧放不下就放左侧
                    for (double v = Math.Ceiling(ymin / step) * step; v <= ymax + 1e-9; v += step)
                    {
                        if (Math.Abs(v) < step * 1e-6)
                        {
                            continue;
                        }
                        float py = (float)mapper.ViewToPixel(new GeoPoint(0, v)).Y;
                        g.DrawLine(tick, ox, py, ox + 5, py);
                        string s = FormatTick(v, step);
                        if (s.Length == 0)
                        {
                            continue;
                        }
                        SizeF sz = g.MeasureString(s, TickFont);
                        float x = ox + 7;
                        if (x + sz.Width > Width - 2)
                        {
                            x = ox - sz.Width - 7;
                        }
                        g.DrawString(s, TickFont, tickLabel, x, py - sz.Height / 2);
                    }
                }
                if (hasX && hasY)
                {
                    g.FillEllipse(Brushes.White, ox - 4.5f, oy - 4.5f, 9, 9);
                    g.DrawEllipse(thin, ox - 4.5f, oy - 4.5f, 9, 9);
                    g.DrawString("O", AxisFont, label, ox + 6, oy + 4);
                }
            }
        }

        /// <summary>按目标像素间距挑一个 1/2/5×10ⁿ 的毫米刻度步长。</summary>
        private double NiceStep(double targetPx)
        {
            return TickStepFor(Mapper.Config.Scale, targetPx);
        }

        /// <summary>Returns the axis tick step in mm for a given px/mm scale and target pixel spacing.</summary>
        public static double TickStepFor(double scale, double targetPx)
        {
            double s = Math.Max(scale, 1e-9);
            double raw = Math.Max(targetPx / s, 1e-9);
            double exp = Math.Floor(Math.Log10(raw));
            double pow = Math.Pow(10, exp);
            double[] mult = { 1, 2, 5, 10 };
            foreach (double m in mult)
            {
                if (pow * m >= raw)
                {
                    return pow * m;
                }
            }
            return pow * 10;
        }

        /// <summary>刻度值文字：整数刻度不带小数，亚毫米刻度按步长决定位数。</summary>
        private static string FormatTick(double v, double step)
        {
            if (Math.Abs(v) < step * 1e-6)
            {
                return string.Empty;
            }
            int digits = step >= 1 ? 0 : Math.Min(6, (int)Math.Ceiling(-Math.Log10(step)));
            return v.ToString("F" + digits);
        }

        /// <summary>光标旁的实时机床坐标读数，靠近右/下边界时自动翻到左侧/上方。</summary>
        private void DrawMouseReadout(Graphics g)
        {
            GeoPoint mm = Mapper.PixelToView(new GeoPoint(_cursorPx.X, _cursorPx.Y));
            string text = string.Format("X={0:F2}  Y={1:F2}", mm.X, mm.Y);

            using (Brush back = new SolidBrush(Color.FromArgb(238, 255, 255, 255)))
            using (Brush fore = new SolidBrush(Color.FromArgb(35, 35, 35)))
            using (Pen border = new Pen(Color.FromArgb(185, 185, 185)))
            {
                SizeF size = g.MeasureString(text, ReadoutFont);
                float w = size.Width + 12;
                float h = size.Height + 5;
                float x = _cursorPx.X + 16;
                float y = _cursorPx.Y + 16;
                if (x + w > Width - 4)
                {
                    x = _cursorPx.X - w - 16;
                }
                if (y + h > Height - 4)
                {
                    y = _cursorPx.Y - h - 16;
                }
                if (x < 2)
                {
                    x = 2;
                }
                if (y < 2)
                {
                    y = 2;
                }
                g.FillRectangle(back, x, y, w, h);
                g.DrawRectangle(border, x, y, w, h);
                g.DrawString(text, ReadoutFont, fore, x + 6, y + 2.5f);
            }
        }

        private void DrawGrid(Graphics g)
        {
            double step = GridStepMm > 0 ? GridStepMm : 1.0;
            double px = step * Mapper.Config.Scale;
            while (px < 12 && step < 1e6)
            {
                step *= 5;
                px = step * Mapper.Config.Scale;
            }

            GeoPoint leftBottom = Mapper.PixelToView(new GeoPoint(0, Height));
            GeoPoint rightTop = Mapper.PixelToView(new GeoPoint(Width, 0));
            double x0 = Math.Min(leftBottom.X, rightTop.X);
            double x1 = Math.Max(leftBottom.X, rightTop.X);
            double y0 = Math.Min(leftBottom.Y, rightTop.Y);
            double y1 = Math.Max(leftBottom.Y, rightTop.Y);

            using (Pen pen = new Pen(Color.FromArgb(238, 238, 238)))
            using (Pen axis = new Pen(Color.FromArgb(205, 205, 205)))
            {
                double startX = Math.Floor(x0 / step) * step;
                for (double x = startX; x <= x1; x += step)
                {
                    float screenX = (float)Mapper.ViewToPixel(new GeoPoint(x, y0)).X;
                    g.DrawLine(Math.Abs(x) < step * 0.001 ? axis : pen, screenX, 0, screenX, Height);
                }
                double startY = Math.Floor(y0 / step) * step;
                for (double y = startY; y <= y1; y += step)
                {
                    GeoPoint p = Mapper.ViewToPixel(new GeoPoint(x0, y));
                    g.DrawLine(Math.Abs(y) < step * 0.001 ? axis : pen,
                        0, (float)p.Y, Width, (float)p.Y);
                }
            }
        }

        private void DrawShape(Graphics g, GeoShape shape, bool selected)
        {
            Color color = shape.Color;
            float width = selected ? 2.6f : 1.6f;
            using (Pen pen = new Pen(color, width))
            {
                if (selected)
                {
                    pen.DashStyle = DashStyle.Solid;
                }
                switch (shape.Type)
                {
                    case ShapeType.Line:
                    {
                        LineShape l = (LineShape)shape;
                        GeoPoint p1 = Mapper.MachineToPixel(l.Start);
                        GeoPoint p2 = Mapper.MachineToPixel(l.End);
                        g.DrawLine(pen, (float)p1.X, (float)p1.Y, (float)p2.X, (float)p2.Y);
                        if (selected)
                        {
                            DrawHandle(g, p1);
                            DrawHandle(g, p2);
                        }
                        break;
                    }
                    case ShapeType.Circle:
                    {
                        CircleShape c = (CircleShape)shape;
                        GeoPoint ctr = Mapper.MachineToPixel(c.Center);
                        double r = c.Radius * Mapper.PixelsPerDrawingMm;
                        g.DrawEllipse(pen, (float)(ctr.X - r), (float)(ctr.Y - r), (float)(2 * r), (float)(2 * r));
                        if (selected)
                        {
                            DrawHandle(g, ctr);
                        }
                        break;
                    }
                    case ShapeType.Arc:
                    {
                        ArcShape a = (ArcShape)shape;
                        DrawArcPolyline(g, pen, a);
                        if (selected)
                        {
                            double sweep = GeometryAdvisor.SweepOf(a);
                            DrawHandle(g, Mapper.MachineToPixel(a.Center));
                            DrawHandle(g, Mapper.MachineToPixel(PointOnArc(a, a.StartAngle)));
                            DrawHandle(g, Mapper.MachineToPixel(PointOnArc(a, a.StartAngle + sweep)));
                        }
                        break;
                    }
                    case ShapeType.Rectangle:
                    {
                        RectangleShape rc = (RectangleShape)shape;
                        GeoPoint a = Mapper.MachineToPixel(new GeoPoint(rc.Left, rc.Top));
                        GeoPoint b = Mapper.MachineToPixel(new GeoPoint(rc.Right, rc.Bottom));
                        g.DrawRectangle(pen, (float)Math.Min(a.X, b.X), (float)Math.Min(a.Y, b.Y),
                            (float)Math.Abs(b.X - a.X), (float)Math.Abs(b.Y - a.Y));
                        if (selected)
                        {
                            foreach (GeoPoint q in rc.Corners())
                            {
                                DrawHandle(g, Mapper.MachineToPixel(q));
                            }
                        }
                        break;
                    }
                    case ShapeType.Polyline:
                    {
                        PolylineShape pl = (PolylineShape)shape;
                        if (pl.Points.Count >= 2)
                        {
                            PointF[] pts = new PointF[pl.Points.Count];
                            for (int i = 0; i < pl.Points.Count; i++)
                            {
                                GeoPoint q = Mapper.MachineToPixel(pl.Points[i]);
                                pts[i] = new PointF((float)q.X, (float)q.Y);
                            }
                            g.DrawLines(pen, pts);
                            if (selected)
                            {
                                foreach (PointF p in pts)
                                {
                                    DrawHandle(g, new GeoPoint(p.X, p.Y));
                                }
                            }
                        }
                        break;
                    }
                }
            }
        }

        private void DrawArcPolyline(Graphics g, Pen pen, ArcShape arc)
        {
            double a1 = arc.StartAngle;
            double sweep = arc.EndAngle - arc.StartAngle;
            if (sweep <= 0)
            {
                sweep += 360;
            }
            int n = Math.Max(12, (int)Math.Ceiling(sweep / 3.0));
            PointF[] pts = new PointF[n + 1];
            for (int i = 0; i <= n; i++)
            {
                double t = (a1 + sweep * i / n) * Math.PI / 180;
                GeoPoint m = new GeoPoint(arc.Center.X + arc.Radius * Math.Cos(t),
                                          arc.Center.Y + arc.Radius * Math.Sin(t));
                GeoPoint p = Mapper.MachineToPixel(m);
                pts[i] = new PointF((float)p.X, (float)p.Y);
            }
            g.DrawLines(pen, pts);
        }

        private void DrawHandle(Graphics g, GeoPoint p)
        {
            using (Brush b = new SolidBrush(Color.White))
            using (Pen pen = new Pen(Color.DodgerBlue, 1.2f))
            {
                RectangleF r = new RectangleF((float)p.X - 3, (float)p.Y - 3, 6, 6);
                g.FillRectangle(b, r);
                g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
            }
        }

        private void DrawPreview(Graphics g)
        {
            using (Pen pen = new Pen(Color.DodgerBlue, 1.2f))
            {
                pen.DashStyle = DashStyle.Dash;
                if (_dragging)
                {
                    if (_tool == ToolMode.Line)
                    {
                        GeoPoint p1 = Mapper.MachineToPixel(_dragStartMm);
                        GeoPoint p2 = Mapper.MachineToPixel(_dragCurMm);
                        g.DrawLine(pen, (float)p1.X, (float)p1.Y, (float)p2.X, (float)p2.Y);
                        DrawTip(g, string.Format("{0:F2} mm", Distance(_dragStartMm, _dragCurMm)), p2);
                    }
                    else if (_tool == ToolMode.Rectangle)
                    {
                        GeoPoint a = Mapper.MachineToPixel(new GeoPoint(
                            Math.Min(_dragStartMm.X, _dragCurMm.X), Math.Max(_dragStartMm.Y, _dragCurMm.Y)));
                        GeoPoint b = Mapper.MachineToPixel(new GeoPoint(
                            Math.Max(_dragStartMm.X, _dragCurMm.X), Math.Min(_dragStartMm.Y, _dragCurMm.Y)));
                        g.DrawRectangle(pen, (float)Math.Min(a.X, b.X), (float)Math.Min(a.Y, b.Y),
                            (float)Math.Abs(b.X - a.X), (float)Math.Abs(b.Y - a.Y));
                        DrawTip(g, string.Format("{0:F2} × {1:F2} mm",
                            Math.Abs(_dragCurMm.X - _dragStartMm.X), Math.Abs(_dragCurMm.Y - _dragStartMm.Y)), b);
                    }
                    else if (_tool == ToolMode.Circle)
                    {
                        GeoPoint c = Mapper.MachineToPixel(_dragStartMm);
                        double r = Distance(_dragStartMm, _dragCurMm) * Mapper.PixelsPerDrawingMm;
                        g.DrawEllipse(pen, (float)(c.X - r), (float)(c.Y - r), (float)(2 * r), (float)(2 * r));
                        DrawTip(g, string.Format("R{0:F2}", r / Math.Max(Mapper.PixelsPerDrawingMm, 1e-6)), Mapper.MachineToPixel(_dragCurMm));
                    }
                    else if (_tool == ToolMode.Star)
                    {
                        double outerR = Distance(_dragStartMm, _dragCurMm);
                        if (outerR > 1e-9)
                        {
                            double startAngle = Math.Atan2(_dragCurMm.Y - _dragStartMm.Y, _dragCurMm.X - _dragStartMm.X);
                            List<GeoPoint> starPts = ShapeBuilder.BuildStarPoints(
                                _dragStartMm,
                                outerR,
                                outerR * ShapeBuilder.RegularPentagramInnerRatio,
                                ShapeBuilder.DefaultStarPoints,
                                startAngle);
                            if (starPts != null)
                            {
                                PointF[] pts = new PointF[starPts.Count];
                                for (int i = 0; i < starPts.Count; i++)
                                {
                                    GeoPoint q = Mapper.MachineToPixel(starPts[i]);
                                    pts[i] = new PointF((float)q.X, (float)q.Y);
                                }
                                g.DrawLines(pen, pts);
                            }
                            DrawTip(g, string.Format("R{0:F2}", outerR), Mapper.MachineToPixel(_dragCurMm));
                        }
                    }
                    else if (_tool == ToolMode.Freehand && _freehandPoints.Count >= 1)
                    {
                        bool appendCur = Distance(_freehandPoints[_freehandPoints.Count - 1], _dragCurMm) > 1e-6;
                        int count = _freehandPoints.Count + (appendCur ? 1 : 0);
                        if (count >= 2)
                        {
                            PointF[] pts = new PointF[count];
                            for (int i = 0; i < _freehandPoints.Count; i++)
                            {
                                GeoPoint q = Mapper.MachineToPixel(_freehandPoints[i]);
                                pts[i] = new PointF((float)q.X, (float)q.Y);
                            }
                            if (appendCur)
                            {
                                GeoPoint q = Mapper.MachineToPixel(_dragCurMm);
                                pts[count - 1] = new PointF((float)q.X, (float)q.Y);
                            }
                            using (Pen solid = new Pen(Color.DodgerBlue, 1.6f))
                            {
                                g.DrawLines(solid, pts);
                            }
                            double len = PathLength(_freehandPoints)
                                + (appendCur ? Distance(_freehandPoints[_freehandPoints.Count - 1], _dragCurMm) : 0);
                            DrawTip(g, string.Format("{0:F1} mm", len), Mapper.MachineToPixel(_dragCurMm));
                        }
                    }
                }

                // 折线：已确定的段画实线，末点→光标画橡皮筋
                if (_polyPoints.Count > 0)
                {
                    using (Pen solid = new Pen(Color.DodgerBlue, 1.6f))
                    {
                        if (_polyPoints.Count >= 2)
                        {
                            PointF[] pts = new PointF[_polyPoints.Count];
                            for (int i = 0; i < _polyPoints.Count; i++)
                            {
                                GeoPoint q = Mapper.MachineToPixel(_polyPoints[i]);
                                pts[i] = new PointF((float)q.X, (float)q.Y);
                            }
                            g.DrawLines(solid, pts);
                        }
                        foreach (GeoPoint p in _polyPoints)
                        {
                            GeoPoint q = Mapper.MachineToPixel(p);
                            g.DrawEllipse(solid, (float)q.X - 2.5f, (float)q.Y - 2.5f, 5, 5);
                        }
                    }
                    GeoPoint prev = Mapper.MachineToPixel(_polyPoints[_polyPoints.Count - 1]);
                    GeoPoint cur = Mapper.MachineToPixel(_dragCurMm);
                    g.DrawLine(pen, (float)prev.X, (float)prev.Y, (float)cur.X, (float)cur.Y);
                    DrawTip(g, string.Format("{0:F2} mm（右键结束）",
                        Distance(_polyPoints[_polyPoints.Count - 1], _dragCurMm)), cur);
                }

                // 圆弧：1 点后预览弦，2 点后按三点实时预览弧
                if (_arcPoints.Count == 1)
                {
                    GeoPoint prev = Mapper.MachineToPixel(_arcPoints[0]);
                    GeoPoint cur = Mapper.MachineToPixel(_dragCurMm);
                    g.DrawLine(pen, (float)prev.X, (float)prev.Y, (float)cur.X, (float)cur.Y);
                    DrawTip(g, "再点终点", cur);
                }
                else if (_arcPoints.Count == 2)
                {
                    ArcShape preview = BuildArcPreview(_arcPoints[0], _arcPoints[1], _dragCurMm);
                    if (preview != null)
                    {
                        using (Pen arcPen = new Pen(Color.DodgerBlue, 1.4f))
                        {
                            arcPen.DashStyle = DashStyle.Dash;
                            DrawArcPolyline(g, arcPen, preview);
                        }
                        GeoPoint c = Mapper.MachineToPixel(preview.Center);
                        DrawTip(g, string.Format("R{0:F2}  {1:F1}°", preview.Radius,
                            preview.EndAngle - preview.StartAngle), c);
                    }
                    GeoPoint p1 = Mapper.MachineToPixel(_arcPoints[0]);
                    GeoPoint p2 = Mapper.MachineToPixel(_arcPoints[1]);
                    g.DrawLine(pen, (float)p1.X, (float)p1.Y, (float)p2.X, (float)p2.Y);
                }

                // 吸附标记
                if (_hasSnap)
                {
                    GeoPoint s = Mapper.MachineToPixel(_snapMm);
                    using (Pen mark = new Pen(Color.OrangeRed, 1.6f))
                    {
                        g.DrawRectangle(mark, (float)s.X - 5, (float)s.Y - 5, 10, 10);
                    }
                }
            }

            if (!string.IsNullOrEmpty(_notice))
            {
                DrawBadge(g, _notice);
            }
        }

        /// <summary>不做尺度校验的预览用弧，仅用于两点确定后再跟光标实时预览。</summary>
        private ArcShape BuildArcPreview(GeoPoint p1, GeoPoint p2, GeoPoint p3)
        {
            double ax = p1.X, ay = p1.Y;
            double bx = p2.X, by = p2.Y;
            double cx = p3.X, cy = p3.Y;
            double d = 2 * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by));
            if (Math.Abs(d) < 1e-9)
            {
                return null;
            }
            double ux = ((ax * ax + ay * ay) * (by - cy) + (bx * bx + by * by) * (cy - ay) + (cx * cx + cy * cy) * (ay - by)) / d;
            double uy = ((ax * ax + ay * ay) * (cx - bx) + (bx * bx + by * by) * (ax - cx) + (cx * cx + cy * cy) * (bx - ax)) / d;
            double r = Math.Sqrt((ax - ux) * (ax - ux) + (ay - uy) * (ay - uy));
            if (r <= 0 || double.IsNaN(r) || double.IsInfinity(r))
            {
                return null;
            }
            double a1 = Math.Atan2(ay - uy, ax - ux) * 180 / Math.PI;
            double a2 = Math.Atan2(by - uy, bx - ux) * 180 / Math.PI;
            double am = Math.Atan2(cy - uy, cx - ux) * 180 / Math.PI;
            double sweepCcw = Norm360(a2 - a1);
            bool ccw = Norm360(am - a1) < sweepCcw;
            double start, end;
            if (ccw)
            {
                start = a1;
                end = a1 + sweepCcw;
            }
            else
            {
                start = a2;
                end = a1;
                if (end <= start)
                {
                    end += 360;
                }
            }
            return new ArcShape
            {
                Center = new GeoPoint(ux, uy),
                Radius = r,
                StartAngle = Norm360(start),
                EndAngle = Norm360(start) + Norm360(end - start)
            };
        }

        /// <summary>画面提示牌：浅黄底、深色字，固定在画布右下角，不遮挡图形。</summary>
        private void DrawBadge(Graphics g, string text)
        {
            using (Font f = new Font("微软雅黑", 9f))
            using (Brush back = new SolidBrush(Color.FromArgb(240, 255, 249, 214)))
            using (Brush fore = new SolidBrush(Color.FromArgb(120, 70, 0)))
            using (Pen border = new Pen(Color.FromArgb(220, 190, 120)))
            {
                SizeF size = g.MeasureString(text, f);
                float w = size.Width + 16;
                float h = size.Height + 8;
                float x = Math.Max(8, Width - w - 16);
                float y = Math.Max(8, Height - h - 16);
                RectangleF rect = new RectangleF(x, y, w, h);
                g.FillRectangle(back, rect);
                g.DrawRectangle(border, x, y, w, h);
                g.DrawString(text, f, fore, x + 8, y + 4);
            }
        }

        private void DrawTip(Graphics g, string text, GeoPoint at)
        {
            using (Font f = new Font("微软雅黑", 8.5f))
            using (Brush b = new SolidBrush(Color.DodgerBlue))
            {
                g.DrawString(text, f, b, (float)at.X + 8, (float)at.Y - 18);
            }
        }
    }
}

