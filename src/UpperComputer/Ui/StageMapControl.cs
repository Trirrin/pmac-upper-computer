using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using UpperComputer.Models;
using UpperComputer.Services;

namespace UpperComputer.Ui
{
    /// <summary>Computed pixel geometry for StageMapControl (equal X/Y scale, +X right, +Y down matching stage).</summary>
    internal sealed class StageMapLayout
    {
        public RectangleF SoftRect { get; }
        public RectangleF HardRect { get; }
        public RectangleF OuterRect { get; }
        public double ViewXMin { get; }
        public double ViewYMin { get; }
        public double Scale { get; }

        public StageMapLayout(
            RectangleF softRect,
            RectangleF hardRect,
            RectangleF outerRect,
            double viewXMin,
            double viewYMin,
            double scale)
        {
            SoftRect = softRect;
            HardRect = hardRect;
            OuterRect = outerRect;
            ViewXMin = viewXMin;
            ViewYMin = viewYMin;
            Scale = scale;
        }

        public PointF MachineToPixel(double xMm, double yMm)
        {
            float px = (float)(OuterRect.Left + (xMm - ViewXMin) * Scale);
            float py = (float)(OuterRect.Top + (yMm - ViewYMin) * Scale);
            return new PointF(px, py);
        }
    }

    /// <summary>Travel boundary and live stage position map; selectable to reclaim arrow-key focus.</summary>
    public sealed class StageMapControl : Control
    {
        private const int PadLeft = 58;
        private const int PadRight = 24;
        private const int PadTop = 28;
        private const int PadBottom = 38;

        private static readonly Font AxisFont = new Font("Consolas", 8.5f);
        private static readonly Font TagFont = new Font("微软雅黑", 8.5f);

        private StageBounds _softLimits = StageBounds.DefaultSoftLimits;
        private StageBounds _hardLimits = StageBounds.MeasuredHardLimits;
        private double? _posXMm;
        private double? _posYMm;
        private JogDirection _activeX;
        private JogDirection _activeY;
        private bool _keyboardActive;
        private bool _isConnected;

