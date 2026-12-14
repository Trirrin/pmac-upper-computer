using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using UpperComputer.Models;
using UpperComputer.Services;

namespace UpperComputer.Ui
{
    /// <summary>Modeless X/Y jog debug window; arrow keys transmit only while active and speed input is unfocused.</summary>
    public sealed class JogDebugForm : Form
    {
        internal const int LimitsRefreshPollInterval = 10;

        private readonly IPmacService _service;
        private readonly JogController _controller;
        private readonly Timer _pollTimer;

        private readonly Label _lblConnection;
        private readonly Label _lblFocusState;
        private readonly NumericUpDown _numSpeed;
        private readonly Button _btnApplySpeed;
        private readonly Button _btnStop;
        private readonly StageMapControl _stageMap;
        private readonly Label _lblPosition;
        private readonly Label _lblMotion;
        private readonly Label _lblHint;

        private bool _isWindowActive;
        private bool _jogLocked;
        private bool _polling;
        private int _pollsSinceLimitsRefresh;

        public JogDebugForm(IPmacService service)
        {
            if (service == null)
            {
                throw new ArgumentNullException("service");
            }

            _service = service;
            _controller = new JogController(service);

            Text = "手动点动调试 - X/Y 轴";
            Font = new Font("微软雅黑", 9f);
            ClientSize = new Size(580, 470);
            MinimumSize = new Size(480, 400);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            KeyPreview = true;

            Panel topPanel = new Panel
            {
                Dock = DockStyle.Top,
                Size = new Size(ClientSize.Width, 72),
                BackColor = SystemColors.Control
            };

            _lblConnection = new Label
            {
                AutoSize = true,
                Location = new Point(12, 10)
            };

            _lblFocusState = new Label
            {
                AutoSize = true,
                Location = new Point(116, 10)
            };

            Label lblSpeedTitle = new Label
            {
                Text = "速度 (mm/s):",
                AutoSize = true,
                Location = new Point(12, 41)
            };

            _numSpeed = new NumericUpDown
            {
                Location = new Point(98, 38),
                Width = 76,
                DecimalPlaces = 1,
                Increment = 1m,
                Minimum = (decimal)JogController.MinSpeedMmPerSec,
                Maximum = (decimal)JogController.MaxSpeedMmPerSec,
                Value = (decimal)JogController.DefaultSpeedMmPerSec
            };
            _numSpeed.Enter += SpeedInput_Enter;
            _numSpeed.Leave += SpeedInput_Leave;

            _btnApplySpeed = new Button
            {
                Text = "应用",
                Location = new Point(182, 37),
                Size = new Size(56, 24),
                TabStop = false
            };
            _btnApplySpeed.Click += BtnApplySpeed_Click;

            _btnStop = new Button
            {
                Text = "停止 (Esc)",
                Size = new Size(88, 26),
                Location = new Point(ClientSize.Width - 100, 36),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                TabStop = false
            };
            _btnStop.Click += BtnStop_Click;

            topPanel.Controls.Add(_lblConnection);
            topPanel.Controls.Add(_lblFocusState);
            topPanel.Controls.Add(lblSpeedTitle);
            topPanel.Controls.Add(_numSpeed);
            topPanel.Controls.Add(_btnApplySpeed);
            topPanel.Controls.Add(_btnStop);

            Panel bottomPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                BackColor = SystemColors.Control
            };

            _lblPosition = new Label
            {
                AutoSize = true,
                Location = new Point(12, 6),
                Font = new Font("Consolas", 9.5f),
                Text = "X = N/A   Y = N/A"
            };

            _lblMotion = new Label
            {
                AutoSize = true,
                Location = new Point(310, 6),
                Text = "状态: 静止"
            };

            _lblHint = new Label
            {
                AutoSize = true,
                Location = new Point(12, 29),
                ForeColor = SystemColors.GrayText,
                Text = "焦点在本窗口非速度框时：方向键按下运动（右 +X / 上 -Y）、松开即停；Esc / Space 急停"
            };

            bottomPanel.Controls.Add(_lblPosition);
            bottomPanel.Controls.Add(_lblMotion);
            bottomPanel.Controls.Add(_lblHint);

