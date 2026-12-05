using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DwgToPdf.Batch;

/// <summary>DPI 缩放辅助。
/// 用 Graphics.FromHwnd(IntPtr.Zero) 取系统 DPI，而不依赖 Control.LogicalToDeviceUnits
/// （后者在 .NET Framework 4.8 上不是 public API，会导致编译失败）。
/// 单屏场景与 PerMonitorV2 结果一致；多屏混合 DPI 时以主屏为准（布局可读性优先）。</summary>
internal static class DpiUtil
{
    private static int _scalePercent;

    /// <summary>当前缩放百分比（100 / 125 / 150 / 175 …）。</summary>
    public static int ScalePercent
    {
        get
        {
            if (_scalePercent <= 0) _scalePercent = Detect();
            return _scalePercent;
        }
    }

    /// <summary>缩放系数（1.0 / 1.25 / 1.5 …）。</summary>
    public static float Factor
    {
        get { return ScalePercent / 100f; }
    }

    /// <summary>96 DPI 逻辑像素 → 设备像素。</summary>
    public static int Scale(int logical)
    {
        return (int)Math.Round(logical * ScalePercent / 100.0);
    }

    private static int Detect()
    {
        try
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                int pct = (int)Math.Round(g.DpiX / 96.0 * 100.0);
                if (pct < 50) pct = 100;
                if (pct > 400) pct = 400;
                return pct;
            }
        }
        catch
        {
            return 100;
        }
    }
}

// ================= 自绘控件 =================
// 1) SegmentedControl —— 二选一/三选一，选中段实心石墨底，切换结果一眼可见
// 2) ToggleSwitch     —— 替代 CheckBox 的胶囊开关（点整个控件都响应）
// 3) EmptyStatePanel  —— 两行式空状态（主行标题 + 副行引导怎么做）
// 4) SearchBox        —— 放大镜图标 + 占位提示 + 清空按钮
// 5) TwoLineRowPainter—— 表格单列两行绘制（文件名 + 目录/失败原因）
// 所有像素常量按 96 DPI 书写，运行时按 DpiUtil 缩放。

/// <summary>分段控件：轨道内并排若干段，点击或 ←/→ 切换。
///
/// 【v4.18 修订一】选中态由「白底 + 1px 灰框浮在 #F1F5F9 轨道上」改为**深石墨实心 + 白字**。
/// 原方案选中/未选中的亮度差只有 6 级（#FFFFFF vs #F1F5F9），125% DPI 缩放下几乎看不出
/// 切换是否生效——用户反馈"切换没用"，实测控件逻辑正常，是**视觉反馈不足**。
/// 现在对比度 14.8:1，且点击落在 MouseUp（避免按下即切换后被拖动打断）。</summary>
internal sealed class SegmentedControl : Control
{
    private readonly List<string> _items = new List<string>();
    private int _selectedIndex = -1;
    private int _hoverIndex = -1;
    private Rectangle[] _segments = new Rectangle[0];
    private int _radius = 6;
    private bool _pressed;

    public event EventHandler SelectedIndexChanged;

