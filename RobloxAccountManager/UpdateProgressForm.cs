// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;

namespace RobloxAccountManager;

/// <summary>
/// v1.5: the Obsidian Black &amp; Gold update window. It only opens when the user clicks
/// "View &amp; Update" (the banner) or "View &amp; Update" on About &gt; Updates &amp; Install, and it has
/// three screens:
///   1. Review: Current vX → Available vY, the formatted GitHub release notes, and
///      [Download &amp; Update] [Skip This Version] [Later] [Release Page].
///   2. Progress: 1. Connecting to GitHub Releases → 2. Downloading YTZStrap-vY.exe →
///      3. Verifying SHA-256 &amp; File Integrity → 4. Staging Update, with the percentage,
///      MB downloaded / total and the speed.
///   3. Ready: "Download Complete — Would you like to launch YTZStrap vY now?" with
///      [Launch YTZStrap vY Now] and [Close &amp; Launch Later] (the staged file is kept).
/// </summary>
public sealed class UpdateProgressForm : StrapDialogBase
{
    public enum Outcome
    {
        /// <summary>Closed before downloading.</summary>
        Later,

        /// <summary>"Skip This Version".</summary>
        Skipped,

        /// <summary>Downloaded and staged, launch later.</summary>
        Staged,

        /// <summary>The new version is in place and starting: the app must close now.</summary>
        Launched
    }

    private static readonly Color Gold = StrapPalette.DefaultAccent;
    private static readonly Color GoldLight = StrapPalette.HighlightFor(StrapPalette.DefaultAccent);

    private readonly UpdateCheckResult? _release;
    private readonly string _version;

    private readonly Panel _review;
    private readonly Panel _progressPage;
    private readonly Panel _ready;

    private readonly StrapButton _download;
    private readonly StrapButton _skip;
    private readonly StrapButton _later;
    private readonly StrapButton _cancel;

    private readonly BootstrapStepList _steps;
    private readonly StrapProgressBar _bar;
    private readonly Label _percent;
    private readonly Label _detail;
    private readonly Label _progressStatus;

    private readonly Label _readyTitle;
    private readonly Label _readyInfo;
    private readonly StrapButton _launch;
    private readonly StrapButton _launchLater;

    private readonly System.Windows.Forms.Timer _pulse = new() { Interval = 33 };
    private readonly ToolTip _tips = new();
    private float _phase;

    private CancellationTokenSource? _cts;
    private bool _busy;
    private StagedUpdate? _staged;

    public Outcome Result { get; private set; } = Outcome.Later;

    /// <summary>Set when Launch failed (shown by the caller in the status bar).</summary>
    public string? LaunchMessage { get; private set; }

