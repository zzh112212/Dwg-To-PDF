using System;
using System.Drawing;
using System.Windows.Forms;

namespace DwgToPdf.Batch;

// ================= 界面布局（v4.18 修订一：二次设计） =================
// 只做布局构建，不含业务逻辑；数据流仍在 MainForm.cs / MainForm.PhaseLog.cs。
//
// 【结构变化】
//   v4.18：三张独立圆角卡片（输入输出 92 / 出图选项 62 / 批次进度 106）+ 工具条 + 三栏
//   v4.19：顶栏 48（应用名 + 全局动作）+ **一张连续工作面板** 240（内部三节，1px 细线分隔）
//          + 工具条 34 + 三栏 + 日志条 32 + 状态栏 26
//   合并的理由：三张同权重卡片各自带标题与彩色竖条，容器比内容更抢眼；合成一张面板后
//   "工具区 / 数据区"二分清楚，视线只需扫一次。
//
// 【动作位置变化】
//   「开始转换」「设置」「停止」「清空清单」全部收到顶栏——主操作定位固定，不再随卡片高度漂移。
//   进度区因此只剩「阶段 + 进度条」两行，高度 106 → 82。
//
// 高度预算（ClientSize 1040×720，96 DPI）：
//   顶栏 48 + 状态栏 26 → 内容区 646（padding 12/10）→ 可用 624
//   工作面板 240 + 间隙 10 / 工具条 34 + 间隙 6 = 290
//   列表区 334 - 日志条 32 = 302 → 表头 34 + 6 行 @46 = 310（略溢出时自动滚动）
internal sealed partial class MainForm
{
    // ---- 布局常量（96 DPI 逻辑像素，赋值时统一过 DpiUtil.Scale）----
    private const int HeaderHeight = 44;
    private const int CardInputHeight = 92;
    private const int CardOptionsHeight = 66;
    private const int CardProgressHeight = 114;
    private const int ToolbarHeight = 34;
    private const int LogBarHeight = 32;
    private const int StatusBarHeight = 26;
    private const int CardGap = 10;
    private const int BaseClientWidth = 1040;
    private const int BaseClientHeight = 720;
    private const int MinClientWidth = 960;
    private const int MinClientHeight = 640;

    private Panel _header;
    private Label _lblAppTitle;
    private Label _lblAppMeta;
    /// <summary>出图选项 6 控件的隐藏载体：控件保留存活（业务逻辑直接读写），界面上不再显示。</summary>
    private CardPanel _hiddenOptionsHost;
    private WorkPanel _workPanel;
    private Panel _listHost;
    private Panel _toolbar;
    private Panel _logBar;
    private SearchBox _searchBox;
    private Label _lblMatch;
    private Label _lblLogSummary;
    private Label _lblLogDot;
    private Button _btnLogTitle;
    private Button _btnLogToggle;
    private Label _stStatusDot;
    private Label _stElapsed;
    private Label _lblPct;
    private Label _lblPhaseRuntime;
    private Label _lblPendingCount;
    private Label _lblSuccessCount;
    private Label _lblFailCount;

    /// <summary>按功能拆分后的总装入口。</summary>
    private void BuildUi()
    {
        BuildHeader();

        CardPanel cardInput = BuildInputCard();
        CardPanel cardProgress = BuildProgressCard();
        cardInput.Dock = DockStyle.Top;
        cardInput.Height = DpiUtil.Scale(CardInputHeight);
        cardProgress.Dock = DockStyle.Top;
        cardProgress.Height = DpiUtil.Scale(CardProgressHeight);
        cardProgress.ShowDivider = false;

        // v4.18 修订五：出图选项 6 个控件从主界面移入「设置」窗口（用户要求"快捷选项收进设置"）。
        // 控件对象本身由 BuildOptionsCard() 创建后挂到隐藏载体，MainForm.cs 里的
        // _segMargin.SelectedIndex / _chkLineWeight.Checked 等读写全部零改动——控件还活着，只是不可见。
        // 隐藏载体放在窗体的 Controls 树里（不放 _workPanel），确保不会被布局高度挤压。
        _hiddenOptionsHost = BuildOptionsCard();
        _hiddenOptionsHost.Visible = false;

        _workPanel = new WorkPanel { Dock = DockStyle.Top, Height = DpiUtil.Scale(CardInputHeight + CardProgressHeight) };
        // Dock=Top 后添加的在上：逆序添加
        _workPanel.Controls.Add(cardProgress);
        _workPanel.Controls.Add(cardInput);

        Panel toolbarWrap = BuildToolbar();
        BuildListRegion();
        BuildLogDrawer();

        _listHost = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Surface };
        // Dock 顺序：Fill 先加，Bottom 后加（后加的先停靠，故日志条落在列表区底部）
        _listHost.Controls.Add(_splitLog);
        _listHost.Controls.Add(_logBar);

