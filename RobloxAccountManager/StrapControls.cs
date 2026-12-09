// === PART 1 OF 2: START ===
using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;

namespace RobloxAccountManager;

// =====================================================================
// Phase 1 (Strap Launcher): palette, fonts and custom-drawn controls for the dark shell.
// Every control paints itself with StrapPalette (ThemeManager may set ForeColor on them, which
// is ignored), double-buffers its painting and scales with the monitor DPI.
// =====================================================================

/// <summary>One curated color design: primary accent, bright highlight and deep (pressed) shade.</summary>
public readonly record struct AccentTheme(string Name, Color Primary, Color Highlight, Color Deep);

/// <summary>
/// Phase 10 (YTZ Gold): Obsidian Black surfaces (#09090B base, #111114 sidebar/cards, #18181D
/// inputs and pills, #27272A hairlines) with YTZ Gold (#F59E0B) as the default accent. Accent
/// can be changed at runtime (Appearance page) to any of the 10 AccentThemes or a custom color.
/// </summary>
public static class StrapPalette
{
    public static readonly Color Base = ColorTranslator.FromHtml("#09090B");
    public static readonly Color Surface = ColorTranslator.FromHtml("#111114");
    public static readonly Color Border = ColorTranslator.FromHtml("#27272A");
    public static readonly Color Hover = ColorTranslator.FromHtml("#1C1C21");
    public static readonly Color Input = ColorTranslator.FromHtml("#18181D");
    public static readonly Color Text = ColorTranslator.FromHtml("#ECECEF");
    public static readonly Color Muted = ColorTranslator.FromHtml("#8E8E99");
    public static readonly Color Blue = ColorTranslator.FromHtml("#3B82F6");
    public static readonly Color Emerald = ColorTranslator.FromHtml("#10B981");
    public static readonly Color Amber = ColorTranslator.FromHtml("#F59E0B");
    public static readonly Color Coral = ColorTranslator.FromHtml("#EF4444");

    /// <summary>Dark text for light accents (YTZ Gold, 24K Champagne, Platinum Silver).</summary>
    public static readonly Color Obsidian = ColorTranslator.FromHtml("#09090B");

    /// <summary>Phase 10: YTZ Gold is the default accent theme.</summary>
    public static readonly Color DefaultAccent = ColorTranslator.FromHtml("#F59E0B");

    /// <summary>The Phase 9 default (Emerald). An untouched Emerald setting migrates to YTZ Gold.</summary>
    public static readonly Color LegacyDefaultAccent = ColorTranslator.FromHtml("#10B981");

    /// <summary>The Phase 1-8 default accent (indigo), still reachable through Custom...</summary>
    public static readonly Color ClassicIndigo = ColorTranslator.FromHtml("#5865F2");

    /// <summary>
    /// Phase 10: the 10 curated color designs (Appearance page). Primary buttons, the active
    /// sidebar item, the YTZ monogram, pills, checkboxes, switches, tab underlines, telemetry
    /// strips, progress bars and the Roblox client tint all follow Accent.
    /// </summary>
    public static readonly IReadOnlyList<AccentTheme> AccentThemes = new AccentTheme[]
    {
        new("Gold", Hex("#F59E0B"), Hex("#FCD34D"), Hex("#D97706")), // v1.1: "YTZ Gold" before
        new("24K Champagne", Hex("#EAB308"), Hex("#FEF08A"), Hex("#CA8A04")),
        new("Emerald", Hex("#10B981"), Hex("#34D399"), Hex("#059669")),
        new("Cyber Blue", Hex("#3B82F6"), Hex("#60A5FA"), Hex("#2563EB")),
        new("Crimson Red", Hex("#EF4444"), Hex("#F87171"), Hex("#DC2626")),
        new("Ultraviolet", Hex("#8B5CF6"), Hex("#A78BFA"), Hex("#7C3AED")),
        new("Rose Neon", Hex("#EC4899"), Hex("#F472B6"), Hex("#DB2777")),
        new("Aqua Mint", Hex("#14B8A6"), Hex("#2DD4BF"), Hex("#0D9488")),
        new("Blaze Orange", Hex("#F97316"), Hex("#FB923C"), Hex("#EA580C")),
        new("Platinum Silver", Hex("#CBD5E1"), Hex("#F1F5F9"), Hex("#94A3B8"))
    };

    private static Color Hex(string html) => ColorTranslator.FromHtml(html);

    /// <summary>The curated design whose primary is color, if any.</summary>
    public static AccentTheme? FindTheme(Color color)
    {
        int argb = Color.FromArgb(255, color).ToArgb();
        foreach (AccentTheme theme in AccentThemes)
        {
            if (theme.Primary.ToArgb() == argb) return theme;
        }

        return null;
    }

    /// <summary>The theme name for a color, or "Custom" when it is not one of AccentThemes.</summary>
    public static string AccentThemeName(Color color)
    {
        AccentTheme? theme = FindTheme(color);
        if (theme.HasValue) return theme.Value.Name;
        return color.ToArgb() == ClassicIndigo.ToArgb() ? "Classic Indigo (custom)" : "Custom";
    }

    /// <summary>The bright highlight of a color design (custom colors: a lighter tint).</summary>
    public static Color HighlightFor(Color color) => FindTheme(color)?.Highlight ?? Blend(color, Color.White, 0.35f);

    /// <summary>The deep hover/pressed shade of a color design (custom colors: a darker shade).</summary>
    public static Color DeepFor(Color color) => FindTheme(color)?.Deep ?? Blend(color, Color.Black, 0.15f);

    /// <summary>Readable text on a color: Obsidian on light accents (gold, champagne, platinum), else white.</summary>
    public static Color OnColor(Color color) => (color.R * 299 + color.G * 587 + color.B * 114) / 1000 >= 150 ? Obsidian : Color.White;

    public static Color AccentHighlight => HighlightFor(_accent);
    public static Color AccentDeep => DeepFor(_accent);

    /// <summary>Text and check marks drawn on an Accent fill.</summary>
    public static Color OnAccent => OnColor(_accent);

    /// <summary>The warm accent border of the card that holds the keyboard focus.</summary>
    public static Color FocusBorder => Blend(Border, _accent, 0.6f);

    private static Color _accent = DefaultAccent;

    /// <summary>Raised on the UI thread after Accent changes.</summary>
    public static event EventHandler? AccentChanged;

