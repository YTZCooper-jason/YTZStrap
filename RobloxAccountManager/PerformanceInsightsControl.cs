// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// v2.9 "Insights" page (Windows &amp; Gaming > Insights): Historical Trends of the Gaming Score,
/// Readiness Score, FPS Stability and Latency Quality (from the snapshots, the Verification History
/// and the live analysis), "Why am I … limited?" explanations, what the Performance Confidence is
/// made of, and the hardware-specific (NVIDIA / AMD / Intel) recommendations. Display only.
/// </summary>
public sealed class PerformanceInsightsControl : GamingDashboardBase
{
    private const int RowAHeight = 200;
    private const int RowBHeight = 206;
    private const int RowCHeight = 170;
    private const int HardwareRows = 4;

    private static readonly string[] TrendHeader = { "Metric", "Now", "24 Hours", "7 Days", "30 Days", "Trend" };
    private static readonly int[] TrendShare = { 22, 11, 12, 12, 12, 31 };
    private static readonly string[] HardwareHeader = { "Recommendation", "Reason", "Expected Impact", "Validation", "Status" };
    private static readonly int[] HardwareShare = { 26, 38, 12, 16, 8 };

    private readonly StrapCard _trendCard;
    private readonly StrapCard _whyCard;
    private readonly StrapCard _confidenceCard;
    private readonly StrapCard _hardwareCard;

    private readonly Label[] _trendHeader;
    private readonly Label[][] _trends;
    private readonly string[][] _trendText;
    private readonly Label _lblTrendNote;
    private string _trendNote = "Trends use saved snapshots: Save Snapshot adds a point.";
    private readonly StrapButton _btnSnapshot;

    private readonly Row[] _whyRows;
    private readonly Row[] _confidenceRows;

    private readonly Label[] _hardwareHeader;
    private readonly Label[][] _hardware;
    private readonly string[][] _hardwareText;

    public event EventHandler? SaveSnapshotRequested;

    public PerformanceInsightsControl()
    {
        _trendCard = AddCard("Historical Trends", "Snapshots, the Verification History and the live analysis. No new background work");
        _whyCard = AddCard("Why Am I Limited?", "What each limiter means and this PC's reading against it");
        _confidenceCard = AddCard("Performance Confidence", "What the confidence is made of");
        _hardwareCard = AddCard("Hardware Recommendations", "For this PC's GPU maker. Validated where Windows can read it");

        _trendHeader = TrendHeader.Select(t =>
        {
            Label l = NewLabel(t, StrapFonts.Small, "muted");
            _trendCard.Controls.Add(l);
            return l;
        }).ToArray();
        _trends = new Label[4][];
        _trendText = new string[4][];
        for (int i = 0; i < 4; i++)
        {
            _trends[i] = TrendHeader.Select((_, k) => NewLabel("--", k == 0 ? StrapFonts.Body : StrapFonts.BodySemibold, k == 0 ? "muted" : "dynamic")).ToArray();
            _trendText[i] = TrendHeader.Select(_ => "--").ToArray();
            foreach (Label l in _trends[i]) _trendCard.Controls.Add(l);
        }

        _lblTrendNote = NewLabel(_trendNote, StrapFonts.Small, "muted");
        _trendCard.Controls.Add(_lblTrendNote);

        _btnSnapshot = new StrapButton { Name = "btnInsightsSnapshot", Text = "Save Snapshot", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 0 };
        _btnSnapshot.Click += (_, _) => SaveSnapshotRequested?.Invoke(this, EventArgs.Empty);
        Tips.SetToolTip(_btnSnapshot, "Saves a health snapshot (StrapData\\Snapshots, the same store as Maintenance). Each snapshot is one trend point.");
        _trendCard.Controls.Add(_btnSnapshot);

        _whyRows = PerformanceExplanations.Explained.Select(l => AddRow(_whyCard, "Why am I " + PerformanceIntelligence.LimiterName(l).Replace(" Limited", string.Empty, StringComparison.Ordinal) + " limited?")).ToArray();
        _confidenceRows = new[] { "Confidence", "Samples", "Game Running", "GPU Counter", "Per-Core Counter", "Clear Margin" }.Select(n => AddRow(_confidenceCard, n)).ToArray();

        _hardwareHeader = HardwareHeader.Select(t =>
        {
            Label l = NewLabel(t, StrapFonts.Small, "muted");
            _hardwareCard.Controls.Add(l);
            return l;
        }).ToArray();
        _hardware = new Label[HardwareRows][];
        _hardwareText = new string[HardwareRows][];
        for (int i = 0; i < HardwareRows; i++)
        {
            _hardware[i] = HardwareHeader.Select((_, k) => NewLabel(string.Empty, k == 0 ? StrapFonts.BodySemibold : StrapFonts.Body, k == 4 ? "dynamic" : "text")).ToArray();
            _hardwareText[i] = HardwareHeader.Select(_ => string.Empty).ToArray();
            foreach (Label l in _hardware[i]) _hardwareCard.Controls.Add(l);
        }

        LayoutPage();
    }

