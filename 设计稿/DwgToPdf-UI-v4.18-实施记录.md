# DwgToPdf v4.18 界面改版 — 实施记录

> 设计文档：`DwgToPdf-UI-v4.18-设计文档.md`（方案与尺寸预算）
> 本文：**实际改了什么代码、怎么验证、怎么回滚**
> 实施日期：2026-10-21　基线：`DwgToPdf_v4.17`（保留作回滚）

---

## 0. 一句话结论

界面改版**已落到 v4.17 的真实 WinForms 控件树上**，引擎、转换链路、五阶段推进、settings.json 结构全部未动。
代码位于 `Dwg-To-PDF/DwgToPdf_v4.18/源码工程/`。

✅ **已编译、已自测、已真机跑通**（2026-10-21 23:38 复验）：

| 项 | 结果 |
|---|---|
| 主工程 `dotnet build -c Release` | **0 警告 0 错误** |
| 自测试工程 | **0 警告 0 错误** |
| 默认断言集 | **110 条全 PASS**（0 FAIL） |
| 端到端真机转换（AutoCAD 2021） | 3 张 H47 正式图纸 → 3 个 PDF，成功 3 / 失败 0 / 用时 11s |
| 运行环境 | Windows 10.0.19045 / .NET Framework 4.8 / **DPI 125%** |

过程中实测发现并修掉 **7 个缺陷**，其中 3 个是 v4.17 就存在的旧疾（详见 §4.4）。
实机截图见 `v4.18-实机-*.png`（125% DPI 真机截屏，非网页模拟）。

---

## 1. 文件变更清单

| 文件 | 变更 | 说明 |
|---|---|---|
| `MainForm.cs` | 1810 → 1509 行（**−301**） | 删除 605 行旧 `BuildUi()`；字段换成分段控件；表格改单列两行；搜索/右键/重转；状态栏计时 |
| `MainForm.Layout.cs` | **新增 793 行** | 拆分后的布局：`BuildInputCard / BuildOptionsCard / BuildProgressCard / BuildToolbar / BuildListRegion / BuildLogDrawer / BuildStatusBar` |
| `UiWidgets.cs` | **新增 523 行** | `SegmentedControl`、`EmptyStatePanel`、`SearchBox`、`TwoLineRowPainter`、`DpiUtil` |
| `UiTheme.cs` | 386 → 450 行 | 新增 `SubText / FailSubText / GhostLink / ProgressTrack / StatusWarn / RowTitleFont …`；`ChipText` 加深；`CardPanel` 圆角；进度条轨道减淡 |
| `MainForm.PhaseLog.cs` | 177 → 184 行 | 进度百分比、日志条摘要同步 |
| `AppSettings.cs` | 419 → 427 行 | 新增 `LogExpanded`（`ToJson` / `Parse` 同步） |
| `Program.cs` | 版本号 `v4.17` → `v4.18` | — |
| `DwgToPdf.csproj` | 4.17.0.0 → 4.18.0.0 | — |
| `自测试工程/Program.cs` | +3 条断言 | `LogExpanded` 序列化/反序列化/默认值（断言总数 110 条） |

`SelfTest.csproj` 是白名单（`EnableDefaultCompileItems=false`），不含 `MainForm*.cs` / `UiWidgets.cs`，**无需改动**。

---

## 2. 逐项实现（对应设计文档 §8）

### 2.1 窗口与空间分配

```csharp
// MainForm.cs 构造函数
base.ClientSize = new Size(DpiUtil.Scale(1040), DpiUtil.Scale(720));
MinimumSize    = new Size(DpiUtil.Scale(960),  DpiUtil.Scale(640));
```

实测高度链（96 DPI）：

```
720 客户区
- 28  状态栏
- 18  content 上下内边距
= 674 可用
- 100 卡片1（92 + 间隙 8）
-  70 卡片2（62 + 8）
- 114 卡片3（106 + 8）
-  44 工具条（36 + 8）
= 346 列表区
-  34 日志抽屉条
= 312 → 扣列头 30 + 表头 26 = 256 → 6 行 @40
```