    public static Color Accent
    {
        get => _accent;
        set
        {
            if (_accent.ToArgb() == value.ToArgb()) return;
            _accent = Color.FromArgb(255, value);
            AccentChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    /// <summary>Mixes a toward b by amount (0 to 1).</summary>
    public static Color Blend(Color a, Color b, float amount)
    {
        amount = Math.Clamp(amount, 0f, 1f);
        return Color.FromArgb(
            255,
            (int)(a.R + (b.R - a.R) * amount),
            (int)(a.G + (b.G - a.G) * amount),
            (int)(a.B + (b.B - a.B) * amount));
    }
}

/// <summary>Phase 1: shared fonts (points, so they follow DPI automatically).</summary>
public static class StrapFonts
{
    public static readonly Font Body = new("Segoe UI", 9.5f, FontStyle.Regular);
    public static readonly Font BodySemibold = new("Segoe UI Semibold", 9.5f, FontStyle.Regular);
    public static readonly Font Nav = new("Segoe UI", 10f, FontStyle.Regular);
    public static readonly Font NavActive = new("Segoe UI Semibold", 10f, FontStyle.Regular);
    public static readonly Font NavCompact = new("Segoe UI", 9.25f, FontStyle.Regular);              // v2.5: long sidebar labels
    public static readonly Font NavActiveCompact = new("Segoe UI Semibold", 9.25f, FontStyle.Regular);
    public static readonly Font Credit = new("Segoe UI", 8f, FontStyle.Regular);                     // v2.5: the sidebar attribution line
    public static readonly Font Small = new("Segoe UI", 8.5f, FontStyle.Regular);
    public static readonly Font Pill = new("Segoe UI Semibold", 7.75f, FontStyle.Regular);
    public static readonly Font CardTitle = new("Segoe UI Semibold", 10.5f, FontStyle.Regular);
    public static readonly Font PageTitle = new("Segoe UI Semibold", 13f, FontStyle.Regular);
    public static readonly Font AppTitle = new("Segoe UI Semibold", 11f, FontStyle.Regular);
    public static readonly Font Value = new("Segoe UI Semibold", 16f, FontStyle.Regular);
    public static readonly Font Mono = new("Consolas", 9.75f, FontStyle.Regular);
    public static readonly Font Glyph = new("Segoe MDL2 Assets", 11f, FontStyle.Regular);
}

/// <summary>Phase 1: drawing and Win32 helpers.</summary>
public static class StrapUi
{
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string? pszSubAppName, string? pszSubIdList);

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();

        if (radius <= 0.5f || r.Width < 2 || r.Height < 2)
        {
            path.AddRectangle(r);
            return path;
        }

        float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));

        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void HighQuality(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    }

    /// <summary>Turns on double buffering for a stock control (TabPage, DataGridView...).</summary>
    public static void EnableDoubleBuffering(Control control)
    {
        try
        {
            typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)?
                .SetValue(control, true, null);
        }
        catch
        {
            // Best effort.
        }
    }

    /// <summary>
    /// Dark (DarkMode_Explorer) or normal (Explorer) scroll bars for a control and its scroll
    /// bar children. Windows 10 1809+; older Windows ignores it. Never throws.
    /// </summary>
    public static void ApplyScrollbarTheme(Control control, bool dark)
    {
        void Apply(Control c)
        {
            try
            {
                if (c.IsHandleCreated)
                {
                    SetWindowTheme(c.Handle, dark ? "DarkMode_Explorer" : "Explorer", null);
                }
            }
            catch
            {
                // Best effort.
            }
        }

        Apply(control);

        foreach (Control child in control.Controls)
        {
            if (child is ScrollBar) Apply(child);
        }

        if (!control.IsHandleCreated)
        {
            control.HandleCreated += (_, _) => ApplyScrollbarTheme(control, dark);
        }
    }

    /// <summary>Draws text with GDI (TextRenderer) so it matches stock controls.</summary>
    public static void DrawText(Graphics g, string? text, Font font, Rectangle bounds, Color color,
        TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix)
    {
        TextRenderer.DrawText(g, text ?? string.Empty, font, bounds, color, flags);
    }
}

/// <summary>
/// Phase 1: base for the self-painted controls: double buffered, resize redraw, paints the
/// parent's background first.
/// </summary>
public abstract class StrapControlBase : Control
{
    protected StrapControlBase()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        StrapPalette.AccentChanged += OnAccentChanged;
    }

    protected float Scale1 => DeviceDpi / 96f;

    /// <summary>
    /// v1.8: keyboard focus on click, but only inside the already active window. Focus() calls
    /// SetFocus, which activates (and brings forward) an inactive top-level window, so a
    /// segmented sub-tab, button or slider never pulls YTZStrap in front of another window.
    /// </summary>
    protected void FocusIfWindowActive()
    {
        Form? form = FindForm();
        if (form != null && Form.ActiveForm == form && CanFocus) Focus();
    }

    protected int S(float value) => (int)Math.Round(value * Scale1);

    protected Color ParentBack => Parent?.BackColor ?? StrapPalette.Base;

    private void OnAccentChanged(object? sender, EventArgs e)
    {
        if (!IsDisposed) Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StrapPalette.AccentChanged -= OnAccentChanged;
        }

        base.Dispose(disposing);
    }
}

/// <summary>Phase 1: a sidebar navigation button with an active left accent bar.</summary>
public sealed class StrapNavButton : StrapControlBase
{
    private bool _active;
    private bool _hover;

    public StrapNavButton()
    {
        Cursor = Cursors.Hand;
        TabStop = true;
        SetStyle(ControlStyles.Selectable, true);
        AccessibleRole = AccessibleRole.PageTab; // v2.6
    }

    [DefaultValue("")]
    public string Glyph { get; set; } = string.Empty;

