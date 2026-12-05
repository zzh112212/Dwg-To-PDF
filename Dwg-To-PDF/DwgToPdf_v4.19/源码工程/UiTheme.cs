using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DwgToPdf.Batch;

internal enum ButtonKind
{
    Primary,
    Secondary,
    Danger,
    Subtle
}

/// <summary>界面视觉令牌与自绘控件。
///
/// 【v4.18 修订一：二次设计】设计取向——「工业仪表 / 瑞士栅格」：
///
///   ① 去掉「三张圆角卡片」堆叠。三张同权重卡片 + 各自标题 + 彩色竖条，是典型的
///      AI 味排版：容器比内容更醒目。改为**一张连续工作面板**，内部靠 1px 细线分节、
///      小节标题降为 8pt 灰字——容器退后，内容前置。
///   ② 收敛为**单一强调色**（钢蓝 #2F5FE0）。v4.18 同时用绿 #047857 / 蓝 #2563EB /
///      深蓝 #1E3A5F 三种强调色，视线没有落点；绿红只保留给「成功/失败」语义。
///   ③ 中性色偏冷且分层更细（5 级文字层级），标题用近黑而非纯黑，避免硬边。
///   ④ 数字一律等宽字体（Consolas）——计数、百分比、用时、版本，读起来像仪表读数，
///      数位变化时不会左右跳动。
///   ⑤ 分段控件选中态改**深石墨实心 + 白字**（对比度 14.8:1），彻底解决"切换了看不出来"。
///   ⑥ 进度条恢复**流动光带**（斜向高光循环掠过），未知进度时走 marquee。</summary>
internal static class UiTheme
{
    // ---------- 中性色（偏冷、层次细）----------
    // v4.18 修订五（用户反馈"太浅了"）：整体中性色加深一档，拉开白卡片与页面底、表头与正文、
    // 描边与填充的对比。原则：文字对比度全部 ≥ 7:1（WCAG AAA 正文级），描边可见但不抢内容。
    public static readonly Color Background = ColorTranslator.FromHtml("#EBEFF5");
    public static readonly Color Surface = Color.White;
    public static readonly Color SurfaceAlt = ColorTranslator.FromHtml("#F5F7FA");
    public static readonly Color Border = ColorTranslator.FromHtml("#D8DEE8");
    public static readonly Color BorderStrong = ColorTranslator.FromHtml("#BFC7D4");
    /// <summary>v4.18 修订四：表格表头底色（灰蓝，参考工具「灰蓝底粗体表头」）。</summary>
    public static readonly Color TableHeader = ColorTranslator.FromHtml("#D8E1EE");
    public static readonly Color Divider = ColorTranslator.FromHtml("#DFE4ED");

    // ---------- 玻璃质感 / 轻拟物（GDI+ 模拟，不依赖 DWM 真毛玻璃）----------
    /// <summary>顶部 1px 高光基色；绘制时按 alpha≈200 使用。</summary>
    public static readonly Color GlassHighlight = ColorTranslator.FromHtml("#FFFFFF");
    /// <summary>极淡描边：圆角面板 / 控件外沿，避免系统灰硬边。v4.18 修订五加深一档，让卡片轮廓立得住。</summary>
    public static readonly Color GlassEdge = ColorTranslator.FromHtml("#C8D2E3");
    /// <summary>极淡投影：仅用于面板底边内侧 2px 渐变，不越出控件边界。v4.18 修订五 alpha 18→32，浮起感更明确。</summary>
    public static readonly Color GlassShadow = Color.FromArgb(32, 31, 41, 55);
    public static readonly Color TableAlt = ColorTranslator.FromHtml("#F7F9FC");

    // ---------- 文字（5 级）----------
    public static readonly Color Primary = ColorTranslator.FromHtml("#111318");
    public static readonly Color Text = ColorTranslator.FromHtml("#1B1F27");
    public static readonly Color Muted = ColorTranslator.FromHtml("#48505F");
    public static readonly Color SubText = ColorTranslator.FromHtml("#48505F");
    public static readonly Color DisabledText = ColorTranslator.FromHtml("#78808F");
    /// <summary>小节标题专用（比 DisabledText 更深一点，保证 8pt 小字可读）。</summary>
    public static readonly Color SectionLabel = ColorTranslator.FromHtml("#6B7382");

