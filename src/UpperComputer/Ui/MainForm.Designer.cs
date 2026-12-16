using System.Drawing;
using System.Windows.Forms;

namespace UpperComputer.Ui
{
    partial class MainForm
    {
        private System.ComponentModel.IContainer components = null;

        private MenuStrip menuStrip1;
        private ToolStripMenuItem fileToolStripMenuItem;
        private ToolStripMenuItem newToolStripMenuItem;
        private ToolStripMenuItem openDxfToolStripMenuItem;
        private ToolStripMenuItem openProjectToolStripMenuItem;
        private ToolStripMenuItem saveToolStripMenuItem;
        private ToolStripMenuItem saveAsToolStripMenuItem;
        private ToolStripMenuItem exportDxfToolStripMenuItem;
        private ToolStripMenuItem exportDwgToolStripMenuItem;
        private ToolStripMenuItem exitToolStripMenuItem;

        private ToolStripMenuItem editToolStripMenuItem;
        private ToolStripMenuItem selectToolStripMenuItem;
        private ToolStripMenuItem lineToolStripMenuItem;
        private ToolStripMenuItem rectangleToolStripMenuItem;
        private ToolStripMenuItem circleToolStripMenuItem;
        private ToolStripMenuItem arcToolStripMenuItem;
        private ToolStripMenuItem polylineToolStripMenuItem;
        private ToolStripMenuItem starToolStripMenuItem;
        private ToolStripMenuItem freehandToolStripMenuItem;
        private ToolStripMenuItem inputCoordToolStripMenuItem;
        private ToolStripMenuItem undoTooStripMenuItem;
        private ToolStripMenuItem deleteToolStripMenuItem;
        private ToolStripMenuItem clearToolStripMenuItem;

        private ToolStripMenuItem viewToolStripMenuItem;
        private ToolStripMenuItem zoomInToolStripMenuItem;
        private ToolStripMenuItem zoomOutToolStripMenuItem;
        private ToolStripMenuItem resetViewToolStripMenuItem;
        private ToolStripMenuItem gridToolStripMenuItem;
        private ToolStripMenuItem snapToolStripMenuItem;
        private ToolStripMenuItem axisToolStripMenuItem;
        private ToolStripMenuItem readoutToolStripMenuItem;

        private ToolStripMenuItem debugToolStripMenuItem;
        private ToolStripMenuItem jogDebugToolStripMenuItem;

        private ToolStripMenuItem pathToolStripMenuItem;
        private ToolStripMenuItem pathPlanningToolStripMenuItem;

        private ToolStrip toolStrip1;
        private ToolStripButton btnSelect;
        private ToolStripButton btnLine;
        private ToolStripButton btnRectangle;
        private ToolStripButton btnCircle;
        private ToolStripButton btnArc;
        private ToolStripButton btnPolyline;
        private ToolStripButton btnStar;
        private ToolStripButton btnFreehand;
        private ToolStripButton btnInput;
        private ToolStripSeparator sepTool1;
        private ToolStripButton btnUndo;
        private ToolStripButton btnDelete;
        private ToolStripButton btnFit;
        private ToolStripSeparator sepTool2;
        private ToolStripButton btnConnect;
        private ToolStripButton btnDisconnect;
        private ToolStripButton btnOpen;
        private ToolStripButton btnSave;
        private ToolStripButton btnPathPlan;

        private CanvasPanel canvasPanel1;
        private CoordinateInputPanel inputPanel1;
        private Panel pnlRight;
        private GroupBox grpInfo;
        private Label lblPosTitle;
        private Label lblPos;
        private Label lblHomeTitle;
        private Label lblHome;
        private Label lblHomeFaultTitle;
        private Label lblHomeFault;
        private Label lblCountTitle;
        private Label lblCount;
        private Label lblScaleTitle;
        private Label lblScale;
        private GroupBox grpMotion;
        private Button btnHome;
        private Button btnGoZero;
        private Button btnStop;
        private Button btnManualControl;

        private StatusStrip statusStrip1;
        private ToolStripStatusLabel tsslConnection;
        private ToolStripStatusLabel tsslCoord;
        private ToolStripStatusLabel tsslCount;
        private ToolStripStatusLabel tsslHint;
        private ToolStripStatusLabel tsslAlarm;

