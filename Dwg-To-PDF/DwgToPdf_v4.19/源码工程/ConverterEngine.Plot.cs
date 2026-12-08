using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace DwgToPdf.Batch;

// v4.6：从 ConverterEngine.cs 拆分出阶段3 出图相关方法（纯移动，不改逻辑）：
// WorkerLoopV3（Core Console 出图轮询）/ FallbackComPersistent（COM 兜底限流）
// / RunComOnly（整批回退 COM 编排）/ WorkerLoop（v2.3.1 COM 出图轮询）
internal sealed partial class ConverterEngine
{
	/// <summary>
	/// v4.16：组码 76（着色打印）→ AutoCAD 界面上的名称。实测锚点见《经验手册》第29章 / handoff §17.1
	/// （TRAE 用 computer-use 插件读 PLOT 对话框，AutoCAD 2026 简体中文）：
	///   0 = **按显示**（矢量，含 6.000pt 真实线宽）
	///   3 = **渲染**（整页光栅）
	///   4 = **着色**（整页高分辨率位图）—— 本批问题图纸就是这个值
	/// 1 / 2 **没有界面实测名**：下拉列表里没有对应项（属"组合框可持有的状态"），
	/// 因此只报数字、**不硬编名字** —— 编一个错名字会让日志把后续排查引向错误方向。
	/// </summary>
	private static string ShadePlotName(int g76)
	{
		switch (g76)
		{
			case 0: return "按显示";
			case 3: return "渲染";
			case 4: return "着色";
			default: return g76.ToString();   // 1 / 2 及其它：按列表序推断，未经实测
		}
	}
	// v4.19：单会话出图的辅助——自定义块名传参（与 FrameExtractor 同一套过滤规则：
	// .scr 按 GB2312 解析，非 ASCII 字符替换为 ? 以免编码歧义）+ 图框缓存入列。
	private static string BuildExtraBlocksFlag(List<string> names)
	{
		if (names == null || names.Count == 0) return "0";
		var sb = new System.Text.StringBuilder();
		foreach (var n in names)
		{
			if (string.IsNullOrWhiteSpace(n)) continue;
			var safe = new System.Text.StringBuilder();
			foreach (char c in n.Trim()) safe.Append(c < 0x80 ? c : '?');
			if (sb.Length > 0) sb.Append(",");
			sb.Append(safe);
		}
		return sb.Length > 0 ? sb.ToString() : "0";
	}

	/// <summary>v4.19：把单会话识别到的图框收进本轮待写列表（收尾统一合并落盘，避免每张重写 5000 条 JSON）。
	/// 返回构造出的条目，调用方拿它填 entry —— 让记录/日志里的图框尺寸、来源、G76 与两段式一致。</summary>
	private FrameCache.Entry AddMergedCacheEntry(string dwgPath, FrameBox box)
	{
		try
		{
			var fi = new FileInfo(dwgPath);
			if (!fi.Exists || box == null) return null;
			var e = new FrameCache.Entry
			{
				Path = dwgPath,
				Length = fi.Length,
				MtimeUtc = fi.LastWriteTimeUtc.Ticks,
				MinX = box.MinX,
				MinY = box.MinY,
				MaxX = box.MaxX,
				MaxY = box.MaxY,
				Source = box.Source,
				ImageCount = box.ImageCount,
				RasterCount = box.RasterCount,
				RasterMissingCount = box.RasterMissingCount,
				G76 = box.G76,
			};
			lock (_mergedCacheLock) { _mergedCacheEntries.Add(e); }
			return e;
		}
		catch { return null; }
	}

	/// <summary>v4.19：把单会话识别的图框合并写入全局缓存（%APPDATA%\DwgToPdf\cache）。</summary>
	private void PersistMergedCache(LogWriter log)
	{
		List<FrameCache.Entry> list;
		lock (_mergedCacheLock)
		{
			if (_mergedCacheEntries.Count == 0) return;
			list = new List<FrameCache.Entry>(_mergedCacheEntries);
			_mergedCacheEntries.Clear();
		}
		FrameCache.Save(null, list);
		// v4.19 修订十二：只报结果（新增条数），不再出现"单会话"这类实现术语
		log?.WriteLine("[信息] 图框记录：新增 " + list.Count + " 条");
	}

	// v4.12：删除"长时转换提醒"（原 v4.8 需求③ StartSlowRemind + SlowRemindSeconds 设置项）——
	// 用户反馈该提醒无实际价值，改为不提醒（超时/慢文件仍可在日志头部看到耗时统计）。