        var content = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Background,
            Padding = new Padding(DpiUtil.Scale(12), DpiUtil.Scale(10), DpiUtil.Scale(12), DpiUtil.Scale(10))
        };
        content.Controls.Add(_listHost);
        content.Controls.Add(toolbarWrap);
        content.Controls.Add(_workPanel);
        base.Controls.Add(content);
        base.Controls.Add(BuildStatusBar());
        base.Controls.Add(_header);
        // 隐藏的值载体挂到窗体根，不参与任何可见布局，也不占用高度
        base.Controls.Add(_hiddenOptionsHost);

        UiTheme.Apply(this);
        StylePrimaryControls();
        // UiTheme.Apply 会遍历到 SearchBox 内部的 TextBox 并设成 FixedSingle，
        // 在自绘的圆角框里再套一个直角框（v4.18 起就有的瑕疵）——这里恢复为无边框
        if (_searchBox != null && _searchBox.Input != null)
        {
            _searchBox.Input.BorderStyle = BorderStyle.None;
            _searchBox.Input.BackColor = UiTheme.Surface;
        }
        HookFormEvents();
        SetPhaseBarIdle();
        RefreshListUi();
    }

    // ---------- 0) 顶栏：大标题 + 版本徽章 + 设置 ----------
    // v4.18 修订五（用户要求"大标题 + 版本徽章"）：向参考工具「图纸自动重命名工具」靠拢——
    // 左侧 15pt 粗体大标题紧贴一枚亮蓝底白字的版本徽章，右侧放低频的「设置」入口。
    // 主操作（开始转换/停止/清空）保持在进度卡片底部，不动肌肉记忆。
    private void BuildHeader()
    {
        _header = new Panel
        {
            Dock = DockStyle.Top,
            Height = DpiUtil.Scale(HeaderHeight),
            BackColor = UiTheme.Surface,
            Padding = new Padding(DpiUtil.Scale(18), 0, DpiUtil.Scale(16), 0)
        };
        _header.Paint += delegate (object sender, PaintEventArgs e)
        {
            // 玻璃质感：顶部 1px 高光 + 底部 1px 描边
            using (var hi = new Pen(UiTheme.GlassHighlight, 1))
                e.Graphics.DrawLine(hi, 0, 0, _header.Width, 0);
            using (var pen = new Pen(UiTheme.Divider, 1))
                e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
        };

        // 标题 + 版本徽章：改用 FlowLayoutPanel 自动排布。
        // 之前用 Panel + Layout 事件在子标签 AutoSize 之前就算位置 → 徽章宽高为 0，实测看不见。
        var brand = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            Width = DpiUtil.Scale(320),
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, DpiUtil.Scale(7), 0, 0),
            Margin = new Padding(0)
        };
        _lblAppTitle = new Label
        {
            Text = "DWG 批量转 PDF",
            TextAlign = ContentAlignment.MiddleLeft,
            Font = UiTheme.AppTitleFont,
            ForeColor = UiTheme.Primary,
            BackColor = Color.Transparent,
            AutoSize = true,
            Margin = new Padding(0, 0, DpiUtil.Scale(10), 0)
        };
        _lblAppMeta = new Label
        {
            Text = Program.Version,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = UiTheme.MonoSmallFont,
            ForeColor = Color.White,
            BackColor = UiTheme.Accent,
            AutoSize = true,
            Padding = new Padding(DpiUtil.Scale(8), DpiUtil.Scale(4), DpiUtil.Scale(8), DpiUtil.Scale(4)),
            Margin = new Padding(0, DpiUtil.Scale(5), 0, 0)
        };
        brand.Controls.Add(_lblAppTitle);
        brand.Controls.Add(_lblAppMeta);

        // 设置按钮：固定 76×28，在顶栏右上角垂直居中。
        // 不能用 Dock=Right——Dock 会把按钮高度拉满整个顶栏（实测变成 80×44 的大方块，比例失衡）。
        _btnSettings = new Button { Text = "设置", Width = DpiUtil.Scale(76), Height = DpiUtil.Scale(28), Margin = new Padding(0) };
        _btnSettings.Click += OpenSettings;

        _header.Controls.Add(_btnSettings);
        _header.Controls.Add(brand);
        _header.Layout += delegate
        {
            Rectangle dr = _header.DisplayRectangle;
            _btnSettings.Left = dr.Right - _btnSettings.Width;
            _btnSettings.Top = dr.Top + Math.Max(0, (dr.Height - _btnSettings.Height) / 2);
        };
    }

    // ---------- 1) 输入输出 ----------
    private CardPanel BuildInputCard()
    {
        _grpInput = new CardPanel
        {
            Text = "输入 / 输出",
            Hint = "支持拖拽 · Ctrl+V 粘贴 · Ctrl+Z 撤销",
            Dock = DockStyle.Fill
        };

        // v4.18 修订五：4 列固定布局——标签 78 / 输入框 自适应 / 按钮列A 106 / 按钮列B 106。
        // 原来用 AutoSize 列 + 每个按钮各自 Width（104/120/88/88），导致四个按钮宽度不一、
        // 上下两行对不齐、右侧还留空白（用户实测反馈"按键布局和大小不合理"）。
        // 现在两列等宽 + 按钮 Dock=Fill，同一列上下必然对齐。
        var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2, BackColor = UiTheme.Surface };
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, DpiUtil.Scale(78)));
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, DpiUtil.Scale(106)));
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, DpiUtil.Scale(106)));
        tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

        // 按钮统一填满单元格（Dock=Fill），行高差由 50% 均分保证两行等高
        var btnMargin = new Padding(DpiUtil.Scale(4), DpiUtil.Scale(2), DpiUtil.Scale(4), DpiUtil.Scale(2));

        var lblInput = new Label
        {
            Text = "待转换图纸",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = UiTheme.Muted,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        _txtInput = new TextBox { ReadOnly = true, Dock = DockStyle.Fill, Margin = new Padding(DpiUtil.Scale(2), DpiUtil.Scale(5), DpiUtil.Scale(8), DpiUtil.Scale(5)) };
        UiTheme.StyleInput(_txtInput);

        _btnInput = new Button { Text = "添加文件", Dock = DockStyle.Fill, Margin = btnMargin, ImageAlign = ContentAlignment.MiddleCenter };
        _btnInput.Click += delegate { AddFilesDialog(); };
        _btnInputFolder = new Button { Text = "添加文件夹", Dock = DockStyle.Fill, Margin = btnMargin };
        _btnInputFolder.Click += delegate { AddFolderDialog(); };

        var lblOutput = new Label
        {
            Text = "输出位置",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = UiTheme.Muted,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        _txtOutput = new TextBox { ReadOnly = true, Dock = DockStyle.Fill, Margin = new Padding(DpiUtil.Scale(2), DpiUtil.Scale(5), DpiUtil.Scale(8), DpiUtil.Scale(5)) };
        UiTheme.StyleInput(_txtOutput);

        _btnOutput = new Button { Text = "更改", Dock = DockStyle.Fill, Margin = btnMargin };
        _btnOutput.Click += delegate { PickFolder(_txtOutput, "选择放置生成的 PDF 的输出文件夹"); };
        // 输出位置旁边直接给「打开」——v4.18 里它埋在进度卡片按钮行第四位，离服务对象最远
        _btnOpenOut = new Button { Text = "打开", Dock = DockStyle.Fill, Enabled = false, Margin = btnMargin };
        _btnOpenOut.Click += delegate { OpenOutputFolder(); };

        tbl.Controls.Add(lblInput, 0, 0);
        tbl.Controls.Add(_txtInput, 1, 0);
        tbl.Controls.Add(_btnInput, 2, 0);
        tbl.Controls.Add(_btnInputFolder, 3, 0);
        tbl.Controls.Add(lblOutput, 0, 1);
        tbl.Controls.Add(_txtOutput, 1, 1);
        tbl.Controls.Add(_btnOutput, 2, 1);
        tbl.Controls.Add(_btnOpenOut, 3, 1);
        _grpInput.Controls.Add(tbl);
        return _grpInput;
    }

    // ---------- 2) 出图选项 ----------
    private CardPanel BuildOptionsCard()
    {
        _grpOptions = new CardPanel
        {
            Text = "出图选项",
            Hint = "按图纸图框自动排版",
            Dock = DockStyle.Fill
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = false,
            BackColor = UiTheme.Surface,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        var toolTip = new ToolTip();
        int segH = DpiUtil.Scale(30);

        // 边距：有（居中 10mm）/ 无（贴边）
        flow.Controls.Add(MakeOptionLabel("边距"));
        _segMargin = new SegmentedControl { Height = segH, Margin = new Padding(0, 0, DpiUtil.Scale(16), 0), AccessibleName = "边距" };
        _segMargin.SetItems("有边距", "无边距");
        _segMargin.Width = _segMargin.PreferredWidth;
        _segMargin.SelectedIndex = 0;
        toolTip.SetToolTip(_segMargin, "有边距：图框按 10mm 边距居中打印。\r\n无边距：图框贴纸边打印。");
        flow.Controls.Add(_segMargin);

        // 配色：黑白 / 彩色
        flow.Controls.Add(MakeOptionLabel("配色"));
        _segColor = new SegmentedControl { Height = segH, Margin = new Padding(0, 0, DpiUtil.Scale(16), 0), AccessibleName = "配色" };
        _segColor.SetItems("黑白", "彩色");
        _segColor.Width = _segColor.PreferredWidth;
        _segColor.SelectedIndex = 0;
        toolTip.SetToolTip(_segColor, "出图配色：黑白（monochrome.ctb）/ 彩色（acad.ctb）。");
        // 切换后立刻回写到 settings.json 并在状态栏确认——v4.18 只在关窗时保存，
        // 用户切换后既看不到确认、也怀疑没生效。
        _segColor.SelectedIndexChanged += delegate { OnQuickOptionChanged("配色", _segColor.SelectedIndex == 1 ? "彩色" : "黑白"); };
        flow.Controls.Add(_segColor);

        // 识别模式：通用版 / 公司版
        flow.Controls.Add(MakeOptionLabel("识别"));
        _segMode = new SegmentedControl { Height = segH, Margin = new Padding(0, 0, DpiUtil.Scale(18), 0), AccessibleName = "识别模式" };
        _segMode.SetItems("通用版", "公司版");
        _segMode.Width = _segMode.PreferredWidth;
        _segMode.SelectedIndex = 1;
        toolTip.SetToolTip(_segMode, "通用版：逐层识别图框，通用性强。\r\n公司版：按公司模板库快速匹配，速度更快。");
        _segMode.SelectedIndexChanged += delegate { OnQuickOptionChanged("识别模式", _segMode.SelectedIndex == 1 ? "公司版" : "通用版"); };
        flow.Controls.Add(_segMode);

        _chkLineWeight = new ToggleSwitch
        {
            Text = "线宽",
            Margin = new Padding(0, 4, DpiUtil.Scale(12), 0)
        };
        _chkLineWeight.Width = _chkLineWeight.PreferredWidth;
        toolTip.SetToolTip(_chkLineWeight, "勾选后按图纸线宽显示；默认统一粗细。");

        // 质检档位：关 / 低 / 高（v4.19：原 ToggleSwitch「质量核查」改为三档分段控件）
        flow.Controls.Add(MakeOptionLabel("质检"));
        _segQuality = new SegmentedControl { Height = segH, Margin = new Padding(0, 0, DpiUtil.Scale(16), 0), AccessibleName = "质量核查" };
        _segQuality.SetItems("关", "低", "高");
        _segQuality.Width = _segQuality.PreferredWidth;
        _segQuality.SelectedIndex = 0;
        toolTip.SetToolTip(_segQuality,
            "关：不检查，连 5KB 空文件闸门也关闭（默认，最快）。\r\n" +
            "低：只查文件体积 + PDF 尾部完整。\r\n" +
            "高：全查（体积/纸张尺寸/内容流/页数/尾部完整），需完整读 PDF。");

        _chkBlockFrame = new ToggleSwitch
        {
            Text = "块图框",
            Margin = new Padding(0, 4, 0, 0),
            Checked = false
        };
        _chkBlockFrame.Width = _chkBlockFrame.PreferredWidth;
        toolTip.SetToolTip(_chkBlockFrame, "图框为块（INSERT）的图纸可启用（会明显拖慢识别，实测 +45%）。");

        flow.Controls.Add(_chkLineWeight);
        flow.Controls.Add(_segQuality);
        flow.Controls.Add(_chkBlockFrame);

        _grpOptions.Controls.Add(flow);
        return _grpOptions;
    }

    private static Label MakeOptionLabel(string text)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            Margin = new Padding(0, 7, DpiUtil.Scale(8), 0),
            ForeColor = UiTheme.Muted,
            BackColor = Color.Transparent
        };
    }

    // ---------- 3) 批次进度（含全部动作按钮） ----------
    private CardPanel BuildProgressCard()
    {
        _grpProgress = new CardPanel
        {
            Text = "批次进度",
            Hint = "",
            Dock = DockStyle.Fill
        };

        // 阶段芯片：4 枚等宽横排（v4.18 为 5 枚——"页面设置"已并入出图，见 PhaseOrder 注释）
        var phaseBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = DpiUtil.Scale(22),
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = UiTheme.Surface
        };
        for (int i = 0; i < 4; i++) phaseBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        phaseBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _phaseChips = new PillLabel[4];
        var phaseToolTip = new ToolTip();
        for (int i = 0; i < 4; i++)
        {
            var chip = new PillLabel
            {
                Text = PhaseNames[i],
                TextAlign = ContentAlignment.MiddleCenter,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, DpiUtil.Scale(6), 0),
                AutoEllipsis = true,
                Font = UiTheme.HintFont,
                BackColor = UiTheme.ChipIdle,
                ForeColor = UiTheme.ChipText
            };
            if (i == 3) chip.Margin = new Padding(0);
            phaseToolTip.SetToolTip(chip, PhaseTooltips[i]);
            _phaseChips[i] = chip;
            phaseBar.Controls.Add(chip, i, 0);
        }

        // 主进度条 + 百分比 + 运行信息
        _progressTotal = new FlatProgressBar
        {
            Dock = DockStyle.Fill,
            Minimum = 0,
            Maximum = 100,
            Margin = new Padding(0, 5, DpiUtil.Scale(10), 5),
            BarColor = UiTheme.Accent
        };
        _progressPhase = new FlatProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Margin = new Padding(0),
            BarColor = UiTheme.Blue,
            Visible = false
        };
        _lblPct = new Label
        {
            Text = "0%",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            Font = UiTheme.MonoFont,
            ForeColor = UiTheme.Primary,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };

        var progressRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = DpiUtil.Scale(28),
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 2, 0, 0),
            BackColor = UiTheme.Surface
        };
        progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, DpiUtil.Scale(48)));
        progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, DpiUtil.Scale(150)));
        progressRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        progressRow.Controls.Add(_progressTotal, 0, 0);
        progressRow.Controls.Add(_lblPct, 1, 0);

        _lblPhaseRuntime = new Label
        {
            Text = "",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            Font = UiTheme.MonoSmallFont,
            ForeColor = UiTheme.Muted,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            AutoEllipsis = true
        };
        progressRow.Controls.Add(_lblPhaseRuntime, 2, 0);
        _lblPhaseCount = _lblPhaseRuntime;

        // ---- 动作行：主操作在左（沿用 v4.17/v4.18 的位置记忆），低频的「设置」靠右 ----
        int btnH = DpiUtil.Scale(32);
        _btnStart = new Button { Text = "开始转换", Width = DpiUtil.Scale(120), Height = btnH, Margin = new Padding(0, 0, DpiUtil.Scale(8), 0) };
        _btnStart.Click += delegate { Start(); };
        _btnStop = new Button { Text = "停止", Width = DpiUtil.Scale(76), Height = btnH, Enabled = false, Margin = new Padding(0, 0, DpiUtil.Scale(8), 0) };
        _btnStop.Click += delegate
        {
            if (_converting) { StopRequested(); }
            else { Continue(); }
        };
        _btnClear = new Button { Text = "清空清单", Width = DpiUtil.Scale(100), Height = btnH, Margin = new Padding(0, 0, DpiUtil.Scale(8), 0) };
        _btnClear.Click += delegate { ClearList(); };

        var buttonsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = btnH + DpiUtil.Scale(2),
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0, DpiUtil.Scale(2), 0, 0),
            BackColor = UiTheme.Surface
        };
        for (int i = 0; i < 3; i++) buttonsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttonsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttonsRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        buttonsRow.Controls.Add(_btnStart, 0, 0);
        buttonsRow.Controls.Add(_btnStop, 1, 0);
        buttonsRow.Controls.Add(_btnClear, 2, 0);

        // Dock=Top：后 Add 的显示在最上，故逆序 Add
        _grpProgress.Controls.Add(buttonsRow);
        _grpProgress.Controls.Add(progressRow);
        // v4.18 修订五：阶段芯片整行不再显示（用户选"收敛为进度条+阶段文字"）。
        // phaseBar 及其 4 枚 _phaseChips 对象保留存活——PhaseLog.ResetPhaseBar 仍会改它们的
        // Text/BackColor/ForeColor（不会空引用），只是不挂到可见控件树上。阶段信息由
        // progressRow 第三列的 _lblPhaseRuntime（= _lblPhaseCount）文字承担。
        return _grpProgress;
    }

    // ---------- 4) 工具条（搜索 + 匹配数 + 快捷键提示） ----------
    private Panel BuildToolbar()
    {
        var wrap = new Panel
        {
            Dock = DockStyle.Top,
            Height = DpiUtil.Scale(ToolbarHeight + 6),
            BackColor = UiTheme.Background,
            Padding = new Padding(0, DpiUtil.Scale(6), 0, 0)
        };
        _toolbar = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Background,
            Padding = new Padding(0)
        };

        _searchBox = new SearchBox { Dock = DockStyle.Left, Width = DpiUtil.Scale(300), Height = DpiUtil.Scale(30) };
        _searchBox.QueryChanged += delegate { OnSearchQueryChanged(); };

        _lblMatch = new Label
        {
            Dock = DockStyle.Left,
            Width = DpiUtil.Scale(180),
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(DpiUtil.Scale(12), 0, 0, 0),
            Font = UiTheme.HintFont,
            ForeColor = UiTheme.Muted,
            BackColor = Color.Transparent,
            Text = "共 0 个文件"
        };

        var lblHints = new Label
        {
            Dock = DockStyle.Right,
            Width = DpiUtil.Scale(310),
            TextAlign = ContentAlignment.MiddleRight,
            Font = UiTheme.HintFont,
            ForeColor = UiTheme.DisabledText,
            BackColor = Color.Transparent,
            Text = "Ctrl+F 搜索   Ctrl+V 粘贴   双击定位文件"
        };

        _toolbar.Controls.Add(_lblMatch);
        _toolbar.Controls.Add(_searchBox);
        _toolbar.Controls.Add(lblHints);
        wrap.Controls.Add(_toolbar);
        return wrap;
    }

    // ---------- 5) 三栏列表区 ----------
    private void BuildListRegion()
    {
        _btnCopyPending = new Button { Text = "合并待转换", Enabled = false };
        _btnCopyPending.Click += delegate { CopyPendingToFolder(); };
        _btnCopyFailed = new Button { Text = "合并失败文件", Enabled = false };
        _btnCopyFailed.Click += delegate { CopyFailedToFolder(); };

        _gridPending = BuildGrid(isFail: false);
        _gridSuccess = BuildGrid(isFail: false);
        _gridFail = BuildGrid(isFail: true);
        _gridPending.Dock = DockStyle.Fill;
        _gridSuccess.Dock = DockStyle.Fill;
        _gridFail.Dock = DockStyle.Fill;

        Panel pendingPanel = BuildColumn("待处理", _gridPending,
            _lblEmptyPending = new EmptyStatePanel("暂无待处理图纸", "拖入 DWG 文件，或点上方「添加文件」"),
            out _lblPendingCount, _btnCopyPending, out _lblPending);
        Panel successPanel = BuildColumn("成功", _gridSuccess,
            _lblEmptySuccess = new EmptyStatePanel("暂无成功记录", "转换完成后显示在这里"),
            out _lblSuccessCount, null, out _lblSuccess);
        Panel failPanel = BuildColumn("失败", _gridFail,
            _lblEmptyFail = new EmptyStatePanel("暂无失败记录", "失败原因完整显示在行内"),
            out _lblFailCount, _btnCopyFailed, out _lblFail);

        _splitBottom = new SplitContainer
        {
            Orientation = Orientation.Vertical,
            SplitterWidth = DpiUtil.Scale(1),
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Divider
        };
        _splitBottom.Panel1.BackColor = UiTheme.Surface;
        _splitBottom.Panel2.BackColor = UiTheme.Surface;
        _splitBottom.Panel1.Controls.Add(successPanel);
        _splitBottom.Panel2.Controls.Add(failPanel);

        _splitTop = new SplitContainer
        {
            Orientation = Orientation.Vertical,
            SplitterWidth = DpiUtil.Scale(1),
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Divider
        };
        _splitTop.Panel1.BackColor = UiTheme.Surface;
        _splitTop.Panel2.BackColor = UiTheme.Surface;
        _splitTop.Panel1.Controls.Add(pendingPanel);
        _splitTop.Panel2.Controls.Add(_splitBottom);
    }

    /// <summary>构建一栏：栏头（标题 + 等宽计数 + 次要操作）+ 表格/空状态。</summary>
    private Panel BuildColumn(string title, DataGridView grid, EmptyStatePanel empty, out Label countLabel, Button action, out Label titleLabel)
    {
        var head = new Panel
        {
            Dock = DockStyle.Top,
            Height = DpiUtil.Scale(34),
            // v4.18 修订五：三栏表头改用灰蓝 TableHeader（原来用 SurfaceAlt 近白，用户反馈"太浅"）。
            // 这是主界面三栏的栏头，不是 DataGridView 的内部表头，颜色要在这里生效。
            BackColor = UiTheme.TableHeader,
            Padding = new Padding(DpiUtil.Scale(12), 0, DpiUtil.Scale(8), 0)
        };
        head.Paint += delegate (object sender, PaintEventArgs e)
        {
            using (var pen = new Pen(UiTheme.BorderStrong, 1))
                e.Graphics.DrawLine(pen, 0, head.Height - 1, head.Width, head.Height - 1);
        };

        titleLabel = new Label
        {
            Text = title,
            Dock = DockStyle.Left,
            Width = TextRenderer.MeasureText(title, UiTheme.SectionFont).Width + DpiUtil.Scale(4),
            TextAlign = ContentAlignment.MiddleLeft,
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.Primary,
            BackColor = Color.Transparent
        };
        // 计数用 12pt 等宽：三个栏的数字上下对齐，扫一眼就能比对
        countLabel = new Label
        {
            Text = "0",
            Dock = DockStyle.Left,
            AutoSize = false,
            Width = DpiUtil.Scale(46),
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(DpiUtil.Scale(8), 0, 0, 0),
            Font = UiTheme.MetricFont,
            ForeColor = UiTheme.DisabledText,
            BackColor = Color.Transparent
        };

        head.Controls.Add(countLabel);
        head.Controls.Add(titleLabel);

        if (action != null)
        {
            action.Dock = DockStyle.None;
            action.Width = DpiUtil.Scale(88);
            action.Height = DpiUtil.Scale(24);
            action.Margin = new Padding(0);
            head.Controls.Add(action);
            head.Layout += delegate
            {
                action.Left = Math.Max(0, head.ClientSize.Width - action.Width - DpiUtil.Scale(8));
                action.Top = Math.Max(0, (head.ClientSize.Height - action.Height) / 2);
            };
        }

        var host = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Surface };
        host.Controls.Add(grid);
        host.Controls.Add(empty);
        empty.BringToFront();

        var panel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Surface };
        panel.Controls.Add(host);
        panel.Controls.Add(head);
        return panel;
    }

    // ---------- 6) 日志抽屉（底部固定条 + 可展开日志体） ----------
    private void BuildLogDrawer()
    {
        _txtLog = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BackColor = UiTheme.SurfaceAlt,
            ForeColor = UiTheme.Text,
            Font = UiTheme.MonoFont,
            BorderStyle = BorderStyle.None,
            WordWrap = true
        };
        _txtLog.AppendText("—— 转换日志 ——\r\n开始转换后，引擎日志将实时显示在这里。\r\n");

        _chkAutoScroll = new ToggleSwitch
        {
            Text = "自动滚动",
            Dock = DockStyle.Right,
            Width = DpiUtil.Scale(104),
            Checked = true,
            Margin = new Padding(0)
        };

        var logBody = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.SurfaceAlt, Padding = new Padding(10, 8, 10, 8) };
        logBody.Controls.Add(_txtLog);

        _splitLog = new SplitContainer
        {
            Orientation = Orientation.Horizontal,
            SplitterWidth = DpiUtil.Scale(1),
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Divider,
            Panel1MinSize = DpiUtil.Scale(112),
            Panel2MinSize = DpiUtil.Scale(48)
        };
        _splitLog.Panel1.BackColor = UiTheme.Surface;
        _splitLog.Panel2.BackColor = UiTheme.Surface;
        _splitLog.Panel1.Controls.Add(_splitTop);
        _splitLog.Panel2.Controls.Add(logBody);
        // 默认收起（把高度还给清单）；AppSettings.LogExpanded 决定首次展开与否
        _splitLog.Panel2Collapsed = true;

        // ---- 底部固定条 ----
        _logBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = DpiUtil.Scale(LogBarHeight),
            BackColor = UiTheme.Surface,
            Padding = new Padding(DpiUtil.Scale(12), 0, DpiUtil.Scale(10), 0)
        };
        _logBar.Paint += delegate (object sender, PaintEventArgs e)
        {
            using (var pen = new Pen(UiTheme.Divider, 1))
                e.Graphics.DrawLine(pen, 0, 0, _logBar.Width, 0);
        };

        _btnLogTitle = new Button
        {
            Text = "▸ 日志",
            Dock = DockStyle.Left,
            Width = DpiUtil.Scale(64),
            TextAlign = ContentAlignment.MiddleLeft
        };
        UiTheme.StyleGhostLink(_btnLogTitle, autoSize: false);
        _btnLogTitle.Click += delegate { SetLogExpanded(!_logExpanded); };

        _lblLogDot = new Label
        {
            Text = "●",
            Dock = DockStyle.Left,
            Width = DpiUtil.Scale(16),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Microsoft YaHei UI", 7f),
            ForeColor = UiTheme.DisabledText,
            BackColor = Color.Transparent
        };

        // 摘要位——同时就是 _lblPhaseDetail：ApplyUpdate/RunCore 写入点一行都不用改
        _lblLogSummary = new Label
        {
            Text = "尚无日志 — 开始转换后这里显示最新一行。",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = UiTheme.HintFont,
            ForeColor = UiTheme.Muted,
            BackColor = Color.Transparent,
            AutoEllipsis = true,
            Margin = new Padding(0)
        };
        _lblPhaseDetail = _lblLogSummary;

        _btnLogToggle = new Button
        {
            Text = "展开",
            Dock = DockStyle.Right,
            Width = DpiUtil.Scale(48),
            TextAlign = ContentAlignment.MiddleRight
        };
        UiTheme.StyleGhostLink(_btnLogToggle, autoSize: false);
        _btnLogToggle.Click += delegate { SetLogExpanded(!_logExpanded); };

        // Dock 顺序：Fill 先加；Right 后加的占最右；Left 后加的占最左
        _logBar.Controls.Add(_lblLogSummary);
        _logBar.Controls.Add(_chkAutoScroll);
        _logBar.Controls.Add(_btnLogToggle);
        _logBar.Controls.Add(_lblLogDot);
        _logBar.Controls.Add(_btnLogTitle);
    }

    // ---------- 7) 状态栏（深色收口） ----------
    private Panel BuildStatusBar()
    {
        var bar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = DpiUtil.Scale(StatusBarHeight),
            BackColor = UiTheme.Ink,
            Padding = new Padding(DpiUtil.Scale(14), 0, DpiUtil.Scale(14), 0)
        };
        _stStatusDot = new Label
        {
            Text = "●",
            Dock = DockStyle.Left,
            Width = DpiUtil.Scale(14),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Microsoft YaHei UI", 7f),
            ForeColor = UiTheme.DisabledText,
            BackColor = Color.Transparent
        };
        _lblStatus = new Label
        {
            Text = "就绪 — 添加 DWG 图纸、选择输出位置后点「开始转换」。",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = ColorTranslator.FromHtml("#E5E7EB"),
            BackColor = Color.Transparent,
            Font = UiTheme.HintFont,
            Padding = new Padding(DpiUtil.Scale(6), 0, 0, 0),
            AutoEllipsis = true
        };
        _stElapsed = new Label
        {
            Text = "",
            Dock = DockStyle.Right,
            Width = DpiUtil.Scale(110),
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = UiTheme.InkMuted,
            BackColor = Color.Transparent,
            Font = UiTheme.MonoSmallFont
        };
        var lblVersion = new Label
        {
            Text = Program.Version,
            Dock = DockStyle.Right,
            Width = DpiUtil.Scale(58),
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = UiTheme.InkMuted,
            BackColor = Color.Transparent,
            Font = UiTheme.MonoSmallFont,
            Padding = new Padding(0, 0, DpiUtil.Scale(6), 0)
        };

        bar.Controls.Add(_lblStatus);
        bar.Controls.Add(_stStatusDot);
        bar.Controls.Add(_stElapsed);
        bar.Controls.Add(lblVersion);
        return bar;
    }

    // ---------- 主题细化 ----------
    private void StylePrimaryControls()
    {
        UiTheme.StyleButton(_btnStart, ButtonKind.Primary);
        UiTheme.StyleButton(_btnStop, ButtonKind.Danger);
        UiTheme.StyleButton(_btnClear, ButtonKind.Secondary);
        UiTheme.StyleButton(_btnOpenOut, ButtonKind.Secondary);
        UiTheme.StyleButton(_btnSettings, ButtonKind.Secondary);
        UiTheme.StyleButton(_btnInput, ButtonKind.Secondary);
        UiTheme.StyleButton(_btnInputFolder, ButtonKind.Secondary);
        UiTheme.StyleButton(_btnOutput, ButtonKind.Secondary);
        UiTheme.AttachButtonState(_btnStart, ButtonKind.Primary);
        UiTheme.AttachButtonState(_btnStop, ButtonKind.Danger);
        UiTheme.AttachButtonState(_btnOpenOut, ButtonKind.Secondary);
        // 图标（Segoe MDL2 Assets）：让动作可被一眼识别，而不是全靠读字
        UiTheme.AttachGlyph(_btnStart, UiTheme.GlyphPlay, Color.White);
        UiTheme.AttachGlyph(_btnStop, UiTheme.GlyphStop, UiTheme.Danger);
        UiTheme.AttachGlyph(_btnSettings, UiTheme.GlyphSettings, UiTheme.Text);
        UiTheme.AttachGlyph(_btnClear, UiTheme.GlyphDelete, UiTheme.Text);
        UiTheme.AttachGlyph(_btnInput, UiTheme.GlyphOpenFile, UiTheme.Text);
        UiTheme.AttachGlyph(_btnInputFolder, UiTheme.GlyphFolder, UiTheme.Text);
        UiTheme.AttachGlyph(_btnOutput, UiTheme.GlyphBrowse, UiTheme.Text);
        UiTheme.AttachGlyph(_btnOpenOut, UiTheme.GlyphOpenIn, UiTheme.Text);
        // 栏头次要操作：固定宽度（Dock 定位），不能用 AutoSize
        UiTheme.StyleGhostLink(_btnCopyPending, autoSize: false);
        UiTheme.StyleGhostLink(_btnCopyFailed, autoSize: false);
        _btnCopyPending.TextAlign = ContentAlignment.MiddleRight;
        _btnCopyFailed.TextAlign = ContentAlignment.MiddleRight;
        // v4.18 修订五：栏头换成灰蓝底后，蓝色 GhostLink 对比不足，改深灰（仍在悬停时转亮蓝）
        _btnCopyPending.ForeColor = UiTheme.Muted;
        _btnCopyFailed.ForeColor = UiTheme.Muted;
        // 日志条两个文字按钮走固定宽度（Dock=Left/Right），不能用 AutoSize
        UiTheme.StyleGhostLink(_btnLogTitle, autoSize: false);
        UiTheme.StyleGhostLink(_btnLogToggle, autoSize: false);
        _btnLogTitle.TextAlign = ContentAlignment.MiddleLeft;
        _btnLogToggle.TextAlign = ContentAlignment.MiddleRight;

        // v4.18 修订五：版本徽章必须在这里重上色。
        // UiTheme.Apply() 会把所有「非透明 BackColor 的 Label」强制改回 Transparent（防穿透的历史逻辑），
        // 徽章的亮蓝底因此被抹掉、白字变白底白字——实测截图完全看不见。Apply 之后重设即可。
        if (_lblAppMeta != null)
        {
            _lblAppMeta.BackColor = UiTheme.Accent;
            _lblAppMeta.ForeColor = Color.White;
        }
    }

    // ---------- 表单级事件 ----------
    private void HookFormEvents()
    {
        AllowDrop = true;
        DragEnter += OnDragEnter;
        DragLeave += OnDragLeave;
        DragDrop += OnDragDrop;
        Resize += (senderForm, e) => UpdateListBounds();
        Shown += (senderForm, e) =>
        {
            // 三栏首次显示三等分（SplitContainer 默认 50%/25%/25%，用户反馈不统一）
            if (!_initialListSplitterSet && _splitTop != null && _splitTop.Width > 200)
            {
                try { _splitTop.SplitterDistance = _splitTop.Width / 3; } catch { }
                try { _splitBottom.SplitterDistance = _splitBottom.Width / 2; } catch { }
                _initialListSplitterSet = true;
            }
            SetLogExpanded(_logExpanded);
            UpdateListBounds();
        };
        Shown += async (senderForm, e) => await RunFirstUseSelfCheckAsync();
    }
}
