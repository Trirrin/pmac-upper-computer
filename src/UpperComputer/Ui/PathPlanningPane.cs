using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services;
using UpperComputer.Services.PathPlanning;

namespace UpperComputer.Ui
{
    /// <summary>
    /// Path-planning, multi-strategy comparison, simulation, and ASCII .pmc export workbench. Lives inside
    /// the main window around the shared drawing canvas: the centre area (<see cref="CanvasHost"/>) takes
    /// the canvas, and the stage limits, the planned and measured paths, and the tool are drawn by the
    /// canvas from the overlay state (<see cref="Overlay"/>).
    /// </summary>
    public sealed class PathPlanningPane : UserControl
    {
        private const int AutoReplanShapeThreshold = 500;
        private const int DefaultProgramNumber = 10;
        private const int MaximumProgramNumber = 9999;
        private const int OfferedSlotCount = 32;
        private const int RowHeight = 28;
        private static readonly Color ErrorRed = Color.FromArgb(175, 45, 45);

        private readonly Func<IReadOnlyList<GeoShape>> _shapesProvider;
        private readonly IPmacService _service;
        private readonly CanvasPanel _canvas;
        private readonly PathPlanningPipeline _pipeline;
        private readonly PmacProgramEmitter _emitter = new PmacProgramEmitter();
        private readonly SimulatedMotionExecutor _executor = new SimulatedMotionExecutor();
        private readonly PmacMotionExecutor _machine;
        private readonly Timer _playbackTimer;
        private readonly Timer _machineTimer;
        private readonly ToolTip _machineToolTip;
        private readonly ToolTip _slotToolTip;
        private readonly ToolTip _settingsToolTip;
        private readonly ToolTip _measuredToolTip;
        private readonly Func<string, bool> _confirmOverwrite;
        private readonly string _machineSettingsPath;

        private StageBounds _activeBounds = StageBounds.DefaultSoftLimits;
        private MotionPlan _currentPlan;
        private ProgramEmitResult _currentEmit;
        private IReadOnlyList<StrategyComparisonRow> _comparisonRows = new StrategyComparisonRow[0];
        private int _suppressReplanDepth;
        private bool _planStale;
        private bool _machineWasActive;
        private int _programNumber = DefaultProgramNumber;

        // Left parameter controls
        private Panel _leftPanel;
        private GroupBox _grpPlan;
        private GroupBox _grpMachine;
        private ComboBox _cmbMode;
        private NumericUpDown _numMargin;
        private NumericUpDown _numScale;
        private NumericUpDown _numRotation;
        private NumericUpDown _numOffsetX;
        private NumericUpDown _numOffsetY;
        private Label _lblBoundsSummary;
        private NumericUpDown _numChainTol;
        private ComboBox _cmbSequencer;
        private ComboBox _cmbStrategy;
        private NumericUpDown _numFeed;
        private NumericUpDown _numCornerAngle;
        private Label _lblStrategyParam;
        private NumericUpDown _numStrategyParam;
        private CheckBox _chkPreComp;
        private Label _lblProgNumber;
        private ComboBox _cmbProgNumber;
        private int _planTailTop;

        // Machine settings: read back when the workbench opens and saved whenever one of them changes
        private CheckBox _chkInvertY;
        private NumericUpDown _numAccel;
        private NumericUpDown _numTa;
        private NumericUpDown _numTs;
        private NumericUpDown _numSegmentation;
        private Label _lblMachineSettings;

        private Button _btnReplan;
        private Button _btnCompare;
        private Button _btnExportPmc;
        private Button _btnExportCsv;

        // Right tab controls
        private TabControl _tabs;
        private Panel _canvasHost;
        private PathOverlay _overlay;
        private Button _btnInstall;
        private Button _btnMachineRun;
        private Button _btnMachineStop;
        private CheckBox _chkErrorAnalysis;
        private CheckBox _chkStream;
        private Label _lblMachineStatus;
        private Button _btnPlayPause;
        private Button _btnResetPlay;
        private TrackBar _trkTimeline;
        private ComboBox _cmbSpeedMult;
        private Label _lblPlayReadout;
        private ComboBox _cmbChartMode;
        private ProfileChartControl _chart;

        private CheckBox _chkOverlaySelected;
        private DataGridView _gridCompare;

        // Measured-run tab: what the controller gathered in the last run, against the planned path
        private CheckBox _chkOverlayMeasured;
        private Button _btnExportMachineCsv;
        private Label _lblRunInfo;
        private Label _lblSampling;
        private Label _lblWorstDeviation;
        private ProfileChartControl _measuredChart;
        private DataGridView _gridMeasured;
        private MachineTrajectoryReport _machineReport;

        private Button _btnCopyCode;
        private Label _lblCodeStatus;
        private TextBox _txtCode;

        // Bottom status strip
        private Label _lblStatusSummary;
        private Label _lblBoundsStatus;

        private sealed class KeyValueItem
        {
            public string Key { get; }
            public string Label { get; }

            public KeyValueItem(string key, string label)
            {
                Key = key;
                Label = label;
            }

            public override string ToString()
            {
                return Label;
            }
        }

        /// <summary>Lists as the bare number, so choosing an entry puts that number into the edit box.</summary>
        internal sealed class ProgramSlotItem
        {
            public int Number { get; }
            public string Status { get; }

            public ProgramSlotItem(int number, string status)
            {
                Number = number;
                Status = status;
            }

