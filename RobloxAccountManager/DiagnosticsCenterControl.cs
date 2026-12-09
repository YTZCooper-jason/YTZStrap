// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.ComponentModel;
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// v2.5 Diagnostics &amp; Analytics Center (the Maintenance Center page), in the Health
/// Dashboard's style:
/// <list type="bullet">
/// <item>Current Health: score, band, active issues, Export Diagnostic Report;</item>
/// <item>Health History: current / best / worst / average and the last-hour trend;</item>
/// <item>Health Score Over Time and Repair Activity Over Time graphs;</item>
/// <item>Recent Issues, Recent Repairs and Repair Analytics.</item>
/// </list>
/// Display only: Form1 feeds it from ClientHealthMonitor and RepairHistoryManager through
/// DiagnosticsAnalyzer. Laid out from its width; design 952 x 600 at 96 DPI.
/// </summary>
public sealed class DiagnosticsCenterControl : UserControl
{
    public const int DesignWidth = 952;
    public const int DesignHeight = 600;

    private const int Gap = 12;
    private const int RowAHeight = 150;
    private const int RowBHeight = 196;
    private const int RowCHeight = 230;
    private const int ListRows = 6;
    private const int RowHeight = 26;

    private readonly StrapCard _healthCard;
    private readonly StrapCard _statsCard;
    private readonly StrapCard _scoreGraphCard;
    private readonly StrapCard _repairGraphCard;
    private readonly StrapCard _issuesCard;
    private readonly StrapCard _repairsCard;
    private readonly StrapCard _analyticsCard;

    private readonly Label _lblScore;
    private readonly Label _lblMax;
    private readonly StrapPill _pillBand;
    private readonly Label _lblHealthInfo;
    private readonly StrapButton _btnExport;

    private readonly (Label Caption, Label Value)[] _tiles;
    private readonly Label _lblStatsNote;

    private readonly HealthScoreGraph _scoreGraph = new() { Name = "graphHealthScore" };
    private readonly RepairActivityGraph _repairGraph = new() { Name = "graphRepairActivity" };

    private readonly (Label Dot, Label Text)[] _issueRows = new (Label, Label)[ListRows];
    private readonly (Label Dot, Label Text)[] _repairRows = new (Label, Label)[ListRows];
    private readonly (Label Name, Label Value)[] _analyticRows = new (Label, Label)[ListRows];

    private readonly ToolTip _tips = new() { AutoPopDelay = 15000, InitialDelay = 300, ReshowDelay = 100 };

    // What the labels should say (Fit shortens them to the current width).
    private string _healthInfo = "Checking…";
    private string _statsNote = "Scores are kept for the last hour while " + AppBrand.Name + " runs.";
    private readonly string[] _issueText = new string[ListRows];
    private readonly string[] _repairText = new string[ListRows];
    private readonly string[] _analyticText = new string[ListRows];

    private static readonly string[] TileCaptions = { "Current", "Best", "Worst", "Average", "Last-Hour Trend" };
    private static readonly string[] AnalyticNames = { "Most Common Issue", "Most Successful Repair", "Auto Heal Repairs", "Manual Repairs", "Failed Repairs", "Total Repairs" };

    public event EventHandler? ExportRequested;

    public DiagnosticsCenterControl()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        AutoScaleMode = AutoScaleMode.None;
        BackColor = StrapPalette.Base;
        ForeColor = StrapPalette.Text;
        Size = new Size(DesignWidth, DesignHeight);

        _healthCard = AddCard("Current Health", string.Empty);
        _statsCard = AddCard("Health History", "The last hour, one score every 15 seconds while " + AppBrand.Name + " runs");
        _scoreGraphCard = AddCard("Health Score Over Time", "The last 60 minutes, with the Excellent / Good / Needs Attention lines");
        _repairGraphCard = AddCard("Repair Activity Over Time", "Repairs per hour, the last 24 hours: successful and failed");
        _issuesCard = AddCard("Recent Issues", "Active now, the most costly first");
        _repairsCard = AddCard("Recent Repairs", "From the Repair Wizard and Auto Heal");
        _analyticsCard = AddCard("Repair Analytics", "Every repair in the local history");