**旧配置迁移**：`ApplyUiState()` 里恢复窗口尺寸的条件从 `Width >= 400` 改为 `Width >= 900`。
老用户上次停在 760×680，不改会永远卡在旧尺寸、新布局被挤死。`settings.json` 结构不变。

### 2.2 三栏改「单列两行」

`BuildGrid()` 不再按栏区分列结构，三栏统一：

| 列 | 可见 | 用途 |
|---|---|---|
| `name` | ✅ Fill | 第一行文件名（9pt Bold）+ 第二行目录/失败原因（8.25pt） |
| `note` | ❌ 隐藏 | **数据层原样保留**，`NoteText()` / `_noteByPath` 一行未改 |

绘制走 `CellPainting` + `TwoLineRowPainter`：

```csharp
g.CellPainting += (s, e) => {
    if (e.RowIndex < 0 || e.ColumnIndex != nameColumnIndex) return;
    string title = Convert.ToString(row.Cells["name"].Value);
    string note  = Convert.ToString(row.Cells["note"].Value);
    string sub   = isFail ? (note.Length > 0 ? "原因 · " + note : "") : note;
    TwoLineRowPainter.Paint(e, title, sub, isFail);
};
```

同时**移除了失败栏的 `DataGridViewLinkColumn`** —— 链接样式只对一栏生效，三栏不一致；改为三栏统一双击定位。

行高 40 + 文件名列 Fill，文件名可视宽从 170px 提到**约 318px**（栏宽 334 − 左右内边距）。

### 2.3 出图选项：两行 → 一行，下拉 → 分段

`TableLayoutPanel(6×2)` → `FlowLayoutPanel` 单行；`_rbMarginOn/_rbMarginOff/_cmbPrint/_cmbMode` 四个控件换成 `_segMargin/_segColor/_segMode` 三个 `SegmentedControl`。

引用点同步（3 处）：

```csharp
bool tight = _segMargin.SelectedIndex == 1;                                    // RunCore
Mode = (_segColor.SelectedIndex == 1) ? ColorMode.Color : ColorMode.Monochrome; // PrintOptions
Mode = (_segMode.SelectedIndex == 1) ? ConvertMode.Company : ConvertMode.General; // ConvertProfile
```

保留 `settings.json` 的 `MarginOn / ColorIndex / ModeIndex` 三个字段，语义不变（0=前者，1=后者）。

### 2.4 进度区收敛

- 卡片高 165 → 106，去掉 `_lblPhaseDetail` 独立行与第二条进度条；
- `_progressPhase` 控件**只是不加入控件树**（构造了但不 Add），`UpdatePhaseProgress()` 权重推进逻辑**完整保留**，想恢复只需把它加回 progressRow；
- **`_lblPhaseDetail` 这个字段没有删** —— 重新指向日志抽屉条的摘要 Label（`_lblPhaseDetail = _lblLogSummary`）。于是 `ApplyUpdate()` / `RunCore()` 里所有 `.Text =` 写入点一行都不用改，信息不丢、只是换了宿主；
- 新增 `_lblPct`（主进度条右侧 "68%"）与 `_lblPhaseCount`（按钮行右侧 "出图 12/18"）。

### 2.5 日志抽屉

```
listHost (Fill)
├─ _splitLog (Fill)        Panel1 = 三栏；Panel2 = 日志正文（Panel2Collapsed 控制）
└─ _logBar  (Bottom, 34)   ▸日志 ● 摘要…  ☑自动滚动  [展开/收起]
```

