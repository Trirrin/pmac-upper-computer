using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using UpperComputer.Models;
using UpperComputer.Services;

namespace UpperComputer.Ui
{
    /// <summary>
    /// 底部常驻的坐标输入条（高约一个标准输入框）。两种输入方式可切换：
    ///  - 单行模式：一串纯数字，用空格 / 逗号 / 点分隔，如 12.53.12.45 或 12.5,34 50 0；
    ///  - 分项模式：每个参数一个输入框，带名称标签。
    /// 最左端是图元类型下拉框，最右端是两种界面的切换按钮。
    /// </summary>
    public class CoordinateInputPanel : Panel
    {
        public event Action<GeoShape> ShapeReady;

        public event Action<string> Message;

        private ComboBox _typeBox;
        private TextBox _compactBox;
        private Label[] _labels;
        private TextBox[] _boxes;
        private Button _addButton;
        private Button _switchButton;
        private ToolTip _tip;
        private bool _compact = true;

        private const int RowTop = 4;
        private const int ButtonHeight = 26;

        private static readonly string[][] Specs =
        {
            new string[] { "X1", "Y1", "X2", "Y2" },
            new string[] { "X", "Y", "宽", "高" },
            new string[] { "圆心X", "圆心Y", "半径" },
            new string[] { "圆心X", "圆心Y", "半径", "起角", "终角" },
            new string[] { },
            new string[] { "中心X", "中心Y", "外半径", "内半径", "角数" }
        };

        private static readonly string[][] Defaults =
        {
            new string[] { "0", "0", "50", "0" },
            new string[] { "0", "0", "60", "40" },
            new string[] { "0", "0", "20" },
            new string[] { "0", "0", "20", "0", "90" },
            new string[] { "0", "0", "60", "0", "60", "40", "0", "40" },
            new string[] { "0", "0", "25", "10", "5" }
        };

        public CoordinateInputPanel()
        {
            Height = 34;
            Dock = DockStyle.Bottom;
            BackColor = SystemColors.Control;
            Font = new Font("微软雅黑", 9f);

            _typeBox = new ComboBox();
            _typeBox.DropDownStyle = ComboBoxStyle.DropDownList;
            _typeBox.Location = new Point(8, RowTop - 1);
            _typeBox.Width = 86;
            _typeBox.Items.AddRange(new object[] { "直线", "矩形", "圆", "圆弧", "折线", "星形" });
            _typeBox.SelectedIndex = 0;
            _typeBox.SelectedIndexChanged += delegate { ApplyType(); };
            Controls.Add(_typeBox);

            _compactBox = new TextBox();
            _compactBox.Location = new Point(100, RowTop);
            _compactBox.KeyDown += BoxKeyDown;
            Controls.Add(_compactBox);

            _labels = new Label[5];
            _boxes = new TextBox[5];
            for (int i = 0; i < 5; i++)
            {
                _labels[i] = new Label();
                _labels[i].Location = new Point(100 + i * 118, RowTop + 3);
                _labels[i].AutoSize = true;
                Controls.Add(_labels[i]);

                _boxes[i] = new TextBox();
                _boxes[i].Location = new Point(144 + i * 118, RowTop);
                _boxes[i].Width = 62;
                _boxes[i].KeyDown += BoxKeyDown;
                Controls.Add(_boxes[i]);
            }

            _addButton = new Button();
            _addButton.Text = "添加";
            _addButton.Size = new Size(64, ButtonHeight);
            _addButton.Top = RowTop - 1;
            _addButton.Click += delegate { Commit(); };
            Controls.Add(_addButton);

            _switchButton = new Button();
            _switchButton.Text = "分项";
            _switchButton.Size = new Size(60, ButtonHeight);
            _switchButton.Top = RowTop - 1;
            _switchButton.Click += delegate { ToggleMode(); };
            Controls.Add(_switchButton);

            _tip = new ToolTip();
            _tip.SetToolTip(_typeBox, "选择要输入的图元类型");
            _tip.SetToolTip(_addButton, "按输入值生成图元（回车同效）");
            _tip.SetToolTip(_switchButton, "在“纯数字单行”和“每项一个输入框”之间切换");

            Resize += delegate { LayoutRight(); };
            ApplyType();
            LayoutRight();
        }

        /// <summary>响应 Ctrl+I：确保可见并聚焦到当前输入位置。</summary>
        public void FocusFirstBox()
        {
            Visible = true;
            if (_compact || _typeBox.SelectedIndex == 4)
            {
                _compactBox.Focus();
                _compactBox.SelectAll();
                return;
            }
            for (int i = 0; i < 5; i++)
            {
                if (_boxes[i].Visible)
                {
                    _boxes[i].Focus();
                    _boxes[i].SelectAll();
                    return;
                }
            }
        }

        private void ToggleMode()
        {
            _compact = !_compact;
            _switchButton.Text = _compact ? "分项" : "单行";
            ApplyType();
            FocusFirstBox();
        }

