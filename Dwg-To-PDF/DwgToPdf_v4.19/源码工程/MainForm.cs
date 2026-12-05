using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DwgToPdf.Batch;

internal sealed partial class MainForm : Form
{
	private TextBox _txtInput;

	private TextBox _txtOutput;

	// v4.18：三个「二选一」由下拉框/单选按钮改为分段控件（SegmentedControl，见 UiWidgets.cs）
	// 0=前者（有边距 / 黑白 / 通用版），1=后者（无边距 / 彩色 / 公司版）
	private SegmentedControl _segMargin;
	private SegmentedControl _segColor;
	private SegmentedControl _segMode;

	// v4.1：第二行设置——显示线宽 + 质量核查
	// v4.3：+ 识别块图框（图框是块引用 INSERT 时的自动识别）
	// （并发设置界面方案已否决：并发参数 v4.0 实测最优 12/4/8，
	//  由 Concurrency.cs 硬编码内置、UI 不可调，无对应控件字段）
	// v4.18 修订一：复选项由 CheckBox 改为胶囊开关（ToggleSwitch，见 UiWidgets.cs），
	// Checked 属性名不变，读写点无需改动。
	// v4.19：质量核查由开关改为三档分段控件（关/低/高），原 ToggleSwitch _chkQualityCheck 删除。
	private ToggleSwitch _chkLineWeight;
	private SegmentedControl _segQuality;
	private ToggleSwitch _chkBlockFrame;

	private Button _btnInput;

	private Button _btnInputFolder;

	private Button _btnOutput;

	private Button _btnStart;

	private Button _btnStop;

	// v4.3：设置按钮 + 用户设置（启动时 LoadAppSettings 从 %APPDATA%\DwgToPdf\settings.json 加载）
	private Button _btnSettings;
	private AppSettings _appSettings;

	private FlatProgressBar _progressTotal;

	private FlatProgressBar _progressPhase;

	// v4.18：原 _phaseWeights 静态数组已删除——实测其首元素在运行期被改写成随机整数，
	// 总进度因此恒为 100%；权重改为 UpdateTotalProgress 内联常量（准备 10 / 识别 25 / 页面 30 / 出图 30 / 收尾 5）。

	// v3.9（双进度条）：各阶段完成比例 0..1（推进总进度条）。
	private double[] _phaseDonePct = new double[PhaseOrder.Length];

	private Button _btnOpenOut;

	private Label _lblStatus;

	private DataGridView _gridPending;

	private DataGridView _gridSuccess;

	private DataGridView _gridFail;

	private EmptyStatePanel _lblEmptyPending;

	private EmptyStatePanel _lblEmptySuccess;

	private EmptyStatePanel _lblEmptyFail;

	private Label _lblPending;

	private Label _lblSuccess;

	private Label _lblFail;

	private SplitContainer _splitTop;

	private SplitContainer _splitBottom;

	private CardPanel _grpInput;

	private CardPanel _grpOptions;

	private CardPanel _grpProgress;

	private readonly Dictionary<string, ItemStatus> _statusByPath = new Dictionary<string, ItemStatus>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, string> _noteByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private readonly List<string> _pendingFiles = new List<string>();

	private bool _converting;

	private Button _btnClear;

	private Button _btnCopyFailed;

	// v4.12：待处理栏的"合并待转换"（把待处理文件复制到一个文件夹，便于后续单独转换）
	private Button _btnCopyPending;

	private const int MaxUndo = 50;

	private readonly List<UndoEntry> _undoStack = new List<UndoEntry>();

	private readonly ConverterEngine _engine = new ConverterEngine();

	private DateTime _runStarted;

	private readonly System.Diagnostics.Stopwatch _runWatch = new System.Diagnostics.Stopwatch();

	private System.Windows.Forms.Timer _runTimer;

	private string _baseTitle;

	private int _completed;

	private int _okCount;

	private int _failCount;

	private int _cancelCount;
	private int _returnedCount;
	
		// v4.18 修订三：上一轮「转换超时退回待处理」的文件；用于判定本轮是否为补转，
		// 并让待处理行显示超时原因（普通待处理行仍显示源目录）。
		private readonly HashSet<string> _timeoutReturned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	// ================= v3.9：阶段条 + 日志面板 =================
	// 【v4.18 修订一】阶段由 5 段减为 4 段，删掉「页面设置」独立阶段位。
	// 依据：默认（有边距）配置下，引擎在 ConverterEngine.cs 收到
	//   accorePageSetup = print.AccorePageSetup && !tight && marginMm > 0
	// 为 true，阶段 2 整段被跳过——不生成副本、不启动 AutoCAD，只写一行
	// 「阶段2 页面设置: 已并入出图会话，无需预处理」的日志。也就是说这个阶段位
	// 在默认路径上永远是一闪而过的空转，用户看到的进度条却要经过它，属于"名存实亡"。
	// 注意：**功能不能删** —— 贴边（无边距）或用户在设置里关掉内联时，
	// PageSetupPreprocessor 仍会真跑（COM 批量设页），那是实打实的工作量。
	// 因此只删"阶段位"：引擎照旧 ReportPhase(PageSetup)，UI 通过 MapPhase 把它
	// 归到「出图」，进度、耗时、日志全部保留，只是不再单独占一格。
	private static readonly RunPhase[] PhaseOrder = new[] { RunPhase.Prepare, RunPhase.FrameExtract, RunPhase.Plot, RunPhase.Finalize };

	private static readonly string[] PhaseNames = new[] { "1 准备", "2 图框识别", "3 出图", "4 收尾" };

	private static readonly string[] PhaseTooltips = new[]
	{
		"准备：定位 AutoCAD Core Console、创建输出/日志/临时目录、统计图框缓存命中",
		"图框识别：公司版模板识别 → 通用版补识别 → 失败重试（缓存命中自动跳过）",
		"出图：页面设置内联 + accoreconsole -EXPORT 副本，失败自动回退 COM 兜底",
		"收尾：清理 Activity Insights 残留进程、副本与临时文件、汇总日志"
	};

	/// <summary>把引擎报告的阶段映射到 4 段界面阶段：PageSetup 归入 Plot。
	/// 引擎侧共 6 个 RunPhase 值（含 Done），界面只呈现 4 段。</summary>
	private static RunPhase MapPhase(RunPhase phase)
	{
		return phase == RunPhase.PageSetup ? RunPhase.Plot : phase;
	}

	private PillLabel[] _phaseChips;

	private Label _lblPhaseDetail;

	/// <summary>进度条右侧的运行信息（原「出图 12/30」）。v4.18 修订一由卡片右侧移到百分比旁边。</summary>
	private Label _lblPhaseCount;

	private SplitContainer _splitLog;

	private RichTextBox _txtLog;

	// v4.15：日志"自动滚动到底部"开关（默认勾选；取消勾选或向上翻阅即暂停跟随）
	private ToggleSwitch _chkAutoScroll;

	// v4.17：_btnOpenLog（"打开日志文件夹"）已删除——转换不再在输出文件夹写日志文件，
	// 输出文件夹里不会再有 logs\ 目录（用户要求）；主按钮区已有"打开输出文件夹"。

	private RunPhase _currentPhase = RunPhase.Prepare;

	private readonly bool[] _phaseSkippedFlags = new bool[PhaseOrder.Length];

    private bool _initialListSplitterSet;

	// v4.18：日志抽屉——是否展开（跨会话由 AppSettings.LogExpanded 记忆）+ 展开时日志体高度
	private bool _logExpanded;
	// v4.18 修订二：界面是否已进入"用户可交互"状态（ApplyUiState 回填完成）。
	// 回填阶段分段控件会触发 SelectedIndexChanged，此时不应把状态栏改写成"配色：彩色"。
	private bool _uiReady;
	private int _logBodyHeight = 180;

	// v4.18：搜索关键词（只影响三栏渲染，不动 _pendingFiles）
	private string _searchQuery = "";

	public MainForm()
	{
		_baseTitle = "DWG 批量转 PDF " + Program.Version;
		Text = _baseTitle;
		UiTheme.ApplyForm(this);
		DoubleBuffered = true;
		// v4.18：客户区 760×680 → 1040×720。760 宽下三栏各 243px，文件名列写死 170px，
		// 剩余「目录/原因」列不足 70px——目录等于看不见、失败原因只能悬停。
		// 按当前 DPI 等比放大，避免 125%/150% 屏上逻辑尺寸被压小。
		double dpiScale = DpiUtil.Factor;
		base.ClientSize = new Size((int)Math.Round(BaseClientWidth * dpiScale), (int)Math.Round(BaseClientHeight * dpiScale));
		MinimumSize = new Size((int)Math.Round(MinClientWidth * dpiScale), (int)Math.Round(MinClientHeight * dpiScale));
		base.StartPosition = FormStartPosition.CenterScreen;
		// v4.3：启动时从 settings.json 加载用户设置
		LoadAppSettings();
		BuildUi();
		// v4.6：恢复上次使用状态（输出文件夹/选项/窗口大小位置）+ 关闭时保存
		ApplyUiState();
		// v4.18 修订二：回填阶段也会触发 OnQuickOptionChanged——但那是"恢复上次状态"，
		// 不是用户点了什么，不该把状态栏的「就绪…」提示改写成「配色：彩色」。
		_uiReady = true;
		FormClosing += delegate { SaveUiState(); };
		_runTimer = new System.Windows.Forms.Timer
		{
			Interval = 500
		};
		// v4.18：计时从窗口标题搬到状态栏 + 卡片3 右上角。
		// 原实现每 500ms 改写 Text（"… — 已用时 00:01"），Windows 每次都要重绘标题栏，肉眼可见闪烁。
		_runTimer.Tick += delegate
		{
			if (!_converting) return;
			string elapsed = "用时 " + FormatElapsed(_runWatch.Elapsed);
			if (_stElapsed != null) _stElapsed.Text = elapsed;
			if (_grpProgress != null) _grpProgress.Hint = elapsed;
		};
	}



