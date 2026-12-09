// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// v2.6 History page (Health &amp; Diagnostics > History): Day / Week / Month trends from what
/// YTZStrap already stores, drawn with the Diagnostics graphs:
/// <list type="bullet">
/// <item>Health Over Time: average, best, worst, change and the number of score points;</item>
/// <item>Health Score graph over the period (live hour, saved snapshots, maintenance runs);</item>
/// <item>Repairs in the period and the repair activity graph (per hour or per day);</item>
/// <item>Where the data comes from, and how to build more history (Save Snapshot).</item>
/// </list>
/// Display only: Form1 feeds it a PeriodTrend from DiagnosticsAnalyzer.Trend. Laid out from its
/// width; design 952 x 600 at 96 DPI.
/// </summary>
public sealed class HistoryDashboardControl : UserControl
{
    public const int DesignWidth = 952;
    public const int DesignHeight = 600;

    private const int Gap = 12;
    private const int RowAHeight = 150;
    private const int RowBHeight = 216;
    private const int RowCHeight = 210;
    private const int RowHeight = 26;

    private static readonly string[] PeriodItems = { "Day", "Week", "Month" };
    private static readonly string[] TileCaptions = { "Average", "Best", "Worst", "Change", "Score Points" };
    private static readonly string[] RepairNames = { "Repairs", "Succeeded", "Failed", "By Auto Heal", "Most Repaired Issue" };

    private readonly StrapCard _summaryCard;
    private readonly StrapCard _scoreCard;
    private readonly StrapCard _repairsCard;
    private readonly StrapCard _activityCard;
    private readonly StrapCard _sourcesCard;

    private readonly StrapSegmented _segPeriod;
    private readonly (Label Caption, Label Value)[] _tiles;
    private readonly Label _lblNote;
    private readonly HealthScoreGraph _scoreGraph = new() { Name = "graphHistoryScore", EmptyText = "No score points in this period yet" };
    private readonly RepairActivityGraph _activityGraph = new() { Name = "graphHistoryRepairs" };
    private readonly (Label Name, Label Value)[] _repairRows = new (Label, Label)[RepairNames.Length];
    private readonly (Label Dot, Label Text)[] _sourceRows = new (Label, Label)[4];
    private readonly StrapButton _btnSnapshot;
    private readonly ToolTip _tips = new() { AutoPopDelay = 15000, InitialDelay = 300, ReshowDelay = 100 };

    private string _note = "Loading…";
    private readonly string[] _repairText = new string[RepairNames.Length];
    private readonly string[] _sourceText = new string[4];
    private bool _loading;

    public event EventHandler<HistoryPeriod>? PeriodChanged;
    public event EventHandler? SaveSnapshotRequested;

    public HistoryDashboardControl()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        AutoScaleMode = AutoScaleMode.None;
        BackColor = StrapPalette.Base;
        ForeColor = StrapPalette.Text;
        Size = new Size(DesignWidth, DesignHeight);

        _summaryCard = AddCard("Health Over Time", "Trends from the scores and repairs " + AppBrand.Name + " has kept on this PC");
        _scoreCard = AddCard("Health Score", "Every recorded score in the period");
        _repairsCard = AddCard("Repairs", "From the Repair Wizard, Auto Heal and maintenance");
        _activityCard = AddCard("Repair Activity", "Successful and failed repairs");
        _sourcesCard = AddCard("Where This Comes From", "Nothing is uploaded; the history grows as you use " + AppBrand.Name);

        _segPeriod = new StrapSegmented { Name = "segHistoryPeriod", TabIndex = 0 };
        _segPeriod.SetItems(PeriodItems, 0);
        _segPeriod.SelectedIndexChanged += (_, _) =>
        {
            if (!_loading) PeriodChanged?.Invoke(this, (HistoryPeriod)_segPeriod.SelectedIndex);
        };
        _tips.SetToolTip(_segPeriod, "Show the last 24 hours, 7 days or 30 days.");
        _summaryCard.Controls.Add(_segPeriod);

