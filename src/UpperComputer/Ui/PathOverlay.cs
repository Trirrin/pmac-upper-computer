using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Ui
{
    /// <summary>
    /// What the drawing canvas draws on top of the drawing: the stage's hard and soft limits, the planned
    /// path, the measured run, how far the tool has got, and where the tool is. It holds the state only; the
    /// canvas paints it in the plan's machine frame, the frame its scale reads, so everything lies where
    /// the mapping puts it relative to the drawing.
    /// </summary>
    public sealed class PathOverlay
    {
        private static readonly Font AxisFont = new Font("Consolas", 8.5f);
        private static readonly Font TagFont = new Font("微软雅黑", 8f);
        private static readonly Font BadgeFont = new Font("Consolas", 7.5f);
        private static readonly Color ErrorRed = Color.FromArgb(175, 45, 45);
        private static readonly Color TravelledGreen = Color.FromArgb(45, 125, 50);

        private StageBounds _softLimits = StageBounds.DefaultSoftLimits;
        private StageBounds _hardLimits = StageBounds.MeasuredHardLimits;
        private MotionPlan _plan;
        private MotionPlan _comparisonPlan;
        private IReadOnlyList<MachineTrajectorySample> _measuredTrajectory;
        private TrajectorySample _currentSample;
        private GeoPoint _livePosition;
        private bool _followLivePosition;

        /// <summary>Raised after one of the render inputs changed; the canvas repaints its overlay then.</summary>
        public event Action Changed;

        private void OnChanged()
        {
            Action handler = Changed;
            if (handler != null)
            {
                handler();
            }
        }

        public StageBounds SoftLimits
        {
            get { return _softLimits; }
            set
            {
                _softLimits = value ?? StageBounds.DefaultSoftLimits;
                OnChanged();
            }
        }

        public StageBounds HardLimits
        {
            get { return _hardLimits; }
            set
            {
                _hardLimits = value;
                OnChanged();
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
                OnChanged();
            }
        }

        public MotionPlan ComparisonPlan
        {
            get { return _comparisonPlan; }
            set
            {
                _comparisonPlan = value;
                OnChanged();
            }
        }

        /// <summary>The positions the controller reported in a run, drawn under the planned path; null draws none.</summary>
        public IReadOnlyList<MachineTrajectorySample> MeasuredTrajectory
        {
            get { return _measuredTrajectory; }
            set
            {
                _measuredTrajectory = value;
                OnChanged();
            }
        }

        /// <summary>The sample the simulation or the run is at; it decides how much of the path is green.</summary>
        public TrajectorySample CurrentSample
        {
            get { return _currentSample; }
            set
            {
                _currentSample = value;
                OnChanged();
            }
        }

        /// <summary>The axes' position in machine millimetres, as last read from the controller; null while disconnected.</summary>
        public GeoPoint LivePosition
        {
            get { return _livePosition; }
            set
            {
                _livePosition = value;
                OnChanged();
            }
        }

        /// <summary>
        /// True while neither the controller nor the simulation moves the tool along the plan: the marker then
        /// follows <see cref="LivePosition"/>, so it stays with the axes when they are jogged.
        /// </summary>
        public bool FollowLivePosition
        {
            get { return _followLivePosition; }
            set
            {
                _followLivePosition = value;
                OnChanged();
            }
        }

        /// <summary>The soft limits in force: those of the plan when there is one.</summary>
        private StageBounds ActiveSoftLimits
        {
            get { return _plan != null && _plan.ActiveBounds != null ? _plan.ActiveBounds : _softLimits; }
        }

        /// <summary>
        /// The stage's soft limits in machine millimetres, the frame the canvas scale reads. False without
        /// a plan transform, when nothing ties the stage to the drawing yet.
        /// </summary>
        public bool TryGetStageBounds(out double minX, out double minY, out double maxX, out double maxY)
        {
            minX = minY = maxX = maxY = 0;
            if (_plan == null || _plan.Transform == null)
            {
                return false;
            }
            StageBounds soft = ActiveSoftLimits;
            minX = soft.XMinMm;
            minY = soft.YMinMm;
            maxX = soft.XMaxMm;
            maxY = soft.YMaxMm;
            return true;
        }

        /// <summary>
        /// Paints the overlay. <paramref name="toPixel"/> maps machine millimetres to canvas pixels (the
        /// canvas shows the plan's machine frame); <paramref name="clipRect"/> is the canvas area the marker
        /// and the violation marks are kept inside.
        /// </summary>
        public void Draw(Graphics g, RectangleF clipRect, Func<double, double, PointF> toPixel)
        {
            StageBounds soft = ActiveSoftLimits;
            PointF[] softFrame = Frame(toPixel, soft);
            DrawLimitFrames(g, toPixel, soft, softFrame, clipRect);

            // The tool is drawn with or without a plan: the axes have a position before anything is drawn.
            if (_plan != null && _plan.OrderedContours.Count > 0)
            {
                if (_comparisonPlan != null && _comparisonPlan.SimulatedTrajectory.Count > 1)
                {
                    DrawComparisonTrajectory(g, toPixel, _comparisonPlan);
                }

                DrawRapidMoves(g, toPixel, _plan);
                if (_measuredTrajectory != null && _measuredTrajectory.Count > 1)
                {
                    DrawMeasuredTrajectory(g, toPixel, _measuredTrajectory);
                }
                DrawPrimaryPath(g, toPixel, _plan, soft);
                DrawContourBadges(g, toPixel, _plan);
                DrawViolations(g, toPixel, clipRect, _plan);
            }

            RectangleF softBox = BoxOf(softFrame);
            if (_followLivePosition && _livePosition != null)
            {
                DrawToolheadMarker(g, toPixel, clipRect, softBox, soft, _livePosition.X, _livePosition.Y);
            }
            else if (_currentSample != null)
            {
                DrawToolheadMarker(g, toPixel, clipRect, softBox, soft, _currentSample.XMm, _currentSample.YMm);
            }
        }

        // The limits are a rectangle in machine space; mapped onto the drawing it is a quadrilateral as soon
        // as the drawing is rotated on the stage.
        private static PointF[] Frame(Func<double, double, PointF> toPixel, StageBounds limits)
        {
            return new[]
            {
                toPixel(limits.XMinMm, limits.YMinMm),
                toPixel(limits.XMaxMm, limits.YMinMm),
                toPixel(limits.XMaxMm, limits.YMaxMm),
                toPixel(limits.XMinMm, limits.YMaxMm)
            };
        }

        private static RectangleF BoxOf(PointF[] frame)
        {
            float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
            for (int i = 0; i < frame.Length; i++)
            {
                left = Math.Min(left, frame[i].X);
                top = Math.Min(top, frame[i].Y);
                right = Math.Max(right, frame[i].X);
                bottom = Math.Max(bottom, frame[i].Y);
            }
            return RectangleF.FromLTRB(left, top, right, bottom);
        }

        private void DrawLimitFrames(Graphics g, Func<double, double, PointF> toPixel, StageBounds soft, PointF[] softFrame, RectangleF clipRect)
        {
            if (_hardLimits != null)
            {
                RectangleF hardBox = BoxOf(Frame(toPixel, _hardLimits));
                using (Pen hardPen = new Pen(Color.FromArgb(170, 170, 170), 1f))
                {
                    hardPen.DashStyle = DashStyle.Dash;
                    g.DrawPolygon(hardPen, Frame(toPixel, _hardLimits));
                }
                // The hard limits lie a few millimetres outside the soft ones, so their captions sit in
                // opposite corners to keep them apart.
                DrawFrameCaption(g, hardBox, clipRect, "硬限位", StringAlignment.Far);
            }

            using (Pen softPen = new Pen(Color.FromArgb(50, 50, 50), 1.2f))
            {
                g.DrawPolygon(softPen, softFrame);
            }
            DrawFrameCaption(g, BoxOf(softFrame), clipRect, "软限位", StringAlignment.Near);

            WorkspaceTransform transform = _plan != null ? _plan.Transform : null;
            if (transform == null || transform.SafeBounds.IsEmpty)
            {
                return;
            }
            GeoBounds safe = transform.SafeBounds;
            if (Math.Abs(safe.MinX - soft.XMinMm) > 1e-4
                || Math.Abs(safe.MaxX - soft.XMaxMm) > 1e-4
                || Math.Abs(safe.MinY - soft.YMinMm) > 1e-4
                || Math.Abs(safe.MaxY - soft.YMaxMm) > 1e-4)
            {
                PointF[] safeFrame =
                {
                    toPixel(safe.MinX, safe.MinY),
                    toPixel(safe.MaxX, safe.MinY),
                    toPixel(safe.MaxX, safe.MaxY),
                    toPixel(safe.MinX, safe.MaxY)
                };
                using (Pen safePen = new Pen(Color.FromArgb(195, 195, 195), 1f))
                {
                    safePen.DashStyle = DashStyle.Dot;
                    g.DrawPolygon(safePen, safeFrame);
                }
            }
        }

        // Named at the frame's top corner, so the two frames can be told apart without a legend.
        private static void DrawFrameCaption(Graphics g, RectangleF box, RectangleF clipRect, string text, StringAlignment alignment)
        {
            if (!box.IntersectsWith(clipRect))
            {
                return;
            }
            using (SolidBrush brush = new SolidBrush(Color.FromArgb(140, 140, 140)))
            using (StringFormat format = new StringFormat { Alignment = alignment })
            {
                g.DrawString(text, TagFont, brush, new RectangleF(box.Left + 4f, box.Top + 3f, Math.Max(0f, box.Width - 8f), 14f), format);
            }
        }

        private void DrawRapidMoves(Graphics g, Func<double, double, PointF> toPixel, MotionPlan plan)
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
                    PointF p1 = toPixel(block.Start.X, block.Start.Y);
                    PointF p2 = toPixel(block.End.X, block.End.Y);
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

        private void DrawComparisonTrajectory(Graphics g, Func<double, double, PointF> toPixel, MotionPlan comparisonPlan)
        {
            using (Pen compPen = new Pen(Color.FromArgb(115, 115, 115), 1.3f))
            {
                compPen.DashStyle = DashStyle.Dash;
                IReadOnlyList<TrajectorySample> samples = comparisonPlan.SimulatedTrajectory;
                DrawSamplePolyline(g, toPixel, samples, 0, samples.Count, compPen, null, null);
            }
        }

        // Wider than the planned path drawn over it, so the measured path shows as a grey edge and stands out
        // where the two part. RAPID positions break the line: they are not on the drawing.
        private void DrawMeasuredTrajectory(Graphics g, Func<double, double, PointF> toPixel, IReadOnlyList<MachineTrajectorySample> samples)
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
                    run.Add(toPixel(samples[i].XMm, samples[i].YMm));
                }
                MachineTrajectorySample last = samples[samples.Count - 1];
                if ((samples.Count - 1) % stride != 0 && !last.IsRapid)
                {
                    run.Add(toPixel(last.XMm, last.YMm));
                }
                FlushRun(g, run, measuredPen);
            }
        }

        private void DrawPrimaryPath(Graphics g, Func<double, double, PointF> toPixel, MotionPlan plan, StageBounds soft)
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
                        DrawSamplePolyline(g, toPixel, samples, 0, travelled, travelledPen, errPen, soft);
                    }
                    if (travelled < samples.Count)
                    {
                        DrawSamplePolyline(g, toPixel, samples, Math.Max(0, travelled - 1), samples.Count, cutPen, errPen, soft);
                    }
                }
                else
                {
                    DrawContoursFallback(g, toPixel, plan.OrderedContours, cutPen);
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

        // The stride is taken over the whole trajectory, so both stretches of a path keep the same vertices.
        private static void DrawSamplePolyline(
            Graphics g,
            Func<double, double, PointF> toPixel,
            IReadOnlyList<TrajectorySample> samples,
            int first,
            int end,
            Pen normalPen,
            Pen outOfBoundsPen,
            StageBounds soft)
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

                bool isOut = outOfBoundsPen != null && soft != null && !soft.Contains(s.XMm, s.YMm);
                PointF px = toPixel(s.XMm, s.YMm);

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
                    segmentRun.Add(toPixel(last.XMm, last.YMm));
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
            Func<double, double, PointF> toPixel,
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
                        g.DrawLine(pen, toPixel(line.Start.X, line.Start.Y), toPixel(line.End.X, line.End.Y));
                    }
                    else
                    {
                        ArcPrimitive arc = (ArcPrimitive)prims[p];
                        int steps = Math.Max(12, (int)Math.Ceiling(Math.Abs(arc.SweepAngleDeg) / 5.0));
                        PointF[] pts = new PointF[steps + 1];
                        for (int k = 0; k <= steps; k++)
                        {
                            GeoPoint pt = arc.EvaluateAtDistance(arc.Length * k / steps);
                            pts[k] = toPixel(pt.X, pt.Y);
                        }
                        g.DrawLines(pen, pts);
                    }
                }
            }
        }

        private static void DrawContourBadges(Graphics g, Func<double, double, PointF> toPixel, MotionPlan plan)
        {
            int maxBadges = Math.Min(plan.OrderedContours.Count, 30);
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(238, 255, 255, 255)))
            using (Pen border = new Pen(Color.FromArgb(140, 140, 140), 1f))
            using (SolidBrush fg = new SolidBrush(Color.FromArgb(40, 40, 40)))
            {
                for (int i = 0; i < maxBadges; i++)
                {
                    GeoPoint start = plan.OrderedContours[i].StartPoint;
                    PointF pt = toPixel(start.X, start.Y);
                    string label = (i + 1).ToString();
                    SizeF sz = g.MeasureString(label, BadgeFont);
                    RectangleF box = new RectangleF(pt.X + 4f, pt.Y - sz.Height - 2f, sz.Width + 4f, sz.Height);
                    g.FillRectangle(bg, box);
                    g.DrawRectangle(border, box.X, box.Y, box.Width, box.Height);
                    g.DrawString(label, BadgeFont, fg, box.X + 2f, box.Y);
                }
            }
        }

        private static void DrawViolations(Graphics g, Func<double, double, PointF> toPixel, RectangleF clipRect, MotionPlan plan)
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
                    PointF p = toPixel(pt.X, pt.Y);
                    float cx = Math.Max(clipRect.Left, Math.Min(clipRect.Right, p.X));
                    float cy = Math.Max(clipRect.Top, Math.Min(clipRect.Bottom, p.Y));
                    g.DrawLine(redPen, cx - 4f, cy - 4f, cx + 4f, cy + 4f);
                    g.DrawLine(redPen, cx - 4f, cy + 4f, cx + 4f, cy - 4f);
                }
            }
        }

        private static void DrawToolheadMarker(
            Graphics g,
            Func<double, double, PointF> toPixel,
            RectangleF clipRect,
            RectangleF softBox,
            StageBounds soft,
            double xMm,
            double yMm)
        {
            PointF raw = toPixel(xMm, yMm);
            float px = Math.Max(clipRect.Left, Math.Min(clipRect.Right, raw.X));
            float py = Math.Max(clipRect.Top, Math.Min(clipRect.Bottom, raw.Y));
            bool inSoft = soft == null || soft.Contains(xMm, yMm);
            Color markerColor = inSoft ? Color.FromArgb(30, 30, 30) : ErrorRed;

            using (Pen crossPen = new Pen(Color.FromArgb(185, 185, 185), 1f))
            {
                crossPen.DashStyle = DashStyle.Dash;
                g.DrawLine(crossPen, softBox.Left, py, softBox.Right, py);
                g.DrawLine(crossPen, px, softBox.Top, px, softBox.Bottom);
            }

            using (Pen ringPen = new Pen(markerColor, 1.6f))
            {
                g.FillEllipse(Brushes.White, px - 5.5f, py - 5.5f, 11f, 11f);
                g.DrawEllipse(ringPen, px - 5.5f, py - 5.5f, 11f, 11f);
                g.DrawLine(ringPen, px - 8f, py, px + 8f, py);
                g.DrawLine(ringPen, px, py - 8f, px, py + 8f);
            }

            string coordText = string.Format("({0:F1}, {1:F1})", xMm, yMm);
            SizeF sz = g.MeasureString(coordText, AxisFont);
            float tx = px + 11f;
            float ty = py - sz.Height - 7f;
            if (tx + sz.Width + 6f > clipRect.Right) tx = px - sz.Width - 13f;
            if (ty < clipRect.Top + 2f) ty = py + 11f;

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
    }
}
