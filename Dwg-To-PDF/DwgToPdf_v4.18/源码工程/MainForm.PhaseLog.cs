using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DwgToPdf.Batch;

// v4.6：从 MainForm.cs 拆分出阶段条与日志面板辅助方法（纯移动，不改逻辑）：
// IndexOfPhase / UpdatePhaseProgress / UpdateTotalProgress / SetPhaseBarIdle
// / AdvancePhase / ResetPhaseBar / SetPhaseBarDone / AppendLog
// v4.17：OpenLogFolder 已删除（输出文件夹不再写日志文件，无 logs\ 目录可打开）
internal sealed partial class MainForm
{
	// ================= v3.9（双进度条）：总进度 / 阶段进度辅助 =================
	/// <summary>阶段在 PhaseOrder 中的下标；不在 4 段序列（含 Done）返回 -1。
	/// v4.18 修订一：先经 MapPhase 归一——引擎的 PageSetup 归入「出图」，
	/// 因此这里不会返回"页面设置"那一格（该格已从界面移除）。</summary>
	private static int IndexOfPhase(RunPhase phase)
	{
		RunPhase mapped = MapPhase(phase);
		for (int i = 0; i < PhaseOrder.Length; i++)
			if (PhaseOrder[i] == mapped) return i;
		return -1;
	}

	/// <summary>不做映射的原始下标（仅用于判断"引擎报告的某个阶段是否真的被跳过"）。</summary>
	private static int IndexOfRawPhase(RunPhase phase)
	{
		for (int i = 0; i < PhaseOrder.Length; i++)
			if (PhaseOrder[i] == phase) return i;
		return -1;
	}

	/// <summary>阶段内进度：更新 _phaseDonePct[阶段]=done/total（只增不减，重试轮不回跳），
	/// 刷新阶段进度条与总进度条。</summary>
	private void UpdatePhaseProgress(RunPhase phase, int done, int total)
	{
		int i = IndexOfPhase(phase);
		if (i < 0 || total <= 0) return;
		double pct = Math.Max(0, Math.Min(1.0, (double)done / total));
		if (pct > _phaseDonePct[i]) _phaseDonePct[i] = pct;
		_progressPhase.Value = (int)(_progressPhase.Maximum * pct);
		// 有确定的 x/y 了：从 marquee（不确定进度）切回百分比填充
		if (_progressTotal != null && _progressTotal.IsMarquee) _progressTotal.IsMarquee = false;
		UpdateTotalProgress();
	}

	/// <summary>总进度：按阶段累计权重 + 当前阶段内的文件比例。
	/// 【v4.18 修订一】权重按 4 段重排：准备 10 / 图框识别 25 / 出图 60 / 收尾 5。
	/// 原 5 段里"页面设置"独占 30，但它默认路径上是空转——30% 的进度对应零工作量，
	/// 导致进度条长时间停在同一处。并入出图后权重与真实耗时占比一致。
	/// 另：权重是方法内的常量表达式，不依赖任何静态数组（v4.18 曾因静态数组运行期被改写
	/// 导致总进度第一阶段即 100%，改为内联常量后彻底规避）。</summary>
	private void UpdateTotalProgress()
	{
		int idx = IndexOfPhase(_currentPhase);
		double pct;
		if (_currentPhase == RunPhase.Done) pct = 1.0;
		else if (idx < 0) pct = 0.0;
		else
		{
			int basePct, width;
			switch (idx)
			{
				case 0: basePct = 0; width = 10; break;    // 准备
				case 1: basePct = 10; width = 25; break;   // 图框识别
				case 2: basePct = 35; width = 60; break;   // 出图（含页面设置内联 / 贴边预处理）
				default: basePct = 95; width = 5; break;   // 收尾
			}
			double within = Math.Max(0.0, Math.Min(1.0, _phaseDonePct[idx]));
			pct = (basePct + width * within) / 100.0;
		}
		pct = Math.Max(0.0, Math.Min(1.0, pct));
		_progressTotal.Value = (int)Math.Round(_progressTotal.Maximum * pct);
		if (_lblPct != null) _lblPct.Text = _progressTotal.Value + "%";
	}

