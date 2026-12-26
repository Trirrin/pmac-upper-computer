using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Ui
{
    /// <summary>Physical XY stage path & simulation viewport (+X right, +Y down matching StageMapControl).</summary>
    public sealed class PathViewportControl : Control
    {
        private const int PadLeft = 56;
        private const int PadRight = 24;
        private const int PadTop = 28;
        private const int PadBottom = 38;

        private static readonly Font AxisFont = new Font("Consolas", 8.5f);
        private static readonly Font TagFont = new Font("微软雅黑", 8.5f);
        private static readonly Font BadgeFont = new Font("Consolas", 7.5f);
        private static readonly Color ErrorRed = Color.FromArgb(175, 45, 45);
        private static readonly Color TravelledGreen = Color.FromArgb(45, 125, 50);

        private StageBounds _softLimits = StageBounds.DefaultSoftLimits;
        private StageBounds _hardLimits = StageBounds.MeasuredHardLimits;
        private MotionPlan _plan;
        private MotionPlan _comparisonPlan;
        private IReadOnlyList<MachineTrajectorySample> _measuredTrajectory;
        private TrajectorySample _currentSample;

        public PathViewportControl()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw,
                true);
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

        public MotionPlan Plan
        {
            get { return _plan; }
            set
            {
                _plan = value;
                if (_plan != null && _plan.ActiveBounds != null)
                {
                    _softLimits = _plan.ActiveBounds;
                }
                Invalidate();
            }
        }

        public MotionPlan ComparisonPlan
        {
            get { return _comparisonPlan; }
            set
            {
                _comparisonPlan = value;
                Invalidate();
            }
        }

        /// <summary>The positions the controller reported in a run, drawn under the planned path; null draws none.</summary>
        public IReadOnlyList<MachineTrajectorySample> MeasuredTrajectory
        {
            get { return _measuredTrajectory; }
            set
            {
                _measuredTrajectory = value;
                Invalidate();
            }
        }

        public TrajectorySample CurrentSample
        {
            get { return _currentSample; }
            set
            {
                _currentSample = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            StageMapLayout layout = StageMapControl.ComputeLayout(ClientSize, _softLimits, _hardLimits);

            using (Pen framePen = new Pen(Color.FromArgb(180, 180, 180), 1f))
            {
                g.DrawRectangle(framePen, 0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            }

            DrawGrid(g, layout);
            DrawOriginAxes(g, layout);
            DrawBoundsRectangles(g, layout);
            DrawAxisLabels(g, layout);
            DrawLegend(g);

            if (_plan == null || _plan.OrderedContours.Count == 0)
            {
                DrawEmptyState(g, layout.SoftRect);
                return;
            }

            if (_comparisonPlan != null && _comparisonPlan.SimulatedTrajectory.Count > 1)
            {
                DrawComparisonTrajectory(g, layout, _comparisonPlan);
            }

            DrawRapidMoves(g, layout, _plan);
            if (_measuredTrajectory != null && _measuredTrajectory.Count > 1)
            {
                DrawMeasuredTrajectory(g, layout, _measuredTrajectory);
            }
            DrawPrimaryPath(g, layout, _plan);
            DrawContourBadges(g, layout, _plan);
            DrawViolations(g, layout, _plan);

            if (_currentSample != null)
            {
                DrawToolheadMarker(g, layout, _currentSample);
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

        private void DrawBoundsRectangles(Graphics g, StageMapLayout layout)
        {
            if (_hardLimits != null)
            {
                using (Pen hardPen = new Pen(Color.FromArgb(170, 170, 170), 1f))
                {
                    hardPen.DashStyle = DashStyle.Dash;
                    g.DrawRectangle(hardPen, layout.HardRect.X, layout.HardRect.Y, layout.HardRect.Width, layout.HardRect.Height);
                }
            }

            using (Pen softPen = new Pen(Color.FromArgb(50, 50, 50), 1.2f))
            {
                g.DrawRectangle(softPen, layout.SoftRect.X, layout.SoftRect.Y, layout.SoftRect.Width, layout.SoftRect.Height);
            }

            if (_plan != null && _plan.Transform != null && !_plan.Transform.SafeBounds.IsEmpty)
            {
                GeoBounds safe = _plan.Transform.SafeBounds;
                if (Math.Abs(safe.MinX - _softLimits.XMinMm) > 1e-4
                    || Math.Abs(safe.MaxX - _softLimits.XMaxMm) > 1e-4
                    || Math.Abs(safe.MinY - _softLimits.YMinMm) > 1e-4
                    || Math.Abs(safe.MaxY - _softLimits.YMaxMm) > 1e-4)
                {
                    PointF tl = layout.MachineToPixel(safe.MinX, safe.MinY);
                    PointF br = layout.MachineToPixel(safe.MaxX, safe.MaxY);
                    using (Pen safePen = new Pen(Color.FromArgb(195, 195, 195), 1f))
                    {
                        safePen.DashStyle = DashStyle.Dot;
                        g.DrawRectangle(safePen, tl.X, tl.Y, Math.Max(0f, br.X - tl.X), Math.Max(0f, br.Y - tl.Y));
                    }
                }
            }
        }

        private void DrawRapidMoves(Graphics g, StageMapLayout layout, MotionPlan plan)
        {
            using (Pen rapidPen = new Pen(Color.FromArgb(160, 160, 160), 1.0f))
            using (Pen arrowPen = new Pen(Color.FromArgb(130, 130, 130), 1.0f))
            using (AdjustableArrowCap arrowCap = new AdjustableArrowCap(3.2f, 4.2f, true))
            {
                rapidPen.DashStyle = DashStyle.Dash;
                arrowPen.CustomEndCap = arrowCap;

                for (int i = 0; i < plan.Blocks.Count; i++)
                {
                    if (plan.Blocks[i].Kind != MotionBlockKind.Rapid)
                    {
                        continue;
                    }
                    MotionBlock block = plan.Blocks[i];
                    PointF p1 = layout.MachineToPixel(block.Start.X, block.Start.Y);
                    PointF p2 = layout.MachineToPixel(block.End.X, block.End.Y);
                    g.DrawLine(rapidPen, p1, p2);

                    float dx = p2.X - p1.X;
                    float dy = p2.Y - p1.Y;
                    float len = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (len >= 18f)
                    {
                        float mx = p1.X + dx * 0.55f;
                        float my = p1.Y + dy * 0.55f;
                        float ux = dx / len;
                        float uy = dy / len;
                        g.DrawLine(arrowPen, mx - ux * 6f, my - uy * 6f, mx + ux * 2f, my + uy * 2f);
                    }
                }
            }
        }

        private void DrawComparisonTrajectory(Graphics g, StageMapLayout layout, MotionPlan comparisonPlan)
        {
            using (Pen compPen = new Pen(Color.FromArgb(115, 115, 115), 1.3f))
            {
                compPen.DashStyle = DashStyle.Dash;
                IReadOnlyList<TrajectorySample> samples = comparisonPlan.SimulatedTrajectory;
                DrawSamplePolyline(g, layout, samples, 0, samples.Count, compPen, null);
            }
        }

        // Wider than the planned path drawn over it, so the measured path shows as a grey edge and stands out
        // where the two part. RAPID positions break the line: they are not on the drawing.
        private void DrawMeasuredTrajectory(Graphics g, StageMapLayout layout, IReadOnlyList<MachineTrajectorySample> samples)
        {
            using (Pen measuredPen = new Pen(Color.FromArgb(150, 150, 150), 3.2f))
            {
                int stride = samples.Count > 6000 ? samples.Count / 4000 : 1;
                List<PointF> run = new List<PointF>(256);
                for (int i = 0; i < samples.Count; i += stride)
                {
                    if (samples[i].IsRapid)
                    {
                        FlushRun(g, run, measuredPen);
                        continue;
                    }
                    run.Add(layout.MachineToPixel(samples[i].XMm, samples[i].YMm));
                }
                MachineTrajectorySample last = samples[samples.Count - 1];
                if ((samples.Count - 1) % stride != 0 && !last.IsRapid)
                {
                    run.Add(layout.MachineToPixel(last.XMm, last.YMm));
                }
                FlushRun(g, run, measuredPen);
            }
        }

        private void DrawPrimaryPath(Graphics g, StageMapLayout layout, MotionPlan plan)
        {
            using (Pen cutPen = new Pen(Color.FromArgb(30, 30, 30), 1.6f))
            using (Pen travelledPen = new Pen(TravelledGreen, 1.6f))
            using (Pen errPen = new Pen(ErrorRed, 1.8f))
            {
                IReadOnlyList<TrajectorySample> samples = plan.SimulatedTrajectory;
                if (samples.Count > 1)
                {
                    // Both stretches share the tool's sample; the marker covers the seam there.
                    int travelled = TravelledCount(samples);
                    if (travelled > 0)
                    {
                        DrawSamplePolyline(g, layout, samples, 0, travelled, travelledPen, errPen);
                    }
                    if (travelled < samples.Count)
                    {
                        DrawSamplePolyline(g, layout, samples, Math.Max(0, travelled - 1), samples.Count, cutPen, errPen);
                    }
                }
                else
                {
                    DrawContoursFallback(g, layout, plan.OrderedContours, cutPen);
                }
            }
        }

        // The part travelled so far, by the playhead or by the axes: each executor reports the time of
        // the sample it is at.
        private int TravelledCount(IReadOnlyList<TrajectorySample> samples)
        {
            if (_currentSample == null)
            {
                return 0;
            }

            double timeMs = _currentSample.TimeMs;
            int lo = 0;
            int hi = samples.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (samples[mid].TimeMs <= timeMs)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }
            return lo;
        }

        // Two cutting samples make a line; a stretch on a RAPID move draws nothing.
        private bool HasTravelledLine(IReadOnlyList<TrajectorySample> samples)
        {
            int travelled = TravelledCount(samples);
            int cutting = 0;
            for (int i = 0; i < travelled; i++)
            {
                if (!samples[i].IsRapid && ++cutting == 2)
                {
                    return true;
                }
            }
            return false;
        }

        // The stride is taken over the whole trajectory, so both stretches of a path keep the same vertices.
        private void DrawSamplePolyline(
            Graphics g,
            StageMapLayout layout,
            IReadOnlyList<TrajectorySample> samples,
            int first,
            int end,
            Pen normalPen,
            Pen outOfBoundsPen)
        {
            // Decimate very dense trajectories (e.g. point-by-point) to keep GDI+ paint crisp and fast.
            int stride = samples.Count > 6000 ? samples.Count / 4000 : 1;
            List<PointF> segmentRun = new List<PointF>(256);
            bool currentOut = false;

            for (int i = first; i < end; i += stride)
            {
                TrajectorySample s = samples[i];
                if (s.IsRapid)
                {
                    FlushRun(g, segmentRun, currentOut && outOfBoundsPen != null ? outOfBoundsPen : normalPen);
                    continue;
                }

                bool isOut = outOfBoundsPen != null && !_softLimits.Contains(s.XMm, s.YMm);
                PointF px = layout.MachineToPixel(s.XMm, s.YMm);

                if (segmentRun.Count > 0 && isOut != currentOut)
                {
                    segmentRun.Add(px);
                    FlushRun(g, segmentRun, currentOut ? outOfBoundsPen : normalPen);
                    segmentRun.Add(px);
                    currentOut = isOut;
                }
                else
                {
                    if (segmentRun.Count == 0)
                    {
                        currentOut = isOut;
                    }
                    segmentRun.Add(px);
                }
            }

            if (end > first && (end - 1 - first) % stride != 0)
            {
                TrajectorySample last = samples[end - 1];
                if (!last.IsRapid)
                {
                    segmentRun.Add(layout.MachineToPixel(last.XMm, last.YMm));
                }
            }

            FlushRun(g, segmentRun, currentOut && outOfBoundsPen != null ? outOfBoundsPen : normalPen);
        }

        private static void FlushRun(Graphics g, List<PointF> run, Pen pen)
        {
            if (run.Count >= 2)
            {
                g.DrawLines(pen, run.ToArray());
            }
            run.Clear();
        }

        private static void DrawContoursFallback(
            Graphics g,
            StageMapLayout layout,
            IReadOnlyList<PathContour> contours,
            Pen pen)
        {
            for (int c = 0; c < contours.Count; c++)
            {
                IReadOnlyList<PathPrimitive> prims = contours[c].Primitives;
                for (int p = 0; p < prims.Count; p++)
                {
                    LinePrimitive line = prims[p] as LinePrimitive;
                    if (line != null)
                    {
                        g.DrawLine(pen, layout.MachineToPixel(line.Start.X, line.Start.Y), layout.MachineToPixel(line.End.X, line.End.Y));
                    }
                    else
                    {
                        ArcPrimitive arc = (ArcPrimitive)prims[p];
                        int steps = Math.Max(12, (int)Math.Ceiling(Math.Abs(arc.SweepAngleDeg) / 5.0));
                        PointF[] pts = new PointF[steps + 1];
                        for (int k = 0; k <= steps; k++)
                        {
                            GeoPoint pt = arc.EvaluateAtDistance(arc.Length * k / steps);
                            pts[k] = layout.MachineToPixel(pt.X, pt.Y);
                        }
                        g.DrawLines(pen, pts);
                    }
                }
            }
        }

        private void DrawContourBadges(Graphics g, StageMapLayout layout, MotionPlan plan)
        {
            int maxBadges = Math.Min(plan.OrderedContours.Count, 30);
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(238, 255, 255, 255)))
            using (Pen border = new Pen(Color.FromArgb(140, 140, 140), 1f))
            using (SolidBrush fg = new SolidBrush(Color.FromArgb(40, 40, 40)))
            {
                for (int i = 0; i < maxBadges; i++)
                {
                    GeoPoint start = plan.OrderedContours[i].StartPoint;
                    PointF pt = layout.MachineToPixel(start.X, start.Y);
                    string label = (i + 1).ToString();
                    SizeF sz = g.MeasureString(label, BadgeFont);
                    RectangleF box = new RectangleF(pt.X + 4f, pt.Y - sz.Height - 2f, sz.Width + 4f, sz.Height);
                    g.FillRectangle(bg, box);
                    g.DrawRectangle(border, box.X, box.Y, box.Width, box.Height);
                    g.DrawString(label, BadgeFont, fg, box.X + 2f, box.Y);
                }
            }
        }

        private void DrawViolations(Graphics g, StageMapLayout layout, MotionPlan plan)
        {
            if (plan.Validation.IsValid)
            {
                return;
            }
            int limit = Math.Min(plan.Validation.Violations.Count, 32);
            using (Pen redPen = new Pen(ErrorRed, 1.5f))
            {
                for (int i = 0; i < limit; i++)
                {
                    GeoPoint pt = plan.Validation.Violations[i].Point;
                    if (double.IsNaN(pt.X) || double.IsInfinity(pt.X) || double.IsNaN(pt.Y) || double.IsInfinity(pt.Y))
                    {
                        continue;
                    }
                    PointF p = layout.MachineToPixel(pt.X, pt.Y);
                    float cx = Math.Max(layout.OuterRect.Left, Math.Min(layout.OuterRect.Right, p.X));
                    float cy = Math.Max(layout.OuterRect.Top, Math.Min(layout.OuterRect.Bottom, p.Y));
                    g.DrawLine(redPen, cx - 4f, cy - 4f, cx + 4f, cy + 4f);
                    g.DrawLine(redPen, cx - 4f, cy + 4f, cx + 4f, cy - 4f);
                }
            }
        }

        private void DrawToolheadMarker(Graphics g, StageMapLayout layout, TrajectorySample sample)
        {
            PointF raw = layout.MachineToPixel(sample.XMm, sample.YMm);
            float px = Math.Max(layout.OuterRect.Left, Math.Min(layout.OuterRect.Right, raw.X));
            float py = Math.Max(layout.OuterRect.Top, Math.Min(layout.OuterRect.Bottom, raw.Y));
            bool inSoft = _softLimits.Contains(sample.XMm, sample.YMm);
            Color markerColor = inSoft ? Color.FromArgb(30, 30, 30) : ErrorRed;

            using (Pen crossPen = new Pen(Color.FromArgb(185, 185, 185), 1f))
            {
                crossPen.DashStyle = DashStyle.Dash;
                g.DrawLine(crossPen, layout.SoftRect.Left, py, layout.SoftRect.Right, py);
                g.DrawLine(crossPen, px, layout.SoftRect.Top, px, layout.SoftRect.Bottom);
            }

            using (Pen ringPen = new Pen(markerColor, 1.6f))
            {
                g.FillEllipse(Brushes.White, px - 5.5f, py - 5.5f, 11f, 11f);
                g.DrawEllipse(ringPen, px - 5.5f, py - 5.5f, 11f, 11f);
                g.DrawLine(ringPen, px - 8f, py, px + 8f, py);
                g.DrawLine(ringPen, px, py - 8f, px, py + 8f);
            }

            string coordText = string.Format("({0:F1}, {1:F1})", sample.XMm, sample.YMm);
            SizeF sz = g.MeasureString(coordText, AxisFont);
            float tx = px + 11f;
            float ty = py - sz.Height - 7f;
            if (tx + sz.Width + 6f > layout.OuterRect.Right) tx = px - sz.Width - 13f;
            if (ty < layout.OuterRect.Top + 2f) ty = py + 11f;

            RectangleF badge = new RectangleF(tx - 3f, ty - 1f, sz.Width + 6f, sz.Height + 2f);
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(240, 255, 255, 255)))
            using (Pen border = new Pen(Color.FromArgb(185, 185, 185), 1f))
            using (SolidBrush txt = new SolidBrush(Color.FromArgb(35, 35, 35)))
            {
                g.FillRectangle(bg, badge);
                g.DrawRectangle(border, badge.X, badge.Y, badge.Width, badge.Height);
                g.DrawString(coordText, AxisFont, txt, tx, ty);
            }
        }

        private void DrawAxisLabels(Graphics g, StageMapLayout layout)
        {
            using (SolidBrush textBrush = new SolidBrush(Color.FromArgb(90, 90, 90)))
            using (StringFormat rightAlign = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            using (StringFormat centerTop = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near })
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
                g.DrawString("X (mm)", AxisFont, textBrush, layout.OuterRect.Right - 48f, layout.OuterRect.Bottom + 18f);
            }
        }

        private void DrawLegend(Graphics g)
        {
            string path = _comparisonPlan != null ? "深实线: 当前路径" : "深实线: 加工路径";
            string travelled = _plan != null && HasTravelledLine(_plan.SimulatedTrajectory)
                ? "绿实线: 已走过   "
                : string.Empty;
            string dashed = _comparisonPlan != null ? "灰虚线: 对比/空移" : "浅虚线: 空移";
            string legend = _measuredTrajectory != null
                ? path + "   " + travelled + "浅灰粗线: 实机轨迹   " + dashed + "   +X 向右, +Y 向下"
                : path + "   " + travelled + dashed + "   +X 向右, +Y 向下";
            using (SolidBrush brush = new SolidBrush(Color.FromArgb(120, 120, 120)))
            {
                SizeF sz = g.MeasureString(legend, TagFont);
                g.DrawString(legend, TagFont, brush, Math.Max(78f, Width - sz.Width - 10f), 5f);
            }
        }

        private void DrawEmptyState(Graphics g, RectangleF softRect)
        {
            const string msg = "当前画布无图元，请先绘制或导入 CAD 图纸";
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