            public override string ToString()
            {
                return Number.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// The drawing settings start from their defaults every time; the machine settings are kept in
        /// <paramref name="machineSettingsPath"/>, or in <see cref="MachineSettingsStore.DefaultFilePath"/>.
        /// <paramref name="clockMs"/> is the clock the machine executor measures a run with; tests supply
        /// one they control.
        /// </summary>
        public PathPlanningPane(
            Func<IReadOnlyList<GeoShape>> shapesProvider,
            IPmacService service,
            CanvasPanel canvas = null,
            PathPlanningPipeline pipeline = null,
            Func<string, bool> confirmOverwrite = null,
            string machineSettingsPath = null,
            Func<long> clockMs = null)
        {
            if (shapesProvider == null) throw new ArgumentNullException("shapesProvider");

            _shapesProvider = shapesProvider;
            _service = service;
            _canvas = canvas;
            _pipeline = pipeline ?? PathPlanningPipeline.CreateDefault();
            _confirmOverwrite = confirmOverwrite ?? ConfirmOverwriteWithDialog;
            _machineSettingsPath = machineSettingsPath ?? MachineSettingsStore.DefaultFilePath;

            Font = new Font("微软雅黑", 9f);

            _playbackTimer = new Timer { Interval = 33 };
            _playbackTimer.Tick += PlaybackTimer_Tick;
            _machineTimer = new Timer { Interval = PmacMotionExecutor.PollIntervalMs };
            _machineTimer.Tick += delegate { PollMachine(); };
            _machineToolTip = new ToolTip();
            _slotToolTip = new ToolTip();
            _settingsToolTip = new ToolTip();
            _measuredToolTip = new ToolTip();
            _machine = new PmacMotionExecutor(service, clockMs);
            _machine.ProgressChanged += Executor_ProgressChanged;
            _machine.Completed += Machine_Completed;

            _suppressReplanDepth++;
            try
            {
                BuildLayout(MachineSettingsStore.Load(_machineSettingsPath));
                PopulateRegistries();
                RefreshSoftLimits();
                RefreshProgramSlots();
                UpdateMappingControlStates();
                UpdateStrategyParamControl();
            }
            finally
            {
                _suppressReplanDepth--;
            }

            _executor.ProgressChanged += Executor_ProgressChanged;
            _executor.Completed += Executor_Completed;

            if (_canvas != null)
            {
                _canvas.ShapesChanged += Canvas_ShapesChanged;
                // The canvas paints the overlay; repaint it on every update.
                _overlay.Changed += delegate { _canvas.Invalidate(); };
                _canvas.SetPlanOverlay(_overlay);
                UpdateStageOrientation();
            }

            Replan();
        }

        /// <summary>True while the controller is executing or holding the workbench's program.</summary>
        public bool IsMachineMotionActive
        {
            get { return _machine.IsActive; }
        }

        /// <summary>Raised whenever IsMachineMotionActive changes.</summary>
        public event Action MachineStateChanged;

        /// <summary>Stops a running program and returns once the axes are confirmed still or their stop could not be confirmed.</summary>
        public void StopMachineMotion()
        {
            _machine.Stop();
        }

        /// <summary>
        /// Other running copies of this program, as the main window finds them. They must not poll the
        /// controller while a program is being entered.
        /// </summary>
        internal Func<IReadOnlyList<int>> OtherInstances
        {
            set { _machine.OtherInstances = value; }
        }

        // Internal accessors for headless WinForms unit tests.
        internal MotionPlan CurrentPlan { get { return _currentPlan; } }
        internal IReadOnlyList<StrategyComparisonRow> ComparisonRows { get { return _comparisonRows; } }
        /// <summary>The state the shared canvas draws as an overlay: stage limits, paths, and the tool.</summary>
        internal PathOverlay Overlay { get { return _overlay; } }

        /// <summary>
        /// The axes' position as last read from the controller; null while disconnected. The canvas shows
        /// it as the tool whenever neither the controller nor the simulation moves the tool along the plan.
        /// </summary>
        public void SetLivePosition(double? xMm, double? yMm)
        {
            _overlay.LivePosition = xMm.HasValue && yMm.HasValue ? new GeoPoint(xMm.Value, yMm.Value) : null;
        }
        internal ProfileChartControl ProfileChart { get { return _chart; } }
        internal Button ExportPmcButton { get { return _btnExportPmc; } }
        internal Button InstallButton { get { return _btnInstall; } }
        internal Button MachineRunButton { get { return _btnMachineRun; } }
        internal Button MachineStopButton { get { return _btnMachineStop; } }
        internal CheckBox ErrorAnalysisCheckBox { get { return _chkErrorAnalysis; } }
        internal CheckBox StreamCheckBox { get { return _chkStream; } }
        internal Button PlayButton { get { return _btnPlayPause; } }
        internal Label MachineStatusLabel { get { return _lblMachineStatus; } }
        internal Panel PlanInputs { get { return _leftPanel; } }
        internal ComboBox ModeCombo { get { return _cmbMode; } }
        internal ComboBox StrategyCombo { get { return _cmbStrategy; } }
        internal CheckBox PreCompCheckBox { get { return _chkPreComp; } }
        internal NumericUpDown OffsetXInput { get { return _numOffsetX; } }
        internal TextBox CodeTextBox { get { return _txtCode; } }
        internal DataGridView ComparisonGrid { get { return _gridCompare; } }
        internal TabControl Tabs { get { return _tabs; } }
        internal Label CodeStatusLabel { get { return _lblCodeStatus; } }
        internal NumericUpDown StrategyParamInput { get { return _numStrategyParam; } }
        internal NumericUpDown FeedInput { get { return _numFeed; } }
        internal NumericUpDown AccelTimeInput { get { return _numTa; } }
        internal NumericUpDown SegmentationTimeInput { get { return _numSegmentation; } }
        internal MachineSettings MachineSettingsOnScreen { get { return ReadMachineSettings(); } }
        internal Label MachineSettingsNote { get { return _lblMachineSettings; } }
        internal ComboBox ProgramSlotCombo { get { return _cmbProgNumber; } }
        internal int ProgramNumber { get { return _programNumber; } }
        internal MachineTrajectoryReport MachineReport { get { return _machineReport; } }
        internal DataGridView MachineComparisonGrid { get { return _gridMeasured; } }
        internal ProfileChartControl MachineComparisonChart { get { return _measuredChart; } }
        internal CheckBox MeasuredOverlayCheckBox { get { return _chkOverlayMeasured; } }
        internal Button ExportMachineCsvButton { get { return _btnExportMachineCsv; } }
        internal Label RunInfoLabel { get { return _lblRunInfo; } }
        internal Label SamplingLabel { get { return _lblSampling; } }
        internal Label WorstDeviationLabel { get { return _lblWorstDeviation; } }

        public void OnConnectionChanged()
        {
            _machine.OnConnectionChanged();
            RefreshSoftLimits();
            Replan();
        }

        public void Replan()
        {
            if (_machine.IsActive)
            {
                // The controller is executing the plan on screen; keep it there until the run ends.
                _planStale = true;
                UpdateMachineControls();
                return;
            }

            _planStale = false;
            StopPlaybackTimer();

            IReadOnlyList<GeoShape> shapes = _shapesProvider() ?? new GeoShape[0];
            PathPlanningOptions options = ReadOptionsFromUi();

            _currentPlan = _pipeline.Plan(shapes, _activeBounds, options);
            _currentEmit = _emitter.Emit(_currentPlan, options.Emit);

            _executor.Load(_currentPlan);
            _overlay.SoftLimits = _activeBounds;
            _overlay.Plan = _currentPlan;
            _overlay.CurrentSample = _executor.GetCurrentSample();

            _chart.Plan = _currentPlan;
            _chart.CurrentTimeMs = 0.0;

            SyncTimelineControls(0.0, _executor.TotalTimeMs, _executor.GetCurrentSample());
            UpdateCodePreview();
            UpdateStatusBar();
            UpdatePlayButtonText();
            UpdateMeasuredComparison();
        }

        public void RunStrategyComparison()
        {
            IReadOnlyList<GeoShape> shapes = _shapesProvider() ?? new GeoShape[0];
            PathPlanningOptions options = ReadOptionsFromUi();
            _comparisonRows = _pipeline.CompareStrategies(shapes, _activeBounds, options);
            PopulateComparisonGrid();
            _tabs.SelectedIndex = 1;
        }

        private void BuildLayout(MachineSettingsLoadResult saved)
        {
            Panel bottomStatus = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 28,
                BackColor = SystemColors.Control,
                BorderStyle = BorderStyle.FixedSingle
            };

            _lblStatusSummary = new Label
            {
                AutoSize = true,
                Location = new Point(10, 6),
                Font = new Font("Consolas", 8.5f),
                ForeColor = SystemColors.ControlText
            };

            _lblBoundsStatus = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(780, 6),
                Font = new Font("微软雅黑", 8.5f)
            };

            bottomStatus.Controls.Add(_lblStatusSummary);
            bottomStatus.Controls.Add(_lblBoundsStatus);
            bottomStatus.Resize += delegate
            {
                _lblBoundsStatus.Left = Math.Max(_lblStatusSummary.Right + 16, bottomStatus.ClientSize.Width - _lblBoundsStatus.Width - 12);
            };

            _leftPanel = new Panel
            {
                Dock = DockStyle.Left,
                Width = 344,
                AutoScroll = true,
                Padding = new Padding(8, 8, 8, 8),
                BackColor = SystemColors.Control
            };

            BuildLeftControls(_leftPanel, saved);

            Panel rightPanel = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(4, 8, 8, 6),
                BackColor = SystemColors.Control
            };

            // The host takes the shared canvas, so editing and planning happen on the same one.
            _canvasHost = new Panel { Dock = DockStyle.Fill, BackColor = SystemColors.Control };

            _tabs = new TabControl { Dock = DockStyle.Bottom, Height = 264 };
            TabPage tabSim = new TabPage("工作台仿真");
            TabPage tabCompare = new TabPage("策略对比");
            TabPage tabCode = new TabPage("PMAC 代码");
            TabPage tabMeasured = new TabPage("实机对比");

            BuildSimulationTab(tabSim);
            BuildComparisonTab(tabCompare);
            BuildCodeTab(tabCode);
            BuildMeasuredTab(tabMeasured);

            _tabs.TabPages.Add(tabSim);
            _tabs.TabPages.Add(tabCompare);
            _tabs.TabPages.Add(tabCode);
            _tabs.TabPages.Add(tabMeasured);
            rightPanel.Controls.Add(_canvasHost);
            rightPanel.Controls.Add(_tabs);

            Controls.Add(rightPanel);
            Controls.Add(_leftPanel);
            Controls.Add(bottomStatus);
        }

        /// <summary>Dock area the host places the shared <see cref="CanvasPanel"/> into.</summary>
        internal Panel CanvasHost
        {
            get { return _canvasHost; }
        }