	/// <summary>v3.4：Dock 布局已接管尺寸；此方法仅在窗口缩放时按用户拖拽比例恢复 SplitContainer 分割位置。</summary>
	private void UpdateListBounds()
	{
		if (_splitTop == null || _splitBottom == null) return;
		double fTop = _splitTop.Width > 0 ? (double)_splitTop.SplitterDistance / _splitTop.Width : 1.0 / 3;
		double fBottom = _splitBottom.Width > 0 ? (double)_splitBottom.SplitterDistance / _splitBottom.Width : 0.5;
		// v4.18：日志抽屉收起时 Panel2 高度为 0，不能参与比例计算（原实现会算出异常值/抛异常）
		bool logOpen = _splitLog != null && !_splitLog.Panel2Collapsed && _splitLog.Height > 60;
		double fLog = logOpen ? (double)_splitLog.SplitterDistance / _splitLog.Height : 0.0;
		BeginInvoke((MethodInvoker)delegate
		{
			try
			{
				if (_splitTop.Width > 20) _splitTop.SplitterDistance = (int)(_splitTop.Width * fTop);
				if (_splitBottom.Width > 20) _splitBottom.SplitterDistance = (int)Math.Round(_splitBottom.Width * fBottom);
				// v3.9：日志面板高度比例保持（用户拖拽后在缩放窗口时保留）
				if (logOpen && _splitLog != null && !_splitLog.Panel2Collapsed && _splitLog.Height > 100)
				{
					int min = _splitLog.Panel1MinSize;
					int max = _splitLog.Height - _splitLog.Panel2MinSize - _splitLog.SplitterWidth;
					if (max < min) max = min;
					int dist = (int)Math.Round(_splitLog.Height * fLog);
					_splitLog.SplitterDistance = Math.Max(min, Math.Min(max, dist));
				}
			}
			catch { }
		});
	}

	private DataGridView BuildGrid(bool isFail)
	{
		DataGridView g = new DataGridView
		{
			ReadOnly = true,
			AllowUserToAddRows = false,
			AllowUserToDeleteRows = false,
			AllowUserToResizeRows = false,
			AllowUserToResizeColumns = false,
			RowHeadersVisible = false,
			BackgroundColor = UiTheme.Surface,
			BorderStyle = BorderStyle.None,
			CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
			GridColor = UiTheme.Border,
			ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
			// v4.18：列头 30 → 26（单列后列头只需一行说明）
			ColumnHeadersHeight = DpiUtil.Scale(26),
			ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
			EnableHeadersVisualStyles = false,
			AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
			SelectionMode = DataGridViewSelectionMode.FullRowSelect,
			MultiSelect = false,
			// v4.18：单列制不再需要横向滚动（横向条会额外吃掉一行高度）
			ScrollBars = ScrollBars.Vertical,
			ShowCellToolTips = true
		};
		// v4.18：行高 28 → 40，承载「文件名 + 目录/失败原因」两行
		g.RowTemplate.Height = DpiUtil.Scale(40);
		g.DefaultCellStyle.Font = UiTheme.RowTitleFont;
		g.DefaultCellStyle.BackColor = UiTheme.Surface;
		g.DefaultCellStyle.ForeColor = UiTheme.Text;
		g.DefaultCellStyle.SelectionBackColor = UiTheme.InfoSoft;
		g.DefaultCellStyle.SelectionForeColor = UiTheme.Text;
		g.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
		// 两行内容由 CellPainting 自绘，单元格内边距在绘制里按 DPI 计算
		g.DefaultCellStyle.Padding = new Padding(0);
		g.AlternatingRowsDefaultCellStyle.BackColor = UiTheme.TableAlt;
		g.ColumnHeadersDefaultCellStyle.BackColor = UiTheme.TableHeader;
		g.ColumnHeadersDefaultCellStyle.ForeColor = UiTheme.Text;
		g.ColumnHeadersDefaultCellStyle.SelectionBackColor = UiTheme.TableHeader;
		g.ColumnHeadersDefaultCellStyle.SelectionForeColor = UiTheme.Text;
		g.ColumnHeadersDefaultCellStyle.Font = UiTheme.TableHeaderFont;
		g.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
		g.ColumnHeadersDefaultCellStyle.Padding = new Padding(DpiUtil.Scale(8), 0, 6, 0);

		// v4.6：失败栏整行浅红底（与"失败文件已在列表中标红"的提示文案一致）
		if (isFail)
		{
			g.DefaultCellStyle.BackColor = ColorTranslator.FromHtml("#FEF2F2");
			g.DefaultCellStyle.ForeColor = ColorTranslator.FromHtml("#7F1D1D");
			g.DefaultCellStyle.SelectionBackColor = ColorTranslator.FromHtml("#FEE2E2");
			g.DefaultCellStyle.SelectionForeColor = ColorTranslator.FromHtml("#7F1D1D");
			g.AlternatingRowsDefaultCellStyle.BackColor = ColorTranslator.FromHtml("#FFF7F7");
		}

		// v4.18：三栏统一为「单可见列 + 两行自绘」。
		// note 列保留但不显示——数据层 NoteText()/_noteByPath 一行都不用改，
		// 彻底消除 v4.12 遗留的「两列抢宽度、MinimumWidth 卡死」问题。
		// 同时移除失败栏的 DataGridViewLinkColumn：链接样式只对一栏生效，三栏不一致。
		g.Columns.Add("name", isFail ? "文件 / 失败原因" : "文件 / 目录");
		g.Columns["name"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
		g.Columns["name"].MinimumWidth = DpiUtil.Scale(120);
		g.Columns.Add("note", isFail ? "原因" : "目录");
		g.Columns["note"].Visible = false;

		int nameColumnIndex = g.Columns["name"].Index;
		g.CellPainting += delegate (object sender, DataGridViewCellPaintingEventArgs e)
		{
			if (e.RowIndex < 0 || e.ColumnIndex != nameColumnIndex) return;
			DataGridViewRow row = g.Rows[e.RowIndex];
			string title = Convert.ToString(row.Cells["name"].Value);
			string note = Convert.ToString(row.Cells["note"].Value);
			string sub = isFail
				? (string.IsNullOrEmpty(note) ? "" : "原因 · " + note)
				: note;
			TwoLineRowPainter.Paint(e, title, sub, isFail);
		};

		// v4.18：三栏统一「双击 = 资源管理器定位该文件」（原来只有失败栏点文件名可用）
		g.CellDoubleClick += delegate (object sender, DataGridViewCellEventArgs e)
		{
			if (e.RowIndex < 0) return;
			string path = g.Rows[e.RowIndex].Tag as string;
			LocateFile(path);
		};

		AttachRowContextMenu(g, nameColumnIndex);
		return g;
	}

	/// <summary>v4.18：行右键菜单——定位 / 复制路径 / 重转到待处理（失败行）/ 从清单移除（待处理行）。</summary>
	private void AttachRowContextMenu(DataGridView g, int nameColumnIndex)
	{
		var menu = new ContextMenuStrip { Font = UiTheme.BaseFont, ShowImageMargin = false };
		var miLocate = new ToolStripMenuItem("在文件夹中显示");
		var miCopyPath = new ToolStripMenuItem("复制文件路径");
		var miRetry = new ToolStripMenuItem("重转到待处理");
		var miRemove = new ToolStripMenuItem("从清单移除");
		miLocate.Click += delegate { LocateFile(SelectedPath(g)); };
		miCopyPath.Click += delegate
		{
			string path = SelectedPath(g);
			if (string.IsNullOrEmpty(path)) return;
			try { Clipboard.SetText(path); _lblStatus.Text = "已复制路径：" + path; }
			catch { }
		};
		miRetry.Click += delegate { RetryRow(g); };
		miRemove.Click += delegate { RemoveRow(g); };

		menu.Items.Add(miLocate);
		menu.Items.Add(miCopyPath);
		menu.Items.Add(new ToolStripSeparator());
		menu.Items.Add(miRetry);
		menu.Items.Add(miRemove);

		menu.Opening += delegate (object sender, System.ComponentModel.CancelEventArgs e)
		{
			string path = SelectedPath(g);
			if (string.IsNullOrEmpty(path))
			{
				e.Cancel = true;
				return;
			}
			ItemStatus st = StatusFor(path);
			bool isFailed = (st == ItemStatus.Failed || st == ItemStatus.Cancelled);
			bool isPending = (st == ItemStatus.Pending);
			miLocate.Enabled = File.Exists(path);
			miRetry.Visible = isFailed;
			miRetry.Enabled = isFailed && !_converting;
			miRemove.Visible = isPending;
			miRemove.Enabled = isPending && !_converting;
		};

		g.ContextMenuStrip = menu;
		g.CellMouseDown += delegate (object sender, DataGridViewCellMouseEventArgs e)
		{
			if (e.Button != MouseButtons.Right || e.RowIndex < 0) return;
			try
			{
				g.ClearSelection();
				g.Rows[e.RowIndex].Selected = true;
				g.CurrentCell = g.Rows[e.RowIndex].Cells[nameColumnIndex];
			}
			catch { }
		};
	}

	private static string SelectedPath(DataGridView grid)
	{
		if (grid == null || grid.SelectedRows.Count == 0) return null;
		return grid.SelectedRows[0].Tag as string;
	}

	/// <summary>在资源管理器中定位文件（三栏双击与右键共用）。</summary>
	private void LocateFile(string path)
	{
		if (string.IsNullOrEmpty(path)) return;
		if (!File.Exists(path))
		{
			_lblStatus.Text = "文件已不存在：" + path;
			return;
		}
		try { Process.Start("explorer.exe", "/select,\"" + path + "\""); }
		catch { }
	}

	/// <summary>v4.18：失败/停止行重转到待处理（只改状态，零引擎改动）。</summary>
	private void RetryRow(DataGridView grid)
	{
		if (_converting) return;
		string path = SelectedPath(grid);
		if (string.IsNullOrEmpty(path)) return;
		_noteByPath.Remove(path);
		UpdateRow(path, ItemStatus.Pending, "");
		_lblStatus.Text = "已放回待处理：" + Path.GetFileName(path);
	}

	/// <summary>v4.18：从清单移除（仅待处理栏、非运行中）。</summary>
	private void RemoveRow(DataGridView grid)
	{
		if (_converting) return;
		string path = SelectedPath(grid);
		if (string.IsNullOrEmpty(path)) return;
		_pendingFiles.RemoveAll(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase));
		_statusByPath.Remove(path);
		_noteByPath.Remove(path);
		RefreshListUi();
		_lblStatus.Text = "已从清单移除：" + Path.GetFileName(path);
	}

