// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// v2.8 "Intelligence" page (Windows &amp; Gaming > Intelligence): the Performance Intelligence
/// dashboard. One view over the existing scores (Gaming Performance, Readiness), the new limiter
/// detection and FPS diagnostics, latency quality, the actionable recommendations (one-click fixes
/// with status and validation) and the Verification History. Display only: Form1 feeds it the
/// GamingReport every analysis produces and handles every action.
/// </summary>
public sealed class PerformanceIntelligenceControl : GamingDashboardBase
{
    private const int RowAHeight = 132;
    private const int RowBHeight = 212;
    private const int RowCHeight = 232;
    private const int RecommendationRows = 5;
    private const int HistoryRows = 5;

    private static readonly string[] TileCaptions = { "Performance Score", "Readiness", "Likely Limiter", "Latency Quality", "FPS Potential", "Confidence" };
    private static readonly bool[] TextTile = { false, false, true, true, false, true };

    private readonly StrapCard _summaryCard;
    private readonly StrapCard _limiterCard;
    private readonly StrapCard _fpsCard;
    private readonly StrapCard _recsCard;
    private readonly StrapCard _historyCard;

    private readonly (Label Caption, Label Value)[] _tiles;
    private readonly string[] _tileText;
    private readonly Label _lblNote;
    private string _note = "Measuring…";
    private readonly StrapButton _btnRecheck;
    private readonly StrapButton _btnFixAll;
    private readonly Row[] _limiterRows;
    private readonly Row[] _fpsRows;
    private readonly Row[] _historyRows;

    private readonly (Label Dot, Label Title, Label Status, Label Gain, StrapButton Fix)[] _recs = new (Label, Label, Label, Label, StrapButton)[RecommendationRows];
    private readonly string[] _recTitles = new string[RecommendationRows];
    private readonly string[] _recStatus = new string[RecommendationRows];
    private readonly string[] _recGains = new string[RecommendationRows];
    private readonly string?[] _recIds = new string?[RecommendationRows];
    private bool _busy;

    public event EventHandler? RecheckRequested;
    public event EventHandler<string>? FixRequested;
    public event EventHandler? FixAllRequested;

    public PerformanceIntelligenceControl()
    {
        _summaryCard = AddCard("Performance Intelligence", "Understand, improve and verify performance. Windows-side measurements only");
        _limiterCard = AddCard("Performance Limiter Detection", "The likely bottleneck, its cause and what to do");
        _fpsCard = AddCard("FPS Diagnostics", "Estimated from CPU, GPU, memory and display state");
        _recsCard = AddCard("Recommendations", "One-click fixes: backed up, verified, restorable");
        _historyCard = AddCard("Verification History", "Every measured change, newest first");

        _tiles = new (Label, Label)[TileCaptions.Length];
        _tileText = new string[TileCaptions.Length];
        for (int i = 0; i < TileCaptions.Length; i++)
        {
            _tiles[i] = (NewLabel(TileCaptions[i], StrapFonts.Small, "muted"), NewLabel("--", TextTile[i] ? StrapFonts.CardTitle : StrapFonts.Value, "dynamic"));
            _tiles[i].Value.Name = "lblIntelTile" + i;
            _tileText[i] = "--";
            _summaryCard.Controls.Add(_tiles[i].Caption);
            _summaryCard.Controls.Add(_tiles[i].Value);
        }

        Tips.SetToolTip(_tiles[0].Value, "The Gaming Performance Score (the same checks and weights as the Gaming Performance page).");
        Tips.SetToolTip(_tiles[1].Value, "Gaming Readiness: whether the PC is ready to play right now.");
        Tips.SetToolTip(_tiles[4].Value, "How much headroom the CPU and GPU leave, with frame stability and memory. An estimate: " + AppBrand.Name + " never reads Roblox's frames.");

        _lblNote = NewLabel(_note, StrapFonts.Small, "muted");
        _summaryCard.Controls.Add(_lblNote);

        _btnRecheck = new StrapButton { Name = "btnIntelRecheck", Text = "Re-check", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 0 };
        _btnRecheck.Click += (_, _) => RecheckRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnRecheck, "Reads the GPU, the settings and the load counters again and takes a new sample.");
        _summaryCard.Controls.Add(_btnRecheck);

        _limiterRows = new[] { "Likely Limiter", "Cause", "Confidence", "Measured", "Suggested Action", "Next Step" }.Select(n => AddRow(_limiterCard, n)).ToArray();
        _fpsRows = new[] { "FPS Potential", "FPS Stability", "Limiting Factors", "System Impact", "Display", "Confidence" }.Select(n => AddRow(_fpsCard, n)).ToArray();
        _historyRows = Enumerable.Range(0, HistoryRows).Select(_ => AddRow(_historyCard, string.Empty)).ToArray();