        private System.Windows.Forms.Timer timer1;
        private ToolTip toolTip1;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            this.components = new System.ComponentModel.Container();
            this.menuStrip1 = new MenuStrip();
            this.fileToolStripMenuItem = new ToolStripMenuItem();
            this.newToolStripMenuItem = new ToolStripMenuItem();
            this.openDxfToolStripMenuItem = new ToolStripMenuItem();
            this.openProjectToolStripMenuItem = new ToolStripMenuItem();
            this.saveToolStripMenuItem = new ToolStripMenuItem();
            this.saveAsToolStripMenuItem = new ToolStripMenuItem();
            this.exportDxfToolStripMenuItem = new ToolStripMenuItem();
            this.exportDwgToolStripMenuItem = new ToolStripMenuItem();
            this.exitToolStripMenuItem = new ToolStripMenuItem();
            this.editToolStripMenuItem = new ToolStripMenuItem();
            this.selectToolStripMenuItem = new ToolStripMenuItem();
            this.lineToolStripMenuItem = new ToolStripMenuItem();
            this.rectangleToolStripMenuItem = new ToolStripMenuItem();
            this.circleToolStripMenuItem = new ToolStripMenuItem();
            this.arcToolStripMenuItem = new ToolStripMenuItem();
            this.polylineToolStripMenuItem = new ToolStripMenuItem();
            this.starToolStripMenuItem = new ToolStripMenuItem();
            this.freehandToolStripMenuItem = new ToolStripMenuItem();
            this.inputCoordToolStripMenuItem = new ToolStripMenuItem();
            this.undoTooStripMenuItem = new ToolStripMenuItem();
            this.deleteToolStripMenuItem = new ToolStripMenuItem();
            this.clearToolStripMenuItem = new ToolStripMenuItem();
            this.viewToolStripMenuItem = new ToolStripMenuItem();
            this.zoomInToolStripMenuItem = new ToolStripMenuItem();
            this.zoomOutToolStripMenuItem = new ToolStripMenuItem();
            this.resetViewToolStripMenuItem = new ToolStripMenuItem();
            this.gridToolStripMenuItem = new ToolStripMenuItem();
            this.snapToolStripMenuItem = new ToolStripMenuItem();
            this.axisToolStripMenuItem = new ToolStripMenuItem();
            this.readoutToolStripMenuItem = new ToolStripMenuItem();
            this.debugToolStripMenuItem = new ToolStripMenuItem();
            this.jogDebugToolStripMenuItem = new ToolStripMenuItem();
            this.pathToolStripMenuItem = new ToolStripMenuItem();
            this.pathPlanningToolStripMenuItem = new ToolStripMenuItem();
            this.toolStrip1 = new ToolStrip();
            this.btnSelect = new ToolStripButton();
            this.btnLine = new ToolStripButton();
            this.btnRectangle = new ToolStripButton();
            this.btnCircle = new ToolStripButton();
            this.btnArc = new ToolStripButton();
            this.btnPolyline = new ToolStripButton();
            this.btnStar = new ToolStripButton();
            this.btnFreehand = new ToolStripButton();
            this.btnInput = new ToolStripButton();
            this.sepTool1 = new ToolStripSeparator();
            this.btnUndo = new ToolStripButton();
            this.btnDelete = new ToolStripButton();
            this.btnFit = new ToolStripButton();
            this.sepTool2 = new ToolStripSeparator();
            this.btnConnect = new ToolStripButton();
            this.btnDisconnect = new ToolStripButton();
            this.btnOpen = new ToolStripButton();
            this.btnSave = new ToolStripButton();
            this.btnPathPlan = new ToolStripButton();
            this.canvasPanel1 = new CanvasPanel();
            this.inputPanel1 = new CoordinateInputPanel();
            this.pnlRight = new Panel();
            this.grpInfo = new GroupBox();
            this.lblPosTitle = new Label();
            this.lblPos = new Label();
            this.lblHomeTitle = new Label();
            this.lblHome = new Label();
            this.lblHomeFaultTitle = new Label();
            this.lblHomeFault = new Label();
            this.lblCountTitle = new Label();
            this.lblCount = new Label();
            this.lblScaleTitle = new Label();
            this.lblScale = new Label();
            this.grpMotion = new GroupBox();
            this.btnHome = new Button();
            this.btnGoZero = new Button();
            this.btnStop = new Button();
            this.btnManualControl = new Button();
            this.statusStrip1 = new StatusStrip();
            this.tsslConnection = new ToolStripStatusLabel();
            this.tsslCoord = new ToolStripStatusLabel();
            this.tsslCount = new ToolStripStatusLabel();
            this.tsslHint = new ToolStripStatusLabel();
            this.tsslAlarm = new ToolStripStatusLabel();
            this.timer1 = new System.Windows.Forms.Timer(this.components);
            this.toolTip1 = new ToolTip(this.components);