        private void BuildLeftControls(Panel leftPanel, MachineSettingsLoadResult saved)
        {
            GroupBox grpMapping = new GroupBox
            {
                Text = "图纸设置 · 坐标映射",
                Location = new Point(8, 6),
                Size = new Size(312, 162)
            };

            int y = 22;
            grpMapping.Controls.Add(MakeLabel("模式:", 10, y + 3));
            _cmbMode = new ComboBox
            {
                Location = new Point(62, y),
                Width = 238,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbMode.Items.Add(new KeyValueItem(WorkspaceMappingMode.FitPreserveScale.ToString(), "1:1 居中（超界自动缩放）"));
            _cmbMode.Items.Add(new KeyValueItem(WorkspaceMappingMode.FitFillWorkspace.ToString(), "等比铺满安全区"));
            _cmbMode.Items.Add(new KeyValueItem(WorkspaceMappingMode.AnchorToMachineOrigin.ToString(), "原点对齐 (1:1)"));
            _cmbMode.Items.Add(new KeyValueItem(WorkspaceMappingMode.Manual.ToString(), "手动参数"));
            _cmbMode.SelectedIndex = 0;
            _cmbMode.SelectedIndexChanged += delegate
            {
                UpdateMappingControlStates();
                if (_suppressReplanDepth == 0) Replan();
            };
            grpMapping.Controls.Add(_cmbMode);

            y += 28;
            grpMapping.Controls.Add(MakeLabel("安全边距(mm):", 10, y + 3));
            _numMargin = MakeNumeric(108, y, 64, 0m, 80m, 5.0m, 1, 1m);
            grpMapping.Controls.Add(_numMargin);

            y += 28;
            grpMapping.Controls.Add(MakeLabel("缩放:", 10, y + 3));
            _numScale = MakeNumeric(52, y, 66, 0.05m, 10m, 1.00m, 2, 0.1m);
            grpMapping.Controls.Add(_numScale);

            grpMapping.Controls.Add(MakeLabel("旋转(°):", 132, y + 3));
            _numRotation = MakeNumeric(190, y, 74, -360m, 360m, 0.0m, 1, 15m);
            grpMapping.Controls.Add(_numRotation);

            y += 28;
            grpMapping.Controls.Add(MakeLabel("偏移 X:", 10, y + 3));
            _numOffsetX = MakeNumeric(60, y, 68, -500m, 500m, 0.0m, 1, 5m);
            grpMapping.Controls.Add(_numOffsetX);

            grpMapping.Controls.Add(MakeLabel("偏移 Y:", 138, y + 3));
            _numOffsetY = MakeNumeric(190, y, 74, -500m, 500m, 0.0m, 1, 5m);
            grpMapping.Controls.Add(_numOffsetY);

            y += 28;
            _lblBoundsSummary = new Label
            {
                Location = new Point(10, y),
                Size = new Size(292, 20),
                Font = new Font("Consolas", 8f),
                ForeColor = SystemColors.GrayText
            };
            grpMapping.Controls.Add(_lblBoundsSummary);

            _grpPlan = new GroupBox
            {
                Text = "图纸设置 · 路径排程与插补",
                Location = new Point(8, 176),
                Size = new Size(312, 220)
            };

            int py = 22;
            _grpPlan.Controls.Add(MakeLabel("串联容差(mm):", 10, py + 3));
            _numChainTol = MakeNumeric(108, py, 66, 0m, 5m, 0.05m, 2, 0.05m);
            _grpPlan.Controls.Add(_numChainTol);

            py += 28;
            _grpPlan.Controls.Add(MakeLabel("排序:", 10, py + 3));
            _cmbSequencer = new ComboBox
            {
                Location = new Point(56, py),
                Width = 244,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbSequencer.SelectedIndexChanged += delegate { if (_suppressReplanDepth == 0) Replan(); };
            _grpPlan.Controls.Add(_cmbSequencer);

            py += 28;
            _grpPlan.Controls.Add(MakeLabel("策略:", 10, py + 3));
            _cmbStrategy = new ComboBox
            {
                Location = new Point(56, py),
                Width = 244,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbStrategy.SelectedIndexChanged += delegate
            {
                UpdateStrategyParamControl();
                if (_suppressReplanDepth == 0) Replan();
            };
            _grpPlan.Controls.Add(_cmbStrategy);

            py += 28;
            _grpPlan.Controls.Add(MakeLabel("进给 F(mm/s):", 10, py + 3));
            _numFeed = MakeNumeric(108, py, 58, 0.5m, 50m, 25.0m, 1, 5m);
            _grpPlan.Controls.Add(_numFeed);

            _grpPlan.Controls.Add(MakeLabel("尖角停顿(°):", 170, py + 3));
            _numCornerAngle = MakeNumeric(246, py, 58, 0m, 180m, 30.0m, 1, 5m);
            _grpPlan.Controls.Add(_numCornerAngle);

            py += 28;
            _lblStrategyParam = MakeLabel("弦误差(mm):", 10, py + 3);
            _lblStrategyParam.Size = new Size(96, 18);
            _lblStrategyParam.AutoSize = false;
            _numStrategyParam = MakeNumeric(108, py, 74, 1m, 500m, 10m, 2, 1m);
            _grpPlan.Controls.Add(_lblStrategyParam);
            _grpPlan.Controls.Add(_numStrategyParam);

            py += 28;
            _planTailTop = py;
            _chkPreComp = new CheckBox
            {
                Text = "5点样条预补偿",
                Location = new Point(10, py),
                AutoSize = true
            };
            _chkPreComp.CheckedChanged += delegate { if (_suppressReplanDepth == 0) Replan(); };
            _grpPlan.Controls.Add(_chkPreComp);

            _lblProgNumber = MakeLabel("程序号 PROG:", 10, py + 31);
            _grpPlan.Controls.Add(_lblProgNumber);
            _cmbProgNumber = new ComboBox
            {
                Location = new Point(108, py + 28),
                Width = 132,
                DropDownStyle = ComboBoxStyle.DropDown,
                DrawMode = DrawMode.OwnerDrawFixed,
                MaxDropDownItems = 12,
                // An integral-height list under visual styles grows to 30 rows on a 150 % display, ignoring
                // MaxDropDownItems.
                IntegralHeight = false,
                Text = DefaultProgramNumber.ToString(CultureInfo.InvariantCulture)
            };
            _cmbProgNumber.DropDown += delegate { RefreshProgramSlots(); };
            _cmbProgNumber.TextChanged += delegate { ApplyProgramNumberText(false); };
            _cmbProgNumber.Leave += delegate { CommitProgramNumber(); };
            _cmbProgNumber.KeyDown += delegate (object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    CommitProgramNumber();
                    e.SuppressKeyPress = true;
                }
            };
            _cmbProgNumber.DrawItem += DrawProgramSlotItem;
            _grpPlan.Controls.Add(_cmbProgNumber);

            // Everything below the plan group is placed by LayoutPlanGroup: its height depends on the strategy.
            _grpMachine = new GroupBox
            {
                Text = "机床设置",
                Location = new Point(8, 0),
                Size = new Size(312, 158)
            };

            _chkInvertY = new CheckBox
            {
                Text = "Y 轴翻转（匹配 #2+ 朝下）",
                Location = new Point(10, 22),
                AutoSize = true,
                Checked = true
            };
            _chkInvertY.CheckedChanged += delegate { OnMachineSettingChanged(); };
            _grpMachine.Controls.Add(_chkInvertY);

            int machineRow = 47;
            _grpMachine.Controls.Add(MakeLabel("加速度(mm/s²):", 10, machineRow + 3));
            _numAccel = MakeNumeric(108, machineRow, 66, 5m, 2000m, 200m, 0, 50m, true);
            _grpMachine.Controls.Add(_numAccel);

            machineRow += RowHeight;
            _grpMachine.Controls.Add(MakeLabel("TA(ms):", 10, machineRow + 3));
            _numTa = MakeNumeric(64, machineRow, 62, 5m, 2000m, 100m, 0, 10m, true);
            _grpMachine.Controls.Add(_numTa);

            _grpMachine.Controls.Add(MakeLabel("TS(ms):", 138, machineRow + 3));
            _numTs = MakeNumeric(192, machineRow, 72, 0m, 1000m, 50m, 0, 10m, true);
            _grpMachine.Controls.Add(_numTs);

            machineRow += RowHeight;
            _grpMachine.Controls.Add(MakeLabel("分割时间 I5113(ms):", 10, machineRow + 3));
            _numSegmentation = MakeNumeric(136, machineRow, 74, 1m, 50m, 10m, 1, 1m, true);
            _grpMachine.Controls.Add(_numSegmentation);

            _lblMachineSettings = new Label
            {
                AutoSize = false,
                Location = new Point(10, 134),
                Size = new Size(292, 16),
                Font = new Font("微软雅黑", 8f)
            };
            _grpMachine.Controls.Add(_lblMachineSettings);

            ApplyMachineSettings(saved.Settings);
            if (saved.Error == null)
            {
                ShowMachineSettingsSaved();
            }
            else
            {
                ShowMachineSettingsProblem("机床设置读取失败，暂用默认值", saved.Error);
            }

            _btnReplan = new Button { Text = "重新规划", Location = new Point(8, 0), Size = new Size(150, 28) };
            _btnReplan.Click += delegate { Replan(); };

            _btnCompare = new Button { Text = "多策略对比", Location = new Point(166, 0), Size = new Size(154, 28) };
            _btnCompare.Click += delegate { RunStrategyComparison(); };

            _btnExportPmc = new Button { Text = "导出 .pmc…", Location = new Point(8, 34), Size = new Size(150, 28) };
            _btnExportPmc.Click += BtnExportPmc_Click;

            _btnExportCsv = new Button { Text = "导出 CSV…", Location = new Point(166, 34), Size = new Size(154, 28) };
            _btnExportCsv.Click += BtnExportCsv_Click;

            leftPanel.Controls.Add(grpMapping);
            leftPanel.Controls.Add(_grpPlan);
            leftPanel.Controls.Add(_grpMachine);
            leftPanel.Controls.Add(_btnReplan);
            leftPanel.Controls.Add(_btnCompare);
            leftPanel.Controls.Add(_btnExportPmc);
            leftPanel.Controls.Add(_btnExportCsv);

            LayoutPlanGroup(true);
        }

        /// <summary>
        /// A strategy without a parameter of its own leaves that row out, so the rows below it, the machine
        /// group, and the buttons move up by one row.
        /// </summary>
        private void LayoutPlanGroup(bool strategyParamShown)
        {
            int tailTop = _planTailTop - (strategyParamShown ? 0 : RowHeight);
            _chkPreComp.Top = tailTop;
            _lblProgNumber.Top = tailTop + 31;
            _cmbProgNumber.Top = tailTop + 28;
            _grpPlan.Height = tailTop + 58;

            _grpMachine.Top = _grpPlan.Bottom + 8;
            _btnReplan.Top = _grpMachine.Bottom + 8;
            _btnCompare.Top = _btnReplan.Top;
            _btnExportPmc.Top = _btnReplan.Top + 34;
            _btnExportCsv.Top = _btnReplan.Top + 34;
        }

        private void OnMachineSettingChanged()
        {
            if (_suppressReplanDepth != 0)
            {
                return;
            }

            UpdateStageOrientation();
            Replan();
            SaveMachineSettings();
        }

        // A plan says itself which way up the drawing goes on the stage; with none the canvas has only
        // the machine's Y direction to go by.
        private void UpdateStageOrientation()
        {
            if (_canvas != null)
            {
                _canvas.StageFlipsY = _chkInvertY.Checked;
            }
        }

        private MachineSettings ReadMachineSettings()
        {
            return new MachineSettings
            {
                InvertY = _chkInvertY.Checked,
                MaxAccelMmPerSec2 = (double)_numAccel.Value,
                AccelTimeMs = (int)_numTa.Value,
                SCurveTimeMs = (int)_numTs.Value,
                SegmentationTimeMs = (double)_numSegmentation.Value
            };
        }

        /// <summary>Puts the saved values into the inputs, bounded and rounded to what each input can hold.</summary>
        private void ApplyMachineSettings(MachineSettings settings)
        {
            _chkInvertY.Checked = settings.InvertY;
            SetNumeric(_numAccel, settings.MaxAccelMmPerSec2);
            SetNumeric(_numTa, settings.AccelTimeMs);
            SetNumeric(_numTs, settings.SCurveTimeMs);
            SetNumeric(_numSegmentation, settings.SegmentationTimeMs);
            UpdateStageOrientation();
        }

        private static void SetNumeric(NumericUpDown input, double value)
        {
            decimal bounded = (decimal)Math.Max((double)input.Minimum, Math.Min((double)input.Maximum, value));
            input.Value = Math.Round(bounded, input.DecimalPlaces, MidpointRounding.AwayFromZero);
        }

        private void SaveMachineSettings()
        {
            try
            {
                MachineSettingsStore.Save(ReadMachineSettings(), _machineSettingsPath);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                ShowMachineSettingsProblem("机床设置未能保存", e.Message);
                return;
            }

            ShowMachineSettingsSaved();
        }

        private void ShowMachineSettingsSaved()
        {
            _lblMachineSettings.Text = "修改后自动保存";
            _lblMachineSettings.ForeColor = SystemColors.GrayText;
            _settingsToolTip.SetToolTip(_lblMachineSettings, _machineSettingsPath);
        }

        private void ShowMachineSettingsProblem(string text, string reason)
        {
            _lblMachineSettings.Text = text;
            _lblMachineSettings.ForeColor = ErrorRed;
            _settingsToolTip.SetToolTip(_lblMachineSettings, _machineSettingsPath + Environment.NewLine + reason);
        }

        private void BuildSimulationTab(TabPage tab)
        {
            tab.BackColor = SystemColors.Control;
            tab.Padding = new Padding(4);

            Panel chartPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 136,
                Padding = new Padding(0, 4, 0, 0)
            };

            Panel chartHeader = new Panel { Dock = DockStyle.Top, Height = 24 };
            chartHeader.Controls.Add(MakeLabel("曲线:", 2, 4));
            _cmbChartMode = new ComboBox
            {
                Location = new Point(42, 0),
                Width = 128,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbChartMode.Items.Add("速度曲线 v(t)");
            _cmbChartMode.Items.Add("轮廓误差 e(t)");
            _cmbChartMode.SelectedIndex = 0;
            _cmbChartMode.SelectedIndexChanged += delegate
            {
                _chart.Mode = _cmbChartMode.SelectedIndex == 0 ? ProfileChartMode.Speed : ProfileChartMode.ContourError;
            };
            chartHeader.Controls.Add(_cmbChartMode);

            _chart = new ProfileChartControl { Dock = DockStyle.Fill };
            chartPanel.Controls.Add(_chart);
            chartPanel.Controls.Add(chartHeader);

            Panel playbackBar = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 36,
                Padding = new Padding(0, 4, 0, 2)
            };

            _btnPlayPause = new Button { Text = "播放", Location = new Point(0, 4), Size = new Size(56, 26) };
            _btnPlayPause.Click += BtnPlayPause_Click;

            _btnResetPlay = new Button { Text = "重置", Location = new Point(60, 4), Size = new Size(56, 26) };
            _btnResetPlay.Click += delegate
            {
                StopPlaybackTimer();
                _executor.Stop();
                _executor.SeekToTimeMs(0.0);
                UpdatePlayButtonText();
            };

            _trkTimeline = new TrackBar
            {
                Location = new Point(122, 3),
                Size = new Size(250, 28),
                Minimum = 0,
                Maximum = 1000,
                TickStyle = TickStyle.None,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            _trkTimeline.Scroll += delegate
            {
                if (_executor.TotalTimeMs > 0)
                {
                    double t = _executor.TotalTimeMs * _trkTimeline.Value / _trkTimeline.Maximum;
                    _executor.SeekToTimeMs(t);
                }
            };

            Label lblMult = new Label
            {
                Text = "倍率:",
                AutoSize = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };

            _cmbSpeedMult = new ComboBox
            {
                Width = 60,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _cmbSpeedMult.Items.AddRange(new object[] { "0.25x", "0.5x", "1x", "2x", "5x", "10x" });
            _cmbSpeedMult.SelectedIndex = 2;
            _cmbSpeedMult.SelectedIndexChanged += delegate
            {
                string raw = (_cmbSpeedMult.SelectedItem ?? "1x").ToString().Replace("x", string.Empty);
                double mult;
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out mult))
                {
                    _executor.PlaybackSpeed = mult;
                }
            };

            _lblPlayReadout = new Label
            {
                AutoSize = false,
                Width = 172,
                Height = 22,
                Font = new Font("Consolas", 8.5f),
                TextAlign = ContentAlignment.MiddleRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Text = "t=0.00s v=0.0"
            };

            playbackBar.Controls.Add(_btnPlayPause);
            playbackBar.Controls.Add(_btnResetPlay);
            playbackBar.Controls.Add(_trkTimeline);
            playbackBar.Controls.Add(lblMult);
            playbackBar.Controls.Add(_cmbSpeedMult);
            playbackBar.Controls.Add(_lblPlayReadout);
            playbackBar.Resize += delegate
            {
                int w = playbackBar.ClientSize.Width;
                _lblPlayReadout.Location = new Point(Math.Max(340, w - _lblPlayReadout.Width), 6);
                _cmbSpeedMult.Location = new Point(_lblPlayReadout.Left - _cmbSpeedMult.Width - 6, 5);
                lblMult.Location = new Point(_cmbSpeedMult.Left - 36, 9);
                _trkTimeline.Width = Math.Max(80, lblMult.Left - _trkTimeline.Left - 8);
            };

            // The overlay is state only, not a control: the shared canvas paints it.
            _overlay = new PathOverlay();

            tab.Controls.Add(playbackBar);
            tab.Controls.Add(BuildMachineBar());
            tab.Controls.Add(chartPanel);
        }

        private Panel BuildMachineBar()
        {
            Panel bar = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 34,
                Padding = new Padding(0, 4, 0, 2)
            };

            _btnInstall = new Button { Text = "下载校验", Location = new Point(0, 4), Size = new Size(86, 26) };
            _btnInstall.Click += BtnInstall_Click;

            _btnMachineRun = new Button { Text = "运行", Location = new Point(90, 4), Size = new Size(62, 26) };
            _btnMachineRun.Click += BtnMachineRun_Click;

            _btnMachineStop = new Button { Text = "停止", Location = new Point(156, 4), Size = new Size(62, 26) };
            _btnMachineStop.Click += delegate { StopMachineMotion(); };

            _chkErrorAnalysis = new CheckBox
            {
                Text = "误差分析",
                Location = new Point(226, 8),
                AutoSize = true,
                Checked = true
            };
            _chkErrorAnalysis.CheckedChanged += delegate
            {
                _machine.GatherEnabled = _chkErrorAnalysis.Checked;
                UpdateMeasuredComparison();
            };
            _machineToolTip.SetToolTip(
                _chkErrorAnalysis,
                "运行时用控制器 GATHER 采集两轴的实际与指令位置，结束后在「实机对比」页与规划对比；不勾选则不采集，控制器的采集设置与缓冲区都不动");

            _chkStream = new CheckBox
            {
                Text = "流式下发",
                Location = new Point(306, 8),
                AutoSize = true
            };
            _chkStream.CheckedChanged += delegate
            {
                _machine.StreamPrograms = _chkStream.Checked;
                UpdateMachineControls();
            };
            _machineToolTip.SetToolTip(
                _chkStream,
                "勾选：不写 PROG，程序体经控制器的 rotary 缓冲区边送边运行（程序比控制器内存大时只能这样跑）。\r\n"
                    + "不勾选：PROG 装得下就整段下载并回读校验，装不下才自动改为流式。\r\n"
                    + "流式期间控制器不回答位置查询，主窗口坐标显示 N/A，运行结束后恢复");

            Label title = new Label { Text = "实机:", AutoSize = true, Location = new Point(396, 9) };

            _lblMachineStatus = new Label
            {
                AutoEllipsis = true,
                Location = new Point(430, 9),
                Size = new Size(130, 17),
                ForeColor = SystemColors.GrayText
            };

            bar.Controls.AddRange(new Control[] { _btnInstall, _btnMachineRun, _btnMachineStop, _chkErrorAnalysis, _chkStream, title, _lblMachineStatus });
            bar.Resize += delegate
            {
                _lblMachineStatus.Width = Math.Max(120, bar.ClientSize.Width - _lblMachineStatus.Left - 8);
            };
            return bar;
        }