        private void LayoutRight()
        {
            int right = Width - 8;
            _switchButton.Left = right - _switchButton.Width;
            _addButton.Left = _switchButton.Left - 8 - _addButton.Width;
            _compactBox.Width = Math.Max(_addButton.Left - _compactBox.Left - 10, 120);

            int idx = Math.Max(_typeBox.SelectedIndex, 0);
            if (_compact || idx == 4)
            {
                return;
            }
            int count = Specs[idx].Length;
            int startX = 100;
            int avail = _addButton.Left - startX - 8;
            if (avail <= 0)
            {
                return;
            }
            int slot = Math.Min(118, avail / count);
            for (int i = 0; i < count; i++)
            {
                int x = startX + i * slot;
                int labelW = Math.Min(_labels[i].PreferredWidth + 4, Math.Max(28, slot - 32));
                _labels[i].Left = x;
                _boxes[i].Left = x + labelW;
                int maxBoxW = Math.Max(28, slot - labelW - 6);
                _boxes[i].Width = Math.Min(62, maxBoxW);
            }
        }

        private void ApplyType()
        {
            int idx = Math.Max(_typeBox.SelectedIndex, 0);
            string[] spec = Specs[idx];
            bool single = _compact || idx == 4;

            _compactBox.Visible = single;
            if (single)
            {
                _compactBox.Text = string.Join(" ", Defaults[idx]);
                for (int i = 0; i < 5; i++)
                {
                    _labels[i].Visible = false;
                    _boxes[i].Visible = false;
                }
            }
            else
            {
                for (int i = 0; i < 5; i++)
                {
                    bool show = i < spec.Length;
                    _labels[i].Visible = show;
                    _boxes[i].Visible = show;
                    if (show)
                    {
                        _labels[i].Text = spec[i];
                        _boxes[i].Text = Defaults[idx][i];
                    }
                }
            }

            if (Message != null)
            {
                string need = idx == 4
                    ? "每两个数值一个点（至少 4 个）"
                    : string.Format("需要 {0} 个数值", spec.Length);
                Message(string.Format("{0}：{1}{2}", _typeBox.Items[idx], need,
                    single ? "，用空格或逗号分隔" : "，按项填写"));
            }
            LayoutRight();
        }

        private void BoxKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                Commit();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        private void Commit()
        {
            int idx = Math.Max(_typeBox.SelectedIndex, 0);
            bool single = _compact || idx == 4;
            string text = single ? _compactBox.Text : JoinBoxes(idx);

            double[] values;
            string error;
            if (!TryParseNumbers(text, idx, out values, out error))
            {
                Notify(error);
                return;
            }

            GeoShape shape;
            if (!TryBuild(idx, values, out shape, out error))
            {
                Notify(error);
                return;
            }
            if (ShapeReady != null)
            {
                ShapeReady(shape);
            }
        }

        private string JoinBoxes(int idx)
        {
            List<string> parts = new List<string>();
            for (int i = 0; i < Specs[idx].Length; i++)
            {
                parts.Add(_boxes[i].Text);
            }
            return string.Join(" ", parts.ToArray());
        }

        private void Notify(string error)
        {
            if (Message != null)
            {
                Message("输入有误：" + error);
            }
        }

        /// <summary>
        /// 解析纯数字输入。先按空格/逗号/分号切分；若数量不对，再允许用点号当分隔符，
        /// 这样 12.53.12.45 与 "12.53 12.45" 都能被同一种方式接受。
        /// </summary>
        public static bool TryParseNumbers(string text, int typeIndex, out double[] values, out string error)
        {
            values = null;
            error = null;
            if (typeIndex < 0 || typeIndex >= Specs.Length)
            {
                error = "不支持的图元类型";
                return false;
            }
            int expect = typeIndex == 4 ? -1 : Specs[typeIndex].Length;
            string s = (text ?? string.Empty).Trim();
            if (s.Length == 0)
            {
                error = "请输入数值";
                return false;
            }

            char[] soft = new char[] { ' ', '\t', ',', ';', '，', '；', '/', '|', '、' };
            string[] parts = s.Split(soft, StringSplitOptions.RemoveEmptyEntries);
            if (Matches(parts, expect) && TryConvert(parts, out values))
            {
                return true;
            }

            char[] hard = new char[] { ' ', '\t', ',', ';', '，', '；', '/', '|', '、', '.' };
            string[] parts2 = s.Split(hard, StringSplitOptions.RemoveEmptyEntries);
            if (Matches(parts2, expect) && TryConvert(parts2, out values))
            {
                return true;
            }

            error = expect < 0
                ? string.Format("折线需要偶数个数值（至少 4 个），当前解析到 {0} 个", parts.Length)
                : string.Format("需要 {0} 个数值，当前解析到 {1} 个", expect, parts.Length);
            values = null;
            return false;
        }

