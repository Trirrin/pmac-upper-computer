# 上位机数控工艺软件（图形自由绘制 + CAD 双向适配版）

面向 PMAC Clipper 双轴平台的上位机工艺软件。在第二阶段"主窗体骨架"基础上补齐了三件事：**典型图形的鼠标自由绘制**、**与 CAD 图纸的双向适配**（DWG 二进制直读、DXF 解析、块引用/样条/椭圆还原，图元另存为 DXF 或 DWG 供 CAD 打开）、**工程保存 / 撤销 / 缩放平移 / PMAC 程序导出**等配套能力，并提供了可自动执行的验收入口。

技术栈：C# WinForms · .NET Framework 4.8 · 平台 **x86**（PcommServer 为 32 位 COM 组件）。

---

## 1. 能力清单

| 分类 | 能力 | 入口 |
| --- | --- | --- |
| 绘制 | 直线（按住拖）、矩形（对角拖，边平行坐标轴）、圆（圆心向外拖）、圆弧（三点定弧）、折线（逐点单击，右键/双击收尾） | 左侧工具栏 / 编辑菜单 |
| 预览 | 未完成的多步图形实时预览：折线画已确定段 + 橡皮筋，圆弧两点后按三点实时预览弧，矩形/直线/圆拖动中虚线预览并标注尺寸 | 自动 |
| 几何提示 | 端点/圆心吸附、落到既有边上、同一条 X/Y 坐标线（共线）、圆与圆内外切自动吸附 | 自动，画布右下角提示牌 |
| 编辑 | 点选（7 px 容差）、删除 Del、清空、撤销 Ctrl+Z（整表快照，最多 100 步） | 工具栏 / 编辑菜单 |
| 输入 | 底部常驻单行输入条（无外框、高度 = 一个标准输入框，非弹窗）：最左为图元下拉，中间一个文本框可用纯数字连写（如 `12.53.12.45` → 12, 53, 12, 45），右端"添加"与"分项/单行"切换按钮；输入时画布仍可继续操作，Ctrl+I 聚焦或收起 | 底部输入条 / 编辑菜单 / 工具栏"输入坐标" |
| 视图 | 坐标轴（X/Y 轴、箭头、原点 O 标记、随缩放自适应的 1/2/5×10ⁿ 刻度）、光标旁实时机床坐标读数、滚轮缩放（以光标为锚点）、中键平移、**WASD / 方向键平移、选择工具下左键拖动平移**、适应窗口、1:1 复位、网格显示与 1 mm 网格捕捉、Esc 取消当前绘制 | 视图菜单 / 键盘 / 鼠标 |
| 布局 | 无状态栏：底部只有一条 34 px 无外框输入条并紧贴窗口下沿，其余区域全部是画布；操作结果与输入错误改在画布右下提示牌停留 3 秒 | 自动 |
| 文件 | 打开 **DWG / DXF**（ACadSharp 统一解析，DWG 覆盖 R14~2018，含块引用、样条、椭圆、ByLayer 颜色与机械标注过滤）、`.ucg` 工程、保存 / 另存为、**导出 DXF / 导出 DWG 图纸**（AC1032 毫米制，主流 CAD 可直接打开）；有图元且被修改时标题带 `*`，关闭、新建、打开前才询问保存（空白画布不打扰） | 文件菜单 |
| 对接 | 导出 PMAC 运动程序（`&1` / `CLOSE` / `OPEN PROG` / `ABS` / `LINEAR` / `TA` / `TM`） | 文件 → 导出 PMAC |
| 通信 | Mock 通信（默认，状态每 100 ms 刷新）+ PcommServer 封装骨架（待接板启用） | 连接 / 断开 |
| 自检 | 37 项内置自检，覆盖解析、映射、绘制、预览、几何关系、端点/网格吸附、坐标输入、快捷键隔离、文档脏状态/撤销栈、CAD 块单位/基点/镜像变换、机械标注过滤、样条/椭圆、DXF 与 DWG 读写往返、导出全链路 | 帮助 → 自检 |

---

## 2. 编译

用 Visual Studio 2022 打开 `UpperComputer.sln`，确认平台为 **x86**，F5 运行。命令行编译（本机已实测通过）：

```
& "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe" `
  "C:\Users\jiu\Desktop\jiang\UpperComputer\UpperComputer.csproj" `
  /t:Rebuild /p:Configuration=Debug /p:Platform=x86
```

产物：`bin\x86\Debug\UpperComputer.exe`。

---

## 3. 命令行入口（自动化验收用）

