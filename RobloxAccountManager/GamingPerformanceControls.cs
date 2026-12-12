// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// v2.7: shared plumbing of the two Gaming Performance pages (cards, label rows, fitting text),
/// the same look and rules as the v2.6 History page: labels never wrap or clip; text that does
/// not fit ends in "…" with the full text in a tooltip.
/// </summary>
public abstract class GamingDashboardBase : UserControl
{
    public const int DesignWidth = 952;
    public const int DesignHeight = 600;
    protected const int Gap = 12;

    protected readonly ToolTip Tips = new() { AutoPopDelay = 20000, InitialDelay = 300, ReshowDelay = 100 };

    protected GamingDashboardBase()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        AutoScaleMode = AutoScaleMode.None;
        BackColor = StrapPalette.Base;
        ForeColor = StrapPalette.Text;
        Size = new Size(DesignWidth, DesignHeight);
    }

    protected int S(float value) => (int)Math.Round(value * (DeviceDpi / 96f));

    protected StrapCard AddCard(string title, string subtitle)
    {
        var card = new StrapCard { Title = title, Subtitle = subtitle };
        Controls.Add(card);
        return card;
    }

    protected static Label NewLabel(string text, Font font, string tag) => new()
    {
        Text = text,
        Font = font,
        ForeColor = tag == "muted" ? StrapPalette.Muted : StrapPalette.Text,
        BackColor = Color.Transparent,
        AutoSize = false,
        AutoEllipsis = false,
        UseMnemonic = false,
        TextAlign = ContentAlignment.MiddleLeft,
        Tag = tag
    };

    /// <summary>A name / value row; the value's full text is kept for the tooltip and re-fitting.</summary>
    protected sealed class Row
    {
        public required Label Name { get; init; }
        public required Label Value { get; init; }
        public string NameText { get; set; } = string.Empty;
        public string ValueText { get; set; } = "--";
    }

    protected Row AddRow(StrapCard card, string name)
    {
        var row = new Row
        {
            Name = NewLabel(name, StrapFonts.Body, "muted"),
            Value = NewLabel("--", StrapFonts.BodySemibold, "dynamic"),
            NameText = name
        };
        card.Controls.Add(row.Name);
        card.Controls.Add(row.Value);
        return row;
    }

    protected void SetRow(Row row, string value, Color? color = null, string? tip = null)
    {
        row.ValueText = value;
        row.Value.ForeColor = color ?? StrapPalette.Text;
        Fit(row.Value, value);
        Tips.SetToolTip(row.Value, tip ?? value);
    }

    protected void LayoutRows(StrapCard card, IReadOnlyList<Row> rows, int rowHeight, double nameShare, int? top = null)
    {
        int y0 = top ?? card.ContentTop - S(2);
        int inner = card.Width - S(28);
        int nameWidth = (int)(inner * nameShare);
        for (int i = 0; i < rows.Count; i++)
        {
            int y = y0 + i * S(rowHeight);
            rows[i].Name.SetBounds(S(14), y, nameWidth - S(6), S(rowHeight) - S(2));
            Fit(rows[i].Name, rows[i].NameText);
            rows[i].Value.SetBounds(S(14) + nameWidth, y, inner - nameWidth, S(rowHeight) - S(2));
            Fit(rows[i].Value, rows[i].ValueText);
        }
    }

    protected static void Fit(Label label, string text)
    {
        static int Measure(string s, Font f) => TextRenderer.MeasureText(s, f, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;

        if (label.Width <= 0 || Measure(text, label.Font) <= label.Width)
        {
            label.Text = text;
            return;
        }

        string cut = text;
        while (cut.Length > 1 && Measure(cut.TrimEnd() + "…", label.Font) > label.Width) cut = cut[..^1];
        label.Text = cut.TrimEnd() + "…";
    }

    protected static Color LevelColor(HealthLevel level) => HealthScore.ColorOf(level);

    /// <summary>After a light / dark theme change.</summary>
    public void ApplyTheme()
    {
        BackColor = StrapPalette.Base;
        ForeColor = StrapPalette.Text;
        Invalidate(true);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutPage();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        LayoutPage();
    }

    protected abstract void LayoutPage();

    protected override void Dispose(bool disposing)
    {
        if (disposing) Tips.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// v2.7 "Gaming Performance" page (Windows &amp; Gaming > Gaming Performance): the Gaming Performance
/// and Readiness scores, FPS stability, latency and the last before / after verification; the
/// score history graph; latency analysis; recommendations with severity, impact and expected gain;
/// and the frame-pacing factors. Display only: Form1 feeds it a GamingReport.
/// </summary>
public sealed class GamingPerformanceControl : GamingDashboardBase
{
    private const int RowAHeight = 132;
    private const int RowBHeight = 218;
    private const int RowCHeight = 226;
    private const int RecommendationRows = 5;

    private static readonly string[] TileCaptions = { "Performance Score", "Readiness", "FPS Stability", "Latency", "Last Verification" };
    private static readonly string[] LatencyNames = { "Average Ping", "Jitter", "Stability Score", "Connection Quality", "Region Quality" };

    private readonly StrapCard _summaryCard;
    private readonly StrapCard _historyCard;
    private readonly StrapCard _latencyCard;
    private readonly StrapCard _recsCard;
    private readonly StrapCard _stabilityCard;

    private readonly (Label Caption, Label Value)[] _tiles;
    private readonly string[] _tileText;
    private readonly Label _lblNote;
    private string _note = "Measuring…";
    private readonly StrapButton _btnRecheck;
    private readonly HealthScoreGraph _graph = new() { Name = "graphGamingScore", EmptyText = "Collecting Gaming Performance scores…" };
    private readonly Row[] _latencyRows;
    private readonly (Label Dot, Label Title, Label Gain)[] _recs = new (Label, Label, Label)[RecommendationRows];
    private readonly string[] _recTitles = new string[RecommendationRows];
    private readonly string[] _recGains = new string[RecommendationRows];
    private readonly Row[] _stabilityRows;

    public event EventHandler? RecheckRequested;

    public GamingPerformanceControl()
    {
        _summaryCard = AddCard("Gaming Performance", "Measured from Windows on this PC. Nothing in Roblox is read, patched or changed");
        _historyCard = AddCard("Score History", "Gaming Performance Score, the last hour (snapshots keep it longer)");
        _latencyCard = AddCard("Latency Analysis", "Live game server, from the 5-second ping");
        _recsCard = AddCard("Recommendations", "Severity, what it affects and the expected gain");
        _stabilityCard = AddCard("FPS Stability Analysis", "System factors behind frame-time spikes");

        _tiles = new (Label, Label)[TileCaptions.Length];
        _tileText = new string[TileCaptions.Length];
        for (int i = 0; i < TileCaptions.Length; i++)
        {
            _tiles[i] = (NewLabel(TileCaptions[i], StrapFonts.Small, "muted"), NewLabel("--", StrapFonts.Value, "dynamic"));
            _tiles[i].Value.Name = "lblGamingTile" + i;
            _tileText[i] = "--";
            _summaryCard.Controls.Add(_tiles[i].Caption);
            _summaryCard.Controls.Add(_tiles[i].Value);
        }

        Tips.SetToolTip(_tiles[0].Value, "Power plan, Game Mode, GPU scheduling, driver, GPU profile, graphics preference, windowed optimizations, memory, background load and latency, weighted like the Health Score.");
        Tips.SetToolTip(_tiles[1].Value, "Ready to play right now: free memory, background load, network, Roblox installed, driver and restore capability.");
        Tips.SetToolTip(_tiles[2].Value, "100 = none of the system factors that cause frame-time spikes are present. " + AppBrand.Name + " never reads Roblox's frames.");

        _lblNote = NewLabel(_note, StrapFonts.Small, "muted");
        _summaryCard.Controls.Add(_lblNote);

        _btnRecheck = new StrapButton { Name = "btnGamingRecheck", Text = "Re-check", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 0 };
        _btnRecheck.Click += (_, _) => RecheckRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnRecheck, "Reads the GPU, driver and settings again and takes a new sample.");
        _summaryCard.Controls.Add(_btnRecheck);

        _historyCard.Controls.Add(_graph);

        _latencyRows = LatencyNames.Select(n => AddRow(_latencyCard, n)).ToArray();

        for (int i = 0; i < RecommendationRows; i++)
        {
            _recs[i] = (NewLabel("●", StrapFonts.Small, "dynamic"), NewLabel(string.Empty, StrapFonts.Body, "text"), NewLabel(string.Empty, StrapFonts.BodySemibold, "dynamic"));
            _recs[i].Gain.TextAlign = ContentAlignment.MiddleRight;
            _recTitles[i] = string.Empty;
            _recGains[i] = string.Empty;
            _recsCard.Controls.Add(_recs[i].Dot);
            _recsCard.Controls.Add(_recs[i].Title);
            _recsCard.Controls.Add(_recs[i].Gain);
        }

        _stabilityRows = new[] { "Frame Pacing", "CPU Load", "Free Memory", "Power Plan", "Timer & Capture" }.Select(n => AddRow(_stabilityCard, n)).ToArray();

        LayoutPage();
    }

    /// <summary>Shows a report (UI thread).</summary>
    public void ShowReport(GamingReport report, IReadOnlyList<(DateTime AtUtc, int Score)> history, GamingVerificationRecord? verification,
        IReadOnlyList<MaintenanceRecommendation> recommendations, DateTime nowUtc)
    {
        if (IsDisposed) return;
        bool sampled = report.TakenUtc != DateTime.MinValue;

        SetTile(0, sampled ? report.Score.ToString(CultureInfo.InvariantCulture) : "--", sampled ? HealthScore.ColorOf(report.Band) : StrapPalette.Muted);
        SetTile(1, sampled ? report.Readiness.ToString(CultureInfo.InvariantCulture) : "--", sampled ? HealthScore.ColorOf(report.ReadinessBand) : StrapPalette.Muted);
        SetTile(2, sampled ? report.FrameStability.ToString(CultureInfo.InvariantCulture) : "--",
            sampled ? HealthScore.ColorOf(HealthScore.BandOf(report.FrameStability)) : StrapPalette.Muted);
        LatencyAnalysis l = report.Latency;
        SetTile(3, l.AveragePingMs is int ms ? ms + " ms" : "--", l.Level == HealthLevel.NotApplicable ? StrapPalette.Muted : LevelColor(l.Level));
        SetTile(4, verification == null ? "--" : verification.Before + " → " + verification.After,
            verification == null ? StrapPalette.Muted : verification.Improvement > 0 ? StrapPalette.Emerald : verification.Improvement < 0 ? StrapPalette.Coral : StrapPalette.Text);
        Tips.SetToolTip(_tiles[3].Value, l.AveragePingMs != null ? "Average of " + l.Samples + " readings of the current server." : l.ConnectionQuality);
        Tips.SetToolTip(_tiles[4].Value, verification == null
            ? "Apply a profile on GPU & Profiles: the score is measured before and after."
            : "Before " + verification.Before + ", after " + verification.After + ", improvement " + verification.ImprovementText + " (" + verification.Profile + ", " +
              verification.AtUtc.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture) + ").");

        _note = !sampled ? "Measuring…"
            : HealthScore.BandName(report.Band) + " gaming performance  ·  readiness " + HealthScore.BandName(report.ReadinessBand).ToLowerInvariant() +
              (verification != null ? "  ·  last profile " + verification.Profile + " " + verification.ImprovementText : string.Empty) +
              (report.Restore.Compromised ? "  ·  ⚠ restore capability compromised" : string.Empty);
        _lblNote.ForeColor = report.Restore.Compromised ? StrapPalette.Coral : StrapPalette.Muted;
        Tips.SetToolTip(_lblNote, _note);

        _graph.SetHistory(history, nowUtc);

        SetRow(_latencyRows[0], l.AveragePingMs is int avg ? avg + " ms" : l.ConnectionQuality, l.AveragePingMs == null ? StrapPalette.Muted : null);
        SetRow(_latencyRows[1], l.JitterMs is int j ? j + " ms" + (l.LossPercent > 0 ? "  ·  " + l.LossPercent + "% lost" : string.Empty) : "--",
            l.JitterMs is int jj ? (jj < 5 ? StrapPalette.Emerald : jj < 15 ? StrapPalette.Text : StrapPalette.Amber) : StrapPalette.Muted);
        SetRow(_latencyRows[2], l.StabilityScore is int s ? s + " / 100" : "--", l.StabilityScore is int ss ? HealthScore.ColorOf(HealthScore.BandOf(ss)) : StrapPalette.Muted);
        SetRow(_latencyRows[3], l.ConnectionQuality + (l.WiFi ? "  ·  Wi-Fi" : l.InGame ? "  ·  wired" : string.Empty),
            l.Level == HealthLevel.NotApplicable ? StrapPalette.Muted : LevelColor(l.Level));
        SetRow(_latencyRows[4], !l.InGame ? "--" : l.RegionQuality == "--" ? l.Region : l.RegionQuality + "  ·  " + l.Region, l.InGame ? null : StrapPalette.Muted);

        for (int i = 0; i < RecommendationRows; i++)
        {
            MaintenanceRecommendation? r = i < recommendations.Count ? recommendations[i] : null;
            _recs[i].Dot.ForeColor = r?.Color ?? StrapPalette.Muted;
            _recs[i].Dot.Text = r == null ? string.Empty : "●";
            _recTitles[i] = r == null ? string.Empty : r.Title + (r.Effect.Length > 0 ? "  ·  " + r.Effect : string.Empty);
            _recGains[i] = r?.GainText ?? string.Empty;
            _recs[i].Gain.ForeColor = StrapPalette.Emerald;
            Tips.SetToolTip(_recs[i].Title, r == null ? string.Empty : r.Severity + "  ·  " + r.Title + "\n" + r.Reason + "\nSuggested: " + r.SuggestedAction +
                                                                      (r.Impact > 0 ? "\nExpected gain: " + r.GainText + " Gaming Performance" : string.Empty));
        }

        _recsCard.Subtitle = recommendations.Count > RecommendationRows
            ? "Top " + RecommendationRows + " of " + recommendations.Count + ": severity, what it affects and the expected gain"
            : "Severity, what it affects and the expected gain";

        if (sampled)
        {
            SetRow(_stabilityRows[0], report.FrameStability + " / 100  ·  " + (report.FrameFactors.Count == 0 ? "no spike factors" : report.FrameFactors.Count + " factor" + (report.FrameFactors.Count == 1 ? "" : "s")),
                HealthScore.ColorOf(HealthScore.BandOf(report.FrameStability)), report.FrameFactors.Count == 0 ? "No system factor that causes frame-time spikes was found." : string.Join("\n", report.FrameFactors));
            HealthItem? load = report.Get(HealthCheckId.BackgroundLoad);
            SetRow(_stabilityRows[1], load?.Value ?? "--", load == null || load.Level == HealthLevel.NotApplicable ? StrapPalette.Muted : LevelColor(load.Level), load?.Detail);
            HealthItem? ram = report.Get(HealthCheckId.AvailableRam);
            SetRow(_stabilityRows[2], ram?.Value ?? "--", ram == null || ram.Level == HealthLevel.NotApplicable ? StrapPalette.Muted : LevelColor(ram.Level), ram?.Detail);
            HealthItem? power = report.Get(HealthCheckId.PowerPlan);
            SetRow(_stabilityRows[3], power?.Value ?? "--", power == null || power.Level == HealthLevel.NotApplicable ? StrapPalette.Muted : LevelColor(power.Level), power?.Detail);
            bool timer = report.FrameFactors.Contains("coarse timer");
            bool capture = report.FrameFactors.Contains("background capture on");
            SetRow(_stabilityRows[4], (timer ? "Coarse timer" : "Timer OK") + "  ·  " + (capture ? "capture on" : "capture off"),
                timer || capture ? StrapPalette.Amber : StrapPalette.Emerald);
        }

        LayoutPage();
    }

    public void SetBusy(bool busy) => _btnRecheck.Enabled = !busy;

    private void SetTile(int index, string text, Color color)
    {
        _tileText[index] = text;
        _tiles[index].Value.ForeColor = color;
    }

    protected override void LayoutPage()
    {
        if (_stabilityRows == null) return; // During construction.

        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int left = (width - gap) * 580 / 940;

            int y = 0;
            _summaryCard.SetBounds(0, y, width, S(RowAHeight));
            y += S(RowAHeight) + gap;
            _historyCard.SetBounds(0, y, left, S(RowBHeight));
            _latencyCard.SetBounds(left + gap, y, width - left - gap, S(RowBHeight));
            y += S(RowBHeight) + gap;
            _recsCard.SetBounds(0, y, left, S(RowCHeight));
            _stabilityCard.SetBounds(left + gap, y, width - left - gap, S(RowCHeight));

            // Summary: the button in the title row, five tiles, one note line.
            int buttonWidth = S(110);
            _btnRecheck.SetBounds(_summaryCard.Width - S(16) - buttonWidth, S(12), buttonWidth, S(30));
            int inner = _summaryCard.Width - S(32);
            int tileWidth = inner / _tiles.Length;
            int top = _summaryCard.ContentTop;
            int captionHeight = StrapFonts.Small.Height + S(2);
            int valueHeight = StrapFonts.Value.Height + S(4);
            for (int i = 0; i < _tiles.Length; i++)
            {
                int x = S(16) + i * tileWidth;
                _tiles[i].Caption.SetBounds(x, top, tileWidth - S(8), captionHeight);
                Fit(_tiles[i].Caption, TileCaptions[i]);
                _tiles[i].Value.SetBounds(x, top + captionHeight, tileWidth - S(8), valueHeight);
                Fit(_tiles[i].Value, _tileText[i]);
            }

            _lblNote.SetBounds(S(16), top + captionHeight + valueHeight + S(2), inner, StrapFonts.Small.Height + S(4));
            Fit(_lblNote, _note);

            _graph.SetBounds(S(12), _historyCard.ContentTop, _historyCard.Width - S(24), _historyCard.Height - _historyCard.ContentTop - S(12));
            LayoutRows(_latencyCard, _latencyRows, 30, 0.46);
            LayoutRows(_stabilityCard, _stabilityRows, 30, 0.40);

            int recTop = _recsCard.ContentTop - S(2);
            int gainWidth = S(70);
            for (int i = 0; i < RecommendationRows; i++)
            {
                int ry = recTop + i * S(30);
                _recs[i].Dot.SetBounds(S(14), ry, S(16), S(28));
                int titleLeft = S(32);
                _recs[i].Gain.SetBounds(_recsCard.Width - S(14) - gainWidth, ry, gainWidth, S(28));
                _recs[i].Title.SetBounds(titleLeft, ry, _recs[i].Gain.Left - titleLeft - S(8), S(28));
                Fit(_recs[i].Title, _recTitles[i]);
                Fit(_recs[i].Gain, _recGains[i]);
            }
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }
}