    private static string V(int? v) => v?.ToString(CultureInfo.InvariantCulture) ?? "--";

    public void ShowInsights(GamingReport report, IReadOnlyList<TrendMetric> trends, int snapshotCount, IReadOnlyList<HardwareRecommendation> hardware)
    {
        if (IsDisposed) return;

        // Trends.
        for (int i = 0; i < _trends.Length; i++)
        {
            TrendMetric? t = i < trends.Count ? trends[i] : null;
            _trendText[i] = t == null ? TrendHeader.Select(_ => "--").ToArray()
                : new[] { t.Name, V(t.Now), V(t.Day), V(t.Week), V(t.Month), t.TrendText };
            for (int k = 1; k <= 4; k++)
            {
                int? value = t == null ? null : k switch { 1 => t.Now, 2 => t.Day, 3 => t.Week, _ => t.Month };
                _trends[i][k].ForeColor = value is int v ? HealthScore.ColorOf(HealthScore.BandOf(v)) : StrapPalette.Muted;
            }

            _trends[i][5].ForeColor = t == null || t.Direction == 0 ? (t?.Points >= 2 ? StrapPalette.Text : StrapPalette.Muted) : t.Direction > 0 ? StrapPalette.Emerald : StrapPalette.Coral;
            Tips.SetToolTip(_trends[i][0], t == null ? string.Empty : t.Name + ": " + t.Points + " data point" + (t.Points == 1 ? "" : "s") + " in the last 30 days.");
        }

        _trendNote = snapshotCount + " snapshot" + (snapshotCount == 1 ? "" : "s") + " saved  ·  " + trends.Sum(t => t.Points) + " data points  ·  " +
                     (snapshotCount < 2 ? "Save Snapshot adds a trend point" : "averages over each window");
        Tips.SetToolTip(_lblTrendNote, "Gaming Score: live session history, snapshots and every before / after measurement. Readiness, FPS Stability and Latency Quality: snapshots and the latest analysis.");

        // Why am I limited?
        IReadOnlyList<LimiterExplanation> why = PerformanceExplanations.For(report);
        for (int i = 0; i < _whyRows.Length && i < why.Count; i++)
        {
            LimiterExplanation e = why[i];
            string value = (e.Current ? "Yes · " : e.Near ? "Close · " : "No · ") + e.Measured;
            SetRow(_whyRows[i], value, e.Current ? StrapPalette.Amber : e.Near ? StrapPalette.Blue : StrapPalette.Muted,
                e.Question + "\n" + e.Why + "\nThis PC: " + e.Measured + (e.Current ? "\nThis is the likely limiter right now." : string.Empty));
            Tips.SetToolTip(_whyRows[i].Name, e.Question + "\n" + e.Why);
        }

        // Confidence.
        PerformanceInsight insight = report.Insight;
        IReadOnlyList<ConfidencePart> parts = PerformanceExplanations.Confidence(insight);
        bool measured = parts.Count > 0;
        SetRow(_confidenceRows[0], measured ? insight.Limiter.ConfidenceText + " · " + insight.Limiter.ConfidencePercent + "%" : "Measuring…",
            !measured ? StrapPalette.Muted : insight.Limiter.ConfidencePercent >= 75 ? StrapPalette.Emerald : insight.Limiter.ConfidencePercent >= 50 ? StrapPalette.Blue : StrapPalette.Amber);
        for (int i = 0; i < 5; i++)
        {
            ConfidencePart? p = i < parts.Count ? parts[i] : null;
            SetRow(_confidenceRows[i + 1], p == null ? "--" : p.Points + " / " + p.Max + "  ·  " + p.Text,
                p == null ? StrapPalette.Muted : p.Points >= p.Max * 0.75 ? StrapPalette.Emerald : p.Points == 0 ? StrapPalette.Amber : null);
        }

        // Hardware.
        GpuAdapterInfo? primary = report.Gpu.Primary;
        _hardwareCard.Subtitle = primary == null ? "No GPU detected yet" : primary.DisplayName + (report.Gpu.Hybrid ? " (hybrid graphics)" : string.Empty) + ". Validated where Windows can read it";
        for (int i = 0; i < HardwareRows; i++)
        {
            HardwareRecommendation? r = i < hardware.Count ? hardware[i] : null;
            _hardwareText[i] = r == null ? new[] { i == 0 ? "Measuring…" : string.Empty, string.Empty, string.Empty, string.Empty, string.Empty }
                : new[] { r.Title, r.Reason, r.ExpectedImpact, r.Validation, r.Status };
            _hardware[i][4].ForeColor = r == null || r.Level == HealthLevel.NotApplicable ? StrapPalette.Muted : LevelColor(r.Level);
            for (int k = 0; k < HardwareHeader.Length; k++) Tips.SetToolTip(_hardware[i][k], r == null ? string.Empty : r.Title + "\n" + r.Reason + "\nExpected impact: " + r.ExpectedImpact + "\nValidation: " + r.Validation + "\nStatus: " + r.Status);
        }

        LayoutPage();
    }

