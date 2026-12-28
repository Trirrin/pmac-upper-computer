using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using UpperComputer.Models;
using UpperComputer.Services;

namespace UpperComputer.Ui
{
    public partial class MainForm : Form
    {
        private readonly IPmacService _service;
        private readonly Func<IReadOnlyList<int>> _otherInstances;
        private readonly JogController _jog;
        private bool _jogEnabled;
        private bool _goZeroActive;
        private double? _savedGoZeroSpeedX;
        private double? _savedGoZeroSpeedY;
        /// <summary>Set by 回零 and cleared once a poll sees how that cycle ended or the link is dropped.</summary>
        private bool _homingResultAwaited;
        private PathPlanningPane _pathPlanningPane;
        private string _projectPath;
        private string _toolHint = "就绪";
        private bool _dirty;
        private bool _loading;
        private const string BaseTitle = "上位机数控工艺软件";
        private const double GoZeroSpeedMmPerSec = 30.0;
        private static readonly Color ErrorRed = Color.FromArgb(175, 45, 45);

        public MainForm()
            : this(new PmacPcommService())
        {
        }

        internal MainForm(IPmacService service, Func<IReadOnlyList<int>> otherInstances = null)
        {
            InitializeComponent();

            _service = service ?? new PmacPcommService();
            _otherInstances = otherInstances ?? HostInstances.OtherThanCurrent;
            _jog = new JogController(_service);
            canvasPanel1.Mapper = new CoordinateMapper(new MapConfig());
            canvasPanel1.SelectionChanged += CanvasSelectionChanged;
            canvasPanel1.ShapesChanged += CanvasShapesChanged;
            canvasPanel1.HintChanged += CanvasHintChanged;
            canvasPanel1.NoticeChanged += CanvasNoticeChanged;
            inputPanel1.ShapeReady += InputPanelShapeReady;
            inputPanel1.Message += InputPanelMessage;

            timer1.Start();
            _loading = true;
            UpdateUi(_service.GetStatus());
            SelectTool(ToolMode.Select);
            canvasPanel1.ResetView();
            CanvasShapesChanged();
            CanvasHintChanged(null);
            _loading = false;
            SetDirty(false);
        }

        /// <summary>
        /// The planning pane is built on load, not in the constructor: <see cref="MachineSettingsPath"/>
        /// is set only after the base constructor has run. Load is raised inside Show(), unlike Shown,
        /// which never comes in a test host.
        /// </summary>
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (_pathPlanningPane == null)
            {
                BuildWorkPage();
            }
        }

        /// <summary>
        /// Drawing and planning share one canvas: the pane fills the window, its centre host takes the
        /// canvas and the input bar, and the stage limits, paths and tool are drawn on the canvas as an overlay.
        /// </summary>
        private void BuildWorkPage()
        {
            _pathPlanningPane = new PathPlanningPane(
                delegate { return canvasPanel1.Shapes; },
                _service,
                canvasPanel1,
                machineSettingsPath: MachineSettingsPath);
            _pathPlanningPane.OtherInstances = _otherInstances;
            _pathPlanningPane.MachineStateChanged += OnPathPlanningMachineStateChanged;
            _pathPlanningPane.Dock = DockStyle.Fill;
            Controls.Add(_pathPlanningPane);
            // Docking is laid out from the end of the collection, so the filling pane must come first to take what is left.
            _pathPlanningPane.BringToFront();

            canvasPanel1.Dock = DockStyle.Fill;
            _pathPlanningPane.CanvasHost.Controls.Add(canvasPanel1);
            inputPanel1.Dock = DockStyle.Bottom;
            _pathPlanningPane.CanvasHost.Controls.Add(inputPanel1);

            // Nothing is drawn yet, so the view shows the stage the overlay frames.
            if (canvasPanel1.Shapes.Count == 0)
            {
                canvasPanel1.FitToView();
            }
        }

        // ---------------- 工具切换 ----------------

        private void btnTool_Click(object sender, EventArgs e)
        {
            ToolStripButton btn = sender as ToolStripButton;
            if (btn == null || btn.Tag == null)
            {
                return;
            }
            ToolMode mode = (ToolMode)Enum.Parse(typeof(ToolMode), btn.Tag.ToString());
            SelectTool(mode);
        }