| 命令 | 作用 | 退出码 |
| --- | --- | --- |
| `UpperComputer.exe --selftest <out.txt>` | 跑 37 项自检，结果写入 out.txt | 0 = 全部 PASS |
| `UpperComputer.exe --parse <dwg\|dxf> <out.txt>` | 逐条列出解析出的图元、格式版本、块定义/块引用数、未识别实体明细、统计、包围盒、路径长度 | 0 成功 / 2 失败 |
| `UpperComputer.exe --nc <dwg\|dxf> <out.pmc>` | 把图纸直接转成 PMAC 程序文本 | 0 / 2 |
| `UpperComputer.exe --dxf <dwg\|dxf\|ucg> <out.dxf>` | 另存为毫米制 DXF（CAD 可直接打开） | 0 / 2 |
| `UpperComputer.exe --dwg <dxf\|ucg> <out.dwg>` | 另存为 DWG（AutoCAD 2018 格式） | 0 / 2 |
| `UpperComputer.exe --open <dxf\|ucg>` | 启动界面并直接载入图形 | — |
| `UpperComputer.exe --shot <dwg\|dxf\|ucg> <out.png> [cx cy 比例]` | 启动界面、载图、把客户区截成 PNG 后自动退出；给了后三个参数就定位到指定机床坐标与缩放（px/mm），用来截局部细节 | 0 / 2 |

PowerShell 调用请用 `Start-Process -Wait -PassThru` 再取 `ExitCode`，直接 `& exe` 对 WinExe 会立即返回：

```
$p = Start-Process "bin\x86\Debug\UpperComputer.exe" -ArgumentList @('--selftest','selftest.txt') -Wait -PassThru
$p.ExitCode
```

---

## 4. 自动验收：自检 37 项

`--selftest` 或界面"帮助 → 自检"输出（本机实测 37/37 全部 PASS）：