- 收起态只占 34px，把 96px 还给清单；
- `SetLogExpanded(true/false)` 记录 `_logBodyHeight`（默认 180），展开时恢复；
- `AppSettings.LogExpanded` 跨会话记忆，`Shown` 时应用；
- `UpdateListBounds()` 加了 `Panel2Collapsed` 守卫（原实现收起后算比例为 0/0）；
- `AppendLog()` 增加 `UpdateLogSummary(line)`：摘要位与状态点（绿/橙/红）随最新一行刷新，**日志正文逻辑一行未改**。

### 2.6 工具条与搜索

- 36px 工具条：搜索框（自绘圆角 + 放大镜 + `EM_SETCUEBANNER` 占位 + × 清空）、匹配数、快捷键提示；
- 搜索**只过滤渲染**，不动 `_pendingFiles`。命中数取自 `grid.Rows.Count`，不取清单总数；
- 运行中收到搜索输入时**不重绘**（`UpdateRow` 会绕过过滤直接加行，会导致栏内容与过滤条件不一致），改为提示"搜索将在本轮转换结束后生效"；
- `Ctrl+F` 聚焦搜索框（运行中也允许）。

### 2.7 交互补齐

| 操作 | 实现 |
|---|---|
| 双击行 | 三栏统一 `explorer /select,` 定位（原只有失败栏点文件名可用） |
| 右键行 | 在文件夹中显示 / 复制文件路径 / 重转到待处理（失败行）/ 从清单移除（待处理行） |
| `Delete` | 移除选中待处理行 |
| 失败重转 | `_noteByPath.Remove` + `UpdateRow(p, Pending, "")`，零引擎改动 |
| 拖拽 | 状态栏提示"松开以添加图纸…"，`DragLeave` 复原 |

### 2.8 状态栏与计时

- 窗口标题改为**静态**，删掉 `_runTimer.Tick` 里每 500ms 改 `Text` 的代码（Windows 每次都要重绘标题栏，肉眼可见闪烁）；
- 用时改到状态栏右侧 + 卡片3 右上角 Hint，`_runTimer.Tick` 只刷这两个 Label；
- 状态点：就绪灰 / 运行绿 / 停止橙 / 失败红。

---

## 3. 视觉系统变更

| 令牌 | 变化 | 原因 |
|---|---|---|
| `ChipText` | `#64748B` → `#475569` | 原色在 `#F1F5F9` 上 4.34:1，未达 AA 4.5:1；改后 6.92:1 |
| `ProgressTrack` | 新 `#E2E8F0` | 原 `#CBD5E1` 的 10px 轨道在浅底上过重 |
| `SubText` | 新 `#64748B` | 表格第二行；白底 4.76:1 |
| `FailSubText` | 新 `#7F1D1D` | 失败行第二行；`#FEF2F2` 上 9.16:1 |
| `GhostLink` | 新 `#2563EB` | 栏头文字按钮；白底 5.17:1 |

其余沿用（白字按钮 / `#047857` 5.48:1、状态栏白字 / `#1E3A5F` 11.50:1 等）。

卡片改圆角 8 + 圆角外清父底色；卡片之间加 8px 间隙（原三张卡片直接相邻共用一条边框，看起来像被焊成一块）。

**DPI**：所有像素常量过 `DpiUtil.Scale(n)`。

> 说明：原本用 `Control.LogicalToDeviceUnits`，但它在 .NET Framework 4.8 上**不是 public API**（.NET Core 3.0 才是），会编译失败。改成自实现的 `DpiUtil`（`Graphics.FromHwnd(IntPtr.Zero).DpiX` 取系统 DPI，进程内缓存）。
> 代价：多屏混合 DPI 时以主屏为准，不做 per-monitor 重算——布局可读性优先，不会崩。

---

## 4. 编译与验证

### 4.1 编译环境

本机没有系统级 SDK，改用自带的绿色版 .NET 8 SDK（无需安装）：

```bash
export DOTNET_ROOT="C:/Users/ZINOVIA/Desktop/ZZH/D/工具包合集/本地SDK/dotnet8"
"$DOTNET_ROOT/dotnet.exe" build DwgToPdf.csproj -c Release
```