    private UpdateProgressForm(UpdateCheckResult? release, StagedUpdate? staged)
        : base(AppBrand.Name + " update", new Size(640, 560))
    {
        _release = release;
        _staged = staged;
        _version = release?.LatestVersion ?? staged?.Version ?? "?";
        string target = AppBrand.Name + " v" + _version;

        // ---- Header (all screens) ----
        Controls.Add(new StrapLogo { Location = new Point(20, 20), Size = new Size(44, 44) });
        Label title = AddLabel(target + " is available", 78, 18, 542, 28, font: StrapFonts.PageTitle);
        title.UseMnemonic = false;

        string when = release?.PublishedAt is DateTimeOffset at ? "Released " + at.ToLocalTime().ToString("d MMM yyyy") + "  ·  " : string.Empty;
        string repo = release?.Repository ?? UpdateManager.DefaultGitHubRepo;
        AddLabel(when + "github.com/" + repo, 78, 46, 542, 20, muted: true, StrapFonts.Small);

        Label current = AddLabel("Current: " + AppBrand.DisplayVersion, 20, 80, 130, 24, font: StrapFonts.CardTitle);
        current.ForeColor = StrapPalette.Muted;
        Label arrow = AddLabel("→", 150, 80, 30, 24, font: StrapFonts.CardTitle);
        arrow.ForeColor = Gold;
        Label available = AddLabel("Available: v" + _version, 180, 80, 440, 24, font: StrapFonts.CardTitle);
        available.ForeColor = Gold;

        // ---- 1. Review ----
        _review = NewPage();
        AddTo(_review, "Release notes" + (string.IsNullOrWhiteSpace(release?.ReleaseName) ? string.Empty : "  ·  " + release!.ReleaseName),
            0, 0, 600, 20, StrapFonts.BodySemibold, StrapPalette.Text);

        var notesFrame = new Panel { Location = new Point(0, 26), Size = new Size(600, 300), BackColor = StrapPalette.Border, Padding = new Padding(1) };
        // v1.8: a plain TextBox, not a RichTextBox. Destroying a RichTextBox streams its RTF out,
        // which lazy-loads System.Text.Encoding.CodePages: after a self-update has swapped the
        // single-file exe, that load failed with FileNotFoundException at shutdown.
        var notes = new TextBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            Multiline = true,
            ReadOnly = true,
            WordWrap = true,
            BackColor = StrapPalette.Input,
            ForeColor = StrapPalette.Text,
            Font = StrapFonts.Body,
            ScrollBars = ScrollBars.Vertical,
            TabStop = false
        };
        var notesInner = new Panel { Dock = DockStyle.Fill, BackColor = StrapPalette.Input, Padding = new Padding(10, 8, 6, 8) };
        notesInner.Controls.Add(notes);
        notesFrame.Controls.Add(notesInner);
        _review.Controls.Add(notesFrame);
        RenderReleaseNotes(notes, release?.ReleaseNotes ?? staged?.ReleaseNotes);

        string asset = release?.AssetName ?? UpdateManager.ReleaseInstallerName(_version);
        string verify = string.IsNullOrEmpty(release?.AssetSha256) ? "SHA-256 computed and size checked" : "SHA-256 published by GitHub";
        AddTo(_review, asset + "  ·  " + FormatMb(release?.AssetSize ?? 0) + "  ·  " + verify +
                       ". Nothing is installed until you choose Launch.", 0, 334, 600, 36, StrapFonts.Small, StrapPalette.Muted);

        // ---- 2. Progress ----
        _progressPage = NewPage();
        _steps = new BootstrapStepList { Location = new Point(0, 4), Size = new Size(600, 128) };
        _steps.SetSteps(new[]
        {
            "1. Connecting to GitHub Releases",
            "2. Downloading " + asset,
            "3. Verifying SHA-256 & File Integrity",
            "4. Staging Update"
        });
        _progressPage.Controls.Add(_steps);

        _bar = new StrapProgressBar { Location = new Point(0, 152), Size = new Size(600, 10) };
        _progressPage.Controls.Add(_bar);

        _percent = AddTo(_progressPage, "0%", 0, 172, 110, 36, StrapFonts.Value, Gold);
        _detail = AddTo(_progressPage, "Waiting for GitHub...", 112, 182, 488, 22, StrapFonts.Body, StrapPalette.Text);
        _progressStatus = AddTo(_progressPage, string.Empty, 0, 220, 600, 40, StrapFonts.Small, StrapPalette.Muted);

        // ---- 3. Ready ----
        _ready = NewPage();
        var check = new StrapDoneMark { Location = new Point(0, 6), Size = new Size(44, 44) };
        _ready.Controls.Add(check);
        _readyTitle = AddTo(_ready, "Download Complete — Would you like to launch " + target + " now?", 58, 4, 542, 52, StrapFonts.PageTitle, StrapPalette.Text);
        _readyInfo = AddTo(_ready, string.Empty, 0, 70, 600, 150, StrapFonts.Small, StrapPalette.Muted);

        // ---- Buttons (bottom row) ----
        int row = 506;
        _download = AddButton("Download & Update", 20, row, 180);
        _skip = AddButton("Skip This Version", 210, row, 150, StrapButton.ButtonKind.Secondary);
        _later = AddButton("Later", 370, row, 100, StrapButton.ButtonKind.Secondary);
        StrapButton page = AddButton("Release Page", 500, row, 120, StrapButton.ButtonKind.Secondary);

