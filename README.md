# 上位机数控工艺软件（图形自由绘制 + CAD 双向适配版）

面向 PMAC Clipper 双轴平台的上位机工艺软件。在第二阶段"主窗体骨架"基础上补齐了三件事：**典型图形的鼠标自由绘制**、**与 CAD 图纸的双向适配**（DWG 二进制直读、DXF 解析、块引用/样条/椭圆还原，图元另存为 DXF 或 DWG 供 CAD 打开）、**工程保存 / 撤销 / 缩放平移**等配套能力，并提供了可自动执行的验收入口。

技术栈：C# WinForms · .NET Framework 4.8 · 平台 **x86**（PcommServer 为 32 位 COM 组件）。

---

## 1. 能力清单

| 分类 | 能力 | 入口 |
| --- | --- | --- |
| 绘制 | 直线（按住拖）、矩形（对角拖，边平行坐标轴）、圆（圆心向外拖）、圆弧（三点定弧）、折线（逐点单击，右键/双击收尾）、星形（中心向外拖五角星）、自由曲线（按住左键连续手绘，松开自动抽稀成折线） | 左侧工具栏 / 编辑菜单 |
| 预览 | 未完成的多步图形实时预览：折线画已确定段 + 橡皮筋，圆弧两点后按三点实时预览弧，矩形/直线/圆/星形拖动中虚线预览并标注尺寸，自由曲线拖动中实线预览并标注长度 | 自动 |
| 几何提示 | 端点/圆心吸附、落到既有边上、同一条 X/Y 坐标线（共线）、圆与圆内外切自动吸附 | 自动，画布右下角提示牌 |
| 编辑 | 点选（7 px 容差）、删除 Del、清空、撤销 Ctrl+Z（整表快照，最多 100 步） | 工具栏 / 编辑菜单 |
| 输入 | 底部常驻单行输入条（无外框、高度 = 一个标准输入框，非弹窗）：支持直线、矩形、圆、圆弧、折线、星形；最左为图元下拉，中间一个文本框可用纯数字连写（如 `12.53.12.45` → 12, 53, 12, 45），右端"添加"与"分项/单行"切换按钮；输入时画布仍可继续操作，Ctrl+I 聚焦或收起 | 底部输入条 / 编辑菜单 / 工具栏"输入坐标" |
| 视图 | 坐标轴（X/Y 轴、箭头、原点 O 标记、随缩放自适应的 1/2/5×10ⁿ 刻度）、光标旁实时机床坐标读数、滚轮缩放（以光标为锚点）、中键平移、**WASD / 方向键平移、选择工具下左键拖动平移**、适应窗口、1:1 复位、网格显示与 1 mm 网格捕捉、Esc 取消当前绘制 | 视图菜单 / 键盘 / 鼠标 |
| 布局 | 无状态栏：底部只有一条 34 px 无外框输入条并紧贴窗口下沿，其余区域全部是画布；操作结果与输入错误改在画布右下提示牌停留 3 秒 | 自动 |
| 文件 | 打开 **DWG / DXF**（ACadSharp 统一解析，DWG 覆盖 R14~2018，含块引用、样条、椭圆、ByLayer 颜色与机械标注过滤）、`.ucg` 工程、保存 / 另存为、**导出 DXF / 导出 DWG 图纸**（AC1032 毫米制，主流 CAD 可直接打开）；有图元且被修改时标题带 `*`，关闭、新建、打开前才询问保存（空白画布不打扰） | 文件菜单 |
| 通信 | `PmacPcommService`（PcommServer COM 封装，未接板或未读到数据时状态面板显示 `N/A`） | 连接 / 断开 |

---

## 2. 编译

用 Visual Studio 打开 `UpperComputer.sln`，确认平台为 **x86**，将 `UpperComputer` 设为启动项目后按 F5 运行。exe 的清单（`src\UpperComputer\app.manifest`）声明了 `requireAdministrator`，启动时会弹出 UAC 申请管理员权限：PcommServer COM 组件只在提权进程里能创建，非提权时报 `0x80080005`。调试提权运行的程序要求 Visual Studio 本身以管理员身份运行。

命令行编译整个解决方案（含独立测试工程，需先还原 NuGet 测试包）：

```powershell
& "<VS>\MSBuild\Current\Bin\MSBuild.exe" UpperComputer.sln `
  /restore /t:Rebuild /p:Configuration=Debug /p:Platform=x86