        public StageMapControl()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw
                | ControlStyles.Selectable,
                true);
            TabStop = true;
            BackColor = Color.White;
        }

        public StageBounds SoftLimits
        {
            get { return _softLimits; }
            set
            {
                _softLimits = value ?? StageBounds.DefaultSoftLimits;
                Invalidate();
            }
        }

        public StageBounds HardLimits
        {
            get { return _hardLimits; }
            set
            {
                _hardLimits = value;
                Invalidate();
            }
        }

        public double? PosXMm { get { return _posXMm; } }
        public double? PosYMm { get { return _posYMm; } }

        public JogDirection ActiveX
        {
            get { return _activeX; }
            set
            {
                if (_activeX != value)
                {
                    _activeX = value;
                    Invalidate();
                }
            }
        }

        public JogDirection ActiveY
        {
            get { return _activeY; }
            set
            {
                if (_activeY != value)
                {
                    _activeY = value;
                    Invalidate();
                }
            }
        }

        public bool KeyboardActive
        {
            get { return _keyboardActive; }
            set
            {
                if (_keyboardActive != value)
                {
                    _keyboardActive = value;
                    Invalidate();
                }
            }
        }

        public bool IsConnected
        {
            get { return _isConnected; }
            set
            {
                if (_isConnected != value)
                {
                    _isConnected = value;
                    Invalidate();
                }
            }
        }

        public void SetPosition(double? xMm, double? yMm)
        {
            if (_posXMm == xMm && _posYMm == yMm)
            {
                return;
            }
            _posXMm = xMm;
            _posYMm = yMm;
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Left || code == Keys.Right || code == Keys.Up || code == Keys.Down)
            {
                return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
        }

        internal static StageMapLayout ComputeLayout(Size clientSize, StageBounds softLimits, StageBounds hardLimits)
        {
            StageBounds soft = softLimits ?? StageBounds.DefaultSoftLimits;
            double viewXMin = hardLimits != null ? Math.Min(soft.XMinMm, hardLimits.XMinMm) : soft.XMinMm;
            double viewXMax = hardLimits != null ? Math.Max(soft.XMaxMm, hardLimits.XMaxMm) : soft.XMaxMm;
            double viewYMin = hardLimits != null ? Math.Min(soft.YMinMm, hardLimits.YMinMm) : soft.YMinMm;
            double viewYMax = hardLimits != null ? Math.Max(soft.YMaxMm, hardLimits.YMaxMm) : soft.YMaxMm;

            double spanX = Math.Max(1.0, viewXMax - viewXMin);
            double spanY = Math.Max(1.0, viewYMax - viewYMin);

            double availW = Math.Max(40.0, clientSize.Width - PadLeft - PadRight);
            double availH = Math.Max(40.0, clientSize.Height - PadTop - PadBottom);
            double scale = Math.Min(availW / spanX, availH / spanY);

            float outerW = (float)(spanX * scale);
            float outerH = (float)(spanY * scale);
            float outerX = (float)(PadLeft + (availW - outerW) * 0.5);
            float outerY = (float)(PadTop + (availH - outerH) * 0.5);
            RectangleF outerRect = new RectangleF(outerX, outerY, outerW, outerH);

            RectangleF softRect = ProjectBounds(soft, outerRect, viewXMin, viewYMin, scale);
            RectangleF hardRect = hardLimits != null
                ? ProjectBounds(hardLimits, outerRect, viewXMin, viewYMin, scale)
                : softRect;

            return new StageMapLayout(softRect, hardRect, outerRect, viewXMin, viewYMin, scale);
        }

        private static RectangleF ProjectBounds(
            StageBounds bounds,
            RectangleF outerRect,
            double viewXMin,
            double viewYMin,
            double scale)
        {
            float left = (float)(outerRect.Left + (bounds.XMinMm - viewXMin) * scale);
            float top = (float)(outerRect.Top + (bounds.YMinMm - viewYMin) * scale);
            float width = (float)(bounds.WidthMm * scale);
            float height = (float)(bounds.HeightMm * scale);
            return new RectangleF(left, top, width, height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            StageMapLayout layout = ComputeLayout(ClientSize, _softLimits, _hardLimits);

            using (Pen framePen = new Pen(
                _keyboardActive ? Color.FromArgb(70, 70, 70) : Color.FromArgb(180, 180, 180),
                1f))
            {
                g.DrawRectangle(framePen, 0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            }

            DrawGrid(g, layout);
            DrawOriginAxes(g, layout);

            if (_hardLimits != null)
            {
                using (Pen hardPen = new Pen(Color.FromArgb(170, 170, 170), 1f))
                {
                    hardPen.DashStyle = DashStyle.Dash;
                    g.DrawRectangle(
                        hardPen,
                        layout.HardRect.X,
                        layout.HardRect.Y,
                        layout.HardRect.Width,
                        layout.HardRect.Height);
                }
            }

            using (Pen softPen = new Pen(Color.FromArgb(50, 50, 50), 1.2f))
            {
                g.DrawRectangle(
                    softPen,
                    layout.SoftRect.X,
                    layout.SoftRect.Y,
                    layout.SoftRect.Width,
                    layout.SoftRect.Height);
            }

            DrawAxisLabels(g, layout);
            DrawLegend(g);

            if (_posXMm.HasValue && _posYMm.HasValue)
            {
                DrawStageMarker(g, layout, _posXMm.Value, _posYMm.Value);
            }
            else
            {
                DrawUnavailableOverlay(g, layout.SoftRect);
            }
        }

        private void DrawGrid(Graphics g, StageMapLayout layout)
        {
            const double stepMm = 50.0;
            using (Pen gridPen = new Pen(Color.FromArgb(238, 238, 238), 1f))
            {
                double startX = Math.Ceiling(_softLimits.XMinMm / stepMm) * stepMm;
                for (double x = startX; x < _softLimits.XMaxMm; x += stepMm)
                {
                    PointF p = layout.MachineToPixel(x, _softLimits.YMinMm);
                    g.DrawLine(gridPen, p.X, layout.SoftRect.Top, p.X, layout.SoftRect.Bottom);
                }

                double startY = Math.Ceiling(_softLimits.YMinMm / stepMm) * stepMm;
                for (double y = startY; y < _softLimits.YMaxMm; y += stepMm)
                {
                    PointF p = layout.MachineToPixel(_softLimits.XMinMm, y);
                    g.DrawLine(gridPen, layout.SoftRect.Left, p.Y, layout.SoftRect.Right, p.Y);
                }
            }
        }

        private void DrawOriginAxes(Graphics g, StageMapLayout layout)
        {
            using (Pen axisPen = new Pen(Color.FromArgb(190, 190, 190), 1f))
            {
                axisPen.DashStyle = DashStyle.Dot;
                if (_softLimits.XMinMm < 0 && _softLimits.XMaxMm > 0)
                {
                    PointF p = layout.MachineToPixel(0, 0);
                    g.DrawLine(axisPen, p.X, layout.SoftRect.Top, p.X, layout.SoftRect.Bottom);
                }
                if (_softLimits.YMinMm < 0 && _softLimits.YMaxMm > 0)
                {
                    PointF p = layout.MachineToPixel(0, 0);
                    g.DrawLine(axisPen, layout.SoftRect.Left, p.Y, layout.SoftRect.Right, p.Y);
                }
            }
        }

        private void DrawAxisLabels(Graphics g, StageMapLayout layout)
        {
            using (SolidBrush textBrush = new SolidBrush(Color.FromArgb(90, 90, 90)))
            using (StringFormat rightAlign = new StringFormat
            {
                Alignment = StringAlignment.Far,
                LineAlignment = StringAlignment.Center
            })
            using (StringFormat centerTop = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Near
            })
            {
                float labelX = layout.OuterRect.Left - 6f;
                g.DrawString(FormatLimit(_softLimits.YMinMm), AxisFont, textBrush, labelX, layout.SoftRect.Top, rightAlign);
                g.DrawString(FormatLimit(_softLimits.YMaxMm), AxisFont, textBrush, labelX, layout.SoftRect.Bottom, rightAlign);
                if (_softLimits.YMinMm < 0 && _softLimits.YMaxMm > 0)
                {
                    float y0 = layout.MachineToPixel(0, 0).Y;
                    if (Math.Abs(y0 - layout.SoftRect.Top) > 14 && Math.Abs(y0 - layout.SoftRect.Bottom) > 14)
                    {
                        g.DrawString("0", AxisFont, textBrush, labelX, y0, rightAlign);
                    }
                }

                float labelY = layout.OuterRect.Bottom + 5f;
                g.DrawString(FormatLimit(_softLimits.XMinMm), AxisFont, textBrush, layout.SoftRect.Left, labelY, centerTop);
                g.DrawString(FormatLimit(_softLimits.XMaxMm), AxisFont, textBrush, layout.SoftRect.Right, labelY, centerTop);
                if (_softLimits.XMinMm < 0 && _softLimits.XMaxMm > 0)
                {
                    float x0 = layout.MachineToPixel(0, 0).X;
                    if (Math.Abs(x0 - layout.SoftRect.Left) > 26 && Math.Abs(x0 - layout.SoftRect.Right) > 26)
                    {
                        g.DrawString("0", AxisFont, textBrush, x0, labelY, centerTop);
                    }
                }

                g.DrawString("Y (mm)", AxisFont, textBrush, 6f, 6f);
                g.DrawString("X (mm)", AxisFont, textBrush, layout.OuterRect.Right - 42f, layout.OuterRect.Bottom + 18f);
            }
        }

        private void DrawLegend(Graphics g)
        {
            string legend = _softLimits.FromController
                ? "实线: 板卡软限位   虚线: 硬限位"
                : "实线: 默认软限位   虚线: 硬限位";
            using (SolidBrush brush = new SolidBrush(Color.FromArgb(120, 120, 120)))
            {
                SizeF sz = g.MeasureString(legend, TagFont);
                g.DrawString(legend, TagFont, brush, Math.Max(68f, Width - sz.Width - 10f), 5f);
            }
        }

        private void DrawStageMarker(Graphics g, StageMapLayout layout, double xMm, double yMm)
        {
            PointF raw = layout.MachineToPixel(xMm, yMm);
            bool inSoft = _softLimits.Contains(xMm, yMm);
            bool moving = _activeX != JogDirection.None || _activeY != JogDirection.None;

            // Clamp marker inside viewport so out-of-range positions stay visible.
            float px = Math.Max(layout.OuterRect.Left, Math.Min(layout.OuterRect.Right, raw.X));
            float py = Math.Max(layout.OuterRect.Top, Math.Min(layout.OuterRect.Bottom, raw.Y));

            Color markerColor = inSoft ? Color.FromArgb(40, 40, 40) : Color.FromArgb(175, 45, 45);

            using (Pen crossPen = new Pen(Color.FromArgb(185, 185, 185), 1f))
            {
                crossPen.DashStyle = DashStyle.Dash;
                g.DrawLine(crossPen, layout.SoftRect.Left, py, layout.SoftRect.Right, py);
                g.DrawLine(crossPen, px, layout.SoftRect.Top, px, layout.SoftRect.Bottom);
            }

            if (moving)
            {
                float vx = (int)_activeX;
                float vy = (int)_activeY; // +Y down
                float len = (float)Math.Sqrt(vx * vx + vy * vy);
                if (len > 0)
                {
                    float arrowLen = 26f;
                    float ex = px + (vx / len) * arrowLen;
                    float ey = py + (vy / len) * arrowLen;
                    using (Pen vecPen = new Pen(markerColor, 1.8f))
                    using (AdjustableArrowCap cap = new AdjustableArrowCap(4f, 5f, true))
                    {
                        vecPen.CustomEndCap = cap;
                        g.DrawLine(vecPen, px, py, ex, ey);
                    }
                }
            }

            float r = 4.5f;
            using (SolidBrush dot = new SolidBrush(markerColor))
            using (Pen ring = new Pen(markerColor, 1.2f))
            {
                g.FillEllipse(Brushes.White, px - r - 2f, py - r - 2f, (r + 2f) * 2f, (r + 2f) * 2f);
                g.FillEllipse(dot, px - r, py - r, r * 2f, r * 2f);
                g.DrawEllipse(ring, px - r - 2f, py - r - 2f, (r + 2f) * 2f, (r + 2f) * 2f);
            }

            string coordText = string.Format("({0:F1}, {1:F1})", xMm, yMm);
            SizeF textSize = g.MeasureString(coordText, AxisFont);
            // Offset badge opposite the jog arrow.
            bool preferLeft = _activeX == JogDirection.Positive;
            bool preferBelow = _activeY == JogDirection.Negative;
            float tx = preferLeft ? px - textSize.Width - 14f : px + 12f;
            float ty = preferBelow ? py + 12f : py - textSize.Height - 8f;
            if (tx + textSize.Width + 6f > layout.OuterRect.Right)
            {
                tx = px - textSize.Width - 14f;
            }
            if (tx < layout.OuterRect.Left + 2f)
            {
                tx = px + 12f;
            }
            if (ty < layout.OuterRect.Top + 2f)
            {
                ty = py + 12f;
            }
            if (ty + textSize.Height + 4f > layout.OuterRect.Bottom)
            {
                ty = py - textSize.Height - 8f;
            }

            RectangleF badge = new RectangleF(tx - 3f, ty - 1f, textSize.Width + 6f, textSize.Height + 2f);
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(238, 255, 255, 255)))
            using (Pen border = new Pen(Color.FromArgb(185, 185, 185), 1f))
            using (SolidBrush txt = new SolidBrush(Color.FromArgb(35, 35, 35)))
            {
                g.FillRectangle(bg, badge);
                g.DrawRectangle(border, badge.X, badge.Y, badge.Width, badge.Height);
                g.DrawString(coordText, AxisFont, txt, tx, ty);
            }
        }

        private void DrawUnavailableOverlay(Graphics g, RectangleF softRect)
        {
            string msg = _isConnected ? "等待读取当前位置…" : "未连接（连接后显示实时位置）";
            SizeF sz = g.MeasureString(msg, TagFont);
            float x = softRect.Left + (softRect.Width - sz.Width) * 0.5f;
            float y = softRect.Top + (softRect.Height - sz.Height) * 0.5f;
            RectangleF pill = new RectangleF(x - 10f, y - 4f, sz.Width + 20f, sz.Height + 8f);
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(245, 245, 245)))
            using (Pen border = new Pen(Color.FromArgb(200, 200, 200), 1f))
            using (SolidBrush fg = new SolidBrush(Color.FromArgb(110, 110, 110)))
            {
                g.FillRectangle(bg, pill);
                g.DrawRectangle(border, pill.X, pill.Y, pill.Width, pill.Height);
                g.DrawString(msg, TagFont, fg, x, y);
            }
        }

        private static string FormatLimit(double value)
        {
            return value > 0 ? "+" + value.ToString("0.#") : value.ToString("0.#");
        }
    }
}