    public SegmentedControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = UiTheme.Surface;
        Font = UiTheme.BaseFont;
        Height = DpiUtil.Scale(30);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.RadioButton;
    }

    /// <summary>段文字列表（构造后一次性设置）。</summary>
    public void SetItems(params string[] items)
    {
        _items.Clear();
        if (items != null) _items.AddRange(items);
        if (_selectedIndex < 0 && _items.Count > 0) _selectedIndex = 0;
        if (_selectedIndex >= _items.Count) _selectedIndex = _items.Count - 1;
        Recalc();
        Invalidate();
    }

    public int ItemCount
    {
        get { return _items.Count; }
    }

    public int SelectedIndex
    {
        get { return _selectedIndex; }
        set
        {
            int next = (value < 0 || value >= _items.Count) ? (value < 0 ? -1 : _items.Count - 1) : value;
            if (_selectedIndex == next) return;
            _selectedIndex = next;
            Invalidate();
            EventHandler handler = SelectedIndexChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }

    /// <summary>按各段文字宽度 + 内边距算出的理想宽度（供 FlowLayoutPanel 排布）。</summary>
    public int PreferredWidth
    {
        get
        {
            int pad = DpiUtil.Scale(22);
            int total = DpiUtil.Scale(4);
            foreach (string s in _items)
            {
                total += MeasureSegment(s) + pad;
            }
            return total;
        }
    }

    private static int MeasureSegment(string text)
    {
        return TextRenderer.MeasureText(text ?? "", UiTheme.BaseFont).Width;
    }

    private void Recalc()
    {
        if (_items.Count == 0)
        {
            _segments = new Rectangle[0];
            return;
        }
        _radius = DpiUtil.Scale(6);
        int inset = DpiUtil.Scale(2);
        int pad = DpiUtil.Scale(22);
        int inner = Math.Max(0, Width - inset * 2);
        var widths = new int[_items.Count];
        int natural = 0;
        for (int i = 0; i < _items.Count; i++)
        {
            widths[i] = MeasureSegment(_items[i]) + pad;
            natural += widths[i];
        }
        // 宽度富余时把差值均分给各段，避免右侧留白
        int extra = inner - natural;
        if (extra > 0)
        {
            int each = extra / _items.Count;
            for (int i = 0; i < _items.Count; i++) widths[i] += each;
        }
        _segments = new Rectangle[_items.Count];
        int x = inset;
        int h = Math.Max(1, Height - inset * 2);
        for (int i = 0; i < _items.Count; i++)
        {
            _segments[i] = new Rectangle(x, inset, Math.Max(1, widths[i]), h);
            x += widths[i];
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Recalc();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent == null ? UiTheme.Surface : Parent.BackColor);
        if (_items.Count == 0) return;
        if (_segments.Length != _items.Count) Recalc();

        // 轨道
        var track = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
        using (GraphicsPath path = PillLabel.RoundedRect(track, _radius))
        using (var brush = new SolidBrush(Enabled ? UiTheme.ChipIdle : UiTheme.SurfaceAlt))
            g.FillPath(brush, path);

        for (int i = 0; i < _segments.Length; i++)
        {
            Rectangle r = _segments[i];
            bool selected = (i == _selectedIndex);
            if (selected)
            {
                using (GraphicsPath path = PillLabel.RoundedRect(r, Math.Max(1, _radius - DpiUtil.Scale(2))))
                {
                    using (var brush = new SolidBrush(Enabled ? UiTheme.SegmentActive : UiTheme.BorderStrong))
                        g.FillPath(brush, path);
                }
            }
            else if (Enabled && i == _hoverIndex)
            {
                using (GraphicsPath path = PillLabel.RoundedRect(r, Math.Max(1, _radius - DpiUtil.Scale(2))))
                using (var brush = new SolidBrush(_pressed ? UiTheme.Border : ColorTranslator.FromHtml("#E9EBF0")))
                    g.FillPath(brush, path);
            }

            Color fore = !Enabled ? UiTheme.DisabledText : (selected ? Color.White : UiTheme.ChipText);
            Font font = (selected && Enabled) ? UiTheme.SectionFont : UiTheme.BaseFont;
            TextRenderer.DrawText(g, _items[i], font, r, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = HitTest(e.Location);
        if (hit != _hoverIndex)
        {
            _hoverIndex = hit;
            Cursor = (hit >= 0) ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverIndex >= 0 || _pressed)
        {
            _hoverIndex = -1;
            _pressed = false;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || e.Button != MouseButtons.Left) return;
        Focus();
        _pressed = true;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!Enabled || e.Button != MouseButtons.Left) return;
        _pressed = false;
        int hit = HitTest(e.Location);
        if (hit >= 0) SelectedIndex = hit;
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData)
    {
        if (keyData == Keys.Left || keyData == Keys.Right) return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled) return;
        if (e.KeyCode == Keys.Left && _selectedIndex > 0) { SelectedIndex--; e.Handled = true; }
        else if (e.KeyCode == Keys.Right && _selectedIndex < _items.Count - 1) { SelectedIndex++; e.Handled = true; }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    private int HitTest(Point p)
    {
        for (int i = 0; i < _segments.Length; i++)
        {
            if (_segments[i].Contains(p)) return i;
        }
        return -1;
    }
}

/// <summary>胶囊开关（替代 CheckBox）：36×20 轨道 + 白色圆点，开启时轨道为强调色。
/// 点文字或开关都响应——比 13px 的小方块好点得多。</summary>
internal sealed class ToggleSwitch : Control
{
    private bool _checked;

    public event EventHandler CheckedChanged;

    public ToggleSwitch()
    {
        // 必须显式开启 SupportsTransparentBackColor，否则 Control 拒绝 BackColor=Transparent
        // （ArgumentException）。放在选项卡片白底上时需要透明，才能露出卡片底色。
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = UiTheme.BaseFont;
        Height = DpiUtil.Scale(22);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.CheckButton;
    }

    public bool Checked
    {
        get { return _checked; }
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            EventHandler handler = CheckedChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }

    /// <summary>整块控件宽度（轨道 + 间距 + 文字）。</summary>
    public int PreferredWidth
    {
        get
        {
            int w = DpiUtil.Scale(36) + DpiUtil.Scale(8);
            if (!string.IsNullOrEmpty(Text)) w += TextRenderer.MeasureText(Text, UiTheme.BaseFont).Width;
            return w + DpiUtil.Scale(4);
        }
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
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent == null ? UiTheme.Surface : Parent.BackColor);

        int scale = DpiUtil.ScalePercent;
        int trackW = DpiUtil.Scale(36);
        int trackH = DpiUtil.Scale(20);
        int y = Math.Max(0, (Height - trackH) / 2);
        var track = new Rectangle(0, y, trackW, trackH);

        Color trackColor = !Enabled
            ? ColorTranslator.FromHtml("#DFE3EA")
            : (_checked ? UiTheme.Accent : ColorTranslator.FromHtml("#AFB9C7"));
        using (GraphicsPath path = PillLabel.RoundedRect(track, trackH / 2))
        using (var brush = new SolidBrush(trackColor))
            g.FillPath(brush, path);

        int knob = trackH - DpiUtil.Scale(4);
        int knobX = _checked ? (track.Right - knob - DpiUtil.Scale(2)) : (track.X + DpiUtil.Scale(2));
        int knobY = y + DpiUtil.Scale(2);
        using (var brush = new SolidBrush(Enabled ? Color.White : ColorTranslator.FromHtml("#F7F8FA")))
            g.FillEllipse(brush, knobX, knobY, knob, knob);

        if (!string.IsNullOrEmpty(Text))
        {
            var textRect = new Rectangle(trackW + DpiUtil.Scale(8), 0, Math.Max(0, Width - trackW - DpiUtil.Scale(8)), Height);
            TextRenderer.DrawText(g, Text, UiTheme.BaseFont, textRect, Enabled ? UiTheme.Text : UiTheme.DisabledText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        if (Focused)
        {
            using (var pen = new Pen(Color.FromArgb(90, UiTheme.Accent), 1))
            using (GraphicsPath path = PillLabel.RoundedRect(new Rectangle(-2, -1, Width + 3, Height + 1), DpiUtil.Scale(6)))
                g.DrawPath(pen, path);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!Enabled || e.Button != MouseButtons.Left) return;
        if (!ClientRectangle.Contains(e.Location)) return;
        Checked = !Checked;
    }

    protected override bool IsInputKey(Keys keyData)
    {
        if (keyData == Keys.Space) return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled) return;
        if (e.KeyCode == Keys.Space) { Checked = !Checked; e.Handled = true; }
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

/// <summary>空状态图标：32×32 淡蓝圆角方框 + GDI+ 线条文档图标（无 emoji / 外部图片）。</summary>
internal sealed class EmptyStateGlyph : Control
{
    public EmptyStateGlyph()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = UiTheme.Surface;
        Size = new Size(DpiUtil.Scale(32), DpiUtil.Scale(32));
        Anchor = AnchorStyles.None;
        Margin = new Padding(3, 6, 3, 3);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = DpiUtil.Factor;
        if (scale <= 0f) scale = 1f;
        float lineW = Math.Max(1f, scale);

        var rect = new Rectangle(0, 0, Math.Max(2, Width - 1), Math.Max(2, Height - 1));
        int r = Math.Max(1, DpiUtil.Scale(UiTheme.RadiusControl));
        using (GraphicsPath path = PillLabel.RoundedRect(rect, r))
        {
            using (var brush = new SolidBrush(UiTheme.AccentSoft)) g.FillPath(brush, path);
            using (var pen = new Pen(UiTheme.GlassEdge, lineW)) g.DrawPath(pen, path);
        }

        // 文档轮廓：矩形 + 右上角折线 + 两条正文线
        int pad = DpiUtil.Scale(7);
        var doc = new Rectangle(rect.X + pad, rect.Y + pad - DpiUtil.Scale(1),
            Math.Max(4, rect.Width - pad * 2), Math.Max(4, rect.Height - pad * 2));
        int fold = Math.Max(2, DpiUtil.Scale(4));
        using (var pen = new Pen(UiTheme.Accent, lineW))
        {
            g.DrawRectangle(pen, doc);
            g.DrawLine(pen, doc.Right - fold, doc.Top, doc.Right - fold, doc.Top + fold);
            g.DrawLine(pen, doc.Right - fold, doc.Top + fold, doc.Right, doc.Top + fold);
            int lh = Math.Max(3, DpiUtil.Scale(4));
            int y1 = doc.Top + fold + lh;
            g.DrawLine(pen, doc.Left + fold, y1, doc.Right - fold, y1);
            g.DrawLine(pen, doc.Left + fold, y1 + lh, doc.Left + (doc.Width * 2) / 3, y1 + lh);
        }
    }
}

/// <summary>两行空状态（图标 + 主行标题 + 副行"下一步该做什么"），替代三块同权的灰色居中文字。</summary>
internal sealed class EmptyStatePanel : Panel
{
    private readonly Label _title;
    private readonly Label _desc;

    public EmptyStatePanel(string title, string desc)
    {
        Dock = DockStyle.Fill;
        BackColor = UiTheme.Surface;

        var glyph = new EmptyStateGlyph();
        _title = new Label
        {
            Text = title ?? "",
            AutoSize = true,
            Font = UiTheme.SectionFont,
            // v4.18 修订五：原 #5B616E 偏浅，空状态主文案改用正文色（对比度 13:1）
            ForeColor = UiTheme.Text,
            BackColor = Color.Transparent,
            Anchor = AnchorStyles.None
        };
        _desc = new Label
        {
            Text = desc ?? "",
            AutoSize = true,
            Font = UiTheme.HintFont,
            ForeColor = UiTheme.Muted,
            BackColor = Color.Transparent,
            Anchor = AnchorStyles.None,
            Margin = new Padding(3, 6, 3, 3)
        };

        var tbl = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            BackColor = UiTheme.Surface
        };
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 图标
        tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 标题
        tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 引导
        tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        tbl.Controls.Add(glyph, 0, 1);
        tbl.Controls.Add(_title, 0, 2);
        tbl.Controls.Add(_desc, 0, 3);
        Controls.Add(tbl);
    }

    public string Title
    {
        get { return _title.Text; }
        set { _title.Text = value ?? ""; }
    }

    public string Description
    {
        get { return _desc.Text; }
        set
        {
            _desc.Text = value ?? "";
            _desc.Visible = !string.IsNullOrEmpty(_desc.Text);
        }
    }
}

/// <summary>工具条搜索框——自绘圆角边框 + 放大镜图标 + 占位提示（EM_SETCUEBANNER）+ 清空按钮。</summary>
internal sealed class SearchBox : Panel
{
    private const int EM_SETCUEBANNER = 0x1501;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

    private readonly Button _btnClear;
    private int _radius = 6;

    /// <summary>文本变化（含清空）。</summary>
    public event EventHandler QueryChanged;

    public TextBox Input { get; private set; }

    public SearchBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = UiTheme.Background;
        Height = DpiUtil.Scale(30);
        Width = DpiUtil.Scale(280);
        _radius = DpiUtil.Scale(6);

        Input = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.Text,
            Font = UiTheme.BaseFont,
            Text = ""
        };
        Input.TextChanged += delegate
        {
            bool hasText = Input.TextLength > 0;
            if (_btnClear.Visible != hasText) _btnClear.Visible = hasText;
            EventHandler handler = QueryChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        };
        Input.HandleCreated += delegate
        {
            try { SendMessage(Input.Handle, EM_SETCUEBANNER, (IntPtr)1, "搜索文件名…"); }
            catch { }
        };
        Input.GotFocus += delegate { Invalidate(); };
        Input.LostFocus += delegate { Invalidate(); };
        Controls.Add(Input);

        _btnClear = new Button
        {
            Text = "×",
            FlatStyle = FlatStyle.Flat,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.Muted,
            Font = new Font("Microsoft YaHei UI", 10f),
            TabStop = false,
            Visible = false,
            Cursor = Cursors.Hand
        };
        _btnClear.FlatAppearance.BorderSize = 0;
        _btnClear.FlatAppearance.MouseOverBackColor = UiTheme.ChipIdle;
        _btnClear.FlatAppearance.MouseDownBackColor = UiTheme.Border;
        _btnClear.Click += delegate { ClearQuery(); };
        Controls.Add(_btnClear);

        LayoutChildren();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutChildren();
    }

    private void LayoutChildren()
    {
        if (Input == null || _btnClear == null) return;
        int padLeft = DpiUtil.Scale(30);
        int btn = DpiUtil.Scale(22);
        int padRight = DpiUtil.Scale(6);
        int h = DpiUtil.Scale(20);
        int y = Math.Max(0, (Height - h) / 2);
        Input.SetBounds(padLeft, y, Math.Max(10, Width - padLeft - btn - padRight), h);
        _btnClear.SetBounds(Math.Max(0, Width - btn - DpiUtil.Scale(4)), Math.Max(0, (Height - btn) / 2), btn, btn);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent == null ? UiTheme.Background : Parent.BackColor);

        var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
        using (GraphicsPath path = PillLabel.RoundedRect(rect, _radius))
        {
            using (var brush = new SolidBrush(UiTheme.Surface)) g.FillPath(brush, path);
            using (var pen = new Pen(Input != null && Input.Focused ? UiTheme.Accent : UiTheme.Border, 1))
                g.DrawPath(pen, path);
        }

        // 放大镜：圆 + 斜柄
        int cx = DpiUtil.Scale(14);
        int cy = Height / 2;
        int r = DpiUtil.Scale(4);
        using (var pen = new Pen(UiTheme.Muted, Math.Max(1f, DpiUtil.Scale(1))))
        {
            g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
            int d = (int)Math.Round(r * 0.72);
            g.DrawLine(pen, cx + d, cy + d, cx + r + DpiUtil.Scale(2), cy + r + DpiUtil.Scale(2));
        }
    }

    public string Query
    {
        get { return Input.Text.Trim(); }
    }

    public void ClearQuery()
    {
        if (Input.TextLength == 0) return;
        Input.Text = "";
    }

    public void FocusInput()
    {
        try { Input.Focus(); Input.SelectAll(); } catch { }
    }
}