        _lblScore = NewLabel("--", StrapFonts.Value, "dynamic");
        _lblScore.Name = "lblDiagScore";
        _lblMax = NewLabel("/ 100", StrapFonts.Small, "muted");
        _pillBand = new StrapPill { Name = "pillDiagBand" };
        _pillBand.SetState("CHECKING", StrapPalette.Blue);
        _lblHealthInfo = NewLabel(_healthInfo, StrapFonts.Small, "muted");
        _lblHealthInfo.Name = "lblDiagHealthInfo";
        _btnExport = new StrapButton { Name = "btnDiagExport", Text = "Export Diagnostic Package", Kind = StrapButton.ButtonKind.Primary };
        _btnExport.Click += (_, _) => ExportRequested?.Invoke(this, EventArgs.Empty);
        _tips.SetToolTip(_btnExport, "Saves YTZStrap-Diagnostic-Package-YYYYMMDD-HHMMSS.zip: the diagnostic report plus health, repair, analytics and snapshot summaries. " +
                                     "User names, file paths, IP addresses and machine identifiers are removed. Nothing is uploaded.");
        _healthCard.Controls.AddRange(new Control[] { _lblScore, _lblMax, _pillBand, _lblHealthInfo, _btnExport });

        string[] captions = TileCaptions;
        _tiles = new (Label, Label)[captions.Length];
        for (int i = 0; i < captions.Length; i++)
        {
            Label caption = NewLabel(captions[i], StrapFonts.Small, "muted");
            Label value = NewLabel("--", StrapFonts.Value, "dynamic");
            value.Name = "lblDiagStat" + i;
            _tiles[i] = (caption, value);
            _statsCard.Controls.Add(caption);
            _statsCard.Controls.Add(value);
        }

        _lblStatsNote = NewLabel(_statsNote, StrapFonts.Small, "muted");
        _statsCard.Controls.Add(_lblStatsNote);

        _scoreGraphCard.Controls.Add(_scoreGraph);
        _repairGraphCard.Controls.Add(_repairGraph);

        string[] analyticNames = AnalyticNames;
        for (int i = 0; i < ListRows; i++)
        {
            _issueRows[i] = (NewLabel("●", StrapFonts.Small, "dynamic"), NewLabel(string.Empty, StrapFonts.Body, "text"));
            _repairRows[i] = (NewLabel("●", StrapFonts.Small, "dynamic"), NewLabel(string.Empty, StrapFonts.Body, "text"));
            _analyticRows[i] = (NewLabel(analyticNames[i], StrapFonts.Body, "muted"), NewLabel("--", StrapFonts.BodySemibold, "text"));
            _issueText[i] = _repairText[i] = string.Empty;
            _analyticText[i] = "--";
            _issuesCard.Controls.Add(_issueRows[i].Dot);
            _issuesCard.Controls.Add(_issueRows[i].Text);
            _repairsCard.Controls.Add(_repairRows[i].Dot);
            _repairsCard.Controls.Add(_repairRows[i].Text);
            _analyticsCard.Controls.Add(_analyticRows[i].Name);
            _analyticsCard.Controls.Add(_analyticRows[i].Value);
        }