	// ================= v3.9：阶段条辅助 =================
	/// <summary>初始/空闲：阶段条全灰。</summary>
	private void SetPhaseBarIdle()
	{
		_currentPhase = RunPhase.Prepare;
		Array.Clear(_phaseSkippedFlags, 0, _phaseSkippedFlags.Length);
		Array.Clear(_phaseDonePct, 0, _phaseDonePct.Length);
		if (_progressTotal != null) _progressTotal.Value = 0;
		if (_progressPhase != null) _progressPhase.Value = 0;
		if (_lblPct != null) _lblPct.Text = "0%";
		if (_lblPhaseCount != null) _lblPhaseCount.Text = "";
		if (_lblLogDot != null) _lblLogDot.ForeColor = UiTheme.Accent;
		if (_phaseChips == null) return;
		for (int i = 0; i < _phaseChips.Length; i++)
		{
			_phaseChips[i].BackColor = UiTheme.ChipIdle;
			_phaseChips[i].ForeColor = UiTheme.ChipText;
		}
	}

	/// <summary>阶段 → 状态栏短语。
	/// v4.18 修订二：原来状态栏从点下「开始转换」起就一直写死"正在准备…"，直到第一张图纸
	/// 出完才有第一句真实反馈（识别图框阶段可能跑几十秒，用户看着"正在准备"以为卡住了）。</summary>
	private static string PhaseStatusText(RunPhase phase)
	{
		switch (MapPhase(phase))
		{
			case RunPhase.FrameExtract: return "正在识别图框…";
			case RunPhase.Plot: return "正在出图…";
			case RunPhase.Finalize: return "正在收尾…";
			default: return "正在准备…";
		}
	}

	/// <summary>v3.9：阶段推进（只前进；skipped 置灰当前阶段并继续，不打断流程顺序）。
	/// v4.18 修订一：先映射再结算；当前阶段已推进的比例保留不清零——贴边模式下引擎先跑
	/// PageSetup 预处理、再跑 Plot，两段都映射到「出图」，清零会让总进度从 ~60% 回跳到 35%。</summary>
	private void AdvancePhase(RunPhase phase, bool skipped)
	{
		_currentPhase = MapPhase(phase);
		if (_lblStatus != null) _lblStatus.Text = PhaseStatusText(_currentPhase);
		// 跳过标记只打在真实存在的阶段位上：PageSetup 被内联跳过时不应把「出图」标成"（跳过）"
		if (skipped && _phaseChips != null)
		{
			int raw = IndexOfRawPhase(phase);
			if (raw >= 0) _phaseSkippedFlags[raw] = true;
		}
		int idx = IndexOfPhase(_currentPhase);
		if (idx >= 0)
		{
			// 之前的阶段结算为 100%，之后的归 0，当前阶段保持原值（见方法注释）
			for (int i = 0; i < _phaseDonePct.Length; i++)
			{
				if (i < idx) _phaseDonePct[i] = 1.0;
				else if (i > idx) _phaseDonePct[i] = 0.0;
			}
			if (_progressPhase != null)
				_progressPhase.Value = (int)Math.Round(_progressPhase.Maximum * _phaseDonePct[idx]);
			UpdateTotalProgress();
		}
		ResetPhaseBar();
	}

	/// <summary>按 _currentPhase 重着色：已完成=绿底，进行中=蓝底，未开始=灰底；跳过阶段灰底+"（跳过）"。
	/// v4.18 修复：原实现用 reached 标志顺序着色，但 RunPhase.Done 不在 PhaseOrder 里，
	/// 转换结束调用 SetPhaseBarDone() 后 reached 恒为 false → 5 个芯片全落成"未到达"的浅蓝，
	/// 与"转换完成"的语义相反（且与注释不符）。改为按索引显式判定三态。</summary>
	private void ResetPhaseBar()
	{
		if (_phaseChips == null) return;
		bool allDone = _currentPhase == RunPhase.Done;
		int idx = allDone ? PhaseOrder.Length : IndexOfPhase(_currentPhase);
		for (int i = 0; i < PhaseOrder.Length; i++)
		{
			Label chip = _phaseChips[i];
			bool skipped = _phaseSkippedFlags[i];
			bool current = !allDone && idx >= 0 && i == idx;
			bool done = allDone || (idx >= 0 && i < idx);
			chip.Text = skipped ? PhaseNames[i] + "（跳过）" : PhaseNames[i];
			if (current)
			{
				chip.BackColor = UiTheme.InfoSoft;
				chip.ForeColor = UiTheme.InfoText;
			}
			else if (done && !skipped)
			{
				chip.BackColor = UiTheme.SuccessSoft;
				chip.ForeColor = UiTheme.SuccessText;
			}
			else
			{
				chip.BackColor = UiTheme.ChipIdle;
				chip.ForeColor = UiTheme.ChipText;
			}
		}
	}