/// <summary>
/// v2.7 "GPU &amp; Profiles" page (Windows &amp; Gaming > GPU &amp; Profiles): GPU information and driver
/// status, the graphics configuration, the five Gaming Performance profiles (applied settings,
/// expected impact, Apply / Validate / Restore), Backup &amp; Restore Health and the before / after
/// verification. Display only; every action is raised as an event for Form1.
/// </summary>
public sealed class GpuProfilesControl : GamingDashboardBase
{
    private const int RowAHeight = 200;
    private const int RowBHeight = 214;
    private const int RowCHeight = 162;

    private static readonly string[] GpuNames = { "GPU Model", "Driver Version", "Driver Age", "Dedicated VRAM", "Shared VRAM", "Graphics Preference" };
    private static readonly string[] ConfigNames = { "Game Mode", "GPU Scheduling (HAGS)", "Windowed Optimizations", "Game GPU Priority", "Background Capture", "Power Plan" };
    private static readonly WinTweak[] ConfigTweaks = { WinTweak.GameMode, WinTweak.Hags, WinTweak.WindowedOptimizations, WinTweak.Mmcss, WinTweak.GameDvr, WinTweak.PowerPlan };
    private static readonly string[] VerifyCaptions = { "Before", "After", "Improvement" };

    private readonly StrapCard _gpuCard;
    private readonly StrapCard _configCard;
    private readonly StrapCard _profileCard;
    private readonly StrapCard _backupCard;
    private readonly StrapCard _verifyCard;