| # | 自检项 | 断言内容 | 实测输出 |
| --- | --- | --- | --- |
| 1 | 通信连接 | `Connect()` 返回 true | 已建立连接 |
| 2 | 图形解析 | 解析自造样图返回图元数 ≥ 5 | 解析出 5 个图元 |
| 3 | 坐标映射往返 | 像素→机床→像素误差 < 1e-6 | 1.42E-014 |
| 4 | 状态读取 | `GetStatus()` 非空且字段可读 | X/Y 坐标与回零状态 |
| 5 | DXF 实体识别 | 自造 DXF（LINE、CIRCLE R20、90° ARC、闭合 LWPOLYLINE、带 bulge LWPOLYLINE）四类齐全 | 直线 1、圆 1、圆弧 2、折线 1；圆 R20.00，90° 弧存在 |
| 6 | Mechanical drawing layers | 机械图过滤细实线标注、中心线与表面粗糙度符号，保留粗实线与独立细实线轮廓 | Retained shapes: 5 |
| 7 | 工程文件往返 | `.ucg` 写入 N 个、读回 N 个 | 写入 5、读回 5 |
| 8 | PMAC 程序导出 | 生成程序非空、含 `LINEAR` 与 `X` | 255 行，路径长 978.95 mm |
| 9 | 交互绘制 | 模拟鼠标：拖直线、拖圆、三点折线 + 右键收尾 | 直线 1、圆 1、折线 1，共 3 个图元 |
| 10 | 三点定弧 | 三点定弧的半径与包含角正确 | R=5.00，包含角 180.0° |
| 11 | 适应窗口居中 | 包围盒中心落在画布中心（容差 2 px）且不越界 | dx=0.00 dy=0.00 px |
| 12 | 矩形绘制 | 两个对角点拖出，宽高等于两点差 | 20.00 × 15.00 mm |
| 13 | 圆相切吸附 | 圆心距 30、已有 R15，拖到 R14.80 应吸附成 R15.00 | R15.00，外切 |
| 14 | 共线提示 | 光标落在既有边延长线上，吸附到同 X / 同 Y | Y=50.00、X=100.00 |
| 15 | Endpoint snap with grid enabled | 开启 1 mm 网格捕捉时仍优先吸附到非整数端点与角点，橙色吸附框居中 | nonInt=True, markerCenter=True |
| 16 | Fresh-click snap and polyline close | 未移动鼠标直接点击可吸附端点；折线闭合吸附到首点且收尾清空提示 | freshClick=True, polyClose=True |
| 17 | 绘制预览渲染 | 折线/圆弧/矩形在未完成状态下画出蓝色预览（统计像素） | 折线 146、圆弧 153、矩形 194 px |
| 18 | 坐标输入图元 | 五种图元按数值构造后入图，Id 前缀与尺寸正确 | L1/R2/C3/A4/P5，矩形 60.0×30.0 |
| 19 | 坐标输入条 | 输入条五类构造全部通过，非法值被拒绝 | 5/5；负半径提示"半径必须大于 0" |
| 20 | 纯数字输入 | 点号连写 `12.53.12.45`、空格/逗号分隔、折线 6 值、数量不符拒绝 | 四项全通过 |
| 21 | 坐标轴与光标读数 | X 轴沿 y=0 整行可测出灰线，鼠标移入后光标旁出现深色读数文字 | 轴线 391 px、读数深色像素 53 px |
| 22 | 轴刻度自适应 | 比例越大步长越小，且步长×比例落在 20~120 px | 0.5→200mm、2→50mm、10→10mm、50→2mm |
| 23 | 视图平移 | 两次 PanBy 只改原点、比例不变，机床点像素随之整体偏移 | 原点 (196,202)、比例 4 保持 |
| 24 | CAD 块引用展开 | 同一块被 INSERT 两次（平移、旋转 90° 并放大 2 倍）；图层色由 LAYER 表继承 | 5 图元 / 块 1 个，R16.00@(180.0,90.0)，ByLayer 色已取层色 |
| 25 | 样条与椭圆采样 | 3 阶 4 点 SPLINE 端点贴合首末控制点，ELLIPSE 半轴 50/25 包围盒正确 | 样条 65 点、端点贴合；椭圆 50.0×25.0 |
| 26 | DXF 导出往返 | 5 个图元写成 DXF 再读回，图元数与包围盒误差 | 5→5 图元，误差 0.000 mm |
| 27 | DWG 读写往返 | 5 个图元写成 DWG（头 AC1032）再读回，图元数与包围盒误差 | 5→5 图元，8 KB，误差 0.000 mm |
| 28 | 块定义导出还原（DXF） | 带 2 处块引用的图元写成 DXF，含 BLOCKS 段与 2 个 INSERT，再读回不变 | BLOCKS 段有、INSERT 2 处、读回 5 图元 / 块 1 个，R16.00 |
| 29 | 块还原与角度往返（DWG） | 块实例（平移 100,50、放大 2 倍、旋转 90°）写成 DWG 再读回，块与圆弧角度还原 | 块 1 个 / INSERT 1 处；直线 (100,50)→(100,70)，圆弧 R10 90°→180° |
| 30 | Document load clears undo and view ops stay clean | 打开/新建清空撤销栈；适应/缩放/点击画布不置脏；菜单含"打开 CAD 图纸…" | 全部 True |
| 31 | Input box Delete and Ctrl+Z stay in textbox | 坐标输入框聚焦时 Delete / Ctrl+Z 不误删或撤销画布图元；切回画布后生效 | 全部 True |
| 32 | Block insert unit scaling and base point | 英寸制块引用的插入点/阵列间距按单位换算，且扣除块基点偏移 | L0=(254.0,508.0)→(279.4,508.0) |
| 33 | Block transform mirrored arc and rotated ellipse | Y 镜像/双负缩放/X 镜像圆弧角度正确；非均匀缩放圆旋转 90° 朝向正确 | yMir=270..360, xyNeg=180..270, ell=(10.0,20.0) |
| 34 | Enclosing circle tangent label | 新圆包住旧圆相切时正确提示"内切" | R=15.00，内切 |
| 35 | Arc input sweep normalization and narrow split layout | 圆弧终角超 360° 规约到 `(0, 360]`；窄窗口分项模式不遮挡添加按钮 | sw720=360.0, sw450=90.0, maxBoxRight=544 |
| 36 | Arc exact bounds, selection handles, and YFlip=false rectangle | 浅圆弧取精确极值包围盒；选中圆弧画夹点；`YFlip=false` 下矩形正常绘制 | bounds=(-8.72..8.72,99.62..100.00), handlesBlue=72 |
| 37 | Block count excludes anonymous blocks | 块定义计数过滤 `*D*` / `*U*` 等匿名块 | BlockCount=1 |

第 9、10、12、15~17、36 项用 `TestCanvas`（继承 `CanvasPanel`），第 30~31 项用 `TestMainForm`（继承 `MainForm`）在无人工点按环境下驱动。

---

## 5. 手动验收清单（照着点，10 分钟）

