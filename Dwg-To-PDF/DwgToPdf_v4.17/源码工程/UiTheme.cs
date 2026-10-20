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

/// <summary>v4.17 UI 刷新：统一的扁平化视觉令牌与轻量自绘控件。</summary>
internal static class UiTheme
{
    public static readonly Color Background = ColorTranslator.FromHtml("#F5F7FA");
    public static readonly Color Surface = Color.White;
    public static readonly Color SurfaceAlt = ColorTranslator.FromHtml("#F8FAFC");
    public static readonly Color Border = ColorTranslator.FromHtml("#E2E8F0");
    public static readonly Color BorderStrong = ColorTranslator.FromHtml("#CBD5E1");
    public static readonly Color Primary = ColorTranslator.FromHtml("#1E3A5F");
    public static readonly Color Accent = ColorTranslator.FromHtml("#047857");
    public static readonly Color AccentHover = ColorTranslator.FromHtml("#065F46");
    public static readonly Color AccentPressed = ColorTranslator.FromHtml("#064E3B");
    public static readonly Color Blue = ColorTranslator.FromHtml("#2563EB");
    public static readonly Color Text = ColorTranslator.FromHtml("#0F172A");
    public static readonly Color Muted = ColorTranslator.FromHtml("#64748B");
    public static readonly Color DisabledText = ColorTranslator.FromHtml("#94A3B8");
    public static readonly Color Danger = ColorTranslator.FromHtml("#DC2626");
    public static readonly Color DangerSoft = ColorTranslator.FromHtml("#FEF2F2");
    public static readonly Color DangerBorder = ColorTranslator.FromHtml("#FCA5A5");
    public static readonly Color InfoSoft = ColorTranslator.FromHtml("#DBEAFE");
    public static readonly Color InfoText = ColorTranslator.FromHtml("#1D4ED8");
    public static readonly Color SuccessSoft = ColorTranslator.FromHtml("#D1FAE5");
    public static readonly Color SuccessText = ColorTranslator.FromHtml("#065F46");
    public static readonly Color ChipIdle = ColorTranslator.FromHtml("#F1F5F9");
    public static readonly Color ChipText = ColorTranslator.FromHtml("#64748B");
    public static readonly Color TableAlt = ColorTranslator.FromHtml("#F8FAFC");

    public static readonly Font BaseFont = new Font("Microsoft YaHei UI", 9f);
    public static readonly Font ButtonFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
    public static readonly Font SectionFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
    public static readonly Font HintFont = new Font("Microsoft YaHei UI", 8.5f);
    public static readonly Font TableHeaderFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
    public static readonly Font MonoFont = new Font("Consolas", 9f);

    public static void ApplyForm(Form form)
    {
        form.BackColor = Background;
        form.Font = BaseFont;
    }

    public static void StyleButton(Button button, ButtonKind kind = ButtonKind.Secondary)
    {
        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.Font = ButtonFont;
        button.Cursor = Cursors.Hand;
        button.TextAlign = ContentAlignment.MiddleCenter;
        button.FlatAppearance.BorderSize = 1;
        switch (kind)
        {
            case ButtonKind.Primary:
                button.BackColor = Accent;
                button.ForeColor = Color.White;
                button.FlatAppearance.BorderColor = Accent;
                button.FlatAppearance.MouseOverBackColor = AccentHover;
                button.FlatAppearance.MouseDownBackColor = AccentPressed;
                break;
            case ButtonKind.Danger:
                button.BackColor = Surface;
                button.ForeColor = Danger;
                button.FlatAppearance.BorderColor = DangerBorder;
                button.FlatAppearance.MouseOverBackColor = DangerSoft;
                button.FlatAppearance.MouseDownBackColor = ColorTranslator.FromHtml("#FEE2E2");
                break;
            case ButtonKind.Subtle:
                button.BackColor = UiTheme.ChipIdle;
                button.ForeColor = UiTheme.DisabledText;
                button.FlatAppearance.BorderSize = 0;
                button.FlatAppearance.MouseOverBackColor = UiTheme.ChipIdle;
                button.FlatAppearance.MouseDownBackColor = UiTheme.ChipIdle;
                break;
            default:
                button.BackColor = Surface;
                button.ForeColor = Primary;
                button.FlatAppearance.BorderColor = BorderStrong;
                button.FlatAppearance.MouseOverBackColor = SurfaceAlt;
                button.FlatAppearance.MouseDownBackColor = Border;
                break;
        }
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
        panel.Paint += delegate(object sender, PaintEventArgs e)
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
}

/// <summary>带标题、可选右上提示与细边框的扁平卡片，替代旧 GroupBox。</summary>
internal sealed class CardPanel : Panel
{
    private string _hint;

    public CardPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = UiTheme.Surface;
        Padding = new Padding(10, 22, 10, 2);
        AccessibleRole = AccessibleRole.Grouping;
    }

    public string Hint
    {
        get { return _hint; }
        set { _hint = value; Invalidate(); }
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
        g.Clear(BackColor);
        using (var border = new Pen(UiTheme.Border, 1))
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        using (var accent = new SolidBrush(UiTheme.Accent))
            g.FillRectangle(accent, 10, 5, 3, 12);

        var titleRect = new Rectangle(20, 0, Math.Max(0, Width - 30), 22);
        TextRenderer.DrawText(g, Text, UiTheme.SectionFont, titleRect, UiTheme.Primary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

        if (string.IsNullOrEmpty(_hint)) return;
        Size titleSize = TextRenderer.MeasureText(g, Text, UiTheme.SectionFont);
        Size hintSize = TextRenderer.MeasureText(g, _hint, UiTheme.HintFont);
        if (titleSize.Width + hintSize.Width + 55 > Width) return;
        var hintRect = new Rectangle(Width - hintSize.Width - 10, 0, hintSize.Width, 22);
        TextRenderer.DrawText(g, _hint, UiTheme.HintFont, hintRect, UiTheme.Muted,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>扁平胶囊标签，用于 5 阶段总览条。</summary>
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
            int radius = Math.Min(8, Math.Min(rect.Width, rect.Height) / 2);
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
        if (rect.Width <= 2 || rect.Height <= 2)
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

/// <summary>扁平进度条：细轨道 + 圆角填充，替代系统 ProgressBar。</summary>
internal sealed class FlatProgressBar : Control
{
    private int _minimum;
    private int _maximum = 100;
    private int _value;

    public FlatProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = UiTheme.Surface;
        BarColor = UiTheme.Accent;
        TrackColor = UiTheme.BorderStrong;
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

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        int trackHeight = 10;
        int y = Math.Max(0, (Height - trackHeight) / 2);
        int width = Width;
        if (width <= 0 || Height <= 0) return;

        var trackRect = new Rectangle(0, y, width, trackHeight);
        int radius = Math.Min(trackHeight, width) / 2;
        using (GraphicsPath track = PillLabel.RoundedRect(trackRect, radius))
        using (var brush = new SolidBrush(TrackColor))
            g.FillPath(brush, track);

        double range = _maximum - _minimum;
        double pct = range <= 0 ? 0 : (_value - _minimum) / range;
        int fillWidth = (int)Math.Round(width * Math.Max(0, Math.Min(1, pct)));
        if (fillWidth <= 0) return;
        var fillRect = new Rectangle(0, y, fillWidth, trackHeight);
        int fillRadius = Math.Min(trackHeight, fillWidth) / 2;
        using (GraphicsPath fill = PillLabel.RoundedRect(fillRect, fillRadius))
        using (var brush = new SolidBrush(BarColor))
            g.FillPath(brush, fill);
    }
}