    private readonly Row[] _gpuRows;
    private readonly Row[] _configRows;
    private readonly Row[] _backupRows;

    private readonly StrapSegmented _segProfile;
    private readonly Label _lblSummary;
    private string _summaryText = string.Empty;
    private readonly Dictionary<WinTweak, StrapCheckBox> _checks = new();
    private readonly Label[] _impact = new Label[4];
    private readonly string[] _impactText = { "--", "--", "--", "--" };
    private readonly StrapButton _btnApply;
    private readonly StrapButton _btnValidate;
    private readonly StrapButton _btnRestore;
    private readonly StrapButton _btnExport;

    private readonly (Label Caption, Label Value)[] _verify;
    private readonly string[] _verifyText = { "--", "--", "--" };
    private readonly Label _lblVerifyNote;
    private string _verifyNote = "Apply a profile: the score is measured before and after.";

    private bool _loading;
    private List<WinTweak> _custom = GamingProfiles.CustomDefault.ToList();

    public event EventHandler<GamingProfileId>? ProfileSelected;
    public event EventHandler<IReadOnlyList<WinTweak>>? CustomChanged;
    public event EventHandler? ApplyRequested;
    public event EventHandler? ValidateRequested;
    public event EventHandler? RestoreRequested;
    public event EventHandler? ExportRestoreRequested;