	/// <summary>阶段 3 出图 worker：accoreconsole -EXPORT 副本（继承预处理页面设置），失败回退 COM 源图。
	/// v4.4：新增 frameSnapshot（图框缓存内存快照）与逐文件结果记录（日志失败分类）。</summary>
	private void WorkerLoopV3(int wi, int[] next, List<string> files, int total, string outputFolder,
		IProgress<ProgressUpdate> progress, int[] booted, int[] stat, LogWriter log,
		bool tight, PrintOptions print, string accore, string tmpDir, double marginMm, Dictionary<string, string> copies, string commonRoot,
		Dictionary<string, FrameCache.Entry> frameSnapshot, bool accoreSetup, WeightedGate plotGate, int heavyWeight)
	{
		OleMsgFilter.Install();
		var plotter = new PlotSession(accore);
		string ctb = print != null ? print.StyleSheetName : "monochrome.ctb";
		// v4.5：PDF 输出结构（true=全部放 PDF文件\ 根下；false=按原文件夹结构）
		bool flatOutput = print != null && print.FlatOutput;
		// v3.4：本线程兜底复用的 COM 实例（懒加载，跨文件复用，收尾统一 Shutdown）
		CadConverter fallbackConv = null;
		while (true)
		{
			if (_cancelRequested) break;
			int idx = Interlocked.Increment(ref next[0]) - 1;
			// v4.14：取件边界必须用"本次出图列表的长度"而不是 total ——
			// 流水线模式下每次只传一个块（files.Count < total），用 total 会数组越界。
			// （串行模式下 files.Count == total，行为与 v4.12 完全一致）
			if (idx >= files.Count) break;
			// v4.3：阶段1 已判失败（图框问题）的文件跳过（progress 已在阶段1 报 Failed）
			if (_frameRejectedPaths.Contains(files[idx])) continue;
			// v4.19 修订版（动态并发）：按图纸体积申请加权槽位 —— 小图纸 1 槽、大图纸 heavyWeight 槽。
			// 只有拿到槽位才允许起 accoreconsole，从而把"同时出图的张数"控制在预算内：
			// 小图纸可以吃满全部槽位，大图纸自动回落到 总槽位/权重（=8 路）。
			int slotWeight = SmartConcurrency.SlotWeight(files[idx], heavyWeight);
			if (plotGate != null && !plotGate.Acquire(slotWeight, delegate { return _cancelRequested; }))
			{
				break;   // 等槽位期间被取消
			}
			try
			{
		if (_cancelRequested)
		{
			log.WriteLine("[取消] " + Path.GetFileNameWithoutExtension(files[idx]) + " —— 用户停止");
			progress.Report(new ProgressUpdate
			{
				Index = idx,
				Total = total,
				FileName = files[idx],
				Status = ItemStatus.Cancelled,
				Phase = RunPhase.Plot,
				Note = "已停止"
			});
			// v4.5：登记转换结果（日志失败分类数据源）
			AddRecord(new ConvertRecord { Index = idx, DwgPath = files[idx], Status = ItemStatus.Cancelled, Reason = "已停止" });
			continue;
		}
			string src = null;
			string name = null;
			var fileSw = System.Diagnostics.Stopwatch.StartNew(); // v4.4：单文件出图用时（日志统计）
			// v4.12：单张转换超时（0=不限制）—— 超过则中止该张会话并退回「待处理」；
			// 用户再次发起转换（IgnoreSizeTimeLimits=true）时忽略该限制。
			int convTimeoutSec = (print != null && !print.IgnoreSizeTimeLimits) ? print.ConvertTimeoutSeconds : 0;
			bool timedOut = false;
			string pdfPath = null;   // v4.18：提到 try 外，异常路径也能清理半成品 PDF
			// v4.18 修订三：统一的「超时退回」报告——accore 会话超时、COM 出图超时、超时路径异常共用。
			// 不判失败、不回退 COM；删半成品 PDF、行退回待处理并显示原因、落盘后台日志（原来完全不可见）。
			void ReportTimeoutReturn()
			{
				string note = "转换超时（>" + convTimeoutSec + " 秒），已退回待处理";
				log.WriteLine("[待转换] " + name + " —— " + note);
				BgLogger.LogReturned(src ?? files[idx], convTimeoutSec);
				try { if (!string.IsNullOrEmpty(pdfPath) && File.Exists(pdfPath)) File.Delete(pdfPath); } catch { }
				progress.Report(new ProgressUpdate
				{
					Index = idx, Total = total, FileName = src,
					Status = ItemStatus.Pending, Phase = RunPhase.Plot, Note = note
				});
			}
			try
			{
				src = files[idx];
				name = Path.GetFileNameWithoutExtension(src);
				// v3.9.1/v4.5：PDF 输出目录——按原文件夹结构，或全部放 PDF文件\ 根下（用户可选）
				string subDir = flatOutput ? "" : GetRelativeSubDir(src, commonRoot);
				string pdfDir = string.IsNullOrEmpty(subDir) ? Path.Combine(outputFolder, _pdfSubFolder) : Path.Combine(outputFolder, _pdfSubFolder, subDir);
				// v4.5：扁平模式下同名文件用工作名（子目录标识_基名）避免并发出图相互覆盖；
				// 默认结构模式保持纯基名（各子目录物理隔离无冲突，与旧版输出名一致）
				pdfPath = UniquePdfPath(pdfDir, flatOutput ? WorkBaseName(src, name) : name);
				progress.Report(new ProgressUpdate
				{
					Index = idx,
					Total = total,
					FileName = src,
					Status = ItemStatus.Running,
					Phase = RunPhase.Plot,
					Note = ""
				});

					bool ok = false;
					string reason = "";
					bool hasBox = FrameCache.TryGetFrom(frameSnapshot, src, out FrameCache.Entry entry) && entry != null;
					string copyPath = null;
				if (copies != null) copies.TryGetValue(src, out copyPath);
				bool hasCopy = !string.IsNullOrEmpty(copyPath) && File.Exists(copyPath);
				// v4.16（2026-10-07 修正）：出图输入路径统一取"有副本用副本、无副本用源图"。
				// "页面设置内联"（默认开启，AccorePageSetup=true 且 M>0）**不生成副本**，
				// 此时 copies 为空字典 ⇒ copyPath 为 null，必须回退 src（原代码 useAccoreSetup ? src : copyPath
				// 就是干这个的）。上一版改成无条件 copyPath 会把 null 交给 accoreconsole，导致
				// 每张图都出图失败并回退 COM —— 实测证据见 .planning\handoff.md §12。
				// 用 copyPath ?? src 既保持原行为，又避免 null。
				string plotDwg = hasCopy ? copyPath : src;
				// v4.16：含图片/嵌入对象图纸被强制改用 COM（下面分支置 true），用于对该张单独开线宽。
				bool forceComLineweight = false;
					// v4.12：页面设置内联——"有边距(居中)"模式下无副本时直接用源图出图，
					// 页面设置在出图会话内 entmod 完成（等效 COM 预处理，见附录 24 章）
					bool useAccoreSetup = accoreSetup && !hasCopy;
					bool canPlot = hasBox && (hasCopy || useAccoreSetup);

						PageSpec.Resolved ps = null; // v4.1：移到外部供质量核查使用
					string qualityPc3 = null;    // v4.15：含图片图纸的高清 pc3（COM 出图用；非空=跳过 accore）
					// v4.15：以下提到外层作用域——"COM 高清失败 → 回退常规出图"重试时要用同一套
					// 参数（设备/纸型/旋转/取消判定），否则重试会走错设置。
					FrameBox box = null;
					string pc3Name = null;
					string mediaName = null;
					bool landscape = false;
					// v4.12：取消判定同时包含"用户停止"与"单张转换超时"（超时=中止该张会话）
					Func<bool> plotCancel = delegate
					{
						if (_cancelRequested) return true;
						return convTimeoutSec > 0 && fileSw.Elapsed.TotalSeconds > convTimeoutSec;
					};
					// v4.19：单会话出图 —— 未命中缓存（无图框）的图纸不再等阶段1，
					// 直接在本会话里「识别→选纸→页面设置→导出」，每张少一次 accore 冷启。
					// 命中缓存的图纸仍走两段式（本来就只需出图那一次冷启）。
					// v4.19 修订十一（SECURELOAD 实测结论，2026-12-07）：合并会话要 (load) 3 个 lsp（≈45KB），
					//   把它们内联进 .scr 会卡在未闭合表达式上等输入 —— 本机 SECURELOAD=1 实测 145 秒/张、
					//   会话日志只解析到脚本的 ~11%（45,778B 只吃了约 4,900 字符）就再没动静。
					//   所以"目录不受信任"时**不启用合并会话**，回落两段式：识别内联（32KB，实测 6 秒/张）
					//   + 出图脚本（纯命令、不含 LISP）。这样既不 (load)、不弹框，也不会拖慢。
					bool mergedPlot = print != null && useAccoreSetup && marginMm > 0.0
						&& print.RasterImageDpi <= 0 && !hasBox
						&& !string.Equals(Environment.GetEnvironmentVariable("DWGTOPDF_SPLIT_SESSION"), "1", StringComparison.Ordinal)
						&& !string.Equals(Environment.GetEnvironmentVariable("DWGTOPDF_COM_SHADE"), "1", StringComparison.Ordinal)
						&& LispSafety.CanLoadFrom(MergedPlotSession.LspDir());
					if (mergedPlot)
					{
						try
						{
							var merged = new MergedPlotSession(accore);
							MergedPlotSession.Result mr = merged.Plot(src, pdfPath, PrintQuality.StandardPlotterName, ctb, marginMm, tmpDir,
								print.RecognizeBlockFrame ? "1" : "0", BuildExtraBlocksFlag(print.ExtraBlockNames),
								print.ShowLineWeight, _companyMode, plotCancel, print.QualityCheckLevel);
							if (mr.Ok && mr.Box != null)
							{
								box = mr.Box;
								if (!FrameValidator.IsAcceptable(box, out string mvWhy))
								{
									// 与阶段1 同一判定：图框不合格 → 判失败，不回退 COM（重试必然复现）
									_frameRejectedPaths.Add(src);
									try { if (File.Exists(pdfPath)) File.Delete(pdfPath); } catch { }
									ok = false;
									reason = "图框问题：未识别到正规图框（" + mvWhy + "）";
								}
								else
								{
									ps = PageSpec.Resolve(box.Width, box.Height, marginMm);
									landscape = box.Width >= box.Height;
									mediaName = ps.Media;
									if (!string.IsNullOrEmpty(mr.Media)
										&& !string.Equals(mr.Media, ps.Media, StringComparison.OrdinalIgnoreCase))
									{
										// v4.19 修订十二：只报"不一致 + 各自取值"，不解释内部由谁出图
										log.WriteLine("[提示] " + name + " —— 选纸判定不一致（记录按 " + ps.Media
											+ "，出图按 " + mr.Media + "）");
									}
									// 记录/日志要用 entry 里的图框尺寸与来源：本条来自会话内识别，回填成同结构
									entry = AddMergedCacheEntry(src, box) ?? entry;
									ok = true;
								}
							}
							else
							{
								ok = false;
								reason = mr.Reason;
							}
							// v4.19 修订十二：成功日志只写结果与耗时（原"单会话出图（识别+出图同一会话）"属实现细节）
							if (ok) log.WriteLine("[信息] " + name + " —— 已出图（"
								+ fileSw.Elapsed.TotalSeconds.ToString("0.0") + " 秒）");
						}
						catch (OperationCanceledException)
						{
							ok = false;
							timedOut = !_cancelRequested && convTimeoutSec > 0 && fileSw.Elapsed.TotalSeconds >= convTimeoutSec;
							reason = timedOut ? ("转换超过 " + convTimeoutSec + " 秒") : "已停止";
						}
					}
					else if (canPlot)
					{
						box = new FrameBox
						{
							MinX = entry.MinX,
							MinY = entry.MinY,
							MaxX = entry.MaxX,
							MaxY = entry.MaxY,
							Layer = entry.Source ?? "",
							Source = "cache",
							ImageCount = entry.ImageCount,   // v4.15：图片/嵌入对象/参考底图总数（日志用）
							// v4.15：真光栅 IMAGE 数 / 其中外部图缺失数——增强出图只对真光栅且无缺失图启用
							RasterCount = entry.RasterCount,
							RasterMissingCount = entry.RasterMissingCount,
							G76 = entry.G76,                 // v4.16：Model 布局着色打印组码 76（≥3 光栅模式 → 改走 COM）
						};
						ps = PageSpec.Resolve(box.Width, box.Height, marginMm);
						landscape = box.Width >= box.Height;
						pc3Name = PrintQuality.StandardPlotterName;
						mediaName = ps.Media;
						try
						{
							// v4.15：含光栅图片图纸 → 改用 COM（打印）路径 + 高清 pc3。
							// 实测依据（手册第26章）：accoreconsole 的 -EXPORT **不认设备/质量**
							// （改设备名、改 pc3、改 DefaultConfig 均无效，图片被压到 ~26-44dpi）；
							// 而 COM 路径认 pc3 的矢量/光栅质量（同一张图 2400/600 → 图片 ≈40dpi，
							// 4800/4800 → ≈161dpi，PDF 1877KB → 2949KB）。
							// v4.15 修订收紧（2026-09-16 全量 183 张实测教训，见手册第26章 十一）：
							//   ① 只认**真光栅 IMAGE 实体**——OLE 嵌入图片/参考底图不启用（全量里 35 张
							//      被判"含图片"，真含 IMAGE 的只有 8 张；其余白走 COM，单张最慢 932s）；
							//   ② 有"外部图缺失"的图纸**不启用**——实测这类图纸走 COM 打印会输出
							//      **空白页**（accoreconsole 正常），6 张 H77 双面胶即此类。
							if (PrintQuality.UseRasterBoost(box.RasterCount, box.RasterMissingCount, print.RasterImageDpi) && !NoComFallback)
							{
								string qWhy;
								qualityPc3 = RasterPlotterFactory.Ensure(print.RasterImageDpi, print.VectorQualityDpi, out qWhy);
								if (qualityPc3 == null && !_rasterBoostWarned)
								{
									_rasterBoostWarned = true;
									log.WriteLine("[提示] 高清打印配置生成失败（" + qWhy + "），含图片图纸按普通方式出图");
								}
							}
							// v4.16（2026-10-07，"打印发浅"缺口③）：着色打印=光栅模式（Model 布局组码 76≥3）
							// 的图纸原改走 COM —— accore 的 -EXPORT 不认布局组码 70 的 0x80(打印线宽)，
							// 其产物线条全是 hairline（视觉"发浅"）；COM 通道能同时写 0x80(线宽) 与
							// 76=0(按显示，防整页光栅)。
							//
							// v4.18 修订四（2026-12-05，用户决策：治本优先）：
							//   撤销 G76≥3 强制走 COM。理由：交互式 AutoCAD 的 COM PlotToFile 会把
							//   整页高分辨率光栅化，13 张 PISCES 图纸全部 20 秒超时退回、单批 363 秒；
							//   而 accore 通道的页面设置脚本（PlotSession.cs BuildPageSetupScript）本就
							//   含「76 有则替换、无则追加 → 置 0」修复，能矢量出图、不发浅、秒级完成。
							//   代价：accore 不认线宽位 0x80，这批图纸无线宽显示 —— 用户当前设置
							//   LineWeight=false（显示线宽关闭），实际无损失，故用户确认全走 accore。
							//   逃生口：环境变量 DWGTOPDF_COM_SHADE=1 可恢复旧行为（G76≥3 走 COM）。
							bool forceShadeCom = !NoComFallback
								&& Environment.GetEnvironmentVariable("DWGTOPDF_COM_SHADE") == "1";
							// 判定用识别阶段回读的 box.G76（Model 布局组码 76=着色打印）。
							// 阈值取 **≥3** 有实测依据（探针 7807758 逐值扫描 + 52 张语料）：
							//   76=0 → 矢量 1.9MB / 13,111 描边（与 76=1 **指标完全相同**，含 6.000pt 真实线宽）
							//   76=2 → 全矢量 9.1MB（非光栅，不判）
							//   76=3 → 内容流仅 4,346B + 20 块大光栅（整页光栅化）
							//   76=4 → 整页高分辨率位图
							// 真光栅且无缺图的图纸已由上面的 UseRasterBoost 覆盖；缺外部图的图纸
							// 排除（v4.15：COM 会输出空白页）。
							if (qualityPc3 != null)
							{
								ok = false;                     // 不跑 accore，直接走下方 COM 分支（带高清 pc3）
								reason = "含光栅图片：改用 COM 高清出图";
							}
							else if (box.G76 >= 3 && forceShadeCom)
							{
								ok = false;                     // 逃生口：改走下方 COM 分支（标准 pc3）
								reason = "布局着色打印=" + ShadePlotName(box.G76) + "(组码 76=" + box.G76 + ")：按 DWGTOPDF_COM_SHADE=1 改用 COM 出图";
								forceComLineweight = true;
								if (!_imageComLogged)
								{
									_imageComLogged = true;
									log.WriteLine("[信息] 布局着色打印=" + ShadePlotName(box.G76) + "(组码 76=" + box.G76 + ")的图纸按 DWGTOPDF_COM_SHADE=1 改用 COM 出图");
								}
							}
							else
							{
								// v4.18 修订四：G76≥3 也走 accore（脚本内置 76→0 矢量），不再强制 COM。
								// 上面的 forceShadeCom（DWGTOPDF_COM_SHADE=1）分支才是旧 COM 行为逃生口。
								if (box.G76 >= 3 && !_imageComLogged)
								{
									_imageComLogged = true;
									log.WriteLine("[信息] 布局着色打印=" + ShadePlotName(box.G76) + "(组码 76=" + box.G76 + ")的图纸改走 accore 快速出图（76→0 矢量，避免 COM 整页光栅化超时）");
								}
								// v4.16（2026-10-07，安全修复）：出图输入统一取 plotDwg（有副本用副本、无副本用源图）。
							// 注意：**不要**写成无条件 copyPath —— "页面设置内联"（默认）模式下 copies 为空字典，
							// copyPath 为 null，会把 null 交给 accoreconsole 让每张图都失败并回退 COM。
							// 关于源图写回：TRAE 实测更正（handoff §11.2）——此前报"3 张被改写"有误，
							// 真实只有 7633639 一张（其基线文件本身不是原件哈希），且已用
							// `E:\钉钉下载\DWG` 原件恢复，现 8/8 与原件逐字节一致。
							// accore 会话的 QUIT 应答已改为 Y（放弃修改，见 PlotSession.BuildScript），
							// 源图只被读取；每次转换后仍以 `Get-FileHash -Algorithm MD5` 复核。
							ok = plotter.Plot(plotDwg, pdfPath, box, pc3Name, mediaName, landscape, ctb, marginMm, tmpDir, out reason, plotCancel, useAccoreSetup ? ps : null, print.ShowLineWeight, print.QualityCheckLevel);
							}
						}
						catch (OperationCanceledException)
						{
							ok = false;
							timedOut = !_cancelRequested && convTimeoutSec > 0 && fileSw.Elapsed.TotalSeconds >= convTimeoutSec;
							reason = timedOut ? ("转换超过 " + convTimeoutSec + " 秒") : "已停止";
						}
					}
					else
					{
						reason = hasBox ? "无预处理副本" : "无图框数据";
					}
						// v4.3：质量审查多元化 —— 不仅文件大小，PDF 页尺寸/MediaBox/内容流字节数综合判定
						// 防止 acoreconsole 静默产出"大小达标但内容全空"的 PDF
						// settings 的 QualityMinFileSizeBytes 替代之前的纸型估算硬编码
						// v4.19：三档质检（0=关 1=低 2=高）。关档连 5KB 闸门一起关，出图后不读 PDF。
						if (ok && print.QualityCheckLevel > 0 && File.Exists(pdfPath))
						{
							if (!PdfContentCheck.CheckLevel(pdfPath, ps.PaperLong, ps.PaperShort, print.QualityCheckLevel, out string qcReason, print.QualityMinFileSizeBytes))
							{
								log.WriteLine("[信息] " + name + " —— 质量核查: " + qcReason + "，回退 COM");
								try { File.Delete(pdfPath); } catch { }
								ok = false;
								reason = qcReason;
							}
						}

					// v4.18 修订三：accore 会话超时统一由 ReportTimeoutReturn() 处理（COM 超时见下方）。
				if (timedOut) { ReportTimeoutReturn(); continue; }
				if (!ok)
					{
						if (_cancelRequested)   // 用户停止：按取消处理，不再回退 COM
						{
							log.WriteLine("[取消] " + name + " —— 用户停止");
							progress.Report(new ProgressUpdate { Index = idx, Total = total, FileName = src, Status = ItemStatus.Cancelled, Phase = RunPhase.Plot, Note = "已停止" });
							// v4.5：登记转换结果（日志失败分类数据源）
							AddRecord(new ConvertRecord { Index = idx, DwgPath = src, Status = ItemStatus.Cancelled, Reason = "已停止", Seconds = fileSw.Elapsed.TotalSeconds });
							continue;
						}
						// v4.19 修订：图框问题必须与阶段1 同一判定——判失败、绝不回退 COM。
						// 漏这个闸门的后果（全量 171 张实测）：会话内识别判「图框问题」的图纸仍被拖去 COM，
						// 单张耗时 70s（COM 页面设置 48~51s + 等 PDF 落盘 56~58s），还会把「模型空间并排多图」
						// 误出一张 4A0（1682×2378mm）巨幅 PDF 当成功——H77 组因此 +415%。
						bool frameRejected = _frameRejectedPaths.Contains(src);
						if (NoComFallback || frameRejected)      // v3.2 自测跳过 COM 兜底；图框问题同样不回退
						{
							log.WriteLine("[信息] " + name + " —— Core Console 出图失败(" + reason + ")，"
								+ (frameRejected ? "图框问题判失败、不回退 COM（重试必然复现）" : "自测模式跳过 COM 兜底"));
						}
						else
						{
							if (qualityPc3 != null)
							{
								if (!_rasterBoostLogged)
								{
									_rasterBoostLogged = true;
									log.WriteLine("[信息] 含光栅图片(IMAGE)图纸改用 COM 高清打印配置（光栅图像质量 "
										+ print.RasterImageDpi + "dpi / 矢量质量 " + PrintQuality.ResolveVectorDpi(print.RasterImageDpi, print.VectorQualityDpi) + "dpi）出图；accoreconsole 的 -EXPORT 不认打印质量，故走 COM（更慢但清晰）");
								}
								log.WriteLine("[信息] " + name + " —— 含光栅图片，改用 COM 高清出图");
							}
							else
							{
								log.WriteLine("[信息] " + name + " —— Core Console 出图失败(" + reason + ")，回退 COM");
							}
							// v4.15：把识别缓存的图框范围传给 COM，跳过"逐实体遍历求范围"（10 万实体约 390 秒）
							double[] comLl = (entry != null) ? new[] { entry.MinX, entry.MinY } : null;
							double[] comUr = (entry != null) ? new[] { entry.MaxX, entry.MaxY } : null;
							// 诊断开关（默认关闭，不影响生产）：DWGTOPDF_COM_NOEXT=1 → 不传识别缓存范围，
							// 让 COM 自行遍历求范围（用于判断"缓存范围"是否为空白 PDF 的根因）
							if (Environment.GetEnvironmentVariable("DWGTOPDF_COM_NOEXT") == "1") { comLl = null; comUr = null; }
							// 诊断开关：DWGTOPDF_COM_PLOTTER=<设备名> → 覆盖 COM 出图设备（用于判断高清 pc3 是否为根因）
							string comPlotter = qualityPc3;
							string plotterOvr = Environment.GetEnvironmentVariable("DWGTOPDF_COM_PLOTTER");
							if (!string.IsNullOrWhiteSpace(plotterOvr)) comPlotter = plotterOvr;
							// v4.16：含图片/嵌入对象的图纸强制开线宽（用副本对象，绝不改共享的 print）
							DwgToPdf.Batch.PrintOptions comPrint = print;
							if (forceComLineweight && print != null && !print.ShowLineWeight)
							{
								comPrint = print.Clone();
								comPrint.ShowLineWeight = true;
							}
							bool instanceKilled;
							ok = FallbackComPersistent(ref fallbackConv, src, pdfPath, log, tight, comPrint, comPlotter, comLl, comUr, convTimeoutSec, out reason, out instanceKilled);
							if (instanceKilled)
							{
								// v4.18 修订四：硬停已结束工具自启实例 → 丢弃该实例引用，
								// 下一张图会重建（热备池：其余 worker 的实例仍在，可继续接图）。
								// v4.19 修订十：自愈层可能已判定实例失联并置空，这里必须判空（否则 NRE 被外层 catch 吞成"失败"）
								if (fallbackConv != null) { try { fallbackConv.Shutdown(); } catch { } }
								fallbackConv = null;
								timedOut = true;
								ReportTimeoutReturn();
								continue;
							}
							// v4.18 修订三（协作式超时兜底）：附加用户实例时不杀进程，返回后按单张累计耗时判定。
							if (!_cancelRequested && convTimeoutSec > 0 && fileSw.Elapsed.TotalSeconds > convTimeoutSec)
							{
								timedOut = true;
								ReportTimeoutReturn();
								continue;
							}
							// v4.15 安全网：COM 高清出图未成功（含"产出空白页"）→ 回退常规出图通道重试，
							// 保证"高清功能"绝不导致漏图。实测触发场景：图纸的光栅图片引用了**缺失的外部文件**
							// 时 COM 打印输出空页（accoreconsole 的 -EXPORT 正常，见手册第26章 十一）。
							if (!ok && qualityPc3 != null && !_cancelRequested)
							{
								log.WriteLine("[信息] " + name + " —— COM 高清出图未成功（" + reason + "），回退常规出图重试");
								try { if (File.Exists(pdfPath)) File.Delete(pdfPath); } catch { }
								// v4.16（2026-10-07，安全修复）：出图输入统一取 plotDwg（有副本用副本、无副本用源图）。
							// 注意：**不要**写成无条件 copyPath —— "页面设置内联"（默认）模式下 copies 为空字典，
							// copyPath 为 null，会把 null 交给 accoreconsole 让每张图都失败并回退 COM。
							// 关于源图写回：TRAE 实测更正（handoff §11.2）——此前报"3 张被改写"有误，
							// 真实只有 7633639 一张（其基线文件本身不是原件哈希），且已用
							// `E:\钉钉下载\DWG` 原件恢复，现 8/8 与原件逐字节一致。
							// accore 会话的 QUIT 应答已改为 Y（放弃修改，见 PlotSession.BuildScript），
							// 源图只被读取；每次转换后仍以 `Get-FileHash -Algorithm MD5` 复核。
							ok = plotter.Plot(plotDwg, pdfPath, box, pc3Name, mediaName, landscape, ctb, marginMm, tmpDir, out reason, plotCancel, useAccoreSetup ? ps : null, print.ShowLineWeight, print.QualityCheckLevel);
							}
							// v4.15 修订：COM 兜底也失败时，再给常规通道一次机会——accore 失败常为**瞬态**
							// （"未能找到路径中的某个部分"：全量 183 张/公司版 40 张批量下偶发，隔离复跑即消失，
							//   v4.12 时代亦有记录）。重试一次可挽回这类漏图（实测公司版 4 张按摩气袋）。
							if (!ok && qualityPc3 == null && box != null && !_cancelRequested)
							{
								log.WriteLine("[信息] " + name + " —— COM 兜底亦失败（" + reason + "），重试常规通道一次");
								try { if (File.Exists(pdfPath)) File.Delete(pdfPath); } catch { }
								// v4.16（2026-10-07，安全修复）：出图输入统一取 plotDwg（有副本用副本、无副本用源图）。
							// 注意：**不要**写成无条件 copyPath —— "页面设置内联"（默认）模式下 copies 为空字典，
							// copyPath 为 null，会把 null 交给 accoreconsole 让每张图都失败并回退 COM。
							// 关于源图写回：TRAE 实测更正（handoff §11.2）——此前报"3 张被改写"有误，
							// 真实只有 7633639 一张（其基线文件本身不是原件哈希），且已用
							// `E:\钉钉下载\DWG` 原件恢复，现 8/8 与原件逐字节一致。
							// accore 会话的 QUIT 应答已改为 Y（放弃修改，见 PlotSession.BuildScript），
							// 源图只被读取；每次转换后仍以 `Get-FileHash -Algorithm MD5` 复核。
							ok = plotter.Plot(plotDwg, pdfPath, box, pc3Name, mediaName, landscape, ctb, marginMm, tmpDir, out reason, plotCancel, useAccoreSetup ? ps : null, print.ShowLineWeight, print.QualityCheckLevel);
							}
							// v4.3：COM 兜底后也用多元化质量审查（文件大小 + MediaBox + 内容流）
							// v4.6：ps 可能为 null（无图框/无副本的文件走 COM 兜底成功时）——
							// 此时无纸型可比对，跳过质量核查直接采用 COM 结果（此前此处 NRE 被
							// 外层 catch 误判为转换失败）
							if (ok && ps != null && print.QualityCheckLevel > 0 && File.Exists(pdfPath))
							{
								if (!PdfContentCheck.CheckLevel(pdfPath, ps.PaperLong, ps.PaperShort, print.QualityCheckLevel, out string qcReason2, print.QualityMinFileSizeBytes))
								{
									log.WriteLine("[失败] " + name + " —— 质量核查(COM兜底后): " + qcReason2);
									try { File.Delete(pdfPath); } catch { }
									ok = false;
									reason = qcReason2;
								}
							}
						}
					}

					if (ok)
					{
						Interlocked.Increment(ref stat[0]);
						log.WriteLine("[成功] " + name);
					}
					else
					{
						Interlocked.Increment(ref stat[1]);
						log.WriteLine("[失败] " + name + " —— " + reason);
					}
					int dn = Interlocked.Increment(ref booted[0]);
					progress.Report(new ProgressUpdate
					{
						Index = idx,
						Total = total,
						FileName = src,
						Status = ok ? ItemStatus.Success : ItemStatus.Failed,
						Phase = RunPhase.Plot,
						Note = ok ? ("出图 " + dn + "/" + total) : ("出图 " + dn + "/" + total + "（失败：" + reason + "）")
					});
					// v4.5：登记转换结果（日志失败分类数据源）
					AddRecord(new ConvertRecord
					{
						Index = idx,
						DwgPath = src,
						Status = ok ? ItemStatus.Success : ItemStatus.Failed,
						Reason = ok ? "" : reason,
						FrameW = (hasBox && entry != null) ? (entry.MaxX - entry.MinX) : 0,
						FrameH = (hasBox && entry != null) ? (entry.MaxY - entry.MinY) : 0,
						FrameSource = (hasBox && entry != null) ? (entry.Source ?? "") : "",
						PaperLong = ps != null ? ps.PaperLong : 0,
						PaperShort = ps != null ? ps.PaperShort : 0,
						Seconds = fileSw.Elapsed.TotalSeconds,
						// v4.11：失败也记录期望路径——收尾"迟到 PDF 复核"需要它改判假失败
						PdfPath = pdfPath,
					});
				}
				catch (Exception ex)
				{
					if (_cancelRequested)
					{
						log.WriteLine("[取消] " + name + " —— 用户停止");
						progress.Report(new ProgressUpdate { Index = idx, Total = total, FileName = src, Status = ItemStatus.Cancelled, Phase = RunPhase.Plot, Note = "已停止" });
						AddRecord(new ConvertRecord { Index = idx, DwgPath = src ?? files[idx], Status = ItemStatus.Cancelled, Reason = "已停止", Seconds = fileSw.Elapsed.TotalSeconds });
					}
					else if (convTimeoutSec > 0 && fileSw.Elapsed.TotalSeconds >= convTimeoutSec) { ReportTimeoutReturn(); }
					else
					{
						log.WriteLine("[失败] " + name + " —— " + ex.Message);
						Interlocked.Increment(ref stat[1]);
						progress.Report(new ProgressUpdate { Index = idx, Total = total, FileName = src, Status = ItemStatus.Failed, Phase = RunPhase.Plot, Note = ex.Message });
						AddRecord(new ConvertRecord { Index = idx, DwgPath = src ?? files[idx], Status = ItemStatus.Failed, Reason = ex.Message, Seconds = fileSw.Elapsed.TotalSeconds });
					}
				}
				finally
				{
					// v4.12：长时转换提醒已删除（原 v4.8 需求③ 的 slowTimer 释放逻辑一并移除）
				}
			}
			finally
			{
				// v4.19 修订版（动态并发）：成功 / 失败 / 跳过 / 取消，任何出口都必须归还槽位，
				// 否则占用不释放会把其他 worker 永久堵死（表现为批量卡在中途不动）。
				if (plotGate != null) plotGate.Release(slotWeight);
			}
		}
		// v3.4：worker 收尾统一关闭兜底复用实例（避免每文件冷启动；仅关工具自启实例）
		if (fallbackConv != null && fallbackConv.OwnsInstance)
		{
			try { fallbackConv.Shutdown(); } catch { }
		}
	}