        _cancel = AddButton("Cancel Download", 470, row, 150, StrapButton.ButtonKind.Secondary);
        _launch = AddButton("Launch " + target + " Now", 20, row, 260);
        _launchLater = AddButton("Close & Launch Later", 290, row, 190, StrapButton.ButtonKind.Secondary);

        _download.Enabled = release?.AssetUrl != null;
        _download.Click += async (_, _) => await RunGuardedAsync(DownloadAsync);
        _skip.Click += (_, _) => Finish(Outcome.Skipped);
        _later.Click += (_, _) => Finish(Outcome.Later);
        page.Click += (_, _) => UpdateManager.OpenUrl(release?.ReleaseUrl ?? staged?.ReleaseUrl ?? UpdateManager.ReleasesPageUrl(repo));
        _cancel.Click += (_, _) => _cts?.Cancel();
        _launch.Click += (_, _) =>
        {
            try
            {
                LaunchNow();
            }
            catch (Exception ex)
            {
                // v1.7: never a raw exception box; the staged file stays for another try.
                UseWaitCursor = false;
                CrashLog.Write("update launch", ex);
                ShowReadyError("Could not start the update: " + ex.Message + " The staged file is kept: try again, or restart " + AppBrand.Name + ".");
            }
        };
        _launchLater.Click += (_, _) => Finish(Outcome.Staged);

        _review.Tag = new Control[] { _download, _skip, _later, page };
        _progressPage.Tag = new Control[] { _cancel };
        _ready.Tag = new Control[] { _launch, _launchLater };

        _pulse.Tick += (_, _) =>
        {
            _phase = (_phase + 0.04f) % 1f;
            _steps.Pulse = 0.5f + 0.5f * (float)Math.Sin(_phase * Math.PI * 2);
        };

        FormClosing += (_, e) =>
        {
            if (!_busy) return;
            _cts?.Cancel();
            e.Cancel = true;
        };

