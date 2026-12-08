// === PART 1 OF 2: START ===
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RobloxAccountManager;

/// <summary>
/// How ThemeManager colors a button in Dark Mode. Auto picks a role from the button's name and
/// text (launch/start/save are Primary, stop/close/kill/delete are Danger, the rest Utility).
/// </summary>
public enum ButtonRole
{
    Auto,
    Primary,
    Danger,
    Utility
}

/// <summary>
/// Light and Dark Mode styling for every form and control.
/// v2.7 (Modern Deep-Slate UI): a layered slate palette (canvas, elevated cards, inputs and 1px
/// borders), a native dark Windows 10/11 title bar, color-coded flat action buttons with hover
/// highlights, owner-drawn TabControl tabs with an indigo active-tab bar, custom-painted
/// GroupBox cards with rounded hairline borders, and polished DataGridView grids (alternating
/// rows, 28 px rows, borderless dark headers and colored status keywords).
/// Every public member from before v2.7 is kept with the same signature, so callers compile
/// unchanged. Light Mode keeps the normal Windows look. Call from the UI thread.
/// </summary>
public static class ThemeManager
{
    // ---------- v2.7: Deep-Slate palette ----------

    // Phase 5 (YTZStrap): the classic pages use the exact StrapPalette, so every page of the app
    // looks like one surface: Base canvas, Surface cards, Input fields, Border hairlines.

    // Main canvas (forms and tab pages).
    public static readonly Color DarkCanvas = StrapPalette.Base;

    // Elevated card background (group boxes, menus, status strips).
    public static readonly Color DarkCard = StrapPalette.Surface;

    // Input controls (text boxes, combo boxes, numeric boxes, lists).
    public static readonly Color DarkInput = StrapPalette.Input;

    // Crisp 1px borders (a touch lighter than the card border so inputs read as fields).
    public static readonly Color DarkHairline = ColorTranslator.FromHtml("#2E2E34");

    // Primary and secondary (muted) text.
    public static readonly Color DarkPrimaryText = StrapPalette.Text;
    public static readonly Color DarkMutedText = StrapPalette.Muted;

    // Action button colors: the color design (YTZ Gold by default) for primary actions, an
    // obsidian slate secondary and crimson destructive. (The AccentEmerald name is kept for the
    // existing call sites; since Phase 10 it follows StrapPalette.Accent.)
    public static Color AccentEmerald => StrapPalette.Accent;
    public static readonly Color AccentCoral = ColorTranslator.FromHtml("#DC2626");
    public static readonly Color AccentSlate = ColorTranslator.FromHtml("#26262B");

    // Active tab indicator bar (the color design).
    public static Color AccentIndigo => StrapPalette.Accent;

    // Data grid colors: Surface rows, slightly lifted alternate rows, a dark header and an
    // accent-tinted selection with an accent edge (painted in Grid_CellPainting).
    public static readonly Color GridRowDark = StrapPalette.Surface;
    public static readonly Color GridRowAltDark = ColorTranslator.FromHtml("#16161A");
    public static readonly Color GridHeaderDark = ColorTranslator.FromHtml("#1A1A1F");
    public static Color GridSelectionDark => StrapPalette.Blend(StrapPalette.Surface, StrapPalette.Accent, 0.2f);

    // Status keyword colors in grids (Dark Mode).
    public static readonly Color StatusGoodDark = StrapPalette.Emerald;
    public static readonly Color StatusWarnDark = ColorTranslator.FromHtml("#FBBF24");
    public static readonly Color StatusBadDark = ColorTranslator.FromHtml("#F87171");

    // Status keyword colors in grids (Light Mode, darker so they read on white).
    public static readonly Color StatusGoodLight = ColorTranslator.FromHtml("#059669");
    public static readonly Color StatusWarnLight = ColorTranslator.FromHtml("#B45309");
    public static readonly Color StatusBadLight = ColorTranslator.FromHtml("#DC2626");

    // Light Mode alternating grid rows.
    private static readonly Color GridRowLight = Color.White;
    private static readonly Color GridRowAltLight = ColorTranslator.FromHtml("#F8FAFC");

    // ---------- Colors from before v2.7 (same names, now mapped onto the palette) ----------

    public static readonly Color DarkBack = DarkCanvas;
    public static readonly Color DarkPanel = DarkCard;
    public static readonly Color DarkButton = DarkInput;
    public static readonly Color DarkText = DarkPrimaryText;
    public static readonly Color DarkBorder = DarkHairline;
    public static readonly Color DarkButtonHover = ColorTranslator.FromHtml("#34343B");

    public static readonly Color DarkErrorText = StatusBadDark;
    public static readonly Color LightErrorText = Color.Firebrick;

    public static bool IsDark { get; private set; } = false;
    public static Color ErrorText => IsDark ? DarkErrorText : LightErrorText;