	/// <summary>转换结束：阶段条全部落定为完成色，两条进度条 + 百分比文字一并落定到 100%。
	/// v4.18 修订二：原实现只重着色芯片、不重算进度——<see cref="_currentPhase"/> 改成 Done 后
	/// 没有触发 UpdateTotalProgress()，于是右侧百分比停在「收尾」阶段算出的 95%（收尾权重 5%、
	/// 内部比例 0），与全部绿色的阶段条自相矛盾。这里补齐数值落定。</summary>
	private void SetPhaseBarDone()
	{
		_currentPhase = RunPhase.Done;
		for (int i = 0; i < _phaseDonePct.Length; i++) _phaseDonePct[i] = 1.0;
		if (_progressPhase != null) _progressPhase.Value = _progressPhase.Maximum;
		UpdateTotalProgress();   // 内部按 Done 直接取 1.0 → 进度条到顶 + _lblPct 显示 100%
		ResetPhaseBar();
	}

	// ================= v3.9：日志面板 =================
	/// <summary>追加一行到界面日志面板（UI 线程调用）。
	/// v4.15 修复：原实现每次追加后**无条件** ScrollToCaret——批量转换日志刷得很快，
	/// 用户向上翻阅历史时会被不断拽回底部（"日志不能上拉"）。现在改为**只在用户正处于底部时跟随**：
	/// 上翻即暂停跟随（此时把视口恢复回原来的位置），滚回底部或勾选"自动滚动"即恢复跟随。</summary>
	private void AppendLog(string line)
	{
		if (_txtLog == null || line == null) return;
		// v4.18：同步刷新日志抽屉条的摘要与状态点（收起态也能看到最新一行）
		UpdateLogSummary(line);
		try
		{
			bool wantFollow = _chkAutoScroll == null || _chkAutoScroll.Checked;
			bool follow = LogFollowPolicy.ShouldAutoScroll(wantFollow, LastVisibleLine(_txtLog), _txtLog.GetLineFromCharIndex(_txtLog.TextLength));
			int keepChar = follow ? -1 : FirstVisibleChar(_txtLog);
			_txtLog.AppendText(line + "\r\n");   // 注意：AppendText 会把插入符移到末尾，需按需纠正视口
			if (follow)
			{
				_txtLog.SelectionStart = _txtLog.TextLength;
				_txtLog.ScrollToCaret();
			}
			else if (keepChar >= 0)
			{
				// 保持原视口：把插入符放回"原来的首个可见字符"再 ScrollToCaret（最小滚动 → 位置不变）
				_txtLog.SelectionStart = keepChar;
				_txtLog.ScrollToCaret();
			}
		}
		catch { }
	}

	/// <summary>当前日志面板可见的最后一行的行号（读取失败按"在底部"处理，保持旧行为）。</summary>
	private static int LastVisibleLine(RichTextBox rtb)
	{
		try
		{
			int x = Math.Max(1, rtb.ClientSize.Width / 2);
			int y = Math.Max(1, rtb.ClientSize.Height - 2);
			return rtb.GetLineFromCharIndex(rtb.GetCharIndexFromPosition(new Point(x, y)));
		}
		catch { return int.MaxValue; }
	}

	/// <summary>当前日志面板顶部可见字符的索引（用于暂停跟随时恢复视口；失败返回 -1=不处理）。</summary>
	private static int FirstVisibleChar(RichTextBox rtb)
	{
		try { return rtb.GetCharIndexFromPosition(new Point(2, 2)); }
		catch { return -1; }
	}

}