    [DefaultValue(false)]
    public bool Active
    {
        get => _active;
        set
        {
            if (_active == value) return;
            _active = value;
            Invalidate();
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }

        base.OnKeyUp(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ParentBack);
        StrapUi.HighQuality(g);

        var pill = new RectangleF(S(6), S(2), Width - S(12), Height - S(4));

        if (_active || _hover)
        {
            Color fill = _active
                ? StrapPalette.Blend(StrapPalette.Surface, StrapPalette.Accent, 0.16f)
                : StrapPalette.Hover;

            using GraphicsPath path = StrapUi.RoundedRect(pill, S(6));
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
        }

        if (_active)
        {
            using GraphicsPath bar = StrapUi.RoundedRect(new RectangleF(0, S(9), S(3.5f), Height - S(18)), S(1.5f));
            using var accent = new SolidBrush(StrapPalette.Accent);
            g.FillPath(accent, bar);
        }

        if (Focused && ShowFocusCues)
        {
            using GraphicsPath focus = StrapUi.RoundedRect(pill, S(6));
            using var pen = new Pen(Color.FromArgb(140, StrapPalette.Accent), 1f);
            g.DrawPath(pen, focus);
        }

        Color textColor = _active ? StrapPalette.Text : (_hover ? StrapPalette.Blend(StrapPalette.Muted, StrapPalette.Text, 0.6f) : StrapPalette.Muted);
        Color glyphColor = _active ? StrapPalette.Accent : textColor;

        if (!string.IsNullOrEmpty(Glyph))
        {
            StrapUi.DrawText(g, Glyph, StrapFonts.Glyph, new Rectangle(S(18), 0, S(24), Height), glyphColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        // v2.5: a long label ("Windows Optimization") steps down to the compact font instead of an ellipsis.
        var textBounds = new Rectangle(S(50), 0, Width - S(56), Height);
        Font font = _active ? StrapFonts.NavActive : StrapFonts.Nav;
        if (TextRenderer.MeasureText(g, Text ?? string.Empty, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width > textBounds.Width)
        {
            font = _active ? StrapFonts.NavActiveCompact : StrapFonts.NavCompact;
        }

        StrapUi.DrawText(g, Text, font, textBounds, textColor);
    }
}

/// <summary>Phase 1: flat rounded action button.</summary>
public sealed class StrapButton : StrapControlBase
{
    public enum ButtonKind
    {
        Primary,
        Secondary,
        Danger,

        /// <summary>Phase 7: emerald call to action (Launch Roblox).</summary>
        Success
    }

    private bool _hover;
    private bool _pressed;

    public StrapButton()
    {
        Cursor = Cursors.Hand;
        TabStop = true;
        SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick, true);
        Font = StrapFonts.BodySemibold;
        Size = new Size(140, 32);
        AccessibleRole = AccessibleRole.PushButton; // v2.6: screen readers announce it as a button
    }

    [DefaultValue(ButtonKind.Primary)]
    public ButtonKind Kind { get; set; } = ButtonKind.Primary;

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { _pressed = true; FocusIfWindowActive(); Invalidate(); }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (Enabled && e.KeyCode is Keys.Space or Keys.Enter)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }

        base.OnKeyUp(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ParentBack);
        StrapUi.HighQuality(g);

        Color fill;
        Color text;
        Color? border = null;

        switch (Kind)
        {
            case ButtonKind.Secondary:
                fill = StrapPalette.Border;
                text = StrapPalette.Text;
                border = StrapPalette.Blend(StrapPalette.Border, Color.White, 0.08f);
                break;
            case ButtonKind.Danger:
                fill = StrapPalette.Blend(StrapPalette.Surface, StrapPalette.Coral, 0.18f);
                text = StrapPalette.Blend(StrapPalette.Coral, Color.White, 0.25f);
                border = StrapPalette.Blend(StrapPalette.Surface, StrapPalette.Coral, 0.45f);
                break;
            default:
                // Primary and Success (Launch Roblox): the color design, with Obsidian text on
                // light designs (YTZ Gold) and white text on darker ones.
                fill = StrapPalette.Accent;
                text = StrapPalette.OnAccent;
                break;
        }

        bool accentFill = Kind is ButtonKind.Primary or ButtonKind.Success;
        if (Enabled && _pressed) fill = accentFill ? StrapPalette.AccentDeep : StrapPalette.Blend(fill, Color.Black, 0.12f);
        else if (Enabled && _hover) fill = accentFill ? StrapPalette.Blend(fill, StrapPalette.AccentHighlight, 0.35f) : StrapPalette.Blend(fill, Color.White, 0.09f);

        if (!Enabled)
        {
            fill = StrapPalette.Blend(fill, StrapPalette.Surface, 0.55f);
            text = StrapPalette.Blend(text, StrapPalette.Surface, 0.5f);
        }

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (GraphicsPath path = StrapUi.RoundedRect(rect, S(6)))
        {
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);

            if (border.HasValue)
            {
                using var pen = new Pen(border.Value, 1f);
                g.DrawPath(pen, path);
            }

            if (Focused && ShowFocusCues)
            {
                // v2.6: an inset ring in a color that contrasts with the fill (the button's own text
                // color on accent buttons, where an accent ring was invisible), scaled with DPI.
                Color ring = accentFill && Enabled ? text : StrapPalette.Blend(StrapPalette.Accent, Color.White, 0.2f);
                float inset = Math.Max(2f, S(2));
                var inner = new RectangleF(rect.X + inset, rect.Y + inset, rect.Width - 2 * inset, rect.Height - 2 * inset);
                using GraphicsPath ringPath = StrapUi.RoundedRect(inner, Math.Max(1, S(6) - (int)inset));
                using var focus = new Pen(Color.FromArgb(230, ring), Math.Max(1.5f, S(2) * 0.85f)) { DashStyle = DashStyle.Solid };
                g.DrawPath(focus, ringPath);
            }
        }