	private void StopRequested()
	{
		_engine.Cancel();
		_btnStop.Enabled = false;
		_btnStop.Text = "正在停止…";
		_lblStatus.Text = "停止指令已下达：正在结束工具自启的 AutoCAD 进程，稍候…";
	}

	protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
	{
		// v4.18：Ctrl+F 聚焦搜索（运行中也允许，只是不在运行期过滤）
		if (keyData == (Keys.Control | Keys.F))
		{
			if (_searchBox != null) _searchBox.FocusInput();
			return true;
		}
		if (!_converting)
		{
			if (keyData.HasFlag(Keys.Control))
			{
				if (keyData.HasFlag(Keys.V))
				{
					PasteFromClipboard();
					return true;
				}
				if (keyData.HasFlag(Keys.Z))
				{
					UndoLast();
					return true;
				}
			}
			// v4.18：Delete 移除选中的待处理行
			if (keyData == Keys.Delete)
			{
				DataGridView focused = FocusedGrid();
				if (focused == _gridPending && focused.SelectedRows.Count > 0)
				{
					RemoveRow(focused);
					return true;
				}
			}
		}
		return base.ProcessCmdKey(ref msg, keyData);
	}

	/// <summary>当前获得焦点的表格（用于 Delete 等与「哪一栏」相关的快捷操作）。</summary>
	private DataGridView FocusedGrid()
	{
		if (_gridPending != null && _gridPending.ContainsFocus) return _gridPending;
		if (_gridSuccess != null && _gridSuccess.ContainsFocus) return _gridSuccess;
		if (_gridFail != null && _gridFail.ContainsFocus) return _gridFail;
		return null;
	}

	private void OnDragEnter(object sender, DragEventArgs e)
	{
		if (_converting || !e.Data.GetDataPresent(DataFormats.FileDrop))
		{
			e.Effect = DragDropEffects.None;
			return;
		}
		e.Effect = DragDropEffects.Copy;
		// v4.18：拖拽反馈——原实现拖进来毫无提示，用户不确定是否被识别
		if (_lblStatus != null) _lblStatus.Text = "松开以添加图纸（支持整个文件夹）";
	}

	private void OnDragLeave(object sender, EventArgs e)
	{
		if (_converting || _lblStatus == null) return;
		_lblStatus.Text = "就绪：添加 dwg 文件、选择输出文件夹后点击「开始转换」。";
	}

	private void OnDragDrop(object sender, DragEventArgs e)
	{
		if (_converting)
		{
			return;
		}
		if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
		{
			AddFiles(files);
			if (_lblStatus != null) _lblStatus.Text = "已添加 " + _pendingFiles.Count + " 个文件到清单。";
		}
	}

	private void PasteFromClipboard()
	{
		if (_converting)
		{
			return;
		}
		try
		{
			List<string> paths = new List<string>();
			if (Clipboard.ContainsFileDropList())
			{
				foreach (string s in Clipboard.GetFileDropList())
				{
					paths.Add(s);
				}
			}
			else if (Clipboard.ContainsText())
			{
				foreach (string line in Clipboard.GetText().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
				{
					paths.Add(line.Trim());
				}
			}
			AddFiles(paths);
		}
		catch
		{
		}
	}

	private void AddFilesDialog()
	{
		if (_converting)
		{
			return;
		}
		using OpenFileDialog ofd = new OpenFileDialog
		{
			Title = "选择 dwg 图纸",
			Filter = "DWG 图纸 (*.dwg)|*.dwg|所有文件 (*.*)|*.*",
			Multiselect = true
		};
		if (ofd.ShowDialog(this) == DialogResult.OK)
		{
			AddFiles(ofd.FileNames);
		}
	}

	/// <summary>选择整个文件夹，把其中（含所有子文件夹）的 dwg 一并加入清单。</summary>
	private void AddFolderDialog()
	{
		if (_converting)
		{
			return;
		}
		using FolderBrowserDialog fbd = new FolderBrowserDialog
		{
			Description = "选择包含 DWG 图纸的文件夹（含所有子文件夹）",
			ShowNewFolderButton = true
		};
		if (fbd.ShowDialog(this) == DialogResult.OK)
		{
			AddFiles(new[] { fbd.SelectedPath });
		}
	}

	private void AddFiles(IEnumerable<string> paths)
	{
		if (paths == null || _converting)
		{
			return;
		}
		List<string> batch = new List<string>();
		foreach (string raw in paths)
		{
			if (string.IsNullOrWhiteSpace(raw))
			{
				continue;
			}
			string path = raw.Trim().Trim('"');
			if (Directory.Exists(path))
			{
				foreach (string f in Directory.EnumerateFiles(path, "*.dwg", SearchOption.AllDirectories))
				{
					AddToBatch(batch, f);
				}
			}
			else if (File.Exists(path) && path.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase))
			{
				AddToBatch(batch, path);
			}
		}
		if (batch.Count > 0)
		{
			PushUndo(new UndoEntry { Added = batch });
			RefreshListUi();
		}
	}

	private void AddToBatch(List<string> batch, string path)
	{
		if (_converting)
		{
			return;
		}
		string full = Path.GetFullPath(path);
		if (_pendingFiles.Contains(full, StringComparer.OrdinalIgnoreCase) || batch.Contains(full, StringComparer.OrdinalIgnoreCase))
		{
			return;
		}
		_pendingFiles.Add(full);
		batch.Add(full);
	}

	private void ClearList()
	{
		if (_converting || _pendingFiles.Count == 0)
		{
			return;
		}
		PushUndo(new UndoEntry { Cleared = new List<string>(_pendingFiles) });
		_pendingFiles.Clear();
		_statusByPath.Clear();
		_noteByPath.Clear();
		RefreshListUi();
	}

	private void PushUndo(UndoEntry e)
	{
		_undoStack.Add(e);
		if (_undoStack.Count > MaxUndo)
		{
			_undoStack.RemoveAt(0);
		}
	}