            this.menuStrip1.Items.AddRange(new ToolStripItem[]
            {
                this.fileToolStripMenuItem,
                this.editToolStripMenuItem,
                this.viewToolStripMenuItem,
                this.debugToolStripMenuItem,
                this.pathToolStripMenuItem
            });
            this.menuStrip1.Location = new Point(0, 0);
            this.menuStrip1.Size = new Size(1180, 25);
            this.menuStrip1.TabIndex = 0;

            // 文件
            this.fileToolStripMenuItem.Text = "文件";
            this.fileToolStripMenuItem.DropDownItems.AddRange(new ToolStripItem[]
            {
                this.newToolStripMenuItem,
                this.openDxfToolStripMenuItem,
                this.openProjectToolStripMenuItem,
                this.saveToolStripMenuItem,
                this.saveAsToolStripMenuItem,
                this.exportDxfToolStripMenuItem,
                this.exportDwgToolStripMenuItem,
                this.exitToolStripMenuItem
            });
            this.newToolStripMenuItem.Text = "新建";
            this.newToolStripMenuItem.ShortcutKeys = Keys.Control | Keys.N;
            this.newToolStripMenuItem.Click += new System.EventHandler(this.newToolStripMenuItem_Click);
            this.openDxfToolStripMenuItem.Text = "打开 CAD 图纸…";
            this.openDxfToolStripMenuItem.ShortcutKeys = Keys.Control | Keys.O;
            this.openDxfToolStripMenuItem.Click += new System.EventHandler(this.btnOpen_Click);
            this.openProjectToolStripMenuItem.Text = "打开工程…";
            this.openProjectToolStripMenuItem.Click += new System.EventHandler(this.openProjectToolStripMenuItem_Click);
            this.saveToolStripMenuItem.Text = "保存工程";
            this.saveToolStripMenuItem.ShortcutKeys = Keys.Control | Keys.S;
            this.saveToolStripMenuItem.Click += new System.EventHandler(this.btnSave_Click);
            this.saveAsToolStripMenuItem.Text = "另存为…";
            this.saveAsToolStripMenuItem.Click += new System.EventHandler(this.saveAsToolStripMenuItem_Click);
            this.exportDxfToolStripMenuItem.Text = "导出 DXF 图纸…";
            this.exportDxfToolStripMenuItem.Click += new System.EventHandler(this.exportDxfToolStripMenuItem_Click);
            this.exportDwgToolStripMenuItem.Text = "导出 DWG 图纸…";
            this.exportDwgToolStripMenuItem.Click += new System.EventHandler(this.exportDwgToolStripMenuItem_Click);
            this.exitToolStripMenuItem.Text = "退出";
            this.exitToolStripMenuItem.Click += new System.EventHandler(this.exitToolStripMenuItem_Click);