        _btnFixAll = new StrapButton { Name = "btnIntelFixAll", Text = "Fix All Supported", Kind = StrapButton.ButtonKind.Primary, TabIndex = 10 };
        _btnFixAll.Click += (_, _) => FixAllRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnFixAll, "Apply Supported Gaming Settings: every one-click Windows fix below in one run (one Administrator prompt at most). Backed up first, measured before and after.");
        _recsCard.Controls.Add(_btnFixAll);

        for (int i = 0; i < RecommendationRows; i++)
        {
            var fix = new StrapButton { Name = "btnIntelFix" + i, Text = "Apply Fix", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 11 + i, Visible = false };
            int index = i;
            fix.Click += (_, _) =>
            {
                if (_recIds[index] is string id) FixRequested?.Invoke(this, id);
            };
            _recs[i] = (NewLabel("●", StrapFonts.Small, "dynamic"), NewLabel(string.Empty, StrapFonts.Body, "text"), NewLabel(string.Empty, StrapFonts.Small, "muted"),
                NewLabel(string.Empty, StrapFonts.BodySemibold, "dynamic"), fix);
            _recs[i].Gain.TextAlign = ContentAlignment.MiddleRight;
            _recTitles[i] = _recStatus[i] = _recGains[i] = string.Empty;
            _recsCard.Controls.Add(_recs[i].Dot);
            _recsCard.Controls.Add(_recs[i].Title);
            _recsCard.Controls.Add(_recs[i].Status);
            _recsCard.Controls.Add(_recs[i].Gain);
            _recsCard.Controls.Add(fix);
        }

        LayoutPage();
    }

    /// <summary>Shows a report (UI thread).</summary>
    public void ShowReport(GamingReport report, IReadOnlyList<ActionableRecommendation> recommendations, IReadOnlyList<GamingVerificationRecord> history)
    {
        if (IsDisposed) return;
        bool sampled = report.TakenUtc != DateTime.MinValue;
        PerformanceInsight insight = report.Insight;
        LimiterAnalysis limiter = insight.Limiter;
        FpsDiagnostics fps = insight.Fps;
        bool measured = limiter.Limiter != PerformanceLimiter.Measuring;

        SetTile(0, sampled ? report.Score.ToString(CultureInfo.InvariantCulture) : "--", sampled ? HealthScore.ColorOf(report.Band) : StrapPalette.Muted);
        SetTile(1, sampled ? report.Readiness.ToString(CultureInfo.InvariantCulture) : "--", sampled ? HealthScore.ColorOf(report.ReadinessBand) : StrapPalette.Muted);
        SetTile(2, measured ? limiter.Name : "Measuring…", !measured ? StrapPalette.Muted : LimiterColor(limiter.Limiter));
        LatencyAnalysis l = report.Latency;
        SetTile(3, l.AveragePingMs != null ? l.ConnectionQuality : l.InGame ? l.ConnectionQuality : "Not in game", l.Level == HealthLevel.NotApplicable ? StrapPalette.Muted : LevelColor(l.Level));
        SetTile(4, measured && fps.Potential > 0 ? fps.Potential.ToString(CultureInfo.InvariantCulture) : "--", measured ? HealthScore.ColorOf(HealthScore.BandOf(fps.Potential)) : StrapPalette.Muted);
        SetTile(5, measured ? limiter.ConfidenceText : "--", !measured ? StrapPalette.Muted : limiter.ConfidencePercent >= 75 ? StrapPalette.Emerald : limiter.ConfidencePercent >= 50 ? StrapPalette.Blue : StrapPalette.Amber);
        Tips.SetToolTip(_tiles[2].Value, measured ? limiter.Name + ": " + limiter.Cause : "Collecting samples.");
        Tips.SetToolTip(_tiles[3].Value, l.AveragePingMs is int ms ? ms + " ms average, jitter " + l.JitterMs + " ms, " + l.LossPercent + "% lost." : "Measured while you are in a game.");
        Tips.SetToolTip(_tiles[5].Value, "Confidence " + limiter.ConfidencePercent + "%: " + insight.Samples + " samples" + (insight.InGame ? ", game running" : ", no game running") +
                                         (insight.GpuLoad == null ? ", GPU load not reported by Windows" : string.Empty) + ".");

        GamingVerificationRecord? last = history.FirstOrDefault();
        _note = !sampled ? "Measuring…"
            : HealthScore.BandName(report.Band) + " performance  ·  " + (insight.InGame ? "game running" : "no game running") +
              (last != null ? "  ·  last change " + last.Before + " → " + last.After + " (" + last.ImprovementText + ")" : string.Empty) +
              (report.Restore.Compromised ? "  ·  ⚠ restore capability compromised" : string.Empty);
        _lblNote.ForeColor = report.Restore.Compromised ? StrapPalette.Coral : StrapPalette.Muted;
        Tips.SetToolTip(_lblNote, _note);

        // Limiter.
        SetRow(_limiterRows[0], measured ? limiter.Name + (insight.InGame ? string.Empty : "  ·  idle reading") : "Measuring…",
            measured ? LimiterColor(limiter.Limiter) : StrapPalette.Muted, limiter.Cause);
        SetRow(_limiterRows[1], limiter.Cause, null, limiter.Cause);
        SetRow(_limiterRows[2], measured ? limiter.ConfidenceText + " · " + limiter.ConfidencePercent + "%" : "--", measured ? null : StrapPalette.Muted,
            "Based on " + insight.Samples + " samples" + (insight.InGame ? " while a game runs." : "; start a game for an in-game reading."));
        string measuredText = "CPU " + Pct(insight.CpuLoad) + " · core " + Pct(insight.BusiestCore) + " · GPU " + Pct(insight.GpuLoad);
        SetRow(_limiterRows[3], measured ? measuredText : "--", measured ? null : StrapPalette.Muted, string.Join("\n", limiter.Evidence));
        SetRow(_limiterRows[4], limiter.Actions.Count > 0 ? limiter.Actions[0] : "--", limiter.Actions.Count > 0 ? null : StrapPalette.Muted, string.Join("\n", limiter.Actions));
        SetRow(_limiterRows[5], limiter.Actions.Count > 1 ? limiter.Actions[1] : measured ? "--" : "--", StrapPalette.Muted, string.Join("\n", limiter.Actions));

        // FPS Diagnostics.
        SetRow(_fpsRows[0], measured && fps.Potential > 0 ? fps.Potential + " / 100  ·  " + fps.PotentialText : fps.PotentialText,
            measured && fps.Potential > 0 ? HealthScore.ColorOf(HealthScore.BandOf(fps.Potential)) : StrapPalette.Muted,
            "Headroom of the busiest of CPU and GPU (70%), frame stability (30%), minus memory pressure.");
        SetRow(_fpsRows[1], sampled ? fps.Stability + " / 100" + (report.FrameFactors.Count > 0 ? "  ·  " + report.FrameFactors.Count + " spike factor" + (report.FrameFactors.Count == 1 ? "" : "s") : "  ·  steady") : "--",
            sampled ? HealthScore.ColorOf(HealthScore.BandOf(fps.Stability)) : StrapPalette.Muted, report.FrameFactors.Count == 0 ? "No frame-time spike factor found." : string.Join("\n", report.FrameFactors));
        SetRow(_fpsRows[2], fps.LimitingFactors.Count == 0 ? (measured ? "None" : "--") : string.Join(", ", fps.LimitingFactors),
            fps.LimitingFactors.Count == 0 ? (measured ? StrapPalette.Emerald : StrapPalette.Muted) : StrapPalette.Amber, string.Join("\n", fps.LimitingFactors));
        SetRow(_fpsRows[3], sampled ? fps.SystemImpactText : "--", !sampled ? StrapPalette.Muted : fps.SystemImpactPoints == 0 ? StrapPalette.Emerald : fps.SystemImpactPoints <= 8 ? StrapPalette.Text : StrapPalette.Amber,
            "The Gaming Performance points that Windows settings, background load and memory cost right now.");
        SetRow(_fpsRows[4], fps.Display?.Text ?? "Unknown", fps.Display == null ? StrapPalette.Muted : null, "The primary display's current resolution and refresh rate.");
        SetRow(_fpsRows[5], measured ? PerformanceIntelligence.ConfidenceText(fps.ConfidencePercent) + " · " + fps.ConfidencePercent + "%" : "--", measured ? null : StrapPalette.Muted);

        // Recommendations.
        for (int i = 0; i < RecommendationRows; i++)
        {
            ActionableRecommendation? a = i < recommendations.Count ? recommendations[i] : null;
            MaintenanceRecommendation? r = a?.Recommendation;
            _recIds[i] = a?.Fix != null ? r!.Id : null;
            _recs[i].Dot.Text = r == null ? string.Empty : "●";
            _recs[i].Dot.ForeColor = r?.Id == "gaming-all-good" ? StrapPalette.Emerald : r?.Color ?? StrapPalette.Muted;
            _recTitles[i] = r == null ? string.Empty : r.Title;
            _recStatus[i] = a == null ? string.Empty : (a.Fix?.Subsystem ?? r!.Area) + " · " + a.Status;
            _recGains[i] = r?.GainText ?? string.Empty;
            _recs[i].Gain.ForeColor = StrapPalette.Emerald;
            _recs[i].Fix.Visible = a?.Fix != null;
            _recs[i].Fix.Enabled = !_busy;
            _recs[i].Fix.Text = a?.Fix?.NeedsAdmin == true ? "Fix (Admin)" : "Apply Fix";
            Tips.SetToolTip(_recs[i].Title, a?.Explain() ?? string.Empty);
            Tips.SetToolTip(_recs[i].Status, a == null ? string.Empty : "Validation: " + a.Validation);
            Tips.SetToolTip(_recs[i].Fix, a?.Fix == null ? string.Empty : a.Fix.Explanation + "\n" + a.Fix.AccessText + ". Backed up first, read back after, restorable with Restore Originals.");
        }

        int fixable = recommendations.Count(a => a.Fix is { Kind: FixKind.WindowsSetting });
        _btnFixAll.Enabled = !_busy && fixable > 0;
        _recsCard.Subtitle = recommendations.Count > RecommendationRows
            ? "Top " + RecommendationRows + " of " + recommendations.Count + " · one-click fixes, verified"
            : "One-click fixes: backed up, verified, restorable";

        // Verification History.
        for (int i = 0; i < HistoryRows; i++)
        {
            GamingVerificationRecord? v = i < history.Count ? history[i] : null;
            _historyRows[i].NameText = v == null ? (i == 0 ? "No changes measured yet" : string.Empty) : v.Profile;
            Tips.SetToolTip(_historyRows[i].Name, v == null ? string.Empty : v.Kind + ": " + v.Profile);
            if (v == null)
            {
                SetRow(_historyRows[i], string.Empty, StrapPalette.Muted);
                continue;
            }

            SetRow(_historyRows[i], v.Before + " → " + v.After + "  " + v.ImprovementText,
                v.Improvement > 0 ? StrapPalette.Emerald : v.Improvement < 0 ? StrapPalette.Coral : StrapPalette.Text,
                v.Kind + "  ·  " + v.AtUtc.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture) + "\nGaming Performance " + v.Before + " → " + v.After + " (" + v.ImprovementText + ")" +
                "\nReadiness " + v.ReadinessBefore + " → " + v.ReadinessAfter + " (" + v.ReadinessImprovementText + ")\n" + v.Validated + " of " + v.Expected + " settings verified" +
                (v.RestartNeeded ? ", restart for the full effect" : string.Empty));
        }

        LayoutPage();
    }

    private static string Pct(int? value) => value is int v ? v + "%" : "n/a";

    private static Color LimiterColor(PerformanceLimiter limiter) => limiter switch
    {
        PerformanceLimiter.Balanced => StrapPalette.Emerald,
        PerformanceLimiter.EngineLimited => StrapPalette.Blue,
        PerformanceLimiter.Measuring => StrapPalette.Muted,
        _ => StrapPalette.Amber
    };

    public void SetBusy(bool busy)
    {
        _busy = busy;
        _btnRecheck.Enabled = !busy;
        _btnFixAll.Enabled = !busy;
        foreach (var r in _recs) r.Fix.Enabled = !busy;
    }

    private void SetTile(int index, string text, Color color)
    {
        _tileText[index] = text;
        _tiles[index].Value.ForeColor = color;
    }

    protected override void LayoutPage()
    {
        if (_historyRows == null) return; // During construction.

        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int half = (width - gap) / 2;
            int left = (width - gap) * 580 / 940;

            int y = 0;
            _summaryCard.SetBounds(0, y, width, S(RowAHeight));
            y += S(RowAHeight) + gap;
            _limiterCard.SetBounds(0, y, half, S(RowBHeight));
            _fpsCard.SetBounds(half + gap, y, width - half - gap, S(RowBHeight));
            y += S(RowBHeight) + gap;
            _recsCard.SetBounds(0, y, left, S(RowCHeight));
            _historyCard.SetBounds(left + gap, y, width - left - gap, S(RowCHeight));

            // Summary: the button in the title row, six tiles, one note line.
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

            LayoutRows(_limiterCard, _limiterRows, 25, 0.34);
            LayoutRows(_fpsCard, _fpsRows, 25, 0.36);
            LayoutRows(_historyCard, _historyRows, 30, 0.50);

            // Recommendations: Fix All in the title row; each row: dot, title, subsystem · status, gain, fix button.
            int fixAllWidth = Math.Max(S(150), TextRenderer.MeasureText(_btnFixAll.Text, _btnFixAll.Font).Width + S(28));
            _btnFixAll.SetBounds(_recsCard.Width - S(16) - fixAllWidth, S(12), fixAllWidth, S(30));
            int recTop = _recsCard.ContentTop - S(2);
            int fixWidth = Math.Max(S(92), TextRenderer.MeasureText("Fix (Admin)", StrapFonts.BodySemibold).Width + S(24));
            int gainWidth = S(54), statusWidth = S(116);
            for (int i = 0; i < RecommendationRows; i++)
            {
                int ry = recTop + i * S(34);
                _recs[i].Dot.SetBounds(S(14), ry, S(16), S(30));
                _recs[i].Fix.SetBounds(_recsCard.Width - S(14) - fixWidth, ry + S(2), fixWidth, S(26));
                _recs[i].Gain.SetBounds(_recs[i].Fix.Left - S(6) - gainWidth, ry, gainWidth, S(30));
                _recs[i].Status.SetBounds(_recs[i].Gain.Left - S(6) - statusWidth, ry, statusWidth, S(30));
                int titleLeft = S(32);
                _recs[i].Title.SetBounds(titleLeft, ry, _recs[i].Status.Left - titleLeft - S(6), S(30));
                Fit(_recs[i].Title, _recTitles[i]);
                Fit(_recs[i].Status, _recStatus[i]);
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

/// <summary>v2.8: one Roblox client's graphics preference (the path is never shown).</summary>
public sealed record GraphicsClientState(string Kind, GraphicsPreference Preference, bool HasEntry);

/// <summary>v2.8: the Graphics Preference Manager's view: adapters, current and recommended assignment.</summary>
public sealed record GraphicsPreferenceStatus(
    string Detected,
    string Integrated,
    string Dedicated,
    string Current,
    GraphicsPreference Recommended,
    string Status,
    HealthLevel Level,
    IReadOnlyList<GraphicsClientState> Clients,
    int BackedUp)
{
    public static readonly GraphicsPreferenceStatus Empty = new("Checking…", "--", "--", "--", GraphicsPreference.NotSet, "Checking…", HealthLevel.NotApplicable,
        Array.Empty<GraphicsClientState>(), 0);

    public string RecommendedText => Recommended == GraphicsPreference.HighPerformance ? "High performance (dedicated GPU)" : "System default (one GPU)";

    /// <summary>"NVIDIA GeForce GTX 1650 Ti", not "NVIDIA NVIDIA GeForce…": the vendor only when the model lacks it.</summary>
    private static string AdapterName(GpuAdapterInfo a) =>
        a.Model.Contains(a.VendorName, StringComparison.OrdinalIgnoreCase) ? a.Model : a.VendorName + " " + a.Model;

    /// <summary>Reads the assignment of every managed Roblox client (registry reads only). Never throws.</summary>
    public static GraphicsPreferenceStatus Read(GpuReport gpu, int backedUp)
    {
        try
        {
            GpuAdapterInfo? integrated = gpu.Adapters.FirstOrDefault(a => a.Integrated);
            GpuAdapterInfo? dedicated = gpu.Adapters.Where(a => !a.Integrated).OrderByDescending(a => a.DedicatedVideoBytes).FirstOrDefault();
            string detected = gpu.TakenUtc == DateTime.MinValue ? "Checking…"
                : gpu.Adapters.Count == 0 ? "Unknown (no adapter reported)"
                : gpu.Hybrid ? "Integrated + dedicated (hybrid)"
                : dedicated != null ? "Dedicated GPU only"
                : "Integrated GPU only";

            var clients = new List<GraphicsClientState>();
            using (Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(WindowsOptimizer.UserGpuPreferencesKey))
            {
                foreach ((string kind, string path) in WindowsOptimizer.RobloxGraphicsTargets())
                {
                    string? raw = key?.GetValue(path) as string;
                    clients.Add(new GraphicsClientState(kind, GpuDetector.ParsePreference(raw), raw != null));
                }
            }

            GraphicsPreference recommended = gpu.Hybrid ? GraphicsPreference.HighPerformance : GraphicsPreference.NotSet;
            string current = clients.Count == 0 ? "Roblox not installed"
                : clients.All(c => !c.HasEntry) ? "Not configured (Windows decides)"
                : clients.Select(c => c.Preference).Distinct().Count() == 1 ? GpuDetector.PreferenceName(clients[0].Preference)
                : "Mixed (see Clients)";

            (string status, HealthLevel level) = clients.Count == 0 ? ("Roblox not installed", HealthLevel.NotApplicable)
                : !gpu.Hybrid ? ("OK · one GPU, Roblox always uses it", HealthLevel.Good)
                : clients.All(c => c.Preference == GraphicsPreference.HighPerformance) ? ("Optimal · Roblox uses the dedicated GPU", HealthLevel.Good)
                : clients.Any(c => c.Preference == GraphicsPreference.PowerSaving) ? ("Roblox is set to the integrated GPU", HealthLevel.Critical)
                : ("Windows may pick the integrated GPU", HealthLevel.Warning);

            return new GraphicsPreferenceStatus(detected,
                integrated == null ? "None" : AdapterName(integrated),
                dedicated == null ? "None" : AdapterName(dedicated) +
                                             (dedicated.DedicatedVideoBytes > 0 ? "  ·  " + SystemMonitor.FormatBytes(dedicated.DedicatedVideoBytes) : string.Empty),
                current, recommended, status, level, clients, backedUp);
        }
        catch
        {
            return Empty;
        }
    }
}

/// <summary>
/// v2.8 "Graphics" page (Windows &amp; Gaming > Graphics): the Graphics Preference Manager (which GPU
/// Roblox runs on) and the GPU optimizations, each backed up, validated and restorable through
/// WindowsOptimizer, with the last before / after verification of a GPU change. Display only.
/// </summary>
public sealed class GraphicsPreferenceControl : GamingDashboardBase
{
    private const int RowAHeight = 222;
    private const int RowBHeight = 210;
    private const int RowCHeight = 144;

    public static readonly WinTweak[] GpuSettings = { WinTweak.Hags, WinTweak.WindowedOptimizations, WinTweak.VariableRefreshRate, WinTweak.Mmcss, WinTweak.GameDvr };
    private static readonly string[] VerifyCaptions = { "Before", "After", "Improvement" };

    private readonly StrapCard _prefCard;
    private readonly StrapCard _gpuCard;
    private readonly StrapCard _clientsCard;
    private readonly StrapCard _verifyCard;

    private readonly Row[] _prefRows;
    private readonly Row[] _clientRows;
    private readonly StrapButton _btnHigh;
    private readonly StrapButton _btnDefault;
    private readonly StrapButton _btnValidate;
    private readonly StrapButton _btnRestore;

    private readonly (Label Name, Label State, Label Access, StrapButton Apply)[] _settings;
    private readonly string[] _settingState;
    private readonly string[] _settingAccess;

    private readonly (Label Caption, Label Value)[] _verify;
    private readonly string[] _verifyText = { "--", "--", "--" };
    private readonly Label _lblVerifyNote;
    private string _verifyNote = "Apply a change: the score is measured before and after.";
    private bool _busy;

    public event EventHandler? ApplyHighPerformanceRequested;
    public event EventHandler? ApplySystemDefaultRequested;
    public event EventHandler? ValidateRequested;
    public event EventHandler? RestoreRequested;
    public event EventHandler<WinTweak>? EnableSettingRequested;

    public GraphicsPreferenceControl()
    {
        _prefCard = AddCard("Graphics Preference Manager", "Which GPU Windows runs Roblox on (Settings > Display > Graphics)");
        _gpuCard = AddCard("GPU Optimizations", "Supported Windows GPU settings: backed up, validated, restorable. No driver changes");
        _clientsCard = AddCard("Roblox Clients", string.Empty);
        _verifyCard = AddCard("GPU Change Verification", string.Empty);

        _prefRows = new[] { "Detected GPUs", "Integrated GPU", "Dedicated GPU", "Current Assignment", "Recommended", "Status" }.Select(n => AddRow(_prefCard, n)).ToArray();
        _clientRows = new[] { AppBrand.Name + " client", "Roblox (stock)", "Saved originals" }.Select(n => AddRow(_clientsCard, n)).ToArray();

        _btnHigh = new StrapButton { Name = "btnGfxHighPerformance", Text = "Apply High Performance", TabIndex = 0 };
        _btnHigh.Click += (_, _) => ApplyHighPerformanceRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnHigh, "Assigns Roblox (" + AppBrand.Name + "'s client and the stock client) to the dedicated GPU. Saved first, read back after; no Administrator prompt.");
        _btnDefault = new StrapButton { Name = "btnGfxSystemDefault", Text = "Apply System Default", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 1 };
        _btnDefault.Click += (_, _) => ApplySystemDefaultRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnDefault, "Sets Roblox to Windows' \"Let Windows decide\". Saved first, read back after.");
        _btnValidate = new StrapButton { Name = "btnGfxValidate", Text = "Validate Assignment", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 2 };
        _btnValidate.Click += (_, _) => ValidateRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnValidate, "Reads the assignment of every Roblox client and the backup back. Changes nothing.");
        _btnRestore = new StrapButton { Name = "btnGfxRestore", Text = "Restore Original Assignment", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 3 };
        _btnRestore.Click += (_, _) => RestoreRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnRestore, "Puts the graphics preference Roblox had before " + AppBrand.Name + " changed it back (from the backup).");
        foreach (StrapButton b in new[] { _btnHigh, _btnDefault, _btnValidate, _btnRestore }) _prefCard.Controls.Add(b);

        _settings = new (Label, Label, Label, StrapButton)[GpuSettings.Length];
        _settingState = new string[GpuSettings.Length];
        _settingAccess = new string[GpuSettings.Length];
        for (int i = 0; i < GpuSettings.Length; i++)
        {
            WinTweak tweak = GpuSettings[i];
            WinTweakInfo info = WindowsOptimizer.Info(tweak);
            var apply = new StrapButton { Name = "btnGfxEnable" + tweak, Text = "Turn On", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 10 + i };
            apply.Click += (_, _) => EnableSettingRequested?.Invoke(this, tweak);
            _settings[i] = (NewLabel(info.Title, StrapFonts.Body, "text"), NewLabel("Checking…", StrapFonts.BodySemibold, "dynamic"), NewLabel(string.Empty, StrapFonts.Small, "muted"), apply);
            _settingState[i] = "Checking…";
            _settingAccess[i] = string.Empty;
            Tips.SetToolTip(_settings[i].Name, info.Title + "\n" + info.Change + "\n" + info.What);
            Tips.SetToolTip(apply, "Turns " + GamingProfiles.ShortTitle(tweak).ToLowerInvariant() + " on alone (nothing else changes). Backed up first, read back after, measured before and after.");
            _gpuCard.Controls.Add(_settings[i].Name);
            _gpuCard.Controls.Add(_settings[i].State);
            _gpuCard.Controls.Add(_settings[i].Access);
            _gpuCard.Controls.Add(apply);
        }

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

    public void ShowStatus(GraphicsPreferenceStatus status, IReadOnlyList<WinTweakStatus> settings)
    {
        if (IsDisposed) return;
        SetRow(_prefRows[0], status.Detected);
        SetRow(_prefRows[1], status.Integrated, status.Integrated == "None" ? StrapPalette.Muted : null);
        SetRow(_prefRows[2], status.Dedicated, status.Dedicated == "None" ? StrapPalette.Muted : null);
        SetRow(_prefRows[3], status.Current, status.Level == HealthLevel.NotApplicable ? StrapPalette.Muted : null);
        SetRow(_prefRows[4], status.RecommendedText);
        SetRow(_prefRows[5], status.Status, LevelColor(status.Level));

        for (int i = 0; i < 2; i++)
        {
            GraphicsClientState? c = status.Clients.FirstOrDefault(x => x.Kind == (i == 0 ? AppBrand.Name + " client" : "Roblox (stock)"));
            SetRow(_clientRows[i], c == null ? (i == 0 ? "Prepared at the next launch" : "Not installed") : c.HasEntry ? GpuDetector.PreferenceName(c.Preference) : "Not configured",
                c == null ? StrapPalette.Muted : c.Preference == GraphicsPreference.HighPerformance ? StrapPalette.Emerald : null);
        }

        SetRow(_clientRows[2], status.BackedUp > 0 ? status.BackedUp + " saved · restorable" : "Nothing changed yet", status.BackedUp > 0 ? StrapPalette.Emerald : StrapPalette.Muted,
            "The originals are saved in StrapData\\" + WindowsOptimizer.BackupFileName + " (no user name or path in clear) before any change.");

        bool installed = status.Clients.Count > 0;
        _btnHigh.Enabled = !_busy && installed;
        _btnDefault.Enabled = !_busy && installed;
        _btnValidate.Enabled = !_busy;
        _btnRestore.Enabled = !_busy && status.BackedUp > 0;

        for (int i = 0; i < GpuSettings.Length; i++)
        {
            WinTweakStatus? s = settings.FirstOrDefault(x => x.Id == GpuSettings[i]);
            string now = s == null ? "Checking…" : !s.Available ? "Not available" : s.Optimized ? "On" : "Off";
            _settingState[i] = now;
            _settings[i].State.ForeColor = s == null || !s.Available ? StrapPalette.Muted : s.Optimized ? StrapPalette.Emerald : StrapPalette.Amber;
            _settingAccess[i] = GpuSettings[i] is WinTweak.Hags or WinTweak.Mmcss ? "Admin" + (GpuSettings[i] == WinTweak.Hags ? " · restart" : string.Empty) : "No prompt";
            _settings[i].Apply.Enabled = !_busy && s is { Available: true, Optimized: false };
            _settings[i].Apply.Text = s is { Optimized: true } ? "On" : "Turn On";
            Tips.SetToolTip(_settings[i].State, s == null ? string.Empty : s.Now);
        }

        LayoutPage();
    }

    public void ShowVerification(GamingVerificationRecord? v)
    {
        if (v == null)
        {
            _verifyText[0] = _verifyText[1] = _verifyText[2] = "--";
            foreach (var t in _verify) t.Value.ForeColor = StrapPalette.Muted;
            _verifyNote = "Apply a change: the score is measured before and after.";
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

        Tips.SetToolTip(_lblVerifyNote, v == null ? _verifyNote : v.Describe() + ". Readiness " + v.ReadinessBefore + " → " + v.ReadinessAfter + ".");
        LayoutPage();
    }

    public void SetBusy(bool busy)
    {
        _busy = busy;
        foreach (StrapButton b in new[] { _btnHigh, _btnDefault, _btnValidate, _btnRestore }) b.Enabled = !busy;
        foreach (var s in _settings) s.Apply.Enabled = !busy && s.Apply.Text == "Turn On" && _settingState[Array.IndexOf(_settings, s)] == "Off";
    }

    protected override void LayoutPage()
    {
        if (_lblVerifyNote == null) return; // During construction.

        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int left = (width - gap) * 580 / 940;

            int y = 0;
            _prefCard.SetBounds(0, y, width, S(RowAHeight));
            y += S(RowAHeight) + gap;
            _gpuCard.SetBounds(0, y, width, S(RowBHeight));
            y += S(RowBHeight) + gap;
            _clientsCard.SetBounds(0, y, left, S(RowCHeight));
            _verifyCard.SetBounds(left + gap, y, width - left - gap, S(RowCHeight));

            // Preference: rows on the left, the four actions stacked on the right.
            int buttonWidth = new[] { _btnHigh, _btnDefault, _btnValidate, _btnRestore }.Max(b => TextRenderer.MeasureText(b.Text, b.Font).Width) + S(36);
            buttonWidth = Math.Max(S(230), buttonWidth);
            int rowsWidth = _prefCard.Width - buttonWidth - S(48);
            int btnTop = _prefCard.ContentTop - S(4);
            int pitch = S(38);
            StrapButton[] buttons = { _btnHigh, _btnDefault, _btnValidate, _btnRestore };
            for (int i = 0; i < buttons.Length; i++) buttons[i].SetBounds(_prefCard.Width - S(16) - buttonWidth, btnTop + i * pitch, buttonWidth, S(32));

            int prefTop = _prefCard.ContentTop - S(2);
            int nameWidth = (int)(rowsWidth * 0.36);
            for (int i = 0; i < _prefRows.Length; i++)
            {
                int ry = prefTop + i * S(26);
                _prefRows[i].Name.SetBounds(S(14), ry, nameWidth - S(6), S(24));
                Fit(_prefRows[i].Name, _prefRows[i].NameText);
                _prefRows[i].Value.SetBounds(S(14) + nameWidth, ry, rowsWidth - nameWidth, S(24));
                Fit(_prefRows[i].Value, _prefRows[i].ValueText);
            }

            // GPU optimizations: name, state, access, button.
            int applyWidth = S(100), accessWidth = S(120), stateWidth = S(130);
            int gTop = _gpuCard.ContentTop - S(2);
            for (int i = 0; i < _settings.Length; i++)
            {
                int ry = gTop + i * S(28);
                _settings[i].Apply.SetBounds(_gpuCard.Width - S(16) - applyWidth, ry + S(1), applyWidth, S(26));
                _settings[i].Access.SetBounds(_settings[i].Apply.Left - S(10) - accessWidth, ry, accessWidth, S(28));
                _settings[i].State.SetBounds(_settings[i].Access.Left - S(10) - stateWidth, ry, stateWidth, S(28));
                _settings[i].Name.SetBounds(S(14), ry, _settings[i].State.Left - S(24), S(28));
                Fit(_settings[i].Name, WindowsOptimizer.Info(GpuSettings[i]).Title);
                Fit(_settings[i].State, _settingState[i]);
                Fit(_settings[i].Access, _settingAccess[i]);
            }

            LayoutRows(_clientsCard, _clientRows, 28, 0.42, _clientsCard.ContentTop + S(2));

            int vInner = _verifyCard.Width - S(32);
            int vTile = vInner / _verify.Length;
            int vTop = _verifyCard.ContentTop + S(2);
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

            _lblVerifyNote.SetBounds(S(16), vTop + capH + valH + S(6), vInner, StrapFonts.Small.Height + S(4));
            Fit(_lblVerifyNote, _verifyNote);
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }
}