	/// <summary>v3.4：COM 出图兜底（实例跨文件复用 + 并发限流）。
	/// 此前每文件新建→转换→关闭，35 张兜底 = 35 次 AutoCAD 冷启动（每次 15~40s）；
	/// 且无并发限制，8 个出图线程可能同时拉起 8 个完整 AutoCAD 导致资源耗尽、进度卡死。
	/// 现在：同一 worker 线程内的兜底复用同一实例（懒加载），线程收尾统一 Shutdown；
	/// 全工具同时最多 FallbackMax=4 个 COM 转换（含实例创建）。停止时实例被强杀，
	/// COM 调用快速抛 RPC 错误失败返回。</summary>
	private bool FallbackComPersistent(ref CadConverter conv, string dwg, string pdf, LogWriter log, bool tight, PrintOptions print, string plotterOverride,
		double[] knownLl, double[] knownUr, int timeoutSec, out string reason, out bool instanceKilled)
	{
		reason = "";
		instanceKilled = false;
		// v4.19 修订十：本批已熔断 → 直接按失败返回，让上层走 accore 重试，绝不逐张重演 COM。
		if (_comCircuit.Disabled)
		{
			reason = "本批已停用 COM 兜底（自动修复未成功），按 accoreconsole 结果判失败";
			return false;
		}
		bool gateEntered = false;
		try
		{
			// 限流等待（可中断）：用户停止时不再等待槽位
			while (!_fallbackGate.Wait(200))
			{
				if (_cancelRequested) { reason = "已停止"; return false; }
			}
			gateEntered = true;
			if (_cancelRequested) { reason = "已停止"; return false; }
			OleMsgFilter.Install();

			// v4.19 修订十：创建实例失败先自愈（/regserver → 启动并附加），成功则继续，不再把文件判死。
			if (!EnsureCadConverter(ref conv, log, out string ensureWhy))
			{
				reason = ensureWhy;
				return false;
			}

			for (int attempt = 1; attempt <= 2; attempt++)
			{
				var c = conv;   // ref 参数不能在 lambda 中捕获，取局部变量
				CadResult r;
				if (timeoutSec > 0 && c.OwnsInstance)
				{
					// v4.18 修订四（2026-12-05，用户决策：超时硬停 + 只对工具自启实例）：
					//   COM 的 PlotToFile 是同步阻塞调用，协作式超时（返回后判定）无法中止正在光栅化的图纸。
					//   把转换投递到线程池，主线程按 timeoutSec 等待；超时则结束该 worker 自启的 acad 实例
					//   （校验 PID 归属 + 进程名，绝不碰用户实例），阻塞中的 COM 调用随之抛 RPC 错误返回。
					//   附加到用户实例（OwnsInstance=false）时不走此路径，保持协作式，绝不误杀用户 AutoCAD。
					var task = System.Threading.Tasks.Task.Run(() => c.Convert(dwg, pdf,
						msg => { try { log?.WriteLine("[COM] " + System.IO.Path.GetFileName(dwg) + " " + msg); } catch { } },
						tight, print,
						string.IsNullOrEmpty(plotterOverride) ? PrintQuality.StandardPlotterName : plotterOverride,
						knownLl, knownUr));
					if (!task.Wait(timeoutSec * 1000))
					{
						int killed = c.KillOwnedInstanceOnTimeout();
						instanceKilled = killed > 0;
						// 即便 Kill 返回 0（进程已退出），也按超时处理：丢弃本次调用结果。
						reason = "转换超时（>" + timeoutSec + " 秒），已中止当前图纸"
							+ (instanceKilled ? "（已结束工具自启实例）" : "");
						log?.WriteLine("[警告] " + System.IO.Path.GetFileName(dwg) + " —— " + reason);
						try { task.Wait(5000); } catch { }   // 给被杀实例的 COM 调用一点收尾时间，避免残留线程
						// 超时不算「通道坏了」（大图/高清本就慢），由调用方按超时退回；实例由调用方收尾丢弃。
						return false;
					}
					r = task.Result;
				}
				else
				{
					r = c.Convert(dwg, pdf,
						msg => { try { log?.WriteLine("[COM] " + System.IO.Path.GetFileName(dwg) + " " + msg); } catch { } },
						tight, print,
						string.IsNullOrEmpty(plotterOverride) ? PrintQuality.StandardPlotterName : plotterOverride,
						knownLl, knownUr);
				}
				if (r.Ok)
				{
					reason = "";
					_comCircuit.RecordSuccess();
					return true;
				}
				reason = r.Message ?? "COM 转换失败";

				// v4.19 修订十：实例失联（RPC 服务器不可用 / 服务器执行失败）→ 丢弃重建，重试一次。
				// 同事现场就是这么被拖慢的：实例死了以后每张图都在死实例上超时 + 重试。
				ComFault fault = ComRepair.ClassifyText(reason);
				bool deadInstance = fault == ComFault.RpcUnavailable || ComRepair.IsRegistrationFault(fault);
				if (!deadInstance) return false;
				DiscardConverter(ref conv, log);
				bool justDisabled = _comCircuit.RecordFailure();
				if (justDisabled)
					log?.WriteLine("[自愈] COM 兜底连续失败，本批后续图纸停用 COM 兜底（只走 accoreconsole），避免每张白等。触发原因：" + reason);
				if (attempt >= 2 || _comCircuit.Disabled) return false;
				log?.WriteLine("[自愈] " + System.IO.Path.GetFileName(dwg) + " —— " + ComRepair.Name(fault)
					+ "，已丢弃该实例并重建后重试本图");
				if (!EnsureCadConverter(ref conv, log, out string retryWhy))
				{
					reason = retryWhy;
					return false;
				}
			}
			return false;
		}
		catch (Exception ex)
		{
			// 停止时实例被强杀 → COM 调用抛 RPC/对象断开错误，按失败返回即可
			reason = ex.Message;
			return false;
		}
		finally
		{
			if (gateEntered) try { _fallbackGate.Release(); } catch { }
		}
	}