```

仅编译生产程序（不引入任何测试代码与测试包）：

```powershell
& "<VS>\MSBuild\Current\Bin\MSBuild.exe" src\UpperComputer\UpperComputer.csproj `
  /t:Rebuild /p:Configuration=Release /p:Platform=x86
```

生产产物：`src\UpperComputer\bin\x86\Debug\UpperComputer.exe`（或 `Release\UpperComputer.exe`）。

---

## 3. 命令行入口（自动化验收用）

| 命令 | 作用 | 退出码 |
| --- | --- | --- |
| `UpperComputer.exe --parse <dwg\|dxf> <out.txt>` | 逐条列出解析出的图元、格式版本、块定义/块引用数、未识别实体明细、统计、包围盒 | 0 成功 / 2 失败 |
| `UpperComputer.exe --dxf <dwg\|dxf\|ucg> <out.dxf>` | 另存为毫米制 DXF（CAD 可直接打开） | 0 / 2 |
| `UpperComputer.exe --dwg <dxf\|ucg> <out.dwg>` | 另存为 DWG（AutoCAD 2018 格式） | 0 / 2 |
| `UpperComputer.exe --open <dxf\|ucg>` | 启动界面并直接载入图形 | — |
| `UpperComputer.exe --shot <dwg\|dxf\|ucg> <out.png> [cx cy 比例]` | 启动界面、载图、把客户区截成 PNG 后自动退出；给了后三个参数就定位到指定机床坐标与缩放（px/mm），用来截局部细节 | 0 / 2 |

PowerShell 调用请用 `Start-Process -Wait -PassThru` 再取 `ExitCode`，直接 `& exe` 对 WinExe 会立即返回：

```powershell
$p = Start-Process "src\UpperComputer\bin\x86\Debug\UpperComputer.exe" -ArgumentList @('--parse','Samples\sample.dxf','parse.txt') -Wait -PassThru
$p.ExitCode
```

exe 的清单要求管理员权限，上述入口同样受约束，但它们本身不碰控制器、不需要管理员权限：在**管理员 PowerShell** 里可直接运行；在非提权的 PowerShell 里，每次 `Start-Process` 都会弹 UAC，无人值守脚本要先设置 `$env:__COMPAT_LAYER = 'RunAsInvoker'`（让这次启动不提权）再调用。

---

## 4. 自动化测试（MSTest，独立工程 `UpperComputer.Tests`）

测试代码完全独立于生产程序，位于 `tests\UpperComputer.Tests\`，不编译进 `UpperComputer.exe`，也不在界面暴露自检入口。可通过 Visual Studio Test Explorer 或命令行执行：

```powershell
& "<VS>\Common7\IDE\Extensions\TestPlatform\vstest.console.exe" `
  "tests\UpperComputer.Tests\bin\x86\Debug\UpperComputer.Tests.dll" /Platform:x86
```

当前共 14 个测试类、52 项测试（全部 PASS）：

| 测试类 | 覆盖范围 | 用例数 |
| --- | --- | --- |
| `Services/PmacServiceTests` | `PmacPcommService` 未连接时状态字段返回空 | 1 |
| `Services/CoordinateMapperTests` | 像素 ↔ 机床坐标映射往返精度 | 1 |
| `Services/DxfParserTests` | DXF 基础实体识别、块引用展开与图层继承、样条/椭圆采样 | 4 |
| `Services/DwgParserTests` | 机械标注过滤、英寸制块单位/基点/阵列缩放、具名块计数排除匿名块 | 3 |
| `Services/CadRoundTripTests` | DXF/DWG 导出往返、DXF 块结构还原、DWG 块与圆弧角度往返 | 4 |
| `Services/ShapeTransformTests` | 镜像圆弧角度翻转与非均匀缩放圆旋转朝向 | 1 |
| `Services/ShapeBuilderTests` | 星形闭合点列生成与非法参数拒绝、自由曲线 RDP 抽稀（含闭合环）、星形/自由曲线 `.ucg`/DXF/DWG 往返 | 5 |
| `Services/ShapeFileTests` | `.ucg` 工程文件读写往返 | 1 |
| `Services/GeometryAdvisorTests` | 外切吸附、内切标注、水平/竖直共线延长线吸附 | 3 |
| `Ui/CanvasDrawingTests` | 直线/圆/折线交互绘制、三点定弧、矩形绘制、五类图元入图与 Id 前缀、星形拖拽/撤销与过小拦截、自由曲线免网格连续绘制/闭合环/取消 | 9 |
| `Ui/CanvasSnapTests` | 开启网格时优先端点吸附与标记居中、直接点击吸附、折线闭合与提示清理 | 2 |
| `Ui/CanvasViewAndRenderingTests` | 适应窗口居中、折线/圆弧/矩形/星形/自由曲线预览渲染、坐标轴与读数、刻度自适应、平移、浅圆弧包围盒/夹点/`YFlip=false` 矩形 | 7 |
| `Ui/CoordinateInputPanelTests` | 六类图元（含星形）数值构造与非法参数拒绝、纯数字连写与多分隔符解析、圆弧终角规约与窄窗口分项布局 | 5 |
| `Ui/MainFormTests` | 载入/新建清撤销栈与视图操作不置脏、输入框 Delete/Ctrl+Z 快捷键隔离、生产界面不暴露自检控件、未连接时状态面板显示 `N/A`、星形/自由曲线工具切换同步、`运动` 菜单在连接后保持禁用 | 6 |