	private void UndoLast()
	{
		if (_converting || _undoStack.Count == 0)
		{
			return;
		}
		UndoEntry e = _undoStack[_undoStack.Count - 1];
		_undoStack.RemoveAt(_undoStack.Count - 1);
		if (e.Added != null)
		{
			foreach (string p in e.Added)
			{
				_pendingFiles.RemoveAll(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase));
			}
		}
		if (e.Cleared != null)
		{
			foreach (string p in e.Cleared)
			{
				if (!_pendingFiles.Contains(p, StringComparer.OrdinalIgnoreCase))
				{
					_pendingFiles.Add(p);
				}
			}
		}
		RefreshListUi();
	}

	private sealed class UndoEntry
	{
		public List<string> Added;

		public List<string> Cleared;
	}

	private void RefreshListUi()
	{
		_gridPending.Rows.Clear();
		_gridSuccess.Rows.Clear();
		_gridFail.Rows.Clear();

		// v4.18：搜索只影响渲染，不动 _pendingFiles（清单本身不被过滤破坏）
		string query = _searchQuery ?? "";
		int shown = 0;
		foreach (string path in _pendingFiles)
		{
			if (query.Length > 0 && Path.GetFileName(path).IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
			AddRow(path, StatusFor(path));
			shown++;
		}
		_txtInput.Text = (_pendingFiles.Count == 0) ? "" : "已添加 " + _pendingFiles.Count + " 个 .dwg 文件";
		// v3.9（双进度条）：总/阶段进度条归零（Maximum 固定 100，总进度按阶段权重驱动，不再按文件数）
		if (_progressTotal != null) _progressTotal.Value = 0;
		if (_progressPhase != null) _progressPhase.Value = 0;
		if (_lblPct != null) _lblPct.Text = "0%";
		if (_lblPhaseCount != null) _lblPhaseCount.Text = "";
		if (_btnCopyFailed != null) _btnCopyFailed.Enabled = _gridFail.Rows.Count > 0;
		if (_btnCopyPending != null) _btnCopyPending.Enabled = _gridPending.Rows.Count > 0;
		UpdateColumnCounts(shown);
		UpdateEmptyStates();
	}

	/// <summary>v4.18：三栏计数取自**渲染结果**（grid.Rows.Count），不取 _pendingFiles.Count——
	/// 否则搜索时计数与可见行不一致，用户会误判「过滤没生效」。</summary>
	private void UpdateColumnCounts(int shownTotal)
	{
		int total = _pendingFiles.Count;
		bool searching = !string.IsNullOrEmpty(_searchQuery);

		if (_lblPendingCount != null) _lblPendingCount.Text = _gridPending.Rows.Count.ToString();
		if (_lblSuccessCount != null) _lblSuccessCount.Text = _gridSuccess.Rows.Count.ToString();
		if (_lblFailCount != null)
		{
			int fail = _gridFail.Rows.Count;
			_lblFailCount.Text = fail.ToString();
			// 有失败时计数变红（原来失败栏与成功栏视觉一致，只能靠底色区分）
			_lblFailCount.ForeColor = fail > 0 ? UiTheme.Danger : UiTheme.ChipText;
		}
		if (_lblMatch != null)
		{
			if (total == 0) _lblMatch.Text = "共 0 个文件";
			else if (searching) _lblMatch.Text = "匹配 " + shownTotal + " / " + total;
			else _lblMatch.Text = "共 " + total + " 个文件";
		}
	}

	/// <summary>v4.18：搜索框内容变化。运行中不做过滤（UpdateRow 会绕过过滤直接加行，
	/// 导致三栏与过滤条件不一致），只在结束后按新关键词重绘。</summary>
	private void OnSearchQueryChanged()
	{
		_searchQuery = (_searchBox == null) ? "" : _searchBox.Query;
		if (_converting)
		{
			if (_lblMatch != null) _lblMatch.Text = (_searchQuery.Length == 0) ? "" : "搜索将在本轮转换结束后生效";
			return;
		}
		RefreshListUi();
	}

	/// <summary>v4.18：日志抽屉展开/收起。收起态 34px，展开恢复上次高度（默认 180）。</summary>
	private void SetLogExpanded(bool expanded)
	{
		_logExpanded = expanded;
		if (_splitLog == null) return;
		try
		{
			if (expanded)
			{
				_splitLog.Panel2Collapsed = false;
				int h = _splitLog.Height;
				if (h > _splitLog.Panel1MinSize + _splitLog.Panel2MinSize)
				{
					// v4.18：日志最多占列表区 42%——原实现按 _logBodyHeight=180 直接扣，
					// 在 720 高的窗口里会把三栏压到只剩 2 行，主视觉反而被日志吃掉。
					int minBody = DpiUtil.Scale(110);
					int maxBody = Math.Max(minBody, (int)Math.Round(h * 0.42));
					int want = (_logBodyHeight > 0) ? _logBodyHeight : DpiUtil.Scale(150);
					int body = Math.Min(maxBody, Math.Max(minBody, want));
					int lo = _splitLog.Panel1MinSize;
					int hi = h - _splitLog.Panel2MinSize - _splitLog.SplitterWidth;
					if (hi > lo)
					{
						_splitLog.SplitterDistance = Math.Min(hi, Math.Max(lo, h - body - _splitLog.SplitterWidth));
					}
				}
			}
			else
			{
				if (!_splitLog.Panel2Collapsed && _splitLog.Height > 120)
				{
					int body = _splitLog.Height - _splitLog.SplitterDistance;
					if (body >= _splitLog.Panel2MinSize) _logBodyHeight = body;
				}
				_splitLog.Panel2Collapsed = true;
			}
		}
		catch { }
		// v4.18：抽屉收起期间 RichTextBox 不可见，重新展开时视口会回到顶部；
		// 勾了「自动滚动」就补一次滚到底（与 AppendLog 的跟随语义一致）。
		if (expanded && _txtLog != null && (_chkAutoScroll == null || _chkAutoScroll.Checked))
		{
			try
			{
				_txtLog.SelectionStart = _txtLog.TextLength;
				_txtLog.SelectionLength = 0;
				_txtLog.ScrollToCaret();
			}
			catch { }
		}
		if (_btnLogToggle != null) _btnLogToggle.Text = expanded ? "收起" : "展开";
		if (_btnLogTitle != null) _btnLogTitle.Text = expanded ? "▾ 日志" : "▸ 日志";
	}

	/// <summary>v4.18：把最新一行日志同步到抽屉条摘要位与状态点（日志正文一行不改）。</summary>
	private void UpdateLogSummary(string line)
	{
		if (_lblLogSummary == null || line == null) return;
		string text = line.Trim();
		if (text.Length == 0) return;
		// v4.18：摘要位只放"一句话"，去掉日志正文里的时间戳前缀与 ==== 装饰分隔
		if (text.Length > 14 && text[2] == ':' && text[5] == ':')
		{
			int cut = text.IndexOf("  ", 12, StringComparison.Ordinal);
			if (cut > 0) text = text.Substring(cut).Trim();
		}
		if (text.StartsWith("====", StringComparison.Ordinal)) text = text.Substring(4).Trim();
		if (text.EndsWith("====", StringComparison.Ordinal)) text = text.Substring(0, text.Length - 4).Trim();
		if (text.Length == 0) return;
		if (_lblLogDot != null)
		{
			if (text.IndexOf("[失败]", StringComparison.Ordinal) >= 0 || text.IndexOf("[错误]", StringComparison.Ordinal) >= 0)
				_lblLogDot.ForeColor = UiTheme.Danger;
			else if (text.IndexOf("[提示]", StringComparison.Ordinal) >= 0 || text.IndexOf("[警告]", StringComparison.Ordinal) >= 0)
				_lblLogDot.ForeColor = UiTheme.StatusWarn;
			else
				_lblLogDot.ForeColor = UiTheme.Accent;
		}
		_lblLogSummary.Text = text;
	}

	private void UpdateEmptyStates()
	{
		bool searching = !string.IsNullOrEmpty(_searchQuery);
		if (_lblEmptyPending != null)
		{
			_lblEmptyPending.Visible = _gridPending.Rows.Count == 0;
			_lblEmptyPending.Title = searching ? "没有匹配的图纸" : "暂无待处理文件";
			_lblEmptyPending.Description = searching ? "换个关键词，或点搜索框右侧 × 清除" : "拖入 DWG 文件，或点击「添加文件…」";
		}
		if (_lblEmptySuccess != null) _lblEmptySuccess.Visible = _gridSuccess.Rows.Count == 0;
		if (_lblEmptyFail != null) _lblEmptyFail.Visible = _gridFail.Rows.Count == 0;
	}

	private ItemStatus StatusFor(string path)
	{
		return _statusByPath.TryGetValue(path, out ItemStatus s) ? s : ItemStatus.Pending;
	}

	/// <summary>按状态决定文件应落在哪一栏：失败→失败栏，成功→成功栏，其余→待处理栏。</summary>
	private DataGridView GridFor(ItemStatus st)
	{
		if (st == ItemStatus.Failed) return _gridFail;
		if (st == ItemStatus.Success) return _gridSuccess;
		return _gridPending;
	}

	private void AddRow(string path, ItemStatus st)
	{
		DataGridView grid = GridFor(st);
		int idx = grid.Rows.Add();
		grid.Rows[idx].Tag = path;
		grid.Rows[idx].Cells["name"].Value = Path.GetFileName(path);
		string note = NoteText(path, st, null);
		grid.Rows[idx].Cells["note"].Value = note;
		grid.Rows[idx].Cells["name"].ToolTipText = BuildRowToolTip(path, st, note);
	}

	/// <summary>v4.18：整行悬停提示 = 完整路径（+ 失败原因），解决长图号被 EndEllipsis 截断后无从查看。</summary>
	private static string BuildRowToolTip(string path, ItemStatus st, string note)
	{
		string tip = path ?? "";
		if (st == ItemStatus.Failed && !string.IsNullOrEmpty(note))
		{
			tip += Environment.NewLine + "失败原因：" + note;
		}
		return tip;
	}

	/// <summary>根据新状态把该文件的行实时归位到对应栏（边转换边归位），并刷新该行显示。</summary>
	private void UpdateRow(string path, ItemStatus st, string note)
	{
		if (string.IsNullOrEmpty(path)) return;
		_statusByPath[path] = st;
		if (!string.IsNullOrEmpty(note)) _noteByPath[path] = note;
		foreach (DataGridView g in new[] { _gridPending, _gridSuccess, _gridFail })
		{
			int r = FindRowInGrid(g, path);
			if (r >= 0) g.Rows.RemoveAt(r);
		}
		DataGridView grid = GridFor(st);
		int row = grid.Rows.Add();
		grid.Rows[row].Tag = path;
		grid.Rows[row].Cells["name"].Value = Path.GetFileName(path);
		string rowNote = NoteText(path, st, note);
		grid.Rows[row].Cells["note"].Value = rowNote;
		grid.Rows[row].Cells["name"].ToolTipText = BuildRowToolTip(path, st, rowNote);
		grid.FirstDisplayedScrollingRowIndex = Math.Max(0, row);
		if (st == ItemStatus.Failed && _btnCopyFailed != null) _btnCopyFailed.Enabled = true;
		if (st == ItemStatus.Pending && _btnCopyPending != null) _btnCopyPending.Enabled = true;
		UpdateEmptyStates();
		// v4.18：计数随行迁移实时刷新（原来只有刷新整个清单时才更新）
		UpdateColumnCounts(_gridPending.Rows.Count + _gridSuccess.Rows.Count + _gridFail.Rows.Count);
	}

	/// <summary>note 列取值：失败=简短失败原因，成功/待处理=源文件所在目录。</summary>
	private string NoteText(string path, ItemStatus st, string incomingNote)
	{
		if (st == ItemStatus.Failed)
		{
			if (!string.IsNullOrEmpty(incomingNote)) return incomingNote;
			return _noteByPath.TryGetValue(path, out string rev) ? rev : "";
		}
		if (st == ItemStatus.Pending && _timeoutReturned.Contains(path))
		{
			if (!string.IsNullOrEmpty(incomingNote)) return incomingNote;
			return _noteByPath.TryGetValue(path, out string tmo) ? tmo : "";
		}
		
		return Path.GetDirectoryName(path) ?? "";
	}

	private int FindRowInGrid(DataGridView grid, string file)
	{
		for (int i = 0; i < grid.Rows.Count; i++)
		{
			if (grid.Rows[i].Tag is string s && string.Equals(s, file, StringComparison.OrdinalIgnoreCase))
			{
				return i;
			}
		}
		return -1;
	}

	private void PickFolder(TextBox box, string desc)
	{
		// v4.6：反编译风格双变量简化为单变量（行为不变）
		using var dialog = new FolderBrowserDialog
		{
			Description = desc,
			ShowNewFolderButton = true
		};
		if (dialog.ShowDialog(this) == DialogResult.OK)
		{
			box.Text = dialog.SelectedPath;
		}
	}

	/// <summary>把失败文件（复制，保留原件）合并到一个新文件夹，并打开它。</summary>
	private void CopyFailedToFolder()
	{
		CopyGridToFolder(_gridFail, "失败文件_");
	}

	/// <summary>v4.12：把"待处理"栏的文件（含因超限退回的）合并到一个新文件夹，便于后续单独转换。</summary>
	private void CopyPendingToFolder()
	{
		CopyGridToFolder(_gridPending, "待转换文件_");
	}

	/// <summary>把指定栏里的源图复制到 输出文件夹\&lt;前缀&gt;yyyyMMdd_HHmmss\ 并打开该文件夹（保留原件）。</summary>
	private void CopyGridToFolder(DataGridView grid, string folderPrefix)
	{
		var paths = new List<string>();
		for (int i = 0; i < grid.Rows.Count; i++)
		{
			if (grid.Rows[i].Tag is string p) paths.Add(p);
		}
		if (paths.Count == 0)
		{
			_lblStatus.Text = "当前没有可合并的文件";
			return;
		}
		string outDir = _txtOutput.Text.Trim();
		if (string.IsNullOrEmpty(outDir))
		{
			_lblStatus.Text = "请先在输入框里指定输出文件夹";
			return;
		}
		string folder = Path.Combine(outDir, folderPrefix + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
		try
		{
			Directory.CreateDirectory(folder);
			int copied = 0;
			foreach (string p in paths)
			{
				string dest = Path.Combine(folder, Path.GetFileName(p));
				string baseName = Path.GetFileNameWithoutExtension(dest);
				string ext = Path.GetExtension(dest);
				int k = 2;
				while (File.Exists(dest)) dest = Path.Combine(folder, baseName + "_" + (k++) + ext);
				File.Copy(p, dest);
				copied++;
			}
			_lblStatus.Text = "已复制 " + copied + " 个文件到 " + folder;
			try { Process.Start("explorer.exe", "\"" + folder + "\""); } catch { }
		}
		catch (Exception ex)
		{
			_lblStatus.Text = "复制失败：" + ex.Message;
		}
	}

	/// <summary>v4.17 修订三（2026-10-15 用户反馈）：开始转换只转换**尚未成功**的文件
	/// （待处理 + 失败 + 已停止）。旧行为把清单里所有文件（含已成功）一起重导，
	/// 于是"上一批打印完 → 添加新图 → 再点开始转换"时，上一批又被完整重打一遍：
	/// 既白花十几分钟，又因 UniquePdfPath 加后缀而产出"名称(2).pdf"重复文件。
	/// 需要重转已成功的文件时，先"清空列表"再重新添加（状态随之清空）即可。</summary>

	private void Start()
	{
		// v4.17 修订三 需求①：只转换尚未成功的文件（已成功的默认跳过，不加设置项）。
		// 规则本体在 RunSelection.FilterTodoFiles（领域规则，可被自测回归）。
		List<string> todo = RunSelection.FilterTodoFiles(_pendingFiles, StatusFor, out int done);
		if (todo.Count == 0)
		{
			_lblStatus.Text = done > 0
				? "全部 " + done + " 个文件都已转换完成，本轮没有要转换的文件；如需重转，请先“清空列表”再重新添加。"
				: "请先添加要转换的 dwg 文件（拖入窗口、Ctrl+V 粘贴，或点“添加文件…”）。";
			AppendLog(done > 0
				? "本轮跳过 " + done + " 个已转换成功的文件（无待转换文件）。"
				: "");
			return;
		}
		if (done > 0)
		{
			AppendLog("本轮跳过 " + done + " 个已转换成功的文件，仅转换 " + todo.Count + " 个文件。");
		}
		RunCore(todo, isContinue: false);
	}

	/// <summary>继续转换：只导出停止后仍未处理的文件（未处理 = 状态仍为待处理或已停止）。</summary>
	private void Continue()
	{
		List<string> unfinished = UnfinishedFiles();
		if (unfinished.Count == 0)
		{
			// v3.9：提示改状态栏（不再弹窗）
			_lblStatus.Text = "没有待继续处理的文件。";
			return;
		}
		RunCore(unfinished, isContinue: true);
	}

	/// <summary>v4.5：按失败栏行统计失败原因分类（与日志摘要同一分类口径）。
	/// 返回"图框问题 2、质量核查不通过 1"式摘要；无失败返回空串。</summary>
	private string FailureBreakdown()
	{
		var counts = new Dictionary<string, int>();
		for (int i = 0; i < _gridFail.Rows.Count; i++)
		{
			if (!(_gridFail.Rows[i].Tag is string p)) continue;
			_noteByPath.TryGetValue(p, out string note);
			string cat = ConvertReport.ClassifyReason(note);
			if (string.IsNullOrEmpty(cat)) cat = "出图失败";
			counts.TryGetValue(cat, out int c);
			counts[cat] = c + 1;
		}
		if (counts.Count == 0) return "";
		return string.Join("、", counts.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " " + kv.Value));
	}

	/// <summary>取出所有尚未处理完的文件（仅未到达成功/失败终态者）。</summary>
	private List<string> UnfinishedFiles()
	{
		List<string> list = new List<string>();
		foreach (string path in _pendingFiles)
		{
			if (!_statusByPath.TryGetValue(path, out ItemStatus st) || st == ItemStatus.Pending || st == ItemStatus.Cancelled)
			{
				list.Add(path);
			}
		}
		return list;
	}

	private void RunCore(List<string> snapshot, bool isContinue)
	{
		if (_converting)
		{
			return;
		}
		string output = _txtOutput.Text.Trim();
		if (snapshot.Count == 0)
		{
			MessageBox.Show(this, "请先添加要转换的 dwg 文件（拖入窗口、Ctrl+V 粘贴，或点“添加文件…”）。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
			return;
		}
		if (string.IsNullOrEmpty(output))
		{
			MessageBox.Show(this, "请先选择输出文件夹。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
			return;
		}
		_converting = true;
		_btnInput.Enabled = false;
		_btnInputFolder.Enabled = false;
		_btnClear.Enabled = false;
		AllowDrop = false;
		RefreshListUi();
		SetPhaseBarIdle(); // v3.9（双进度条）：阶段条全灰 + 两进度条归零 + 阶段完成比例清零
		_completed = 0;
		// v4.6：级联赋值拆开（可读性）
		_cancelCount = 0;
		_returnedCount = 0;
		_failCount = 0;
		_okCount = 0;
		_btnStart.Enabled = false;
		_btnStop.Enabled = true;
		_btnStop.Text = "停止";
		_btnOpenOut.Enabled = false;
		_lblStatus.Text = "正在准备…";
		// v4.18：状态点转绿 + 用时归零（原计时只体现在窗口标题）
		if (_stStatusDot != null) _stStatusDot.ForeColor = UiTheme.Accent;
		if (_stElapsed != null) _stElapsed.Text = "用时 00:00";
		if (_grpProgress != null) _grpProgress.Hint = "用时 00:00";
		_engine.ResetCancel();
		SynchronizationContext sync = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
		IProgress<ProgressUpdate> progress = new Progress<ProgressUpdate>(ApplyUpdate);
		// v4.18：分段控件 0=有边距（居中 10mm），1=无边距（贴边）
		bool tight = _segMargin.SelectedIndex == 1;
		double margin = tight ? 0.0 : 10.0;
		// v4.3：从 settings.json 注入用户自定义（打印阈值/质量审查最小文件大小/块名列表）
		// v4.5：+ PDF 输出结构模式
		var settings = _appSettings ?? new AppSettings();
		// v4.18 修复：本轮开始时刻必须在组装 PrintOptions **之前**取。
		// v4.17 里 RunStartedAt 先被读走、_runStarted 之后才赋值，
		// 结果跑的是 default(DateTime)，PDF 子文件夹名恒为 "PDF-00：00：00"。
		_runStarted = DateTime.Now;
		_runWatch.Restart();
		var print = new PrintOptions
		{
			Mode = (_segColor.SelectedIndex == 1) ? ColorMode.Color : ColorMode.Monochrome,
			EdgeMarginMm = margin,
				ShowLineWeight = _chkLineWeight.Checked,
			// v4.19：质检三档 0=关 1=低 2=高（越界夹紧，防分段控件 SelectedIndex=-1）
			QualityCheckLevel = Math.Max(0, Math.Min(2, _segQuality.SelectedIndex)),
			// v4.19：识别与出图合并（环境变量 DWGTOPDF_SPLIT_SESSION=1 可强制关闭）
			MergeSession = settings.MergeSession,
			RecognizeBlockFrame = _chkBlockFrame.Checked,
			QualityMinFileSizeBytes = settings.QualityMinFileSizeBytes,
			ExtraBlockNames = settings.ExtraBlockNames,
			FlatOutput = settings.PdfFlatOutput,
			// v4.15：含图片图纸的高清出图 dpi（0=关闭）
			RasterImageDpi = settings.RasterImageDpi,
			// v4.18 修订三：矢量质量(E)（对应 AutoCAD PDF 选项 → 质量 → 矢量质量）
			VectorQualityDpi = settings.VectorQualityDpi,
			// v4.8：大文件阈值（0=不限制；v4.12 起=超过则退回待转换）
			MaxDwgSizeBytes = settings.MaxDwgSizeBytes,
			// v4.12：单张转换超时秒数（0=不限制；超时中止该张并退回待处理）
			ConvertTimeoutSeconds = settings.ConvertTimeoutSeconds,
			// v4.17 修订三：PDF 子文件夹名称模板 + 本轮开始时刻（每轮展开一次，例 PDF-09：42：30）
			PdfFolderTemplate = settings.PdfFolderTemplate,
			RunStartedAt = _runStarted,
			// v4.18 修订三：仅当本轮清单含「上一轮超时退回」的文件时才忽略大小/超时限制，
			// 让退回件能补转完；不再因同一进程内第二次点开始转换就无条件关闭超时（功能失效主因）。
			IgnoreSizeTimeLimits = snapshot.Any(f => _timeoutReturned.Contains(f))
		};
		var profile = new ConvertProfile { Mode = (_segMode.SelectedIndex == 1) ? ConvertMode.Company : ConvertMode.General };
		_runTimer.Start();
		StartProgressFlow();
		// v4.18：计时统一在状态栏 + 卡片右上角，标题栏保持稳定（原来每 500ms 改写标题会闪，
		// 且此处只写死 00:00 再没人更新，整轮都停在"已用时 00:00"）
		Text = _baseTitle;
		BgLogger.LogRunStart("文件清单 " + snapshot.Count + " 个", output, tight, false);
		Task.Run(delegate
		{
			try
			{
				_engine.RunFiles(snapshot, output, progress, tight, print, profile);
			}
			catch (Exception ex)
			{
				// v4.6：引擎内未捕获异常兜底——此前异常静默冒泡出 Task，sync.Post 永不执行，
				// _converting 恒 true、按钮/拖放永不恢复（UI 假死）。此处恢复 UI + 记日志 + 状态栏提示。
				BgLogger.Error("转换线程异常终止: " + ex);
				sync.Post(delegate
				{
					_runTimer.Stop();
					StopProgressFlow();
					Text = _baseTitle;
					_converting = false;
					_btnStart.Enabled = true;
					_btnStop.Enabled = false;
					_btnStop.Text = "停止";
					_btnInput.Enabled = true;
					_btnInputFolder.Enabled = true;
					_btnClear.Enabled = true;
					AllowDrop = true;
					_btnOpenOut.Enabled = true;
					_lblStatus.Text = "转换异常终止：" + ex.Message + "（详见日志报告）";
					_lblPhaseDetail.Text = "转换异常终止。";
					if (_stStatusDot != null) _stStatusDot.ForeColor = UiTheme.Danger;
					AppendLog("==== 转换异常终止: " + ex.Message + " ====");
					_progressTotal.Value = 0;
					_progressPhase.Value = 0;
					Array.Clear(_phaseDonePct, 0, _phaseDonePct.Length);
					_completed = 0;
				}, null);
				return;
			}
			sync.Post(delegate
			{
				_runTimer.Stop();
					StopProgressFlow();
				Text = _baseTitle;
				_converting = false;
				_btnInput.Enabled = true;
				_btnInputFolder.Enabled = true;
				_btnClear.Enabled = true;
				AllowDrop = true;
				if (!_engine.IsCancelled)
				{
					// v4.18 修订二：数值落定统一交给 SetPhaseBarDone()（芯片着色 + 两条进度条 + 百分比）
					SetPhaseBarDone();
				}
				_btnStart.Enabled = true;
				bool hasUnfinished = UnfinishedFiles().Count > 0;
				_btnStop.Enabled = hasUnfinished;
				_btnStop.Text = hasUnfinished ? "继续" : "停止";
				_btnOpenOut.Enabled = true;
				// v3.9：转换结果不再弹窗，改状态栏 + 阶段条落定 + 日志总结
				string sum = (_engine.IsCancelled ? "已停止" : "已完成") + "：成功 " + _okCount + " 张，失败 " + _failCount
					+ ((_cancelCount > 0) ? ("，取消 " + _cancelCount + " 张") : "") + ((_returnedCount > 0) ? ("，退回 " + _returnedCount + " 张") : "") + "，总用时 " + FormatElapsed(_runWatch.Elapsed)
					+ (_failCount > 0 ? "（失败文件已在上方列表中标红）" : "");
				// v4.4：失败原因分类摘要（如"图框问题 2、质量核查不通过 1"）——进弹窗与日志；
				// 状态栏/阶段行保持单行原文案（Label 多行会撑高布局，v3.9 已固定行高）
				string breakdown = FailureBreakdown();
				_lblStatus.Text = sum;
				_lblPhaseDetail.Text = _engine.IsCancelled ? "转换已停止。" : "转换完成。" + sum;
				// v4.18：结果落定在状态栏——橙点=已停止，红点=有失败，绿点=全部成功
				if (_stElapsed != null) _stElapsed.Text = "用时 " + FormatElapsed(_runWatch.Elapsed);
				if (_stStatusDot != null)
					_stStatusDot.ForeColor = _engine.IsCancelled ? UiTheme.StatusWarn : (_failCount > 0 ? UiTheme.Danger : UiTheme.Accent);
				// v3.9：正常完成才落定全蓝；中途停止保留"进行到哪一步"的状态
				// v4.1：转换完成弹窗提醒
				// v4.6：两层 if(!_engine.IsCancelled) 合并为一层
				// v4.18 修订二：弹窗改到本方法的**最后**再弹——MessageBox.Show 是模态阻塞调用，
				// 放在中间会让后面的 AppendLog / 计数器归零全部卡住不执行，界面停在"弹窗弹出前"的
				// 中间态（进度百分比 95%、日志缺最后一行"==== 已完成 ===="），用户关掉弹窗前后看到两个样。
				string doneMsg = null;
				if (!_engine.IsCancelled)
				{
					doneMsg = "转换完成！成功 " + _okCount + " 张，失败 " + _failCount + " 张，总用时 " + FormatElapsed(_runWatch.Elapsed);
					if (!string.IsNullOrEmpty(breakdown)) doneMsg += "\n\n失败原因: " + breakdown;
					if (_failCount > 0) doneMsg += "\n\n失败文件已在列表中标红，可点「合并失败文件」集中复制。";
				}
				BgLogger.LogRunEnd(_runStarted, _okCount, _failCount, _cancelCount, _engine.IsCancelled);
				AppendLog("==== " + sum + " ====");
				if (!string.IsNullOrEmpty(breakdown)) AppendLog("失败原因: " + breakdown);
				if (_failCount > 0) AppendLog("提示：失败文件已在上方列表中标红，可点“合并失败文件”集中复制。");
				// v4.18 修订二：本轮结束**不再**把两条进度条清零——阶段条保留完成态、进度条保留 100%，
				// 让"跑完了"这件事在界面上站得住；下一轮点「开始转换」时 SetPhaseBarIdle() 会统一归零。
				// （原实现在这里 Value=0，但 _lblPct 的文字不跟着改，于是留下"空条 + 95%"的矛盾画面。）
				_completed = 0;
				// v4.6：级联赋值拆开（可读性）
				_cancelCount = 0;
				_failCount = 0;
				_okCount = 0;
				// 全部状态落定后再弹模态框（现在它已不挡任何界面刷新）
				if (doneMsg != null)
					MessageBox.Show(this, doneMsg, "转换完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
			}, null);
		});
	}

	private static string FormatElapsed(TimeSpan t)
	{
		int h = (int)t.TotalHours;
		if (h > 0)
		{
			return string.Format("{0}:{1:00}:{2:00}", h, t.Minutes, t.Seconds);
		}
		return string.Format("{0:00}:{1:00}", t.Minutes, t.Seconds);
	}

	// v3.9：移除原 ShowBootDialog/UpdateBootDialog/CloseBootDialog（"正在准备…"弹窗）。
	// 阶段信息全部改在界面内展示：阶段条芯片着色 + 当前阶段详情 Label（_lblPhaseDetail）。

	private void ApplyUpdate(ProgressUpdate u)
	{
		// v4.18：状态栏状态点——运行中绿色
		if (_stStatusDot != null) _stStatusDot.ForeColor = UiTheme.Accent;
		// v3.9：日志行实时追加到界面日志面板（与文件日志同源镜像）
		if (u.LogLine != null) AppendLog(u.LogLine);
		// v3.9：阶段推进（只前进不后退；RunPhase 枚举顺序即流程顺序，
		// 缓存全命中/整批回退走 PhaseSkipped 置灰不打断顺序）
		if (u.Phase > _currentPhase && u.Phase != RunPhase.Done) AdvancePhase(u.Phase, u.PhaseSkipped);
		// v3.9：阶段内提示（识别 x/y、设置页面 x/y 等）刷新到阶段详情行，不再弹窗
		if (u.Booting)
		{
			if (!string.IsNullOrEmpty(u.Note)) _lblPhaseDetail.Text = u.Note;
			// v3.9（双进度条）：阶段内文件级进度（识别/补识别/重试/页面设置）驱动阶段进度条 + 总进度
			if (u.PhaseTotal > 0) UpdatePhaseProgress(u.Phase, u.PhaseIndex, u.PhaseTotal);
			return;
		}
		// v4.18 修订三：超时退回要看得见——显示原因、记入补转集合、计入「退回 N 张」
		bool isTimeoutReturn = u.Status == ItemStatus.Pending && !string.IsNullOrEmpty(u.Note)
			&& u.Note.StartsWith("转换超时");
		if (isTimeoutReturn)
		{
			if (_timeoutReturned.Add(u.FileName)) _returnedCount++;
		}
		else if (u.Status == ItemStatus.Success || u.Status == ItemStatus.Failed || u.Status == ItemStatus.Cancelled)
		{
			_timeoutReturned.Remove(u.FileName);
		}
		
		if (u.Total > 0)
		{
			if (u.Status == ItemStatus.Success || u.Status == ItemStatus.Failed || u.Status == ItemStatus.Cancelled)
			{
				_completed++;
				if (u.Status == ItemStatus.Success)
				{
					_okCount++;
					BgLogger.LogFile(u.FileName, "成功", "");
				}
				else if (u.Status == ItemStatus.Failed)
				{
					_failCount++;
					BgLogger.LogFile(u.FileName, "失败", u.Note);
				}
				else
				{
					_cancelCount++;
					BgLogger.LogFile(u.FileName, "已停止", u.Note);
				}
				// v3.9（双进度条）：出图阶段文件完成即阶段进度（驱动阶段进度条 + 总进度）
				UpdatePhaseProgress(RunPhase.Plot, _completed, u.Total);
			}
			_lblStatus.Text = "共 " + u.Total + " 张 · 成功 " + _okCount + "，失败 " + _failCount + ((_cancelCount > 0) ? ("，取消 " + _cancelCount) : "") + ((_returnedCount > 0) ? ("，退回 " + _returnedCount) : "");
			// v4.18：卡片3 右侧显示当前阶段内的 x/y
			if (_lblPhaseCount != null) _lblPhaseCount.Text = "出图 " + _completed + "/" + u.Total;
		}
		// v3.9：出图阶段的 x/y 进度也刷新阶段详情行
		if (u.Phase == RunPhase.Plot && !string.IsNullOrEmpty(u.Note))
		{
			_lblPhaseDetail.Text = u.Note;
		}
		UpdateRow(u.FileName, u.Status, u.Note);
		}

		// v4.3：从 %APPDATA%\DwgToPdf\settings.json 加载用户设置；首次启动自动生成默认
		private void LoadAppSettings()
	{
		try { _appSettings = AppSettings.Load(); }
		catch { _appSettings = new AppSettings(); }
	}

	/// <summary>v4.6：启动时恢复上次使用状态——输出文件夹、主界面选项（边距/配色/模式/
	/// 显示线宽/质量核查/识别块图框）、窗口大小与位置（含最大化）。恢复失败静默走默认。</summary>
	private void ApplyUiState()
	{
		var s = _appSettings;
		if (s == null) return;
		try
		{
			if (!string.IsNullOrEmpty(s.LastOutputDir) && Directory.Exists(s.LastOutputDir))
			{
				_txtOutput.Text = s.LastOutputDir;
			}
			// v4.18：分段控件回填（0=有边距 / 1=无边距）
			_segMargin.SelectedIndex = s.MarginOn ? 0 : 1;
			if (s.ColorIndex >= 0 && s.ColorIndex < _segColor.ItemCount) _segColor.SelectedIndex = s.ColorIndex;
			if (s.ModeIndex >= 0 && s.ModeIndex < _segMode.ItemCount) _segMode.SelectedIndex = s.ModeIndex;
			_logExpanded = s.LogExpanded;
			_chkLineWeight.Checked = s.LineWeight;
			// v4.19：质检三档回填（越界夹紧到 0..2）
			_segQuality.SelectedIndex = Math.Max(0, Math.Min(2, s.QualityCheckLevel));
			_chkBlockFrame.Checked = s.BlockFrame;
			if (s.WinLeft.HasValue && s.WinTop.HasValue && s.WinWidth.HasValue && s.WinHeight.HasValue)
			{
				var r = new Rectangle(s.WinLeft.Value, s.WinTop.Value, s.WinWidth.Value, s.WinHeight.Value);
				// 防呆：尺寸过小或完全在虚拟屏幕外（换了显示器/断投屏）则不恢复，保持默认居中。
				// v4.18：旧版默认 760×680 —— 新布局在 900 宽以下会被挤死，
				// 老用户上次停在 760 宽时忽略该尺寸一次，改用新默认（settings.json 结构不变）。
				var vs = SystemInformation.VirtualScreen;
				if (r.Width >= 900 && r.Height >= 300 && r.IntersectsWith(vs))
				{
					StartPosition = FormStartPosition.Manual;
					Bounds = r;
				}
			}
			if (s.WinMaximized) WindowState = FormWindowState.Maximized;
		}
		catch { }
	}

	/// <summary>v4.6：关闭窗口时把当前界面状态写回 settings.json（下次启动自动恢复）。
	/// 最大化时记录 RestoreBounds（还原后的正常位置），并单独记录最大化标志。</summary>
	private void SaveUiState()
	{
		var s = _appSettings ?? new AppSettings();
		_appSettings = s;
		try
		{
			s.LastOutputDir = _txtOutput.Text.Trim();
			s.MarginOn = _segMargin.SelectedIndex == 0;
			s.ColorIndex = _segColor.SelectedIndex;
			s.ModeIndex = _segMode.SelectedIndex;
			s.LogExpanded = _logExpanded;
			s.LineWeight = _chkLineWeight.Checked;
			s.QualityCheckLevel = Math.Max(0, Math.Min(2, _segQuality.SelectedIndex));
			s.BlockFrame = _chkBlockFrame.Checked;
			Rectangle r = (WindowState == FormWindowState.Normal) ? Bounds : RestoreBounds;
			s.WinLeft = r.Left;
			s.WinTop = r.Top;
			s.WinWidth = r.Width;
			s.WinHeight = r.Height;
			s.WinMaximized = (WindowState == FormWindowState.Maximized);
			s.Save();
		}
		catch { }
	}

	/// <summary>进度条流动动画：开始时先走 marquee（准备阶段还没有 x/y，用循环流动表示"在跑"），
	/// 一旦引擎报出确定的 x/y 就切回百分比填充 + 高光带循环。</summary>
	private void StartProgressFlow()
	{
		if (_progressTotal == null) return;
		_progressTotal.IsMarquee = true;
		_progressTotal.StartAnimation();
	}

	private void StopProgressFlow()
	{
		if (_progressTotal == null) return;
		_progressTotal.IsMarquee = false;
		_progressTotal.StopAnimation();
	}

	/// <summary>主界面快捷选项（边距/配色/识别模式）切换后的即时反馈与持久化。
	/// v4.18 修订一：原实现只在关窗时 SaveUiState，用户点完分段控件既没有确认、也无从判断
	/// 是否真的生效（这也是"切换没用"的直接来源之一）。现在切换即写盘 + 状态栏回显；
	/// 转换进行中则明确告知"下一轮生效"，避免误解为立即改变当前批次。</summary>
	private void OnQuickOptionChanged(string name, string value)
	{
		if (_uiReady && _lblStatus != null)
		{
			_lblStatus.Text = _converting
				? name + " 已改为「" + value + "」，下一轮转换生效。"
				: name + "：" + value;
		}
		SaveUiState();
	}

	// v4.3：打开设置窗口，编辑后保存到 settings.json 并立即影响下次转换
	// v4.18 修订五：设置窗口新增「出图样式」页（边距/配色/识别/线宽/质量/块图框），
	// 这些值原本在主界面快捷栏。保存后必须同步回隐藏载体控件——Start() 直接读它们。
	private void OpenSettings(object sender, EventArgs e)	{
		using (var dlg = new SettingsForm(_appSettings ?? new AppSettings()))
		{
			if (dlg.ShowDialog(this) == DialogResult.OK && dlg.ResultSettings != null)
			{
				_appSettings = dlg.ResultSettings;
				SyncQuickOptionsFromSettings();
				_lblStatus.Text = "设置已保存：" + AppSettings.DefaultPath;
			}
		}
	}

	/// <summary>v4.18 修订五：把设置窗口保存的六项出图选项同步回隐藏载体控件。
	/// 只回填这 6 个字段，不碰窗口位置/输出目录（那些在 SaveUiState 里管）。</summary>
	private void SyncQuickOptionsFromSettings()
	{
		var s = _appSettings;
		if (s == null) return;
		try
		{
			if (_segMargin != null) _segMargin.SelectedIndex = s.MarginOn ? 0 : 1;
			if (_segColor != null && s.ColorIndex >= 0 && s.ColorIndex < _segColor.ItemCount)
				_segColor.SelectedIndex = s.ColorIndex;
			if (_segMode != null && s.ModeIndex >= 0 && s.ModeIndex < _segMode.ItemCount)
				_segMode.SelectedIndex = s.ModeIndex;
			if (_chkLineWeight != null) _chkLineWeight.Checked = s.LineWeight;
			if (_segQuality != null) _segQuality.SelectedIndex = Math.Max(0, Math.Min(2, s.QualityCheckLevel));
			if (_chkBlockFrame != null) _chkBlockFrame.Checked = s.BlockFrame;
		}
		catch { }
	}

	private void OpenOutputFolder()
	{
		string text = _txtOutput.Text.Trim();
		// v4.17 修订三：PDF 子文件夹改为按批次命名（默认 PDF-时.分.秒，同名再加 -2/-3）——
		// 打开时定位到**最新创建的那个批次文件夹**，多批次时不用用户自己找。
		// 找不到（或异常）则退回输出根目录，与 v4.17 行为兼容。
		string latest = LatestPdfSubFolder(text);
		if (!string.IsNullOrEmpty(latest)) text = latest;
		if (Directory.Exists(text))
		{
			try
			{
				Process.Start("explorer.exe", "\"" + text + "\"");
				return;
			}
			catch
			{
				return;
			}
		}
		MessageBox.Show(this, "输出文件夹不存在。", "提示");
	}

	/// <summary>v4.17 修订三：在输出根目录下找出最新创建的 PDF 批次子文件夹。
	/// 排序键 = CreationTimeUtc（并列再用 LastWriteTimeUtc）；无子目录/异常返回 null。
	/// 只认目录，且按模板前缀优先匹配（模板默认 PDF-MM／dd／HH：mm：ss → 前缀 "PDF-"），
	/// 以免命中用户自建的无关子目录；前缀无匹配时退化为"任意子目录取最新"。</summary>
	private static string LatestPdfSubFolder(string outputRoot)
	{
		try
		{
			if (string.IsNullOrEmpty(outputRoot) || !Directory.Exists(outputRoot)) return null;
			string[] dirs = Directory.GetDirectories(outputRoot);
			if (dirs.Length == 0) return null;
			var settings = AppSettings.Load();
			string prefix = (settings.PdfFolderTemplate ?? "").Trim();
			// 从模板里截出字面前缀（**最靠前的那个占位符**之前）。
			// v4.17 修订三：原先按 token 列表顺序逐个截断，"yyyy/MM/dd/HH/mm/ss" 的固定优先级会让
			// 模板 "dd-MM" 被 "MM" 提前截成 "dd-"（错）。改为取所有占位符的**最小下标**，
			// 与模板书写顺序无关，恒等于"第一个占位符之前"。
			int cut = -1;
			foreach (string tok in new[] { "yyyy", "MM", "dd", "HH", "mm", "ss" })
			{
				int i = prefix.IndexOf(tok, StringComparison.Ordinal);
				if (i >= 0 && (cut < 0 || i < cut)) cut = i;
			}
			if (cut >= 0) prefix = prefix.Substring(0, cut);
			prefix = prefix.Trim();
			var picked = dirs
				.Where(d => prefix.Length == 0 || Path.GetFileName(d).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
				.ToList();
			if (picked.Count == 0) picked = new List<string>(dirs);
			return picked
				.OrderBy(d =>
				{
					try { return Directory.GetCreationTimeUtc(d); } catch { return DateTime.MinValue; }
				})
				.ThenBy(d =>
				{
					try { return Directory.GetLastWriteTimeUtc(d); } catch { return DateTime.MinValue; }
				})
				.Last();
		}
		catch
		{
			return null;
		}
	}

	private async System.Threading.Tasks.Task RunFirstUseSelfCheckAsync()
	{
		if (EnvironmentSelfCheck.PassedBefore())
		{
			return;
		}
		_lblStatus.Text = "首次使用，正在检查本机 AutoCAD 环境…";

		// v2.3.1：自检期间弹窗提示用户，避免误以为程序卡死或反复检查。
		EnvironmentSelfCheck.Result result;
		using (var dlg = new Form
		{
			Text = "环境检查",
			FormBorderStyle = FormBorderStyle.FixedDialog,
			ClientSize = new System.Drawing.Size(380, 96),
			StartPosition = FormStartPosition.CenterScreen,
			TopMost = true,
			ShowInTaskbar = false,
			ControlBox = false,
			MinimizeBox = false,
			MaximizeBox = false
		})
		{
			dlg.Controls.Add(new Label
			{
				Text = "正在检查本机 AutoCAD 环境，请稍候…\n（首次运行或环境变化时执行，将启动一次 AutoCAD 验证）",
				Location = new System.Drawing.Point(10, 10),
				Size = new System.Drawing.Size(360, 40),
				TextAlign = ContentAlignment.MiddleCenter,
				Font = new Font("Microsoft YaHei UI", 10f)
			});
			dlg.Controls.Add(new ProgressBar
			{
				Location = new System.Drawing.Point(12, 60),
				Size = new System.Drawing.Size(356, 22),
				Minimum = 0,
				Maximum = 100,
				Style = ProgressBarStyle.Marquee
			});
			dlg.Show(this);
			try
			{
				result = await System.Threading.Tasks.Task.Run(EnvironmentSelfCheck.Run);
			}
			finally
			{
				try { dlg.Close(); } catch { }
			}
		}
		switch (result)
		{
			case EnvironmentSelfCheck.Result.Ok:
				_lblStatus.Text = "环境自检通过。";
				BgLogger.Info("环境自检通过。" + Environment.NewLine + EnvironmentSelfCheck.LastDetails);
				break;
			case EnvironmentSelfCheck.Result.Warning:
				_lblStatus.Text = "环境自检通过（有警告，详见运行日志）。";
				BgLogger.Warn("环境自检通过但有警告：" + Environment.NewLine + EnvironmentSelfCheck.LastDetails);
				MessageBox.Show(this,
					"环境自检已通过，但发现以下提示：\n\n" + EnvironmentSelfCheck.LastDetails +
					"\n\n警告详情见：\n" + EnvironmentSelfCheck.WarningPath,
					"环境自检警告", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				break;
			case EnvironmentSelfCheck.Result.Repaired:
				_lblStatus.Text = "环境自检修复后通过。";
				BgLogger.Info("环境自检已定向修复 COM 注册并通过。\n" + EnvironmentSelfCheck.LastDetails);
				MessageBox.Show(this,
					"检测到 COM 注册异常，已自动修复并通过。\n\n" + EnvironmentSelfCheck.LastDetails,
					"环境自检", MessageBoxButtons.OK, MessageBoxIcon.Information);
				break;
			case EnvironmentSelfCheck.Result.Failed:
				_lblStatus.Text = "环境自检失败（详见运行日志）。";
				BgLogger.Error("环境自检失败：" + EnvironmentSelfCheck.ReportPath + Environment.NewLine + EnvironmentSelfCheck.LastDetails);
				MessageBox.Show(this,
					"环境自检失败。\n\n" + EnvironmentSelfCheck.LastDetails +
					"\n\n详细修复方法见：\n" + EnvironmentSelfCheck.ReportPath,
					"环境自检失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
				break;
		}
	}
}