| 步骤 | 操作 | 预期结果 |
| --- | --- | --- |
| 1 | 双击 exe 启动 | 界面原始比例 10 px/mm，网格 1 mm，状态栏"未连接" |
| 2 | 左侧点"直线"，在画布上按住左键拖 | 拖拽时虚线预览，松开后生成实线，图元数 +1 |
| 3 | 点"圆"，从圆心向外拖 | 预览圆随半径变化，松开生成圆 |
| 4 | 点"圆弧"，依次点起点、终点、弧上一点 | 第 1 点后有弦预览；第 2 点后直接按三点实时预览弧与半径；第 3 点落下生成圆弧 |
| 5 | 点"矩形"，从一角拖到对角 | 拖动中虚线矩形 + 宽×高尺寸，松开生成矩形 |
| 6 | 点"折线"，依次点 4 个点，右键结束 | 已确定段以实线显示、末点到光标画橡皮筋并标段长，右键后退出当前绘制 |
| 7 | 把光标移到某个图元的端点附近 | 出现橙色方框吸附标记，画布右下角提示"吸附到…的端点/圆心" |
| 8 | 把光标移到某条边的延长线上 | 提示"与直线 L1 在同一水平线上（Y=…）"，并把 Y 吸附过去 |
| 9 | 用圆心 + 半径画一个与已有圆刚好的相切圆 | 接近相切时提示"与圆 C1 相切（外切，R=…）"，松开得到严格相切 |
| 10 | 点"选择"，点中某图元 | 图元加粗变亮，出现白色方块夹点，状态栏"已选中 …" |
| 11 | 按 Delete | 图元消失，图元数 -1；点"撤销"可恢复 |
| 12 | 滚轮上下、按住中键拖动 | 以光标为中心缩放，画面平移，显示比例实时变化 |
| 13 | 点"适应" | 图形铺满画布且居中 |
| 14 | 文件 → 打开，选 `Samples\sample.dxf` | 9 个图元：蓝色闭合边框、2 个红圆、顶部绿色下凹圆弧、灰色对角线、青色腰形槽 |
| 15 | 文件 → 打开，选 `Samples\blocks.dxf` | 7 个图元：同一个"矩形+圆"块被引用两次——左边正常大小，右边旋转 90° 并放大 2 倍；红色 SPLINE 曲线从原点起伏到 (100,30)；下方半轴 50×25 的椭圆；红色水平线（图层 RED 的颜色被继承） |
| 16 | 文件 → 导出 DXF 图纸，存 `out.dxf`，再用"打开图形"载入它 | 图元数与包围盒和导出前一致（矩形按闭合 LWPOLYLINE 写盘，读回为闭合折线，形状不变） |
| 17 | 文件 → 打开，选 `Samples\sample.dwg` | 格式为 DWG AC1032，保留几何图元 164 个（已过滤文字/标注等非加工实体），适应窗口后能看到全貌 |
| 18 | 文件 → 导出 DWG 图纸，存 `out.dwg`，再"打开图形"载入 | 图元数、颜色、形状与导出前完全一致（红圆、绿弧、灰线、青折线都还在） |
| 19 | 文件 → 保存，存为 `test.ucg`；再"打开工程" | 图元与颜色完全一致（矩形也会一起存取） |
| 20 | 文件 → 导出 PMAC，存 `test.pmc` | 文本以 `&1` 开头，含 `OPEN PROG`、`X.. Y..`、`TM..` 行 |
| 21 | 按 Ctrl+I 聚焦底部输入条，下拉选"圆"，输入框写 `80 60 15` 回车（或点"添加"） | 图元数 +1，新圆出现在 (80,60) R15 并自动选中；输入条只占一行高，不遮挡画布，输入时仍可在画布上操作 |
| 22 | 点输入条右端"分项" | 切换成 X1/Y1/X2/Y2 分项框，按钮文字变"单行"；再点回到单行模式 |
| 23 | 把鼠标移进画布 | 光标右下方出现 `X=… Y=…` 读数框（靠近右/下边界自动翻向另一侧）；`视图 → 显示坐标轴 / 光标坐标读数` 可各自关闭 |
| 24 | 先点一下画布，再按 D 或 →、A 或 ←、W 或 ↑、S 或 ↓ | 视图整体平移（每次 48 px），图形与刻度同步移动；输入条里打字不受影响 |
| 25 | 选"选择"工具，在空白处按住左键拖动 | 画布跟着手走（出现四向光标）；原地松开则是点选，拖动不会误选中图元 |
| 26 | 滚轮放大若干档再看坐标轴 | 刻度间距像素基本不变、刻度值变细（如 50mm → 20mm → 10mm），右侧"显示比例"同步刷新 |
| 27 | 观察窗口底部 | 只有一条 34 px 输入条紧贴下沿、无外框、下方无状态栏，四周其余区域都是画布；做一次坐标输入后结果提示出现在画布右下角并约 3 秒后消失 |
| 28 | 随便画一条线后按 Alt+F4 | 标题先出现 `*`，关闭时弹"图形已修改，是否保存后再退出？"（是 / 否 / 取消）；若画布是空的则直接退出、不问 |