    // ---------- 唯一强调色：亮蓝（v4.18 修订四：向参考工具「图纸重命名工具」靠拢）----------
    // 原钢蓝 #2F5FE0 → 亮蓝 #2F6DF6；hover/pressed/soft 同步取亮蓝梯度，避免主按钮与浅底脱节。
    public static readonly Color Accent = ColorTranslator.FromHtml("#2F6DF6");
    public static readonly Color AccentHover = ColorTranslator.FromHtml("#215AD9");
    public static readonly Color AccentPressed = ColorTranslator.FromHtml("#1A49B0");
    public static readonly Color AccentSoft = ColorTranslator.FromHtml("#EFF3FF");
    public static readonly Color AccentSoftHover = ColorTranslator.FromHtml("#DCE7FF");
    public static readonly Color Blue = ColorTranslator.FromHtml("#2F6DF6");
    /// <summary>分段控件选中段底色（深石墨，比标题更沉，形成"当前值"的实心锚点）。</summary>
    public static readonly Color SegmentActive = ColorTranslator.FromHtml("#1F2430");

    // ---------- 语义色（只表达状态）----------
    public static readonly Color Danger = ColorTranslator.FromHtml("#D92D20");
    public static readonly Color DangerSoft = ColorTranslator.FromHtml("#FEF3F2");
    public static readonly Color DangerBorder = ColorTranslator.FromHtml("#FDA29B");
    public static readonly Color FailSubText = ColorTranslator.FromHtml("#B42318");
    public static readonly Color Success = ColorTranslator.FromHtml("#0E9F6E");
    public static readonly Color SuccessSoft = ColorTranslator.FromHtml("#ECFDF5");
    public static readonly Color SuccessText = ColorTranslator.FromHtml("#067647");
    public static readonly Color InfoSoft = ColorTranslator.FromHtml("#EEF2FE");
    public static readonly Color InfoText = ColorTranslator.FromHtml("#1D4ED8");
    public static readonly Color StatusWarn = ColorTranslator.FromHtml("#B54708");

    // ---------- 胶囊 / 轨道 / 链接 ----------
    public static readonly Color ChipIdle = ColorTranslator.FromHtml("#EAEDF2");
    public static readonly Color ChipText = ColorTranslator.FromHtml("#3F4653");
    public static readonly Color GhostLink = ColorTranslator.FromHtml("#2F6DF6");
    public static readonly Color GhostLinkHover = ColorTranslator.FromHtml("#215AD9");
    public static readonly Color ProgressTrack = ColorTranslator.FromHtml("#C6CDD9");
    public static readonly Color DragHighlight = ColorTranslator.FromHtml("#2F6DF6");
    /// <summary>深色状态栏底色。</summary>
    public static readonly Color Ink = ColorTranslator.FromHtml("#16181D");
    public static readonly Color InkMuted = ColorTranslator.FromHtml("#8A909C");

    /// <summary>面板圆角半径（96 DPI 逻辑值）。v4.18 修订五：恢复 6px 小圆角，配合 GDI+ 模拟玻璃 + 轻拟物风格。</summary>
    public const int RadiusCard = 6;
    /// <summary>控件圆角半径。v4.18 修订五：恢复 6px 小圆角，与面板保持一致。</summary>
    public const int RadiusControl = 6;
    /// <summary>统一控件高度（96 DPI 逻辑值）。</summary>
    public const int ControlHeight = 32;