    public GpuProfilesControl()
    {
        _gpuCard = AddCard("GPU Information", "Detected with DXGI and the driver registry; read only");
        _configCard = AddCard("Graphics Configuration", "Windows' own settings, read live");
        _profileCard = AddCard("Gaming Performance Profiles", "Backed up first, validated after, restorable by any version");
        _backupCard = AddCard("Backup & Restore Health", string.Empty);
        _verifyCard = AddCard("Performance Verification", string.Empty);

        _gpuRows = GpuNames.Select(n => AddRow(_gpuCard, n)).ToArray();
        _configRows = ConfigNames.Select(n => AddRow(_configCard, n)).ToArray();
        _backupRows = new[] { "Windows Optimization Backup", "GPU Optimization Backup", "Snapshot Store", "Repair History" }.Select(n => AddRow(_backupCard, n)).ToArray();

        _segProfile = new StrapSegmented { Name = "segGamingProfile", TabIndex = 0 };
        _segProfile.SetItems(GamingProfiles.Names, 0);
        _segProfile.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            ProfileSelected?.Invoke(this, (GamingProfileId)_segProfile.SelectedIndex);
        };
        Tips.SetToolTip(_segProfile, "Balanced, Competitive, Maximum Performance, Streaming or Custom. Nothing changes until you press Apply Profile.");
        _profileCard.Controls.Add(_segProfile);