	/// <summary>v4.19 修订十：拿到可用的 COM 转换器（含自愈）。
	/// 创建失败时按故障类型自动修复（/regserver → 启动一次 AutoCAD 并 ROT 附加），
	/// 每批最多一次；修复不成则记一次熔断失败并返回可读原因（含注册表现状，便于同事远端排查）。</summary>
	private bool EnsureCadConverter(ref CadConverter conv, LogWriter log, out string why)
	{
		why = "";
		if (conv != null) return true;
		try
		{
			conv = new CadConverter();
			return true;
		}
		catch (Exception exCreate)
		{
			ComFault fault = ComRepair.Classify(exCreate);
			log?.WriteLine("[自愈] AutoCAD COM 启动失败（" + ComRepair.Name(fault) + "），先尝试自动修复，不再直接判失败");
			RepairOutcome outcome = ComRepair.TryRepair(fault, msg => { try { log?.WriteLine(msg); } catch { } });
			if (outcome.Repaired)
			{
				try
				{
					conv = outcome.AttachedApp != null
						? CadConverter.AttachOwned(outcome.AttachedApp, outcome.OwnedPids)
						: new CadConverter();
					log?.WriteLine("[自愈] " + outcome.ShortReason + "，继续出图");
					return true;
				}
				catch (Exception exRetry)
				{
					why = "自动修复后仍无法创建 AutoCAD 实例：" + exRetry.Message
						+ "（自愈记录：" + outcome.ShortReason + "）";
				}
			}
			else
			{
				why = "AutoCAD 启动失败，自动修复未成功：" + outcome.ShortReason;
			}
			bool justDisabled = _comCircuit.RecordFailure();
			if (justDisabled)
				log?.WriteLine("[自愈] COM 兜底连续失败，本批后续图纸停用 COM 兜底（只走 accoreconsole），避免每张白等一分钟。");
			try { why += "\n注册表现状：\n" + ComRepair.Diagnose(); } catch { }
			return false;
		}
	}