    // ---------- 字体 ----------
    public static readonly Font BaseFont = new Font("Microsoft YaHei UI", 9f);
    public static readonly Font ButtonFont = new Font("Microsoft YaHei UI", 9f);
    public static readonly Font SectionFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
    /// <summary>小节标题（8pt 加粗，色淡，只做定位不做竞争）。</summary>
    public static readonly Font CardTitleFont = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold);
    /// <summary>应用名（顶栏）。v4.18 修订四：加大到 15f（参考工具「大号加粗深藏蓝标题」观感）。</summary>
    public static readonly Font AppTitleFont = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold);
    public static readonly Font HintFont = new Font("Microsoft YaHei UI", 8.5f);
    public static readonly Font TableHeaderFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
    public static readonly Font MonoFont = new Font("Consolas", 9f);
    public static readonly Font MonoSmallFont = new Font("Consolas", 8.5f);
    public static readonly Font RowTitleFont = new Font("Microsoft YaHei UI", 9f);
    public static readonly Font RowSubFont = new Font("Microsoft YaHei UI", 8.25f);
    /// <summary>计数（120/88/3）用等宽数字，三栏对齐不跳动。</summary>
    public static readonly Font CountFont = new Font("Consolas", 8.5f);
    /// <summary>栏头计数徽标（12pt 等宽）。</summary>
    public static readonly Font MetricFont = new Font("Consolas", 12f, FontStyle.Bold);
    /// <summary>顶栏工具按钮。</summary>
    public static readonly Font ToolButtonFont = new Font("Microsoft YaHei UI", 8.5f);

    public static void ApplyForm(Form form)
    {
        form.BackColor = Background;
        form.Font = BaseFont;
    }

    // ================= 图标（Segoe MDL2 Assets，Win10/11 自带） =================
    /// <summary>图标字符：来自 Windows 自带 Segoe MDL2 Assets 字体。
    /// 不引外部图片资源：程序仍是单 exe，图标随 DPI 缩放不失真。</summary>
    private const string IconFontName = "Segoe MDL2 Assets";
    public const string GlyphPlay = "\uE768";      // ▶ 播放
    public const string GlyphStop = "\uE71A";      // ■ 停止
    public const string GlyphSettings = "\uE713";  // ⚙ 设置
    public const string GlyphDelete = "\uE74D";    // 清空
    public const string GlyphFolder = "\uE8B7";    // 文件夹
    public const string GlyphOpenFile = "\uE8E5";  // 添加文件
    public const string GlyphBrowse = "\uE8A5";    // 浏览/更改
    public const string GlyphOpenIn = "\uE8A7";    // 打开
    public const string GlyphSearch = "\uE721";    // 放大镜

    /// <summary>把字体图标渲染成位图（透明底）。字体缺失时返回 null，按钮自动退化为纯文字。</summary>
    public static Bitmap Glyph(string code, Color color, int pixelSize)
    {
        try
        {
            int px = Math.Max(8, pixelSize);
            var bmp = new Bitmap(px, px);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (var font = new Font(IconFontName, px * 0.86f, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var brush = new SolidBrush(color))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(code, font, brush, new RectangleF(0, 0, px, px), sf);
                }
            }
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>给按钮加前置图标（图标在文字左侧，整体居中）。</summary>
    public static void AttachGlyph(Button button, string code, Color color, int logicalSize = 14)
    {
        try
        {
            Bitmap icon = Glyph(code, color, DpiUtil.Scale(logicalSize));
            if (icon == null) return;
            button.Image = icon;
            button.ImageAlign = ContentAlignment.MiddleCenter;
            button.TextAlign = ContentAlignment.MiddleCenter;
            button.TextImageRelation = TextImageRelation.ImageBeforeText;
            button.Padding = new Padding(0, 0, 0, 0);
        }
        catch { }
    }

    /// <summary>按钮：无描边圆角块，靠底色而非边框表达层级。Region 裁切实现圆角。</summary>
    public static void StyleButton(Button button, ButtonKind kind = ButtonKind.Secondary)
    {
        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.Font = ButtonFont;
        button.Cursor = Cursors.Hand;
        button.TextAlign = ContentAlignment.MiddleCenter;
        button.FlatAppearance.BorderSize = 0;
        switch (kind)
        {
            case ButtonKind.Primary:
                button.BackColor = Accent;
                button.ForeColor = Color.White;
                button.FlatAppearance.MouseOverBackColor = AccentHover;
                button.FlatAppearance.MouseDownBackColor = AccentPressed;
                break;
            case ButtonKind.Danger:
                button.BackColor = Surface;
                button.ForeColor = Danger;
                button.FlatAppearance.BorderSize = 1;
                button.FlatAppearance.BorderColor = BorderStrong;
                button.FlatAppearance.MouseOverBackColor = DangerSoft;
                button.FlatAppearance.MouseDownBackColor = ColorTranslator.FromHtml("#FEE4E2");
                break;
            case ButtonKind.Subtle:
                button.BackColor = ChipIdle;
                button.ForeColor = DisabledText;
                button.FlatAppearance.MouseOverBackColor = ChipIdle;
                button.FlatAppearance.MouseDownBackColor = ChipIdle;
                break;
            default:
                // v4.18 修订四：次按钮改「白底灰边」，向参考工具「清空列表」按钮靠拢（直角、细边框）。
                button.BackColor = Surface;
                button.ForeColor = SubText;
                button.FlatAppearance.BorderSize = 1;
                button.FlatAppearance.BorderColor = BorderStrong;
                button.FlatAppearance.MouseOverBackColor = TableAlt;
                button.FlatAppearance.MouseDownBackColor = Divider;
                break;
        }
        RoundButtonRegion(button);
        if (button.Tag as string != "rounded")
        {
            button.Tag = "rounded";
            button.SizeChanged += delegate { RoundButtonRegion(button); };
        }
    }

    /// <summary>
    /// v4.18 修订四：按钮改直角（向参考工具靠拢）。RadiusControl=0 时清空 Region，
    /// 让 WinForms 原生矩形边框生效；>0 时保留旧圆角裁切（便于按 RadiusControl 一行切回）。
    /// </summary>
    private static void RoundButtonRegion(Button button)
    {
        try
        {
            // 用环境变量作为运行时开关（避免 const 判定产生 CS0162 不可达警告）：
            // 默认直角；DWGTOPDF_UI_ROUND=1 时按 RadiusControl 恢复圆角。
            bool rounded = System.Environment.GetEnvironmentVariable("DWGTOPDF_UI_ROUND") == "1" && RadiusControl > 0;
            if (!rounded) { button.Region = null; return; }
            int r = DpiUtil.Scale(RadiusControl);
            if (button.Width <= 2 || button.Height <= 2) return;
            using (GraphicsPath path = PillLabel.RoundedRect(new Rectangle(0, 0, button.Width, button.Height), r))
                button.Region = new Region(path);
        }
        catch { }
    }

    public static void StyleSmallButton(Button button)
    {
        StyleButton(button, ButtonKind.Secondary);
        button.Font = HintFont;
        button.AutoSize = true;
        button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        button.Padding = new Padding(7, 2, 7, 2);
        button.Margin = new Padding(0, 4, 6, 4);
        button.MinimumSize = new Size(0, 24);
    }

    /// <summary>文字按钮（GhostLink）——去边框去底色，仅文字着色，用于栏头次要操作。</summary>
    /// <param name="autoSize">栏头按钮按文字自适应；日志条上的按钮需要固定宽度，传 false。</param>
    public static void StyleGhostLink(Button button, bool autoSize = true)
    {
        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.Font = HintFont;
        button.Cursor = Cursors.Hand;
        button.TextAlign = ContentAlignment.MiddleCenter;
        button.AutoSize = autoSize;
        button.AutoSizeMode = autoSize ? AutoSizeMode.GrowAndShrink : AutoSizeMode.GrowOnly;
        button.BackColor = Color.Transparent;
        button.ForeColor = button.Enabled ? GhostLink : DisabledText;
        button.Padding = autoSize ? new Padding(6, 2, 6, 2) : new Padding(0);
        button.Margin = autoSize ? new Padding(2, 0, 2, 0) : new Padding(0);
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = AccentSoft;
        button.FlatAppearance.MouseDownBackColor = AccentSoftHover;
    }

    /// <summary>按启用状态切换主/危险/次按钮样式，禁用时退为低对比的 Subtle 样式。</summary>
    public static void AttachButtonState(Button button, ButtonKind enabledKind)
    {
        button.EnabledChanged += delegate
        {
            StyleButton(button, button.Enabled ? enabledKind : ButtonKind.Subtle);
        };
        if (!button.Enabled) StyleButton(button, ButtonKind.Subtle);
    }

    public static void StyleInput(Control control)
    {
        if (control is TextBox textBox)
        {
            textBox.BorderStyle = BorderStyle.FixedSingle;
            textBox.BackColor = textBox.ReadOnly ? SurfaceAlt : Surface;
            textBox.ForeColor = Text;
            textBox.Font = BaseFont;
        }
        else if (control is ComboBox comboBox)
        {
            comboBox.FlatStyle = FlatStyle.Flat;
            comboBox.BackColor = Surface;
            comboBox.ForeColor = Text;
            comboBox.Font = BaseFont;
        }
        else if (control is NumericUpDown numeric)
        {
            numeric.BorderStyle = BorderStyle.FixedSingle;
            numeric.BackColor = Surface;
            numeric.ForeColor = Text;
            numeric.Font = BaseFont;
        }
        else if (control is ListBox listBox)
        {
            listBox.BorderStyle = BorderStyle.FixedSingle;
            listBox.BackColor = Surface;
            listBox.ForeColor = Text;
        }
    }

    public static void StyleToggle(ButtonBase button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.ForeColor = Text;
        button.Font = BaseFont;
        button.BackColor = Color.Transparent;
        button.Cursor = Cursors.Hand;
    }

    public static void StyleLabel(Label label, bool muted = false)
    {
        label.ForeColor = muted ? Muted : Text;
        label.BackColor = Color.Transparent;
    }

    public static void AttachHeaderBorder(Panel panel)
    {
        panel.Paint += delegate (object sender, PaintEventArgs e)
        {
            using (var pen = new Pen(Border, 1))
                e.Graphics.DrawLine(pen, 0, panel.Height - 1, panel.Width, panel.Height - 1);
        };
    }

    /// <summary>递归应用基础主题；主/次按钮、卡片和阶段芯片在各自构建处再细化。</summary>
    public static void Apply(Control root)
    {
        foreach (Control control in root.Controls)
        {
            if (control is Button button)
            {
                StyleButton(button);
            }
            else if (control is TextBox || control is ComboBox || control is NumericUpDown || control is ListBox)
            {
                StyleInput(control);
            }
            else if (control is CheckBox checkBox)
            {
                StyleToggle(checkBox);
            }
            else if (control is RadioButton radioButton)
            {
                StyleToggle(radioButton);
            }
            else if (control is TabPage tabPage)
            {
                tabPage.BackColor = Surface;
            }
            else if (control is Label label && !(label is PillLabel))
            {
                if (label.BackColor != Color.Transparent) label.BackColor = Color.Transparent;
                if (label.ForeColor == SystemColors.ControlText) label.ForeColor = Text;
            }

            if (control.HasChildren) Apply(control);
        }
    }

    /// <summary>水平细线（分节用）。</summary>
    public static void DrawDivider(Graphics g, int x, int y, int width)
    {
        using (var pen = new Pen(Divider, 1))
            g.DrawLine(pen, x, y, x + width, y);
    }
}