/// <summary>
/// v2.8 "Launch Method" page (Appearance > Launch Method): YTZStrap Enhanced Launch or the Standard
/// Roblox Launch, what each one does, its impact and feature compatibility, validation and the
/// way back to the default. Display only.
/// </summary>
public sealed class LaunchMethodControl : GamingDashboardBase
{
    private const int RowAHeight = 196;
    private const int RowBHeight = 262;
    private const int RowCHeight = 118;

    private readonly StrapCard _methodCard;
    private readonly StrapCard _compatCard;
    private readonly StrapCard _validationCard;
    private readonly StrapCard _restoreCard;

    private readonly StrapSegmented _segMethod;
    private readonly Row[] _methodRows;
    private readonly Row[] _validationRows;
    private readonly Row[] _restoreRows;
    private readonly StrapButton _btnValidate;
    private readonly StrapButton _btnRestore;
    private readonly (Label Feature, Label Enhanced, Label Standard)[] _compat;
    private readonly (Label Feature, Label Enhanced, Label Standard) _compatHeader;
    private bool _loading;

    public event EventHandler<string>? MethodSelected;
    public event EventHandler? ValidateRequested;
    public event EventHandler? RestoreDefaultRequested;

    public LaunchMethodControl()
    {
        _methodCard = AddCard("Launch Method", "Choose how Roblox starts. Changes nothing in Roblox or Windows until the next launch");
        _compatCard = AddCard("Feature Compatibility", "What each method keeps");
        _validationCard = AddCard("Validation", string.Empty);
        _restoreCard = AddCard("Restore", string.Empty);

        _segMethod = new StrapSegmented { Name = "segLaunchMethod", TabIndex = 0 };
        _segMethod.SetItems(new[] { AppBrand.Name + " Enhanced Launch (Recommended)", "Standard Roblox Launch" }, 0);
        _segMethod.SelectedIndexChanged += (_, _) =>
        {
            if (_loading) return;
            MethodSelected?.Invoke(this, _segMethod.SelectedIndex == 1 ? LaunchMethods.Standard : LaunchMethods.Enhanced);
        };
        Tips.SetToolTip(_segMethod, "Enhanced: " + LaunchMethods.Summary(LaunchMethods.Enhanced) + "\nStandard: " + LaunchMethods.Summary(LaunchMethods.Standard));
        _methodCard.Controls.Add(_segMethod);

        _methodRows = new[] { "Current Launch Method", "What It Does", "Impact" }.Select(n => AddRow(_methodCard, n)).ToArray();
        _validationRows = new[] { "Status", "Detail", "Diagnostics" }.Select(n => AddRow(_validationCard, n)).ToArray();
        _restoreRows = new[] { "Saved In", "Backed Up By", "Default" }.Select(n => AddRow(_restoreCard, n)).ToArray();

        _btnValidate = new StrapButton { Name = "btnLaunchValidate", Text = "Validate", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 1 };
        _btnValidate.Click += (_, _) => ValidateRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnValidate, "Checks that the chosen method can start Roblox on this PC. Starts nothing.");
        _btnRestore = new StrapButton { Name = "btnLaunchRestore", Text = "Restore Default", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 2 };
        _btnRestore.Click += (_, _) => RestoreDefaultRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnRestore, "Back to " + LaunchMethods.DisplayName(LaunchMethods.Enhanced) + ", the behavior of every earlier version.");
        _methodCard.Controls.Add(_btnValidate);
        _methodCard.Controls.Add(_btnRestore);

        _compatHeader = (NewLabel("Feature", StrapFonts.Small, "muted"), NewLabel("Enhanced", StrapFonts.Small, "muted"), NewLabel("Standard", StrapFonts.Small, "muted"));
        _compatCard.Controls.Add(_compatHeader.Feature);
        _compatCard.Controls.Add(_compatHeader.Enhanced);
        _compatCard.Controls.Add(_compatHeader.Standard);
        _compat = LaunchMethods.Compatibility.Select(f =>
        {
            var row = (NewLabel(f.Feature, StrapFonts.Body, "text"), NewLabel(f.Enhanced, StrapFonts.BodySemibold, "dynamic"), NewLabel(f.Standard, StrapFonts.BodySemibold, "dynamic"));
            row.Item2.ForeColor = StrapPalette.Emerald;
            row.Item3.ForeColor = f.KeptInStandard ? StrapPalette.Emerald : StrapPalette.Amber;
            _compatCard.Controls.Add(row.Item1);
            _compatCard.Controls.Add(row.Item2);
            _compatCard.Controls.Add(row.Item3);
            return row;
        }).ToArray();

        LayoutPage();
    }

    public void ShowMethod(string method, LaunchMethodValidation validation)
    {
        _loading = true;
        try
        {
            _segMethod.SetSelectedSilently(LaunchMethods.IsStandard(method) ? 1 : 0);
        }
        finally
        {
            _loading = false;
        }

        bool standard = LaunchMethods.IsStandard(method);
        SetRow(_methodRows[0], LaunchMethods.DisplayName(method) + (standard ? string.Empty : "  ·  default"), standard ? StrapPalette.Amber : StrapPalette.Emerald);
        SetRow(_methodRows[1], LaunchMethods.Summary(method));
        SetRow(_methodRows[2], LaunchMethods.Impact(method), standard ? StrapPalette.Amber : StrapPalette.Emerald);
        SetRow(_validationRows[0], validation.Status, LevelColor(validation.Level));
        SetRow(_validationRows[1], validation.Detail);
        SetRow(_validationRows[2], "Included in the diagnostic package", StrapPalette.Muted,
            "Health & Diagnostics > Diagnostics > Export Diagnostic Package includes Launch-Method.txt (no paths).");
        SetRow(_restoreRows[0], "StrapData\\" + StrapSettings.FileName, StrapPalette.Muted);
        SetRow(_restoreRows[1], "Config Backup (Engine & FastFlags)", StrapPalette.Muted, "Config Backup exports every StrapData setting, including the launch method.");
        SetRow(_restoreRows[2], LaunchMethods.DisplayName(LaunchMethods.Enhanced), StrapPalette.Muted);
        _btnRestore.Enabled = standard;
        LayoutPage();
    }

    protected override void LayoutPage()
    {
        if (_compat == null) return; // During construction.

        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int half = (width - gap) / 2;

            int y = 0;
            _methodCard.SetBounds(0, y, width, S(RowAHeight));
            y += S(RowAHeight) + gap;
            _compatCard.SetBounds(0, y, width, S(RowBHeight));
            y += S(RowBHeight) + gap;
            _validationCard.SetBounds(0, y, half, S(RowCHeight));
            _restoreCard.SetBounds(half + gap, y, width - half - gap, S(RowCHeight));

            int segWidth = Math.Min(_segMethod.PreferredContentWidth(), _methodCard.Width - S(32));
            _segMethod.SetBounds(S(16), _methodCard.ContentTop, segWidth, S(32));

            int buttonsTop = _methodCard.Height - S(14) - S(32);
            int restoreWidth = TextRenderer.MeasureText(_btnRestore.Text, _btnRestore.Font).Width + S(36);
            int validateWidth = Math.Max(S(110), TextRenderer.MeasureText(_btnValidate.Text, _btnValidate.Font).Width + S(36));
            _btnRestore.SetBounds(_methodCard.Width - S(16) - restoreWidth, buttonsTop, restoreWidth, S(32));
            _btnValidate.SetBounds(_btnRestore.Left - S(10) - validateWidth, buttonsTop, validateWidth, S(32));

            // Rows below the choice, left of the buttons on the last row.
            int rowsTop = _methodCard.ContentTop + S(40);
            int inner = _methodCard.Width - S(28);
            int nameWidth = (int)(inner * 0.22);
            for (int i = 0; i < _methodRows.Length; i++)
            {
                int ry = rowsTop + i * S(28);
                int valueRight = ry + S(26) > buttonsTop ? _btnValidate.Left - S(12) : S(14) + inner;
                _methodRows[i].Name.SetBounds(S(14), ry, nameWidth - S(6), S(26));
                Fit(_methodRows[i].Name, _methodRows[i].NameText);
                _methodRows[i].Value.SetBounds(S(14) + nameWidth, ry, valueRight - S(14) - nameWidth, S(26));
                Fit(_methodRows[i].Value, _methodRows[i].ValueText);
            }

            // Compatibility table.
            int cInner = _compatCard.Width - S(32);
            int featureWidth = (int)(cInner * 0.42), methodWidth = (cInner - featureWidth) / 2;
            int cTop = _compatCard.ContentTop - S(4);
            void Place((Label Feature, Label Enhanced, Label Standard) row, int ry, int height)
            {
                row.Feature.SetBounds(S(16), ry, featureWidth - S(8), height);
                row.Enhanced.SetBounds(S(16) + featureWidth, ry, methodWidth - S(8), height);
                row.Standard.SetBounds(S(16) + featureWidth + methodWidth, ry, methodWidth - S(8), height);
            }

            Place(_compatHeader, cTop, S(20));
            Fit(_compatHeader.Feature, "Feature");
            Fit(_compatHeader.Enhanced, LaunchMethods.DisplayName(LaunchMethods.Enhanced));
            Fit(_compatHeader.Standard, LaunchMethods.DisplayName(LaunchMethods.Standard));
            for (int i = 0; i < _compat.Length; i++)
            {
                LaunchFeature f = LaunchMethods.Compatibility[i];
                Place(_compat[i], cTop + S(22) + i * S(22), S(22));
                Fit(_compat[i].Feature, f.Feature);
                Fit(_compat[i].Enhanced, f.Enhanced);
                Fit(_compat[i].Standard, f.Standard);
            }

            LayoutRows(_validationCard, _validationRows, 24, 0.26);
            LayoutRows(_restoreCard, _restoreRows, 24, 0.32);
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }
}

