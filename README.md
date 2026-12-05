# Dwg To Pdf

DWG 图纸批量转 PDF 的 Windows 桌面工具，基于 .NET Framework 4.8 WinForms，
通过 AutoCAD Core Console（accoreconsole）与 COM 两条通道出图。

## 当前版本

- 正式交付版：**v4.18**（2026-10-21 起，含 10-22 修订二与 11-12 修订三；**版本号不再上抬**）
- 回滚基线：**v4.17**（冻结，勿改）

v4.18 首发为纯界面改版：引擎、转换链路、打印参数与命令行行为相对 v4.17 零改动。
所有既有功能与配置项照旧适用。
2026-11-12 修订三（版本号仍为 v4.18）：修复「单张转换超时退回待处理」、新增「矢量质量(E)」独立设置、精简图像质量页说明；改动仅限必要文件，核心转换链路 / 打印参数 / 命令行仍零改动。详见 [版本变更记录.txt](版本变更记录.txt)。

## 目录

| 路径 | 说明 |
| --- | --- |
| `Dwg-To-PDF/DwgToPdf_v4.18/` | 当前开发与交付版：源码、自测、发布程序 |
| `Dwg-To-PDF/DwgToPdf_v4.17/` | 回滚基线（冻结，勿改） |
| `Dwg-To-PDF/DwgToPdf 工具 v4.16/` | 更早的回滚基线 |
| `Dwg-To-PDF/DwgToPdf完整经验手册.md` | 完整经验手册（v4.17 修订三时点存档） |
| `设计稿/` | UI 设计文档、实施记录、原型与实机截图（125% DPI） |
| `测试文件夹输入/` | E2E 回归语料，115 张 DWG（约 165MB） |
| `experiences/lessons.md` | 持续维护的经验条目库 |
| `目录结构说明.txt` | 目录用途、删除规则、常用命令 |
| `版本变更记录.txt` | 版本脉络记录（v4.16 → v4.18 修订三） |

## 快速开始

直接运行交付版：

```bat
"Dwg-To-PDF\DwgToPdf_v4.18\DWG TO PDF_v4.18\DwgToPdf.exe"
```

从源码编译（本机 SDK，离线可编）：

```bat
"C:\Users\ZINOVIA\Desktop\ZZH\D\工具包合集\本地SDK\dotnet8\dotnet.exe" build "Dwg-To-PDF\DwgToPdf_v4.18\源码工程\DwgToPdf.csproj" -c Release
```

跑自测试（119 条断言）：

```bat
set DOTNET_ROOT=C:\Users\ZINOVIA\Desktop\ZZH\D\工具包合集\本地SDK\dotnet8
"%DOTNET_ROOT%\dotnet.exe" build "Dwg-To-PDF\DwgToPdf_v4.18\自测试工程\SelfTest.csproj" -c Release -t:Rebuild
"Dwg-To-PDF\DwgToPdf_v4.18\自测试工程\bin\Release\net48\SelfTest.exe"
```

> 主工程重编后必须带 `-t:Rebuild` 重建自测，否则会有一条“SelfTest 不早于主工程 exe”
> 的新鲜度断言失败（属守卫失败，不是功能回归）。

## 文档

- [目录结构说明.txt](目录结构说明.txt)
- [v4.18 版本说明](<Dwg-To-PDF/DwgToPdf_v4.18/说明.txt>)
- [源码说明](<Dwg-To-PDF/DwgToPdf_v4.18/源码工程/源码说明.txt>)
- [自测试说明](<Dwg-To-PDF/DwgToPdf_v4.18/自测试工程/说明.txt>)
- [用户运行说明](<Dwg-To-PDF/DwgToPdf_v4.18/DWG TO PDF_v4.18/运行说明.txt>)
- [UI 设计文档](<设计稿/DwgToPdf-UI-v4.18-设计文档.md>)
- [UI 实施与验收记录](<设计稿/DwgToPdf-UI-v4.18-实施记录.md>)

## 仓库说明

- 工具主体自 2026-11-12 起已纳入 Git：只收源码 + 发布目录，**不收** `bin/obj/运行日志`。
- 主仓库 `main`；会话 worktree 分支 `workbuddy/main-79bccb54`（与本仓库共用 `.git`，
  合并需回主仓库执行 `git merge`）。仓库暂无远端，提交与备份以本机为准。
- 构建/运行产物由 `.gitignore` 排除（bin、obj、运行日志、探针输出、AutoCAD 锁文件、
  `.workbuddy/` 工作目录等）。
- 项目目录与发布目录为 ASCII 名称（`DwgToPdf_v4.18` / `DWG TO PDF_v4.18`），
  工作区上级 `D盘` 已于 2026-10-20 改名为 `D`，发布程序路径为纯 ASCII。
- 2026-10-20 修复过 `Dwg-To-PDF` 目录被沙箱写入的 **Low Mandatory Level（低完整性）**
  标签与异常 ACL。修复前 Windows 会提示“无法验证发布者”，且 AutoCAD COM 报 80080005；
  修复后发布版在项目内真实 COM 自检通过（6.5 秒）。
- v4.18 UI：单一钢蓝强调色的工业仪表风格，单列两行清单、34px 日志抽屉条、分段控件、
  4 段阶段芯片、流动进度条、Segoe MDL2 按钮图标；设置窗口改为左侧导航 + 右侧表单。
  首发时引擎与断言逻辑不变；11-12 修订三的变更见上文与版本变更记录。
- 首次运行环境自检会执行真实 AutoCAD COM 验证；若程序路径含中文则跳过并警告，
  accoreconsole 主通道仍可用，需要完整 COM 兜底时请把发布目录移到纯英文路径。