            // 编辑
            this.editToolStripMenuItem.Text = "编辑";
            this.editToolStripMenuItem.DropDownItems.AddRange(new ToolStripItem[]
            {
                this.selectToolStripMenuItem,
                this.lineToolStripMenuItem,
                this.rectangleToolStripMenuItem,
                this.circleToolStripMenuItem,
                this.arcToolStripMenuItem,
                this.polylineToolStripMenuItem,
                this.starToolStripMenuItem,
                this.freehandToolStripMenuItem,
                this.inputCoordToolStripMenuItem,
                this.undoTooStripMenuItem,
                this.deleteToolStripMenuItem,
                this.clearToolStripMenuItem
            });
            this.selectToolStripMenuItem.Text = "选择工具";
            this.selectToolStripMenuItem.Tag = "Select";
            this.selectToolStripMenuItem.Click += new System.EventHandler(this.editToolItem_Click);
            this.lineToolStripMenuItem.Text = "直线工具";
            this.lineToolStripMenuItem.Tag = "Line";
            this.lineToolStripMenuItem.Click += new System.EventHandler(this.editToolItem_Click);
            this.rectangleToolStripMenuItem.Text = "矩形工具";
            this.rectangleToolStripMenuItem.Tag = "Rectangle";
            this.rectangleToolStripMenuItem.Click += new System.EventHandler(this.editToolItem_Click);
            this.circleToolStripMenuItem.Text = "圆工具";
            this.circleToolStripMenuItem.Tag = "Circle";
            this.circleToolStripMenuItem.Click += new System.EventHandler(this.editToolItem_Click);
            this.arcToolStripMenuItem.Text = "圆弧工具";
            this.arcToolStripMenuItem.Tag = "Arc";
            this.arcToolStripMenuItem.Click += new System.EventHandler(this.editToolItem_Click);
            this.polylineToolStripMenuItem.Text = "折线工具";
            this.polylineToolStripMenuItem.Tag = "Polyline";
            this.polylineToolStripMenuItem.Click += new System.EventHandler(this.editToolItem_Click);
            this.starToolStripMenuItem.Text = "星形工具";
            this.starToolStripMenuItem.Tag = "Star";
            this.starToolStripMenuItem.Click += new System.EventHandler(this.editToolItem_Click);
            this.freehandToolStripMenuItem.Text = "自由曲线工具";
            this.freehandToolStripMenuItem.Tag = "Freehand";
            this.freehandToolStripMenuItem.Click += new System.EventHandler(this.editToolItem_Click);
            this.inputCoordToolStripMenuItem.Text = "坐标输入…";
            this.inputCoordToolStripMenuItem.ShortcutKeys = Keys.Control | Keys.I;
            this.inputCoordToolStripMenuItem.Click += new System.EventHandler(this.inputCoordToolStripMenuItem_Click);
            this.undoTooStripMenuItem.Text = "撤销";
            this.undoTooStripMenuItem.ShortcutKeys = Keys.Control | Keys.Z;
            this.undoTooStripMenuItem.Click += new System.EventHandler(this.btnUndo_Click);
            this.deleteToolStripMenuItem.Text = "删除选中";
            this.deleteToolStripMenuItem.ShortcutKeys = Keys.Delete;
            this.deleteToolStripMenuItem.Click += new System.EventHandler(this.btnDelete_Click);
            this.clearToolStripMenuItem.Text = "清空全部";
            this.clearToolStripMenuItem.Click += new System.EventHandler(this.clearToolStripMenuItem_Click);

            // 视图
            this.viewToolStripMenuItem.Text = "视图";
            this.viewToolStripMenuItem.DropDownItems.AddRange(new ToolStripItem[]
            {
                this.zoomInToolStripMenuItem,
                this.zoomOutToolStripMenuItem,
                this.resetViewToolStripMenuItem,
                this.gridToolStripMenuItem,
                this.snapToolStripMenuItem,
                this.axisToolStripMenuItem,
                this.readoutToolStripMenuItem
            });
            this.zoomInToolStripMenuItem.Text = "放大";
            this.zoomInToolStripMenuItem.Click += new System.EventHandler(this.zoomInToolStripMenuItem_Click);
            this.zoomOutToolStripMenuItem.Text = "缩小";
            this.zoomOutToolStripMenuItem.Click += new System.EventHandler(this.zoomOutToolStripMenuItem_Click);
            this.resetViewToolStripMenuItem.Text = "复位视图";
            this.resetViewToolStripMenuItem.Click += new System.EventHandler(this.resetViewToolStripMenuItem_Click);
            this.gridToolStripMenuItem.Text = "显示网格";
            this.gridToolStripMenuItem.Checked = true;
            this.gridToolStripMenuItem.CheckOnClick = true;
            this.gridToolStripMenuItem.Click += new System.EventHandler(this.gridToolStripMenuItem_Click);
            this.snapToolStripMenuItem.Text = "捕捉网格";
            this.snapToolStripMenuItem.Checked = true;
            this.snapToolStripMenuItem.CheckOnClick = true;
            this.snapToolStripMenuItem.Click += new System.EventHandler(this.snapToolStripMenuItem_Click);
            this.axisToolStripMenuItem.Text = "显示坐标轴";
            this.axisToolStripMenuItem.Checked = true;
            this.axisToolStripMenuItem.CheckOnClick = true;
            this.axisToolStripMenuItem.Click += new System.EventHandler(this.axisToolStripMenuItem_Click);
            this.readoutToolStripMenuItem.Text = "光标坐标读数";
            this.readoutToolStripMenuItem.Checked = true;
            this.readoutToolStripMenuItem.CheckOnClick = true;
            this.readoutToolStripMenuItem.Click += new System.EventHandler(this.readoutToolStripMenuItem_Click);