`net48` 目标所需的 .NET Framework 引用程序集已在本机 NuGet 缓存
（`microsoft.netframework.referenceassemblies.net48`），**可完全离线编译**。

### 4.2 编译结果（实测）

```bash
# 主工程
cd DwgToPdf_v4.18/源码工程 && dotnet build DwgToPdf.csproj -c Release
#   → 已成功生成。0 个警告 0 个错误

# 自测工程（注意 -t:Rebuild）
cd ../自测试工程 && dotnet build SelfTest.csproj -c Release -t:Rebuild
./bin/Release/net48/SelfTest.exe
#   → PASS=110  FAIL=0  ALL TESTS PASSED.
```

> ⚠️ SelfTest 里有一条**新鲜度守卫**断言（`SelfTest.exe` 不得早于 `DwgToPdf.exe`）。
> 主工程重编后若只做增量编译自测，会看到 1 条 FAIL 并提示"请重新编译"——那不是功能失败，
> 加 `-t:Rebuild` 强制重建即可。

### 4.3 端到端真机验证

用真实 AutoCAD 2021 + 3 张 H47 正式图纸跑完整流程（粘贴 → 开始转换 → 完成）：

| 检查点 | 实测 |
|---|---|
| 粘贴入清单 | 待处理 · 3，表头「共 3 个文件」 |
| 行状态迁移 | 待处理 3 → 0，成功 0 → 3 |
| 阶段条 | 1~3 绿（完成）、4 出图 蓝（进行中）、5 灰（未开始）；结束后 5 个全绿 |
| 总进度 | 出图 1/3 时 **75%**，结束 100% |
| 用量/耗时 | 状态栏「用时 00:07 → 00:11」，标题不闪 |
| 输出 | `PDF-23：38：54\*.pdf`，3 个文件共 716 KB |
| 日志 | 抽屉条摘要实时跟随；展开后自动停在最新一行 |

三张图纸分别 1.7s / 1.9s / 2.0s，引擎侧统计行（`[观测] 出图耗时 n=3 平均=1.8s`）正常输出。

### 4.4 本轮实测发现并修复的缺陷

| # | 现象 | 性质 | 修法 |
|---|---|---|---|
| 1 | PDF 子文件夹名恒为 `PDF-00：00：00` | **v4.17 旧疾** | `RunStartedAt = _runStarted` 在 `_runStarted = DateTime.Now` 之前执行，取到 `default(DateTime)`；把赋值前移到组装 `PrintOptions` 之前 |
| 2 | 总进度条第一阶段就顶到 100% | **v3.9 旧疾** | 静态权重数组 `_phaseWeights` 运行期被改写（实测读到 `[444,57599,30,30,5]`，每次启动不同）；删除该数组，权重改为 `UpdateTotalProgress()` 内联常量 |
| 3 | 阶段内进度把当前阶段算成已完成 | **v3.9 旧疾** | `AdvancePhase` 里 `i <= idx ? 1.0` 改为 `i < idx`，当前阶段进度交给 `UpdatePhaseProgress` 按文件数推进 |
| 4 | 转换完成后 5 个芯片全变浅蓝 | v4.18 引入 | `RunPhase.Done` 不在 `PhaseOrder` 里，`reached` 恒 false；`ResetPhaseBar()` 改为按索引显式三态着色（完成绿 / 进行中蓝 / 未开始灰） |
| 5 | 展开日志把三栏压到 2 行 | v4.18 引入 | 日志体高度上限改为列表区 42%（原来固定 180 逻辑像素直接扣）；`Panel1/2MinSize` 走 `DpiUtil.Scale` |
| 6 | 窗口标题整轮停在「已用时 00:00」 | v4.18 引入 | 计时已搬到状态栏 + 卡片右上角，`Start()` 里还留着旧的标题赋值；删掉 |
| 7 | 抽屉条摘要带 `====` 与时间戳前缀 | v4.18 引入 | `UpdateLogSummary()` 清洗：去时间戳前缀、去 `====` 装饰 |