        StrapUi.DrawText(g, Text, Font, ClientRectangle, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Phase 1: a small rounded status pill (for example MAIN BOOST).</summary>
public sealed class StrapPill : StrapControlBase
{
    private Color _pillColor = StrapPalette.Emerald;

    public StrapPill()
    {
        Font = StrapFonts.Pill;
        Size = new Size(110, 22);
    }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color PillColor
    {
        get => _pillColor;
        set
        {
            if (_pillColor.ToArgb() == value.ToArgb()) return;
            _pillColor = value;
            Invalidate();
        }
    }

    /// <summary>Sets the text and color, then resizes the pill to fit.</summary>
    public void SetState(string text, Color color)
    {
        bool changed = !string.Equals(Text, text, StringComparison.Ordinal) || _pillColor.ToArgb() != color.ToArgb();
        _pillColor = color;
        Text = text;

        if (changed)
        {
            FitToText();
            Invalidate();
        }
    }

    /// <summary>
    /// Phase 5 audit: the width is (re)computed whenever the real DPI is known (handle created,
    /// parent or DPI changed), so a pill measured before it had a window is never too narrow.
    /// The text area is Width - S(20) from S(17), and DrawText adds a little padding, so the
    /// pill reserves S(30) beyond the measured text.
    /// </summary>
    private void FitToText()
    {
        Size measured = TextRenderer.MeasureText(Text ?? string.Empty, Font, Size.Empty, TextFormatFlags.NoPrefix);
        int width = measured.Width + S(30);
        if (Width != width) Width = width;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        FitToText();
    }

    protected override void OnParentChanged(EventArgs e)
    {
        base.OnParentChanged(e);
        FitToText();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        FitToText();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        FitToText();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ParentBack);
        StrapUi.HighQuality(g);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using GraphicsPath path = StrapUi.RoundedRect(rect, rect.Height / 2f);
        using var fill = new SolidBrush(Color.FromArgb(38, _pillColor));
        using var pen = new Pen(Color.FromArgb(120, _pillColor), 1f);
        g.FillPath(fill, path);
        g.DrawPath(pen, path);

        // Status dot.
        float dot = S(6);
        using var dotBrush = new SolidBrush(_pillColor);
        g.FillEllipse(dotBrush, S(8), (Height - dot) / 2f, dot, dot);

        StrapUi.DrawText(g, Text, Font, new Rectangle(S(17), 0, Width - S(20), Height),
            StrapPalette.Blend(_pillColor, Color.White, 0.2f),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Phase 1: the GDI+ vector app logo (gradient tile with a lightning strap mark).</summary>
public sealed class StrapLogo : StrapControlBase
{
    public StrapLogo()
    {
        Size = new Size(34, 34);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ParentBack);
        StrapUi.HighQuality(g);

        // Phase 10: the YTZ Gold monogram (gold-on-black, in the active color design).
        YtzEmblem.Draw(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), StrapPalette.Accent);
    }
}

/// <summary>
/// Phase 10: the YTZ Gold monogram emblem: an Obsidian Black rounded tile with a fine accent
/// rim, a "YTZ" monogram in a highlight-to-deep metallic gradient of the color design and a
/// small bolt tick. One drawing for the sidebar logo, the window, tray and splash icons and the
/// icon given to branded Roblox windows.
/// </summary>
public static class YtzEmblem
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static void Draw(Graphics g, RectangleF rect, Color accent)
    {
        StrapUi.HighQuality(g);
        Color highlight = StrapPalette.HighlightFor(accent);
        Color deep = StrapPalette.DeepFor(accent);
        float w = rect.Width;
        float h = rect.Height;
        float radius = Math.Max(1f, w * 0.24f);

        using (GraphicsPath tile = StrapUi.RoundedRect(rect, radius))
        {
            using (var back = new LinearGradientBrush(rect, ColorTranslator.FromHtml("#1A1A20"), StrapPalette.Obsidian, 90f))
            {
                g.FillPath(back, tile);
            }

            using (var gloss = new LinearGradientBrush(rect, Color.FromArgb(34, highlight), Color.FromArgb(0, highlight), 90f))
            {
                g.FillPath(gloss, tile);
            }

            using var rim = new Pen(Color.FromArgb(w < 24 ? 230 : 190, accent), Math.Max(1f, w / 28f));
            g.DrawPath(rim, tile);
        }

        // Small icons (taskbar, title bar, tray): a larger monogram and no bolt, so "YTZ" stays legible.
        bool small = h < 26f;
        var textRect = small ? new RectangleF(rect.X - w * 0.1f, rect.Y, w * 1.2f, h) : new RectangleF(rect.X, rect.Y - h * 0.07f, w, h);
        using (var font = new Font("Segoe UI Black", Math.Max(4f, h * (small ? 0.40f : 0.31f)), FontStyle.Regular, GraphicsUnit.Pixel))
        using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        using (var metal = new LinearGradientBrush(new RectangleF(rect.X, rect.Y + h * 0.28f, w, h * 0.36f), highlight, deep, 90f))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.DrawString("YTZ", font, metal, textRect, format);
        }

        if (small) return;

        PointF[] bolt =
        {
            new(rect.X + w * 0.53f, rect.Y + h * 0.66f),
            new(rect.X + w * 0.42f, rect.Y + h * 0.79f),
            new(rect.X + w * 0.50f, rect.Y + h * 0.79f),
            new(rect.X + w * 0.47f, rect.Y + h * 0.90f),
            new(rect.X + w * 0.59f, rect.Y + h * 0.76f),
            new(rect.X + w * 0.51f, rect.Y + h * 0.76f)
        };

        using var tick = new SolidBrush(accent);
        g.FillPolygon(tick, bolt);
    }

    /// <summary>The emblem as a 32-bit bitmap of size x size pixels.</summary>
    public static Bitmap Render(int size, Color accent)
    {
        size = Math.Clamp(size, 8, 512);
        var bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bitmap);
        g.Clear(Color.Transparent);
        Draw(g, new RectangleF(0.5f, 0.5f, size - 1.5f, size - 1.5f), accent);
        return bitmap;
    }

    /// <summary>A raw HICON (the caller owns it and frees it with DestroyHIcon).</summary>
    public static IntPtr CreateHIcon(int size, Color accent)
    {
        using Bitmap bitmap = Render(size, accent);
        return bitmap.GetHicon();
    }

    public static void DestroyHIcon(IntPtr handle)
    {
        if (handle != IntPtr.Zero) DestroyIcon(handle);
    }

    /// <summary>A managed Icon that owns its own handle (for Form.Icon and the tray icon).</summary>
    public static Icon CreateIcon(int size, Color accent)
    {
        IntPtr handle = CreateHIcon(size, accent);
        try
        {
            using Icon borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            DestroyHIcon(handle);
        }
    }
}

/// <summary>Phase 1: a rounded card panel with a title and optional subtitle.</summary>
public sealed class StrapCard : Panel
{
    public StrapCard()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = StrapPalette.Surface;
        ForeColor = StrapPalette.Text;
    }

    [DefaultValue("")]
    public string Title { get; set; } = string.Empty;

    [DefaultValue("")]
    public string Subtitle { get; set; } = string.Empty;

    /// <summary>v1.1: an optional safety tag drawn after the title.</summary>
    [DefaultValue(StrapBadge.None)]
    public StrapBadge TitleBadge { get; set; }

    private Color _highlight = Color.Empty;

    /// <summary>v1.5: a gold rim that marks the card (Updates && Install while an update waits). Empty: none.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color Highlight
    {
        get => _highlight;
        set
        {
            if (_highlight == value) return;
            _highlight = value;
            Invalidate();
        }
    }

    private float Scale1 => DeviceDpi / 96f;
    private int S(float v) => (int)Math.Round(v * Scale1);

    /// <summary>Top of the content area (below the title row), in pixels.</summary>
    public int ContentTop => string.IsNullOrEmpty(Title) ? S(14) : S(string.IsNullOrEmpty(Subtitle) ? 42 : 58);

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? StrapPalette.Base);
        StrapUi.HighQuality(g);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using GraphicsPath path = StrapUi.RoundedRect(rect, S(8));
        using var fill = new SolidBrush(StrapPalette.Surface);
        // Phase 10: a warm accent rim on the card that holds the keyboard focus.
        using var pen = _highlight != Color.Empty
            ? new Pen(_highlight, Math.Max(1f, 1.5f * Scale1))
            : new Pen(ContainsFocus ? StrapPalette.FocusBorder : StrapPalette.Border, 1f);
        g.FillPath(fill, path);
        g.DrawPath(pen, path);
    }

    protected override void OnEnter(EventArgs e)
    {
        base.OnEnter(e);
        Invalidate(false);
    }

    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        Invalidate(false);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (string.IsNullOrEmpty(Title)) return;

        int badgeWidth = StrapBadges.Width(TitleBadge, this);
        int badgeRoom = badgeWidth > 0 ? badgeWidth + S(StrapBadges.Gap) : 0;
        StrapUi.DrawText(e.Graphics, Title, StrapFonts.CardTitle,
            new Rectangle(S(16), S(10), Math.Max(0, Width - S(32) - badgeRoom), S(24)), StrapPalette.Text);

        if (badgeWidth > 0)
        {
            // v1.1: [Recommended] / [Beginner Safe] / [Advanced] right after the title.
            int title = TextRenderer.MeasureText(e.Graphics, Title, StrapFonts.CardTitle, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            int x = S(16) + Math.Min(title, Math.Max(0, Width - S(32) - badgeRoom)) + S(StrapBadges.Gap);
            StrapBadges.Draw(e.Graphics, TitleBadge, new Rectangle(x, S(10), badgeWidth, S(24)), this);
        }

        if (!string.IsNullOrEmpty(Subtitle))
        {
            StrapUi.DrawText(e.Graphics, Subtitle, StrapFonts.Small,
                new Rectangle(S(16), S(32), Width - S(32), S(18)), StrapPalette.Muted);
        }
    }
}