            // 调试
            this.debugToolStripMenuItem.Text = "调试";
            this.debugToolStripMenuItem.DropDownItems.AddRange(new ToolStripItem[]
            {
                this.jogDebugToolStripMenuItem
            });
            this.jogDebugToolStripMenuItem.Text = "手动点动调试…";
            this.jogDebugToolStripMenuItem.Click += new System.EventHandler(this.jogDebugToolStripMenuItem_Click);

            // 路径
            this.pathToolStripMenuItem.Text = "路径";
            this.pathToolStripMenuItem.DropDownItems.AddRange(new ToolStripItem[]
            {
                this.pathPlanningToolStripMenuItem
            });
            this.pathPlanningToolStripMenuItem.Text = "路径规划与仿真…";
            this.pathPlanningToolStripMenuItem.ShortcutKeys = Keys.Control | Keys.Shift | Keys.P;
            this.pathPlanningToolStripMenuItem.Click += new System.EventHandler(this.pathPlanningToolStripMenuItem_Click);

            // 工具条
            this.toolStrip1.Dock = DockStyle.Left;
            this.toolStrip1.GripStyle = ToolStripGripStyle.Hidden;
            this.toolStrip1.Size = new Size(92, 600);
            this.toolStrip1.Items.AddRange(new ToolStripItem[]
            {
                this.btnSelect,
                this.btnLine,
                this.btnRectangle,
                this.btnCircle,
                this.btnArc,
                this.btnPolyline,
                this.btnStar,
                this.btnFreehand,
                this.btnInput,
                this.sepTool1,
                this.btnUndo,
                this.btnDelete,
                this.btnFit,
                this.sepTool2,
                this.btnConnect,
                this.btnDisconnect,
                this.btnOpen,
                this.btnSave,
                this.btnPathPlan
            });
            this.btnSelect.Text = "选择";
            this.btnSelect.Tag = "Select";
            this.btnSelect.CheckOnClick = true;
            this.btnSelect.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnSelect.Click += new System.EventHandler(this.btnTool_Click);
            this.btnLine.Text = "直线";
            this.btnLine.Tag = "Line";
            this.btnLine.CheckOnClick = true;
            this.btnLine.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnLine.Click += new System.EventHandler(this.btnTool_Click);
            this.btnRectangle.Text = "矩形";
            this.btnRectangle.Tag = "Rectangle";
            this.btnRectangle.CheckOnClick = true;
            this.btnRectangle.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnRectangle.Click += new System.EventHandler(this.btnTool_Click);
            this.btnCircle.Text = "圆";
            this.btnCircle.Tag = "Circle";
            this.btnCircle.CheckOnClick = true;
            this.btnCircle.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnCircle.Click += new System.EventHandler(this.btnTool_Click);
            this.btnArc.Text = "圆弧";
            this.btnArc.Tag = "Arc";
            this.btnArc.CheckOnClick = true;
            this.btnArc.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnArc.Click += new System.EventHandler(this.btnTool_Click);
            this.btnPolyline.Text = "折线";
            this.btnPolyline.Tag = "Polyline";
            this.btnPolyline.CheckOnClick = true;
            this.btnPolyline.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnPolyline.Click += new System.EventHandler(this.btnTool_Click);
            this.btnStar.Text = "星形";
            this.btnStar.Tag = "Star";
            this.btnStar.CheckOnClick = true;
            this.btnStar.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnStar.Click += new System.EventHandler(this.btnTool_Click);
            this.btnFreehand.Text = "自由曲线";
            this.btnFreehand.Tag = "Freehand";
            this.btnFreehand.CheckOnClick = true;
            this.btnFreehand.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnFreehand.Click += new System.EventHandler(this.btnTool_Click);
            this.btnInput.Text = "输入坐标";
            this.btnInput.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnInput.Click += new System.EventHandler(this.inputCoordToolStripMenuItem_Click);
            this.btnUndo.Text = "撤销";
            this.btnUndo.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnUndo.Click += new System.EventHandler(this.btnUndo_Click);
            this.btnDelete.Text = "删除";
            this.btnDelete.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnDelete.Click += new System.EventHandler(this.btnDelete_Click);
            this.btnFit.Text = "适应";
            this.btnFit.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnFit.Click += new System.EventHandler(this.btnFit_Click);
            this.btnConnect.Text = "连接";
            this.btnConnect.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnConnect.Click += new System.EventHandler(this.btnConnect_Click);
            this.btnDisconnect.Text = "断开";
            this.btnDisconnect.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnDisconnect.Enabled = false;
            this.btnDisconnect.Click += new System.EventHandler(this.btnDisconnect_Click);
            this.btnOpen.Text = "打开图形";
            this.btnOpen.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnOpen.Click += new System.EventHandler(this.btnOpen_Click);
            this.btnSave.Text = "保存";
            this.btnSave.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnSave.Click += new System.EventHandler(this.btnSave_Click);
            this.btnPathPlan.Text = "路径规划";
            this.btnPathPlan.DisplayStyle = ToolStripItemDisplayStyle.Text;
            this.btnPathPlan.Click += new System.EventHandler(this.pathPlanningToolStripMenuItem_Click);