/// <summary>工作面板里的一节：白底无边框，左上角 8pt 灰字标题，底部 1px 分节线。
/// 三节叠在一起构成一张连续面板，而不是三个并列卡片。</summary>
internal sealed class CardPanel : Panel
{
    private string _hint;
    private bool _showDivider = true;

    public CardPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = UiTheme.Surface;
        Padding = new Padding(DpiUtil.Scale(16), DpiUtil.Scale(24), DpiUtil.Scale(16), DpiUtil.Scale(8));
        AccessibleRole = AccessibleRole.Grouping;
    }

    public string Hint
    {
        get { return _hint; }
        set { _hint = value; Invalidate(); }
    }

    /// <summary>是否在底部画 1px 分节线（最后一节不画）。</summary>
    public bool ShowDivider
    {
        get { return _showDivider; }
        set { _showDivider = value; Invalidate(); }
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        AccessibleName = Text;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        float scale = DpiUtil.Factor;
        if (scale <= 0f) scale = 1f;
        int S(int v) { return (int)Math.Round(v * scale); }
        float lineW = Math.Max(1f, scale);

        // GEN-WIN-009：实色清屏，不沿父链取色，避免穿透到系统灰。
        g.Clear(UiTheme.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (Width > 2 && Height > 2)
        {
            int r = Math.Min(DpiUtil.Scale(UiTheme.RadiusCard), Math.Min(Width, Height) / 2);
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = PillLabel.RoundedRect(rect, r))
            {
                using (var brush = new SolidBrush(UiTheme.Surface)) g.FillPath(brush, path);
                // 顶部 1px 高光（白色 alpha≈200），只覆盖两圆角之间的直线段
                using (var pen = new Pen(Color.FromArgb(200, UiTheme.GlassHighlight), lineW))
                    g.DrawLine(pen, r, lineW / 2f, rect.Width - r, lineW / 2f);
                // 一圈极淡描边
                using (var pen = new Pen(UiTheme.GlassEdge, lineW)) g.DrawPath(pen, path);
                // 底部内侧 2px 淡影：裁在圆角路径内，不会画出控件边界
                int shadowH = Math.Max(1, S(2));
                Region oldClip = g.Clip;
                g.SetClip(path, CombineMode.Intersect);
                using (var brush = new LinearGradientBrush(
                    new Rectangle(0, rect.Bottom - shadowH, rect.Width, shadowH),
                    Color.FromArgb(0, UiTheme.GlassShadow.R, UiTheme.GlassShadow.G, UiTheme.GlassShadow.B),
                    UiTheme.GlassShadow, LinearGradientMode.Vertical))
                    g.FillRectangle(brush, 0, rect.Bottom - shadowH, rect.Width, shadowH);
                g.Clip = oldClip;
            }
        }
        g.SmoothingMode = SmoothingMode.None;

        if (!string.IsNullOrEmpty(Text))
        {
            var titleRect = new Rectangle(S(17), 0, Math.Max(0, Width - S(34)), S(24));
            TextRenderer.DrawText(g, Text, UiTheme.CardTitleFont, titleRect, UiTheme.SectionLabel,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        if (!string.IsNullOrEmpty(_hint))
        {
            Size hintSize = TextRenderer.MeasureText(g, _hint, UiTheme.HintFont);
            Size titleSize = TextRenderer.MeasureText(g, Text ?? "", UiTheme.CardTitleFont);
            if (titleSize.Width + hintSize.Width + S(70) <= Width)
            {
                var hintRect = new Rectangle(Width - hintSize.Width - S(17), 0, hintSize.Width, S(24));
                TextRenderer.DrawText(g, _hint, UiTheme.HintFont, hintRect, UiTheme.DisabledText,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
        }

        if (_showDivider)
        {
            using (var pen = new Pen(UiTheme.Divider, 1))
                g.DrawLine(pen, S(17), Height - 1, Width - S(17), Height - 1);
        }
    }
}

/// <summary>工作面板容器：白底 + 6px 小圆角 + 极淡描边 + 顶部高光 / 底部淡影（Region 裁切，子控件不会溢出圆角）。</summary>
internal sealed class WorkPanel : Panel
{
    public WorkPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = UiTheme.Surface;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateRegion();
    }

    private void UpdateRegion()
    {
        try
        {
            if (Width <= 2 || Height <= 2) return;
            using (GraphicsPath path = PillLabel.RoundedRect(new Rectangle(0, 0, Width, Height), DpiUtil.Scale(UiTheme.RadiusCard)))
                Region = new Region(path);
        }
        catch { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        // GEN-WIN-009：实色清屏，不依赖父容器透明。
        g.Clear(UiTheme.Surface);
        if (Width <= 2 || Height <= 2) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float scale = DpiUtil.Factor;
        if (scale <= 0f) scale = 1f;
        float lineW = Math.Max(1f, scale);
        int r = DpiUtil.Scale(UiTheme.RadiusCard);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (GraphicsPath path = PillLabel.RoundedRect(rect, r))
        {
            // 与 CardPanel 同一套玻璃语言：极淡描边 + 顶部 1px 高光
            using (var pen = new Pen(UiTheme.GlassEdge, lineW)) g.DrawPath(pen, path);
            using (var pen = new Pen(Color.FromArgb(200, UiTheme.GlassHighlight), lineW))
                g.DrawLine(pen, r, lineW / 2f, rect.Width - r, lineW / 2f);
            // 底部内侧淡影，裁在圆角内，不越界
            int shadowH = Math.Max(2, (int)Math.Round(2 * scale));
            Region oldClip = g.Clip;
            g.SetClip(path, CombineMode.Intersect);
            using (var brush = new LinearGradientBrush(
                new Rectangle(0, rect.Bottom - shadowH, rect.Width, shadowH),
                Color.FromArgb(0, UiTheme.GlassShadow.R, UiTheme.GlassShadow.G, UiTheme.GlassShadow.B),
                UiTheme.GlassShadow, LinearGradientMode.Vertical))
                g.FillRectangle(brush, 0, rect.Bottom - shadowH, rect.Width, shadowH);
            g.Clip = oldClip;
        }
    }
}

/// <summary>扁平胶囊标签，用于阶段总览条。</summary>
internal sealed class PillLabel : Label
{
    public PillLabel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BorderStyle = BorderStyle.None;
        BackColor = UiTheme.ChipIdle;
        ForeColor = UiTheme.ChipText;
        TextAlign = ContentAlignment.MiddleCenter;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent == null ? UiTheme.Surface : Parent.BackColor);
        Rectangle rect = ClientRectangle;
        if (rect.Width > 2 && rect.Height > 2)
        {
            int radius = Math.Min(DpiUtil.Scale(6), Math.Min(rect.Width, rect.Height) / 2);
            using (GraphicsPath path = RoundedRect(rect, radius))
            using (var brush = new SolidBrush(BackColor))
                g.FillPath(brush, path);
        }
        TextRenderer.DrawText(g, Text, Font, rect, ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    internal static GraphicsPath RoundedRect(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int d = Math.Max(1, radius * 2);
        // 兼容旧调用：radius<=0 时退化为直角矩形；正常路径走下面的圆弧分支（6px 小圆角）。
        if (radius <= 0 || rect.Width <= 2 || rect.Height <= 2)
        {
            path.AddRectangle(rect);
            return path;
        }
        d = Math.Min(d, Math.Min(rect.Width, rect.Height));
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// <summary>主进度条：细轨道 + 钢蓝渐变填充 + **循环流动光带**。
///
/// 用户要求"恢复之前流动的状态"：v4.16 及更早曾用一条斜向高光带循环掠过进度条，
/// v4.17 重写 UI 时被简化掉。现在以两种方式恢复：
///   ① 有确定进度时：填充区内一条 72px 宽、约 20° 倾斜、白色 15% 透明的高光带按 40ms 步进右移；
///   ② 进度未知（等 AutoCAD 启动等）时：整条走 marquee（28% 宽的填充块循环）。
/// 动画由内部 Timer 驱动，仅在 StartAnimation() 后运行，空闲时零 CPU 占用。</summary>
internal sealed class FlatProgressBar : Control
{
    private readonly Timer _timer;
    private int _minimum;
    private int _maximum = 100;
    private int _value;
    private float _phase;
    private bool _marquee;

    public FlatProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = UiTheme.Surface;
        BarColor = UiTheme.Accent;
        TrackColor = UiTheme.ProgressTrack;
        _timer = new Timer { Interval = 40 };
        _timer.Tick += delegate
        {
            _phase += 0.016f;
            if (_phase > 1f) _phase -= 1f;
            Invalidate();
        };
    }

    public int Minimum
    {
        get { return _minimum; }
        set
        {
            _minimum = value;
            if (_maximum < _minimum) _maximum = _minimum;
            Value = _value;
            Invalidate();
        }
    }

    public int Maximum
    {
        get { return _maximum; }
        set
        {
            _maximum = value < _minimum ? _minimum : value;
            Value = _value;
            Invalidate();
        }
    }

    public int Value
    {
        get { return _value; }
        set
        {
            int next = Math.Max(_minimum, Math.Min(_maximum, value));
            if (_value == next) return;
            _value = next;
            Invalidate();
        }
    }

    public Color BarColor { get; set; }

    public Color TrackColor { get; set; }

    /// <summary>不确定进度模式（循环流动的填充块），用于等 AutoCAD 启动等无百分比阶段。</summary>
    public bool IsMarquee
    {
        get { return _marquee; }
        set
        {
            if (_marquee == value) return;
            _marquee = value;
            Invalidate();
        }
    }

    /// <summary>开始流动动画（转换开始时调用）。</summary>
    public void StartAnimation()
    {
        if (!_timer.Enabled) _timer.Start();
    }

    /// <summary>停止流动动画（结束/空闲时调用，避免无意义重绘）。</summary>
    public void StopAnimation()
    {
        if (_timer.Enabled) _timer.Stop();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        float scale = DpiUtil.Factor;
        if (scale <= 0f) scale = 1f;
        int trackHeight = Math.Max(6, (int)Math.Round(12 * scale));
        int y = Math.Max(0, (Height - trackHeight) / 2);
        int width = Width;
        if (width <= 0 || Height <= 0) return;

        var trackRect = new Rectangle(0, y, width, trackHeight);
        int radius = Math.Min(trackHeight, width) / 2;
        using (GraphicsPath track = PillLabel.RoundedRect(trackRect, radius))
        using (var brush = new SolidBrush(TrackColor))
            g.FillPath(brush, track);

        Rectangle fillRect;
        if (_marquee)
        {
            int w = Math.Max(radius * 4, (int)(width * 0.28));
            int travel = width + w;
            int x = (int)(_phase * travel) - w;
            fillRect = Rectangle.Intersect(new Rectangle(x, y, w, trackHeight), trackRect);
            if (fillRect.Width <= 0 || fillRect.Height <= 0) return;
        }
        else
        {
            double range = _maximum - _minimum;
            double pct = range <= 0 ? 0 : (_value - _minimum) / range;
            int fillWidth = (int)Math.Round(width * Math.Max(0, Math.Min(1, pct)));
            if (fillWidth <= 0) return;
            fillRect = new Rectangle(0, y, fillWidth, trackHeight);
        }

        int fillRadius = Math.Min(trackHeight, Math.Max(1, fillRect.Width)) / 2;
        using (GraphicsPath fill = PillLabel.RoundedRect(fillRect, fillRadius))
        {
            // 渐变填充：左端实色、右端提亮 16%（进度条本身有体积感）
            Color light = Lighten(BarColor, 0.16f);
            using (var brush = new LinearGradientBrush(
                new Rectangle(fillRect.X, fillRect.Y, Math.Max(2, fillRect.Width), fillRect.Height),
                BarColor, light, LinearGradientMode.Horizontal))
                g.FillPath(brush, fill);

            // 流动光带：裁到填充区内，斜向白色半透明条带随 _phase 右移
            Region oldClip = g.Clip;
            g.SetClip(fill, CombineMode.Intersect);
            int bandW = Math.Max(28, (int)(72 * scale));
            int span = fillRect.Width + bandW * 2;
            int bandX = fillRect.X - bandW + (int)(_phase * span);
            var band = new Point[]
            {
                new Point(bandX, fillRect.Bottom + 2),
                new Point(bandX + bandW, fillRect.Bottom + 2),
                new Point(bandX + bandW + (int)(12 * scale), fillRect.Y - 2),
                new Point(bandX + (int)(12 * scale), fillRect.Y - 2)
            };
            using (var bandBrush = new SolidBrush(Color.FromArgb(40, 255, 255, 255)))
                g.FillPolygon(bandBrush, band);
            g.Clip = oldClip;
        }
    }

    private static Color Lighten(Color c, float amount)
    {
        int r = c.R + (int)((255 - c.R) * amount);
        int gg = c.G + (int)((255 - c.G) * amount);
        int b = c.B + (int)((255 - c.B) * amount);
        return Color.FromArgb(c.A, Math.Min(255, r), Math.Min(255, gg), Math.Min(255, b));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _timer != null)
        {
            _timer.Stop();
            _timer.Dispose();
        }
        base.Dispose(disposing);
    }
}