/// <summary>Phase 1: a telemetry tile (caption, big value, detail line, accent strip).</summary>
public sealed class StrapStatTile : StrapControlBase
{
    private string _caption = string.Empty;
    private string _value = "--";
    private string _detail = string.Empty;
    private Color _accent = StrapPalette.Blue;

    public StrapStatTile()
    {
        Size = new Size(180, 84);
    }
    // === PART 1 OF 2: END ===
    // === PART 2 OF 2: START ===
    public void SetValues(string caption, string value, string detail, Color accent)
    {
        if (_caption == caption && _value == value && _detail == detail && _accent.ToArgb() == accent.ToArgb())
        {
            return;
        }

        _caption = caption;
        _value = value;
        _detail = detail;
        _accent = accent;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ParentBack);
        StrapUi.HighQuality(g);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (GraphicsPath path = StrapUi.RoundedRect(rect, S(8)))
        {
            using var fill = new SolidBrush(StrapPalette.Surface);
            using var pen = new Pen(StrapPalette.Border, 1f);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }

        using (GraphicsPath strip = StrapUi.RoundedRect(new RectangleF(S(14), S(12), S(18), S(3.5f)), S(1.5f)))
        using (var accent = new SolidBrush(_accent))
        {
            g.FillPath(accent, strip);
        }

        StrapUi.DrawText(g, _caption.ToUpperInvariant(), StrapFonts.Pill,
            new Rectangle(S(14), S(18), Width - S(28), S(18)), StrapPalette.Muted);
        StrapUi.DrawText(g, _value, StrapFonts.Value,
            new Rectangle(S(12), S(34), Width - S(24), S(30)), StrapPalette.Text);
        StrapUi.DrawText(g, _detail, StrapFonts.Small,
            new Rectangle(S(14), Height - S(24), Width - S(28), S(18)), StrapPalette.Muted);
    }
}

/// <summary>Phase 1: a segmented pill selector (for example Auto / Force Main / Force Multi-Alt).</summary>
public sealed class StrapSegmented : StrapControlBase
{
    private readonly List<string> _items = new();
    private int _selectedIndex = -1;
    private int _hoverIndex = -1;

    public StrapSegmented()
    {
        Font = StrapFonts.BodySemibold;
        Size = new Size(300, 32);
        TabStop = true;
        SetStyle(ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PageTabList; // v2.6
    }

    public event EventHandler? SelectedIndexChanged;

    /// <summary>v2.6: screen readers read the choices and the selected one.</summary>
    private void UpdateAccessibleText()
    {
        AccessibleDescription = _selectedIndex >= 0 && _selectedIndex < _items.Count
            ? "Selected: " + _items[_selectedIndex] + " (" + (_selectedIndex + 1) + " of " + _items.Count + "). Left and Right arrows change it."
            : null;
    }

    public IReadOnlyList<string> Items => _items;

    public void SetItems(IEnumerable<string> items, int selectedIndex = 0)
    {
        _items.Clear();
        _items.AddRange(items);
        _selectedIndex = _items.Count == 0 ? -1 : Math.Clamp(selectedIndex, 0, _items.Count - 1);
        _hoverIndex = -1;
        UpdateAccessibleText();
        Invalidate();
    }

    /// <summary>The width that shows every item without clipping.</summary>
    public int PreferredContentWidth()
    {
        int total = S(8);

        foreach (string item in _items)
        {
            total += TextRenderer.MeasureText(item, Font, Size.Empty, TextFormatFlags.NoPrefix).Width + S(22);
        }

        return total;
    }

    [DefaultValue(-1)]
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int next = _items.Count == 0 ? -1 : Math.Clamp(value, 0, _items.Count - 1);
            if (next == _selectedIndex) return;
            _selectedIndex = next;
            UpdateAccessibleText();
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Changes the selection without raising SelectedIndexChanged.</summary>
    public void SetSelectedSilently(int index)
    {
        _selectedIndex = _items.Count == 0 ? -1 : Math.Clamp(index, 0, _items.Count - 1);
        UpdateAccessibleText();
        Invalidate();
    }

    private List<RectangleF> GetSegmentRects()
    {
        var rects = new List<RectangleF>();
        if (_items.Count == 0) return rects;

        float pad = S(3);
        float available = Width - pad * 2;
        var widths = _items.Select(i => (float)TextRenderer.MeasureText(i, Font, Size.Empty, TextFormatFlags.NoPrefix).Width + S(22)).ToList();
        float sum = widths.Sum();
        float scale = sum > 0 ? available / sum : 1f;

        float x = pad;
        foreach (float w in widths)
        {
            float width = w * scale;
            rects.Add(new RectangleF(x, pad, width, Height - pad * 2));
            x += width;
        }

        return rects;
    }

    private int HitTest(Point p)
    {
        List<RectangleF> rects = GetSegmentRects();

        for (int i = 0; i < rects.Count; i++)
        {
            if (rects[i].Contains(p)) return i;
        }

        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int hit = HitTest(e.Location);
        if (hit != _hoverIndex)
        {
            _hoverIndex = hit;
            Invalidate();
        }

        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoverIndex = -1;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && Enabled)
        {
            FocusIfWindowActive();
            int hit = HitTest(e.Location);
            if (hit >= 0) SelectedIndex = hit;
        }

        base.OnMouseDown(e);
    }