> **关于缺陷 2 的遗留说明**：`_phaseWeights` 为什么会在运行期被改写，**没有定位到具体写入点**
> （源码中只有读、无写，也无 unsafe / Marshal 拷贝）。已通过"不再依赖该静态数组"绕开，
> 功能与数值均已验证正确。但如果后续在别处再出现"静态字段值莫名其妙变化"，
> 建议优先排查 —— 这类内存被外部改写的迹象值得警惕。

### 4.5 目视验收清单

| # | 检查项 | 期望 |
|---|---|---|
| 1 | 启动尺寸 | 1040×720 居中；老配置（760 宽）被忽略一次 |
| 2 | 清单可见行数 | ≥ 6 行（原 3 行） |
| 3 | 长文件名 | `H56E_机柜总装-01.dwg` 完整显示；悬停出完整路径 |
| 4 | 失败行 | 第二行直接可读「原因 · 质量核查不通过…」，不用悬停 |
| 5 | 日志条 | 默认收起 34px；点「展开」向上展开；拖拽后缩放窗口比例保持；重启后记住 |
| 6 | 分段控件 | 三组二选一切换正常；Tab + ←/→ 可切换；设置保存后重启回填正确 |
| 7 | 转换全程 | 行在三栏间迁移、计数实时更新、阶段芯片推进、百分比到 100% |
| 8 | 运行中 | 窗口标题**不闪**；状态栏「用时」递增；卡片3 右上角同步 |
| 9 | 搜索 | 输入即时过滤；计数变「匹配 12 / 123」；无结果显示「没有匹配的图纸」 |
| 10 | 交互 | 双击定位、右键四项、Delete 移除、Ctrl+F 聚焦、失败行重转 |
| 11 | 125% / 150% DPI | 无压字、无裁切；行高随缩放 |
| 12 | 引擎回归 | `SelfTest --dir <样本目录>` 成功/失败/停止/继续/重转五条链路 |

---

## 5. 已知限制

1. **设置窗口（`SettingsForm`）未改版**：仍是 v4.17 的原生 `TabControl` 样式（已套主题字体与绿主按钮，但页签是系统绘制）。本次批准范围是主窗体，设置窗口留作下一步。
2. `SegmentedControl` 的宽度在构造时按字体测量一次，运行时改字号不会重算（本版无此需求）。
3. 搜索不支持通配符/正则，仅文件名子串（不区分大小写）；**不搜索目录名**。
4. 运行中不允许改变过滤条件（避免三栏内容与条件不一致），只提示"结束后生效"。
5. 卡片3 高度固定 106 逻辑像素：若用户把系统字号调到 125% 以上，按钮行可能偏挤（`DpiUtil` 只按 DPI 缩放，不按字体缩放）。
6. 三栏里的行只显示「文件名 + 目录/失败原因」两行，**不显示纸型与耗时**——三栏等分后宽度不够，这是有意的取舍（单表方案能做到，但会动数据流）。
7. 日志展开上限 42%：在 720 高的默认窗口里展开后清单只剩约 4 行，属预期行为（日志是排障态，不是常驻态）。

---

## 6. 回滚

- 整目录回滚：直接使用 `DwgToPdf_v4.17/`（原封不动）。
- 单点回退：
  - 表格若在 150% DPI 下自绘异常 → 把 `note` 列 `Visible = true`、`RowTemplate.Height` 改回 `DpiUtil.Scale(34)`，其余改动不受影响；
  - 分段控件不接受 → 恢复 `_cmbPrint/_cmbMode/_rbMargin*`，布局其余不变（设计文档 §5.2 回退方案）；
  - 日志抽屉不接受 → `_splitLog.Panel2Collapsed = false` 并把 `_logBar.Visible = false`，恢复常驻日志。
