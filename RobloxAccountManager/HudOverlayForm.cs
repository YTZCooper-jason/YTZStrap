// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace RobloxAccountManager;

/// <summary>v1.4: one HUD refresh (the Form1 side fills it from the live session tracker).</summary>
public sealed record HudSnapshot(bool InGame, string Account, string Region, TimeSpan Uptime, string Ping, Color PingColor, string Game,
    string Boost = "", bool BoostOn = false, string ServerAge = "");

/// <summary>
/// v1.4: Live In-Game Session HUD Overlay. A small Obsidian &amp; Gold panel pinned to a corner of
/// the screen Roblox is on, always on top and click-through (WS_EX_TRANSPARENT | WS_EX_LAYERED),
/// never in the taskbar or Alt+Tab (WS_EX_TOOLWINDOW) and never takes focus (WS_EX_NOACTIVATE),
/// so it cannot get in the way of the game. Shows Ping, Datacenter Region, Session Uptime and the
/// active account; F9 shows / hides it (Form1 owns the hotkey). It only reads what the session
/// tracker already knows (it never touches the Roblox process). Roblox in exclusive fullscreen
/// draws over every window; the default borderless window mode shows the HUD.
/// </summary>
public sealed class HudOverlayForm : Form
{
    public static readonly string[] Corners = { "Top Left", "Top Right", "Bottom Left", "Bottom Right" };

    /// <summary>v2.0: HUD scale choices. Compact shows Ping, Region and Boost only.</summary>
    public static readonly string[] Scales = { "Standard", "Compact" };

    /// <summary>v2.0: HUD opacity choices (percent).</summary>
    public static readonly int[] OpacityChoices = { 100, 90, 80, 70, 60, 50 };

    private const int WS_EX_TRANSPARENT = 0x20;
    private const int WS_EX_LAYERED = 0x80000;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOPMOST = 0x8;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly Func<HudSnapshot> _source;
    private HudSnapshot _data = new(false, "--", "--", TimeSpan.Zero, "--", StrapPalette.Muted, string.Empty);

    public HudOverlayForm(Func<HudSnapshot> source)
    {
        _source = source;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = StrapPalette.Base;
        Opacity = 0.9;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        Text = AppBrand.Name + " HUD";
        _timer.Tick += (_, _) => RefreshNow();
    }

    /// <summary>"Top Left", "Top Right", "Bottom Left" or "Bottom Right".</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Corner { get; set; } = "Top Right";

    /// <summary>v2.0: "Standard" or "Compact".</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string HudScale
    {
        get => _scale;
        set
        {
            _scale = value == "Compact" ? "Compact" : "Standard";
            _painted = null;
        }
    }

    private string _scale = "Standard";
    private bool IsCompact => _scale == "Compact";

    /// <summary>v2.0: 50-100 (percent).</summary>
    public void SetOpacityPercent(int percent) => Opacity = Math.Clamp(percent, 50, 100) / 100.0;

    /// <summary>The Roblox window to pin to (its screen); IntPtr.Zero = the primary screen.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<IntPtr>? TargetWindow { get; set; }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);

        // v1.8: the topmost z-order is set once, here (WS_EX_TOPMOST from CreateParams keeps it).
        // Re-asserting HWND_TOPMOST on every refresh made DWM recompose over a borderless Roblox
        // window each second (black flicker / a stalled cursor on Alt+Tab).
        if (IsHandleCreated) SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