    protected override bool IsInputKey(Keys keyData)
    {
        return keyData is Keys.Left or Keys.Right or Keys.Home or Keys.End || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Left && _selectedIndex > 0) SelectedIndex = _selectedIndex - 1;
        else if (e.KeyCode == Keys.Right && _selectedIndex < _items.Count - 1) SelectedIndex = _selectedIndex + 1;
        else if (e.KeyCode == Keys.Home && _items.Count > 0) SelectedIndex = 0;                // v2.6
        else if (e.KeyCode == Keys.End && _items.Count > 0) SelectedIndex = _items.Count - 1;  // v2.6

        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ParentBack);
        StrapUi.HighQuality(g);

        var track = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (GraphicsPath path = StrapUi.RoundedRect(track, S(8)))
        {
            using var fill = new SolidBrush(StrapPalette.Input);
            // v2.6: a clearer focus ring (full accent, DPI-scaled width).
            bool focusRing = Focused && ShowFocusCues;
            using var pen = new Pen(focusRing ? StrapPalette.Accent : StrapPalette.Border, focusRing ? Math.Max(1.5f, S(2) * 0.85f) : 1f);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }

        List<RectangleF> rects = GetSegmentRects();

        for (int i = 0; i < rects.Count; i++)
        {
            bool selected = i == _selectedIndex;
            bool hover = i == _hoverIndex && !selected;

            if (selected || hover)
            {
                using GraphicsPath seg = StrapUi.RoundedRect(rects[i], S(6));
                Color color = selected ? StrapPalette.Accent : StrapPalette.Border;
                if (!Enabled) color = StrapPalette.Blend(color, StrapPalette.Surface, 0.5f);
                using var brush = new SolidBrush(color);
                g.FillPath(brush, seg);
            }

            Color text = selected ? StrapPalette.OnAccent : (hover ? StrapPalette.Text : StrapPalette.Muted);
            if (!Enabled) text = StrapPalette.Blend(text, StrapPalette.Surface, 0.4f);

            StrapUi.DrawText(g, _items[i], Font, Rectangle.Round(rects[i]), text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}

/// <summary>
/// Phase 10: a color design swatch card: the design's primary-to-highlight metallic band over
/// an Obsidian Black strip (with a highlight sample line), so each card shows the accent and its
/// contrast on black. The selected card gets a bright rim and a check mark.
/// </summary>
public sealed class StrapSwatch : StrapControlBase
{
    private bool _selected;
    private bool _hover;

    public StrapSwatch()
    {
        Size = new Size(40, 32);
        Cursor = Cursors.Hand;
    }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color SwatchColor { get; set; } = StrapPalette.DefaultAccent;

    [DefaultValue(false)]
    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            Invalidate();
        }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ParentBack);
        StrapUi.HighQuality(g);

        Color highlight = StrapPalette.HighlightFor(SwatchColor);
        var rect = new RectangleF(S(2), S(2), Width - S(4) - 1, Height - S(4) - 1);
        float band = rect.Height * 0.62f;

        using (GraphicsPath card = StrapUi.RoundedRect(rect, S(5)))
        {
            using (var black = new SolidBrush(StrapPalette.Obsidian)) g.FillPath(black, card);

            Region? old = g.Clip;
            g.SetClip(card, CombineMode.Intersect);
            using (var metal = new LinearGradientBrush(new RectangleF(rect.X, rect.Y, rect.Width, band + 1), highlight, SwatchColor, 60f))
            {
                g.FillRectangle(metal, rect.X, rect.Y, rect.Width, band);
            }

            using (var sample = new SolidBrush(highlight))
            {
                float lineH = Math.Max(1.5f, S(2.5f));
                g.FillRectangle(sample, rect.X + S(5), rect.Y + band + (rect.Height - band - lineH) / 2f, rect.Width * 0.45f, lineH);
            }

            g.Clip = old;

            Color rim = _selected ? StrapPalette.Text : _hover ? StrapPalette.Blend(StrapPalette.Border, highlight, 0.6f) : StrapPalette.Border;
            using var pen = new Pen(rim, _selected ? S(2) : 1f);
            g.DrawPath(pen, card);
        }

        if (_selected)
        {
            using var mark = new Pen(StrapPalette.OnColor(SwatchColor), Math.Max(1.5f, S(1.8f)))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            float cx = rect.Right - S(10), cy = rect.Y + band / 2f;
            g.DrawLines(mark, new[]
            {
                new PointF(cx - S(4), cy),
                new PointF(cx - S(1.3f), cy + S(2.8f)),
                new PointF(cx + S(4), cy - S(3))
            });
        }
    }
}
// === PART 2 OF 2: END ===
// === PART 3 (StrapCheckBox): START ===

/// <summary>
/// An owner-drawn dark check box that replaces the stock white Windows box. It is still a
/// CheckBox (Checked, CheckState, CheckedChanged, AutoCheck, keyboard Space, AutoSize and
/// AutoEllipsis all work as before), only the painting is new:
/// - unchecked: a dark rounded box with a soft border (accent border on hover),
/// - checked: a vibrant emerald fill with a crisp white check mark (a white bar when
///   Indeterminate),
/// - disabled: a dimmed box with a subtle red border when unchecked and a faded green when
///   checked, and muted text.
/// UseStrapColors (the strap pages) draws the text in StrapPalette colors; otherwise the text
/// follows ForeColor, so the classic pages keep following ThemeManager's light/dark theme.
/// FlatStyle and FlatAppearance are ignored. Scales with the monitor DPI.
/// </summary>
public sealed class StrapCheckBox : CheckBox
{
    private const float BoxSize = 16f;
    private const float BoxGap = 7f;

    private bool _hover;
    private bool _pressed;
    private bool _useStrapColors;