    public void SetBusy(bool busy) => _btnSnapshot.Enabled = !busy;

    protected override void LayoutPage()
    {
        if (_hardware == null) return; // During construction.

        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int left = (width - gap) * 560 / 940;

            int y = 0;
            _trendCard.SetBounds(0, y, width, S(RowAHeight));
            y += S(RowAHeight) + gap;
            _whyCard.SetBounds(0, y, left, S(RowBHeight));
            _confidenceCard.SetBounds(left + gap, y, width - left - gap, S(RowBHeight));
            y += S(RowBHeight) + gap;
            _hardwareCard.SetBounds(0, y, width, S(RowCHeight));

            int sb = Math.Max(S(130), TextRenderer.MeasureText(_btnSnapshot.Text, _btnSnapshot.Font).Width + S(32));
            _btnSnapshot.SetBounds(_trendCard.Width - S(16) - sb, S(12), sb, S(30));

            Table(_trendCard, _trendHeader, TrendHeader, _trends, _trendText, TrendShare, 25);
            int noteTop = _trendCard.ContentTop - S(4) + S(22) + 4 * S(25) + S(2);
            _lblTrendNote.SetBounds(S(16), noteTop, _trendCard.Width - S(32), StrapFonts.Small.Height + S(4));
            Fit(_lblTrendNote, _trendNote);

            LayoutRows(_whyCard, _whyRows, 28, 0.38);
            LayoutRows(_confidenceCard, _confidenceRows, 24, 0.36);
            Table(_hardwareCard, _hardwareHeader, HardwareHeader, _hardware, _hardwareText, HardwareShare, 23);
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }

    private void Table(StrapCard card, Label[] header, string[] headerText, Label[][] rows, string[][] text, int[] share, int pitch)
    {
        int inner = card.Width - S(32);
        int top = card.ContentTop - S(4);
        int x = S(16);
        for (int k = 0; k < header.Length; k++)
        {
            int w = inner * share[k] / 100;
            header[k].SetBounds(x, top, w - S(8), S(20));
            Fit(header[k], headerText[k]);
            for (int i = 0; i < rows.Length; i++)
            {
                rows[i][k].SetBounds(x, top + S(22) + i * S(pitch), w - S(8), S(pitch) - S(2));
                Fit(rows[i][k], text[i][k]);
            }

            x += w;
        }
    }
}