            // 画布
            this.canvasPanel1.Dock = DockStyle.Fill;
            this.canvasPanel1.Location = new Point(92, 25);
            this.canvasPanel1.Size = new Size(868, 548);
            this.canvasPanel1.MouseMove += new MouseEventHandler(this.canvasPanel1_MouseMove);
            this.canvasPanel1.MouseClick += new MouseEventHandler(this.canvasPanel1_MouseClick);

            // 右侧面板（状态 + 运动控制）
            this.pnlRight.Dock = DockStyle.Right;
            this.pnlRight.Width = 220;
            this.pnlRight.Padding = new Padding(4, 4, 4, 4);
            this.pnlRight.Controls.Add(this.grpMotion);
            this.pnlRight.Controls.Add(this.grpInfo);

            // 状态面板
            this.grpInfo.Dock = DockStyle.Top;
            this.grpInfo.Text = "状态";
            this.grpInfo.Height = 347;
            this.grpInfo.Controls.Add(this.lblPosTitle);
            this.grpInfo.Controls.Add(this.lblPos);
            this.grpInfo.Controls.Add(this.lblHomeTitle);
            this.grpInfo.Controls.Add(this.lblHome);
            this.grpInfo.Controls.Add(this.lblHomeFaultTitle);
            this.grpInfo.Controls.Add(this.lblHomeFault);
            this.grpInfo.Controls.Add(this.lblCountTitle);
            this.grpInfo.Controls.Add(this.lblCount);
            this.grpInfo.Controls.Add(this.lblScaleTitle);
            this.grpInfo.Controls.Add(this.lblScale);

            this.lblPosTitle.Text = "当前坐标";
            this.lblPosTitle.AutoSize = true;
            this.lblPosTitle.Location = new Point(15, 28);
            this.lblPos.Text = "N/A";
            this.lblPos.AutoSize = true;
            this.lblPos.Location = new Point(15, 50);
            this.lblHomeTitle.Text = "回零状态";
            this.lblHomeTitle.AutoSize = true;
            this.lblHomeTitle.Location = new Point(15, 86);
            this.lblHome.Text = "N/A";
            this.lblHome.AutoSize = true;
            this.lblHome.Location = new Point(15, 108);
            this.lblHomeFaultTitle.Text = "回零故障";
            this.lblHomeFaultTitle.AutoSize = true;
            this.lblHomeFaultTitle.Location = new Point(15, 144);
            // The longest reason wraps to two lines. Anything longer is cut by AutoEllipsis and
            // keeps its full text in the tooltip.
            this.lblHomeFault.Text = "N/A";
            this.lblHomeFault.AutoSize = false;
            this.lblHomeFault.AutoEllipsis = true;
            this.lblHomeFault.Location = new Point(15, 166);
            this.lblHomeFault.Size = new Size(182, 36);
            this.lblCountTitle.Text = "图元数量";
            this.lblCountTitle.AutoSize = true;
            this.lblCountTitle.Location = new Point(15, 223);
            this.lblCount.Text = "0";
            this.lblCount.AutoSize = true;
            this.lblCount.Location = new Point(15, 245);
            this.lblScaleTitle.Text = "显示比例";
            this.lblScaleTitle.AutoSize = true;
            this.lblScaleTitle.Location = new Point(15, 281);
            this.lblScale.Text = "10.00 px/mm";
            this.lblScale.AutoSize = true;
            this.lblScale.Location = new Point(15, 303);