        private void BuildComparisonTab(TabPage tab)
        {
            tab.BackColor = SystemColors.Control;
            tab.Padding = new Padding(6);

            Panel topBar = new Panel { Dock = DockStyle.Top, Height = 28 };
            _chkOverlaySelected = new CheckBox
            {
                Text = "在工作台仿真视图叠加选中策略轨迹（虚线）",
                Location = new Point(2, 4),
                AutoSize = true,
                Checked = true
            };
            _chkOverlaySelected.CheckedChanged += delegate { UpdateComparisonOverlay(); };
            topBar.Controls.Add(_chkOverlaySelected);

            _gridCompare = NewReadonlyGrid();

            _gridCompare.Columns.Add("Strategy", "插补策略");
            _gridCompare.Columns.Add("Blocks", "段数");
            _gridCompare.Columns.Add("Duration", "耗时(s)");
            _gridCompare.Columns.Add("MaxErr", "最大误差(mm)");
            _gridCompare.Columns.Add("RmsErr", "RMS误差(mm)");
            _gridCompare.Columns.Add("P95Err", "P95误差(mm)");
            _gridCompare.Columns.Add("PeakSpeed", "峰值速度(mm/s)");
            _gridCompare.Columns.Add("Bounds", "行程校验");

            // Relative fill weights: long strategy names need room, short numeric columns do not.
            float[] fillWeights = { 290f, 72f, 76f, 108f, 100f, 100f, 132f, 84f };
            for (int i = 0; i < fillWeights.Length && i < _gridCompare.Columns.Count; i++)
            {
                _gridCompare.Columns[i].FillWeight = fillWeights[i];
                _gridCompare.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
            }

            _gridCompare.SelectionChanged += delegate { UpdateComparisonOverlay(); };
            _gridCompare.CellDoubleClick += delegate
            {
                if (_gridCompare.SelectedRows.Count > 0)
                {
                    int idx = _gridCompare.SelectedRows[0].Index;
                    if (idx >= 0 && idx < _comparisonRows.Count)
                    {
                        SelectStrategyById(_comparisonRows[idx].StrategyId);
                        _tabs.SelectedIndex = 0;
                    }
                }
            };

            tab.Controls.Add(_gridCompare);
            tab.Controls.Add(topBar);
        }

