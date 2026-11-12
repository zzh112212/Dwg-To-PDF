using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DwgToPdf.Batch;

/// <summary>设置窗口（独立 Form）。
///
/// 【v4.18 修订一：重做】
///   ① 视觉与原界面统一：去掉原生 TabControl（WinForms 默认选项卡在这种扁平界面里像另一个软件），
///      改为**左侧导航 + 右侧内容**；窗口 480×350 → 720×520，说明文字不再被截断。
///   ② 分组按"用户要办的事"重排，而不是按技术模块：
///      质量与输出 / 图框识别 / 限制与超时 / 图像质量。
///   ③ **修复写入丢字段**：原 OnOk 直接 new AppSettings()，只填本窗口的 7 个字段，
///      点「确定」会把主界面的配色/边距/识别模式/显示线宽/质量核查/日志展开状态、
///      以及窗口位置与上次输出目录全部抹回默认值——这也是"切换没用"的一个来源。
///      现在改为在原设置基础上只覆盖本窗口负责的字段。
/// 字段值通过 ResultSettings 传回 MainForm，MainForm 启动转换时注入 PrintOptions。</summary>
public class SettingsForm : Form
{
    private readonly AppSettings _original;
    private readonly List<Panel> _pages = new List<Panel>();
    private readonly NavList _nav;
    private readonly Panel _content;
    private Button _btnOk, _btnCancel, _btnReset;

    // 页 1 质量与输出
    private NumericUpDown _numMinFileSize;   // 单位 KB
    private ComboBox _cmbPdfLayout;          // 0=按原文件夹结构 1=全部放在同一文件夹
    private TextBox _txtPdfFolder;           // PDF 子文件夹名称模板

    // 页 2 图框识别
    private TextBox _txtBlockNameInput;
    private ListBox _lstBlocks;

    // 页 3 限制与超时
    private NumericUpDown _numSkipLargeMb;      // MB，0=不限制
    private NumericUpDown _numConvertTimeoutSec; // 秒，0=不限制

    // 页 4 图像质量
    private ComboBox _cmbRasterDpi;

    /// <summary>用户点"保存"后返回的设置对象；"取消"时为 null。</summary>
    public AppSettings ResultSettings { get; private set; }

    public SettingsForm(AppSettings current)
    {
        _original = current ?? new AppSettings();
        AutoScaleMode = AutoScaleMode.None;
        UiTheme.ApplyForm(this);

        Text = "设置";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(DpiUtil.Scale(760), DpiUtil.Scale(560));

        BuildShell(out _nav, out _content);
        BuildPages();
        LoadToUI(_original);

        _nav.SelectedIndex = 0;
        ShowPage(0);
        _nav.SelectedIndexChanged += delegate { ShowPage(_nav.SelectedIndex); };
    }