UI 测试类统一标注 `[STATestClass]`，通过 `Helpers/TestCanvas` 与 `Helpers/TestMainForm` 在无人工点按环境下驱动。

---

## 5. 手动验收清单（照着点，10 分钟）

| 步骤 | 操作 | 预期结果 |
| --- | --- | --- |
| 1 | 双击 exe 启动，在 UAC 提示里点"是" | 界面原始比例 10 px/mm，网格 1 mm，右侧状态面板的"当前坐标"与"回零状态"为 `N/A`（未连接下位机） |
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
| 20 | 按 Ctrl+I 聚焦底部输入条，下拉选"圆"，输入框写 `80 60 15` 回车（或点"添加"） | 图元数 +1，新圆出现在 (80,60) R15 并自动选中；输入条只占一行高，不遮挡画布，输入时仍可在画布上操作 |
| 21 | 点输入条右端"分项" | 切换成 X1/Y1/X2/Y2 分项框，按钮文字变"单行"；再点回到单行模式 |
| 22 | 把鼠标移进画布 | 光标右下方出现 `X=… Y=…` 读数框（靠近右/下边界自动翻向另一侧）；`视图 → 显示坐标轴 / 光标坐标读数` 可各自关闭 |
| 23 | 先点一下画布，再按 D 或 →、A 或 ←、W 或 ↑、S 或 ↓ | 视图整体平移（每次 48 px），图形与刻度同步移动；输入条里打字不受影响 |
| 24 | 选"选择"工具，在空白处按住左键拖动 | 画布跟着手走（出现四向光标）；原地松开则是点选，拖动不会误选中图元 |
| 25 | 滚轮放大若干档再看坐标轴 | 刻度间距像素基本不变、刻度值变细（如 50mm → 20mm → 10mm），右侧"显示比例"同步刷新 |
| 26 | 观察窗口底部 | 只有一条 34 px 输入条紧贴下沿、无外框、下方无状态栏，四周其余区域都是画布；做一次坐标输入后结果提示出现在画布右下角并约 3 秒后消失 |
| 27 | 随便画一条线后按 Alt+F4 | 标题先出现 `*`，关闭时弹"图形已修改，是否保存后再退出？"（是 / 否 / 取消）；若画布是空的则直接退出、不问 |

第 14 步的 DXF 已作为样本放在 `Samples\sample.dxf`，含 LINE / CIRCLE / ARC / LWPOLYLINE（带 bulge）四类实体，是解析器的验收基准。`Samples\demo.ucg` 是含矩形、圆、圆弧、折线、直线的工程示例，用来演示矩形渲染与几何提示。用 `--parse` 可看到逐条清单：

```
统计：直线 1、圆 2、圆弧 3、折线 3、矩形 0
包围盒：X 0.00~160.00　Y 0.00~100.00
```

---

## 6. 目录结构