        private static DataGridView NewReadonlyGrid()
        {
            return new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
        }

        private void BuildMeasuredTab(TabPage tab)
        {
            tab.BackColor = SystemColors.Control;
            tab.Padding = new Padding(6);

            Panel topBar = new Panel { Dock = DockStyle.Top, Height = 32 };
            _chkOverlayMeasured = new CheckBox
            {
                Text = "在工作台仿真视图叠加实机轨迹",
                Location = new Point(2, 6),
                AutoSize = true,
                Checked = true
            };
            _chkOverlayMeasured.CheckedChanged += delegate { UpdateMeasuredOverlay(); };
            topBar.Controls.Add(_chkOverlayMeasured);

            _btnExportMachineCsv = new Button
            {
                Text = "导出实机 CSV…",
                Size = new Size(112, 26),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Enabled = false
            };
            _btnExportMachineCsv.Click += BtnExportMachineCsv_Click;
            topBar.Controls.Add(_btnExportMachineCsv);
            topBar.Resize += delegate
            {
                _btnExportMachineCsv.Location = new Point(topBar.ClientSize.Width - _btnExportMachineCsv.Width - 2, 3);
            };

            Panel infoBar = new Panel { Dock = DockStyle.Top, Height = 60 };
            _lblRunInfo = MakeInfoLabel(3);
            _lblSampling = MakeInfoLabel(23);
            _lblWorstDeviation = MakeInfoLabel(43);
            infoBar.Controls.Add(_lblRunInfo);
            infoBar.Controls.Add(_lblSampling);
            infoBar.Controls.Add(_lblWorstDeviation);
            infoBar.Resize += delegate
            {
                _lblRunInfo.Width = Math.Max(120, infoBar.ClientSize.Width - 6);
                _lblSampling.Width = _lblRunInfo.Width;
                _lblWorstDeviation.Width = _lblRunInfo.Width;
            };

            Panel chartPanel = new Panel { Dock = DockStyle.Bottom, Height = 270 };
            _measuredChart = new ProfileChartControl
            {
                Dock = DockStyle.Fill,
                Mode = ProfileChartMode.MeasuredError,
                ShowCursor = false
            };
            chartPanel.Controls.Add(_measuredChart);

            _gridMeasured = NewReadonlyGrid();

            // A summary, not a list to choose from: the row under the cursor does not stand out.
            _gridMeasured.DefaultCellStyle.SelectionBackColor = SystemColors.Window;
            _gridMeasured.DefaultCellStyle.SelectionForeColor = SystemColors.ControlText;
            _gridMeasured.Columns.Add("Scope", "统计范围");
            _gridMeasured.Columns.Add("Samples", "采样点");
            _gridMeasured.Columns.Add("MaxErr", "最大(mm)");
            _gridMeasured.Columns.Add("MeanErr", "平均(mm)");
            _gridMeasured.Columns.Add("RmsErr", "RMS(mm)");
            _gridMeasured.Columns.Add("P95Err", "P95(mm)");

            float[] fillWeights = { 260f, 90f, 150f, 150f, 130f, 130f };
            for (int i = 0; i < fillWeights.Length; i++)
            {
                _gridMeasured.Columns[i].FillWeight = fillWeights[i];
                _gridMeasured.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
            }

            tab.Controls.Add(_gridMeasured);
            tab.Controls.Add(infoBar);
            tab.Controls.Add(chartPanel);
            tab.Controls.Add(topBar);
        }