第 14 步的 DXF 已作为样本放在 `Samples\sample.dxf`，含 LINE / CIRCLE / ARC / LWPOLYLINE（带 bulge）四类实体，是解析器的验收基准。`Samples\demo.ucg` 是含矩形、圆、圆弧、折线、直线的工程示例，用来演示矩形渲染与几何提示。用 `--parse` 可看到逐条清单：

```
统计：直线 1、圆 2、圆弧 3、折线 3、矩形 0
包围盒：X 0.00~160.00　Y 0.00~100.00
路径长度：1613.06 mm
```

---

## 6. 目录结构

```
UpperComputer/
├─ Program.cs                 入口：GUI / --selftest / --parse / --nc / --dxf / --dwg / --open / --shot
├─ Models/
│  ├─ GeoPoint / GeoShape / LineShape / CircleShape / RectangleShape / ArcShape / PolylineShape
│  ├─ BlockRef                块实例参数（块名、插入点、比例、旋转、图元数）
│  ├─ MapConfig               映射参数（原点、比例、Y 翻转）
│  └─ MachineStatus           下位机状态（X/Y/回零/报警）
├─ Services/
│  ├─ IPmacService / MockPmacService / PmacPcommService   通信三层
│  ├─ ICadParser / MockCadParser                         解析接口与 Mock
│  ├─ CadFileParser           按扩展名分派 dwg / dxf / ucg 的统一入口
│  ├─ DxfParser               DXF 解析（经 ACadSharp 读取并复用 DwgParser 映射）
│  ├─ DwgParser               DWG 解析与统一实体映射（ACadSharp，R14~2018，含机械标注过滤）
│  ├─ DxfWriter               图元 → 毫米制 ASCII DXF（AC1032，经 ACadSharp，含块还原）
│  ├─ DwgWriterEx             图元 → DWG（AC1032 二进制，经 ACadSharp，含块还原）
│  ├─ ShapeTransform          块内实体的正 / 逆变换（DXF、DWG、导出共用）
│  ├─ BlockBuilder            导出前按块实例分组、筛可还原实例
│  ├─ IMapper / CoordinateMapper                         像素 ↔ 机床坐标
│  ├─ GeometryAdvisor         端点吸附、边上吸附、共线判断、圆相切判定
│  ├─ ShapeFile               .ucg 工程读写（DataContractJson）
│  └─ NcProgramWriter         图元 → PMAC 运动程序
├─ Ui/
│  ├─ CanvasPanel.cs          双缓冲画布：绘制、预览、拾取、缩放平移、撤销栈
│  ├─ CoordinateInputPanel.cs 底部常驻单行输入条（纯数字连写 + 分项两种 UI，非模态）
│  ├─ MainForm.cs             业务逻辑、事件绑定、脏标记与关闭询问
│  └─ MainForm.Designer.cs    控件布局（手写，无 resx 依赖）
├─ Tests/SelfTest.cs          37 项自检 + TestCanvas / TestMainForm 自动化验证
├─ Samples/sample.dxf         验收用样图（四类基础 DXF 实体）
├─ Samples/blocks.dxf         块引用 + 样条 + 椭圆的验收样图
├─ Samples/sample.dwg         真实 DWG 验收样图（AutoCAD 2018，164 几何图元 / 7 个具名块 / 12 处引用）
├─ Samples/demo.ucg           含矩形的工程示例
└─ lib/
   ├─ Interop.PCOMMSERVERLib.dll / Interop.PMACServerLib.dll   PcommServer 互操作
   └─ dwg/  ACadSharp.dll 及 System.Memory / Buffers / Numerics.Vectors / Runtime.CompilerServices.Unsafe
```

---

## 7. 几个关键设计（答辩可讲）

