// === PART 1 OF 1: START ===
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace RobloxAccountManager;

/// <summary>
/// Phase 2 (Strap Launcher): the borderless bootstrapper splash. v1.4: an Obsidian Black &amp; Gold
/// design with a banner (the user's own picture from StrapData\LoadingScreen\splash_banner.png,
/// or the built-in Obsidian Gold pattern), a gold shimmer that sweeps along the banner edge and
/// the top line, a pulsing active step, and the four launch steps ("Checking Roblox client →
/// Syncing Gold UI &amp; Fonts → Applying Skybox &amp; Flags → Connecting to Server..."), all in
/// the active color design. Laid out at 96 DPI and scaled by WinForms (AutoScaleMode.Dpi).
/// Every public method may be called after the form closed (it then does nothing).
/// </summary>
public sealed class BootstrapSplashForm : Form
{
    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    /// <summary>
    /// v1.8: takes the standalone splash out of the topmost band without activating it or
    /// changing anything else, so it never sits above Roblox while its window and swapchain are
    /// created. (Setting Form.TopMost = false would call SetWindowPos without SWP_NOACTIVATE.)
    /// </summary>
    public void ReleaseTopMost()
    {
        if (IsDisposed || !IsHandleCreated) return;
        const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;
        SetWindowPos(Handle, new IntPtr(-2) /* HWND_NOTOPMOST */, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 0x2;
    private const int CS_DROPSHADOW = 0x20000;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    /// <summary>v1.4: the design size at 96 DPI (BootstrapLauncher centers it with this).</summary>
    public static readonly Size DesignSize = new(500, 300);
    private const int BannerHeight = 92;

    private readonly CancellationTokenSource _cts = new();
    private readonly BootstrapStepList _steps;
    private readonly StrapProgressBar _progress;
    private readonly Label _status;
    private readonly StrapButton _cancel;
    private readonly System.Windows.Forms.Timer _animation = new() { Interval = 33 };
    private readonly string _subtitle;
    private Bitmap? _banner;
    private bool _customBanner;
    private float _phase;
    private bool _finished;
    private bool _cancelLocked;

    public BootstrapSplashForm(string subtitle = "Bootstrapper  ·  Single-Account Main", bool standalone = false)
    {
        SuspendLayout();

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = standalone ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
        ShowInTaskbar = standalone;
        TopMost = standalone;
        ClientSize = DesignSize;
        BackColor = StrapPalette.Base;
        ForeColor = StrapPalette.Text;
        Text = AppBrand.WindowTitle;
        DoubleBuffered = true;
        KeyPreview = true;

        try
        {
            Icon = YtzEmblem.CreateIcon(32, StrapPalette.Accent);
        }
        catch
        {
            // No icon.
        }

        if (!subtitle.Contains(AppBrand.Credit, StringComparison.Ordinal)) subtitle += "  ·  " + AppBrand.Credit;
        _subtitle = subtitle;

        _steps = new BootstrapStepList
        {
            Location = new Point(24, BannerHeight + 14),
            Size = new Size(452, 96)
        };
        _steps.SetSteps(BootstrapLauncher.StepNames);

        _status = new Label
        {
            Text = "Starting…",
            Font = StrapFonts.Body,
            ForeColor = StrapPalette.Text,
            BackColor = StrapPalette.Base,
            Location = new Point(24, BannerHeight + 116),
            Size = new Size(452, 20),
            AutoEllipsis = true,
            UseMnemonic = false // v1.4: "Skybox & Flags", not "Skybox  Flags".
        };

        _progress = new StrapProgressBar { Location = new Point(24, BannerHeight + 142), Size = new Size(452, 6) };

        _cancel = new StrapButton
        {
            Text = "Cancel",
            Kind = StrapButton.ButtonKind.Secondary,
            Location = new Point(376, BannerHeight + 162),
            Size = new Size(100, 32)
        };
        _cancel.Click += (_, _) => OnCancelClicked();

        Controls.AddRange(new Control[] { _steps, _status, _progress, _cancel });

        foreach (Control c in new Control[] { this, _steps, _status })
        {
            c.MouseDown += DragWindow;
        }

        _animation.Tick += (_, _) => Animate();
        ResumeLayout(false);
    }

    /// <summary>v1.4: StrapData\LoadingScreen\splash_banner.png (any size; drawn to fill the banner).</summary>
    public static string BannerPath =>
        Path.Combine(BootstrapLauncher.DataFolder, LoadingScreenManager.FolderName, LoadingScreenManager.SplashBannerFileName);

    /// <summary>Cancelled by the Cancel button, Escape or closing the window.</summary>
    public CancellationToken CancellationToken => _cts.Token;

    public bool IsCancelRequested => _cts.IsCancellationRequested;

    /// <summary>Marks steps before index done, index active, and shows status.</summary>
    public void SetStep(int index, string status)
    {
        if (IsDisposed) return;

        _steps.SetActive(index);
        _status.ForeColor = StrapPalette.Text;
        _status.Text = status;

        int count = Math.Max(1, BootstrapLauncher.StepNames.Length);
        _progress.Target = (index + 0.35f) / count;
    }

    public void SetStatus(string status)
    {
        if (!IsDisposed) _status.Text = status;
    }

    /// <summary>The launch is committed: Cancel can no longer stop it.</summary>
    public void LockCancel()
    {
        if (IsDisposed) return;
        _cancelLocked = true;
        _cancel.Enabled = false;
    }

    public void Complete(string status)
    {
        if (IsDisposed) return;

        _finished = true;
        _steps.CompleteAll();
        _progress.Target = 1f;
        _status.ForeColor = StrapPalette.Emerald;
        _status.Text = status;
        _cancel.Text = "Close";
        _cancel.Enabled = true;
    }

    public void ShowError(string message)
    {
        if (IsDisposed) return;

        _finished = true;
        _steps.FailActive();
        _status.ForeColor = StrapPalette.Coral;
        _status.Text = message;
        _cancel.Text = "Close";
        _cancel.Kind = StrapButton.ButtonKind.Danger;
        _cancel.Enabled = true;
        _cancel.Invalidate();
        new ToolTip { AutoPopDelay = 20000 }.SetToolTip(_status, message);
    }

    /// <summary>Waits until the user closes the form (after ShowError).</summary>
    public Task WaitForCloseAsync()
    {
        if (IsDisposed) return Task.CompletedTask;

        var done = new TaskCompletionSource();
        FormClosed += (_, _) => done.TrySetResult();
        return done.Task;
    }

    private void OnCancelClicked()
    {
        if (_finished)
        {
            Close();
            return;
        }

        if (_cancelLocked) return;

        _cts.Cancel();
        _cancel.Enabled = false;
        _status.ForeColor = StrapPalette.Amber;
        _status.Text = "Cancelling…";
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            OnCancelClicked();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_finished && !_cancelLocked)
        {
            _cts.Cancel();
        }

        _animation.Stop();
        base.OnFormClosing(e);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        try
        {
            int round = DWMWCP_ROUND;
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        }
        catch
        {
            // Windows 10: square corners.
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _animation.Start();
    }

    private float Scale96 => DeviceDpi / 96f;

    private int ScaledBannerHeight => (int)Math.Round(BannerHeight * Scale96);

    private void Animate()
    {
        if (IsDisposed) return;

        _phase = (_phase + 0.012f) % 1f;
        _steps.Pulse = (float)(0.5 + 0.5 * Math.Sin(_phase * Math.PI * 6));

        // Only the two animated gold lines are repainted (never the banner or the text).
        int h = ScaledBannerHeight;
        int line = (int)Math.Ceiling(4 * Scale96);
        Invalidate(new Rectangle(0, 0, ClientSize.Width, line));
        Invalidate(new Rectangle(0, h - line, ClientSize.Width, line * 2));
    }

    private Bitmap Banner(int width, int height)
    {
        if (_banner != null && _banner.Width == width && _banner.Height == height) return _banner;
        _banner?.Dispose();

        // Premultiplied ARGB: the format GDI+ blits to a window fastest.
        var bitmap = new Bitmap(Math.Max(1, width), Math.Max(1, height), System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using Graphics g = Graphics.FromImage(bitmap);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        _customBanner = false;

        try
        {
            string path = BannerPath;
            if (File.Exists(path))
            {
                using var stream = new MemoryStream(File.ReadAllBytes(path));
                using Image image = Image.FromStream(stream);
                float scale = Math.Max((float)width / image.Width, (float)height / image.Height);
                g.DrawImage(image, (width - image.Width * scale) / 2f, (height - image.Height * scale) / 2f, image.Width * scale, image.Height * scale);
                _customBanner = true;
            }
        }
        catch
        {
            _customBanner = false;
        }

        if (!_customBanner)
        {
            using Bitmap pattern = LoadingScreenManager.RenderPreset("Obsidian Gold", Math.Max(16, width), Math.Max(16, width), dark: false);
            g.DrawImage(pattern, 0, -(width - height) / 2);
        }

        // Darker on the left so the title always reads; fades into the body at the bottom.
        using (var left = new LinearGradientBrush(new Rectangle(0, 0, width, height),
                   Color.FromArgb(_customBanner ? 215 : 150, StrapPalette.Base), Color.FromArgb(_customBanner ? 40 : 10, StrapPalette.Base), 0f))
        {
            g.FillRectangle(left, 0, 0, width, height);
        }

        using (var bottom = new LinearGradientBrush(new Rectangle(0, 0, width, height),
                   Color.FromArgb(0, StrapPalette.Base), Color.FromArgb(170, StrapPalette.Base), 90f))
        {
            g.FillRectangle(bottom, 0, height / 2, width, height - height / 2);
        }

        // Emblem, title and subtitle, drawn once into the banner.
        float s = Scale96;
        StrapUi.HighQuality(g);
        float logo = 44 * s;
        YtzEmblem.Draw(g, new RectangleF(24 * s, (height - logo) / 2f - 6 * s, logo, logo), StrapPalette.Accent);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; // grayscale: no ClearType fringes on the picture
        using (var title = new SolidBrush(StrapPalette.Text))
        using (var sub = new SolidBrush(StrapPalette.Blend(StrapPalette.Muted, StrapPalette.Text, 0.35f)))
        using (var format = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center })
        {
            g.DrawString(AppBrand.WindowTitle, StrapFonts.PageTitle, title, new RectangleF(80 * s, height / 2f - 26 * s, width - 100 * s, 24 * s), format);
            g.DrawString(_subtitle, StrapFonts.Small, sub, new RectangleF(81 * s, height / 2f, width - 100 * s, 18 * s), format);
        }

        AvoidGdiPlusColorKey(bitmap);
        _banner = bitmap;
        return bitmap;
    }

    /// <summary>
    /// GDI+ uses RGB(13,11,12) as its "not painted" key when it draws through a device context,
    /// so pixels of exactly that color never reach the window and show as black dots. The dark
    /// banner gradient produces that shade, so it is moved one step (invisible) before use.
    /// </summary>
    private static void AvoidGdiPlusColorKey(Bitmap bitmap)
    {
        var area = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        System.Drawing.Imaging.BitmapData data = bitmap.LockBits(area, System.Drawing.Imaging.ImageLockMode.ReadWrite, bitmap.PixelFormat);
        try
        {
            byte[] row = new byte[bitmap.Width * 4];
            for (int y = 0; y < bitmap.Height; y++)
            {
                IntPtr line = data.Scan0 + y * data.Stride;
                Marshal.Copy(line, row, 0, row.Length);
                bool changed = false;

                for (int i = 0; i < row.Length; i += 4)
                {
                    // BGRA in memory: B=12, G=11, R=13.
                    if (row[i] == 12 && row[i + 1] == 11 && row[i + 2] == 13)
                    {
                        row[i] = 13;
                        changed = true;
                    }
                }

                if (changed) Marshal.Copy(row, 0, line, row.Length);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        Graphics g = e.Graphics;
        float s = Scale96;
        int w = ClientSize.Width;
        int h = ScaledBannerHeight;
        Color accent = StrapPalette.Accent;
        Color light = StrapPalette.Blend(accent, Color.White, 0.55f);

        // The banner (picture, emblem, title) is one cached bitmap: animation frames never redraw text.
        // An explicit 1:1 pixel rectangle: DrawImage(image, x, y) sizes by the image's DPI, not pixels.
        if (e.ClipRectangle.Top < h)
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(Banner(w, h), new Rectangle(0, 0, w, h), new Rectangle(0, 0, w, h), GraphicsUnit.Pixel);
            g.CompositingMode = CompositingMode.SourceOver;
            g.PixelOffsetMode = PixelOffsetMode.Default;
        }

        // Gold lines: a static gradient with a bright highlight sweeping across.
        float x = -w * 0.3f + _phase * w * 1.6f;
        DrawShimmer(g, new RectangleF(0, 0, w, 3 * s), x, accent, light);
        DrawShimmer(g, new RectangleF(0, h - 1 * s, w, 2 * s), w - x, StrapPalette.Blend(accent, StrapPalette.Base, 0.35f), light);

        using var pen = new Pen(StrapPalette.Border, 1f);
        g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    private static void DrawShimmer(Graphics g, RectangleF line, float center, Color baseColor, Color light)
    {
        using (var brush = new SolidBrush(baseColor)) g.FillRectangle(brush, line);

        float half = Math.Max(40f, line.Width * 0.18f);
        var glow = new RectangleF(center - half, line.Y, half * 2, line.Height);
        if (glow.Right <= 0 || glow.Left >= line.Right) return;

        using var shine = new LinearGradientBrush(new RectangleF(glow.X - 1, glow.Y, glow.Width + 2, Math.Max(1, glow.Height)),
            Color.Transparent, Color.Transparent, 0f)
        {
            InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.FromArgb(0, light), Color.FromArgb(235, light), Color.FromArgb(0, light) },
                Positions = new[] { 0f, 0.5f, 1f }
            }
        };
        g.FillRectangle(shine, RectangleF.Intersect(glow, line));
    }

    private void DragWindow(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _animation.Dispose();
            _banner?.Dispose();
            _cts.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Phase 2: the splash's step list (pending ring, active accent dot, done check, failed cross).</summary>
public sealed class BootstrapStepList : StrapControlBase
{
    private enum StepState
    {
        Pending,
        Active,
        Done,
        Failed
    }

    private readonly List<(string Text, StepState State)> _steps = new();
    private float _pulse;

    /// <summary>v1.4: 0..1, the active step's glow (the splash animates it).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public float Pulse
    {
        get => _pulse;
        set
        {
            float v = Math.Clamp(value, 0f, 1f);
            if (Math.Abs(v - _pulse) < 0.02f) return;
            _pulse = v;
            if (_steps.Any(s => s.State == StepState.Active)) Invalidate();
        }
    }

    public void SetSteps(IEnumerable<string> names)
    {
        _steps.Clear();
        _steps.AddRange(names.Select(n => (n, StepState.Pending)));
        Invalidate();
    }

    public void SetActive(int index)
    {
        for (int i = 0; i < _steps.Count; i++)
        {
            StepState state = i < index ? StepState.Done : (i == index ? StepState.Active : StepState.Pending);
            _steps[i] = (_steps[i].Text, state);
        }

        Invalidate();
    }

    public void CompleteAll()
    {
        for (int i = 0; i < _steps.Count; i++) _steps[i] = (_steps[i].Text, StepState.Done);
        Invalidate();
    }

    public void FailActive()
    {
        int index = _steps.FindIndex(s => s.State == StepState.Active);
        if (index >= 0) _steps[index] = (_steps[index].Text, StepState.Failed);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ParentBack);
        StrapUi.HighQuality(g);

        if (_steps.Count == 0) return;

        int rowHeight = Height / _steps.Count;
        float d = S(12);

        for (int i = 0; i < _steps.Count; i++)
        {
            (string text, StepState state) = _steps[i];
            int top = i * rowHeight;
            var circle = new RectangleF(S(2), top + (rowHeight - d) / 2f, d, d);

            switch (state)
            {
                case StepState.Pending:
                    using (var pen = new Pen(StrapPalette.Border, S(1.5f))) g.DrawEllipse(pen, circle);
                    break;

                case StepState.Active:
                    using (var halo = new SolidBrush(Color.FromArgb(40 + (int)(70 * _pulse), StrapPalette.Accent)))
                        g.FillEllipse(halo, RectangleF.Inflate(circle, S(2) + S(2) * _pulse, S(2) + S(2) * _pulse));
                    using (var fill = new SolidBrush(StrapPalette.Accent)) g.FillEllipse(fill, circle);
                    break;

                case StepState.Done:
                    using (var fill = new SolidBrush(StrapPalette.Accent)) g.FillEllipse(fill, circle);
                    using (var check = new Pen(StrapPalette.OnAccent, S(1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawLines(check, new[]
                        {
                            new PointF(circle.X + d * 0.27f, circle.Y + d * 0.52f),
                            new PointF(circle.X + d * 0.44f, circle.Y + d * 0.70f),
                            new PointF(circle.X + d * 0.74f, circle.Y + d * 0.33f)
                        });
                    }
                    break;

                case StepState.Failed:
                    using (var fill = new SolidBrush(StrapPalette.Coral)) g.FillEllipse(fill, circle);
                    using (var cross = new Pen(Color.White, S(1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        float p = d * 0.3f;
                        g.DrawLine(cross, circle.X + p, circle.Y + p, circle.Right - p, circle.Bottom - p);
                        g.DrawLine(cross, circle.Right - p, circle.Y + p, circle.X + p, circle.Bottom - p);
                    }
                    break;
            }

            Color color = state switch
            {
                StepState.Active => StrapPalette.Text,
                StepState.Done => StrapPalette.Blend(StrapPalette.Muted, StrapPalette.Text, 0.4f),
                StepState.Failed => StrapPalette.Coral,
                _ => StrapPalette.Muted
            };

            StrapUi.DrawText(g, text, state == StepState.Active ? StrapFonts.BodySemibold : StrapFonts.Body,
                new Rectangle(S(24), top, Width - S(26), rowHeight), color);
        }
    }
}

/// <summary>Phase 2: a thin rounded progress bar that eases toward Target.</summary>
public sealed class StrapProgressBar : StrapControlBase
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private float _value;
    private float _target;

    public StrapProgressBar()
    {
        Size = new Size(300, 6);
        _timer.Tick += (_, _) => Step();
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public float Target
    {
        get => _target;
        set
        {
            _target = Math.Clamp(value, 0f, 1f);
            if (!_timer.Enabled) _timer.Start();
        }
    }

    private void Step()
    {
        float diff = _target - _value;
        if (Math.Abs(diff) < 0.002f)
        {
            _value = _target;
            _timer.Stop();
        }
        else
        {
            _value += diff * 0.12f;
        }

        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ParentBack);
        StrapUi.HighQuality(g);

        var track = new RectangleF(0, 0, Width - 1, Height - 1);
        float radius = track.Height / 2f;

        using (GraphicsPath path = StrapUi.RoundedRect(track, radius))
        using (var brush = new SolidBrush(StrapPalette.Input))
        {
            g.FillPath(brush, path);
        }

        float width = track.Width * _value;
        if (width < 1f) return;

        var fill = new RectangleF(0, 0, Math.Max(width, track.Height), track.Height);
        using GraphicsPath fillPath = StrapUi.RoundedRect(fill, radius);
        using var gradient = new LinearGradientBrush(new RectangleF(0, 0, Math.Max(2, track.Width), track.Height),
            StrapPalette.Accent, StrapPalette.Blend(StrapPalette.Accent, Color.White, 0.3f), 0f); // Phase 9: accent theme.
        g.FillPath(gradient, fillPath);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
// === PART 1 OF 1: END ===