        private void SelectTool(ToolMode mode)
        {
            canvasPanel1.Tool = mode;
            canvasPanel1.Focus();
            ToolStripButton[] buttons = new ToolStripButton[]
            {
                btnSelect, btnLine, btnRectangle, btnCircle, btnArc, btnPolyline, btnStar, btnFreehand
            };
            foreach (ToolStripButton b in buttons)
            {
                b.Checked = b.Tag != null && b.Tag.ToString() == mode.ToString();
            }
            selectToolStripMenuItem.Checked = mode == ToolMode.Select;
            lineToolStripMenuItem.Checked = mode == ToolMode.Line;
            rectangleToolStripMenuItem.Checked = mode == ToolMode.Rectangle;
            circleToolStripMenuItem.Checked = mode == ToolMode.Circle;
            arcToolStripMenuItem.Checked = mode == ToolMode.Arc;
            polylineToolStripMenuItem.Checked = mode == ToolMode.Polyline;
            starToolStripMenuItem.Checked = mode == ToolMode.Star;
            freehandToolStripMenuItem.Checked = mode == ToolMode.Freehand;
        }

        private void editToolItem_Click(object sender, EventArgs e)
        {
            ToolStripMenuItem item = sender as ToolStripMenuItem;
            if (item == null || item.Tag == null)
            {
                return;
            }
            SelectTool((ToolMode)Enum.Parse(typeof(ToolMode), item.Tag.ToString()));
        }

        // ---------------- 画布事件 ----------------

        private void CanvasSelectionChanged()
        {
            GeoShape s = canvasPanel1.Selected;
            tsslHint.Text = s == null
                ? "未选中图元"
                : string.Format("已选中 {0}　图层 {1}", s.Type, s.Layer);
            btnDelete.Enabled = s != null;
            deleteToolStripMenuItem.Enabled = s != null;
        }

        private void CanvasShapesChanged()
        {
            string text = string.Format("图元 {0}", canvasPanel1.Shapes.Count);
            tsslCount.Text = text;
            lblCount.Text = canvasPanel1.Shapes.Count.ToString();
            btnUndo.Enabled = canvasPanel1.CanUndo;
            undoTooStripMenuItem.Enabled = canvasPanel1.CanUndo;
            lblScale.Text = canvasPanel1.Mapper.Config.Scale.ToString("F2") + " px/mm";
            if (!_loading)
            {
                SetDirty(true);
            }
        }

        /// <summary>脏标记与标题星号：关闭时据此决定是否询问保存。</summary>
        private void SetDirty(bool dirty)
        {
            _dirty = dirty;
            string name = string.IsNullOrEmpty(_projectPath) ? BaseTitle : BaseTitle + " - " + Path.GetFileName(_projectPath);
            Text = dirty ? name + " *" : name;
        }

        /// <summary>只有"有图元且被改过"才算需要提示保存；空白画布永远不打扰用户。</summary>
        private bool HasUnsavedChanges
        {
            get { return _dirty && canvasPanel1.Shapes.Count > 0; }
        }

        private void CanvasHintChanged(string hint)
        {
            if (string.IsNullOrEmpty(hint))
            {
                return;
            }
            _toolHint = hint;
            if (string.IsNullOrEmpty(canvasPanel1.Notice))
            {
                tsslHint.Text = hint;
            }
        }

        private void CanvasNoticeChanged(string notice)
        {
            tsslHint.Text = string.IsNullOrEmpty(notice) ? _toolHint : "提示：" + notice;
        }

        /// <summary>操作结果 / 输入错误：底部状态栏已隐藏，改在画布右下提示牌上停留 3 秒。</summary>
        private void SetAlarm(string text)
        {
            tsslAlarm.Text = text;
            canvasPanel1.FlashNotice(text);
        }

        private void UpdateScaleLabel()
        {
            lblScale.Text = canvasPanel1.Mapper.Config.Scale.ToString("F2") + " px/mm";
        }

        private void canvasPanel1_MouseMove(object sender, MouseEventArgs e)
        {
            GeoPoint m = canvasPanel1.Mapper.PixelToMachine(new GeoPoint(e.X, e.Y));
            tsslCoord.Text = string.Format("X={0:F2}  Y={1:F2}", m.X, m.Y);
        }

        private void canvasPanel1_MouseClick(object sender, MouseEventArgs e)
        {
            UpdateScaleLabel();
        }

        // ---------------- 文件 ----------------