        _tiles = new (Label, Label)[TileCaptions.Length];
        for (int i = 0; i < TileCaptions.Length; i++)
        {
            _tiles[i] = (NewLabel(TileCaptions[i], StrapFonts.Small, "muted"), NewLabel("--", StrapFonts.Value, "dynamic"));
            _tiles[i].Value.Name = "lblHistoryStat" + i;
            _summaryCard.Controls.Add(_tiles[i].Caption);
            _summaryCard.Controls.Add(_tiles[i].Value);
        }

        _tips.SetToolTip(_tiles[3].Value, "The newest quarter of the scores against the oldest quarter, so one odd reading does not swing it.");
        _lblNote = NewLabel(_note, StrapFonts.Small, "muted");
        _summaryCard.Controls.Add(_lblNote);

        _scoreCard.Controls.Add(_scoreGraph);
        _activityCard.Controls.Add(_activityGraph);

        for (int i = 0; i < RepairNames.Length; i++)
        {
            _repairRows[i] = (NewLabel(RepairNames[i], StrapFonts.Body, "muted"), NewLabel("--", StrapFonts.BodySemibold, "text"));
            _repairText[i] = "--";
            _repairsCard.Controls.Add(_repairRows[i].Name);
            _repairsCard.Controls.Add(_repairRows[i].Value);
        }

        for (int i = 0; i < _sourceRows.Length; i++)
        {
            _sourceRows[i] = (NewLabel("●", StrapFonts.Small, "dynamic"), NewLabel(string.Empty, StrapFonts.Body, "text"));
            _sourceText[i] = string.Empty;
            _sourcesCard.Controls.Add(_sourceRows[i].Dot);
            _sourcesCard.Controls.Add(_sourceRows[i].Text);
        }

        _btnSnapshot = new StrapButton { Name = "btnHistorySnapshot", Text = "Save Snapshot Now", Kind = StrapButton.ButtonKind.Secondary, TabIndex = 1 };
        _btnSnapshot.Click += (_, _) => SaveSnapshotRequested?.Invoke(this, EventArgs.Empty);
        _tips.SetToolTip(_btnSnapshot, "Adds today's score to the history (Health & Diagnostics > Maintenance keeps the newest 30 snapshots).");
        _sourcesCard.Controls.Add(_btnSnapshot);

