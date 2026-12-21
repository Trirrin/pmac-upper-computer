using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Ui
{
    public enum ProfileChartMode
    {
        Speed = 0,
        ContourError = 1,
        MeasuredError = 2
    }

    /// <summary>
    /// Compact monochrome waveform control plotting speed v(t) or contour error e(t) synced to playback time,
    /// or the deviation of a measured run from the planned path beside the planned path's own error.
    /// </summary>
    public sealed class ProfileChartControl : Control
    {
        private const int PadLeft = 52;
        private const int PadRight = 14;
        private const int PadTop = 10;
        private const int PadBottom = 20;

        private static readonly Font AxisFont = new Font("Consolas", 8f);
        private static readonly Font LabelFont = new Font("微软雅黑", 8f);

        private MotionPlan _plan;
        private ProfileChartMode _mode = ProfileChartMode.Speed;
        private double _currentTimeMs;
        private IReadOnlyList<MachineDeviation> _measuredDeviations;
        private bool _showCursor = true;

        public ProfileChartControl()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw,
                true);
            BackColor = Color.White;
            Height = 110;
        }

        public MotionPlan Plan
        {
            get { return _plan; }
            set
            {
                _plan = value;
                Invalidate();
            }
        }

        public ProfileChartMode Mode
        {
            get { return _mode; }
            set
            {
                if (_mode != value)
                {
                    _mode = value;
                    Invalidate();
                }
            }
        }

        public double CurrentTimeMs
        {
            get { return _currentTimeMs; }
            set
            {
                if (Math.Abs(_currentTimeMs - value) > 1e-3)
                {
                    _currentTimeMs = value;
                    Invalidate();
                }
            }
        }

        /// <summary>The deviations of a run, drawn in MeasuredError mode beside the planned path's own error; null draws none.</summary>
        public IReadOnlyList<MachineDeviation> MeasuredDeviations
        {
            get { return _measuredDeviations; }
            set
            {
                _measuredDeviations = value;
                Invalidate();
            }
        }

        public bool ShowCursor
        {
            get { return _showCursor; }
            set
            {
                _showCursor = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            RectangleF plot = new RectangleF(
                PadLeft,
                PadTop,
                Math.Max(20f, Width - PadLeft - PadRight),
                Math.Max(20f, Height - PadTop - PadBottom));

            using (Pen frame = new Pen(Color.FromArgb(180, 180, 180), 1f))
            {
                g.DrawRectangle(frame, 0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            }

            using (Pen grid = new Pen(Color.FromArgb(230, 230, 230), 1f))
            {
                g.DrawLine(grid, plot.Left, plot.Top, plot.Right, plot.Top);
                g.DrawLine(grid, plot.Left, plot.Top + plot.Height * 0.5f, plot.Right, plot.Top + plot.Height * 0.5f);
                g.DrawLine(grid, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
            }

            if (_plan == null || _plan.SimulatedTrajectory.Count < 2)
            {
                using (SolidBrush fg = new SolidBrush(Color.FromArgb(130, 130, 130)))
                {
                    g.DrawString("无轨迹数据", LabelFont, fg, plot.Left + 8f, plot.Top + plot.Height * 0.5f - 7f);
                }
                return;
            }

            IReadOnlyList<TrajectorySample> samples = _plan.SimulatedTrajectory;
            IReadOnlyList<double> errors = _plan.Accuracy.SampleErrorsMm;
            bool withMeasured = _mode == ProfileChartMode.MeasuredError;
            IReadOnlyList<MachineDeviation> measured = withMeasured ? _measuredDeviations : null;

            double totalMs = Math.Max(1.0, samples[samples.Count - 1].TimeMs);
            if (measured != null && measured.Count > 0)
            {
                totalMs = Math.Max(totalMs, measured[measured.Count - 1].Sample.TimeMs);
            }

            double maxVal = 0.0;
            for (int i = 0; i < samples.Count; i++)
            {
                double val = ValueAt(i, samples, errors);
                if (val > maxVal) maxVal = val;
            }
            if (measured != null)
            {
                for (int i = 0; i < measured.Count; i++)
                {
                    if (measured[i].ErrorMm > maxVal) maxVal = measured[i].ErrorMm;
                }
            }
            if (maxVal < 1e-6)
            {
                maxVal = _mode == ProfileChartMode.Speed ? 10.0 : 0.01;
            }
            double yTop = maxVal * 1.1;

            // Beside a measured curve the planned path's own is the reference, so it takes the lighter grey.
            using (Pen tracePen = new Pen(withMeasured ? Color.FromArgb(170, 170, 170) : Color.FromArgb(40, 40, 40), 1.3f))
            {
                List<PointF> points = PlotPoints(
                    samples.Count,
                    delegate (int i) { return samples[i].TimeMs; },
                    delegate (int i) { return ValueAt(i, samples, errors); },
                    plot,
                    totalMs,
                    yTop);
                if (points.Count >= 2)
                {
                    g.DrawLines(tracePen, points.ToArray());
                }
            }

            if (withMeasured)
            {
                DrawMeasuredErrors(g, measured, plot, totalMs, yTop);
            }

            if (_showCursor)
            {
                float cursorX = plot.Left + (float)(Math.Max(0.0, Math.Min(totalMs, _currentTimeMs)) / totalMs) * plot.Width;
                using (Pen cursorPen = new Pen(Color.FromArgb(95, 95, 95), 1.0f))
                {
                    cursorPen.DashStyle = DashStyle.Dash;
                    g.DrawLine(cursorPen, cursorX, plot.Top, cursorX, plot.Bottom);
                }
            }

            using (SolidBrush txt = new SolidBrush(Color.FromArgb(90, 90, 90)))
            using (StringFormat rightAlign = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            {
                string unit = _mode == ProfileChartMode.Speed ? "mm/s" : "mm";
                string maxFmt = _mode == ProfileChartMode.Speed ? yTop.ToString("0.#") : yTop.ToString("0.####");
                g.DrawString(maxFmt, AxisFont, txt, plot.Left - 5f, plot.Top + 3f, rightAlign);
                g.DrawString("0", AxisFont, txt, plot.Left - 5f, plot.Bottom, rightAlign);
                SizeF unitSz = g.MeasureString(unit, AxisFont);
                g.DrawString(unit, AxisFont, txt, plot.Right - unitSz.Width - 3f, plot.Top + 1f);
                g.DrawString("0.0s", AxisFont, txt, plot.Left, plot.Bottom + 3f);
                string endTimeText = (totalMs / 1000.0).ToString("0.00") + "s";
                SizeF endSz = g.MeasureString(endTimeText, AxisFont);
                g.DrawString(endTimeText, AxisFont, txt, plot.Right - endSz.Width, plot.Bottom + 3f);
            }
        }

        private static void DrawMeasuredErrors(
            Graphics g,
            IReadOnlyList<MachineDeviation> measured,
            RectangleF plot,
            double totalMs,
            double yTop)
        {
            if (measured == null || measured.Count == 0)
            {
                using (SolidBrush fg = new SolidBrush(Color.FromArgb(130, 130, 130)))
                {
                    g.DrawString("尚无实机轨迹数据", LabelFont, fg, plot.Left + 8f, plot.Top + plot.Height * 0.5f - 7f);
                }
                return;
            }

            using (Pen measuredPen = new Pen(Color.FromArgb(40, 40, 40), 1.3f))
            {
                int first = 0;
                while (first < measured.Count)
                {
                    int last = first + 1;
                    // A position without a speed follows a RAPID move: the curve starts again there.
                    while (last < measured.Count && measured[last].SpeedMmPerSec.HasValue)
                    {
                        last++;
                    }

                    List<PointF> points = PlotPoints(
                        last - first,
                        delegate (int i) { return measured[first + i].Sample.TimeMs; },
                        delegate (int i) { return measured[first + i].ErrorMm; },
                        plot,
                        totalMs,
                        yTop);
                    if (points.Count >= 2)
                    {
                        g.DrawLines(measuredPen, points.ToArray());
                    }
                    first = last;
                }
            }

            using (SolidBrush txt = new SolidBrush(Color.FromArgb(90, 90, 90)))
            {
                g.DrawString("深实线: 实机偏差   灰线: 仿真偏差", LabelFont, txt, plot.Left + 6f, plot.Top + 3f);
            }
        }

        /// <summary>The plot points of a series, thinned to about a thousand when it is dense, its last point kept.</summary>
        private static List<PointF> PlotPoints(
            int count,
            Func<int, double> timeMs,
            Func<int, double> value,
            RectangleF plot,
            double totalMs,
            double yTop)
        {
            int stride = count > 1200 ? count / 1000 : 1;
            List<PointF> points = new List<PointF>(count / stride + 2);
            for (int i = 0; i < count; i += stride)
            {
                points.Add(new PointF(
                    plot.Left + (float)(timeMs(i) / totalMs) * plot.Width,
                    plot.Bottom - (float)(value(i) / yTop) * plot.Height));
            }
            if ((count - 1) % stride != 0)
            {
                points.Add(new PointF(
                    plot.Left + (float)(timeMs(count - 1) / totalMs) * plot.Width,
                    plot.Bottom - (float)(value(count - 1) / yTop) * plot.Height));
            }
            return points;
        }

        private double ValueAt(int index, IReadOnlyList<TrajectorySample> samples, IReadOnlyList<double> errors)
        {
            if (_mode == ProfileChartMode.Speed)
            {
                return samples[index].SpeedMmPerSec;
            }
            return index < errors.Count ? errors[index] : 0.0;
        }
    }
}
