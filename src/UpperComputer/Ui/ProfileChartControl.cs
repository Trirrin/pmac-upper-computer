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
        ContourError = 1
    }

    /// <summary>Compact monochrome waveform control plotting speed v(t) or contour error e(t) synced to playback time.</summary>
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
            double totalMs = Math.Max(1.0, samples[samples.Count - 1].TimeMs);

            double maxVal = 0.0;
            for (int i = 0; i < samples.Count; i++)
            {
                double val = ValueAt(i, samples, errors);
                if (val > maxVal) maxVal = val;
            }
            if (maxVal < 1e-6)
            {
                maxVal = _mode == ProfileChartMode.Speed ? 10.0 : 0.01;
            }
            double yTop = maxVal * 1.1;

            int stride = samples.Count > 1200 ? samples.Count / 1000 : 1;
            List<PointF> points = new List<PointF>(samples.Count / stride + 2);
            for (int i = 0; i < samples.Count; i += stride)
            {
                float x = plot.Left + (float)(samples[i].TimeMs / totalMs) * plot.Width;
                double val = ValueAt(i, samples, errors);
                float y = plot.Bottom - (float)(val / yTop) * plot.Height;
                points.Add(new PointF(x, y));
            }
            if ((samples.Count - 1) % stride != 0)
            {
                int last = samples.Count - 1;
                float x = plot.Left + (float)(samples[last].TimeMs / totalMs) * plot.Width;
                float y = plot.Bottom - (float)(ValueAt(last, samples, errors) / yTop) * plot.Height;
                points.Add(new PointF(x, y));
            }

            using (Pen tracePen = new Pen(Color.FromArgb(40, 40, 40), 1.3f))
            {
                if (points.Count >= 2)
                {
                    g.DrawLines(tracePen, points.ToArray());
                }
            }

            float cursorX = plot.Left + (float)(Math.Max(0.0, Math.Min(totalMs, _currentTimeMs)) / totalMs) * plot.Width;
            using (Pen cursorPen = new Pen(Color.FromArgb(95, 95, 95), 1.0f))
            {
                cursorPen.DashStyle = DashStyle.Dash;
                g.DrawLine(cursorPen, cursorX, plot.Top, cursorX, plot.Bottom);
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