        LayoutHistory();
    }

    /// <summary>The selected period.</summary>
    public HistoryPeriod Period => (HistoryPeriod)Math.Clamp(_segPeriod.SelectedIndex, 0, PeriodItems.Length - 1);

    private int S(float value) => (int)Math.Round(value * (DeviceDpi / 96f));

    private StrapCard AddCard(string title, string subtitle)
    {
        var card = new StrapCard { Title = title, Subtitle = subtitle };
        Controls.Add(card);
        return card;
    }

    private static Label NewLabel(string text, Font font, string tag) => new()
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

    // =====================================================================
    // Data
    // =====================================================================

    /// <summary>Shows one period (UI thread).</summary>
    public void ShowTrend(PeriodTrend trend, DateTime nowUtc)
    {
        if (IsDisposed) return;

        _loading = true;
        _segPeriod.SetSelectedSilently((int)trend.Period);
        _loading = false;

        string span = trend.Period switch { HistoryPeriod.Week => "7 days", HistoryPeriod.Month => "30 days", _ => "24 hours" };
        SetTile(0, trend.Average, trend.Average);
        SetTile(1, trend.Best, trend.Best);
        SetTile(2, trend.Worst, trend.Worst);
        _tiles[3].Value.Text = trend.Change == null ? "--" : trend.ChangeText;
        _tiles[3].Value.ForeColor = trend.Change switch
        {
            null => StrapPalette.Muted,
            > 0 => StrapPalette.Emerald,
            < 0 => StrapPalette.Coral,
            _ => StrapPalette.Text
        };
        _tiles[4].Value.Text = trend.Scores.Count.ToString(CultureInfo.InvariantCulture);
        _tiles[4].Value.ForeColor = trend.Scores.Count > 0 ? StrapPalette.Text : StrapPalette.Muted;

        _note = trend.Scores.Count == 0
            ? "No scores in the last " + span + " yet: keep " + AppBrand.Name + " open, save snapshots or schedule maintenance."
            : "The last " + span + "  ·  " + trend.Scores.Count + " score point" + (trend.Scores.Count == 1 ? "" : "s") +
              (trend.Change == null ? "  ·  the change needs points at least 10 minutes apart" : string.Empty);

        _scoreGraph.Window = DiagnosticsAnalyzer.LengthOf(trend.Period);
        _scoreGraph.StartCaption = span + " ago";
        _scoreGraph.SetHistory(trend.Scores, nowUtc);
        _scoreCard.Subtitle = "Every recorded score in the last " + span + ", with the band lines";

        _activityGraph.BucketUnit = trend.Period == HistoryPeriod.Day ? "h" : "d";
        _activityGraph.SetActivity(trend.Activity);
        _activityCard.Subtitle = trend.Period == HistoryPeriod.Day ? "Repairs per hour, the last 24 hours" : "Repairs per day, the last " + span;

        _repairText[0] = trend.Repairs.ToString(CultureInfo.InvariantCulture);
        _repairText[1] = trend.RepairsSucceeded + (trend.Repairs > 0 ? "  ·  " + (int)Math.Round(100.0 * trend.RepairsSucceeded / trend.Repairs) + "%" : string.Empty);
        _repairText[2] = trend.RepairsFailed.ToString(CultureInfo.InvariantCulture);
        _repairText[3] = trend.RepairsAutoHeal.ToString(CultureInfo.InvariantCulture);
        _repairText[4] = trend.MostCommonIssue + (trend.MostCommonIssueCount > 0 ? " (" + trend.MostCommonIssueCount + "x)" : string.Empty);
        _repairRows[2].Value.Tag = "dynamic";
        _repairRows[2].Value.ForeColor = trend.RepairsFailed > 0 ? StrapPalette.Coral : StrapPalette.Text;
        _repairsCard.Subtitle = trend.Repairs == 0 ? "No repairs in the last " + span : "In the last " + span + ", from the local repair history";
        for (int i = 0; i < _repairRows.Length; i++) _tips.SetToolTip(_repairRows[i].Value, _repairText[i]);

        _sourceText[0] = trend.LivePoints + " live reading" + (trend.LivePoints == 1 ? "" : "s") + " (the last hour while open)";
        _sourceText[1] = trend.SnapshotPoints + " saved snapshot" + (trend.SnapshotPoints == 1 ? "" : "s") + " in this period";
        _sourceText[2] = trend.MaintenancePoints + " maintenance run" + (trend.MaintenancePoints == 1 ? "" : "s") + " in this period";
        _sourceText[3] = "Repairs from the local repair history";
        _sourceRows[0].Dot.ForeColor = trend.LivePoints > 0 ? StrapPalette.Emerald : StrapPalette.Muted;
        _sourceRows[1].Dot.ForeColor = trend.SnapshotPoints > 0 ? StrapPalette.Emerald : StrapPalette.Muted;
        _sourceRows[2].Dot.ForeColor = trend.MaintenancePoints > 0 ? StrapPalette.Emerald : StrapPalette.Muted;
        _sourceRows[3].Dot.ForeColor = StrapPalette.Blue;
        _tips.SetToolTip(_sourceRows[1].Text, "Save snapshots on Health & Diagnostics > Maintenance (the newest 30 are kept).");
        _tips.SetToolTip(_sourceRows[2].Text, "Choose a Daily or Weekly schedule on Health & Diagnostics > Maintenance; each run records a score.");

        LayoutHistory();
    }

    public void SetSnapshotBusy(bool busy) => _btnSnapshot.Enabled = !busy;

    /// <summary>After a light / dark theme change.</summary>
    public void ApplyTheme()
    {
        BackColor = StrapPalette.Base;
        ForeColor = StrapPalette.Text;
        Invalidate(true);
    }

    private void SetTile(int index, int? value, int? colorScore)
    {
        _tiles[index].Value.Text = value?.ToString(CultureInfo.InvariantCulture) ?? "--";
        _tiles[index].Value.ForeColor = colorScore is int s ? HealthScore.ColorOf(HealthScore.BandOf(s)) : StrapPalette.Muted;
    }

    // =====================================================================
    // Layout
    // =====================================================================

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutHistory();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        LayoutHistory();
    }

    private void LayoutHistory()
    {
        if (_btnSnapshot == null) return; // During construction.

        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int left = (width - gap) * 580 / 940;

            int y = 0;
            _summaryCard.SetBounds(0, y, width, S(RowAHeight));
            y += S(RowAHeight) + gap;
            _scoreCard.SetBounds(0, y, left, S(RowBHeight));
            _repairsCard.SetBounds(left + gap, y, width - left - gap, S(RowBHeight));
            y += S(RowBHeight) + gap;
            _activityCard.SetBounds(0, y, left, S(RowCHeight));
            _sourcesCard.SetBounds(left + gap, y, width - left - gap, S(RowCHeight));

            LayoutSummary();
            foreach (StrapCard card in new[] { _scoreCard, _activityCard })
            {
                Control graph = card.Controls[0];
                graph.SetBounds(S(12), card.ContentTop, card.Width - S(24), card.Height - card.ContentTop - S(12));
            }

            LayoutRepairs();
            LayoutSources();
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }

    private void LayoutSummary()
    {
        int segWidth = Math.Min(_segPeriod.PreferredContentWidth(), S(260));
        _segPeriod.SetBounds(_summaryCard.Width - S(16) - segWidth, S(14), segWidth, S(30));

        int left = S(16);
        int inner = _summaryCard.Width - S(32);
        int tileWidth = inner / _tiles.Length;
        int top = _summaryCard.ContentTop;
        int captionHeight = StrapFonts.Small.Height + S(2);
        int valueHeight = StrapFonts.Value.Height + S(4);
        for (int i = 0; i < _tiles.Length; i++)
        {
            int x = left + i * tileWidth;
            _tiles[i].Caption.SetBounds(x, top, tileWidth - S(8), captionHeight);
            Fit(_tiles[i].Caption, TileCaptions[i]);
            _tiles[i].Value.SetBounds(x, top + captionHeight, tileWidth - S(8), valueHeight);
            Fit(_tiles[i].Value, _tiles[i].Value.Text);
        }

        _lblNote.SetBounds(left, top + captionHeight + valueHeight + S(2), inner, StrapFonts.Small.Height + S(4));
        Fit(_lblNote, _note);
    }

    private void LayoutRepairs()
    {
        int top = _repairsCard.ContentTop - S(2);
        int inner = _repairsCard.Width - S(28);
        int nameWidth = (int)(inner * 0.46);
        for (int i = 0; i < _repairRows.Length; i++)
        {
            int y = top + i * S(RowHeight);
            _repairRows[i].Name.SetBounds(S(14), y, nameWidth - S(6), S(RowHeight) - S(2));
            Fit(_repairRows[i].Name, RepairNames[i]);
            _repairRows[i].Value.SetBounds(S(14) + nameWidth, y, inner - nameWidth, S(RowHeight) - S(2));
            Fit(_repairRows[i].Value, _repairText[i]);
        }
    }

    private void LayoutSources()
    {
        int top = _sourcesCard.ContentTop - S(2);
        int dot = S(16);
        for (int i = 0; i < _sourceRows.Length; i++)
        {
            int y = top + i * S(RowHeight);
            _sourceRows[i].Dot.SetBounds(S(14), y, dot, S(RowHeight) - S(2));
            int textLeft = S(14) + dot + S(2);
            _sourceRows[i].Text.SetBounds(textLeft, y, _sourcesCard.Width - textLeft - S(14), S(RowHeight) - S(2));
            Fit(_sourceRows[i].Text, _sourceText[i]);
        }

        int buttonHeight = S(34);
        int buttonWidth = Math.Min(S(200), _sourcesCard.Width - S(32));
        _btnSnapshot.SetBounds(S(16), _sourcesCard.Height - S(12) - buttonHeight, buttonWidth, buttonHeight);
    }

    private static void Fit(Label label, string text)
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

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }
}