        RefreshNow();
        _timer.Start();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) _timer.Start();
        else _timer.Stop();
    }

    public void RefreshNow()
    {
        if (IsDisposed) return;

        try
        {
            _data = _source();
        }
        catch
        {
            // Keep the last values.
        }

        Place();

        // v1.8: repaint only when something shown changed (the uptime changes once a second in a game).
        if (!Equals(_data, _painted))
        {
            _painted = _data;
            Invalidate();
        }
    }

    private HudSnapshot? _painted;

    private float Scale96 => DeviceDpi / 96f;

    private void Place()
    {
        float s = Scale96;
        // v2.0: Standard = Ping, Region, Server age, Boost, Session, Account; Compact = Ping, Region, Boost.
        int rows = !_data.InGame ? 0 : IsCompact ? 3 : 6;
        int width = IsCompact ? 200 : 262;
        var size = new Size((int)(width * s), (int)(_data.InGame ? (40 + rows * 19) * s : 58 * s));

        Screen screen = Screen.PrimaryScreen ?? Screen.AllScreens[0];
        try
        {
            IntPtr hwnd = TargetWindow?.Invoke() ?? IntPtr.Zero;
            if (hwnd != IntPtr.Zero) screen = Screen.FromHandle(hwnd);
        }
        catch
        {
            // Primary screen.
        }

        Rectangle area = screen.WorkingArea;
        int margin = (int)(14 * s);
        int x = Corner.EndsWith("Left", StringComparison.Ordinal) ? area.Left + margin : area.Right - size.Width - margin;
        int y = Corner.StartsWith("Top", StringComparison.Ordinal) ? area.Top + margin + (int)(38 * s) : area.Bottom - size.Height - margin;

        if (Bounds != new Rectangle(new Point(x, y), size))
        {
            Bounds = new Rectangle(new Point(x, y), size);
            using GraphicsPath path = StrapUi.RoundedRect(new RectangleF(0, 0, size.Width, size.Height), 10 * s);
            Region?.Dispose();
            Region = new Region(path);
            _painted = null; // new size: paint again
        }

        // v1.8: no periodic z-order changes (see OnShown).
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        StrapUi.HighQuality(g);
        float s = Scale96;
        int w = ClientSize.Width, h = ClientSize.Height;
        Color accent = StrapPalette.Accent;

        using (var back = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(18, 18, 22), StrapPalette.Base, 90f))
        {
            g.FillRectangle(back, 0, 0, w, h);
        }

        using (GraphicsPath border = StrapUi.RoundedRect(new RectangleF(0.5f, 0.5f, w - 1.5f, h - 1.5f), 10 * s))
        using (var pen = new Pen(Color.FromArgb(150, accent), Math.Max(1f, s)))
        {
            g.DrawPath(pen, border);
        }

        YtzEmblem.Draw(g, new RectangleF(10 * s, 9 * s, 18 * s, 18 * s), accent);
        StrapUi.DrawText(g, AppBrand.Name + " HUD", StrapFonts.Pill, new Rectangle((int)(34 * s), (int)(9 * s), (int)(110 * s), (int)(18 * s)), accent);
        StrapUi.DrawText(g, "F9", StrapFonts.Pill, new Rectangle(w - (int)(34 * s), (int)(9 * s), (int)(26 * s), (int)(18 * s)), StrapPalette.Muted);

        if (!_data.InGame)
        {
            StrapUi.DrawText(g, "No live session", StrapFonts.Small, new Rectangle((int)(12 * s), (int)(32 * s), w - (int)(24 * s), (int)(18 * s)), StrapPalette.Muted);
            return;
        }

        int top = (int)(32 * s), row = (int)(19 * s), labelW = (int)(64 * s);
        string boost = _data.Boost.Length == 0 ? "--" : _data.Boost;
        Color boostColor = _data.BoostOn ? StrapPalette.Emerald : StrapPalette.Muted;

        Row(g, "Ping", _data.Ping, _data.PingColor, top, labelW, w, s);
        Row(g, "Region", _data.Region, StrapPalette.Text, top + row, labelW, w, s);
        if (IsCompact)
        {
            Row(g, "Boost", boost, boostColor, top + row * 2, labelW, w, s);
            return;
        }

        Row(g, "Server", _data.ServerAge.Length == 0 ? "--" : _data.ServerAge, StrapPalette.Text, top + row * 2, labelW, w, s);
        Row(g, "Boost", boost, boostColor, top + row * 3, labelW, w, s);
        Row(g, "Session", Format(_data.Uptime), StrapPalette.Text, top + row * 4, labelW, w, s);
        Row(g, "Account", _data.Account, StrapPalette.Blend(accent, Color.White, 0.25f), top + row * 5, labelW, w, s);
    }

    private static void Row(Graphics g, string label, string value, Color color, int y, int labelW, int w, float s)
    {
        int x = (int)(12 * s);
        StrapUi.DrawText(g, label, StrapFonts.Small, new Rectangle(x, y, labelW, (int)(18 * s)), StrapPalette.Muted);
        StrapUi.DrawText(g, value, StrapFonts.BodySemibold, new Rectangle(x + labelW, y, w - labelW - x * 2, (int)(18 * s)), color);
    }

    private static string Format(TimeSpan span) =>
        span.TotalHours >= 1 ? ((int)span.TotalHours) + ":" + span.Minutes.ToString("00") + ":" + span.Seconds.ToString("00")
                             : span.Minutes.ToString("00") + ":" + span.Seconds.ToString("00");

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