```
UpperComputer.sln
├─ src/UpperComputer/
│  ├─ UpperComputer.csproj       生产工程（WinExe，net48，x86，不引用任何测试包）
│  ├─ Properties/AssemblyInfo.cs 含 InternalsVisibleTo("UpperComputer.Tests")
│  ├─ Program.cs                 入口：GUI / --parse / --dxf / --dwg / --open / --shot
│  ├─ Models/
│  │  ├─ GeoPoint / GeoShape / LineShape / CircleShape / RectangleShape / ArcShape / PolylineShape
│  │  ├─ BlockRef                块实例参数（块名、插入点、比例、旋转、图元数）
│  │  ├─ MapConfig               映射参数（原点、比例、Y 翻转）
│  │  └─ MachineStatus           下位机状态（X/Y/回零/报警；未读到的数据为 null，面板显示 `N/A`）
│  ├─ Services/
│  │  ├─ IPmacService / PmacPcommService                     PMAC 通信接口与 PcommServer 封装
│  │  ├─ ICadParser                                          CAD 文件解析接口
│  │  ├─ CadFileParser           按扩展名分派 dwg / dxf / ucg 的统一入口
│  │  ├─ DxfParser               DXF 解析（经 ACadSharp 读取并复用 DwgParser 映射）
│  │  ├─ DwgParser               DWG 解析与统一实体映射（ACadSharp，R14~2018，含机械标注过滤）
│  │  ├─ DxfWriter               图元 → 毫米制 ASCII DXF（AC1032，经 ACadSharp，含块还原）
│  │  ├─ DwgWriterEx             图元 → DWG（AC1032 二进制，经 ACadSharp，含块还原）
│  │  ├─ ShapeTransform          块内实体的正 / 逆变换（DXF、DWG、导出共用）
│  │  ├─ BlockBuilder            导出前按块实例分组、筛可还原实例
│  │  ├─ ShapeBuilder            星形闭合折线构造与自由曲线 RDP 抽稀
│  │  ├─ IMapper / CoordinateMapper                         像素 ↔ 机床坐标
│  │  ├─ GeometryAdvisor         端点吸附、边上吸附、共线判断、圆相切判定
│  │  └─ ShapeFile               .ucg 工程读写（DataContractJson）
│  └─ Ui/
│     ├─ CanvasPanel.cs          双缓冲画布：绘制、预览、拾取、缩放平移、撤销栈
│     ├─ CoordinateInputPanel.cs 底部常驻单行输入条（纯数字连写 + 分项两种 UI，非模态）
│     ├─ MainForm.cs             业务逻辑、事件绑定、脏标记与关闭询问
│     └─ MainForm.Designer.cs    控件布局（手写，无 resx 依赖）
├─ tests/UpperComputer.Tests/
│  ├─ UpperComputer.Tests.csproj 独立 MSTest 测试工程（不进入生产产物）
│  ├─ Helpers/                   TestCanvas / TestMainForm / CadTestFixtures / TempDirectory
│  ├─ Services/                  9 个服务层测试类
│  └─ Ui/                        5 个 WinForms 界面交互测试类（[STATestClass]）
├─ Samples/sample.dxf            验收用样图（四类基础 DXF 实体）
├─ Samples/blocks.dxf            块引用 + 样条 + 椭圆的验收样图
├─ Samples/sample.dwg            真实 DWG 验收样图（AutoCAD 2018，164 几何图元 / 7 个具名块 / 12 处引用）
├─ Samples/demo.ucg              含矩形的工程示例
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
15. **样条只借"采样"这一条路**。`SPLINE` 用 de Boor 递推求值（有权重时走齐次坐标 `(wx, wy, w)`，最后除权重），在参数域上取 32~400 个点直接变成折线；`ELLIPSE` 同理按参数角采样。这样整个程序内部只有 5 种图元，画布与图纸导出都不需要知道"什么是 NURBS"。
16. **导出即"可回灌"**。`DxfWriter` 与 `DwgWriterEx` 共用 `DwgWriterEx.BuildDocument` 经 ACadSharp 写出 AC1032（`$INSUNITS=4` 毫米），仅输出 `LINE / CIRCLE / ARC / LWPOLYLINE` 与可还原的 `BLOCK + INSERT`，矩形按闭合多段线写盘，所以导出的图纸既能被 AutoCAD 打开继续编辑，也能被本程序原样读回（`CadRoundTripTests` 校验包围盒误差为 0）。
17. **第三方库挡在解析器内部**。DXF 与 DWG 均由 ACadSharp 读取并复用 `DwgParser.ParseDocument`，但 `ACadSharp` 的类型一个都不外泄：对外只产出统一的 `GeoShape`，块变换抽到 `ShapeTransform`。这样"同一张图存成 DXF 还是 DWG"对画布、拾取、导出、撤销都没有差别，也不会把第三方类型扩散到业务代码里。
18. **适应窗口的下限按真实图纸定**。`FitToView` 原来把比例钳在 `0.05 px/mm`（防缩没），结果打开横跨 10 万毫米的工厂图纸时只能看到中间一小块；下限改成 `0.001 px/mm` 后整张图能完整落进视口，刻度算法会自动退到 20000 mm 一档。
19. **块引用"进来摊平、出去复原"**。解析时块实例的 `Tx/Ty/Sx/Sy/Rot` 记在共享的 `BlockRef` 上（同一实例的图元指向同一个对象，等于天然分组），画布只认摊平后的普通图元；导出时 `BlockBuilder` 按 `BlockRef` 分组、核对图元数，再用逆变换把图元送回块坐标系，写成 BLOCK + INSERT。判据不满足（非均匀缩放、负缩放镜像、用户删过块内图元）就老实散写——结构可以不保留，几何不能错。
20. **角度单位只有一处换算**。ACadSharp 内部是弧度，画布是度，`DwgParser`/`DwgWriterEx` 各在读写边界换算一次，`ShapeTransform` 内部一律度。曾经漏掉这层换算，表现是"弧全变成几度的钩子、旋转块整体错位"，看着像图形丢失；`CadRoundTripTests.DwgBlockExport_RestoresInsertAndArcAngles` 用"块内一段 0°→90° 弧 + 90° 旋转"专门守这条线。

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

**角度单位**：ACadSharp 内部一律用**弧度**（`Arc.StartAngle`、`Insert.Rotation`、`Hatch` 椭圆参数都是），而本程序画布用度。两个方向各换算一次，写盘/读盘往返后角度误差为 0（由 `CadRoundTripTests` 回归校验）。

实测：`Samples\sample.dwg`（AutoCAD 2018，1.03 MB，英寸制）解析出 **164 个加工几何图元、7 个具名块定义、12 处块引用**（过滤掉 102 个标注/文字/三维实体等非加工项），往返导出 DXF/DWG 图元数与包围盒误差均为 0。

### 8.2 写出（图元 → 图纸）

- `文件 → 导出 DXF 图纸` / `--dxf`：AC1032 UTF-8 ASCII DXF，`$INSUNITS=4` 毫米 + 图层表 + BLOCKS 段 + `$EXTMIN/$EXTMAX`。
- `文件 → 导出 DWG 图纸` / `--dwg`：AC1032 二进制 DWG，实体同样只有 `LINE / CIRCLE / ARC / LWPOLYLINE`，颜色按最接近的 ACI 写回，矩形写闭合多段线。

**块结构会保留**：解析时每个块实例的插入点、比例、旋转记在 `BlockRef` 上（同一实例的图元共享一个对象）。导出前按实例分组，数量对得上就用 `ShapeTransform.Reverse` 把图元逆变换回块坐标系，写成 BLOCK 定义 + INSERT，所以在 AutoCAD 里打开仍能用块编辑器统一改。不满足条件的实例（非均匀缩放、负数镜像、图元被删改）自动退回散实体，宁可不保留结构，也不让任何一段几何错位。

两条出口都能被本程序原样读回（`CadRoundTripTests` 往返校验通过），AutoCAD、中望 CAD、CAXA、DraftSight 均可直接打开。

### 8.3 明确不支持

`3DSOLID` / `MESH` / `REGION`（三维实体，ACadSharp 不提供线框）、`PDFUNDERLAY`（外部底图）以及文字/尺寸标注会跳过并计数，不中断解析、不改写原文件。这类内容对机床加工路径没有意义，真要加工其中的轮廓，先在 CAD 里炸开或转成多段线再导入。

---

## 9. 接板改造点（第三阶段）

1. 将 `PmacPcommService` 的轮询与下发迁移到独立通信线程。
2. `PmacPcommService.Connect()` 内依次 `SelectDevice(0, out …)` → `Open(…)`；`SendCommand` 走 `Pmac.GetResponse`。
3. 点动/回零/停止指令经 `IPmacService.SendCommand` 下发并启用 `运动` 菜单项（第二阶段保持禁用，避免未接线/未联调空按钮；本机仅 #1/#2 两轴，紧急下电走 `#1K #2K` / `^K`，勿用 `J/` 当下电，因 `J/` 会使开环电机重新闭环）。
4. 在 `PmacPcommService.GetStatus()` 中接入真实下位机状态读取：`#1P`/`#2P`（counts，1000 cts = 1 mm）或 `M162`/`M262 ÷ 3072` 填充坐标，配合 `M139`/`M239`（驱动器使能）、`M145`/`M245`（回零完成）与 `#n?` 限位/报错状态（接入前统一留空并显示 `N/A`）。