        private Label MakeInfoLabel(int top)
        {
            Label label = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                Location = new Point(3, top),
                Size = new Size(700, 18)
            };
            label.TextChanged += delegate { _measuredToolTip.SetToolTip(label, label.Text); };
            return label;
        }

        private void BuildCodeTab(TabPage tab)
        {
            tab.BackColor = SystemColors.Control;
            tab.Padding = new Padding(6);

            Panel topBar = new Panel { Dock = DockStyle.Top, Height = 32 };
            _btnCopyCode = new Button { Text = "复制代码", Location = new Point(0, 2), Size = new Size(82, 26) };
            _btnCopyCode.Click += delegate
            {
                if (!string.IsNullOrEmpty(_txtCode.Text))
                {
                    Clipboard.SetText(_txtCode.Text);
                }
            };
            _lblCodeStatus = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                Location = new Point(92, 7),
                Height = 17,
                ForeColor = SystemColors.GrayText
            };
            ToolTip statusToolTip = new ToolTip();
            _lblCodeStatus.TextChanged += delegate { statusToolTip.SetToolTip(_lblCodeStatus, _lblCodeStatus.Text); };
            topBar.Resize += delegate
            {
                _lblCodeStatus.Width = Math.Max(120, topBar.ClientSize.Width - _lblCodeStatus.Left - 4);
            };
            topBar.Controls.Add(_btnCopyCode);
            topBar.Controls.Add(_lblCodeStatus);

            _txtCode = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                WordWrap = false,
                ScrollBars = ScrollBars.Both,
                Font = new Font("Consolas", 9f),
                BackColor = Color.White,
                HideSelection = true
            };
            // The native edit control selects all on focus after GotFocus, so the deselect is deferred.
            _txtCode.GotFocus += delegate { _txtCode.BeginInvoke(new Action(_txtCode.DeselectAll)); };

            tab.Controls.Add(_txtCode);
            tab.Controls.Add(topBar);
        }

        private void PopulateRegistries()
        {
            _suppressReplanDepth++;
            try
            {
                _cmbSequencer.Items.Clear();
                IReadOnlyList<IContourSequencer> seqs = _pipeline.Sequencers.GetAll();
                int defaultSeqIdx = 0;
                for (int i = 0; i < seqs.Count; i++)
                {
                    _cmbSequencer.Items.Add(new KeyValueItem(seqs[i].Id, seqs[i].DisplayName));
                    if (string.Equals(seqs[i].Id, "nearest-neighbor", StringComparison.OrdinalIgnoreCase))
                    {
                        defaultSeqIdx = i;
                    }
                }
                if (_cmbSequencer.Items.Count > 0)
                {
                    _cmbSequencer.SelectedIndex = defaultSeqIdx;
                }

                _cmbStrategy.Items.Clear();
                IReadOnlyList<IInterpolationStrategy> strats = _pipeline.Strategies.GetAll();
                for (int i = 0; i < strats.Count; i++)
                {
                    _cmbStrategy.Items.Add(new KeyValueItem(strats[i].Id, strats[i].DisplayName));
                }
                if (_cmbStrategy.Items.Count > 0)
                {
                    _cmbStrategy.SelectedIndex = 0;
                }
            }
            finally
            {
                _suppressReplanDepth--;
            }
        }

        private void RefreshSoftLimits()
        {
            _activeBounds = PmacStageTelemetry.ReadSoftLimits(_service);
            _overlay.SoftLimits = _activeBounds;
            string source = _activeBounds.FromController ? "板卡" : "默认";
            _lblBoundsSummary.Text = string.Format(
                CultureInfo.InvariantCulture,
                "软限位({0}): X[{1:0}..{2:0}] Y[{3:0}..{4:0}]",
                source,
                _activeBounds.XMinMm,
                _activeBounds.XMaxMm,
                _activeBounds.YMinMm,
                _activeBounds.YMaxMm);
        }

        private void UpdateMappingControlStates()
        {
            WorkspaceMappingMode mode = GetSelectedMappingMode();
            bool isFit = mode == WorkspaceMappingMode.FitPreserveScale || mode == WorkspaceMappingMode.FitFillWorkspace;
            bool isManual = mode == WorkspaceMappingMode.Manual;
            bool isAnchor = mode == WorkspaceMappingMode.AnchorToMachineOrigin;

            _numMargin.Enabled = isFit;
            _numScale.Enabled = isManual;
            _numOffsetX.Enabled = isManual || isAnchor;
            _numOffsetY.Enabled = isManual || isAnchor;
        }

        private void UpdateStrategyParamControl()
        {
            string stratId = GetSelectedStrategyId();
            _suppressReplanDepth++;
            try
            {
                IInterpolationStrategy strat;
                bool supportsPreComp = _pipeline.Strategies.TryGet(stratId, out strat) && strat.Capabilities.SupportsPreCompensation;
                _chkPreComp.Enabled = supportsPreComp;

                bool hasParam = true;
                if (string.Equals(stratId, "pmac-pvt", StringComparison.OrdinalIgnoreCase))
                {
                    _lblStrategyParam.Text = "弦误差(mm):";
                    ConfigureNumeric(_numStrategyParam, 0.001m, 1.0m, 0.02m, 3, 0.01m);
                }
                else if (string.Equals(stratId, "pmac-spline1", StringComparison.OrdinalIgnoreCase))
                {
                    _lblStrategyParam.Text = "段时 TM(ms):";
                    ConfigureNumeric(_numStrategyParam, 5m, 500m, 20m, 1, 5m);
                }
                else
                {
                    hasParam = false;
                }

                // LINEAR/CIRCLE has no parameter of its own; the segmentation time is a machine setting.
                _lblStrategyParam.Visible = hasParam;
                _numStrategyParam.Visible = hasParam;
                LayoutPlanGroup(hasParam);
            }
            finally
            {
                _suppressReplanDepth--;
            }
        }

        private void RefreshProgramSlots()
        {
            ProgramDirectory directory = PmacProgramDirectory.Read(_service);
            HashSet<int> stored = directory.IsRead ? new HashSet<int>(directory.StoredPrograms) : null;
            bool connected = _service != null && _service.IsConnected;
            string unknownStatus = connected ? "未知" : string.Empty;

            SortedSet<int> listed = new SortedSet<int>();
            for (int number = 1; number <= OfferedSlotCount; number++)
            {
                listed.Add(number);
            }
            if (stored != null)
            {
                listed.UnionWith(stored);
            }
            listed.Add(_programNumber);

            string typed = _cmbProgNumber.Text;
            _suppressReplanDepth++;
            try
            {
                _cmbProgNumber.BeginUpdate();
                _cmbProgNumber.Items.Clear();
                foreach (int number in listed)
                {
                    string status = stored == null ? unknownStatus : stored.Contains(number) ? "占用" : "空";
                    _cmbProgNumber.Items.Add(new ProgramSlotItem(number, status));
                }

                // Clearing the list empties the edit box as well.
                _cmbProgNumber.Text = typed;
                _cmbProgNumber.EndUpdate();
            }
            finally
            {
                _suppressReplanDepth--;
            }

            _slotToolTip.SetToolTip(_cmbProgNumber, connected && !directory.IsRead ? directory.Error : string.Empty);
        }

        private void ApplyProgramNumberText(bool commit)
        {
            int number;
            bool parsed = int.TryParse(
                _cmbProgNumber.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
            if (!parsed)
            {
                number = _programNumber;
            }
            else if (number < 1 || number > MaximumProgramNumber)
            {
                if (!commit)
                {
                    return;
                }
                number = Math.Max(1, Math.Min(MaximumProgramNumber, number));
            }

            if (number != _programNumber)
            {
                _programNumber = number;
                if (_suppressReplanDepth == 0)
                {
                    Replan();
                }
            }

            string text = number.ToString(CultureInfo.InvariantCulture);
            if (commit && _cmbProgNumber.Text != text)
            {
                _cmbProgNumber.Text = text;
            }
        }

        internal void CommitProgramNumber()
        {
            ApplyProgramNumberText(true);
        }

        private void DrawProgramSlotItem(object sender, DrawItemEventArgs e)
        {
            e.DrawBackground();
            ProgramSlotItem slot = e.Index >= 0 ? _cmbProgNumber.Items[e.Index] as ProgramSlotItem : null;
            if (slot != null)
            {
                TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
                Rectangle number = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, 50, e.Bounds.Height);
                Rectangle status = new Rectangle(number.Right, e.Bounds.Y, e.Bounds.Width - number.Width - 6, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, slot.Number.ToString(CultureInfo.InvariantCulture), e.Font, number, e.ForeColor, flags);
                TextRenderer.DrawText(e.Graphics, slot.Status, e.Font, status, e.ForeColor, flags);
            }
            e.DrawFocusRectangle();
        }

        private PathPlanningOptions ReadOptionsFromUi()
        {
            string stratId = GetSelectedStrategyId();
            PathPlanningOptions opt = new PathPlanningOptions
            {
                Mapping = new WorkspaceMappingOptions
                {
                    Mode = GetSelectedMappingMode(),
                    MarginMm = (double)_numMargin.Value,
                    Scale = (double)_numScale.Value,
                    RotationDeg = (double)_numRotation.Value,
                    OffsetXMm = (double)_numOffsetX.Value,
                    OffsetYMm = (double)_numOffsetY.Value
                },
                ChainToleranceMm = (double)_numChainTol.Value,
                SequencerId = GetSelectedSequencerId(),
                StrategyId = stratId,
                FeedrateMmPerSec = (double)_numFeed.Value,
                CornerExactStopAngleDeg = (double)_numCornerAngle.Value,
                EnableSplinePreCompensation = _chkPreComp.Checked,
                Emit = new PmacEmitOptions
                {
                    ProgramNumber = _programNumber,
                    CoordinateSystem = 1,
                    EmitSetupHeader = true
                }
            };
            ReadMachineSettings().ApplyTo(opt);

            double paramVal = (double)_numStrategyParam.Value;
            if (string.Equals(stratId, "pmac-pvt", StringComparison.OrdinalIgnoreCase))
            {
                opt.MaxChordErrorMm = paramVal;
            }
            else if (string.Equals(stratId, "pmac-spline1", StringComparison.OrdinalIgnoreCase))
            {
                opt.SplineSegmentTimeMs = paramVal;
            }

            return opt;
        }

        private void UpdateCodePreview()
        {
            if (_currentPlan == null)
            {
                _txtCode.Text = string.Empty;
                _lblCodeStatus.Text = string.Empty;
                _btnExportPmc.Enabled = false;
                return;
            }

            PathPlanningOptions opt = ReadOptionsFromUi();
            _currentEmit = _emitter.Emit(_currentPlan, opt.Emit);
            _btnExportPmc.Enabled = _currentEmit.Success;
            _btnExportCsv.Enabled = _currentPlan.SimulatedTrajectory.Count > 0;

            int warningCount = 0;
            string firstWarning = null;
            for (int i = 0; i < _currentPlan.Diagnostics.Count; i++)
            {
                PlanDiagnostic diag = _currentPlan.Diagnostics[i];
                if (diag.Severity == DiagnosticSeverity.Warning)
                {
                    warningCount++;
                    if (firstWarning == null)
                    {
                        firstWarning = diag.Message;
                    }
                }
            }
            string warningSuffix = warningCount > 0
                ? string.Format(" | 警告 {0} 条：{1}", warningCount, firstWarning)
                : string.Empty;

            if (_currentEmit.Success)
            {
                _txtCode.Text = _currentEmit.ProgramText;
                _lblCodeStatus.Text = string.Format("7-bit ASCII 校验通过（{0} 行）{1}", _currentEmit.ProgramText.Split('\n').Length, warningSuffix);
                _lblCodeStatus.ForeColor = SystemColors.GrayText;
            }
            else
            {
                _txtCode.Text = "; Export blocked:\r\n; " + string.Join("\r\n; ", _currentEmit.Errors);
                _lblCodeStatus.Text = "已禁止导出：" + string.Join("；", _currentEmit.Errors);
                _lblCodeStatus.ForeColor = ErrorRed;
            }
            UpdateMachineControls();
        }

        private void BtnInstall_Click(object sender, EventArgs e)
        {
            if (_currentPlan == null || _currentEmit == null || !_currentEmit.Success)
            {
                return;
            }

            // Entering the program is one synchronous exchange per statement.
            Cursor.Current = Cursors.WaitCursor;
            try
            {
                _machine.Install(_currentPlan, _currentEmit.ProgramText, _confirmOverwrite);
            }
            finally
            {
                Cursor.Current = Cursors.Default;
            }
            UpdateMachineControls();
        }

        private void BtnMachineRun_Click(object sender, EventArgs e)
        {
            if (_machine.State == MotionExecutorState.Running)
            {
                _machine.Pause();
            }
            else if (_machine.State == MotionExecutorState.Paused)
            {
                _machine.Resume();
            }
            else
            {
                // From here on the viewport marker follows the axes, so the simulation returns to time zero.
                StopPlaybackTimer();
                _executor.Stop();
                _executor.SeekToTimeMs(0.0);
                UpdatePlayButtonText();
                if (_machine.Start() == null)
                {
                    // A gathered run writes its record while the program runs, so the last one goes; without
                    // error analysis the last one stays.
                    if (_chkErrorAnalysis.Checked)
                    {
                        _machineReport = null;
                    }
                    UpdateMeasuredComparison();
                }
            }

            SyncMachineTimer();
            UpdateMachineControls();
        }

        private void SyncMachineTimer()
        {
            if (_machine.State == MotionExecutorState.Running)
            {
                _machineTimer.Start();
            }
            else
            {
                _machineTimer.Stop();
            }
        }

        /// <summary>Dialogs take the top-level form as their owner; embedded in the main window this is the host.</summary>
        private IWin32Window DialogOwner
        {
            get { return FindForm() ?? (IWin32Window)this; }
        }

        private bool ConfirmOverwriteWithDialog(string message)
        {
            return MessageBox.Show(
                DialogOwner,
                message + "\r\n控制器中的程序会被当前规划替换，且只写入 RAM，除非另行 SAVE。",
                "覆盖控制器程序",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) == DialogResult.Yes;
        }

        private void UpdateMachineControls()
        {
            bool active = _machine.IsActive;
            bool connected = _service != null && _service.IsConnected;
            bool planReady = _currentPlan != null && _currentEmit != null && _currentEmit.Success;
            bool current = planReady && _machine.IsInstalledFor(_currentPlan, _currentEmit.ProgramText);

            _leftPanel.Enabled = !active;
            _btnInstall.Enabled = connected && planReady && !active;
            _btnMachineRun.Enabled = connected && (active || current);
            _btnMachineRun.Text = _machine.State == MotionExecutorState.Running
                ? "暂停"
                : _machine.State == MotionExecutorState.Paused ? "继续" : "运行";
            _btnMachineStop.Enabled = active;
            _chkErrorAnalysis.Enabled = !active;
            _chkStream.Enabled = !active;
            _btnPlayPause.Enabled = !active;
            _btnResetPlay.Enabled = !active;
            _trkTimeline.Enabled = !active;
            _cmbSpeedMult.Enabled = !active;
            SyncMarkerSource();

            ShowMachineStatus(!current && _machine.IsInstalled);

            UpdateStatusBar();

            if (active != _machineWasActive)
            {
                _machineWasActive = active;
                Action handler = MachineStateChanged;
                if (handler != null)
                {
                    handler();
                }
            }
        }

        /// <summary>
        /// The executor's status on the machine label. A streamed run changes it at every poll, while the
        /// program is being sent, so it is shown again then and not only when the controls are updated.
        /// </summary>
        private void ShowMachineStatus(bool stale)
        {
            string status = _machine.StatusMessage;
            bool isError = _machine.StatusIsError;
            if (stale && !isError)
            {
                status = "规划或参数已变更，请重新下载校验";
            }
            _lblMachineStatus.Text = status;
            _lblMachineStatus.ForeColor = isError ? ErrorRed : SystemColors.GrayText;
            _machineToolTip.SetToolTip(
                _lblMachineStatus,
                isError && !string.IsNullOrEmpty(_machine.LastReadbackText)
                    ? status + Environment.NewLine + Environment.NewLine + _machine.LastReadbackText
                    : status);
        }

        private void UpdateStatusBar()
        {
            if (_currentPlan == null || _currentPlan.OrderedContours.Count == 0)
            {
                _lblStatusSummary.Text = "轮廓: 0 | 加工: 0.0 mm | 空移: 0.0 mm | 耗时: 0.0 s";
                _lblBoundsStatus.Text = _planStale ? "画布已更新，请点击「重新规划」" : "行程校验: 待规划";
                _lblBoundsStatus.ForeColor = SystemColors.GrayText;
                return;
            }

            PlanStatistics s = _currentPlan.Statistics;
            string staleTag = _planStale ? " [画布已变更]" : string.Empty;
            _lblStatusSummary.Text = string.Format(
                CultureInfo.InvariantCulture,
                "轮廓: {0} | 加工: {1:0.0} mm | 空移: {2:0.0} mm (省 {3:0}%) | 耗时: {4:0.00} s | 最大误差: {5:0.####} mm{6}",
                s.ContourCount,
                s.CuttingLengthMm,
                s.RapidLengthMm,
                s.RapidSavingsPercent,
                s.EstimatedDurationSec,
                _currentPlan.Accuracy.MaxErrorMm,
                staleTag);

            if (_machine.IsActive)
            {
                _lblBoundsStatus.Text = _planStale ? "实机运行中：画布变更待重新规划" : "实机运行中：规划已锁定";
                _lblBoundsStatus.ForeColor = SystemColors.ControlText;
            }
            else if (_currentPlan.Validation.IsValid)
            {
                _lblBoundsStatus.Text = "行程校验: 通过";
                _lblBoundsStatus.ForeColor = SystemColors.ControlText;
            }
            else
            {
                _lblBoundsStatus.Text = string.Format("行程校验: 越限 {0} 处（已禁止导出）", _currentPlan.Validation.Violations.Count);
                _lblBoundsStatus.ForeColor = ErrorRed;
            }

            if (_lblBoundsStatus.Parent != null)
            {
                _lblBoundsStatus.Left = Math.Max(
                    _lblStatusSummary.Right + 16,
                    _lblBoundsStatus.Parent.ClientSize.Width - _lblBoundsStatus.Width - 12);
            }
        }

        private void PopulateComparisonGrid()
        {
            _gridCompare.Rows.Clear();
            for (int i = 0; i < _comparisonRows.Count; i++)
            {
                StrategyComparisonRow r = _comparisonRows[i];
                _gridCompare.Rows.Add(
                    r.DisplayName,
                    r.BlockCount,
                    r.EstimatedDurationSec.ToString("0.00", CultureInfo.InvariantCulture),
                    r.MaxErrorMm.ToString("0.#####", CultureInfo.InvariantCulture),
                    r.RmsErrorMm.ToString("0.#####", CultureInfo.InvariantCulture),
                    r.P95ErrorMm.ToString("0.#####", CultureInfo.InvariantCulture),
                    r.PeakSpeedMmPerSec.ToString("0.0", CultureInfo.InvariantCulture),
                    r.IsWithinBounds ? "通过" : "越限");
            }
            UpdateComparisonOverlay();
        }

        private void UpdateComparisonOverlay()
        {
            if (!_chkOverlaySelected.Checked || _gridCompare.SelectedRows.Count == 0)
            {
                _overlay.ComparisonPlan = null;
                return;
            }
            int idx = _gridCompare.SelectedRows[0].Index;
            if (idx >= 0 && idx < _comparisonRows.Count)
            {
                MotionPlan candidate = _comparisonRows[idx].Plan;
                _overlay.ComparisonPlan = (_currentPlan != null && candidate.StrategyId == _currentPlan.StrategyId)
                    ? null
                    : candidate;
            }
        }

        private void SelectStrategyById(string strategyId)
        {
            for (int i = 0; i < _cmbStrategy.Items.Count; i++)
            {
                KeyValueItem item = _cmbStrategy.Items[i] as KeyValueItem;
                if (item != null && string.Equals(item.Key, strategyId, StringComparison.OrdinalIgnoreCase))
                {
                    _cmbStrategy.SelectedIndex = i;
                    return;
                }
            }
        }

        private void BtnPlayPause_Click(object sender, EventArgs e)
        {
            if (_currentPlan == null || _currentPlan.SimulatedTrajectory.Count == 0)
            {
                return;
            }

            if (_executor.State == MotionExecutorState.Running)
            {
                _executor.Pause();
                StopPlaybackTimer();
            }
            else if (_executor.State == MotionExecutorState.Paused)
            {
                _executor.Resume();
                _playbackTimer.Start();
            }
            else
            {
                _executor.Start();
                _playbackTimer.Start();
            }
            UpdatePlayButtonText();
        }

        private void PlaybackTimer_Tick(object sender, EventArgs e)
        {
            if (!_executor.AdvanceByRealMs(_playbackTimer.Interval))
            {
                StopPlaybackTimer();
                UpdatePlayButtonText();
            }
        }

        private void Executor_ProgressChanged(MotionExecutionProgress progress)
        {
            _overlay.CurrentSample = progress.CurrentSample;
            _chart.CurrentTimeMs = progress.CurrentTimeMs;
            SyncTimelineControls(progress.CurrentTimeMs, progress.TotalTimeMs, progress.CurrentSample);
        }

        /// <summary>What the machine timer does while the program runs; tests call it themselves.</summary>
        internal void PollMachine()
        {
            _machine.Poll();

            // A streamed run reports how far its program has been sent at every poll.
            if (_machine.IsActive)
            {
                ShowMachineStatus(false);
            }
        }

        private void Machine_Completed(MotionExecutionCompleted completed)
        {
            SyncMachineTimer();

            // The executor seals the record of the run before it raises Completed. A run without error
            // analysis leaves the report of an earlier run in place.
            MachineTrajectoryRecord record = _machine.LastRun;
            if (record != null)
            {
                _machineReport = MachineTrajectoryComparison.Compare(record.Plan, record);
                UpdateMeasuredComparison();
            }

            if (_planStale)
            {
                // The canvas changed while the controller ran; show what is on it now before anything can run again.
                Replan();
            }
            else
            {
                UpdateMachineControls();
            }
        }

        private void Executor_Completed(MotionExecutionCompleted completed)
        {
            StopPlaybackTimer();
            UpdatePlayButtonText();
        }

        private void UpdateMeasuredComparison()
        {
            MachineTrajectoryReport report = _machineReport;
            _btnExportMachineCsv.Enabled = report != null;
            _measuredChart.Plan = report != null ? report.Record.Plan : _currentPlan;
            _measuredChart.MeasuredDeviations = report != null ? report.Deviations : null;
            ShowMeasuredRun();
            PopulateMeasuredGrid();
            UpdateMeasuredOverlay();
        }

        private void ShowMeasuredRun()
        {
            MachineTrajectoryReport report = _machineReport;
            if (report == null)
            {
                _lblRunInfo.Text = _chkErrorAnalysis.Checked
                    ? "尚无实机轨迹：从「运行」启动起，控制器用 GATHER 采集两轴的实际位置与指令位置，程序结束后在这里与规划路径对比"
                    : "未采集实机轨迹：「误差分析」未勾选时不采集，要对比请先勾选再运行";
                _lblSampling.Text = string.Empty;
                _lblWorstDeviation.Text = string.Empty;
                return;
            }

            MachineTrajectoryRecord record = report.Record;
            StringBuilder run = new StringBuilder();
            run.AppendFormat(
                CultureInfo.InvariantCulture,
                "{0:yyyy-MM-dd HH:mm:ss}  {1}（{2}）{3}",
                record.StartedAt,
                record.Plan.StrategyDisplayName,
                record.IsStreamed ? "流式下发" : "PROG " + record.ProgramNumber.ToString(CultureInfo.InvariantCulture),
                record.CompletedNormally ? "运行完成" : "提前结束");
            if (!ReferenceEquals(record.Plan, _currentPlan))
            {
                run.Append("  当前规划已变更，视图里不再叠加这次轨迹");
            }
            _lblRunInfo.Text = run.ToString();

            StringBuilder sampling = new StringBuilder();
            sampling.AppendFormat(
                CultureInfo.InvariantCulture,
                "采样 {0} 点，周期 {1:0.###} ms，其中空移 {2} 点  用时 {3:0.00} s",
                record.Samples.Count,
                record.SamplePeriodMs,
                report.RapidSampleCount,
                record.DurationMs / 1000.0);
            if (record.LostSamples > 0)
            {
                sampling.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "  缺 {0} 个样本（没来得及读出就被覆盖）",
                    record.LostSamples);
            }
            if (record.IsTruncated)
            {
                sampling.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "  记录在 {0:0.00} s 中断，之后的轨迹没有记录",
                    record.DurationMs / 1000.0);
            }
            _lblSampling.Text = sampling.ToString();

            MachineDeviation worst = report.Worst;
            if (worst == null)
            {
                _lblWorstDeviation.Text = "记录点都不在图纸上，没有可计算的偏差";
                return;
            }
            _lblWorstDeviation.Text = string.Format(
                CultureInfo.InvariantCulture,
                "最大偏差 {0:0.####} mm，出现在 t = {1:0.00} s 的{2}上{3}；跟随误差最大 {4:0.####} mm",
                worst.ErrorMm,
                worst.Sample.TimeMs / 1000.0,
                worst.OnArc ? "圆弧" : "直线",
                worst.SpeedMmPerSec.HasValue
                    ? string.Format(CultureInfo.InvariantCulture, "，当时速度约 {0:0.0} mm/s", worst.SpeedMmPerSec.Value)
                    : string.Empty,
                report.FollowingError.MaxErrorMm);
        }

        private void PopulateMeasuredGrid()
        {
            _gridMeasured.Rows.Clear();
            if (_machineReport == null)
            {
                return;
            }
            AddMeasuredRow("加工全程", _machineReport.Overall);
            AddMeasuredRow("直线段", _machineReport.OnLines);
            AddMeasuredRow("圆弧段", _machineReport.OnArcs);
            AddMeasuredRow("跟随误差（实际位置对指令位置）", _machineReport.FollowingError);
        }

        private void AddMeasuredRow(string scope, TrajectoryComparisonReport summary)
        {
            _gridMeasured.Rows.Add(
                scope,
                summary.CuttingSampleCount,
                summary.MaxErrorMm.ToString("0.#####", CultureInfo.InvariantCulture),
                summary.MeanErrorMm.ToString("0.#####", CultureInfo.InvariantCulture),
                summary.RmsErrorMm.ToString("0.#####", CultureInfo.InvariantCulture),
                summary.P95ErrorMm.ToString("0.#####", CultureInfo.InvariantCulture));
        }

        /// <summary>The measured path belongs to the plan it ran; over another plan it would be misplaced.</summary>
        private void UpdateMeasuredOverlay()
        {
            MachineTrajectoryRecord record = _machineReport != null ? _machineReport.Record : null;
            bool shown = _chkOverlayMeasured.Checked && record != null && ReferenceEquals(record.Plan, _currentPlan);
            _overlay.MeasuredTrajectory = shown ? record.Samples : null;
        }

        private void BtnExportMachineCsv_Click(object sender, EventArgs e)
        {
            if (_machineReport == null)
            {
                return;
            }

            MachineTrajectoryRecord record = _machineReport.Record;
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "导出实机轨迹与偏差 CSV";
                dlg.Filter = "CSV 数据表|*.csv";
                dlg.FileName = string.Format(
                    CultureInfo.InvariantCulture,
                    "machine_{0}_{1:yyyyMMdd_HHmmss}.csv",
                    record.Plan.StrategyId,
                    record.StartedAt);
                if (dlg.ShowDialog(DialogOwner) != DialogResult.OK)
                {
                    return;
                }
                TrajectoryCsvExporter.SaveMachineTrajectoryCsv(dlg.FileName, _machineReport);
            }
        }

        private void SyncTimelineControls(double currentMs, double totalMs, TrajectorySample sample)
        {
            if (totalMs > 0)
            {
                int val = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, currentMs / totalMs)) * _trkTimeline.Maximum);
                if (_trkTimeline.Value != val)
                {
                    _trkTimeline.Value = val;
                }
            }
            else
            {
                _trkTimeline.Value = 0;
            }

            double speed = sample != null ? sample.SpeedMmPerSec : 0.0;
            _lblPlayReadout.Text = string.Format(
                CultureInfo.InvariantCulture,
                "t={0:0.00}s v={1:0.0}",
                currentMs / 1000.0,
                speed);
        }

        private void UpdatePlayButtonText()
        {
            _btnPlayPause.Text = _executor.State == MotionExecutorState.Running ? "暂停" : "播放";
            SyncMarkerSource();
        }

        /// <summary>
        /// The tool marker follows the axes read from the controller as soon as nothing moves the tool along
        /// the plan; while the controller runs the program or the simulation plays, it follows that instead.
        /// </summary>
        private void SyncMarkerSource()
        {
            bool planMovesTheTool = _machine.IsActive
                || _executor.State == MotionExecutorState.Running
                || _executor.State == MotionExecutorState.Paused;
            _overlay.FollowLivePosition = !planMovesTheTool;
        }

        private void StopPlaybackTimer()
        {
            _playbackTimer.Stop();
        }

        private void BtnExportPmc_Click(object sender, EventArgs e)
        {
            UpdateCodePreview();
            if (_currentEmit == null || !_currentEmit.Success)
            {
                MessageBox.Show(
                    "当前路径规划未通过行程或语法校验，无法导出 .pmc。",
                    "导出 .pmc",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "导出 Turbo PMAC 运动程序";
                dlg.Filter = "PMAC 运动程序|*.pmc|所有文件|*.*";
                dlg.FileName = string.Format("prog{0}_{1}.pmc", _programNumber, _currentPlan.StrategyId);
                if (dlg.ShowDialog(DialogOwner) != DialogResult.OK)
                {
                    return;
                }
                File.WriteAllText(dlg.FileName, _currentEmit.ProgramText, Encoding.ASCII);
            }
        }

        private void BtnExportCsv_Click(object sender, EventArgs e)
        {
            if (_currentPlan == null || _currentPlan.SimulatedTrajectory.Count == 0)
            {
                return;
            }

            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "导出仿真轨迹与对比数据 CSV";
                dlg.Filter = "CSV 数据表|*.csv";
                dlg.FileName = string.Format("trajectory_{0}.csv", _currentPlan.StrategyId);
                if (dlg.ShowDialog(DialogOwner) != DialogResult.OK)
                {
                    return;
                }
                if (_tabs.SelectedIndex == 1 && _comparisonRows.Count > 0)
                {
                    TrajectoryCsvExporter.SaveComparisonCsv(dlg.FileName, _comparisonRows);
                }
                else
                {
                    TrajectoryCsvExporter.SaveTrajectoryCsv(dlg.FileName, _currentPlan);
                }
            }
        }

        private void Canvas_ShapesChanged()
        {
            if (IsDisposed)
            {
                return;
            }
            IReadOnlyList<GeoShape> shapes = _shapesProvider();
            if (shapes != null && shapes.Count <= AutoReplanShapeThreshold)
            {
                Replan();
            }
            else
            {
                _planStale = true;
                UpdateStatusBar();
            }
        }

        // Esc must stop a running program no matter which control inside the pane holds focus; a
        // UserControl has no KeyPreview, so the command-key pass is the reliable interception point.
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if ((keyData & Keys.KeyCode) == Keys.Escape && _machine.IsActive)
            {
                StopMachineMotion();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // Stopping a running program waits for the axes to be confirmed still, so it belongs to the user's
        // close (MainForm.OnFormClosing calls StopMachineMotion), not to this teardown.
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopPlaybackTimer();
                _machineTimer.Stop();
                if (_canvas != null)
                {
                    _canvas.ShapesChanged -= Canvas_ShapesChanged;
                    _canvas.SetPlanOverlay(null);
                }
                _playbackTimer.Dispose();
                _machineTimer.Dispose();
                _machineToolTip.Dispose();
                _slotToolTip.Dispose();
                _settingsToolTip.Dispose();
                _measuredToolTip.Dispose();
            }
            base.Dispose(disposing);
        }

        private WorkspaceMappingMode GetSelectedMappingMode()
        {
            KeyValueItem item = _cmbMode.SelectedItem as KeyValueItem;
            if (item == null) return WorkspaceMappingMode.FitPreserveScale;
            return (WorkspaceMappingMode)Enum.Parse(typeof(WorkspaceMappingMode), item.Key);
        }

        private string GetSelectedSequencerId()
        {
            KeyValueItem item = _cmbSequencer.SelectedItem as KeyValueItem;
            return item != null ? item.Key : "nearest-neighbor";
        }

        private string GetSelectedStrategyId()
        {
            KeyValueItem item = _cmbStrategy.SelectedItem as KeyValueItem;
            return item != null ? item.Key : "pmac-linear-circle";
        }

        private static Label MakeLabel(string text, int x, int y)
        {
            return new Label { Text = text, Location = new Point(x, y), AutoSize = true };
        }

        private NumericUpDown MakeNumeric(int x, int y, int width, decimal min, decimal max, decimal val, int decimals, decimal inc, bool machineSetting = false)
        {
            NumericUpDown num = new NumericUpDown
            {
                Location = new Point(x, y),
                Width = width,
                Minimum = min,
                Maximum = max,
                DecimalPlaces = decimals,
                Increment = inc,
                Value = val
            };
            num.ValueChanged += delegate
            {
                if (_suppressReplanDepth != 0)
                {
                    return;
                }

                Replan();
                if (machineSetting)
                {
                    SaveMachineSettings();
                }
            };
            return num;
        }

        private static void ConfigureNumeric(NumericUpDown num, decimal min, decimal max, decimal value, int decimals, decimal inc)
        {
            num.DecimalPlaces = decimals;
            num.Increment = inc;
            num.Minimum = min;
            num.Maximum = max;
            num.Value = Math.Max(min, Math.Min(max, value));
        }
    }
}