	/// <summary>v4.19 修订十：丢弃不可信的 COM 实例（失联/超时/注册异常），下一张重新创建。</summary>
	private static void DiscardConverter(ref CadConverter conv, LogWriter log)
	{
		if (conv == null) return;
		try { conv.Shutdown(); }
		catch (Exception ex) { try { log?.WriteLine("[自愈] 关闭旧实例失败（忽略）：" + ex.Message); } catch { } }
		conv = null;
	}

	/// <summary>整批回退 COM（accoreconsole 不可用）。批次/线程编排等同 v2.3.1，WorkerLoop 为 v2.3.1 原逻辑。</summary>
	private void RunComOnly(List<string> files, int total, string outputFolder, int workerCount,
		IProgress<ProgressUpdate> progress, int[] booted, int[] stat, LogWriter log, bool tight, PrintOptions print, string commonRoot)
	{
		int[] next = new int[1];
		List<Thread> list = new List<Thread>(workerCount);
		for (int i = 0; i < workerCount; i++)
		{
			int wi = i;
			Thread thread = new Thread((ThreadStart)delegate
			{
				WorkerLoop(wi, next, files, total, outputFolder, progress, booted, stat, log, tight, print, commonRoot);
			});
			thread.SetApartmentState(ApartmentState.STA);
			thread.IsBackground = true;
			list.Add(thread);
		}
		for (int i = 0; i < list.Count; i++)
		{
			if (i > 0)
			{
				Thread.Sleep(3500); // COM 实例冷启动慢，沿用 v2.3.1 错开
			}
			list[i].Start();
		}
		foreach (Thread item in list)
		{
			item.Join();
		}
	}