1. **坐标只在一个地方翻转**。`CoordinateMapper` 负责像素 ↔ 机床坐标，`MapConfig.YFlip` 一改全改；绘图、拾取、缩放全部通过它，避免"屏幕 Y 向下、机床 Y 向上"造成的散落 bug。
2. **圆弧一律采样成折线绘制**。GDI+ 的 `DrawArc` 角度系与 Y 翻转叠加极易画反，这里把弧按 3°/段采样成折线，视觉上看不出差别，但方向永远正确。`ArcShape` 的起止角统一定义为机床坐标下的逆时针角度。
3. **凸度（bulge）分解**。LWPOLYLINE 的组码 42 满足 `bulge = tan(θ/4)`，据此反解圆弧的圆心、半径和包含角，再把整条多段线按"直线段 / 圆弧段"交替切成若干图元。`Samples\sample.dxf` 里的腰形槽就是两个 180° 弧 + 两段直线的组合。
4. **撤销用整表快照**。图元数量在千级以内，快照比逐条逆操作可靠得多，代价可接受；上限 100 步。
5. **工程文件用 DTO 而非多态序列化**。`.ucg` 用 `DataContractJsonSerializer` + `ShapeDto`（`Type/Layer/Argb/Data[]`），规避抽象基类的多态序列化问题，`Data` 数组按类型约定语义：直线 `x1,y1,x2,y2`；圆 `cx,cy,r`；圆弧 `cx,cy,r,a1,a2`；矩形 `x1,y1,x2,y2`（对角点）；折线 `x1,y1,x2,y2,...`
6. **几何关系是"顾问"不是"钳制"**。`GeometryAdvisor` 只返回建议点与一句话说明，画布决定是否采纳：吸附优先级为端点/圆心 > 落在边上 > 同一条坐标线，相切单独走 `TryTangent`，在松手前把半径改到严格相切值。提示固定显示在画布右下角的黄色提示牌上，不跟着鼠标乱跑，也不遮挡图形。
7. **预览与图元同源**。未完成的图形不进 `Shapes`，而在 `DrawPreview` 中用同一套 `CoordinateMapper` 画虚线，圆弧预览复用 `BuildArcPreview`（与落笔成形的三点算法完全一致），所以"预览什么样、落下来就是什么样"。
8. **跨线程只走 Invoke**。通信线程/定时器不直接碰控件，统一 `BeginInvoke` 回 UI 线程，避免"控件在创建线程之外被访问"。
9. **数值与鼠标共用一条入图路径**。坐标输入生成的是同一种 `GeoShape`，统一走 `CanvasPanel.AddShapeCommand`：压撤销栈、补 Id、选中、必要时 `EnsureVisible`，所以两种输入方式在后续存取、导出、编辑上完全等价。输入条做成 `Dock.Bottom` 的常驻单行面板而不是模态对话框，参数校验失败只写状态栏，不打断正在进行的绘制。
10. **纯数字输入的解析是两遍制**。第一遍按空格/制表/逗号/分号/全角顿号/斜杠/竖线切分，数量与图元参数匹配就直接成立（`12.5 34.2, 50 0`）；不匹配则第二遍把点号也当分隔符再切一次，于是 `12.53.12.45` 得到 12、53、12、45 四个值——用"数量对不对"而不是"猜小数"来消除歧义，数量仍不符才报中文原因（如折线要求偶数且 ≥ 4）。
11. **坐标轴与读数是"同一套映射"的产物**。轴线直接取 `Mapper.MachineToPixel(0,0)` 得原点像素，再横竖各画一条到视口边界，所以缩放、平移后轴永远落在机床坐标 0 上，不需要额外维护"轴的位置"；光标读数用 `PixelToMachine` 反算并用 `F2` 格式化，与状态栏、坐标输入共用同一份 `MapConfig`，三处数字不会打架。读数框贴光标右下、越界自动翻转，只在鼠标进入画布时绘制（`_mouseInside`），离开即消失。
12. **刻度步长按"目标像素间距"反算**。`TickStepFor(scale, 58)` 先求 `raw = 58 / scale` 毫米，再向上取到 1/2/5×10ⁿ 序列，于是缩放时相邻刻度的屏幕间距稳定在 40~110 px 附近，而刻度数值随比例自动变粗变细（50mm → 20mm → 10mm）。刻度标签格式由步长决定：`step ≥ 1` 不带小数，亚毫米时按 `-log10(step)` 取位数，避免出现 `0.30000000000000004` 这种浮点脏值。
13. **平移只有一条出口**。滚轮缩放走 `ZoomAt`、中键拖动、左键拖动、WASD/方向键全部落到"改 `OriginX/OriginY`"这一个动作上（键鼠分别走 `PanBy` 与 `_panning` 分支），因此不存在"某种平移方式忘了同步某个状态"的问题；`Scale` 只在缩放路径里改，所以平移永远不改变比例。左键拖动还带 4 px 阈值：小于阈值算点选、超过才转平移，两者不会互相干扰。
10. **脏标记只认"有图元的变更"**。`SetShapes`/载入期间用 `_loading` 抑制置脏，避免"打开文件就算修改"；`HasUnsavedChanges` 再叠加"图元数 > 0"，所以刚启动的空画布、或画完又清空的画布都不会弹保存询问。
14. **块引用先"就地展开"再入图**。`INSERT` 不引入新的图元类型：解析器把块内实体按"先缩放、再旋转、最后平移"变换成普通图元并入结果，所以后续的拾取、导出、撤销对块引用一视同仁。均匀缩放的圆和圆弧保持原类型（只改圆心与半径、角度加旋转量），非均匀缩放时退化为椭圆折线；矩形旋转后不再是轴对齐矩形，也改写成闭合折线。嵌套深度限制 4 层，防自引用死循环。
15. **样条只借"采样"这一条路**。`SPLINE` 用 de Boor 递推求值（有权重时走齐次坐标 `(wx, wy, w)`，最后除权重），在参数域上取 32~400 个点直接变成折线；`ELLIPSE` 同理按参数角采样。这样整个程序内部只有 5 种图元，画布、路径长度、PMAC 导出都不需要知道"什么是 NURBS"。
16. **导出即"可回灌"**。`DxfWriter` 与 `DwgWriterEx` 共用 `DwgWriterEx.BuildDocument` 经 ACadSharp 写出 AC1032（`$INSUNITS=4` 毫米），仅输出 `LINE / CIRCLE / ARC / LWPOLYLINE` 与可还原的 `BLOCK + INSERT`，矩形按闭合多段线写盘，所以导出的图纸既能被 AutoCAD 打开继续编辑，也能被本程序原样读回（自检第 26~29 项包围盒误差 0.000 mm）。
17. **第三方库挡在解析器内部**。DXF 与 DWG 均由 ACadSharp 读取并复用 `DwgParser.ParseDocument`，但 `ACadSharp` 的类型一个都不外泄：对外只产出统一的 `GeoShape`，块变换抽到 `ShapeTransform`。这样"同一张图存成 DXF 还是 DWG"对画布、拾取、导出、撤销都没有差别，也不会把第三方类型扩散到业务代码里。
18. **适应窗口的下限按真实图纸定**。`FitToView` 原来把比例钳在 `0.05 px/mm`（防缩没），结果打开横跨 10 万毫米的工厂图纸时只能看到中间一小块；下限改成 `0.001 px/mm` 后整张图能完整落进视口，刻度算法会自动退到 20000 mm 一档。
19. **块引用"进来摊平、出去复原"**。解析时块实例的 `Tx/Ty/Sx/Sy/Rot` 记在共享的 `BlockRef` 上（同一实例的图元指向同一个对象，等于天然分组），画布只认摊平后的普通图元；导出时 `BlockBuilder` 按 `BlockRef` 分组、核对图元数，再用逆变换把图元送回块坐标系，写成 BLOCK + INSERT。判据不满足（非均匀缩放、负缩放镜像、用户删过块内图元）就老实散写——结构可以不保留，几何不能错。
20. **角度单位只有一处换算**。ACadSharp 内部是弧度，画布是度，`DwgParser`/`DwgWriterEx` 各在读写边界换算一次，`ShapeTransform` 内部一律度。曾经漏掉这层换算，表现是"弧全变成几度的钩子、旋转块整体错位"，看着像图形丢失；自检第 26 项用"块内一段 0°→90° 弧 + 90° 旋转"专门守这条线。