            Panel mapContainer = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12, 4, 12, 4),
                BackColor = SystemColors.Control
            };

            _stageMap = new StageMapControl { Dock = DockStyle.Fill };
            _stageMap.Enter += delegate { UpdateVisualState(); };
            mapContainer.Controls.Add(_stageMap);

            Controls.Add(mapContainer);
            Controls.Add(topPanel);
            Controls.Add(bottomPanel);

            _pollTimer = new Timer { Interval = 100 };
            _pollTimer.Tick += PollTimer_Tick;

            RefreshLimits();
            UpdateVisualState();
        }

        internal StageMapControl StageMap { get { return _stageMap; } }
        internal NumericUpDown SpeedInput { get { return _numSpeed; } }
        internal Button StopButton { get { return _btnStop; } }
        internal bool IsJogMoving { get { return _controller.IsMoving; } }
        internal bool IsKeyboardJogArmed { get { return _isWindowActive && !IsSpeedInputFocused(); } }

        /// <summary>Set while a motion program owns the axes: arrow keys no longer jog, Esc still stops.</summary>
        public bool JogLocked
        {
            get { return _jogLocked; }
            set
            {
                _jogLocked = value;
                if (value)
                {
                    _controller.StopAll(false);
                }
                UpdateVisualState();
            }
        }

        public void StopMotionBeforeDisconnect()
        {
            _controller.StopAll(false);
            UpdateVisualState();
        }

        public void OnConnectionChanged()
        {
            _controller.OnConnectionChanged();
            RefreshLimits();
            PollPositionNow();
            UpdateVisualState();
        }

        internal void PollPositionNow()
        {
            if (_polling)
            {
                return;
            }
            _polling = true;
            try
            {
                _stageMap.IsConnected = _service.IsConnected;
                if (!_service.IsConnected)
                {
                    _stageMap.SetPosition(null, null);
                    _lblPosition.Text = "X = N/A   Y = N/A";
                    return;
                }

                double xMm;
                double yMm;
                if (PmacStageTelemetry.TryReadPosition(_service, out xMm, out yMm))
                {
                    _stageMap.SetPosition(xMm, yMm);
                    _lblPosition.Text = string.Format("X = {0,7:F2} mm   Y = {1,7:F2} mm", xMm, yMm);
                }

                _pollsSinceLimitsRefresh++;
                if (_pollsSinceLimitsRefresh >= LimitsRefreshPollInterval)
                {
                    RefreshLimits();
                }
            }
            finally
            {
                _polling = false;
            }
        }

        private void RefreshLimits()
        {
            _pollsSinceLimitsRefresh = 0;
            _stageMap.IsConnected = _service.IsConnected;
            StageBounds next = PmacStageTelemetry.ReadSoftLimits(_service);
            StageBounds cur = _stageMap.SoftLimits;
            if (cur.FromController != next.FromController
                || Math.Abs(cur.XMinMm - next.XMinMm) > 1e-6
                || Math.Abs(cur.XMaxMm - next.XMaxMm) > 1e-6
                || Math.Abs(cur.YMinMm - next.YMinMm) > 1e-6
                || Math.Abs(cur.YMaxMm - next.YMaxMm) > 1e-6)
            {
                _stageMap.SoftLimits = next;
            }
        }

        private bool IsSpeedInputFocused()
        {
            return ActiveControl == _numSpeed || _numSpeed.ContainsFocus;
        }

        private void ApplySpeedFromInput(bool returnFocusToMap)
        {
            double applied = _controller.SetSpeed((double)_numSpeed.Value);
            _numSpeed.Value = (decimal)applied;
            if (returnFocusToMap)
            {
                _stageMap.Focus();
            }
            UpdateVisualState();
        }

        private void SpeedInput_Enter(object sender, EventArgs e)
        {
            _controller.StopAll(false);
            UpdateVisualState();
        }

        private void SpeedInput_Leave(object sender, EventArgs e)
        {
            ApplySpeedFromInput(false);
        }

        private void BtnApplySpeed_Click(object sender, EventArgs e)
        {
            ApplySpeedFromInput(true);
        }

        private void BtnStop_Click(object sender, EventArgs e)
        {
            _controller.StopAll(true);
            _stageMap.Focus();
            UpdateVisualState();
        }

        private void PollTimer_Tick(object sender, EventArgs e)
        {
            if (Visible)
            {
                PollPositionNow();
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            RefreshLimits();
            PollPositionNow();
            _stageMap.Focus();
            _pollTimer.Start();
            UpdateVisualState();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            _isWindowActive = true;
            UpdateVisualState();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            _isWindowActive = false;
            _controller.StopAll(false);
            UpdateVisualState();
            base.OnDeactivate(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys keyCode = keyData & Keys.KeyCode;

            if (keyCode == Keys.Escape)
            {
                _controller.StopAll(true);
                _stageMap.Focus();
                UpdateVisualState();
                return true;
            }

            if (_jogLocked)
            {
                return base.ProcessCmdKey(ref msg, keyData);
            }

            if (IsSpeedInputFocused())
            {
                if (keyCode == Keys.Enter)
                {
                    ApplySpeedFromInput(true);
                    return true;
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            if (!_isWindowActive)
            {
                return base.ProcessCmdKey(ref msg, keyData);
            }

            if (keyCode == Keys.Space)
            {
                _controller.StopAll(true);
                UpdateVisualState();
                return true;
            }

            if (keyCode == Keys.Menu)
            {
                _controller.StopAll(false);
                UpdateVisualState();
                return base.ProcessCmdKey(ref msg, keyData);
            }

            JogKey jogKey;
            if (TryMapArrowKey(keyData, out jogKey))
            {
                _controller.HandleKeyDown(jogKey);
                UpdateVisualState();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            JogKey jogKey;
            if (TryMapArrowKey(e.KeyCode, out jogKey))
            {
                _controller.HandleKeyUp(jogKey);
                UpdateVisualState();
                e.Handled = true;
            }
            base.OnKeyUp(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _pollTimer.Stop();
            _controller.StopAll(false);
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _pollTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        private static bool TryMapArrowKey(Keys key, out JogKey jogKey)
        {
            switch (key)
            {
                case Keys.Left: jogKey = JogKey.Left; return true;
                case Keys.Right: jogKey = JogKey.Right; return true;
                case Keys.Up: jogKey = JogKey.Up; return true;
                case Keys.Down: jogKey = JogKey.Down; return true;
                default: jogKey = JogKey.Left; return false;
            }
        }

        private void UpdateVisualState()
        {
            bool connected = _service.IsConnected;
            bool armed = IsKeyboardJogArmed;

            _lblConnection.Text = connected ? "连接: 已连接" : "连接: 未连接";
            _lblConnection.ForeColor = connected ? SystemColors.ControlText : SystemColors.GrayText;

            if (!connected)
            {
                _lblFocusState.Text = "键盘: 未连接";
                _lblFocusState.ForeColor = SystemColors.GrayText;
            }
            else if (_jogLocked)
            {
                _lblFocusState.Text = "键盘: 实机程序运行中，已锁定";
                _lblFocusState.ForeColor = SystemColors.GrayText;
            }
            else if (IsSpeedInputFocused())
            {
                _lblFocusState.Text = "键盘: 编辑速度中（按 Enter 或点地图区恢复）";
                _lblFocusState.ForeColor = SystemColors.GrayText;
            }
            else if (_isWindowActive)
            {
                _lblFocusState.Text = "键盘: 已激活";
                _lblFocusState.ForeColor = SystemColors.ControlText;
            }
            else
            {
                _lblFocusState.Text = "键盘: 窗口未聚焦";
                _lblFocusState.ForeColor = SystemColors.GrayText;
            }

            _stageMap.IsConnected = connected;
            _stageMap.KeyboardActive = connected && armed && !_jogLocked;
            _stageMap.ActiveX = _controller.XDirection;
            _stageMap.ActiveY = _controller.YDirection;

            _lblMotion.Text = FormatMotionText(_controller.XDirection, _controller.YDirection);
            _lblMotion.ForeColor = SystemColors.ControlText;

            if (!string.IsNullOrEmpty(_controller.LastError))
            {
                _lblHint.Text = "命令错误: " + _controller.LastError;
                _lblHint.ForeColor = Color.FromArgb(175, 45, 45);
            }
            else
            {
                _lblHint.Text = "焦点在本窗口非速度框时：方向键按下运动（右 +X / 上 -Y）、松开即停；Esc / Space 急停";
                _lblHint.ForeColor = SystemColors.GrayText;
            }
        }

        private static string FormatMotionText(JogDirection xDir, JogDirection yDir)
        {
            if (xDir == JogDirection.None && yDir == JogDirection.None)
            {
                return "状态: 静止";
            }

            StringBuilder sb = new StringBuilder("运动中: ");
            if (xDir == JogDirection.Positive) sb.Append("→ (+X) ");
            else if (xDir == JogDirection.Negative) sb.Append("← (-X) ");
            if (yDir == JogDirection.Negative) sb.Append("↑ (-Y)");
            else if (yDir == JogDirection.Positive) sb.Append("↓ (+Y)");
            return sb.ToString().TrimEnd();
        }
    }
}