/// <summary>表格单列两行绘制（第一行文件名，第二行目录/失败原因）。</summary>
internal static class TwoLineRowPainter
{
    /// <summary>在 name 列区域内绘制两行文字；调用方需已确保 e.RowIndex/e.ColumnIndex 有效。</summary>
    public static void Paint(DataGridViewCellPaintingEventArgs e, string title, string sub, bool failRow)
    {
        e.PaintBackground(e.CellBounds, true);

        float scale = 1f;
        try { scale = e.Graphics.DpiX / 96f; } catch { scale = 1f; }
        if (scale <= 0f) scale = 1f;

        Rectangle b = e.CellBounds;
        int padLeft = (int)Math.Round(11 * scale);
        int padRight = (int)Math.Round(8 * scale);
        int titleHeight = (int)Math.Round(19 * scale);
        int subHeight = (int)Math.Round(15 * scale);
        int width = Math.Max(4, b.Width - padLeft - padRight);
        int y = b.Y + (int)Math.Round(4 * scale);

        var titleRect = new Rectangle(b.X + padLeft, y, width, titleHeight);
        var subRect = new Rectangle(b.X + padLeft, y + titleHeight, width, subHeight);

        Color titleColor = failRow ? ColorTranslator.FromHtml("#912018") : UiTheme.Text;
        Color subColor = failRow ? UiTheme.FailSubText : UiTheme.SubText;

        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter
            | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        TextRenderer.DrawText(e.Graphics, title ?? "", UiTheme.RowTitleFont, titleRect, titleColor, flags);
        if (!string.IsNullOrEmpty(sub))
        {
            TextRenderer.DrawText(e.Graphics, sub, UiTheme.RowSubFont, subRect, subColor, flags);
        }

        // 选中行左侧 3px 强调条（键盘导航时也能看出当前行）
        if ((e.State & DataGridViewElementStates.Selected) != 0)
        {
            int barWidth = Math.Max(2, (int)Math.Round(3 * scale));
            using (var brush = new SolidBrush(UiTheme.Accent))
                e.Graphics.FillRectangle(brush, b.X, b.Y, barWidth, b.Height);
        }

        e.Handled = true;
    }
}