    public StrapCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        Cursor = Cursors.Hand;
        StrapPalette.AccentChanged += OnAccentChanged;
    }

    /// <summary>Text in StrapPalette colors (strap pages) instead of ForeColor.</summary>
    [DefaultValue(false)]
    public bool UseStrapColors
    {
        get => _useStrapColors;
        set
        {
            if (_useStrapColors == value) return;
            _useStrapColors = value;
            Invalidate();
        }
    }

    private float Scale1 => DeviceDpi / 96f;
    private float S(float value) => value * Scale1;

    private void OnAccentChanged(object? sender, EventArgs e)
    {
        if (!IsDisposed) Invalidate();
    }

    /// <summary>Box + gap + text, at least as tall as the stock 19 px check box.</summary>
    public override Size GetPreferredSize(Size proposedSize)
    {
        Size text = TextRenderer.MeasureText(Text ?? string.Empty, Font, Size.Empty,
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        int width = NeededWidth() + Padding.Horizontal;
        int height = Math.Max((int)Math.Ceiling(S(19)), Math.Max(text.Height, (int)Math.Ceiling(S(BoxSize + 3)))) + Padding.Vertical;
        return new Size(width, height);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
    protected override void OnCheckStateChanged(EventArgs e) { Invalidate(); base.OnCheckStateChanged(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        // Painted in OnPaint.
    }

    /// <summary>Own opaque BackColor, else the first opaque parent's.</summary>
    private Color EffectiveBackColor()
    {
        if (BackColor.A == 255) return BackColor;

        for (Control? c = Parent; c != null; c = c.Parent)
        {
            if (c.BackColor.A == 255) return c.BackColor;
        }

        return StrapPalette.Base;
    }

    private static bool IsDark(Color c) => (c.R * 299 + c.G * 587 + c.B * 114) / 1000 < 128;

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Color back = EffectiveBackColor();
        g.Clear(back);
        StrapUi.HighQuality(g);

        bool dark = IsDark(back);
        bool on = CheckState != CheckState.Unchecked;
        // Phase 9: the checked fill follows the accent theme (Emerald by default).
        Color green = StrapPalette.Accent;

        // ---- Box ----
        float box = S(BoxSize);
        var rect = new RectangleF(S(1), (Height - box) / 2f, box, box);
        Color fill;
        Color border;

        if (!Enabled)
        {
            fill = on ? StrapPalette.Blend(back, green, 0.38f) : StrapPalette.Blend(back, dark ? Color.White : Color.Black, 0.04f);
            border = on ? StrapPalette.Blend(back, green, 0.5f) : StrapPalette.Blend(back, StrapPalette.Coral, 0.38f);
        }
        else if (on)
        {
            fill = green;
            if (_pressed) fill = StrapPalette.Blend(fill, Color.Black, 0.12f);
            else if (_hover) fill = StrapPalette.Blend(fill, Color.White, 0.10f);
            border = StrapPalette.Blend(green, Color.White, 0.15f);
        }
        else
        {
            fill = dark ? StrapPalette.Blend(back, Color.Black, 0.25f) : StrapPalette.Blend(back, Color.Black, 0.04f);
            if (dark) fill = StrapPalette.Blend(fill, StrapPalette.Input, 0.5f);
            if (_pressed) fill = StrapPalette.Blend(fill, green, 0.15f);

            border = _hover
                ? StrapPalette.Blend(back, green, 0.75f)
                : dark ? StrapPalette.Blend(StrapPalette.Border, Color.White, 0.18f) : StrapPalette.Blend(back, Color.Black, 0.38f);
        }

        using (var path = StrapUi.RoundedRect(rect, S(4)))
        {
            using var brush = new SolidBrush(fill);
            using var pen = new Pen(border, Math.Max(1f, S(1.2f)));
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }

        // ---- Mark ----
        if (on)
        {
            // Phase 10: Obsidian marks on light designs (YTZ Gold), white on darker ones.
            Color onAccent = StrapPalette.OnAccent;
            Color markColor = Enabled ? onAccent : Color.FromArgb(200, onAccent);
            using var mark = new Pen(markColor, Math.Max(1.6f, S(2f)))
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Round,
                LineJoin = System.Drawing.Drawing2D.LineJoin.Round
            };

            if (CheckState == CheckState.Indeterminate)
            {
                float y = rect.Y + rect.Height / 2f;
                g.DrawLine(mark, rect.X + box * 0.28f, y, rect.Right - box * 0.28f, y);
            }
            else
            {
                g.DrawLines(mark, new[]
                {
                    new PointF(rect.X + box * 0.24f, rect.Y + box * 0.53f),
                    new PointF(rect.X + box * 0.43f, rect.Y + box * 0.71f),
                    new PointF(rect.X + box * 0.77f, rect.Y + box * 0.31f)
                });
            }
        }

        // ---- Focus ring ----
        if (Focused && ShowFocusCues)
        {
            var ring = RectangleF.Inflate(rect, S(2), S(2));
            using var path = StrapUi.RoundedRect(ring, S(5));
            using var pen = new Pen(Color.FromArgb(150, StrapPalette.Accent), 1f);
            g.DrawPath(pen, path);
        }

        // ---- Text ----
        Color text;
        if (_useStrapColors)
        {
            text = Enabled ? StrapPalette.Text : StrapPalette.Blend(StrapPalette.Muted, back, 0.25f);
        }
        else
        {
            text = Enabled ? ForeColor : StrapPalette.Blend(ForeColor, back, 0.5f);
        }

        int textLeft = (int)Math.Ceiling(S(BoxSize + BoxGap));
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        if (AutoEllipsis) flags |= TextFormatFlags.EndEllipsis;

        // v1.1: the text gives up room for the badge, never the other way round.
        int badgeWidth = StrapBadges.Width(Badge, this);
        int badgeRoom = badgeWidth > 0 ? badgeWidth + (int)Math.Ceiling(S(StrapBadges.Gap)) : 0;
        int textRoom = Math.Max(0, Width - textLeft - badgeRoom);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(textLeft, 0, textRoom, Height), text, flags);

        if (badgeWidth > 0 && Width - textLeft >= badgeRoom)
        {
            int measured = TextRenderer.MeasureText(g, Text ?? string.Empty, Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            int x = textLeft + Math.Min(measured, textRoom) + (int)Math.Ceiling(S(StrapBadges.Gap));
            StrapBadges.Draw(g, Badge, new Rectangle(x, 0, badgeWidth, Height), this, Enabled);
        }
    }

    /// <summary>v1.1: a [Recommended] / [Beginner Safe] / [Advanced] pill after the text.</summary>
    [DefaultValue(StrapBadge.None)]
    public StrapBadge Badge
    {
        get => _badge;
        set
        {
            if (_badge == value) return;
            _badge = value;
            if (AutoSize) Width = NeededWidth() + Padding.Horizontal; // AutoSize does not see the badge change
            Invalidate();
        }
    }

    private StrapBadge _badge;

    /// <summary>Box + gap + text + badge: what the control needs on one line.</summary>
    public int NeededWidth()
    {
        int text = TextRenderer.MeasureText(Text ?? string.Empty, Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        int badge = StrapBadges.Width(Badge, this);
        return (int)Math.Ceiling(S(BoxSize + BoxGap + 2)) + text + (badge > 0 ? badge + (int)Math.Ceiling(S(StrapBadges.Gap)) : 0);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) StrapPalette.AccentChanged -= OnAccentChanged;
        base.Dispose(disposing);
    }
}
// === PART 3 (StrapCheckBox): END ===

/// <summary>v1.1: the beginner-friendly safety tags next to settings.</summary>
public enum StrapBadge
{
    None,

    /// <summary>The setting most people should leave on.</summary>
    Recommended,

    /// <summary>Cannot break anything; fine to try.</summary>
    BeginnerSafe,

    /// <summary>An expert tweak: leave it alone unless you know why you want it.</summary>
    Advanced
}

/// <summary>v1.1: drawing for StrapBadge pills (check boxes and card titles).</summary>
public static class StrapBadges
{
    public const float Gap = 8f;

    public static string Text(StrapBadge badge) => badge switch
    {
        StrapBadge.Recommended => "Recommended",
        StrapBadge.BeginnerSafe => "Beginner Safe",
        StrapBadge.Advanced => "Advanced",
        _ => string.Empty
    };

    public static string Tooltip(StrapBadge badge) => badge switch
    {
        StrapBadge.Recommended => "Recommended: most people should leave this as it is.",
        StrapBadge.BeginnerSafe => "Beginner Safe: it can't break anything, and you can switch it back at any time.",
        StrapBadge.Advanced => "Advanced: an expert tweak. Leave it alone unless you know why you want it.",
        _ => string.Empty
    };

    public static Color ColorOf(StrapBadge badge) => badge switch
    {
        StrapBadge.Recommended => StrapPalette.Emerald,
        StrapBadge.BeginnerSafe => StrapPalette.Blue,
        StrapBadge.Advanced => ColorTranslator.FromHtml("#A78BFA"),
        _ => StrapPalette.Muted
    };

    private static float Scale(Control owner) => owner.DeviceDpi / 96f;