	private void WorkerLoop(int wi, int[] next, List<string> files, int total, string outputFolder, IProgress<ProgressUpdate> progress, int[] booted, int[] stat, LogWriter log, bool tight, PrintOptions print, string commonRoot)
	{
		OleMsgFilter.Install();
		CadConverter cadConverter = null;
		// v4.5：PDF 输出结构（true=全部放 PDF文件\ 根下；false=按原文件夹结构）
		bool flatOutput = print != null && print.FlatOutput;
		try
		{
			// v2.2 优化：检测到已运行的 AutoCAD 时，仅第一个 worker(wi==0) 优先附加，
			// 其余 worker 仍启动独立的 AutoCAD 实例，避免多个 worker 抢用同一实例。
			// 附加可绕过 COM 类工厂，规避 80040154 启动失败（详见《AutoCAD连接失败问题报告》）。
			if (wi == 0 && ComStarter.TryGetRunningInstance(out object runningApp))
			{
				cadConverter = CadConverter.Attach(runningApp);
				log.WriteLine("[信息] 检测到已运行的 AutoCAD，worker 0 优先附加该实例。");
			}
			else
			{
				// v4.19 修订十：整批 COM 模式下创建失败也要先自愈，不能一个 worker 挂掉就整批不出图
				if (!EnsureCadConverter(ref cadConverter, log, out string ensureWhy))
					throw new InvalidOperationException(ensureWhy);
			}
			int num = Interlocked.Increment(ref booted[0]);
			progress.Report(new ProgressUpdate
			{
				Index = 0,
				Total = 0,
				FileName = "",
				Status = ItemStatus.Running,
				Booting = true,
				Phase = RunPhase.Plot,
				Note = "正在启动 AutoCAD 实例 " + num + " …"
			});
		}
		catch (Exception ex)
		{
			log.WriteLine("[失败] worker" + wi + " —— AutoCAD 启动失败：" + ex.Message);
			return;
		}
		try
		{
			while (true)
			{
				if (_cancelRequested) break;
				int item2 = Interlocked.Increment(ref next[0]) - 1;
				if (item2 >= total) break;
				if (_cancelRequested)
				{
					string fileNameWithoutExtension2 = Path.GetFileNameWithoutExtension(files[item2]);
					log.WriteLine("[取消] " + fileNameWithoutExtension2 + " —— 用户停止");
					progress.Report(new ProgressUpdate
					{
						Index = item2,
						Total = total,
						FileName = files[item2],
						Status = ItemStatus.Cancelled,
						Phase = RunPhase.Plot,
						Note = "已停止"
					});
					// v4.5：登记转换结果（日志失败分类数据源）
					AddRecord(new ConvertRecord { Index = item2, DwgPath = files[item2], Status = ItemStatus.Cancelled, Reason = "已停止" });
					continue;
				}
				string text = null;
				string fileNameWithoutExtension3 = null;
				var fileSw = System.Diagnostics.Stopwatch.StartNew();
				int convTimeoutSec = (print != null && !print.IgnoreSizeTimeLimits) ? print.ConvertTimeoutSeconds : 0;
				try
				{
					text = files[item2];
					fileNameWithoutExtension3 = Path.GetFileNameWithoutExtension(text);
					// v3.9.1/v4.5：PDF 输出目录——按原文件夹结构，或全部放 PDF文件\ 根下（用户可选）
					string subDir2 = flatOutput ? "" : GetRelativeSubDir(text, commonRoot);
					string pdfDir2 = string.IsNullOrEmpty(subDir2) ? Path.Combine(outputFolder, _pdfSubFolder) : Path.Combine(outputFolder, _pdfSubFolder, subDir2);
					// v4.5：扁平模式下同名文件用工作名（子目录标识_基名）避免并发出图相互覆盖；
					// 默认结构模式保持纯基名（各子目录物理隔离无冲突，与旧版输出名一致）
					string pdfPath = UniquePdfPath(pdfDir2, flatOutput ? WorkBaseName(text, fileNameWithoutExtension3) : fileNameWithoutExtension3);
					progress.Report(new ProgressUpdate
					{
						Index = item2,
						Total = total,
						FileName = text,
						Status = ItemStatus.Running,
						Phase = RunPhase.Plot,
						Note = ""
					});
					CadResult cadResult = cadConverter.Convert(text, pdfPath, delegate
					{
					}, tight, print, PrintQuality.StandardPlotterName);
					// v4.18 修订三：整批 COM 直出通道同样纳入协作式超时（不中断 AutoCAD，返回后按累计耗时判定）
					if (!_cancelRequested && convTimeoutSec > 0 && fileSw.Elapsed.TotalSeconds > convTimeoutSec)
					{
						string note = "转换超时（>" + convTimeoutSec + " 秒），已退回待处理";
						log.WriteLine("[待转换] " + fileNameWithoutExtension3 + " —— " + note);
						BgLogger.LogReturned(text, convTimeoutSec);
						try { if (File.Exists(pdfPath)) File.Delete(pdfPath); } catch { }
						progress.Report(new ProgressUpdate { Index = item2, Total = total, FileName = text, Status = ItemStatus.Pending, Phase = RunPhase.Plot, Note = note });
						continue;
					}
					if (cadResult.Ok)
					{
						Interlocked.Increment(ref stat[0]);
						log.WriteLine("[成功] " + fileNameWithoutExtension3);
					}
					else
					{
						Interlocked.Increment(ref stat[1]);
						log.WriteLine("[失败] " + fileNameWithoutExtension3 + " —— " + cadResult.Message);
					}
					// v4.5：登记转换结果（COM 直出路径，无图框/纸型数据）
					AddRecord(new ConvertRecord
					{
						Index = item2,
						DwgPath = text,
						Status = cadResult.Ok ? ItemStatus.Success : ItemStatus.Failed,
						Reason = cadResult.Ok ? "" : (cadResult.Message ?? "COM 转换失败"),
						// v4.11：失败也记录期望路径——收尾"迟到 PDF 复核"需要它改判假失败
						PdfPath = pdfPath,
					});
					progress.Report(new ProgressUpdate
					{
						Index = item2,
						Total = total,
						FileName = text,
						Status = (cadResult.Ok ? ItemStatus.Success : ItemStatus.Failed),
						Phase = RunPhase.Plot,
						Note = cadResult.Message
					});
				}
				catch (Exception ex)
				{
					log.WriteLine("[失败] " + fileNameWithoutExtension3 + " —— " + ex.Message);
					Interlocked.Increment(ref stat[1]);
					progress.Report(new ProgressUpdate
					{
						Index = item2,
						Total = total,
						FileName = text,
						Status = ItemStatus.Failed,
						Phase = RunPhase.Plot,
						Note = ex.Message
					});
					AddRecord(new ConvertRecord { Index = item2, DwgPath = text ?? files[item2], Status = ItemStatus.Failed, Reason = ex.Message });
				}
				finally
				{
					// v4.12：长时转换提醒已删除（原 v4.8 需求③ 的 slowTimer2 释放逻辑一并移除）
				}
			}
		}
		finally
		{
			// v2.3：仅关闭本工具启动的 AutoCAD 实例；附加的用户已开实例不关。
			if (cadConverter != null && cadConverter.OwnsInstance)
			{
				try { cadConverter.Shutdown(); } catch { }
			}
		}
	}
}