---

## 8. CAD 适配范围

### 8.1 DWG / DXF 统一解析（ACadSharp 3.8.67）

使用 **ACadSharp 3.8.67**（MIT 许可、纯托管、无 AutoCAD 依赖）统一读取二进制 DWG 与 ASCII DXF，`lib\dwg\` 下随程序带 5 个 DLL，拷到没有 CAD 的机器也能打开图纸。

| 项目 | 支持情况 |
| --- | --- |
| 版本 | 读：DWG AC1014(R14)~AC1032(2018) 及常见 ASCII DXF；写：AC1032(2018) DWG / DXF |
| 几何 | `LINE` `CIRCLE` `ARC` `LWPOLYLINE`(含凸度) `POLYLINE`(2D/3D/网格) `SPLINE`(de Boor 采样) `ELLIPSE`(参数采样) `POINT` `HATCH`(边界) `MLINE` `SOLID` `3DFACE` `RAY` `XLINE` `SHAPE` `IMAGE`/`WIPEOUT`(外框) |
| 块 | `INSERT` 平移/旋转/比例（含镜像与非均匀缩放）/行列阵列/块基点/单位换算/嵌套 4 层；**导出时可还原成 BLOCK + INSERT** |
| 注释过滤 | 自动跳过 `DIMENSION` `LEADER` `MULTILEADER` `TEXT` `MTEXT` `ATTDEF` `TOLERANCE` 以及图框/标题栏/中心线层；机械工程图存在“粗实线轮廓 + 细实线标注”时一并过滤细实线标注与粗糙度符号，只留可加工轮廓 |
| 颜色 | 实体真彩色 → 直接用；ByLayer/ByBlock → 继承图层色；其余按 ACI 1~9 映射 |
| 单位 | `$INSUNITS`：1=英寸 25.4、2=英尺 304.8、4=毫米 1、5=厘米 10、6=米 1000，缺省毫米；解析时一次性换算（含块插入点、块基点与阵列间距） |
| 诊断 | `--parse` 会打印"格式版本、具名块定义数、块引用数、未识别/过滤实体明细"，一眼看出图纸导入情况 |
| 加密/损坏 | 抛中文提示，建议另存 DXF |

**角度单位**：ACadSharp 内部一律用**弧度**（`Arc.StartAngle`、`Insert.Rotation`、`Hatch` 椭圆参数都是），而本程序画布用度。两个方向各换算一次，写盘/读盘往返后角度误差为 0（自检第 29 项专门守这条线）。

实测：`Samples\sample.dwg`（AutoCAD 2018，1.03 MB，英寸制）解析出 **164 个加工几何图元、7 个具名块定义、12 处块引用**（过滤掉 102 个标注/文字/三维实体等非加工项），往返导出 DXF/DWG 图元数与包围盒误差均为 0。

### 8.2 写出（图元 → 图纸）

- `文件 → 导出 DXF 图纸` / `--dxf`：AC1032 UTF-8 ASCII DXF，`$INSUNITS=4` 毫米 + 图层表 + BLOCKS 段 + `$EXTMIN/$EXTMAX`。
- `文件 → 导出 DWG 图纸` / `--dwg`：AC1032 二进制 DWG，实体同样只有 `LINE / CIRCLE / ARC / LWPOLYLINE`，颜色按最接近的 ACI 写回，矩形写闭合多段线。

**块结构会保留**：解析时每个块实例的插入点、比例、旋转记在 `BlockRef` 上（同一实例的图元共享一个对象）。导出前按实例分组，数量对得上就用 `ShapeTransform.Reverse` 把图元逆变换回块坐标系，写成 BLOCK 定义 + INSERT，所以在 AutoCAD 里打开仍能用块编辑器统一改。不满足条件的实例（非均匀缩放、负数镜像、图元被删改）自动退回散实体，宁可不保留结构，也不让任何一段几何错位。

两条出口都能被本程序原样读回（自检第 26~29 项，包围盒误差均为 0.000 mm），AutoCAD、中望 CAD、CAXA、DraftSight 均可直接打开。

### 8.3 明确不支持

`3DSOLID` / `MESH` / `REGION`（三维实体，ACadSharp 不提供线框）、`PDFUNDERLAY`（外部底图）以及文字/尺寸标注会跳过并计数，不中断解析、不改写原文件。这类内容对机床加工路径没有意义，真要加工其中的轮廓，先在 CAD 里炸开或转成多段线再导入。

---

## 9. 导出的 PMAC 程序长什么样

```
&1
CLOSE
OPEN PROG 10
CLEAR
ABS
LINEAR
TA 50
TM 200
X10.000 Y0.000
X10.000 Y20.000
...
CLOSE
```

圆弧和整圆按弦高容差（默认 0.02 mm）离散成短直线，段数 `n = ceil(包含角 / (2·acos(1 − 容差/R)))`，限制在 6~720 段；每段 `TM` 由段长 ÷ 进给速度换算。这样下位机侧不需要圆弧插补指令也能跑出圆弧。

---

## 10. 接板改造点（第三阶段）

1. `MainForm` 支持在 `MockPmacService` 与 `PmacPcommService` 间切换，并将轮询与下发迁移到独立通信线程。
2. `PmacPcommService.Connect()` 内依次 `SelectDevice(0, out …)` → `Open(…)`；`SendCommand` 走 `Pmac.GetResponse`。
3. 点动/回零/停止指令经 `IPmacService.SendCommand` 下发（本机仅 #1/#2 两轴，紧急下电走 `#1K #2K` / `^K`，勿用 `J/` 当下电，因 `J/` 会使开环电机重新闭环）。
4. 状态刷新需改为读 `#1P`/`#2P`（counts，1000 cts = 1 mm）或 `M162`/`M262 ÷ 3072`，配合 `M139`/`M239`（驱动器使能）、`M145`/`M245`（回零完成）与 `#n?` 限位/报错状态（当前 `PmacPcommService.cs` 内的 `M211`/`M212` 为占位，接板前须替换）。