        private static bool Matches(string[] parts, int expect)
        {
            if (expect < 0)
            {
                return parts.Length >= 4 && parts.Length % 2 == 0;
            }
            return parts.Length == expect;
        }

        private static bool TryConvert(string[] parts, out double[] values)
        {
            values = new double[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!TryNumber(parts[i], out values[i]))
                {
                    values = null;
                    return false;
                }
            }
            return true;
        }

        private static bool TryNumber(string text, out double v)
        {
            string t = (text ?? string.Empty).Trim().TrimStart('+');
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                || double.TryParse(t, NumberStyles.Float, CultureInfo.CurrentCulture, out v);
        }

        /// <summary>Builds a shape from numeric input parameters; returns false with a Chinese error message on invalid input.</summary>
        public static bool TryBuild(int typeIndex, double[] v, out GeoShape shape, out string error)
        {
            shape = null;
            error = null;
            Color color = Color.FromArgb(30, 30, 30);

            if (typeIndex < 0 || typeIndex >= Specs.Length)
            {
                error = "不支持的图元类型";
                return false;
            }
            if (typeIndex == 4)
            {
                if (v == null || v.Length < 4 || v.Length % 2 != 0)
                {
                    error = "折线需要偶数个数值（至少 4 个）";
                    return false;
                }
                PolylineShape pl = new PolylineShape();
                pl.Layer = "输入";
                pl.Color = color;
                for (int i = 0; i + 1 < v.Length; i += 2)
                {
                    pl.Points.Add(new GeoPoint(v[i], v[i + 1]));
                }
                shape = pl;
                return true;
            }

            int expect = Specs[typeIndex].Length;
            if (v == null || v.Length < expect)
            {
                error = string.Format("需要 {0} 个数值", expect);
                return false;
            }

            switch (typeIndex)
            {
                case 0:
                {
                    if (Math.Abs(v[2] - v[0]) < 1e-9 && Math.Abs(v[3] - v[1]) < 1e-9)
                    {
                        error = "起点与终点不能重合";
                        return false;
                    }
                    LineShape l = new LineShape();
                    l.Layer = "输入";
                    l.Color = color;
                    l.Start = new GeoPoint(v[0], v[1]);
                    l.End = new GeoPoint(v[2], v[3]);
                    shape = l;
                    return true;
                }
                case 1:
                {
                    if (v[2] <= 0 || v[3] <= 0)
                    {
                        error = "宽和高必须大于 0";
                        return false;
                    }
                    RectangleShape r = new RectangleShape();
                    r.Layer = "输入";
                    r.Color = color;
                    r.Corner1 = new GeoPoint(v[0], v[1]);
                    r.Corner2 = new GeoPoint(v[0] + v[2], v[1] + v[3]);
                    shape = r;
                    return true;
                }
                case 2:
                {
                    if (v[2] <= 0)
                    {
                        error = "半径必须大于 0";
                        return false;
                    }
                    CircleShape c = new CircleShape();
                    c.Layer = "输入";
                    c.Color = color;
                    c.Center = new GeoPoint(v[0], v[1]);
                    c.Radius = v[2];
                    shape = c;
                    return true;
                }
                case 3:
                {
                    if (v[2] <= 0)
                    {
                        error = "半径必须大于 0";
                        return false;
                    }
                    double a1 = v[3];
                    double a2 = v[4];
                    if (Math.Abs(a2 - a1) < 1e-9)
                    {
                        error = "起始角与终止角不能相同";
                        return false;
                    }
                    double sweep = GeometryAdvisor.Norm360(a2 - a1);
                    if (sweep < 1e-9)
                    {
                        sweep = 360.0;
                    }
                    double start = GeometryAdvisor.Norm360(a1);
                    ArcShape a = new ArcShape();
                    a.Layer = "输入";
                    a.Color = color;
                    a.Center = new GeoPoint(v[0], v[1]);
                    a.Radius = v[2];
                    a.StartAngle = start;
                    a.EndAngle = start + sweep;
                    shape = a;
                    return true;
                }
                case 5:
                {
                    if (v[2] <= 0)
                    {
                        error = "外半径必须大于 0";
                        return false;
                    }
                    if (v[3] <= 0 || v[3] >= v[2])
                    {
                        error = "内半径必须大于 0 且小于外半径";
                        return false;
                    }
                    int points = (int)Math.Round(v[4]);
                    if (Math.Abs(v[4] - points) >= 1e-6 || points < 3 || points > 100)
                    {
                        error = "角数必须为 3~100 的整数";
                        return false;
                    }
                    // The numbers are read in the frame the canvas scale shows, where +Y runs down the
                    // screen, so the point that makes the star stand upright goes towards -Y.
                    shape = ShapeBuilder.CreateStar(
                        new GeoPoint(v[0], v[1]),
                        v[2],
                        v[3],
                        points,
                        -Math.PI / 2.0,
                        "输入",
                        color);
                    return true;
                }
                default:
                    error = "不支持的图元类型";
                    return false;
            }
        }
    }
}