        _issueText[0] = "Checking…";
        _repairText[0] = "No repairs yet.";
        LayoutCenter();
    }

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

    /// <summary>The live snapshot: score, band and the active issues.</summary>
    public void ShowHealth(ClientHealthSnapshot snapshot)
    {
        if (IsDisposed || snapshot.TakenUtc == DateTime.MinValue) return;

        Color band = HealthScore.ColorOf(snapshot.Band);
        _lblScore.Text = snapshot.Score.ToString(CultureInfo.InvariantCulture);
        _lblScore.ForeColor = band;
        _pillBand.SetState(HealthScore.BandName(snapshot.Band).ToUpperInvariant(), band);

        IReadOnlyList<HealthItem> issues = snapshot.Issues;
        _healthInfo = (issues.Count == 0 ? "No active issues" : issues.Count + " active issue" + (issues.Count == 1 ? "" : "s")) +
                      "  ·  sampled " + snapshot.TakenUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);

        for (int i = 0; i < ListRows; i++)
        {
            HealthItem? item = i < issues.Count ? issues[i] : null;
            _issueText[i] = item == null ? (i == 0 ? "No active issues: everything checks out." : string.Empty)
                : item.Label + ": " + item.Value;
            _issueRows[i].Dot.Visible = item != null || i == 0;
            _issueRows[i].Dot.ForeColor = item != null ? HealthScore.ColorOf(item.Level) : StrapPalette.Emerald;
            _tips.SetToolTip(_issueRows[i].Text, item == null ? string.Empty
                : item.Label + ": " + item.Value + "\n" + item.Detail + (item.Recommendation != null ? "\nFix: " + item.Recommendation : string.Empty));
        }

        if (issues.Count > ListRows) _issueText[ListRows - 1] = "+ " + (issues.Count - ListRows + 1) + " more on the Health Dashboard";
        LayoutCenter();
    }

    /// <summary>The score history numbers and graph.</summary>
    public void ShowHistory(HealthHistoryStats stats, IReadOnlyList<(DateTime AtUtc, int Score)> history, DateTime nowUtc)
    {
        if (IsDisposed) return;

        bool any = stats.Samples > 0 || stats.Current > 0;
        SetTile(0, any ? stats.Current.ToString(CultureInfo.InvariantCulture) : "--", any ? BandColor(stats.Current) : StrapPalette.Muted);
        SetTile(1, any ? stats.Best.ToString(CultureInfo.InvariantCulture) : "--", any ? BandColor(stats.Best) : StrapPalette.Muted);
        SetTile(2, any ? stats.Worst.ToString(CultureInfo.InvariantCulture) : "--", any ? BandColor(stats.Worst) : StrapPalette.Muted);
        SetTile(3, any ? stats.Average.ToString(CultureInfo.InvariantCulture) : "--", any ? BandColor(stats.Average) : StrapPalette.Muted);
        SetTile(4, stats.TrendText, stats.HourTrend switch
        {
            null => StrapPalette.Muted,
            > 0 => StrapPalette.Emerald,
            < 0 => StrapPalette.Coral,
            _ => StrapPalette.Text
        });

        _statsNote = stats.Samples == 0
            ? "Scores are kept for the last hour while " + AppBrand.Name + " runs."
            : stats.Samples + " sample" + (stats.Samples == 1 ? "" : "s") + " since " +
              stats.SinceUtc!.Value.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture) +
              (stats.HourTrend == null ? "  ·  the trend needs a few minutes of samples" : string.Empty);

        _scoreGraph.SetHistory(history, nowUtc);
        LayoutCenter();
    }

    /// <summary>The repair history: recent repairs, analytics and the activity graph.</summary>
    public void ShowRepairs(IReadOnlyList<RepairHistoryEntry> entries, RepairAnalytics analytics, IReadOnlyList<RepairActivityBucket> activity)
    {
        if (IsDisposed) return;

        for (int i = 0; i < ListRows; i++)
        {
            RepairHistoryEntry? e = i < entries.Count ? entries[i] : null;
            _repairText[i] = e == null ? (i == 0 ? "No repairs yet." : string.Empty)
                : e.AtUtc.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture) + "  " +
                  e.IssueLabel + " → " + e.ActionTaken + (e.Automatic ? " (Auto)" : string.Empty);
            _repairRows[i].Dot.Visible = e != null;
            _repairRows[i].Dot.ForeColor = e == null ? StrapPalette.Muted : e.Success ? StrapPalette.Emerald : StrapPalette.Coral;
            _tips.SetToolTip(_repairRows[i].Text, e == null ? string.Empty
                : (e.Success ? "Success" : "Failed") + (e.Automatic ? " (Auto Heal)" : " (manual)") + "\n" + e.Notes);
        }

        _analyticText[0] = analytics.MostCommonIssue + (analytics.MostCommonIssueCount > 0 ? " (" + analytics.MostCommonIssueCount + "x)" : string.Empty);
        _analyticText[1] = analytics.MostSuccessfulRepair + (analytics.MostSuccessfulRepairCount > 0 ? " (" + analytics.MostSuccessfulRepairCount + "x)" : string.Empty);
        _analyticText[2] = analytics.AutoHeal.ToString(CultureInfo.InvariantCulture);
        _analyticText[3] = analytics.Manual.ToString(CultureInfo.InvariantCulture);
        _analyticText[4] = analytics.Failed.ToString(CultureInfo.InvariantCulture);
        _analyticText[5] = analytics.Total + (analytics.SuccessRate is int rate ? "  ·  " + rate + "% succeeded" : string.Empty);
        _analyticRows[4].Value.Tag = "dynamic";
        _analyticRows[4].Value.ForeColor = analytics.Failed > 0 ? StrapPalette.Coral : StrapPalette.Text;
        for (int i = 0; i < ListRows; i++) _tips.SetToolTip(_analyticRows[i].Value, _analyticText[i]);

        _repairGraph.SetActivity(activity);
        LayoutCenter();
    }

    /// <summary>Busy while a report is written.</summary>
    public void SetExporting(bool busy) => _btnExport.Enabled = !busy;

    /// <summary>After a light / dark theme change.</summary>
    public void ApplyTheme()
    {
        BackColor = StrapPalette.Base;
        ForeColor = StrapPalette.Text;
        Invalidate(true);
    }

    private static Color BandColor(int score) => HealthScore.ColorOf(HealthScore.BandOf(score));

    private void SetTile(int index, string text, Color color)
    {
        _tiles[index].Value.Text = text;
        _tiles[index].Value.ForeColor = color;
    }

    // =====================================================================
    // Layout
    // =====================================================================

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutCenter();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        LayoutCenter();
    }

    private void LayoutCenter()
    {
        if (_analyticsCard == null) return; // During construction.

        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int third = (width - 2 * gap) * 300 / 928;
            int middle = (width - 2 * gap) * 316 / 928;

            int y = 0;
            _healthCard.SetBounds(0, y, third, S(RowAHeight));
            _statsCard.SetBounds(third + gap, y, width - third - gap, S(RowAHeight));
            y += S(RowAHeight) + gap;

            int half = (width - gap) / 2;
            _scoreGraphCard.SetBounds(0, y, half, S(RowBHeight));
            _repairGraphCard.SetBounds(half + gap, y, width - half - gap, S(RowBHeight));
            y += S(RowBHeight) + gap;

            _issuesCard.SetBounds(0, y, third, S(RowCHeight));
            _repairsCard.SetBounds(third + gap, y, middle, S(RowCHeight));
            _analyticsCard.SetBounds(third + gap + middle + gap, y, width - third - middle - 2 * gap, S(RowCHeight));

            LayoutHealth();
            LayoutStats();
            foreach (StrapCard card in new[] { _scoreGraphCard, _repairGraphCard })
            {
                Control graph = card.Controls[0];
                graph.SetBounds(S(12), card.ContentTop, card.Width - S(24), card.Height - card.ContentTop - S(12));
            }

            LayoutDotRows(_issuesCard, _issueRows, _issueText);
            LayoutDotRows(_repairsCard, _repairRows, _repairText);
            LayoutAnalytics();
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }

    private void LayoutHealth()
    {
        int top = _healthCard.ContentTop - S(4);
        Size scoreSize = TextRenderer.MeasureText("100", _lblScore.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        _lblScore.SetBounds(S(16), top, scoreSize.Width + S(4), scoreSize.Height + S(4));
        Size maxSize = TextRenderer.MeasureText(_lblMax.Text, _lblMax.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        _lblMax.SetBounds(_lblScore.Right, _lblScore.Bottom - maxSize.Height - S(6), maxSize.Width + S(4), maxSize.Height + S(2));
        _pillBand.Height = S(22);
        _pillBand.Location = new Point(_lblMax.Right + S(10), _lblScore.Top + (_lblScore.Height - _pillBand.Height) / 2);

        int infoHeight = _lblHealthInfo.Font.Height + S(4);
        _lblHealthInfo.SetBounds(S(16), _lblScore.Bottom + S(2), _healthCard.Width - S(32), infoHeight);
        Fit(_lblHealthInfo, _healthInfo);

        int buttonHeight = S(34);
        _btnExport.SetBounds(S(16), _healthCard.Height - S(12) - buttonHeight, _healthCard.Width - S(32), buttonHeight);
    }

    private void LayoutStats()
    {
        int left = S(16);
        int inner = _statsCard.Width - S(32);
        int tileWidth = inner / _tiles.Length;
        int top = _statsCard.ContentTop;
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

        int noteTop = top + captionHeight + valueHeight + S(2);
        _lblStatsNote.SetBounds(left, noteTop, inner, StrapFonts.Small.Height + S(4));
        Fit(_lblStatsNote, _statsNote);
    }

    private void LayoutDotRows(StrapCard card, (Label Dot, Label Text)[] rows, string[] texts)
    {
        int top = card.ContentTop - S(2);
        int dot = S(16);
        for (int i = 0; i < rows.Length; i++)
        {
            int y = top + i * S(RowHeight);
            rows[i].Dot.SetBounds(S(14), y, dot, S(RowHeight) - S(2));
            int textLeft = S(14) + dot + S(2);
            rows[i].Text.SetBounds(textLeft, y, card.Width - textLeft - S(14), S(RowHeight) - S(2));
            Fit(rows[i].Text, texts[i]);
        }
    }

    private void LayoutAnalytics()
    {
        int top = _analyticsCard.ContentTop - S(2);
        int inner = _analyticsCard.Width - S(28);
        int nameWidth = (int)(inner * 0.5);
        for (int i = 0; i < _analyticRows.Length; i++)
        {
            int y = top + i * S(RowHeight);
            _analyticRows[i].Name.SetBounds(S(14), y, nameWidth - S(6), S(RowHeight) - S(2));
            Fit(_analyticRows[i].Name, AnalyticNames[i]);
            _analyticRows[i].Value.SetBounds(S(14) + nameWidth, y, inner - nameWidth, S(RowHeight) - S(2));
            Fit(_analyticRows[i].Value, _analyticText[i]);
        }
    }

    /// <summary>Sets the text, shortened with "…" until it fits the label on one line.</summary>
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