        private void newToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (HasUnsavedChanges && !ConfirmDiscard())
            {
                return;
            }
            _loading = true;
            canvasPanel1.ResetDocument(null);
            _loading = false;
            _projectPath = null;
            SetDirty(false);
        }

        private void btnOpen_Click(object sender, EventArgs e)
        {
            OpenFile(false);
        }

        private void openProjectToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenFile(true);
        }

        private void OpenFile(bool projectFirst)
        {
            if (HasUnsavedChanges && !ConfirmDiscard())
            {
                return;
            }
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = projectFirst ? "打开工程文件" : "打开图形文件";
                dlg.Filter = "CAD 图纸|*.dwg;*.dxf|DWG 图纸|*.dwg|DXF 图纸|*.dxf|工程文件|*.ucg|所有文件|*.*";
                dlg.FilterIndex = projectFirst ? 4 : 1;
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                LoadFile(dlg.FileName);
            }
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(_projectPath))
            {
                SaveAs();
                return;
            }
            SaveProject(_projectPath);
        }

        private void saveAsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            SaveAs();
        }

        private bool SaveAs()
        {
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "保存工程";
                dlg.Filter = "工程文件|*.ucg";
                dlg.FileName = "drawing" + ShapeFile.Extension;
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    return false;
                }
                return SaveProject(dlg.FileName);
            }
        }

        private bool SaveProject(string path)
        {
            try
            {
                ShapeFile.Save(path, canvasPanel1.Shapes);
                _projectPath = path;
                SetDirty(false);
                SetAlarm("已保存 " + Path.GetFileName(path));
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        /// <summary>保存当前工程；无路径时另存为。返回 false 表示用户取消或保存失败。</summary>
        private bool SaveCurrent()
        {
            return string.IsNullOrEmpty(_projectPath) ? SaveAs() : SaveProject(_projectPath);
        }

        /// <summary>有未保存修改时的二次确认：返回 false 表示用户取消当前操作。</summary>
        private bool ConfirmDiscard()
        {
            DialogResult r = MessageBox.Show("当前图形尚未保存，是否保存？", "未保存的修改",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel)
            {
                return false;
            }
            if (r == DialogResult.No)
            {
                return true;
            }
            return SaveCurrent();
        }

        /// <summary>坐标输入条：常驻底部；Ctrl+I 首次聚焦输入框，再按一次收起。</summary>
        private void inputCoordToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!inputPanel1.Visible)
            {
                inputPanel1.Visible = true;
                inputPanel1.FocusFirstBox();
                return;
            }

            // 已可见：焦点不在输入条上就先聚焦，已在输入条上则收起（不打断画布操作）
            Control focused = FocusedControl;
            bool inPanel = focused != null && inputPanel1.Contains(focused);
            if (!inPanel)
            {
                inputPanel1.FocusFirstBox();
            }
            else
            {
                inputPanel1.Visible = false;
                canvasPanel1.Focus();
            }
        }

        private void InputPanelShapeReady(GeoShape shape)
        {
            canvasPanel1.AddShapeFromCoordinateInput(shape);
            canvasPanel1.Focus();
            SetAlarm("已按坐标生成 " + GeoShapeName(shape));
        }

        private void InputPanelMessage(string message)
        {
            SetAlarm(message);
        }

        private static string GeoShapeName(GeoShape s)
        {
            switch (s.Type)
            {
                case ShapeType.Line: return "直线";
                case ShapeType.Rectangle: return "矩形";
                case ShapeType.Circle: return "圆";
                case ShapeType.Arc: return "圆弧";
                default: return "折线";
            }
        }

        private void exportDxfToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (canvasPanel1.Shapes.Count == 0)
            {
                MessageBox.Show("当前没有图元可导出。", "导出", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "导出 DXF 图纸（单位毫米，CAD 可直接打开）";
                dlg.Filter = "DXF 图纸|*.dxf";
                dlg.FileName = "part.dxf";
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                try
                {
                    DxfWriter.Save(dlg.FileName, canvasPanel1.Shapes);
                    SetAlarm(string.Format("已导出 DXF，共 {0} 个图元", canvasPanel1.Shapes.Count));
                }
                catch (Exception ex)
                {
                    MessageBox.Show("导出失败：" + ex.Message, "导出 DXF", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void exportDwgToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (canvasPanel1.Shapes.Count == 0)
            {
                MessageBox.Show("当前没有图元可导出。", "导出", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "导出 DWG 图纸（AutoCAD 2018 格式，单位毫米）";
                dlg.Filter = "DWG 图纸|*.dwg";
                dlg.FileName = "part.dwg";
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                try
                {
                    Cursor = Cursors.WaitCursor;
                    DwgWriterEx.Save(dlg.FileName, canvasPanel1.Shapes);
                    Cursor = Cursors.Default;
                    SetAlarm(string.Format("已导出 DWG，共 {0} 个图元", canvasPanel1.Shapes.Count));
                }
                catch (Exception ex)
                {
                    Cursor = Cursors.Default;
                    MessageBox.Show("导出失败：" + ex.Message, "导出 DWG", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        // ---------------- 编辑与视图 ----------------
        private void btnUndo_Click(object sender, EventArgs e)
        {
            canvasPanel1.Undo();
            CanvasSelectionChanged();
        }

        private void btnDelete_Click(object sender, EventArgs e)
        {
            canvasPanel1.DeleteSelected();
        }

        private void clearToolStripMenuItem_Click(object sender, EventArgs e)
        {
            canvasPanel1.ClearAll();
        }

        private void btnFit_Click(object sender, EventArgs e)
        {
            canvasPanel1.FitToView();
            UpdateScaleLabel();
        }

        private void zoomInToolStripMenuItem_Click(object sender, EventArgs e)
        {
            canvasPanel1.Zoom(1.25);
            UpdateScaleLabel();
        }

        private void zoomOutToolStripMenuItem_Click(object sender, EventArgs e)
        {
            canvasPanel1.Zoom(0.8);
            UpdateScaleLabel();
        }

        private void resetViewToolStripMenuItem_Click(object sender, EventArgs e)
        {
            canvasPanel1.ResetView();
            UpdateScaleLabel();
        }

        private void gridToolStripMenuItem_Click(object sender, EventArgs e)
        {
            canvasPanel1.ShowGrid = gridToolStripMenuItem.Checked;
            canvasPanel1.Invalidate();
        }

        private void axisToolStripMenuItem_Click(object sender, EventArgs e)
        {
            canvasPanel1.ShowAxes = axisToolStripMenuItem.Checked;
            canvasPanel1.Invalidate();
        }

        private void readoutToolStripMenuItem_Click(object sender, EventArgs e)
        {
            canvasPanel1.ShowMouseReadout = readoutToolStripMenuItem.Checked;
            canvasPanel1.Invalidate();
        }

        private void snapToolStripMenuItem_Click(object sender, EventArgs e)
        {
            canvasPanel1.SnapToGrid = snapToolStripMenuItem.Checked;
        }

        // ---------------- 通信 ----------------

        private void btnConnect_Click(object sender, EventArgs e)
        {
            bool ok = _service.Connect();
            btnConnect.Enabled = !ok;
            btnDisconnect.Enabled = ok;
            _jog.OnConnectionChanged();
            UpdateUi(_service.GetStatus());
            if (_pathPlanningPane != null && !_pathPlanningPane.IsDisposed)
            {
                _pathPlanningPane.OnConnectionChanged();
            }
        }

        private void btnDisconnect_Click(object sender, EventArgs e)
        {
            StopMachineMotion();
            _jog.StopAll(false);
            RestoreGoZeroSpeedIfNeeded();
            _service.Disconnect();
            _jog.OnConnectionChanged();
            btnConnect.Enabled = true;
            btnDisconnect.Enabled = false;
            UpdateUi(_service.GetStatus());
            if (_pathPlanningPane != null && !_pathPlanningPane.IsDisposed)
            {
                _pathPlanningPane.OnConnectionChanged();
            }
        }

        private void btnHome_Click(object sender, EventArgs e)
        {
            if (!_service.IsConnected)
            {
                SetAlarm("请先连接控制器");
                return;
            }
            string r1 = _service.SendCommand("ENABLE PLC 14");
            string r2 = _service.SendCommand("P3000=1");
            if (PmacStageTelemetry.IsErrorResponse(r1) || PmacStageTelemetry.IsErrorResponse(r2))
            {
                SetAlarm("回零启动失败：" + (PmacStageTelemetry.IsErrorResponse(r2) ? r2 : r1));
                return;
            }
            SetAlarm("已启动回零");
            _homingResultAwaited = true;
        }

        private void btnGoZero_Click(object sender, EventArgs e)
        {
            if (!_service.IsConnected)
            {
                SetAlarm("请先连接控制器");
                return;
            }
            _jog.StopAll(false);
            if (!_goZeroActive)
            {
                double sx;
                double sy;
                if (PmacStageTelemetry.TryReadJogSpeeds(_service, out sx, out sy))
                {
                    _savedGoZeroSpeedX = sx;
                    _savedGoZeroSpeedY = sy;
                }
                else
                {
                    _savedGoZeroSpeedX = null;
                    _savedGoZeroSpeedY = null;
                }
            }

            string speedResp = _service.SendCommand(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "I122={0:0.###} I222={0:0.###}",
                GoZeroSpeedMmPerSec));
            if (PmacStageTelemetry.IsErrorResponse(speedResp))
            {
                RestoreGoZeroSpeedIfNeeded();
                SetAlarm("设置回零点速度失败：" + speedResp);
                return;
            }

            string resp = _service.SendCommand("#1J=0 #2J=0");
            if (PmacStageTelemetry.IsErrorResponse(resp))
            {
                RestoreGoZeroSpeedIfNeeded();
                SetAlarm("回到零点失败：" + resp);
                return;
            }

            _goZeroActive = true;
            SetAlarm("正在回到零点（30 mm/s）");
        }

        private void RestoreGoZeroSpeedIfNeeded()
        {
            bool shouldRestore = _goZeroActive || _savedGoZeroSpeedX.HasValue || _savedGoZeroSpeedY.HasValue;
            double? sx = _savedGoZeroSpeedX;
            double? sy = _savedGoZeroSpeedY;
            _goZeroActive = false;
            _savedGoZeroSpeedX = null;
            _savedGoZeroSpeedY = null;

            if (shouldRestore && _service.IsConnected && sx.HasValue && sy.HasValue)
            {
                _service.SendCommand(string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "I122={0:0.###} I222={1:0.###}",
                    sx.Value,
                    sy.Value));
            }
        }

        private void btnStop_Click(object sender, EventArgs e)
        {
            if (!_service.IsConnected)
            {
                return;
            }
            // #nJ/ only ends a jog, so a running motion program has to be stopped first.
            StopMachineMotion();
            _jog.StopAll(false);
            _service.SendCommand("P3000=0");
            _service.SendCommand("#1J/ #2J/");
            RestoreGoZeroSpeedIfNeeded();
            SetAlarm("已停止运动");
        }

        /// <summary>Stops a motion program started from the path-planning workbench and waits until the axes are confirmed still.</summary>
        private void StopMachineMotion()
        {
            if (_pathPlanningPane != null && !_pathPlanningPane.IsDisposed)
            {
                _pathPlanningPane.StopMachineMotion();
            }
        }

        private bool IsMachineBusy()
        {
            return _pathPlanningPane != null
                && !_pathPlanningPane.IsDisposed
                && _pathPlanningPane.IsMachineMotionActive;
        }

        private void OnPathPlanningMachineStateChanged()
        {
            UpdateUi(_service.GetStatus());
        }

        // ---------------- Jog pad ----------------

        private static JogKey JogKeyOf(object button)
        {
            return (JogKey)Enum.Parse(typeof(JogKey), ((Button)button).Tag.ToString());
        }

        /// <summary>Holding a button moves the axis, releasing it stops the axis.</summary>
        private void btnJog_MouseDown(object sender, MouseEventArgs e)
        {
            // A disabled button gets no mouse events, but the pad's state is not left to that alone.
            if (e.Button != MouseButtons.Left || !_jogEnabled)
            {
                return;
            }
            _jog.HandleKeyDown(JogKeyOf(sender));
            if (_jog.LastError != null)
            {
                // The controller's refusal starts with BEL and ends with a line break; neither belongs on the notice.
                SetAlarm("点动被拒绝：" + _jog.LastError.Replace("\a", "").Trim());
            }
        }

        private void btnJog_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
            {
                return;
            }
            _jog.HandleKeyUp(JogKeyOf(sender));
        }

        private void btnJog_MouseLeave(object sender, EventArgs e)
        {
            // Dragged off while holding: the release lands somewhere else, so the axis stops here.
            _jog.HandleKeyUp(JogKeyOf(sender));
        }

        private void btnJog_MouseCaptureChanged(object sender, EventArgs e)
        {
            // Capture taken away by another window: the release is not going to arrive.
            if (!((Button)sender).Capture)
            {
                _jog.HandleKeyUp(JogKeyOf(sender));
            }
        }

        private void ApplyJogSpeed()
        {
            numJogSpeed.Value = (decimal)_jog.SetSpeed((double)numJogSpeed.Value);
        }

        private void numJogSpeed_Leave(object sender, EventArgs e)
        {
            ApplyJogSpeed();
        }

        private void numJogSpeed_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                ApplyJogSpeed();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        /// <summary>Where the path-planning workbench keeps its machine settings; null is the default file.</summary>
        internal string MachineSettingsPath { get; set; }

        internal PathPlanningPane ActivePathPlanningPane
        {
            get { return _pathPlanningPane; }
        }

        private void exitToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            UpdateUi(_service.GetStatus());
            canvasPanel1.TickNotice();
            // 缩放/适应后比例会变，这里顺带刷新，保证右侧显示与实际一致
            lblScale.Text = canvasPanel1.Mapper.Config.Scale.ToString("F2") + " px/mm";
        }

        private void UpdateUi(MachineStatus status)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<MachineStatus>(UpdateUi), status);
                return;
            }

            bool connected = _service.IsConnected;
            bool atZero = status.PosX.HasValue && status.PosY.HasValue
                && Math.Abs(status.PosX.Value) <= 0.05
                && Math.Abs(status.PosY.Value) <= 0.05;
            if (_goZeroActive && (!connected || atZero))
            {
                RestoreGoZeroSpeedIfNeeded();
            }
            // While a motion program owns the axes, homing and returning to zero must stay out of its way.
            bool machineBusy = IsMachineBusy();
            btnHome.Enabled = connected && status.IsHomed != true && !machineBusy;
            btnGoZero.Enabled = connected && status.IsHomed == true && !atZero && !machineBusy;
            btnStop.Enabled = connected;
            tsslConnection.Text = status.ConnectionText;
            lblPos.Text = status.PosX.HasValue && status.PosY.HasValue
                ? string.Format("X={0:F2}  Y={1:F2}", status.PosX.Value, status.PosY.Value)
                : "N/A";
            lblHome.Text = status.IsHomed.HasValue
                ? (status.IsHomed.Value ? "已回零" : "未回零")
                : "N/A";
            UpdateHomingFault(status, connected);
            UpdateJogPad(connected, machineBusy, status);
            if (_pathPlanningPane != null && !_pathPlanningPane.IsDisposed)
            {
                // The canvas shows the axes' position; a status that did not come back whole keeps the last one.
                if (status.PosX.HasValue && status.PosY.HasValue)
                {
                    _pathPlanningPane.SetLivePosition(status.PosX, status.PosY);
                }
                else if (!connected)
                {
                    _pathPlanningPane.SetLivePosition(null, null);
                }
            }
        }

        /// <summary>
        /// The pad works while the link is up and nothing else owns the axes: not a motion program, and not
        /// a homing cycle, whose moves a jog on the same motor would cut into.
        /// </summary>
        private void UpdateJogPad(bool connected, bool machineBusy, MachineStatus status)
        {
            bool homing = status.HomingState.HasValue && PmacHomingCycle.IsInProgress(status.HomingState.Value);
            bool enabled = connected && !machineBusy && !homing;
            if (!enabled && _jogEnabled)
            {
                _jog.StopAll(false);
            }
            _jogEnabled = enabled;
            btnJogUp.Enabled = enabled;
            btnJogDown.Enabled = enabled;
            btnJogLeft.Enabled = enabled;
            btnJogRight.Enabled = enabled;
            numJogSpeed.Enabled = connected;
        }

        /// <summary>
        /// Keeps the 回零故障 row equal to what homing PLC 14 has latched in P3000 (900 + P3007). The PLC keeps
        /// it there until P3000 is written again, which 停止 or the next 回零 does. A cycle this window started
        /// also puts its reason on the canvas notice when it fails; a fault latched before is shown in the row only.
        /// </summary>
        private void UpdateHomingFault(MachineStatus status, bool connected)
        {
            if (!connected)
            {
                _homingResultAwaited = false;
                ShowHomingFault("N/A", false);
                return;
            }

            // An answer that did not come back whole says nothing; what was read before stays.
            if (!status.HomingState.HasValue)
            {
                return;
            }

            int state = status.HomingState.Value;
            if (PmacHomingCycle.IsInProgress(state))
            {
                ShowHomingFault("无", false);
                return;
            }

            bool awaited = _homingResultAwaited;
            _homingResultAwaited = false;

            int faultCode;
            if (!PmacHomingCycle.TryGetFaultCode(state, out faultCode))
            {
                ShowHomingFault("无", false);
                return;
            }

            string reason = state + " " + PmacHomingCycle.DescribeFault(faultCode);
            ShowHomingFault(reason, true);
            if (awaited)
            {
                SetAlarm("回零故障 " + reason);
            }
        }

        private void ShowHomingFault(string text, bool isFault)
        {
            if (lblHomeFault.Text != text)
            {
                lblHomeFault.Text = text;
                toolTip1.SetToolTip(lblHomeFault, isFault ? text : string.Empty);
            }
            lblHomeFault.ForeColor = isFault ? ErrorRed : SystemColors.ControlText;
        }

        /// <summary>
        /// The deepest control along the logical ActiveControl chain. Win32 focus is unreliable here: the
        /// canvas lives inside the planning pane, and a background process (or test host) cannot take the
        /// foreground, so <see cref="Control.Focused"/> reads false even right after Focus().
        /// </summary>
        internal Control FocusedControl
        {
            get
            {
                Control current = ActiveControl;
                while (current is ContainerControl container
                    && container.ActiveControl != null
                    && container.ActiveControl != current)
                {
                    current = container.ActiveControl;
                }
                return current;
            }
        }

        private bool IsTextInputFocused()
        {
            return FocusedControl is TextBoxBase;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (IsTextInputFocused() && (keyData == Keys.Delete || keyData == (Keys.Control | Keys.Z)))
            {
                return false;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>
        /// Losing the window may lose the release of a jog button that is still held, so any jogging stops.
        /// </summary>
        protected override void OnDeactivate(EventArgs e)
        {
            _jog.StopAll(false);
            base.OnDeactivate(e);
        }

        private void MainForm_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete)
            {
                if (IsTextInputFocused())
                {
                    return;
                }
                canvasPanel1.DeleteSelected();
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.Z)
            {
                if (IsTextInputFocused())
                {
                    return;
                }
                canvasPanel1.Undo();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                canvasPanel1.CancelCurrent();
            }
            else if (FocusedControl == canvasPanel1)
            {
                // 画布有焦点时 WASD / 方向键平移视图；输入条里打字不拦截
                int step = 48;
                switch (e.KeyCode)
                {
                    case Keys.A:
                    case Keys.Left:
                        canvasPanel1.PanBy(step, 0);
                        break;
                    case Keys.D:
                    case Keys.Right:
                        canvasPanel1.PanBy(-step, 0);
                        break;
                    case Keys.W:
                    case Keys.Up:
                        canvasPanel1.PanBy(0, step);
                        break;
                    case Keys.S:
                    case Keys.Down:
                        canvasPanel1.PanBy(0, -step);
                        break;
                    default:
                        return;
                }
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        /// <summary>画布公开给命令行截图用（设置视图中心与比例）。</summary>
        public CanvasPanel Canvas
        {
            get { return canvasPanel1; }
        }

        /// <summary>启动参数或外部调用时载入 DWG／DXF／工程文件。</summary>
        public void LoadFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return;
            }
            try
            {
                _loading = true;
                if (string.Equals(Path.GetExtension(path), ShapeFile.Extension, StringComparison.OrdinalIgnoreCase))
                {
                    canvasPanel1.ResetDocument(ShapeFile.Load(path));
                    _projectPath = path;
                }
                else
                {
                    canvasPanel1.ResetDocument(CadFileParser.Parse(path));
                    _projectPath = null;
                }
                canvasPanel1.FitToView();
                _loading = false;
                SetAlarm(string.Format("已导入 {0} 个图元", canvasPanel1.Shapes.Count));
                UpdateScaleLabel();
                SetDirty(false);
            }
            catch (Exception ex)
            {
                _loading = false;
                MessageBox.Show(ex.Message, "载入失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (HasUnsavedChanges)
            {
                DialogResult r = MessageBox.Show("图形已修改，是否保存后再退出？", "退出",
                    MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel)
                {
                    e.Cancel = true;
                    return;
                }
                if (r == DialogResult.Yes && !SaveCurrent())
                {
                    e.Cancel = true;
                    return;
                }
            }
            timer1.Stop();
            // The program first: #nJ/ cannot stop it. Both are sent before the link goes down.
            StopMachineMotion();
            _jog.StopAll(false);
            _service.Disconnect();
            base.OnFormClosing(e);
        }
    }
}