        _lblSummary = NewLabel(string.Empty, StrapFonts.Small, "muted");
        _profileCard.Controls.Add(_lblSummary);

        int tab = 1;
        foreach (WinTweakInfo info in WindowsOptimizer.AllTweaks)
        {
            var check = new StrapCheckBox
            {
                Name = "chkGamingTweak" + info.Id,
                Text = GamingProfiles.ShortTitle(info.Id),
                UseStrapColors = true,
                Font = StrapFonts.Body,
                AutoSize = false,
                BackColor = Color.Transparent,
                TabIndex = tab++
            };
            WinTweak id = info.Id;
            check.CheckedChanged += (_, _) =>
            {
                if (_loading) return;
                _custom = _checks.Where(c => c.Value.Checked).Select(c => c.Key).OrderBy(t => t).ToList();
                CustomChanged?.Invoke(this, _custom);
            };
            Tips.SetToolTip(check, info.Title + "\n" + info.Change + "\n" + info.What);
            _checks[id] = check;
            _profileCard.Controls.Add(check);
        }

        for (int i = 0; i < _impact.Length; i++)
        {
            _impact[i] = NewLabel("--", i == 0 ? StrapFonts.BodySemibold : StrapFonts.Small, i == 0 ? "dynamic" : "muted");
            _profileCard.Controls.Add(_impact[i]);
        }