        if (staged != null && (release == null || string.Equals(staged.Version, release.LatestVersion, StringComparison.Ordinal)))
        {
            ShowReady(staged);
        }
        else
        {
            ShowPage(_review);
        }
    }

    // =====================================================================
    // Pages
    // =====================================================================

    private Panel NewPage()
    {
        var page = new Panel { Location = new Point(20, 116), Size = new Size(600, 376), BackColor = StrapPalette.Base, Visible = false };
        Controls.Add(page);
        return page;
    }

    private static Label AddTo(Control parent, string text, int x, int y, int width, int height, Font font, Color color)
    {
        var label = new Label
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(width, height),
            Font = font,
            ForeColor = color,
            BackColor = Color.Transparent,
            UseMnemonic = false,
            AutoEllipsis = true
        };
        parent.Controls.Add(label);
        return label;
    }

    private void ShowPage(Panel page)
    {
        foreach (Panel p in new[] { _review, _progressPage, _ready })
        {
            p.Visible = p == page;
            if (p.Tag is Control[] buttons)
            {
                foreach (Control b in buttons) b.Visible = p == page;
            }
        }

        if (page == _progressPage) _pulse.Start();
        else _pulse.Stop();
    }

    private void ShowReady(StagedUpdate staged)
    {
        _staged = staged;
        _steps.CompleteAll();
        string sha = string.IsNullOrEmpty(staged.Sha256) ? "(not recorded)" : staged.Sha256.Length >= 16 ? staged.Sha256[..16] + "…" : staged.Sha256;
        string folder = Path.GetFileName(Path.GetDirectoryName(staged.FilePath) ?? string.Empty);
        _readyInfo.Text =
            "Verified  ·  SHA-256 " + sha + "  ·  " + FormatMb(staged.Size) + "\n" +
            "Staged as " + folder + "\\" + Path.GetFileName(staged.FilePath) + " next to " + Path.GetFileName(UpdateManager.ExecutablePath) + "\n\n" +
            "Launch Now closes " + AppBrand.Name + ", then replaces " + Path.GetFileName(UpdateManager.ExecutablePath) + " with v" + staged.Version + " and starts it again" +
            ". Accounts, settings, backups, shortcuts and roblox-player: are kept.\n\n" +
            "Close & Launch Later keeps the update staged. Open it again from the banner any time.";
        _readyInfo.AutoEllipsis = false;
        _tips.SetToolTip(_readyInfo, staged.FilePath + "\n→ " + UpdateManager.ExecutablePath);
ShowPage(_ready);
        AcceptButton = null;
    }

    // =====================================================================
    // Download → verify → stage
    // =====================================================================

    private async Task DownloadAsync()
    {
        if (_busy || _release?.AssetUrl == null) return;

        _busy = true;
        _cts = new CancellationTokenSource();
        ShowPage(_progressPage);
        _steps.SetActive(0);
        _bar.Target = 0;
        _percent.Text = "0%";
        _percent.ForeColor = Gold;
        _detail.Text = "Connecting to GitHub Releases...";
        _progressStatus.ForeColor = StrapPalette.Muted;
        _progressStatus.Text = _release.AssetUrl;

        var clock = Stopwatch.StartNew();
        var samples = new Queue<(double Time, long Bytes)>();
        double lastUi = -1;
        bool downloading = false;

        var progress = new Progress<DownloadProgress>(p =>
        {
            // v1.7: reports are posted to this UI thread and can still arrive after the last step
            // or after the window closed: ignore those instead of touching disposed controls.
            if (IsDisposed || Disposing || !_busy || _progressPage.IsDisposed) return;

            if (!downloading)
            {
                downloading = true;
                _steps.SetActive(1);
                _progressStatus.Text = "Downloading from GitHub over HTTPS.";
            }

            double now = clock.Elapsed.TotalSeconds;
            samples.Enqueue((now, p.Bytes));
            while (samples.Count > 2 && now - samples.Peek().Time > 1.5) samples.Dequeue();

            bool done = p.Total > 0 && p.Bytes >= p.Total;
            if (!done && now - lastUi < 0.1) return;
            lastUi = now;

            (double t0, long b0) = samples.Peek();
            double speed = now - t0 > 0.05 ? (p.Bytes - b0) / (now - t0) : 0;
            ShowProgress(p.Bytes, p.Total, speed);
        });

        try
        {
            string part = await UpdateManager.DownloadAsync(_release, progress, _cts.Token);

            _steps.SetActive(2);
            _detail.Text = "Checking size, Windows program header and SHA-256...";
            _progressStatus.Text = string.IsNullOrEmpty(_release.AssetSha256)
                ? "GitHub published no SHA-256 for this file: its size and header are checked and its SHA-256 recorded."
                : "Comparing with the SHA-256 GitHub published: " + _release.AssetSha256;
            string sha = await Task.Run(() => UpdateManager.Verify(part, _release));

            _steps.SetActive(3);
            _detail.Text = "Staging " + UpdateManager.StagedExeName + " (v" + _version + ")...";
            StagedUpdate staged = await Task.Run(() => UpdateManager.Stage(part, _release, sha));

            if (IsDisposed) return;
            _bar.Target = 1f;
            _busy = false;
            ShowReady(staged);
        }
        catch (OperationCanceledException)
        {
            Fail("Download cancelled. Nothing was changed.");
        }
        catch (Exception ex)
        {
            CrashLog.Write("update download", ex);
            Fail("Update failed: " + ex.Message + " Nothing was changed.");
        }
        finally
        {
            _busy = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    /// <summary>
    /// v1.7: async void click handlers re-throw on the UI thread, where an exception becomes the
    /// unhandled-exception dialog. Anything that escapes a step is logged and shown in the window.
    /// </summary>
    private async Task RunGuardedAsync(Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception ex)
        {
            _busy = false;
            CrashLog.Write("update", ex);
            if (IsDisposed) return;
            try
            {
                Fail("Update failed: " + ex.Message + " Nothing was changed.");
            }
            catch
            {
                // The window is closing.
            }
        }
    }

    private void ShowReadyError(string message)
    {
        if (IsDisposed) return;
        _readyInfo.ForeColor = StrapPalette.Coral;
        _readyInfo.Text = message;
    }

    private void ShowProgress(long bytes, long total, double bytesPerSecond)
    {
        if (total > 0)
        {
            double fraction = Math.Clamp((double)bytes / total, 0, 1);
            _bar.Target = (float)fraction;
            _percent.Text = (int)Math.Floor(fraction * 100) + "%";
        }
        else
        {
            _percent.Text = "…";
        }

        string speed = bytesPerSecond > 0 ? (bytesPerSecond / 1048576d).ToString("0.0") + " MB/s" : "measuring speed";
        string left = string.Empty;
        if (total > 0 && bytesPerSecond > 1024 && bytes < total)
        {
            double seconds = (total - bytes) / bytesPerSecond;
            left = "  ·  about " + (seconds < 60 ? Math.Ceiling(seconds) + " s" : Math.Ceiling(seconds / 60) + " min") + " left";
        }

        _detail.Text = (bytes / 1048576d).ToString("0.0") + " MB of " + (total > 0 ? FormatMb(total) : "? MB") + "  ·  " + speed + left;
    }

    private void Fail(string message)
    {
        if (IsDisposed) return;
        _steps.FailActive();
        _pulse.Stop();
        _percent.ForeColor = StrapPalette.Coral;
        _progressStatus.ForeColor = StrapPalette.Coral;
        _progressStatus.Text = message;

        // Back to the review buttons, with Try Again.
        foreach (Control b in (Control[])_progressPage.Tag!) b.Visible = false;
        foreach (Control b in (Control[])_review.Tag!) b.Visible = true;
        _download.Text = "Try Again";
    }

    private void LaunchNow()
    {
        if (_busy || _staged == null) return;

        UseWaitCursor = true;
        bool ok = UpdateManager.LaunchStaged(_staged, out string message);
        UseWaitCursor = false;
        LaunchMessage = message;

        if (ok)
        {
            Finish(Outcome.Launched);
            return;
        }

        _readyInfo.ForeColor = StrapPalette.Coral;
        ShowReadyError(message);
        if (UpdateManager.FindStaged() == null) _launch.Enabled = false;
    }

    private void Finish(Outcome outcome)
    {
        if (_busy) return;
        Result = outcome;
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        // A gold line across the top and a divider under the version comparison.
        float s = DeviceDpi / 96f;
        Graphics g = e.Graphics;
        using (var top = new LinearGradientBrush(new Rectangle(0, 0, Math.Max(1, ClientSize.Width), 4), StrapPalette.DeepFor(Gold), GoldLight, 0f))
        {
            g.FillRectangle(top, 0, 0, ClientSize.Width, 3 * s);
        }

        using var pen = new Pen(StrapPalette.Border, 1f);
        g.DrawLine(pen, 20 * s, 108 * s, ClientSize.Width - 20 * s, 108 * s);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _pulse.Dispose();
            _tips.Dispose();
            _cts?.Dispose();
        }

        base.Dispose(disposing);
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private static string FormatMb(long bytes) => bytes <= 0 ? "size unknown" : (bytes / 1048576d).ToString("0.0") + " MB";

    /// <summary>
    /// GitHub Markdown, simplified to plain text for a TextBox: headings in capitals with an
    /// underline, bullets as "•", bold, code and links as text.
    /// </summary>
    private static void RenderReleaseNotes(TextBox box, string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            box.ForeColor = StrapPalette.Muted;
            box.Text = "(This release has no notes.)";
            return;
        }

        var text = new System.Text.StringBuilder();
        bool previousBlank = true;

        foreach (string raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.TrimEnd();

            if (line.Trim().Length == 0 || Regex.IsMatch(line.Trim(), @"^(-{3,}|\*{3,}|_{3,})$"))
            {
                if (!previousBlank) text.Append("\r\n");
                previousBlank = true;
                continue;
            }

            previousBlank = false;
            Match h = Regex.Match(line, @"^\s{0,3}(#{1,6})\s+(.*)$");
            if (h.Success)
            {
                string title = Inline(h.Groups[2].Value);
                text.Append(title).Append("\r\n").Append(new string(h.Groups[1].Value.Length <= 2 ? '═' : '─', Math.Clamp(title.Length, 3, 60))).Append("\r\n");
                continue;
            }

            Match bullet = Regex.Match(line, @"^(\s*)[-*+]\s+(.*)$");
            string body = bullet.Success
                ? new string(' ', Math.Min(8, bullet.Groups[1].Value.Length * 2)) + "  •  " + Inline(bullet.Groups[2].Value)
                : Inline(line.TrimStart('>', ' '));

            text.Append(body).Append("\r\n");
        }

        box.Text = text.ToString().TrimEnd();
        box.SelectionStart = 0;
        box.SelectionLength = 0;
    }

    private static string Inline(string text)
    {
        text = Regex.Replace(text, @"!\[[^\]]*\]\([^)]*\)", string.Empty);       // images
        text = Regex.Replace(text, @"\[([^\]]+)\]\(([^)]+)\)", "$1");            // links
        text = Regex.Replace(text, @"<!--.*?-->", string.Empty);                  // comments
        text = Regex.Replace(text, @"(\*\*|__)(.+?)\1", "$2");                    // bold
        text = Regex.Replace(text, @"(?<![\w*])\*(?!\s)(.+?)(?<!\s)\*(?![\w*])", "$1"); // italics
        text = text.Replace("`", string.Empty);
        return text;
    }

    // =====================================================================
    // Entry points
    // =====================================================================

    /// <summary>Opens the update window (only ever from a click). release and/or staged must be set.</summary>
    public static UpdateProgressForm Create(UpdateCheckResult? release, StagedUpdate? staged) => new(release, staged);

    public static (Outcome Outcome, string? Message) Show(IWin32Window? owner, UpdateCheckResult? release, StagedUpdate? staged)
    {
        using UpdateProgressForm form = Create(release, staged);
        if (owner == null) form.StartPosition = FormStartPosition.CenterScreen;
        form.ShowDialog(owner);
        return (form.Result, form.LaunchMessage);
    }

    // ---- Layout audit hooks (screenshots of each screen without a real download) ----

    internal void DemoProgress(long bytes, long total, double bytesPerSecond)
    {
        ShowPage(_progressPage);
        _steps.SetActive(1);
        _progressStatus.Text = "Downloading from GitHub over HTTPS.";
        ShowProgress(bytes, total, bytesPerSecond);
    }

    internal void DemoReady(string stagedPath, long size)
    {
        ShowReady(new StagedUpdate(_version, stagedPath, "3f9c2a7b51d04e6a8c1f0b2d9e7a6c5b4d3e2f1a0b9c8d7e6f5a4b3c2d1e0f9a", size, null, null));
    }
}

/// <summary>v1.5: a gold circle with a check mark (update Ready screen, Installation Complete).</summary>
internal sealed class StrapDoneMark : StrapControlBase
{
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ParentBack);
        StrapUi.HighQuality(g);

        Color gold = StrapPalette.DefaultAccent;
        var circle = new RectangleF(S(2), S(2), Width - S(4) - 1, Height - S(4) - 1);
        using (var fill = new LinearGradientBrush(circle, StrapPalette.HighlightFor(gold), StrapPalette.DeepFor(gold), 90f)) g.FillEllipse(fill, circle);
        using var pen = new Pen(StrapPalette.Obsidian, S(3)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float w = circle.Width, x = circle.X, y = circle.Y;
        g.DrawLines(pen, new[]
        {
            new PointF(x + w * 0.28f, y + w * 0.52f),
            new PointF(x + w * 0.44f, y + w * 0.68f),
            new PointF(x + w * 0.74f, y + w * 0.36f)
        });
    }
}