            // 运动控制面板
            this.grpMotion.Dock = DockStyle.Top;
            this.grpMotion.Text = "运动控制";
            this.grpMotion.Height = 186;
            this.grpMotion.Controls.Add(this.btnHome);
            this.grpMotion.Controls.Add(this.btnGoZero);
            this.grpMotion.Controls.Add(this.btnStop);
            this.grpMotion.Controls.Add(this.btnManualControl);

            this.btnHome.Text = "回零";
            this.btnHome.Location = new Point(15, 26);
            this.btnHome.Size = new Size(182, 30);
            this.btnHome.Enabled = false;
            this.btnHome.UseVisualStyleBackColor = true;
            this.btnHome.Click += new System.EventHandler(this.btnHome_Click);

            this.btnGoZero.Text = "回到零点";
            this.btnGoZero.Location = new Point(15, 64);
            this.btnGoZero.Size = new Size(182, 30);
            this.btnGoZero.Enabled = false;
            this.btnGoZero.UseVisualStyleBackColor = true;
            this.btnGoZero.Click += new System.EventHandler(this.btnGoZero_Click);

            this.btnStop.Text = "停止";
            this.btnStop.Location = new Point(15, 102);
            this.btnStop.Size = new Size(182, 30);
            this.btnStop.Enabled = false;
            this.btnStop.UseVisualStyleBackColor = true;
            this.btnStop.Click += new System.EventHandler(this.btnStop_Click);

            this.btnManualControl.Text = "手动控制";
            this.btnManualControl.Location = new Point(15, 140);
            this.btnManualControl.Size = new Size(182, 30);
            this.btnManualControl.UseVisualStyleBackColor = true;
            this.btnManualControl.Click += new System.EventHandler(this.btnManualControl_Click);

            // 状态栏
            this.statusStrip1.Items.AddRange(new ToolStripItem[]
            {
                this.tsslConnection,
                this.tsslCoord,
                this.tsslCount,
                this.tsslHint,
                this.tsslAlarm
            });
            this.tsslConnection.Text = "未连接";
            this.tsslConnection.AutoSize = false;
            this.tsslConnection.Width = 90;
            this.tsslCoord.Text = "X=0.00  Y=0.00";
            this.tsslCoord.AutoSize = false;
            this.tsslCoord.Width = 170;
            this.tsslCount.Text = "图元 0";
            this.tsslCount.AutoSize = false;
            this.tsslCount.Width = 90;
            this.tsslHint.Text = "就绪";
            this.tsslHint.Spring = true;
            this.tsslHint.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            this.tsslAlarm.Text = "无";
            this.tsslAlarm.AutoSize = false;
            this.tsslAlarm.Width = 220;

            // 状态栏不再占屏（信息已由画布右下提示牌与右侧状态面板承担），画布直到底部输入条
            this.statusStrip1.Visible = false;

            this.timer1.Interval = 100;
            this.timer1.Tick += new System.EventHandler(this.timer1_Tick);

            this.AutoScaleDimensions = new SizeF(7F, 15F);
            this.AutoScaleMode = AutoScaleMode.Font;
            this.ClientSize = new Size(1180, 600);
            this.Controls.Add(this.canvasPanel1);
            this.Controls.Add(this.inputPanel1);
            this.Controls.Add(this.pnlRight);
            this.Controls.Add(this.toolStrip1);
            this.Controls.Add(this.statusStrip1);
            this.Controls.Add(this.menuStrip1);
            this.KeyPreview = true;
            this.KeyDown += new KeyEventHandler(this.MainForm_KeyDown);
            this.MainMenuStrip = this.menuStrip1;
            this.Text = "上位机数控工艺软件";
        }
    }
}