/// <summary>
/// v2.8 "Privacy &amp; Security" page (About > Privacy &amp; Security): what YTZStrap accesses and
/// why, what it stores and what it never stores, and how accounts, cookies, diagnostics, backups
/// and reports are handled. Static facts that match the code; nothing is hidden or overstated.
/// </summary>
public sealed class PrivacySecurityControl : GamingDashboardBase
{
    private static readonly (string Title, string Subtitle, string[] Lines)[] Cards =
    {
        ("What " + AppBrand.Name + " Accesses", "Only what a feature needs, only on this PC", new[]
        {
            "Roblox account cookies that you add, to sign in when you launch",
            "Roblox's install and log folders: version, server and ping",
            "The Windows settings it can tune: read live, changed on request",
            "CPU, GPU, memory and network load from Windows' counters",
            "Never Roblox's memory: nothing is read from or injected into it"
        }),
        ("Why It Is Accessed", "Every access serves a feature you can see", new[]
        {
            "Cookies: a Roblox login ticket for each launch you start",
            "Logs: live session, server region, rejoin and watchdogs",
            "Settings: show their state, back them up, apply on request",
            "Load counters: health, limiter detection, FPS diagnostics",
            "Server region: the game server's address is looked up (optional)"
        }),
        ("Stored on This PC", "In the program folder and StrapData, nowhere else", new[]
        {
            "Cookies encrypted with Windows DPAPI for your Windows account",
            "Optional password lock: AES-256-GCM, PBKDF2 600,000 rounds",
            "Settings, profiles, snapshots and history in StrapData",
            "The original of every Windows setting it changed (restorable)",
            "Encrypted daily account backups (the newest 5 are kept)"
        }),
        ("Never Stored or Sent", "No telemetry and no analytics service", new[]
        {
            "No usage data, telemetry or crash reports are uploaded",
            "Cookies go only to roblox.com, never to anyone else",
            "Snapshots and reports hold no names, paths or IP addresses",
            "Mods are plain files with backups: one click restores them",
            "No drivers are patched and no Roblox binary is changed"
        }),
        ("Roblox Accounts & Cookies", "Account management, openly", new[]
        {
            "Added by you: pasted, or captured after you log in yourself",
            "Used only to request a launch ticket and account details",
            "Encrypted per Windows user: unreadable on another PC",
            "Exported backups are encrypted with a password you choose",
            "Removed accounts leave the list; daily backups rotate out"
        }),
        ("Diagnostics, Backups & Reports", "Made only when you ask, saved where you choose", new[]
        {
            "Diagnostic packages are made only when you export one",
            "They are scrubbed: no names, paths, addresses or IDs",
            "Windows backups: StrapData, plus an optional .reg restore file",
            "Updates come only from GitHub Releases, SHA-256 checked",
            "Discord webhooks send only if you set up your own URL"
        })
    };