    /// <summary>The pill's width in pixels (0 for None).</summary>
    public static int Width(StrapBadge badge, Control owner)
    {
        if (badge == StrapBadge.None) return 0;
        int text = TextRenderer.MeasureText(Text(badge), StrapFonts.Pill, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        return text + (int)Math.Ceiling(12 * Scale(owner));
    }

    /// <summary>Draws the pill vertically centred in bounds (left aligned).</summary>
    public static void Draw(Graphics g, StrapBadge badge, Rectangle bounds, Control owner, bool enabled = true)
    {
        if (badge == StrapBadge.None) return;

        float s = Scale(owner);
        float h = Math.Min(bounds.Height, 17 * s);
        var rect = new RectangleF(bounds.X + 0.5f, bounds.Y + (bounds.Height - h) / 2f, bounds.Width - 1f, h);
        Color color = ColorOf(badge);
        if (!enabled) color = StrapPalette.Blend(color, StrapPalette.Muted, 0.6f);

        StrapUi.HighQuality(g);
        using (GraphicsPath path = StrapUi.RoundedRect(rect, rect.Height / 2f))
        using (var fill = new SolidBrush(Color.FromArgb(34, color)))
        using (var pen = new Pen(Color.FromArgb(110, color), 1f))
        {
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }

        TextRenderer.DrawText(g, Text(badge), StrapFonts.Pill, Rectangle.Round(rect), StrapPalette.Blend(color, Color.White, 0.25f),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}

/// <summary>
/// v1.6: a painted dark slider (accent fill, round thumb) for the crosshair designer: the stock
/// TrackBar cannot be themed. Mouse drag, click-to-jump, wheel and arrow keys change Value.
/// </summary>
public sealed class StrapSlider : StrapControlBase
{
    private int _minimum;
    private int _maximum = 100;
    private int _value;
    private bool _drag;

    public StrapSlider()
    {
        Size = new Size(160, 24);
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.Slider; // v2.6
    }

    public event EventHandler? ValueChanged;

    [DefaultValue(0)]
    public int Minimum { get => _minimum; set { _minimum = value; Value = _value; Invalidate(); } }

    [DefaultValue(100)]
    public int Maximum { get => _maximum; set { _maximum = Math.Max(_minimum, value); Value = _value; Invalidate(); } }

    [DefaultValue(0)]
    public int Value
    {
        get => _value;
        set
        {
            int v = Math.Clamp(value, _minimum, _maximum);
            if (v == _value) return;
            _value = v;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private float TrackLeft => S(8);
    private float TrackRight => Width - S(8);

    private void SetFromX(int x)
    {
        float t = Math.Clamp((x - TrackLeft) / Math.Max(1f, TrackRight - TrackLeft), 0f, 1f);
        Value = _minimum + (int)Math.Round(t * (_maximum - _minimum));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        FocusIfWindowActive();
        if (e.Button == MouseButtons.Left) { _drag = true; SetFromX(e.X); }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e) { if (_drag) SetFromX(e.X); base.OnMouseMove(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _drag = false; base.OnMouseUp(e); }
    protected override void OnMouseWheel(MouseEventArgs e) { Value += Math.Sign(e.Delta); base.OnMouseWheel(e); }
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Left or Keys.Down) Value--;
        else if (e.KeyCode is Keys.Right or Keys.Up) Value++;
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ParentBack);
        StrapUi.HighQuality(g);

        float cy = Height / 2f;
        float h = Math.Max(3f, S(4));
        float t = _maximum == _minimum ? 0 : (float)(_value - _minimum) / (_maximum - _minimum);
        float x = TrackLeft + t * (TrackRight - TrackLeft);

        using (GraphicsPath track = StrapUi.RoundedRect(new RectangleF(TrackLeft, cy - h / 2, TrackRight - TrackLeft, h), h / 2))
        using (var back = new SolidBrush(StrapPalette.Border))
        {
            g.FillPath(back, track);
        }

        if (x > TrackLeft + 0.5f)
        {
            using GraphicsPath fill = StrapUi.RoundedRect(new RectangleF(TrackLeft, cy - h / 2, x - TrackLeft, h), h / 2);
            using var accent = new SolidBrush(Enabled ? StrapPalette.Accent : StrapPalette.Muted);
            g.FillPath(accent, fill);
        }

        float r = S(7);
        using (var thumb = new SolidBrush(Enabled ? StrapPalette.Text : StrapPalette.Muted)) g.FillEllipse(thumb, x - r, cy - r, r * 2, r * 2);
        using (var rim = new Pen(Focused ? StrapPalette.Accent : StrapPalette.Border, Focused ? S(2) : 1f)) g.DrawEllipse(rim, x - r, cy - r, r * 2, r * 2);
    }
}

/// <summary>
/// v1.6: a row of small read-only status pills (Account Status snapshot on Solo Home). Pills that
/// do not fit are left out, never clipped.
/// </summary>
public sealed class StrapPillRow : StrapControlBase
{
    private readonly List<(string Text, Color Color)> _pills = new();

    public StrapPillRow()
    {
        Size = new Size(300, 24);
    }

    public void SetPills(IEnumerable<(string Text, Color Color)> pills)
    {
        _pills.Clear();
        _pills.AddRange(pills);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Color back = ParentBack;
        g.Clear(back);
        StrapUi.HighQuality(g);

        float x = 0;
        int h = Math.Min(Height - 2, S(22));
        float y = (Height - h) / 2f;
        foreach ((string text, Color color) in _pills)
        {
            Size size = TextRenderer.MeasureText(g, text, StrapFonts.Pill, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            float w = size.Width + S(16);
            if (x + w > Width) break;

            var rect = new RectangleF(x, y, w, h);
            using (GraphicsPath path = StrapUi.RoundedRect(rect, h / 2f))
            using (var fill = new SolidBrush(StrapPalette.Blend(back, color, 0.20f)))
            using (var pen = new Pen(StrapPalette.Blend(back, color, 0.55f), 1))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }

            TextRenderer.DrawText(g, text, StrapFonts.Pill, Rectangle.Round(rect), color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            x += w + S(6);
        }
    }
}
/// <summary>
/// v2.6: skips rebuilding a grid whose rows have not changed since the last refresh (the health
/// pages refresh every few seconds; an unchanged grid is no longer cleared, refilled and repainted,
/// so scrolling, selection and tooltips stay put).
/// </summary>
internal static class GridRefresh
{
    /// <summary>True when the rows differ from the last call for this grid (and remembers them).</summary>
    public static bool Changed(DataGridView grid, IEnumerable<string> rowKeys)
    {
        string signature = string.Join("\u001f", rowKeys);
        if (Signatures.TryGetValue(grid, out Holder? last) && last.Value == signature) return false;
        Signatures.AddOrUpdate(grid, new Holder(signature));
        return true;
    }

    /// <summary>Forget a grid's rows (after a theme change, so the next refresh rebuilds it).</summary>
    public static void Reset(DataGridView grid) => Signatures.Remove(grid);

    private sealed record Holder(string Value);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DataGridView, Holder> Signatures = new();
}