    // ---------- 外壳：标题 + 左侧导航 + 内容 + 底部按钮 ----------
    private void BuildShell(out NavList nav, out Panel content)
    {
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = DpiUtil.Scale(66),
            BackColor = UiTheme.Surface,
            Padding = new Padding(DpiUtil.Scale(24), 0, DpiUtil.Scale(24), 0)
        };
        header.Controls.Add(new Label
        {
            Text = "设置",
            Dock = DockStyle.Top,
            Height = DpiUtil.Scale(38),
            TextAlign = ContentAlignment.BottomLeft,
            Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold),
            ForeColor = UiTheme.Primary,
            BackColor = Color.Transparent
        });
        header.Controls.Add(new Label
        {
            Text = "修改后立即生效，写入  " + AppSettings.DefaultPath,
            Dock = DockStyle.Bottom,
            Height = DpiUtil.Scale(24),
            TextAlign = ContentAlignment.TopLeft,
            Font = UiTheme.HintFont,
            ForeColor = UiTheme.DisabledText,
            BackColor = Color.Transparent,
            AutoEllipsis = true
        });
        header.Paint += delegate (object s, PaintEventArgs e)
        {
            using (var pen = new Pen(UiTheme.Divider, 1))
                e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };

        nav = new NavList { Dock = DockStyle.Left, Width = DpiUtil.Scale(184) };
        nav.Items.AddRange(new object[] { "质量与输出", "图框识别", "限制与超时", "图像质量" });

        var navHost = new Panel
        {
            Dock = DockStyle.Left,
            Width = DpiUtil.Scale(184),
            BackColor = UiTheme.SurfaceAlt,
            Padding = new Padding(0, DpiUtil.Scale(12), 0, 0)
        };
        navHost.Paint += delegate (object s, PaintEventArgs e)
        {
            using (var pen = new Pen(UiTheme.Divider, 1))
                e.Graphics.DrawLine(pen, navHost.Width - 1, 0, navHost.Width - 1, navHost.Height);
        };
        nav.Dock = DockStyle.Fill;
        navHost.Controls.Add(nav);

        content = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Surface,
            Padding = new Padding(DpiUtil.Scale(28), DpiUtil.Scale(20), DpiUtil.Scale(24), DpiUtil.Scale(12))
        };

        var body = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Surface };
        body.Controls.Add(content);
        body.Controls.Add(navHost);

        // ---- 底部按钮条 ----
        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = DpiUtil.Scale(64),
            BackColor = UiTheme.Background,
            Padding = new Padding(DpiUtil.Scale(24), 0, DpiUtil.Scale(24), 0)
        };
        footer.Paint += delegate (object s, PaintEventArgs e)
        {
            using (var pen = new Pen(UiTheme.Divider, 1))
                e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
        };

        _btnOk = new Button { Text = "保存", Width = DpiUtil.Scale(96), Height = DpiUtil.Scale(34) };
        _btnCancel = new Button { Text = "取消", Width = DpiUtil.Scale(88), Height = DpiUtil.Scale(34) };
        _btnReset = new Button { Text = "恢复默认值", Width = DpiUtil.Scale(104), Height = DpiUtil.Scale(34) };
        _btnOk.Click += OnOk;
        _btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
        _btnReset.Click += OnReset;

        UiTheme.StyleButton(_btnOk, ButtonKind.Primary);
        UiTheme.StyleButton(_btnCancel, ButtonKind.Secondary);
        UiTheme.StyleButton(_btnReset, ButtonKind.Secondary);

        footer.Controls.Add(MakeFooterSlot(_btnOk, DpiUtil.Scale(96), DpiUtil.Scale(8)));
        footer.Controls.Add(MakeFooterSlot(_btnCancel, DpiUtil.Scale(88), 0));
        // 「恢复默认值」靠左，与右侧确认动作拉开距离，避免误点
        var resetSlot = new Panel
        {
            Dock = DockStyle.Left,
            Width = DpiUtil.Scale(104),
            BackColor = Color.Transparent
        };
        _btnReset.Dock = DockStyle.None;
        _btnReset.Width = DpiUtil.Scale(104);
        resetSlot.Controls.Add(_btnReset);
        resetSlot.Layout += delegate
        {
            _btnReset.Left = 0;
            _btnReset.Top = Math.Max(0, (resetSlot.ClientSize.Height - _btnReset.Height) / 2);
        };
        footer.Controls.Add(resetSlot);

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        AcceptButton = _btnOk;
        CancelButton = _btnCancel;
    }

    private static Panel MakeFooterSlot(Control button, int width, int gapRight)
    {
        var slot = new Panel { Dock = DockStyle.Right, Width = width + gapRight, BackColor = Color.Transparent };
        button.Dock = DockStyle.None;
        button.Width = width;
        slot.Controls.Add(button);
        slot.Layout += delegate
        {
            button.Left = 0;
            button.Width = width;
            button.Top = Math.Max(0, (slot.ClientSize.Height - button.Height) / 2);
        };
        return slot;
    }

    // ---------- 内容页 ----------
    private void BuildPages()
    {
        _pages.Add(BuildQualityPage());
        _pages.Add(BuildBlockPage());
        _pages.Add(BuildLimitPage());
        _pages.Add(BuildRasterPage());

        for (int i = _pages.Count - 1; i >= 0; i--)
        {
            _pages[i].Dock = DockStyle.Fill;
            _pages[i].Visible = (i == 0);
            _content.Controls.Add(_pages[i]);
        }
    }

    private void ShowPage(int index)
    {
        if (index < 0 || index >= _pages.Count) return;
        for (int i = 0; i < _pages.Count; i++) _pages[i].Visible = (i == index);
        _pages[index].BringToFront();
    }

    /// <summary>统一的"字段行"构造：左侧标签固定宽，右侧控件填充，说明文字单独一行。</summary>
    private static TableLayoutPanel NewFieldTable(int rows, params int[] rowHeights)
    {
        var t = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 2,
            RowCount = rows,
            BackColor = UiTheme.Surface,
            Margin = new Padding(0),
            Padding = new Padding(0),
            // Dock=Top 且未显式给高度时 TableLayoutPanel 高为 0，行会被压扁、后几行直接看不见
            Height = DpiUtil.Scale(rowHeights.Length > 0 ? Sum(rowHeights) : rows * 32)
        };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, DpiUtil.Scale(210)));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return t;
    }

    private static int Sum(int[] values)
    {
        int total = 0;
        foreach (int v in values) total += v;
        return total;
    }

    private static Label FieldLabel(string text)
    {
        return new Label
        {
            Text = text,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = UiTheme.Text,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
    }

    private static Label FieldHint(string text)
    {
        return new Label
        {
            Text = text,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.TopLeft,
            ForeColor = UiTheme.DisabledText,
            Font = UiTheme.HintFont,
            BackColor = Color.Transparent,
            Margin = new Padding(DpiUtil.Scale(2), DpiUtil.Scale(2), 0, 0)
        };
    }

    private Panel NewPage()
    {
        return new Panel { BackColor = UiTheme.Surface };
    }

    /// <summary>页 1：质量与输出——判定"PDF 是否合格"的阈值 + PDF 落盘结构。</summary>
    private Panel BuildQualityPage()
    {
        Panel page = NewPage();
        var tbl = NewFieldTable(6, 34, 24, 34, 24, 34, 24);
        tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(34)));
        tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(24)));
        tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(34)));
        tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(24)));
        tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(34)));
        tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(24)));

        tbl.Controls.Add(FieldLabel("PDF 最小文件大小（KB）"), 0, 0);
        _numMinFileSize = new NumericUpDown
        {
            Width = DpiUtil.Scale(120),
            Minimum = 1,
            Maximum = 1024 * 10,
            Value = 10,
            Anchor = AnchorStyles.Left
        };
        tbl.Controls.Add(_numMinFileSize, 1, 0);

        var h1 = FieldHint("小于该值即判定内容缺失；另含页尺寸、内容流字节数综合判定。");
        tbl.Controls.Add(h1, 0, 1);
        tbl.SetColumnSpan(h1, 2);

        tbl.Controls.Add(FieldLabel("PDF 输出结构"), 0, 2);
        _cmbPdfLayout = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = DpiUtil.Scale(240),
            Anchor = AnchorStyles.Left
        };
        _cmbPdfLayout.Items.Add("按原文件夹结构");
        _cmbPdfLayout.Items.Add("全部放在同一文件夹");
        tbl.Controls.Add(_cmbPdfLayout, 1, 2);

        var h2 = FieldHint("同目录输出时，同名图纸自动加子目录前缀。");
        tbl.Controls.Add(h2, 0, 3);
        tbl.SetColumnSpan(h2, 2);

        tbl.Controls.Add(FieldLabel("PDF 子文件夹名称"), 0, 4);
        _txtPdfFolder = new TextBox { Width = DpiUtil.Scale(240), MaxLength = 64, Anchor = AnchorStyles.Left };
        tbl.Controls.Add(_txtPdfFolder, 1, 4);

        var h3 = FieldHint("可用 HH/mm/ss、yyyy/MM/dd；分隔符须用全角「：」；留空=默认 PDF-HH：mm：ss。");
        tbl.Controls.Add(h3, 0, 5);
        tbl.SetColumnSpan(h3, 2);

        page.Controls.Add(tbl);
        return page;
    }

    /// <summary>页 2：图框识别——块名逐条管理（回车即添加，不触发窗口"保存"）。</summary>
    private Panel BuildBlockPage()
    {
        Panel page = NewPage();
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 4,
            BackColor = UiTheme.Surface,
            Margin = new Padding(0)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, DpiUtil.Scale(88)));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));                        // 说明
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(34)));     // 输入行
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));                   // 列表
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(42)));     // 删除

        var desc = new Label
        {
            Text = "图框是块（INSERT）时启用。以下为额外补充的块名，公司版识别与通用版识别都会用到。",
            Dock = DockStyle.Fill,
            AutoSize = false,
            Height = DpiUtil.Scale(38),
            ForeColor = UiTheme.Muted,
            Font = UiTheme.HintFont,
            BackColor = Color.Transparent
        };
        root.Controls.Add(desc, 0, 0);
        root.SetColumnSpan(desc, 2);

        _txtBlockNameInput = new TextBox { Dock = DockStyle.Fill, Font = UiTheme.MonoFont };
        _txtBlockNameInput.KeyDown += OnBlockInputKeyDown;
        root.Controls.Add(_txtBlockNameInput, 0, 1);

        var btnAdd = new Button { Text = "添加", Dock = DockStyle.Fill };
        btnAdd.Click += delegate { AddBlockName(); };
        root.Controls.Add(btnAdd, 1, 1);

        _lstBlocks = new ListBox
        {
            Dock = DockStyle.Fill,
            Font = UiTheme.MonoFont,
            IntegralHeight = false,
            HorizontalScrollbar = true,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, DpiUtil.Scale(8), 0, DpiUtil.Scale(8))
        };
        root.Controls.Add(_lstBlocks, 0, 2);
        root.SetColumnSpan(_lstBlocks, 2);

        var btnRemove = new Button { Text = "删除选中", Width = DpiUtil.Scale(96), Anchor = AnchorStyles.Left };
        btnRemove.Click += delegate
        {
            if (_lstBlocks.SelectedItem != null) _lstBlocks.Items.Remove(_lstBlocks.SelectedItem);
        };
        root.Controls.Add(btnRemove, 0, 3);

        page.Controls.Add(root);
        return page;
    }

    /// <summary>页 3：限制与超时——超过阈值退回「待处理」，而不是判失败。</summary>
    private Panel BuildLimitPage()
    {
        Panel page = NewPage();
        var tbl = NewFieldTable(4, 34, 24, 34, 24);
        tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(34)));
        tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(24)));
        tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(34)));
        tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(24)));

        tbl.Controls.Add(FieldLabel("文件超过多少 MB 退回待转换"), 0, 0);
        _numSkipLargeMb = new NumericUpDown
        {
            Width = DpiUtil.Scale(120),
            Minimum = 0m,
            Maximum = 100000m,
            Increment = 10m,
            Value = 0m,
            Anchor = AnchorStyles.Left
        };
        tbl.Controls.Add(_numSkipLargeMb, 1, 0);

        var h1 = FieldHint("0 表示不限制。超限文件不判失败，退回「待处理」栏。");
        tbl.Controls.Add(h1, 0, 1);
        tbl.SetColumnSpan(h1, 2);

        tbl.Controls.Add(FieldLabel("单张转换超过多少秒退回待处理"), 0, 2);
        _numConvertTimeoutSec = new NumericUpDown
        {
            Width = DpiUtil.Scale(120),
            Minimum = 0m,
            Maximum = 36000m,
            Increment = 10m,
            Value = 0m,
            Anchor = AnchorStyles.Left
        };
        tbl.Controls.Add(_numConvertTimeoutSec, 1, 2);

        var h2 = FieldHint("0 表示不限制。设置过小会导致大量图纸退回；单张正常约 10~30 秒。");
        tbl.Controls.Add(h2, 0, 3);
        tbl.SetColumnSpan(h2, 2);

        page.Controls.Add(tbl);
        return page;
    }

    /// <summary>页 4：图像质量——仅对含 IMAGE 实体的图纸生效。</summary>
    private Panel BuildRasterPage()
    {
        Panel page = NewPage();
        var tbl = NewFieldTable(2, 34, 24);
        tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(34)));
        tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, DpiUtil.Scale(24)));

        tbl.Controls.Add(FieldLabel("含图片图纸的高清出图"), 0, 0);
        _cmbRasterDpi = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = DpiUtil.Scale(240),
            Anchor = AnchorStyles.Left
        };
        _cmbRasterDpi.Items.Add("关闭（按原方式出图）");
        _cmbRasterDpi.Items.Add("1200 dpi");
        _cmbRasterDpi.Items.Add("2400 dpi（推荐）");
        _cmbRasterDpi.Items.Add("4800 dpi（更慢，矢量更细）");
        tbl.Controls.Add(_cmbRasterDpi, 1, 0);

        var h1 = FieldHint("仅对含图片的图纸生效；这类图纸改走打印通道，单张较慢。");
        tbl.Controls.Add(h1, 0, 1);
        tbl.SetColumnSpan(h1, 2);

        page.Controls.Add(tbl);
        return page;
    }

    /// <summary>回车在块名输入框内执行"添加"，不触发窗口 AcceptButton（保存）。</summary>
    private void OnBlockInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            AddBlockName();
        }
    }

    /// <summary>把输入框中的块名加入列表（去重、忽略大小写；分隔符字符不允许）。</summary>
    private void AddBlockName()
    {
        string name = _txtBlockNameInput.Text.Trim();
        if (name.Length == 0) return;
        if (name.Contains(',') || name.Contains(';'))
        {
            MessageBox.Show(this, "块名不能包含逗号或分号。", "设置",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        bool exists = _lstBlocks.Items.Cast<string>()
            .Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
        if (!exists) _lstBlocks.Items.Add(name);
        _txtBlockNameInput.Text = "";
        _txtBlockNameInput.Focus();
    }

    private void LoadToUI(AppSettings s)
    {
        // KB 显示：bytes / 1024；夹紧到控件 Min/Max——settings.json 手写越界值（0 或超上限）时打开窗口会崩
        _numMinFileSize.Value = Math.Max(_numMinFileSize.Minimum,
            Math.Min(_numMinFileSize.Maximum, s.QualityMinFileSizeBytes / 1024));

        _lstBlocks.Items.Clear();
        if (s.ExtraBlockNames != null)
        {
            foreach (var n in s.ExtraBlockNames) _lstBlocks.Items.Add(n);
        }

        _cmbPdfLayout.SelectedIndex = s.PdfFlatOutput ? 1 : 0;
        _txtPdfFolder.Text = string.IsNullOrWhiteSpace(s.PdfFolderTemplate)
            ? AppSettings.PdfFolderTemplateDefault : s.PdfFolderTemplate;

        decimal skipMb = (decimal)((double)Math.Max(0, s.MaxDwgSizeBytes) / 1024.0 / 1024.0);
        _numSkipLargeMb.Value = Math.Max(_numSkipLargeMb.Minimum, Math.Min(_numSkipLargeMb.Maximum, skipMb));
        _numConvertTimeoutSec.Value = Math.Max(_numConvertTimeoutSec.Minimum,
            Math.Min(_numConvertTimeoutSec.Maximum, s.ConvertTimeoutSeconds));

        int rIdx = Array.IndexOf(PrintQuality.RasterDpiChoices, s.RasterImageDpi);
        if (rIdx < 0) rIdx = Array.IndexOf(PrintQuality.RasterDpiChoices, PrintQuality.RasterDpiDefault);
        _cmbRasterDpi.SelectedIndex = rIdx < 0 ? 0 : rIdx;
    }

    private void OnOk(object sender, EventArgs e)
    {
        // v4.18 修订一：**在原设置基础上覆盖本窗口负责的字段**。
        // 原实现 new AppSettings() 只填 7 个字段，点「保存」会把主界面选项
        // （MarginOn / ColorIndex / ModeIndex / LineWeight / QualityCheck / BlockFrame /
        //  LogExpanded）以及窗口位置、上次输出目录统统抹成默认值——
        // 用户看到的现象是"改了配色，点个设置又变回黑白"。
        var s = new AppSettings
        {
            // —— 本窗口负责 ——
            QualityMinFileSizeBytes = (int)_numMinFileSize.Value * 1024,
            ExtraBlockNames = _lstBlocks.Items.Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            PdfFlatOutput = _cmbPdfLayout.SelectedIndex == 1,
            PdfFolderTemplate = (_txtPdfFolder.Text ?? "").Trim(),
            MaxDwgSizeBytes = (long)(_numSkipLargeMb.Value * 1024m * 1024m),
            ConvertTimeoutSeconds = (int)_numConvertTimeoutSec.Value,
            RasterImageDpi = PrintQuality.RasterDpiChoices[
                (_cmbRasterDpi.SelectedIndex >= 0 && _cmbRasterDpi.SelectedIndex < PrintQuality.RasterDpiChoices.Length)
                    ? _cmbRasterDpi.SelectedIndex : 3],

            // —— 从原设置继承（主界面选项 / 窗口状态）——
            LastOutputDir = _original.LastOutputDir,
            MarginOn = _original.MarginOn,
            ColorIndex = _original.ColorIndex,
            ModeIndex = _original.ModeIndex,
            LineWeight = _original.LineWeight,
            QualityCheck = _original.QualityCheck,
            BlockFrame = _original.BlockFrame,
            LogExpanded = _original.LogExpanded,
            WinLeft = _original.WinLeft,
            WinTop = _original.WinTop,
            WinWidth = _original.WinWidth,
            WinHeight = _original.WinHeight,
            WinMaximized = _original.WinMaximized
        };
        s.Save(); // 立即持久化
        ResultSettings = s;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void OnReset(object sender, EventArgs e)
    {
        // 填回默认，但不立即保存（需点「保存」才写文件）
        LoadToUI(new AppSettings());
    }
}

/// <summary>设置窗口左侧导航：自绘项，选中态为浅蓝底 + 2px 强调竖条 + 强调色文字。</summary>
internal sealed class NavList : ListBox
{
    public NavList()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        BorderStyle = BorderStyle.None;
        IntegralHeight = false;
        ItemHeight = DpiUtil.Scale(40);
        BackColor = UiTheme.SurfaceAlt;
        ForeColor = UiTheme.Muted;
        Font = UiTheme.BaseFont;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count) return;
        Graphics g = e.Graphics;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        Rectangle r = e.Bounds;

        using (var back = new SolidBrush(selected ? UiTheme.AccentSoft : UiTheme.SurfaceAlt))
            g.FillRectangle(back, r);

        if (selected)
        {
            using (var bar = new SolidBrush(UiTheme.Accent))
                g.FillRectangle(bar, r.X, r.Y + DpiUtil.Scale(9), DpiUtil.Scale(2), r.Height - DpiUtil.Scale(18));
        }

        var textRect = new Rectangle(r.X + DpiUtil.Scale(16), r.Y, r.Width - DpiUtil.Scale(20), r.Height);
        TextRenderer.DrawText(g, Items[e.Index].ToString(),
            selected ? UiTheme.SectionFont : UiTheme.BaseFont,
            textRect,
            selected ? UiTheme.Accent : UiTheme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}