    private readonly StrapCard[] _cards;
    private readonly Label[][] _lines;

    public PrivacySecurityControl()
    {
        _cards = new StrapCard[Cards.Length];
        _lines = new Label[Cards.Length][];
        for (int c = 0; c < Cards.Length; c++)
        {
            _cards[c] = AddCard(Cards[c].Title, Cards[c].Subtitle);
            _lines[c] = Cards[c].Lines.Select(text =>
            {
                Label label = NewLabel("•  " + text, StrapFonts.Small, "text");
                Tips.SetToolTip(label, text);
                _cards[c].Controls.Add(label);
                return label;
            }).ToArray();
        }

        LayoutPage();
    }

    protected override void LayoutPage()
    {
        if (_lines == null) return; // During construction.

        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int half = (width - gap) / 2;
            int height = (S(DesignHeight) - 2 * gap) / 3;
            for (int c = 0; c < _cards.Length; c++)
            {
                int column = c % 2, row = c / 2;
                _cards[c].SetBounds(column == 0 ? 0 : half + gap, row * (height + gap), column == 0 ? half : width - half - gap, height);
                int top = _cards[c].ContentTop - S(2);
                for (int i = 0; i < _lines[c].Length; i++)
                {
                    _lines[c][i].SetBounds(S(14), top + i * S(25), _cards[c].Width - S(28), S(23));
                    Fit(_lines[c][i], "•  " + Cards[c].Lines[i]);
                }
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
/// v2.8 Performance Verification: shown automatically after a Windows Optimization, a Gaming
/// Profile, a recommendation fix or a GPU change: the scores before and after, the improvement and
/// how many settings were read back.
/// </summary>
public sealed class VerificationResultDialog : StrapDialogBase
{
    public VerificationResultDialog(GamingVerificationRecord v) : base("Performance Verification", new Size(500, 318))
    {
        AddLabel("Performance Verification", 24, 18, 452, 28, font: StrapFonts.CardTitle).UseMnemonic = false;
        Label what = AddLabel(v.Kind + ": " + v.Profile, 24, 46, 452, 20, muted: true, StrapFonts.Small);
        what.UseMnemonic = false;

        string[] captions = { "", "Before", "After", "Improvement" };
        int[] xs = { 24, 190, 280, 370 };
        for (int i = 1; i < captions.Length; i++) AddLabel(captions[i], xs[i], 80, 86, 20, muted: true, StrapFonts.Small);

        void Line(string name, int before, int after, string improvement, int improvementValue, int y)
        {
            AddLabel(name, xs[0], y, 160, 30, font: StrapFonts.BodySemibold);
            Label b = AddLabel(before.ToString(CultureInfo.InvariantCulture), xs[1], y - 4, 86, 34, font: StrapFonts.Value);
            b.ForeColor = HealthScore.ColorOf(HealthScore.BandOf(before));
            Label a = AddLabel(after.ToString(CultureInfo.InvariantCulture), xs[2], y - 4, 86, 34, font: StrapFonts.Value);
            a.ForeColor = HealthScore.ColorOf(HealthScore.BandOf(after));
            Label d = AddLabel(improvement, xs[3], y - 4, 106, 34, font: StrapFonts.Value);
            d.ForeColor = improvementValue > 0 ? StrapPalette.Emerald : improvementValue < 0 ? StrapPalette.Coral : StrapPalette.Text;
        }

        Line("Gaming Score", v.Before, v.After, v.ImprovementText, v.Improvement, 106);
        Line("Readiness Score", v.ReadinessBefore, v.ReadinessAfter, v.ReadinessImprovementText, v.ReadinessImprovement, 148);

        string verified = v.Validated + " of " + v.Expected + " setting" + (v.Expected == 1 ? "" : "s") + " read back and verified" +
                          (v.RestartNeeded ? "; restart Windows for the full effect." : ".");
        Label note = AddLabel(verified, 24, 196, 452, 20, muted: v.Validated >= v.Expected, StrapFonts.Small);
        note.ForeColor = v.Validated >= v.Expected ? StrapPalette.Muted : StrapPalette.Amber;
        note.UseMnemonic = false;
        AddLabel("Backed up first. Restore Originals (GPU & Profiles) puts everything back.", 24, 218, 452, 20, muted: true, StrapFonts.Small).UseMnemonic = false;

        StrapButton ok = AddButton("OK", 376, 262, 100);
        ok.Name = "btnVerificationOk";
        ok.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };
    }
}