        _btnApply = new StrapButton { Name = "btnGamingApply", Text = "Apply Profile (Admin)", TabIndex = 20 };
        _btnApply.Click += (_, _) => ApplyRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnApply, "Saves your current values, checks the backup, then asks Windows for Administrator approval once. The score is measured before and after.");
        _btnValidate = new StrapButton { Name = "btnGamingValidate", Text = "Validate", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 21 };
        _btnValidate.Click += (_, _) => ValidateRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnValidate, "Reads every setting of the profile back from Windows and the backup file. Changes nothing.");
        _btnRestore = new StrapButton { Name = "btnGamingRestore", Text = "Restore Originals", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 22 };
        _btnRestore.Click += (_, _) => RestoreRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnRestore, "Puts every Windows and GPU setting " + AppBrand.Name + " changed back to the saved originals (Administrator approval).");
        _profileCard.Controls.Add(_btnApply);
        _profileCard.Controls.Add(_btnValidate);
        _profileCard.Controls.Add(_btnRestore);

        _btnExport = new StrapButton { Name = "btnGamingExportRestore", Text = "Export Restore File", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 23 };
        _btnExport.Click += (_, _) => ExportRestoreRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnExport, "Saves a Windows .reg file that restores your original settings without " + AppBrand.Name + " (any version, or none).");
        _backupCard.Controls.Add(_btnExport);

        _verify = new (Label, Label)[VerifyCaptions.Length];
        for (int i = 0; i < _verify.Length; i++)
        {
            _verify[i] = (NewLabel(VerifyCaptions[i], StrapFonts.Small, "muted"), NewLabel("--", StrapFonts.Value, "dynamic"));
            _verifyCard.Controls.Add(_verify[i].Caption);
            _verifyCard.Controls.Add(_verify[i].Value);
        }

        _lblVerifyNote = NewLabel(_verifyNote, StrapFonts.Small, "muted");
        _verifyCard.Controls.Add(_lblVerifyNote);

        LayoutPage();
    }

    /// <summary>Selects a profile and its settings (no events).</summary>
    public void ShowProfile(GamingProfile profile, IReadOnlyList<WinTweak> custom, GamingReport report)
    {
        _loading = true;
        try
        {
            _custom = custom.ToList();
            _segProfile.SetSelectedSilently((int)profile.Id);
            foreach ((WinTweak id, StrapCheckBox check) in _checks)
            {
                check.Checked = profile.Tweaks.Contains(id);
                check.Enabled = profile.Id == GamingProfileId.Custom;
                check.Visible = true;
            }
        }
        finally
        {
            _loading = false;
        }

        _summaryText = profile.Summary;
        Tips.SetToolTip(_lblSummary, profile.Summary);

        bool sampled = report.TakenUtc != DateTime.MinValue;
        int expected = GamingPerformanceAnalyzer.Predict(report, profile.Tweaks);
        int gain = expected - report.Score;
        _impactText[0] = sampled ? "Expected: " + report.Score + " → " + expected + (gain > 0 ? "  (+" + gain + ")" : gain == 0 ? "  (no change)" : "  (" + gain + ")") : "Expected impact: measuring…";
        _impact[0].ForeColor = !sampled ? StrapPalette.Muted : gain > 0 ? StrapPalette.Emerald : StrapPalette.Text;
        _impactText[1] = profile.Tweaks.Count + " setting" + (profile.Tweaks.Count == 1 ? "" : "s") + " on; others back to your originals";
        _impactText[2] = profile.NeedsRestart ? "A restart completes GPU scheduling / scheduler changes" : "Takes effect at once (no restart)";
        _impactText[3] = profile.Tweaks.Contains(WinTweak.PowerPlan) ? "Uses more power: best on desktops or plugged in" : "Power use unchanged";
        Tips.SetToolTip(_impact[0], "The Gaming Performance Score with this profile's settings counted as on, from the current measurements. Applying measures the real result.");
        LayoutPage();
    }

    public void ShowReport(GamingReport report, DateTime nowUtc)
    {
        if (IsDisposed) return;
        GpuReport gpu = report.Gpu;
        GpuAdapterInfo? primary = gpu.Primary;

        if (primary == null)
        {
            string none = gpu.TakenUtc == DateTime.MinValue ? "Checking…" : "Not detected";
            foreach (Row r in _gpuRows) SetRow(r, none, StrapPalette.Muted);
        }
        else
        {
            string others = gpu.Adapters.Count > 1 ? "  (+" + (gpu.Adapters.Count - 1) + " more)" : string.Empty;
            string model = primary.Model.Contains(primary.VendorName, StringComparison.OrdinalIgnoreCase) ? primary.Model : primary.VendorName + " " + primary.Model;
            SetRow(_gpuRows[0], model + others, null,
                string.Join("\n", gpu.Adapters.Select(a => a.VendorName + " " + a.Model + (a.Integrated ? " (integrated)" : " (dedicated)"))));
            SetRow(_gpuRows[1], primary.VendorDriverVersion == primary.DriverVersion ? primary.DriverVersion : primary.VendorDriverVersion + "  ·  " + primary.DriverVersion);
            HealthItem? driver = report.Get(HealthCheckId.GpuDriver);
            int? age = primary.DriverAgeDays(nowUtc);
            SetRow(_gpuRows[2], age is int d ? GamingPerformanceAnalyzer.AgeText(d) + (primary.DriverDate is DateTime dd ? "  ·  " + dd.ToString("d MMM yyyy", CultureInfo.CurrentCulture) : string.Empty) : "Unknown",
                driver == null || driver.Level == HealthLevel.NotApplicable ? StrapPalette.Muted : LevelColor(driver.Level),
                driver?.Recommendation ?? driver?.Detail);
            SetRow(_gpuRows[3], primary.DedicatedVideoBytes > 0 ? SystemMonitor.FormatBytes(primary.DedicatedVideoBytes) : "None (integrated)");
            SetRow(_gpuRows[4], primary.SharedSystemBytes > 0 ? SystemMonitor.FormatBytes(primary.SharedSystemBytes) : gpu.Source == "registry" ? "Not reported" : "None");
            HealthItem? pref = report.Get(HealthCheckId.GraphicsPreference);
            SetRow(_gpuRows[5], GpuDetector.PreferenceName(gpu.RobloxPreference) + (gpu.Hybrid ? "  ·  hybrid GPUs" : "  ·  one GPU"),
                pref == null || pref.Level == HealthLevel.NotApplicable ? null : LevelColor(pref.Level), pref?.Recommendation ?? pref?.Detail);
        }

        for (int i = 0; i < ConfigTweaks.Length; i++)
        {
            WinTweakStatus? s = report.Settings.FirstOrDefault(x => x.Id == ConfigTweaks[i]);
            if (s == null)
            {
                SetRow(_configRows[i], "Checking…", StrapPalette.Muted);
                continue;
            }

            string now = s.Now.StartsWith("Now: ", StringComparison.Ordinal) ? s.Now[5..] : s.Now;
            SetRow(_configRows[i], ConfigValue(s, now), !s.Available ? StrapPalette.Muted : s.Optimized ? StrapPalette.Emerald : StrapPalette.Amber,
                WindowsOptimizer.Info(s.Id).Title + "\nNow: " + now + "\n" + WindowsOptimizer.Info(s.Id).What);
        }

        RestoreHealthReport restore = report.Restore;
        for (int i = 0; i < _backupRows.Length; i++)
        {
            RestoreHealthRow? row = i < restore.Rows.Count ? restore.Rows[i] : null;
            SetRow(_backupRows[i], row?.Status ?? "Checking…", row == null ? StrapPalette.Muted : LevelColor(row.Level), row?.Detail);
        }

        _backupCard.Highlight = restore.Compromised ? StrapPalette.Coral : Color.Empty;
        Tips.SetToolTip(_btnExport, restore.Backup.Exists
            ? "Saves a Windows .reg file that restores your original settings without " + AppBrand.Name + " (any version, or none)."
            : "Nothing to export yet: no setting has been changed by " + AppBrand.Name + ".");
        _btnExport.Enabled = restore.Backup.Exists && restore.Backup.Readable;
        _btnRestore.Enabled = !_busy && (restore.Backup.Exists || report.Settings.Any(s => s.Optimized && s.Id != WinTweak.GameMode));
        LayoutPage();
    }

    /// <summary>"On", "Windows default", "GPU 8, Priority 6, High / High"…: the state without repeating the row's name.</summary>
    private static string ConfigValue(WinTweakStatus s, string now)
    {
        if (!s.Available) return "Not available";
        foreach (string prefix in new[] { "Game Mode ", "GPU scheduling ", "windowed optimizations " })
        {
            if (now.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) now = now[prefix.Length..];
        }

        if (!s.Optimized && now.Contains("Windows default", StringComparison.OrdinalIgnoreCase)) return "Windows default";
        if (s.Id == WinTweak.GameDvr) return s.Optimized ? "Off" : "On (Game Bar records)";
        if (s.Id == WinTweak.PowerPlan) return now + (s.Optimized ? string.Empty : "  ·  not a performance plan");
        now = now.Replace(" (Windows default)", string.Empty, StringComparison.Ordinal);
        return now.Length == 0 ? (s.Optimized ? "On" : "Off") : char.ToUpperInvariant(now[0]) + now[1..];
    }

    public void ShowVerification(GamingVerificationRecord? v)
    {
        if (v == null)
        {
            _verifyText[0] = _verifyText[1] = _verifyText[2] = "--";
            foreach (var t in _verify) t.Value.ForeColor = StrapPalette.Muted;
            _verifyNote = "Apply a profile: the score is measured before and after.";
        }
        else
        {
            _verifyText[0] = v.Before.ToString(CultureInfo.InvariantCulture);
            _verifyText[1] = v.After.ToString(CultureInfo.InvariantCulture);
            _verifyText[2] = v.ImprovementText;
            _verify[0].Value.ForeColor = HealthScore.ColorOf(HealthScore.BandOf(v.Before));
            _verify[1].Value.ForeColor = HealthScore.ColorOf(HealthScore.BandOf(v.After));
            _verify[2].Value.ForeColor = v.Improvement > 0 ? StrapPalette.Emerald : v.Improvement < 0 ? StrapPalette.Coral : StrapPalette.Text;
            _verifyNote = v.Profile + "  ·  " + v.Validated + "/" + v.Expected + " verified" + (v.RestartNeeded ? "  ·  restart pending" : string.Empty);
        }

        Tips.SetToolTip(_lblVerifyNote, v == null ? _verifyNote : v.Describe() + ". Readiness " + v.ReadinessBefore + " → " + v.ReadinessAfter + ". " +
                                                                 v.AtUtc.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture) + ".");
        LayoutPage();
    }

    private bool _busy;

    public void SetBusy(bool busy)
    {
        _busy = busy;
        _btnApply.Enabled = !busy;
        _btnValidate.Enabled = !busy;
        if (busy) _btnRestore.Enabled = false;
        _segProfile.Enabled = !busy;
    }

    protected override void LayoutPage()
    {
        if (_lblVerifyNote == null) return; // During construction.

        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int half = (width - gap) / 2;
            int left = (width - gap) * 580 / 940;

            int y = 0;
            _gpuCard.SetBounds(0, y, half, S(RowAHeight));
            _configCard.SetBounds(half + gap, y, width - half - gap, S(RowAHeight));
            y += S(RowAHeight) + gap;
            _profileCard.SetBounds(0, y, width, S(RowBHeight));
            y += S(RowBHeight) + gap;
            _backupCard.SetBounds(0, y, left, S(RowCHeight));
            _verifyCard.SetBounds(left + gap, y, width - left - gap, S(RowCHeight));

            LayoutRows(_gpuCard, _gpuRows, 22, 0.34);
            LayoutRows(_configCard, _configRows, 22, 0.40);

            // Profiles: the choice bar in the title row; settings in three columns on the left,
            // expected impact and the actions on the right.
            int segWidth = Math.Min(_segProfile.PreferredContentWidth(), S(470));
            _segProfile.SetBounds(_profileCard.Width - S(16) - segWidth, S(12), segWidth, S(30));
            int top = _profileCard.ContentTop - S(4);
            int checksWidth = (int)((_profileCard.Width - S(32)) * 0.62);
            _lblSummary.SetBounds(S(16), top, checksWidth, StrapFonts.Small.Height + S(4));
            Fit(_lblSummary, _summaryText);

            // v2.8: ten settings, filled column by column (4, 4, 2), so the third column stays clear of the buttons.
            int columnWidth = checksWidth / 3;
            int rowsPerColumn = (int)Math.Ceiling(_checks.Count / 3.0);
            int checkTop = top + S(22);
            int pitch = Math.Min(S(28), (_profileCard.Height - S(10) - checkTop) / Math.Max(1, rowsPerColumn));
            int i = 0;
            foreach (StrapCheckBox check in _checks.Values)
            {
                int column = i / rowsPerColumn, row = i % rowsPerColumn;
                check.SetBounds(S(16) + column * columnWidth, checkTop + row * pitch, columnWidth - S(8), Math.Min(S(24), pitch - S(1)));
                i++;
            }

            int rightLeft = S(16) + checksWidth + S(16);
            int rightWidth = _profileCard.Width - rightLeft - S(16);
            for (int k = 0; k < _impact.Length; k++)
            {
                int h = k == 0 ? StrapFonts.BodySemibold.Height + S(6) : StrapFonts.Small.Height + S(5);
                int ky = k == 0 ? top : top + S(26) + (k - 1) * S(22);
                _impact[k].SetBounds(rightLeft, ky, rightWidth, h);
                Fit(_impact[k], _impactText[k]);
            }

            int buttonsTop = _profileCard.Height - S(14) - S(32);
            int applyWidth = S(190), validateWidth = S(100), restoreWidth = S(160);
            _btnApply.SetBounds(_profileCard.Width - S(16) - applyWidth, buttonsTop, applyWidth, S(32));
            _btnValidate.SetBounds(_btnApply.Left - S(10) - validateWidth, buttonsTop, validateWidth, S(32));
            _btnRestore.SetBounds(_btnValidate.Left - S(10) - restoreWidth, buttonsTop, restoreWidth, S(32));

            // Backup & Restore Health: the export button in the title row.
            int exportWidth = S(170);
            _btnExport.SetBounds(_backupCard.Width - S(16) - exportWidth, S(8), exportWidth, S(30));
            LayoutRows(_backupCard, _backupRows, 27, 0.42, _backupCard.ContentTop + S(4));

            // Verification: three tiles and a note.
            int vInner = _verifyCard.Width - S(32);
            int vTile = vInner / _verify.Length;
            int vTop = _verifyCard.ContentTop + S(4);
            int capH = StrapFonts.Small.Height + S(2);
            int valH = StrapFonts.Value.Height + S(4);
            for (int k = 0; k < _verify.Length; k++)
            {
                int x = S(16) + k * vTile;
                _verify[k].Caption.SetBounds(x, vTop, vTile - S(6), capH);
                Fit(_verify[k].Caption, VerifyCaptions[k]);
                _verify[k].Value.SetBounds(x, vTop + capH, vTile - S(6), valH);
                Fit(_verify[k].Value, _verifyText[k]);
            }

            _lblVerifyNote.SetBounds(S(16), vTop + capH + valH + S(8), vInner, StrapFonts.Small.Height + S(4));
            Fit(_lblVerifyNote, _verifyNote);
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }
}