    // ---------- Native title bar ----------

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int attributeValue, int attributeSize);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    // Windows 10 20H1+ and Windows 11.
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    // Windows 10 1809 to 1909 used 19 for the same setting.
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;

    // Windows 11 only: window border and caption colors (COLORREF 0x00BBGGRR).
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_COLOR_DEFAULT = unchecked((int)0xFFFFFFFF);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;

    private const int WM_PAINT = 0x000F;

    // ---------- Per-control bookkeeping (weak, so disposed controls are collected) ----------

    private sealed class Marker
    {
    }

    private static readonly ConditionalWeakTable<Form, Marker> TitleBarHooked = new();
    private static readonly ConditionalWeakTable<TabControl, TabBorderPainter> TabPainters = new();
    private static readonly ConditionalWeakTable<GroupBox, Marker> GroupBoxHooked = new();
    private static readonly ConditionalWeakTable<DataGridView, Marker> GridHooked = new();
    private static readonly ConditionalWeakTable<DataGridView, Marker> GridRestylePending = new();
    private static readonly ConditionalWeakTable<Button, StrongBox<ButtonRole>> ButtonRoles = new();

    private static readonly string[] PrimaryButtonWords = { "launch", "start", "save", "apply", "grab" };
    private static readonly string[] DangerButtonWords = { "stop", "close", "kill", "delete", "remove", "clear", "reset" };
    private static readonly string[] MutedLabelWords = { "hint", "note", "summary", "muted", "caption" };

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public DarkColorTable() { UseSystemColors = false; }

        public override Color ToolStripDropDownBackground => DarkCard;
        public override Color ImageMarginGradientBegin => DarkCard;
        public override Color ImageMarginGradientMiddle => DarkCard;
        public override Color ImageMarginGradientEnd => DarkCard;
        public override Color MenuBorder => DarkHairline;
        public override Color MenuItemBorder => DarkHairline;
        public override Color MenuItemSelected => DarkInput;
        public override Color MenuItemSelectedGradientBegin => DarkInput;
        public override Color MenuItemSelectedGradientEnd => DarkInput;
        public override Color MenuItemPressedGradientBegin => DarkInput;
        public override Color MenuItemPressedGradientMiddle => DarkInput;
        public override Color MenuItemPressedGradientEnd => DarkInput;
        public override Color MenuStripGradientBegin => DarkCard;
        public override Color MenuStripGradientEnd => DarkCard;
        public override Color SeparatorDark => DarkHairline;
        public override Color SeparatorLight => DarkHairline;
        public override Color StatusStripGradientBegin => DarkCard;
        public override Color StatusStripGradientEnd => DarkCard;
        public override Color ToolStripBorder => DarkCard;
        public override Color ToolStripGradientBegin => DarkCard;
        public override Color ToolStripGradientMiddle => DarkCard;
        public override Color ToolStripGradientEnd => DarkCard;
        public override Color ButtonSelectedHighlight => DarkInput;
        public override Color ButtonSelectedGradientBegin => DarkInput;
        public override Color ButtonSelectedGradientEnd => DarkInput;
        public override Color ButtonSelectedBorder => DarkHairline;
    }

    // =====================================================================
    // Public API
    // =====================================================================

    /// <summary>
    /// Themes root and every control inside it. For a Form, the Windows title bar is themed too.
    /// Safe to call again on the same controls (event hooks are added only once).
    /// </summary>
    public static void ApplyTheme(Control root, bool isDark)
    {
        ArgumentNullException.ThrowIfNull(root);
        IsDark = isDark;

        root.SuspendLayout();
        try
        {
            ThemeControl(root, isDark);
        }
        finally
        {
            root.ResumeLayout(true);
        }

        if (root is Form form)
        {
            ApplyTitleBar(form, isDark);
        }

        root.Invalidate(true);
    }

    public static void ApplyMenuTheme(ToolStrip menu, bool isDark)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ThemeToolStrip(menu, isDark);
    }

    /// <summary>
    /// v2.7: Overrides the automatic button color for one button (for example a "Save" button
    /// that should stay neutral). Applied at once in Dark Mode and on every later ApplyTheme.
    /// </summary>
    public static void SetButtonRole(Button button, ButtonRole role)
    {
        ArgumentNullException.ThrowIfNull(button);

        ButtonRoles.Remove(button);
        ButtonRoles.Add(button, new StrongBox<ButtonRole>(role));

        if (IsDark)
        {
            StyleButton(button, true);
        }
    }

    /// <summary>
    /// v2.7: Styles a grid: alternating rows (#161A23 / #1B202C in Dark Mode), 28 px rows,
    /// borderless dark headers (#1E2433), a subtle selection (#2B3654) and colored status
    /// keywords (Running in emerald; Launching, Coffee Break and Scheduled in amber;
    /// Disconnected and Quarantined in coral). ApplyTheme calls it for every grid; it is public
    /// so a grid created later can be styled directly.
    /// </summary>
    public static void StyleDataGridView(DataGridView grid, bool isDark)
    {
        ArgumentNullException.ThrowIfNull(grid);

        HookGrid(grid);
        ApplyGridStyle(grid, isDark);
    }

    // =====================================================================
    // Control walk
    // =====================================================================

    private static void SetColors(Control c, Color back, Color fore, bool dark)
    {
        if (dark)
        {
            c.BackColor = back;
            c.ForeColor = fore;
        }
        else
        {
            c.ResetBackColor();
            c.ResetForeColor();
        }
    }

    private static void ThemeControl(Control c, bool dark)
    {
        switch (c)
        {
            case Form:
                SetColors(c, DarkCanvas, DarkPrimaryText, dark);
                break;

            case TabControl tabControl:
                StyleTabControl(tabControl, dark);
                break;

            case TabPage tabPage:
                if (dark)
                {
                    tabPage.BackColor = DarkCanvas;
                    tabPage.ForeColor = DarkPrimaryText;
                }
                else
                {
                    tabPage.ResetBackColor();
                    tabPage.ResetForeColor();
                    tabPage.UseVisualStyleBackColor = true;
                }
                break;

            case GroupBox groupBox:
                StyleGroupBox(groupBox, dark);
                break;

            case Button button:
                StyleButton(button, dark);
                break;

            case TextBox textBox:
                SetColors(textBox, DarkInput, DarkPrimaryText, dark);
                textBox.BorderStyle = dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;
                break;

            case ComboBox comboBox:
                comboBox.FlatStyle = dark ? FlatStyle.Flat : FlatStyle.Standard;
                SetColors(comboBox, DarkInput, DarkPrimaryText, dark);
                HookComboChrome(comboBox);
                comboBox.Invalidate();
                break;

            case NumericUpDown numeric:
                SetColors(numeric, DarkInput, DarkPrimaryText, dark);
                numeric.BorderStyle = dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;
                HookNumericChrome(numeric);
                numeric.Invalidate(true);
                break;

            case ListBox listBox:
                SetColors(listBox, DarkInput, DarkPrimaryText, dark);
                // Phase 5: lists sit borderless inside their dark cards.
                listBox.BorderStyle = dark ? BorderStyle.None : BorderStyle.Fixed3D;
                StyleListBox(listBox, dark);
                break;

            case DataGridView grid:
                StyleDataGridView(grid, dark);
                break;

            case ToolStrip strip:
                ThemeToolStrip(strip, dark);
                break;

            case Label label when IsMutedLabel(label):
                if (dark)
                {
                    label.ForeColor = DarkMutedText;
                }
                else
                {
                    label.ResetForeColor();
                }
                break;

            default:
                if (dark)
                {
                    c.ForeColor = DarkPrimaryText;
                }
                else
                {
                    c.ResetForeColor();
                }
                break;
        }

        foreach (Control child in c.Controls)
        {
            ThemeControl(child, dark);
        }
    }

    private static bool IsMutedLabel(Label label)
    {
        string name = label.Name ?? string.Empty;
        return MutedLabelWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    private static void ThemeToolStrip(ToolStrip strip, bool dark)
    {
        if (dark)
        {
            strip.Renderer = new ToolStripProfessionalRenderer(new DarkColorTable());
            strip.BackColor = DarkCard;
            strip.ForeColor = DarkPrimaryText;
            foreach (ToolStripItem item in strip.Items)
            {
                ThemeToolStripItem(item, true);
            }
        }
        else
        {
            strip.RenderMode = ToolStripRenderMode.ManagerRenderMode;
            strip.ResetBackColor();
            strip.ResetForeColor();
            foreach (ToolStripItem item in strip.Items)
            {
                ThemeToolStripItem(item, false);
            }
        }
    }

    private static void ThemeToolStripItem(ToolStripItem item, bool dark)
    {
        if (dark)
        {
            item.BackColor = DarkCard;
            item.ForeColor = DarkPrimaryText;
        }
        else
        {
            item.ResetBackColor();
            item.ResetForeColor();
        }

        if (item is ToolStripDropDownItem dropDown)
        {
            foreach (ToolStripItem child in dropDown.DropDownItems)
            {
                ThemeToolStripItem(child, dark);
            }
        }
    }

    // =====================================================================
    // Native dark title bar
    // =====================================================================

    /// <summary>
    /// v2.7: DWMWA_USE_IMMERSIVE_DARK_MODE (20, falling back to 19 on Windows 10 before 20H1),
    /// plus on Windows 11 a caption and border color that match the canvas. The frame is
    /// redrawn so the change shows at once. A form without a handle yet is themed as soon as
    /// its handle is created.
    /// </summary>
    private static void ApplyTitleBar(Form form, bool dark)
    {
        if (!TitleBarHooked.TryGetValue(form, out _))
        {
            TitleBarHooked.Add(form, new Marker());
            form.HandleCreated += (_, _) => SetTitleBar(form, IsDark);
        }

        if (form.IsHandleCreated)
        {
            SetTitleBar(form, dark);
        }
    }

    private static void SetTitleBar(Form form, bool dark)
    {
        try
        {
            IntPtr handle = form.Handle;
            int useDark = dark ? 1 : 0;

            if (DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDark, sizeof(int));
            }

            // Windows 11 only; older versions return an error, which is ignored.
            int caption = dark ? ToColorRef(DarkCanvas) : DWMWA_COLOR_DEFAULT;
            int border = dark ? ToColorRef(DarkHairline) : DWMWA_COLOR_DEFAULT;
            DwmSetWindowAttribute(handle, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
            DwmSetWindowAttribute(handle, DWMWA_BORDER_COLOR, ref border, sizeof(int));

            SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
        catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException ||
                                   ex is ObjectDisposedException || ex is InvalidOperationException)
        {
            // Windows versions without dark title bars, or a form that is closing.
        }
    }

    private static int ToColorRef(Color color)
    {
        return color.R | (color.G << 8) | (color.B << 16);
    }

    // =====================================================================
    // Buttons
    // =====================================================================

    private static ButtonRole ResolveButtonRole(Button button)
    {
        if (ButtonRoles.TryGetValue(button, out StrongBox<ButtonRole>? box) && box.Value != ButtonRole.Auto)
        {
            return box.Value;
        }

        // "Startup Password" is a settings button, not a launch, so "startup" is not "start".
        string key = ((button.Name ?? string.Empty) + " " + (button.Text ?? string.Empty))
            .Replace("startup", string.Empty, StringComparison.OrdinalIgnoreCase);

        if (DangerButtonWords.Any(word => key.Contains(word, StringComparison.OrdinalIgnoreCase)))
        {
            return ButtonRole.Danger;
        }

        if (PrimaryButtonWords.Any(word => key.Contains(word, StringComparison.OrdinalIgnoreCase)))
        {
            return ButtonRole.Primary;
        }

        return ButtonRole.Utility;
    }

    /// <summary>
    /// v2.7: Dark Mode buttons are flat with a 1px border: Primary in emerald, Danger in coral,
    /// Utility in slate, each with a lighter hover and a darker pressed color. Light Mode keeps
    /// the standard Windows button.
    /// </summary>
    private static void StyleButton(Button button, bool dark)
    {
        if (!dark)
        {
            button.FlatStyle = FlatStyle.Standard;
            button.FlatAppearance.BorderColor = Color.Empty;
            button.FlatAppearance.MouseOverBackColor = Color.Empty;
            button.FlatAppearance.MouseDownBackColor = Color.Empty;
            button.ResetBackColor();
            button.ResetForeColor();
            button.UseVisualStyleBackColor = true;
            return;
        }

        Color back;
        Color fore;

        switch (ResolveButtonRole(button))
        {
            case ButtonRole.Primary:
                back = AccentEmerald;
                fore = StrapPalette.OnAccent;
                break;

            case ButtonRole.Danger:
                back = AccentCoral;
                fore = Color.White;
                break;

            default:
                back = AccentSlate;
                fore = DarkPrimaryText;
                break;
        }

        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Blend(back, Color.Black, 0.25);
        button.FlatAppearance.MouseOverBackColor = Blend(back, Color.White, 0.14);
        button.FlatAppearance.MouseDownBackColor = Blend(back, Color.Black, 0.18);
        button.BackColor = back;
        button.ForeColor = fore;

        HookButtonPaint(button);
        button.Invalidate();
    }

    // ---------- Phase 5: owner-painted YTZStrap buttons ----------

    private sealed class ButtonVisualState
    {
        public bool Hover;
        public bool Pressed;
    }

    private static readonly ConditionalWeakTable<Button, ButtonVisualState> ButtonPainted = new();

    /// <summary>
    /// Phase 5: in Dark Mode every classic Button is painted like a StrapButton: a rounded pill
    /// in its role color (emerald primary, slate secondary, crimson destructive) with hover and
    /// pressed shades and a dimmed disabled state. The control stays a normal Button, so Click,
    /// Enabled, AcceptButton and every event handler are unchanged. Light Mode paints nothing.
    /// </summary>
    private static void HookButtonPaint(Button button)
    {
        if (ButtonPainted.TryGetValue(button, out _)) return;

        var state = new ButtonVisualState();
        ButtonPainted.Add(button, state);

        button.MouseEnter += (_, _) =>
        {
            state.Hover = true;
            button.Invalidate();
        };
        button.MouseLeave += (_, _) =>
        {
            state.Hover = false;
            state.Pressed = false;
            button.Invalidate();
        };
        button.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            state.Pressed = true;
            button.Invalidate();
        };
        button.MouseUp += (_, _) =>
        {
            state.Pressed = false;
            button.Invalidate();
        };
        button.EnabledChanged += (_, _) => button.Invalidate();
        button.TextChanged += (_, _) => button.Invalidate();
        button.Paint += (_, e) => PaintButton(button, state, e.Graphics);
    }

    private static Color EffectiveBackColor(Control? control)
    {
        for (Control? c = control; c != null; c = c.Parent)
        {
            if (c.BackColor.A == 255) return c.BackColor;
        }

        return DarkCanvas;
    }

    private static void PaintButton(Button button, ButtonVisualState state, Graphics g)
    {
        if (!IsDark || button.Width < 4 || button.Height < 4) return;

        Color outside = EffectiveBackColor(button.Parent);
        ButtonRole role = ResolveButtonRole(button);

        Color fill = role switch
        {
            ButtonRole.Primary => AccentEmerald,
            ButtonRole.Danger => AccentCoral,
            _ => AccentSlate
        };
        Color text = role switch
        {
            ButtonRole.Utility => DarkPrimaryText,
            ButtonRole.Primary => StrapPalette.OnAccent,
            _ => Color.White
        };

        if (!button.Enabled)
        {
            fill = Blend(fill, outside, 0.55);
            text = Blend(text, outside, 0.50);
        }
        else if (state.Pressed)
        {
            fill = Blend(fill, Color.Black, 0.18);
        }
        else if (state.Hover)
        {
            fill = Blend(fill, Color.White, 0.12);
        }

        Color border = role == ButtonRole.Utility ? Blend(fill, Color.White, 0.10) : Blend(fill, Color.Black, 0.18);

        g.Clear(outside);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var rect = new Rectangle(0, 0, button.Width - 1, button.Height - 1);
        using (GraphicsPath path = RoundedRectangle(rect, Math.Min(7, button.Height / 3)))
        {
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(brush, path);
            }

            using var pen = new Pen(border, 1);
            g.DrawPath(pen, path);
        }

        g.SmoothingMode = SmoothingMode.None;

        TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis |
                                (button.UseMnemonic ? TextFormatFlags.HidePrefix : TextFormatFlags.NoPrefix);

        TextRenderer.DrawText(g, button.Text, button.Font, Rectangle.Inflate(rect, -4, -1), text, flags);
    }

    // === PART 1 OF 2: END ===
    // === PART 2 OF 2: START ===
    private static Color Blend(Color color, Color with, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);

        int Mix(int a, int b) => (int)Math.Round(a + ((b - a) * amount));

        return Color.FromArgb(color.A, Mix(color.R, with.R), Mix(color.G, with.G), Mix(color.B, with.B));
    }

    // =====================================================================
    // TabControl
    // =====================================================================

    /// <summary>
    /// v2.7: Dark Mode tabs are owner-drawn: the selected tab sits on the canvas with bright
    /// text and a 3px #5865F2 bar along its bottom, the others on the card color with muted
    /// text. A small window hook paints over the white 3D border and the empty strip next to the
    /// tabs after Windows draws them. Light Mode goes back to the normal visual-style tabs.
    /// </summary>
    private static void StyleTabControl(TabControl tabControl, bool dark)
    {
        if (!TabPainters.TryGetValue(tabControl, out _))
        {
            var painter = new TabBorderPainter(tabControl);
            TabPainters.Add(tabControl, painter);
            tabControl.DrawItem += TabControl_DrawItem;
        }

        if (dark)
        {
            tabControl.DrawMode = TabDrawMode.OwnerDrawFixed;
            tabControl.BackColor = DarkCanvas;
            tabControl.ForeColor = DarkPrimaryText;
        }
        else
        {
            tabControl.DrawMode = TabDrawMode.Normal;
            tabControl.ResetBackColor();
            tabControl.ResetForeColor();
        }

        tabControl.Invalidate();
    }

    private static void TabControl_DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (sender is not TabControl tabControl || e.Index < 0 || e.Index >= tabControl.TabPages.Count)
        {
            return;
        }

        if (!IsDark)
        {
            // Normal draw mode is restored in Light Mode; nothing to paint here.
            return;
        }

        TabPage page = tabControl.TabPages[e.Index];
        Rectangle bounds = tabControl.GetTabRect(e.Index);
        bool selected = tabControl.SelectedIndex == e.Index;

        Graphics g = e.Graphics;

        // Cover the 3D edge Windows draws around each tab.
        Rectangle fill = Rectangle.Inflate(bounds, 2, 2);
        using (var back = new SolidBrush(selected ? DarkCanvas : DarkCard))
        {
            g.FillRectangle(back, fill);
        }

        if (selected)
        {
            using var bar = new SolidBrush(AccentIndigo);
            g.FillRectangle(bar, bounds.Left, bounds.Bottom - 3, bounds.Width, 3);
        }

        TextRenderer.DrawText(
            g,
            page.Text,
            tabControl.Font,
            bounds,
            selected ? DarkPrimaryText : DarkMutedText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    /// <summary>
    /// v2.7: Subclasses a TabControl's window and, after each WM_PAINT in Dark Mode, paints the
    /// strip to the right of the tabs and the frame around the pages in the canvas color, with
    /// one hairline under the tab row. Releases itself when the control's handle goes away and
    /// re-attaches when a new handle is created.
    /// </summary>
    private sealed class TabBorderPainter : NativeWindow
    {
        private readonly TabControl _tabControl;

        public TabBorderPainter(TabControl tabControl)
        {
            _tabControl = tabControl;

            if (tabControl.IsHandleCreated)
            {
                AssignHandle(tabControl.Handle);
            }

            tabControl.HandleCreated += (_, _) =>
            {
                if (Handle == IntPtr.Zero)
                {
                    AssignHandle(_tabControl.Handle);
                }
            };

            tabControl.HandleDestroyed += (_, _) => ReleaseHandle();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);

            if (m.Msg == WM_PAINT && IsDark && _tabControl.DrawMode == TabDrawMode.OwnerDrawFixed)
            {
                try
                {
                    PaintChrome();
                }
                catch (Exception ex) when (ex is ExternalException || ex is ArgumentException ||
                                           ex is InvalidOperationException || ex is ObjectDisposedException)
                {
                    // Painting is cosmetic; never let it break the window.
                }
            }
        }

        private void PaintChrome()
        {
            if (_tabControl.TabCount == 0 || _tabControl.Alignment != TabAlignment.Top)
            {
                return;
            }

            using Graphics g = Graphics.FromHwnd(_tabControl.Handle);

            Rectangle client = _tabControl.ClientRectangle;
            Rectangle display = _tabControl.DisplayRectangle;
            Rectangle lastTab = _tabControl.GetTabRect(_tabControl.TabCount - 1);
            int stripBottom = lastTab.Bottom + 2;

            using var canvas = new SolidBrush(DarkCanvas);

            // Empty strip to the right of the last tab.
            if (lastTab.Right + 2 < client.Right)
            {
                g.FillRectangle(canvas, lastTab.Right + 2, client.Top, client.Right - lastTab.Right - 2, stripBottom);
            }

            // The 3D frame around the page area (between the client edge and the page).
            using (var frame = new Region(new Rectangle(client.Left, stripBottom, client.Width, client.Height - stripBottom)))
            {
                frame.Exclude(display);
                g.FillRegion(canvas, frame);
            }

            // Repaint the selected tab's indicator bar, which the frame fill may touch.
            int selectedIndex = _tabControl.SelectedIndex;
            if (selectedIndex >= 0 && selectedIndex < _tabControl.TabCount)
            {
                Rectangle selected = _tabControl.GetTabRect(selectedIndex);
                using var bar = new SolidBrush(AccentIndigo);
                g.FillRectangle(bar, selected.Left, selected.Bottom - 3, selected.Width, 3);
            }

            // One crisp hairline under the tab row.
            using var line = new Pen(DarkHairline, 1);
            g.DrawLine(line, client.Left, stripBottom - 1, client.Right, stripBottom - 1);
        }
    }

    // =====================================================================
    // GroupBox
    // =====================================================================

    /// <summary>
    /// v2.7: Dark Mode group boxes are painted as cards: the card color, a rounded 1px hairline
    /// border and a crisp header. Light Mode keeps the standard group box.
    /// </summary>
    private static void StyleGroupBox(GroupBox groupBox, bool dark)
    {
        if (!GroupBoxHooked.TryGetValue(groupBox, out _))
        {
            GroupBoxHooked.Add(groupBox, new Marker());
            groupBox.Paint += GroupBox_Paint;
            groupBox.Resize += (_, _) => groupBox.Invalidate();
        }

        SetColors(groupBox, DarkCard, DarkPrimaryText, dark);
        groupBox.Invalidate();
    }

    private static void GroupBox_Paint(object? sender, PaintEventArgs e)
    {
        if (!IsDark || sender is not GroupBox groupBox)
        {
            return;
        }

        Graphics g = e.Graphics;
        Color outside = EffectiveBackColor(groupBox.Parent);

        // Phase 5 (YTZStrap): painted exactly like a StrapCard: one rounded Surface card with a
        // StrapPalette border, and the title inside the card's top edge next to a small accent
        // bar (every group box's first child sits 20 px or more below the top, so the header
        // never overlaps a control).
        g.Clear(outside);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var card = new Rectangle(0, 0, groupBox.Width - 1, groupBox.Height - 1);

        if (card.Width > 2 && card.Height > 2)
        {
            using GraphicsPath path = RoundedRectangle(card, 8);
            using (var fill = new SolidBrush(DarkCard))
            {
                g.FillPath(fill, path);
            }

            using var border = new Pen(StrapPalette.Border, 1);
            g.DrawPath(border, path);
        }

        if (!string.IsNullOrEmpty(groupBox.Text))
        {
            g.SmoothingMode = SmoothingMode.None;

            using (var bar = new SolidBrush(groupBox.Enabled ? StrapPalette.Accent : DarkMutedText))
            {
                g.FillRectangle(bar, 10, 5, 3, 12);
            }

            using var titleFont = new Font(groupBox.Font, FontStyle.Bold);
            TextRenderer.DrawText(
                g,
                groupBox.Text,
                titleFont,
                new Rectangle(18, 2, Math.Max(0, groupBox.Width - 28), 18),
                groupBox.Enabled ? DarkPrimaryText : DarkMutedText,
                // HidePrefix: "&&" in a Designer caption shows as "&", like the standard GroupBox.
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.HidePrefix | TextFormatFlags.EndEllipsis);
        }
    }

    private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
    {
        int diameter = Math.Max(1, Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height)));
        var path = new GraphicsPath();

        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();

        return path;
    }

    // =====================================================================
    // DataGridView
    // =====================================================================

    private static void HookGrid(DataGridView grid)
    {
        if (GridHooked.TryGetValue(grid, out _))
        {
            return;
        }

        GridHooked.Add(grid, new Marker());
        grid.CellFormatting += Grid_CellFormatting;
        grid.CellPainting += Grid_CellPainting;
        grid.SelectionChanged += (_, _) => grid.Invalidate();
    }

    /// <summary>
    /// Phase 5: in Dark Mode, cells of a real Status column are drawn as status badges
    /// (IN-GAME emerald, LAUNCHING amber, DISCONNECTED crimson, OFFLINE muted...) and the first
    /// visible cell of a selected row gets a crisp 3px emerald edge. Values are not changed.
    /// </summary>
    private static void Grid_CellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (!IsDark || sender is not DataGridView grid || e.RowIndex < 0 || e.ColumnIndex < 0 || e.Graphics == null)
        {
            return;
        }

        bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
        DataGridViewColumn? firstVisible = grid.Columns.GetFirstColumn(DataGridViewElementStates.Visible);
        bool edgeCell = selected && firstVisible != null && firstVisible.Index == e.ColumnIndex;
        bool badgeCell = HasStatusColumn(grid) && IsStatusName(grid.Columns[e.ColumnIndex]);

        if (!edgeCell && !badgeCell) return;

        e.PaintBackground(e.CellBounds, selected);

        if (badgeCell)
        {
            string raw = (e.FormattedValue as string ?? e.Value?.ToString() ?? string.Empty).Trim().TrimStart('●').Trim();
            if (raw.Length > 0)
            {
                (string label, Color color) = BadgeFor(raw);
                Color back = selected ? GridSelectionDark : (e.RowIndex % 2 == 1 ? GridRowAltDark : GridRowDark);
                Font font = StrapFonts.Pill;
                Size size = TextRenderer.MeasureText(e.Graphics, label, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                int height = Math.Min(e.CellBounds.Height - 6, size.Height + 6);
                int width = Math.Min(e.CellBounds.Width - 10, size.Width + 16);
                var pill = new Rectangle(e.CellBounds.Left + 6, e.CellBounds.Top + (e.CellBounds.Height - height) / 2, width, height);

                if (pill.Width > 8 && pill.Height > 6)
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath path = RoundedRectangle(pill, pill.Height / 2))
                    using (var fill = new SolidBrush(Blend(back, color, 0.20)))
                    using (var pen = new Pen(Blend(back, color, 0.55), 1))
                    {
                        e.Graphics.FillPath(fill, path);
                        e.Graphics.DrawPath(pen, path);
                    }

                    e.Graphics.SmoothingMode = SmoothingMode.None;
                    TextRenderer.DrawText(e.Graphics, label, font, pill, color,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                        TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                }
            }
        }
        else
        {
            e.PaintContent(e.CellBounds);
        }

        if (edgeCell)
        {
            using var bar = new SolidBrush(AccentEmerald);
            e.Graphics.FillRectangle(bar, e.CellBounds.Left, e.CellBounds.Top + 1, 3, e.CellBounds.Height - 2);
        }

        e.Handled = true;
    }

    private static bool HasStatusColumn(DataGridView grid)
    {
        foreach (DataGridViewColumn column in grid.Columns)
        {
            if (IsStatusName(column)) return true;
        }

        return false;
    }

    /// <summary>Phase 5: badge text and color for a status value (the text itself is kept).</summary>
    private static (string Label, Color Color) BadgeFor(string status)
    {
        string upper = status.TrimEnd('.', '…').ToUpperInvariant();

        if (status.Contains("In-Game", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("In Game", StringComparison.OrdinalIgnoreCase))
        {
            return ("IN-GAME", StatusGoodDark);
        }

        if (status.Equals("Idle", StringComparison.OrdinalIgnoreCase) ||
            status.Equals("Closed", StringComparison.OrdinalIgnoreCase) ||
            status.Equals("Offline", StringComparison.OrdinalIgnoreCase))
        {
            return ("OFFLINE", DarkMutedText);
        }

        if (status.Equals("Online", StringComparison.OrdinalIgnoreCase))
        {
            return ("ONLINE", StrapPalette.Blue);
        }

        Color? color = StatusColor(status, true);
        return (upper, color ?? DarkMutedText);
    }

    // =====================================================================
    // Phase 5: ComboBox, NumericUpDown and ListBox chrome
    // =====================================================================

    private static readonly ConditionalWeakTable<Control, PostPaintHook> ChromeHooks = new();
    private static readonly ConditionalWeakTable<ListBox, Marker> ManagedLists = new();

    private const int WM_PRINTCLIENT = 0x0318;

    /// <summary>
    /// Subclasses a window and calls paint after Windows has drawn it (WM_PAINT), so dark chrome
    /// can be laid over the light parts the system draws (flat combo borders and arrow boxes,
    /// spin buttons). Re-attaches when the handle is re-created.
    /// </summary>
    private sealed class PostPaintHook : NativeWindow
    {
        private readonly Control _control;
        private readonly Action<Control, Graphics> _paint;

        public PostPaintHook(Control control, Action<Control, Graphics> paint)
        {
            _control = control;
            _paint = paint;

            if (control.IsHandleCreated) AssignHandle(control.Handle);
            control.HandleCreated += (_, _) =>
            {
                if (Handle == IntPtr.Zero) AssignHandle(_control.Handle);
            };
            control.HandleDestroyed += (_, _) => ReleaseHandle();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);

            if ((m.Msg == WM_PAINT || m.Msg == WM_PRINTCLIENT) && IsDark && !_control.IsDisposed)
            {
                try
                {
                    using Graphics g = Graphics.FromHwnd(Handle);
                    _paint(_control, g);
                }
                catch (Exception ex) when (ex is ExternalException || ex is ArgumentException ||
                                           ex is InvalidOperationException || ex is ObjectDisposedException)
                {
                    // Cosmetic only.
                }
            }
        }
    }

    private static void HookComboChrome(ComboBox combo)
    {
        if (ChromeHooks.TryGetValue(combo, out _)) return;
        ChromeHooks.Add(combo, new PostPaintHook(combo, (c, g) => PaintComboChrome((ComboBox)c, g)));
    }

    /// <summary>A hairline border and a dark arrow box over the flat combo's light chrome.</summary>
    private static void PaintComboChrome(ComboBox combo, Graphics g)
    {
        if (combo.FlatStyle != FlatStyle.Flat) return;

        Rectangle r = combo.ClientRectangle;
        if (r.Width < 10 || r.Height < 6) return;

        int arrowWidth = SystemInformation.VerticalScrollBarWidth;
        var arrowBox = new Rectangle(r.Right - arrowWidth - 1, r.Top + 1, arrowWidth, r.Height - 2);

        using (var fill = new SolidBrush(combo.Enabled ? DarkInput : Blend(DarkInput, DarkCanvas, 0.5)))
        {
            g.FillRectangle(fill, arrowBox);
        }

        using (var inner = new Pen(combo.BackColor, 1))
        {
            g.DrawRectangle(inner, r.Left + 1, r.Top + 1, r.Width - 3, r.Height - 3);
        }

        using (var border = new Pen(combo.Focused ? Blend(DarkHairline, StrapPalette.Accent, 0.6) : DarkHairline, 1))
        {
            g.DrawRectangle(border, r.Left, r.Top, r.Width - 1, r.Height - 1);
        }

        DrawChevron(g, arrowBox, down: true, combo.Enabled ? DarkMutedText : Blend(DarkMutedText, DarkCanvas, 0.5));
    }

    private static void HookNumericChrome(NumericUpDown numeric)
    {
        if (ChromeHooks.TryGetValue(numeric, out _)) return;

        // The outer border (drawn by UpDownBase.OnPaint) in the hairline color.
        numeric.Paint += (_, e) =>
        {
            if (!IsDark || numeric.BorderStyle != BorderStyle.FixedSingle) return;
            using var pen = new Pen(DarkHairline, 1);
            e.Graphics.DrawRectangle(pen, 0, 0, numeric.Width - 1, numeric.Height - 1);
        };

        // The spin buttons are a child window drawn with light visual styles.
        Control? buttons = numeric.Controls.Cast<Control>()
            .FirstOrDefault(c => c.GetType().Name.Contains("UpDownButtons", StringComparison.Ordinal));

        ChromeHooks.Add(numeric, buttons != null
            ? new PostPaintHook(buttons, (c, g) => PaintSpinButtons(c, g))
            : new PostPaintHook(numeric, (_, _) => { }));
    }

    private static void PaintSpinButtons(Control buttons, Graphics g)
    {
        Rectangle r = buttons.ClientRectangle;
        if (r.Width < 4 || r.Height < 6) return;

        bool enabled = buttons.Parent?.Enabled ?? true;
        Color back = enabled ? DarkInput : Blend(DarkInput, DarkCanvas, 0.5);
        Color glyph = enabled ? DarkMutedText : Blend(DarkMutedText, DarkCanvas, 0.5);

        using (var fill = new SolidBrush(back))
        {
            g.FillRectangle(fill, r);
        }

        using (var line = new Pen(DarkHairline, 1))
        {
            g.DrawLine(line, r.Left, r.Top, r.Left, r.Bottom);
            g.DrawLine(line, r.Left, r.Top + r.Height / 2, r.Right, r.Top + r.Height / 2);
        }

        int half = r.Height / 2;
        DrawChevron(g, new Rectangle(r.Left, r.Top, r.Width, half), down: false, glyph);
        DrawChevron(g, new Rectangle(r.Left, r.Top + half, r.Width, r.Height - half), down: true, glyph);
    }

    private static void DrawChevron(Graphics g, Rectangle box, bool down, Color color)
    {
        int size = Math.Max(2, Math.Min(box.Width, box.Height) / 4);
        int cx = box.Left + box.Width / 2;
        int cy = box.Top + box.Height / 2;

        Point[] points = down
            ? new[] { new Point(cx - size, cy - size / 2), new Point(cx, cy + size / 2), new Point(cx + size, cy - size / 2) }
            : new[] { new Point(cx - size, cy + size / 2), new Point(cx, cy - size / 2), new Point(cx + size, cy + size / 2) };

        SmoothingMode old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, points);
        g.SmoothingMode = old;
    }

    /// <summary>
    /// Phase 5: plain (Normal draw mode) lists become owner-drawn in Dark Mode: 24 px rows with
    /// alternating shading and an emerald selection with a 3px edge. Lists that already draw
    /// themselves (the Accounts list) are left to their own DrawItem handler. Light Mode puts the
    /// normal drawing back.
    /// </summary>
    private static void StyleListBox(ListBox listBox, bool dark)
    {
        bool managed = ManagedLists.TryGetValue(listBox, out _);

        if (!managed)
        {
            if (listBox.DrawMode != DrawMode.Normal) return; // Draws itself.

            ManagedLists.Add(listBox, new Marker());
            listBox.DrawItem += ListBox_DrawItem;
        }

        DrawMode wanted = dark ? DrawMode.OwnerDrawFixed : DrawMode.Normal;
        if (listBox.DrawMode != wanted)
        {
            listBox.DrawMode = wanted;
        }

        if (dark)
        {
            listBox.ItemHeight = Math.Max(24, listBox.Font.Height + 8);
        }

        listBox.Invalidate();
    }

    private static void ListBox_DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ListBox listBox || e.Index < 0 || e.Index >= listBox.Items.Count) return;

        bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        Color back = selected ? GridSelectionDark : (e.Index % 2 == 1 ? GridRowAltDark : listBox.BackColor);

        using (var fill = new SolidBrush(back))
        {
            e.Graphics.FillRectangle(fill, e.Bounds);
        }

        if (selected)
        {
            using var bar = new SolidBrush(AccentEmerald);
            e.Graphics.FillRectangle(bar, e.Bounds.Left, e.Bounds.Top + 2, 3, e.Bounds.Height - 4);
        }

        TextRenderer.DrawText(e.Graphics, listBox.GetItemText(listBox.Items[e.Index]), e.Font ?? listBox.Font,
            new Rectangle(e.Bounds.Left + 10, e.Bounds.Top, Math.Max(0, e.Bounds.Width - 14), e.Bounds.Height),
            listBox.Enabled ? DarkPrimaryText : DarkMutedText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    /// <summary>
    /// Applies the grid colors now, and once more right after the current UI message, so the
    /// grid keeps these colors even when the caller restyles it straight after ApplyTheme.
    /// </summary>
    private static void ApplyGridStyle(DataGridView grid, bool dark)
    {
        ApplyGridStyleNow(grid, dark);

        if (!grid.IsHandleCreated || grid.IsDisposed || GridRestylePending.TryGetValue(grid, out _))
        {
            return;
        }

        GridRestylePending.Add(grid, new Marker());

        try
        {
            grid.BeginInvoke(new Action(() =>
            {
                GridRestylePending.Remove(grid);

                if (!grid.IsDisposed)
                {
                    ApplyGridStyleNow(grid, IsDark);
                }
            }));
        }
        catch (InvalidOperationException)
        {
            GridRestylePending.Remove(grid);
        }
    }

    private static void ApplyGridStyleNow(DataGridView grid, bool dark)
    {
        grid.RowTemplate.Height = 28;

        foreach (DataGridViewRow row in grid.Rows)
        {
            if (!row.IsNewRow && row.Height != 28)
            {
                row.Height = 28;
            }
        }

        if (dark)
        {
            grid.EnableHeadersVisualStyles = false;
            grid.BorderStyle = BorderStyle.None;
            grid.BackgroundColor = DarkCard;
            grid.GridColor = DarkHairline;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;

            grid.DefaultCellStyle.BackColor = GridRowDark;
            grid.DefaultCellStyle.ForeColor = DarkPrimaryText;
            grid.DefaultCellStyle.SelectionBackColor = GridSelectionDark;
            grid.DefaultCellStyle.SelectionForeColor = DarkPrimaryText;

            grid.AlternatingRowsDefaultCellStyle.BackColor = GridRowAltDark;
            grid.AlternatingRowsDefaultCellStyle.ForeColor = DarkPrimaryText;
            grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = GridSelectionDark;
            grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = DarkPrimaryText;

            grid.ColumnHeadersDefaultCellStyle.BackColor = GridHeaderDark;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = DarkMutedText;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = GridHeaderDark;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = DarkMutedText;

            grid.RowHeadersDefaultCellStyle.BackColor = GridHeaderDark;
            grid.RowHeadersDefaultCellStyle.ForeColor = DarkMutedText;
            grid.RowHeadersDefaultCellStyle.SelectionBackColor = GridSelectionDark;
            grid.RowHeadersDefaultCellStyle.SelectionForeColor = DarkPrimaryText;
        }
        else
        {
            grid.EnableHeadersVisualStyles = true;
            grid.BorderStyle = BorderStyle.FixedSingle;
            grid.BackgroundColor = SystemColors.Window;
            grid.GridColor = SystemColors.ControlDark;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.Single;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Raised;
            grid.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.Raised;

            grid.DefaultCellStyle.BackColor = GridRowLight;
            grid.DefaultCellStyle.ForeColor = SystemColors.ControlText;
            grid.DefaultCellStyle.SelectionBackColor = SystemColors.Highlight;
            grid.DefaultCellStyle.SelectionForeColor = SystemColors.HighlightText;

            grid.AlternatingRowsDefaultCellStyle.BackColor = GridRowAltLight;
            grid.AlternatingRowsDefaultCellStyle.ForeColor = SystemColors.ControlText;
            grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = SystemColors.Highlight;
            grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = SystemColors.HighlightText;

            grid.ColumnHeadersDefaultCellStyle.BackColor = SystemColors.Control;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = SystemColors.ControlText;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = SystemColors.Highlight;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = SystemColors.HighlightText;

            grid.RowHeadersDefaultCellStyle.BackColor = SystemColors.Control;
            grid.RowHeadersDefaultCellStyle.ForeColor = SystemColors.ControlText;
            grid.RowHeadersDefaultCellStyle.SelectionBackColor = SystemColors.Highlight;
            grid.RowHeadersDefaultCellStyle.SelectionForeColor = SystemColors.HighlightText;
        }

        grid.Invalidate();
    }

    /// <summary>
    /// Runs as each cell is painted, so these colors win over any style set elsewhere:
    /// alternating row backgrounds, the subtle selection, and status keyword colors. Status
    /// colors apply to columns whose name or header contains "Status" (to every text cell when
    /// the grid has no such column).
    /// </summary>
    private static void Grid_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (sender is not DataGridView grid || e.RowIndex < 0 || e.ColumnIndex < 0 || e.CellStyle == null)
        {
            return;
        }

        bool dark = IsDark;
        bool alternate = e.RowIndex % 2 == 1;

        if (dark)
        {
            e.CellStyle.BackColor = alternate ? GridRowAltDark : GridRowDark;
            e.CellStyle.SelectionBackColor = GridSelectionDark;
            e.CellStyle.ForeColor = DarkPrimaryText;
            e.CellStyle.SelectionForeColor = DarkPrimaryText;
        }
        else
        {
            e.CellStyle.BackColor = alternate ? GridRowAltLight : GridRowLight;
        }

        if (!IsStatusColumn(grid, e.ColumnIndex))
        {
            return;
        }

        string text = e.Value as string ?? e.Value?.ToString() ?? string.Empty;
        Color? status = StatusColor(text, dark);

        if (status.HasValue)
        {
            e.CellStyle.ForeColor = status.Value;
            e.CellStyle.SelectionForeColor = status.Value;
        }
    }

    private static bool IsStatusColumn(DataGridView grid, int columnIndex)
    {
        bool anyStatusColumn = false;

        foreach (DataGridViewColumn column in grid.Columns)
        {
            if (IsStatusName(column))
            {
                anyStatusColumn = true;
                break;
            }
        }

        return !anyStatusColumn || IsStatusName(grid.Columns[columnIndex]);
    }

    private static bool IsStatusName(DataGridViewColumn column)
    {
        return (column.Name ?? string.Empty).Contains("Status", StringComparison.OrdinalIgnoreCase) ||
               (column.HeaderText ?? string.Empty).Contains("Status", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// v2.7: Emerald for Running; amber for Launching, Coffee Break and Scheduled; coral for
    /// Disconnected and Quarantined. Null when the text has none of these words.
    /// </summary>
    private static Color? StatusColor(string text, bool dark)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (text.Contains("Disconnected", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Quarantined", StringComparison.OrdinalIgnoreCase))
        {
            return dark ? StatusBadDark : StatusBadLight;
        }

        if (text.Contains("Launching", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Coffee Break", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Scheduled", StringComparison.OrdinalIgnoreCase))
        {
            return dark ? StatusWarnDark : StatusWarnLight;
        }

        if (text.Contains("Running", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("In-Game", StringComparison.OrdinalIgnoreCase))
        {
            return dark ? StatusGoodDark : StatusGoodLight;
        }

        return null;
    }
}
// === PART 2 OF 2: END ===