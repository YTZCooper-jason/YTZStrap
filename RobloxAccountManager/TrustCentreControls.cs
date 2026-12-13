// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.ComponentModel;
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// v3.0 Trust Centre pages (Security &amp; Transparency): shared plumbing on top of the v2.7 dashboard
/// base (cards, fitted labels, the Health Score colors): a summary card with score tiles and
/// buttons, and fixed-row tables whose text never wraps or clips (it ends in "…" with the full
/// text in a tooltip), so every page passes the layout audit at any data size.
/// </summary>
public abstract class TrustDashboardBase : GamingDashboardBase
{
    protected const int SummaryHeight = 124;

    protected sealed class Table
    {
        public required StrapCard Card { get; init; }
        public required Label[] Header { get; init; }
        public required string[] HeaderText { get; init; }
        public required Label[][] Cells { get; init; }
        public required string[][] Text { get; init; }
        public required float[] Weights { get; init; }
        public int Top { get; set; }
        public int RowHeight { get; set; }
        public int RightReserve { get; set; }
    }

    /// <summary>"Learn More": Why Does YTZStrap Need This? (Form1 shows the page's topics).</summary>
    public event EventHandler? LearnMoreRequested;

    protected StrapButton AddLearnMore(StrapCard card)
    {
        StrapButton b = AddButton(card, "btnYtzLearnMore" + GetType().Name.Replace("Control", string.Empty), "Learn More", StrapButton.ButtonKind.Secondary,
            "Why Does " + AppBrand.Name + " Need This? What it is, why, and whether it is stored, uploaded or encrypted.");
        b.Click += (_, _) => LearnMoreRequested?.Invoke(this, EventArgs.Empty);
        return b;
    }

    protected Table AddTable(StrapCard card, string[] headers, float[] weights, int rows)
    {
        var header = headers.Select(h =>
        {
            Label l = NewLabel(h, StrapFonts.Small, "muted");
            card.Controls.Add(l);
            return l;
        }).ToArray();
        var cells = new Label[rows][];
        var text = new string[rows][];
        for (int r = 0; r < rows; r++)
        {
            cells[r] = new Label[headers.Length];
            text[r] = new string[headers.Length];
            for (int c = 0; c < headers.Length; c++)
            {
                cells[r][c] = NewLabel(string.Empty, c == 0 ? StrapFonts.BodySemibold : StrapFonts.Body, "dynamic");
                text[r][c] = string.Empty;
                card.Controls.Add(cells[r][c]);
            }
        }

        return new Table { Card = card, Header = header, HeaderText = headers, Cells = cells, Text = text, Weights = weights };
    }

    protected void SetCells(Table t, int row, IReadOnlyList<string> values, Color? color = null, IReadOnlyList<Color?>? colors = null, string? tip = null)
    {
        if (row < 0 || row >= t.Cells.Length) return;
        for (int c = 0; c < t.Cells[row].Length; c++)
        {
            string v = c < values.Count ? values[c] ?? string.Empty : string.Empty;
            t.Text[row][c] = v;
            Label l = t.Cells[row][c];
            l.ForeColor = colors != null && c < colors.Count && colors[c] is Color own ? own : color ?? (c == 0 ? StrapPalette.Text : StrapPalette.Muted);
            Fit(l, v);
            Tips.SetToolTip(l, tip ?? v);
        }
    }

    protected void ClearRows(Table t, int from)
    {
        for (int r = from; r < t.Cells.Length; r++) SetCells(t, r, Array.Empty<string>());
    }

    protected void LayoutTable(Table t, int top, int rowHeight, int rightReserve = 0)
    {
        t.Top = top;
        t.RowHeight = rowHeight;
        t.RightReserve = rightReserve;
        int inner = t.Card.Width - S(28) - rightReserve;
        float sum = t.Weights.Sum();
        int[] xs = new int[t.Weights.Length + 1];
        xs[0] = S(14);
        for (int c = 0; c < t.Weights.Length; c++) xs[c + 1] = xs[c] + (int)(inner * t.Weights[c] / sum);

        int headH = StrapFonts.Small.Height + S(4);
        for (int c = 0; c < t.Header.Length; c++)
        {
            t.Header[c].SetBounds(xs[c], top, xs[c + 1] - xs[c] - S(8), headH);
            Fit(t.Header[c], t.HeaderText[c]);
        }

        int y0 = top + headH + S(2);
        for (int r = 0; r < t.Cells.Length; r++)
        {
            for (int c = 0; c < t.Cells[r].Length; c++)
            {
                t.Cells[r][c].SetBounds(xs[c], y0 + r * S(rowHeight), xs[c + 1] - xs[c] - S(8), S(rowHeight) - S(2));
                Fit(t.Cells[r][c], t.Text[r][c]);
            }
        }
    }

    /// <summary>The y of a table row (for buttons beside it).</summary>
    protected int RowTop(Table t, int row) => t.Top + StrapFonts.Small.Height + S(6) + row * S(t.RowHeight);

    protected (Label Caption, Label Value)[] AddTiles(StrapCard card, string[] captions)
    {
        return captions.Select((c, i) =>
        {
            Label cap = NewLabel(c, StrapFonts.Small, "muted");
            Label val = NewLabel("--", StrapFonts.Value, "dynamic");
            val.Name = card.Title.Replace(" ", string.Empty) + "Tile" + i;
            card.Controls.Add(cap);
            card.Controls.Add(val);
            return (cap, val);
        }).ToArray();
    }

    protected void LayoutTiles((Label Caption, Label Value)[] tiles, string[] captions, string[] values, int left, int width, int top)
    {
        int each = width / Math.Max(1, tiles.Length);
        int capH = StrapFonts.Small.Height + S(2);
        int valH = StrapFonts.Value.Height + S(4);
        for (int i = 0; i < tiles.Length; i++)
        {
            int x = left + i * each;
            tiles[i].Caption.SetBounds(x, top, each - S(8), capH);
            Fit(tiles[i].Caption, captions[i]);
            tiles[i].Value.SetBounds(x, top + capH, each - S(8), valH);
            Fit(tiles[i].Value, values[i]);
        }
    }

    protected StrapButton AddButton(StrapCard card, string name, string text, StrapButton.ButtonKind kind, string tip)
    {
        var b = new StrapButton { Name = name, Text = text, Kind = kind };
        Tips.SetToolTip(b, tip);
        card.Controls.Add(b);
        return b;
    }

    /// <summary>Right-aligned buttons in a row; returns the left edge of the first one.</summary>
    protected int LayoutButtonsRight(StrapCard card, int top, params StrapButton[] buttons)
    {
        int x = card.Width - S(16);
        foreach (StrapButton b in buttons.Reverse())
        {
            int w = Math.Max(S(120), TextRenderer.MeasureText(b.Text, b.Font).Width + S(36));
            x -= w;
            b.SetBounds(x, top, w, S(32));
            x -= S(8);
        }

        return x;
    }

    protected static string When(DateTime? utc) => utc is DateTime t ? t.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture) : "--";

    protected static string Ago(DateTime? utc, DateTime nowUtc)
    {
        if (utc is not DateTime t) return "never";
        TimeSpan d = nowUtc - t;
        return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? (int)d.TotalMinutes + " min ago" : d.TotalDays < 1 ? (int)d.TotalHours + " h ago" : (int)d.TotalDays + " d ago";
    }
}

// =========================================================================
// Security Audit + Transparency Score
// =========================================================================

/// <summary>v3.0 Security &amp; Transparency > Audit: the Security Audit, its Security Score and the Transparency Score.</summary>
public sealed class SecurityAuditControl : TrustDashboardBase
{
    private const int CheckRows = 10;
    private const int ChecksHeight = 300;
    private static readonly string[] TileCaptions = { "Security Score", "Transparency", "Passed", "Warnings", "Failures" };

    private readonly StrapCard _summary;
    private readonly StrapCard _checks;
    private readonly StrapCard _score;
    private readonly (Label Caption, Label Value)[] _tiles;
    private readonly string[] _tileText = { "--", "--", "--", "--", "--" };
    private readonly Label _note;
    private string _noteText = "Press Run Audit: it reads files, folder permissions and the registry, and changes nothing.";
    private readonly StrapButton _run;
    private readonly StrapButton _report;
    private readonly StrapButton _learn;
    private readonly Table _table;
    private readonly AuditFix[] _fixes = new AuditFix[CheckRows];
    private readonly (Label Mark, Label Name, Label Detail)[] _items = new (Label, Label, Label)[8];
    private readonly string[][] _itemText = new string[8][];

    public event EventHandler? RunRequested;
    public event EventHandler? ReportRequested;
    public event EventHandler<AuditFix>? FixRequested;

    public SecurityAuditControl()
    {
        _summary = AddCard("Security Audit", "A read-only self-check that proves the security claims; it changes nothing");
        _checks = AddCard("Checks", "Pass, Warning or Failure. Click a recommendation to go to its fix");
        _score = AddCard("Transparency Score", "How much of what " + AppBrand.Name + " does you can see and verify");
        _tiles = AddTiles(_summary, TileCaptions);
        _note = NewLabel(_noteText, StrapFonts.Small, "muted");
        _summary.Controls.Add(_note);
        _run = AddButton(_summary, "btnYtzRunAudit", "Run Audit", StrapButton.ButtonKind.Primary, "Runs every check now (also compares this exe with the published release when online and Privacy Mode is off).");
        _report = AddButton(_summary, "btnYtzTransparencyReport", "Transparency Report", StrapButton.ButtonKind.Secondary, "Saves Transparency_Report.md and .html: launches, audit, network, data and changes, scrubbed for sharing.");
        _learn = AddLearnMore(_summary);
        _run.Click += (_, _) => RunRequested?.Invoke(this, EventArgs.Empty);
        _report.Click += (_, _) => ReportRequested?.Invoke(this, EventArgs.Empty);

        _table = AddTable(_checks, new[] { "Check", "Status", "Result", "Recommendation" }, new[] { 0.21f, 0.10f, 0.37f, 0.32f }, CheckRows);
        for (int r = 0; r < CheckRows; r++)
        {
            int row = r;
            Label fix = _table.Cells[r][3];
            fix.Cursor = Cursors.Hand;
            fix.Click += (_, _) =>
            {
                if (_fixes[row] != AuditFix.None) FixRequested?.Invoke(this, _fixes[row]);
            };
        }

        for (int i = 0; i < _items.Length; i++)
        {
            _items[i] = (NewLabel(string.Empty, StrapFonts.BodySemibold, "dynamic"), NewLabel(string.Empty, StrapFonts.BodySemibold, "text"), NewLabel(string.Empty, StrapFonts.Small, "muted"));
            _itemText[i] = new[] { string.Empty, string.Empty, string.Empty };
            _score.Controls.Add(_items[i].Mark);
            _score.Controls.Add(_items[i].Name);
            _score.Controls.Add(_items[i].Detail);
        }

        LayoutPage();
    }

    public void SetBusy(bool busy)
    {
        _run.Enabled = _report.Enabled = !busy;
        _run.Text = busy ? "Checking…" : "Run Audit";
        LayoutPage();
    }

    public void ShowReport(SecurityAuditReport report)
    {
        if (IsDisposed) return;
        bool ran = report.TakenUtc != DateTime.MinValue;
        _tileText[0] = ran ? report.Score.ToString(CultureInfo.InvariantCulture) : "--";
        _tileText[1] = ran ? report.TransparencyScore.ToString(CultureInfo.InvariantCulture) : "--";
        _tileText[2] = ran ? report.Passed.ToString(CultureInfo.InvariantCulture) : "--";
        _tileText[3] = ran ? report.Warnings.ToString(CultureInfo.InvariantCulture) : "--";
        _tileText[4] = ran ? report.Failures.ToString(CultureInfo.InvariantCulture) : "--";
        _tiles[0].Value.ForeColor = ran ? HealthScore.ColorOf(HealthScore.BandOf(report.Score)) : StrapPalette.Muted;
        _tiles[1].Value.ForeColor = ran ? HealthScore.ColorOf(HealthScore.BandOf(report.TransparencyScore)) : StrapPalette.Muted;
        _tiles[2].Value.ForeColor = ran ? StrapPalette.Emerald : StrapPalette.Muted;
        _tiles[3].Value.ForeColor = ran && report.Warnings > 0 ? StrapPalette.Amber : StrapPalette.Muted;
        _tiles[4].Value.ForeColor = ran && report.Failures > 0 ? StrapPalette.Coral : StrapPalette.Muted;
        _noteText = ran ? report.Summary + "  ·  checked " + When(report.TakenUtc) + (report.ExeSha256.Length > 0 ? "  ·  exe SHA-256 " + report.ExeSha256[..12] + "…" : string.Empty) : _noteText;
        Tips.SetToolTip(_note, ran && report.ExeSha256.Length > 0 ? "SHA-256 of the running " + AppBrand.ExeName + ": " + report.ExeSha256 : _noteText);

        for (int r = 0; r < CheckRows; r++)
        {
            if (r >= report.Checks.Count)
            {
                SetCells(_table, r, Array.Empty<string>());
                _fixes[r] = AuditFix.None;
                continue;
            }

            AuditCheck c = report.Checks[r];
            bool problem = c.Level is HealthLevel.Warning or HealthLevel.Critical;
            _fixes[r] = problem ? c.Fix : AuditFix.None;
            string rec = problem ? (c.Remediation.Length > 0 ? c.Remediation : "--") : c.Detail;
            SetCells(_table, r, new[] { c.Name, c.LevelText, c.Result, rec }, null,
                new Color?[] { StrapPalette.Text, LevelColor(c.Level), StrapPalette.Text, problem && c.Fix != AuditFix.None ? StrapPalette.Accent : StrapPalette.Muted },
                c.Name + ": " + c.Result + (c.Detail.Length > 0 ? "\n" + c.Detail : string.Empty) + (problem && c.Remediation.Length > 0 ? "\nFix: " + c.Remediation : string.Empty));
        }

        for (int i = 0; i < _items.Length; i++)
        {
            TransparencyItem? t = i < report.Transparency.Count ? report.Transparency[i] : null;
            _itemText[i] = t == null ? new[] { string.Empty, string.Empty, string.Empty }
                : new[] { t.Level == HealthLevel.Good ? "✓" : t.Level == HealthLevel.Warning ? "!" : "✗", t.Name, t.Detail };
            _items[i].Mark.ForeColor = t == null ? StrapPalette.Muted : LevelColor(t.Level);
            Tips.SetToolTip(_items[i].Detail, t?.Detail ?? string.Empty);
        }

        LayoutPage();
    }

    protected override void LayoutPage()
    {
        if (_items == null || _items[^1].Detail == null) return; // During construction.
        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            _summary.SetBounds(0, 0, width, S(SummaryHeight));
            _checks.SetBounds(0, S(SummaryHeight) + gap, width, S(ChecksHeight));
            int scoreTop = S(SummaryHeight + ChecksHeight) + 2 * gap;
            _score.SetBounds(0, scoreTop, width, Math.Max(S(120), S(DesignHeight) - scoreTop));

            int left = LayoutButtonsRight(_summary, _summary.ContentTop - S(6), _run, _report, _learn);
            LayoutTiles(_tiles, TileCaptions, _tileText, S(16), left - S(28), _summary.ContentTop - S(8));
            int noteTop = _summary.ContentTop - S(8) + StrapFonts.Small.Height + StrapFonts.Value.Height + S(8);
            _note.SetBounds(S(16), noteTop, width - S(32), StrapFonts.Small.Height + S(3));
            Fit(_note, _noteText);

            LayoutTable(_table, _checks.ContentTop - S(4), 22);

            int half = (width - S(28)) / 2;
            int rowH = S(23);
            int top = _score.ContentTop - S(4);
            for (int i = 0; i < _items.Length; i++)
            {
                int col = i / 4, row = i % 4;
                int x = S(14) + col * half;
                int y = top + row * rowH;
                _items[i].Mark.SetBounds(x, y, S(18), rowH - S(2));
                Fit(_items[i].Mark, _itemText[i][0]);
                _items[i].Name.SetBounds(x + S(20), y, S(190), rowH - S(2));
                Fit(_items[i].Name, _itemText[i][1]);
                _items[i].Detail.SetBounds(x + S(214), y, half - S(222), rowH - S(2));
                Fit(_items[i].Detail, _itemText[i][2]);
            }
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }
}

// =========================================================================
// Network Activity
// =========================================================================

/// <summary>v3.0 Security &amp; Transparency > Network: every request, grouped by host and feature, with the 24-hour summary and daily statistics.</summary>
public sealed class NetworkActivityControl : TrustDashboardBase
{
    private const int NetSummaryHeight = 128;
    private const int MiddleHeight = 200;
    private const int GroupRows = 7;
    private const int RecentRows = 9;
    private static readonly string[] TileCaptions = { "Requests (24 h)", "Hosts", "Failed", "Blocked", "Undocumented" };

    private readonly StrapCard _summary;
    private readonly StrapCard _hosts;
    private readonly StrapCard _features;
    private readonly StrapCard _daily;
    private readonly StrapCard _recent;
    private readonly (Label Caption, Label Value)[] _tiles;
    private readonly string[] _tileText = { "--", "--", "--", "--", "--" };
    private readonly Label _headline;
    private string _headlineText = "Collecting…";
    private readonly StrapButton _refresh;
    private readonly StrapButton _export;
    private readonly StrapButton _learn;
    private readonly Table _hostTable;
    private readonly Table _featureTable;
    private readonly Table _dailyTable;
    private readonly Table _recentTable;

    public event EventHandler? RefreshRequested;
    public event EventHandler? ExportRequested;

    public NetworkActivityControl()
    {
        _summary = AddCard("Network Activity", "Every request " + AppBrand.Name + " makes. Never headers, cookies, tokens, authorization data or bodies");
        _hosts = AddCard("By Host (24 h)", "Undocumented hosts are shown in red");
        _features = AddCard("By Feature (24 h)", "What made the requests");
        _daily = AddCard("Daily Statistics", "The last 7 days");
        _recent = AddCard("Recent Requests", "Newest first: time, host, feature, method, status, duration and size");
        _tiles = AddTiles(_summary, TileCaptions);
        _headline = NewLabel(_headlineText, StrapFonts.Small, "muted");
        _summary.Controls.Add(_headline);
        _refresh = AddButton(_summary, "btnYtzNetRefresh", "Refresh", StrapButton.ButtonKind.Secondary, "Reads the activity log again.");
        _export = AddButton(_summary, "btnYtzNetExport", "Export", StrapButton.ButtonKind.Secondary, "Saves the 24-hour and 7-day summary as a text file (no contents, no addresses).");
        _learn = AddLearnMore(_summary);
        _refresh.Click += (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty);
        _export.Click += (_, _) => ExportRequested?.Invoke(this, EventArgs.Empty);

        _hostTable = AddTable(_hosts, new[] { "Host", "Requests", "Feature" }, new[] { 0.50f, 0.16f, 0.34f }, GroupRows);
        _featureTable = AddTable(_features, new[] { "Feature", "Requests", "Failed" }, new[] { 0.56f, 0.24f, 0.20f }, GroupRows);
        _dailyTable = AddTable(_daily, new[] { "Day", "Requests", "Hosts", "Undoc." }, new[] { 0.36f, 0.24f, 0.18f, 0.22f }, GroupRows);
        _recentTable = AddTable(_recent, new[] { "Time", "Host", "Feature", "Method", "Status", "Duration", "Size" }, new[] { 0.11f, 0.27f, 0.17f, 0.08f, 0.17f, 0.10f, 0.10f }, RecentRows);
        LayoutPage();
    }

    public void ShowActivity(IReadOnlyList<NetworkActivityRecord> day, IReadOnlyList<NetworkActivityRecord> week, DateTime nowUtc, bool privacyMode)
    {
        if (IsDisposed) return;
        NetworkSummary s = NetworkActivityLog.Summarize(day);
        _tileText[0] = s.Requests.ToString(CultureInfo.InvariantCulture);
        _tileText[1] = s.ByHost.Count.ToString(CultureInfo.InvariantCulture);
        _tileText[2] = s.Failed.ToString(CultureInfo.InvariantCulture);
        _tileText[3] = s.Blocked.ToString(CultureInfo.InvariantCulture);
        _tileText[4] = s.UnexpectedHosts.Count.ToString(CultureInfo.InvariantCulture);
        _tiles[0].Value.ForeColor = StrapPalette.Text;
        _tiles[2].Value.ForeColor = s.Failed > 0 ? StrapPalette.Amber : StrapPalette.Muted;
        _tiles[3].Value.ForeColor = s.Blocked > 0 ? StrapPalette.Blue : StrapPalette.Muted;
        _tiles[4].Value.ForeColor = s.UnexpectedHosts.Count > 0 ? StrapPalette.Coral : StrapPalette.Emerald;
        _headlineText = s.Headline + "  ·  received " + NetworkActivityLog.FormatBytes(s.Bytes) + (privacyMode ? "  ·  Privacy Mode on: only Roblox is contacted" : string.Empty);
        _headline.ForeColor = s.UnexpectedHosts.Count > 0 ? StrapPalette.Coral : StrapPalette.Muted;

        for (int r = 0; r < GroupRows; r++)
        {
            if (r < s.ByHost.Count)
            {
                NetworkGroup g = s.ByHost[r];
                DocumentedHost? doc = TrustCatalog.FindHost(g.Name);
                SetCells(_hostTable, r, new[] { g.Name, g.Requests.ToString(CultureInfo.InvariantCulture), doc?.Feature ?? "Not documented" }, null,
                    new Color?[] { g.Documented ? StrapPalette.Text : StrapPalette.Coral, StrapPalette.Text, g.Documented ? StrapPalette.Muted : StrapPalette.Coral },
                    doc == null ? g.Name + ": NOT on the documented host list." : g.Name + ": " + doc.Purpose + ". Sent: " + doc.Sent + ". " + doc.TurnOff + ".");
            }
            else SetCells(_hostTable, r, r == 0 ? new[] { "No requests yet", string.Empty, string.Empty } : Array.Empty<string>());

            if (r < s.ByFeature.Count)
            {
                NetworkGroup g = s.ByFeature[r];
                SetCells(_featureTable, r, new[] { g.Name, g.Requests.ToString(CultureInfo.InvariantCulture), g.Failed.ToString(CultureInfo.InvariantCulture) }, null,
                    new Color?[] { StrapPalette.Text, StrapPalette.Text, g.Failed > 0 ? StrapPalette.Amber : StrapPalette.Muted });
            }
            else SetCells(_featureTable, r, Array.Empty<string>());
        }

        IReadOnlyList<NetworkDay> days = NetworkActivityLog.Daily(week, nowUtc, GroupRows);
        for (int r = 0; r < GroupRows; r++)
        {
            NetworkDay d = days[r];
            SetCells(_dailyTable, r, new[] { r == 0 ? "Today" : d.DayLocal.ToString("ddd d MMM", CultureInfo.CurrentCulture), d.Requests.ToString(CultureInfo.InvariantCulture),
                d.Hosts.ToString(CultureInfo.InvariantCulture), d.Unexpected.ToString(CultureInfo.InvariantCulture) }, null,
                new Color?[] { StrapPalette.Text, StrapPalette.Text, StrapPalette.Muted, d.Unexpected > 0 ? StrapPalette.Coral : StrapPalette.Muted });
        }

        for (int r = 0; r < RecentRows; r++)
        {
            if (r >= day.Count)
            {
                SetCells(_recentTable, r, r == 0 && day.Count == 0 ? new[] { "--", "Nothing in the last 24 hours" } : Array.Empty<string>());
                continue;
            }

            NetworkActivityRecord x = day[r];
            string status = x.Outcome == NetworkActivityLog.OutcomeBlocked ? "Blocked" : x.Status > 0 ? x.Status + (x.Ok ? " OK" : " error") : x.Outcome;
            SetCells(_recentTable, r, new[]
                {
                    x.TimeUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture), x.Host, x.Feature, x.Method, status,
                    x.Outcome == NetworkActivityLog.OutcomeBlocked ? "--" : x.DurationMs + " ms", NetworkActivityLog.FormatBytes(x.Bytes)
                }, null,
                new Color?[] { StrapPalette.Muted, x.Documented ? StrapPalette.Text : StrapPalette.Coral, StrapPalette.Muted, StrapPalette.Muted,
                    x.Outcome == NetworkActivityLog.OutcomeBlocked ? StrapPalette.Blue : x.Ok ? StrapPalette.Emerald : StrapPalette.Amber, StrapPalette.Muted, StrapPalette.Muted });
        }

        LayoutPage();
    }

    protected override void LayoutPage()
    {
        if (_recentTable == null) return;
        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            _summary.SetBounds(0, 0, width, S(NetSummaryHeight));
            int midTop = S(NetSummaryHeight) + gap;
            int w1 = (width - 2 * gap) * 40 / 100, w2 = (width - 2 * gap) * 27 / 100, w3 = width - 2 * gap - w1 - w2;
            _hosts.SetBounds(0, midTop, w1, S(MiddleHeight));
            _features.SetBounds(w1 + gap, midTop, w2, S(MiddleHeight));
            _daily.SetBounds(w1 + w2 + 2 * gap, midTop, w3, S(MiddleHeight));
            int recentTop = midTop + S(MiddleHeight) + gap;
            _recent.SetBounds(0, recentTop, width, Math.Max(S(200), S(DesignHeight) - recentTop));

            int left = LayoutButtonsRight(_summary, _summary.ContentTop - S(6), _refresh, _export, _learn);
            LayoutTiles(_tiles, TileCaptions, _tileText, S(16), left - S(28), _summary.ContentTop - S(8));
            _headline.SetBounds(S(16), _summary.ContentTop - S(8) + StrapFonts.Small.Height + StrapFonts.Value.Height + S(10), width - S(32), StrapFonts.Small.Height + S(3));
            Fit(_headline, _headlineText);

            LayoutTable(_hostTable, _hosts.ContentTop - S(6), 18);
            LayoutTable(_featureTable, _features.ContentTop - S(6), 18);
            LayoutTable(_dailyTable, _daily.ContentTop - S(6), 18);
            LayoutTable(_recentTable, _recent.ContentTop - S(6), 18);
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }
}

// =========================================================================
// Data Access
// =========================================================================

/// <summary>v3.0 Security &amp; Transparency > Data Access: files stored and data read, with export.</summary>
public sealed class DataAccessControl : TrustDashboardBase
{
    private const int ListRows = 16;
    private static readonly string[] TileCaptions = { "Files & Folders", "Total Size", "Encrypted", "Undocumented", "Data Read" };

    private readonly StrapCard _summary;
    private readonly StrapCard _list;
    private readonly (Label Caption, Label Value)[] _tiles;
    private readonly string[] _tileText = { "--", "--", "--", "--", "--" };
    private readonly Label _note;
    private string _noteText = "Reading names, sizes and dates (file contents are never read)…";
    private readonly StrapButton _open;
    private readonly StrapButton _export;
    private readonly StrapButton _learn;
    private readonly StrapSegmented _view;
    private readonly StrapButton _prev;
    private readonly StrapButton _next;
    private readonly Label _page;
    private string _pageText = string.Empty;
    private readonly Table _stored;
    private readonly Table _read;
    private DataInventory? _data;
    private int _offset;

    public event EventHandler? OpenFolderRequested;
    public event EventHandler? ExportRequested;

    public DataAccessControl()
    {
        _summary = AddCard("Data Access", "Everything " + AppBrand.Name + " stores and reads on this PC, with live facts. Nothing is uploaded");
        _list = AddCard("What, Why and When", "Files stored and data read");
        _tiles = AddTiles(_summary, TileCaptions);
        _note = NewLabel(_noteText, StrapFonts.Small, "muted");
        _summary.Controls.Add(_note);
        _open = AddButton(_summary, "btnYtzDataOpen", "Open StrapData", StrapButton.ButtonKind.Secondary, "Opens the StrapData folder in File Explorer.");
        _export = AddButton(_summary, "btnYtzDataExport", "Export", StrapButton.ButtonKind.Secondary, "Saves this inventory as a text file (names, sizes, purposes; scrubbed).");
        _learn = AddLearnMore(_summary);
        _open.Click += (_, _) => OpenFolderRequested?.Invoke(this, EventArgs.Empty);
        _export.Click += (_, _) => ExportRequested?.Invoke(this, EventArgs.Empty);

        _view = new StrapSegmented { Name = "segYtzDataView" };
        _view.SetItems(new[] { "Files Stored", "Data Read" }, 0);
        _view.SelectedIndexChanged += (_, _) =>
        {
            _offset = 0;
            ShowList();
        };
        _list.Controls.Add(_view);
        _prev = AddButton(_list, "btnYtzDataPrev", "‹", StrapButton.ButtonKind.Secondary, "Previous page");
        _next = AddButton(_list, "btnYtzDataNext", "›", StrapButton.ButtonKind.Secondary, "Next page");
        _prev.Click += (_, _) =>
        {
            _offset = Math.Max(0, _offset - ListRows);
            ShowList();
        };
        _next.Click += (_, _) =>
        {
            _offset += ListRows;
            ShowList();
        };
        _page = NewLabel(string.Empty, StrapFonts.Small, "muted");
        _page.TextAlign = ContentAlignment.MiddleRight;
        _list.Controls.Add(_page);

        _stored = AddTable(_list, new[] { "Name", "Type", "Size", "Purpose", "Protection", "Modified" }, new[] { 0.21f, 0.08f, 0.09f, 0.29f, 0.22f, 0.11f }, ListRows);
        _read = AddTable(_list, new[] { "Category", "What", "Why", "When", "Last Read" }, new[] { 0.12f, 0.33f, 0.32f, 0.12f, 0.11f }, ListRows);
        LayoutPage();
        ShowList();
    }

    public void ShowInventory(DataInventory data)
    {
        if (IsDisposed) return;
        _data = data;
        _tileText[0] = data.Stored.Count.ToString(CultureInfo.InvariantCulture);
        _tileText[1] = NetworkActivityLog.FormatBytes(data.TotalBytes);
        _tileText[2] = data.Stored.Count(s => s.Sensitive).ToString(CultureInfo.InvariantCulture);
        _tileText[3] = data.Undocumented.ToString(CultureInfo.InvariantCulture);
        _tileText[4] = data.Read.Count.ToString(CultureInfo.InvariantCulture);
        _tiles[3].Value.ForeColor = data.Undocumented > 0 ? StrapPalette.Coral : StrapPalette.Emerald;
        _tiles[2].Value.ForeColor = StrapPalette.Emerald;
        _noteText = "Secrets (cookies, backup key) are encrypted with DPAPI / AES-256-GCM  ·  read " + When(data.TakenUtc) + "  ·  file contents were not read";
        ShowList();
    }

    private void ShowList()
    {
        bool files = _view.SelectedIndex != 1;
        foreach (Label l in _stored.Header.Concat(_stored.Cells.SelectMany(r => r))) l.Visible = files;
        foreach (Label l in _read.Header.Concat(_read.Cells.SelectMany(r => r))) l.Visible = !files;
        int total = _data == null ? 0 : files ? _data.Stored.Count : _data.Read.Count;
        _offset = Math.Clamp(_offset, 0, Math.Max(0, total - 1) / ListRows * ListRows);

        for (int r = 0; r < ListRows; r++)
        {
            int i = _offset + r;
            if (_data == null || i >= total)
            {
                SetCells(files ? _stored : _read, r, r == 0 && _data == null ? new[] { "Reading…" } : Array.Empty<string>());
                continue;
            }

            if (files)
            {
                StoredItem s = _data.Stored[i];
                string name = (s.Location == DocumentedFile.StrapData ? "StrapData\\" : string.Empty) + s.Name;
                SetCells(_stored, r, new[] { name, s.Type, NetworkActivityLog.FormatBytes(s.Bytes), s.Purpose, s.Protection, When(s.LastModifiedUtc) }, null,
                    new Color?[] { s.Documented ? StrapPalette.Text : StrapPalette.Coral, StrapPalette.Muted, StrapPalette.Muted, s.Documented ? StrapPalette.Text : StrapPalette.Coral,
                        s.Sensitive ? StrapPalette.Emerald : StrapPalette.Muted, StrapPalette.Muted },
                    name + "\n" + s.Purpose + "\nProtection: " + s.Protection + (s.Type == "Folder" ? "\n" + s.Files + " files" : string.Empty) + (s.Documented ? string.Empty : "\nNot on the documented file list."));
            }
            else
            {
                ReadItem x = _data.Read[i];
                SetCells(_read, r, new[] { x.Read.Category, x.Read.What, x.Read.Why, x.Read.When, x.LastUtc == null ? "Not yet" : Ago(x.LastUtc, DateTime.UtcNow) }, null,
                    new Color?[] { StrapPalette.Muted, StrapPalette.Text, StrapPalette.Muted, StrapPalette.Muted, StrapPalette.Muted },
                    x.Read.What + "\nWhy: " + x.Read.Why + "\nFeature: " + x.Read.Feature + "\nWhen: " + x.Read.When + "\nNever uploaded.");
            }
        }

        _prev.Enabled = _offset > 0;
        _next.Enabled = _offset + ListRows < total;
        _pageText = total == 0 ? string.Empty : (_offset + 1) + "–" + Math.Min(total, _offset + ListRows) + " of " + total;
        LayoutPage();
    }

    protected override void LayoutPage()
    {
        if (_read == null) return;
        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            _summary.SetBounds(0, 0, width, S(SummaryHeight));
            int listTop = S(SummaryHeight) + gap;
            _list.SetBounds(0, listTop, width, Math.Max(S(300), S(DesignHeight) - listTop));

            int left = LayoutButtonsRight(_summary, _summary.ContentTop - S(6), _open, _export, _learn);
            LayoutTiles(_tiles, TileCaptions, _tileText, S(16), left - S(28), _summary.ContentTop - S(8));
            _note.SetBounds(S(16), _summary.ContentTop - S(8) + StrapFonts.Small.Height + StrapFonts.Value.Height + S(8), width - S(32), StrapFonts.Small.Height + S(3));
            Fit(_note, _noteText);

            int segW = Math.Min(S(260), _view.PreferredContentWidth() + S(8));
            _next.SetBounds(_list.Width - S(16) - S(36), S(12), S(36), S(30));
            _prev.SetBounds(_next.Left - S(6) - S(36), S(12), S(36), S(30));
            _page.SetBounds(_prev.Left - S(8) - S(110), S(16), S(110), S(22));
            Fit(_page, _pageText);
            _view.SetBounds(_page.Left - S(12) - segW, S(12), segW, S(30));

            LayoutTable(_stored, _list.ContentTop - S(4), 22);
            LayoutTable(_read, _list.ContentTop - S(4), 22);
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }
}

// =========================================================================
// System Change Ledger
// =========================================================================

/// <summary>v3.0 Security &amp; Transparency > Changes: every change YTZStrap made, Restore This Change and Preview Uninstall.</summary>
public sealed class ChangeLedgerControl : TrustDashboardBase
{
    private const int ListRows = 12;
    private static readonly string[] TileCaptions = { "Changes", "Restorable", "Windows Values", "Last Change" };

    private readonly StrapCard _summary;
    private readonly StrapCard _list;
    private readonly (Label Caption, Label Value)[] _tiles;
    private readonly string[] _tileText = { "--", "--", "--", "--" };
    private readonly Label _note;
    private string _noteText = "Built from the Windows backup, the graphics preference backup, the link handler, the client copy and Install.";
    private readonly StrapButton _preview;
    private readonly StrapButton _refresh;
    private readonly StrapButton _learn;
    private readonly Table _table;
    private readonly StrapButton[] _restore = new StrapButton[ListRows];
    private IReadOnlyList<SystemChange> _changes = Array.Empty<SystemChange>();

    public event EventHandler? PreviewUninstallRequested;
    public event EventHandler? RefreshRequested;
    public event EventHandler<SystemChange>? RestoreRequested;

    public ChangeLedgerControl()
    {
        _summary = AddCard("System Change Ledger", "Everything " + AppBrand.Name + " changed on this PC, and how to undo each change");
        _list = AddCard("Changes", "What changed, when, why, and whether it can be restored");
        _tiles = AddTiles(_summary, TileCaptions);
        _note = NewLabel(_noteText, StrapFonts.Small, "muted");
        _summary.Controls.Add(_note);
        _preview = AddButton(_summary, "btnYtzPreviewUninstall", "Preview Uninstall", StrapButton.ButtonKind.Secondary, "Shows, step by step, what Uninstall will put back. Nothing is changed.");
        _refresh = AddButton(_summary, "btnYtzChangesRefresh", "Refresh", StrapButton.ButtonKind.Secondary, "Reads every backup and the link handler again.");
        _learn = AddLearnMore(_summary);
        _preview.Click += (_, _) => PreviewUninstallRequested?.Invoke(this, EventArgs.Empty);
        _refresh.Click += (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty);

        _table = AddTable(_list, new[] { "Area", "Changed", "When", "Why", "Restore Available" }, new[] { 0.15f, 0.25f, 0.11f, 0.27f, 0.22f }, ListRows);
        for (int r = 0; r < ListRows; r++)
        {
            int row = r;
            _restore[r] = AddButton(_list, "btnYtzRestoreChange" + r, "Restore", StrapButton.ButtonKind.Secondary, "Restore This Change");
            _restore[r].Visible = false;
            _restore[r].Click += (_, _) =>
            {
                if (row < _changes.Count) RestoreRequested?.Invoke(this, _changes[row]);
            };
        }

        LayoutPage();
    }

    public void SetBusy(bool busy)
    {
        _preview.Enabled = _refresh.Enabled = !busy;
        foreach (StrapButton b in _restore) b.Enabled = !busy;
    }

    public void ShowChanges(IReadOnlyList<SystemChange> changes, int windowsValues)
    {
        if (IsDisposed) return;
        _changes = changes;
        _tileText[0] = changes.Count.ToString(CultureInfo.InvariantCulture);
        _tileText[1] = changes.Count(c => c.RestoreAvailable) + " of " + changes.Count;
        _tileText[2] = windowsValues.ToString(CultureInfo.InvariantCulture);
        DateTime? last = changes.Where(c => c.WhenUtc != null).Select(c => c.WhenUtc).DefaultIfEmpty(null).Max();
        _tileText[3] = last is DateTime l ? l.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture) : "--";
        _tiles[1].Value.ForeColor = changes.All(c => c.RestoreAvailable) ? StrapPalette.Emerald : StrapPalette.Amber;

        for (int r = 0; r < ListRows; r++)
        {
            if (r >= changes.Count)
            {
                SetCells(_table, r, r == 0 ? new[] { "Nothing", AppBrand.Name + " has not changed anything outside its own folders" } : Array.Empty<string>());
                _restore[r].Visible = false;
                continue;
            }

            SystemChange c = changes[r];
            SetCells(_table, r, new[] { c.Area, c.Changed, When(c.WhenUtc), c.Why, (c.RestoreAvailable ? "Yes · " : "No · ") + c.RestoreNote }, null,
                new Color?[] { StrapPalette.Text, StrapPalette.Text, StrapPalette.Muted, StrapPalette.Muted, c.RestoreAvailable ? StrapPalette.Emerald : StrapPalette.Coral },
                c.Area + ": " + c.Changed + "\nWhy: " + c.Why + "\nRestore: " + c.RestoreNote);
            bool can = c.RestoreAvailable && c.Restore is not ChangeRestore.None;
            _restore[r].Visible = can;
            _restore[r].Text = c.Restore == ChangeRestore.Uninstall ? "Uninstall…" : "Restore";
            Tips.SetToolTip(_restore[r], "Restore This Change: " + c.RestoreNote);
        }

        LayoutPage();
    }

    protected override void LayoutPage()
    {
        if (_restore[^1] == null) return;
        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            _summary.SetBounds(0, 0, width, S(SummaryHeight));
            int listTop = S(SummaryHeight) + gap;
            _list.SetBounds(0, listTop, width, Math.Max(S(300), S(DesignHeight) - listTop));

            int left = LayoutButtonsRight(_summary, _summary.ContentTop - S(6), _preview, _refresh, _learn);
            LayoutTiles(_tiles, TileCaptions, _tileText, S(16), left - S(28), _summary.ContentTop - S(8));
            _note.SetBounds(S(16), _summary.ContentTop - S(8) + StrapFonts.Small.Height + StrapFonts.Value.Height + S(8), width - S(32), StrapFonts.Small.Height + S(3));
            Fit(_note, _noteText);

            int buttonW = S(104);
            LayoutTable(_table, _list.ContentTop - S(4), 30, buttonW + S(12));
            for (int r = 0; r < ListRows; r++)
            {
                _restore[r].SetBounds(_list.Width - S(16) - buttonW, RowTop(_table, r), buttonW, S(26));
            }
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }
}

// =========================================================================
// Launch History + Live Launch Monitor
// =========================================================================

/// <summary>v3.0 Appearance > Launches: the Live Launch Monitor, Launch Success Statistics and Launch History.</summary>
public sealed class LaunchHistoryControl : TrustDashboardBase
{
    private const int TopHeight = 212;
    private const int HistoryRows = 12;
    private static readonly LaunchStage[] Stages = Enum.GetValues<LaunchStage>();
    private static readonly string[] StageNames = { "Ticket Requested", "Launch Started", "Process Detected", "Window Detected", "Joined Server" };
    private static readonly string[] StatNames = { "Success Rate", "Last 7 Days", "Last 30 Days", "To Process", "To In-Game", "Enhanced", "RobloxPlayerBeta", "Standard", "Top Account", "Most Failures" };

    private readonly StrapCard _monitor;
    private readonly StrapCard _stats;
    private readonly StrapCard _history;
    private readonly Label _launch;
    private string _launchText = "No launch in this session yet.";
    private readonly (Label Dot, Label Name, Label Time, Label Note)[] _stages;
    private readonly string[][] _stageText;
    private readonly Row[] _statRows;
    private readonly Table _table;
    private readonly StrapButton _prev;
    private readonly StrapButton _next;
    private readonly StrapButton _export;
    private readonly StrapButton _learn;
    private readonly Label _page;
    private string _pageText = string.Empty;
    private IReadOnlyList<LaunchRecord> _records = Array.Empty<LaunchRecord>();
    private Func<string, string> _name = s => s;
    private int _offset;

    public event EventHandler? ExportRequested;

    public LaunchHistoryControl()
    {
        _monitor = AddCard("Live Launch Monitor", "Each stage of the newest launch, with timings");
        _stats = AddCard("Launch Statistics", "Success by method, account and period");
        _history = AddCard("Launch History", "Every launch, whatever started it");
        _launch = NewLabel(_launchText, StrapFonts.Small, "muted");
        _monitor.Controls.Add(_launch);
        _stages = StageNames.Select(n =>
        {
            var s = (NewLabel("●", StrapFonts.BodySemibold, "dynamic"), NewLabel(n, StrapFonts.Body, "text"), NewLabel("--", StrapFonts.BodySemibold, "dynamic"), NewLabel(string.Empty, StrapFonts.Small, "muted"));
            _monitor.Controls.Add(s.Item1);
            _monitor.Controls.Add(s.Item2);
            _monitor.Controls.Add(s.Item3);
            _monitor.Controls.Add(s.Item4);
            return s;
        }).ToArray();
        _stageText = StageNames.Select(n => new[] { "●", n, "--", string.Empty }).ToArray();
        _statRows = StatNames.Select(n => AddRow(_stats, n)).ToArray();
        foreach (Row r in _statRows)
        {
            r.Name.Font = StrapFonts.Small;
            r.Value.Font = StrapFonts.Small;
        }

        _table = AddTable(_history, new[] { "Time", "Account", "Place", "Method", "Client", "Result", "Join" }, new[] { 0.12f, 0.14f, 0.17f, 0.15f, 0.14f, 0.12f, 0.16f }, HistoryRows);
        _prev = AddButton(_history, "btnYtzLaunchPrev", "‹", StrapButton.ButtonKind.Secondary, "Newer launches");
        _next = AddButton(_history, "btnYtzLaunchNext", "›", StrapButton.ButtonKind.Secondary, "Older launches");
        _export = AddButton(_history, "btnYtzLaunchExport", "Export", StrapButton.ButtonKind.Secondary, "Saves the history and statistics as a text file (scrubbed).");
        _prev.Click += (_, _) =>
        {
            _offset = Math.Max(0, _offset - HistoryRows);
            ShowRows();
        };
        _next.Click += (_, _) =>
        {
            _offset += HistoryRows;
            ShowRows();
        };
        _export.Click += (_, _) => ExportRequested?.Invoke(this, EventArgs.Empty);
        _learn = AddLearnMore(_history);
        _page = NewLabel(string.Empty, StrapFonts.Small, "muted");
        _page.TextAlign = ContentAlignment.MiddleRight;
        _history.Controls.Add(_page);
        LayoutPage();
    }

    /// <summary>name masks aliases and places while Privacy Mode is on.</summary>
    public void ShowHistory(IReadOnlyList<LaunchRecord> records, LaunchRecord? live, DateTime nowUtc, Func<string, string> name)
    {
        if (IsDisposed) return;
        _records = records;
        _name = name;
        ShowMonitor(live ?? records.FirstOrDefault());

        LaunchStatistics s = LaunchStatistics.From(records, nowUtc);
        void Stat(int i, LaunchRate r) => SetRow(_statRows[i], r.Text, r.Launches == 0 ? StrapPalette.Muted : HealthScore.ColorOf(HealthScore.BandOf(r.Percent)), r.Name + ": " + r.Text + ", " + r.Joined + " joined a server.");
        Stat(0, s.All);
        Stat(1, s.Last7Days);
        Stat(2, s.Last30Days);
        SetRow(_statRows[3], LaunchHistoryStore.FormatMs(s.MedianToProcessMs), null, "Median time from the click to the Roblox process.");
        SetRow(_statRows[4], LaunchHistoryStore.FormatMs(s.MedianToJoinMs), null, "Median time from the click to the \"joined server\" line of Roblox's log.");
        for (int m = 0; m < 3; m++) Stat(5 + m, m < s.ByMethod.Count ? s.ByMethod[m] : new LaunchRate("--", 0, 0, 0));
        LaunchRate? top = s.ByAccount.FirstOrDefault();
        SetRow(_statRows[8], top == null ? "--" : name(top.Name) + " · " + top.Text, null,
            string.Join("\n", s.ByAccount.Take(10).Select(a => name(a.Name) + ": " + a.Text)));
        SetRow(_statRows[9], s.TopFailures.Count == 0 ? "None" : s.TopFailures[0].Reason + " (" + s.TopFailures[0].Count + ")", s.TopFailures.Count == 0 ? StrapPalette.Emerald : StrapPalette.Amber,
            s.TopFailures.Count == 0 ? "No failed launches." : string.Join("\n", s.TopFailures.Select(f => f.Count + " × " + f.Reason)));
        ShowRows();
    }

    private void ShowMonitor(LaunchRecord? r)
    {
        if (r == null)
        {
            _launchText = "No launch recorded yet. Launch Roblox: each stage appears here as it happens.";
            for (int i = 0; i < Stages.Length; i++)
            {
                _stageText[i][2] = "--";
                _stageText[i][3] = string.Empty;
                _stages[i].Dot.ForeColor = StrapPalette.Muted;
                _stages[i].Time.ForeColor = StrapPalette.Muted;
            }

            LayoutPage();
            return;
        }

        _launchText = _name(r.Account) + "  ·  " + LaunchMethods.DisplayName(r.Method) + (r.Mode.Length > 0 && LaunchMethods.IsPlayerBeta(r.Method) ? " (" + r.Mode + ")" : string.Empty) + (r.ClientKind.Length > 0 ? "  ·  " + r.ClientKind : string.Empty) + "  ·  " + r.Source + "  ·  " + When(r.StartedUtc) + (r.Finished ? "  ·  " + r.LaunchResult : "  ·  in progress");
        for (int i = 0; i < Stages.Length; i++)
        {
            int? ms = r.Ms(Stages[i]);
            bool noTicket = i == 0 && r.Source != "Account launch"; // the default client and browser links need no ticket
            bool prevReached = i <= 1 && r.Source != "Account launch" || i > 0 && r.Ms(Stages[i - 1]).HasValue || i == 0;
            bool failedHere = !ms.HasValue && !noTicket && r.LaunchResult == LaunchResults.Failed && prevReached;
            _stageText[i][2] = ms.HasValue ? "+" + LaunchHistoryStore.FormatMs(ms) : noTicket ? "skipped" : failedHere ? "Failed" : r.Finished ? "--" : "waiting";
            _stageText[i][3] = Stages[i] switch
            {
                LaunchStage.TicketRequested => r.Source == "Account launch" ? "one-time login ticket" : "no account (no ticket)",
                LaunchStage.LaunchStarted => r.LaunchResult == LaunchResults.HandedOff || r.Attribution.StartsWith("Handed", StringComparison.Ordinal) ? "handed to Roblox's launcher" : r.FailureReason,
                LaunchStage.ProcessDetected => r.ProcessName.Length > 0 ? (r.ExeName.Length > 0 ? r.ExeName + " · " + r.ClientKind + " · " + r.ExeFolder : r.ProcessName + ".exe") + " · " + r.Attribution : string.Empty,
                LaunchStage.JoinedServer => r.JoinResult,
                _ => string.Empty
            };
            Color c = ms.HasValue ? StrapPalette.Emerald : failedHere ? StrapPalette.Coral : r.Finished || noTicket ? StrapPalette.Muted : StrapPalette.Amber;
            _stages[i].Dot.ForeColor = c;
            _stages[i].Time.ForeColor = c;
            Tips.SetToolTip(_stages[i].Note, _stageText[i][3]);
        }

        LayoutPage();
    }

    private static string ShortMethod(string method) => LaunchMethods.Parse(method) switch
    {
        LaunchMethods.PlayerBeta => "RobloxPlayerBeta",
        LaunchMethods.Standard => "Standard",
        _ => "Enhanced"
    };

    /// <summary>v3.0: Stock / Isolated (the executable's folder), or the process name for records of earlier builds.</summary>
    private static string ClientCell(LaunchRecord r) =>
        (Contradicts(r) ? "⚠ " : string.Empty) + (r.ClientKind switch
        {
            ClientKinds.Stock => "Stock",
            ClientKinds.Isolated => "Isolated",
            ClientKinds.Other => "Other",
            _ => r.ProcessName.Length > 0 ? r.ProcessName : "--"
        });

    private static Color ClientColor(LaunchRecord r) => Contradicts(r) ? StrapPalette.Coral : StrapPalette.Muted;

    /// <summary>v3.0: the launch ran a different client than its method starts (a RobloxPlayerBeta Launch on the isolated client).</summary>
    private static bool Contradicts(LaunchRecord r)
    {
        string expected = ClientKinds.Expected(r.Method);
        return expected.Length > 0 && r.ClientKind == ClientKinds.Isolated;
    }
    private void ShowRows()
    {
        _offset = Math.Clamp(_offset, 0, Math.Max(0, _records.Count - 1) / HistoryRows * HistoryRows);
        for (int row = 0; row < HistoryRows; row++)
        {
            int i = _offset + row;
            if (i >= _records.Count)
            {
                SetCells(_table, row, row == 0 && _records.Count == 0 ? new[] { "--", "No launches recorded yet" } : Array.Empty<string>());
                continue;
            }

            LaunchRecord r = _records[i];
            string place = r.Place.Length > 0 ? _name(r.Place) : r.PlaceId > 0 ? "Place " + (PrivacyMode.Active ? "***" : r.PlaceId.ToString(CultureInfo.InvariantCulture)) : "Roblox app";
            Color result = r.LaunchResult == LaunchResults.Failed ? StrapPalette.Coral : r.Success ? StrapPalette.Emerald : StrapPalette.Amber;
            SetCells(_table, row, new[]
                {
                    r.StartedUtc.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture), _name(r.Account), place, ShortMethod(r.Method),
                    ClientCell(r), r.LaunchResult, r.JoinResult.Length > 0 ? r.JoinResult : r.Finished ? "--" : "watching…"
                }, null,
                new Color?[] { StrapPalette.Muted, StrapPalette.Text, StrapPalette.Muted, StrapPalette.Muted, ClientColor(r), result, r.JoinedServer ? StrapPalette.Emerald : StrapPalette.Muted },
                (r.FailureReason.Length > 0 ? "Failure: " + r.FailureReason + "\n" : string.Empty) +
                (Contradicts(r) ? LaunchMethodMismatch.Title + ": expected " + ClientKinds.Expected(r.Method) + ", actual " + r.ClientKind + "\n" : string.Empty) +
                ClientKinds.Describe(r) + "\n" +
                (r.Mode.Length > 0 ? string.Join("\n", LaunchMethods.Differences(r.Method, r.Mode == LaunchMethods.ModeName(LaunchMethods.PlayerBeta, true))) + "\n" : string.Empty) +
                "Source: " + r.Source + (r.Attribution.Length > 0 ? "\n" + r.Attribution : string.Empty) +
                "\nProcess: " + LaunchHistoryStore.FormatMs(r.Ms(LaunchStage.ProcessDetected)) + "  ·  window: " + LaunchHistoryStore.FormatMs(r.Ms(LaunchStage.WindowDetected)) +
                "  ·  joined: " + LaunchHistoryStore.FormatMs(r.Ms(LaunchStage.JoinedServer)));
        }

        _prev.Enabled = _offset > 0;
        _next.Enabled = _offset + HistoryRows < _records.Count;
        _pageText = _records.Count == 0 ? string.Empty : (_offset + 1) + "–" + Math.Min(_records.Count, _offset + HistoryRows) + " of " + _records.Count;
        LayoutPage();
    }

    protected override void LayoutPage()
    {
        if (_page == null) return;
        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int left = (width - gap) * 54 / 100;
            _monitor.SetBounds(0, 0, left, S(TopHeight));
            _stats.SetBounds(left + gap, 0, width - left - gap, S(TopHeight));
            int histTop = S(TopHeight) + gap;
            _history.SetBounds(0, histTop, width, Math.Max(S(300), S(DesignHeight) - histTop));

            int top = _monitor.ContentTop - S(8);
            _launch.SetBounds(S(14), top, left - S(28), StrapFonts.Small.Height + S(4));
            Fit(_launch, _launchText);
            int rowH = S(25);
            int y0 = top + StrapFonts.Small.Height + S(8);
            for (int i = 0; i < _stages.Length; i++)
            {
                int y = y0 + i * rowH;
                _stages[i].Dot.SetBounds(S(14), y, S(18), rowH - S(2));
                Fit(_stages[i].Dot, _stageText[i][0]);
                _stages[i].Name.SetBounds(S(34), y, S(130), rowH - S(2));
                Fit(_stages[i].Name, _stageText[i][1]);
                _stages[i].Time.SetBounds(S(168), y, S(80), rowH - S(2));
                Fit(_stages[i].Time, _stageText[i][2]);
                _stages[i].Note.SetBounds(S(252), y, left - S(266), rowH - S(2));
                Fit(_stages[i].Note, _stageText[i][3]);
            }

            // Statistics: two columns of five rows.
            int sw = _stats.Width;
            int colW = (sw - S(28)) / 2;
            int sTop = _stats.ContentTop - S(6);
            for (int i = 0; i < _statRows.Length; i++)
            {
                int col = i / 5, row = i % 5;
                int x = S(14) + col * colW;
                int y = sTop + row * S(28);
                _statRows[i].Name.SetBounds(x, y, S(96), S(26));
                Fit(_statRows[i].Name, _statRows[i].NameText);
                _statRows[i].Value.SetBounds(x + S(98), y, colW - S(104), S(26));
                Fit(_statRows[i].Value, _statRows[i].ValueText);
            }

            _learn.SetBounds(_history.Width - S(16) - S(112), S(12), S(112), S(30));
            _export.SetBounds(_learn.Left - S(8) - S(90), S(12), S(90), S(30));
            _next.SetBounds(_export.Left - S(8) - S(36), S(12), S(36), S(30));
            _prev.SetBounds(_next.Left - S(6) - S(36), S(12), S(36), S(30));
            _page.SetBounds(_prev.Left - S(8) - S(110), S(16), S(110), S(22));
            Fit(_page, _pageText);
            LayoutTable(_table, _history.ContentTop - S(4), 22);
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }
}

// =========================================================================
// Privacy (with Privacy Mode)
// =========================================================================

/// <summary>
/// v3.0 Security &amp; Transparency > Privacy: Privacy Mode (one switch) above the Privacy &amp;
/// Security cards, which are generated from the trust catalogs.
/// </summary>
public sealed class PrivacyCentreControl : TrustDashboardBase
{
    private const int ModeHeight = 112;
    private const int LinesPerCard = 4;

    private readonly StrapCard _mode;
    private readonly StrapPill _pill;
    private readonly StrapButton _toggle;
    private readonly StrapButton _learn;
    private readonly Label _effects;
    private string _effectsText = string.Empty;
    private readonly Label _effects2;
    private string _effects2Text = string.Empty;
    private readonly StrapCard[] _cards;
    private readonly Label[][] _lines;
    private readonly (string Title, string Subtitle, string[] Lines)[] _content;

    public event EventHandler? ToggleRequested;

    public PrivacyCentreControl()
    {
        _mode = AddCard("Privacy Mode", "One switch: nothing leaves this PC except Roblox itself, and names are hidden on screen");
        _pill = new StrapPill { Name = "pillYtzPrivacyMode" };
        _pill.SetState("OFF", StrapPalette.Muted);
        _mode.Controls.Add(_pill);
        _toggle = AddButton(_mode, "btnYtzPrivacyMode", "Turn On Privacy Mode", StrapButton.ButtonKind.Primary, "Turns everything optional off; turning it off restores each setting exactly as it was.");
        _toggle.Click += (_, _) => ToggleRequested?.Invoke(this, EventArgs.Empty);
        _learn = AddLearnMore(_mode);
        _effects = NewLabel(string.Empty, StrapFonts.Small, "muted");
        _effects2 = NewLabel(string.Empty, StrapFonts.Small, "muted");
        _mode.Controls.Add(_effects);
        _mode.Controls.Add(_effects2);

        _content = Cards();
        _cards = new StrapCard[_content.Length];
        _lines = new Label[_content.Length][];
        for (int c = 0; c < _content.Length; c++)
        {
            _cards[c] = AddCard(_content[c].Title, _content[c].Subtitle);
            _lines[c] = _content[c].Lines.Take(LinesPerCard).Select(text =>
            {
                Label l = NewLabel("•  " + text, StrapFonts.Small, "text");
                Tips.SetToolTip(l, text);
                _cards[c].Controls.Add(l);
                return l;
            }).ToArray();
        }

        ShowMode(false, null);
    }

    /// <summary>The Privacy &amp; Security cards, generated from TrustCatalog (code-driven, idea #14).</summary>
    public static (string Title, string Subtitle, string[] Lines)[] Cards()
    {
        int roblox = TrustCatalog.Hosts.Count(h => h.IsRoblox);
        return new[]
        {
            ("What " + AppBrand.Name + " Accesses", TrustCatalog.Reads.Count + " kinds of data, listed in Data Access", new[]
            {
                "Roblox account cookies that you add, to sign in when you launch",
                "Roblox's install folder, logs and process names (never its memory)",
                "Registry: the link handler, Windows settings, the GPU preference",
                "Windows' CPU, GPU, memory and network counters"
            }),
            ("Why It Is Accessed", "Every access serves a feature you can see", new[]
            {
                "Cookies: a one-time Roblox login ticket for each launch you start",
                "Logs: live session, server region, rejoin, launch success",
                "Settings: show their state, back them up, change them on request",
                "Counters: Health Score, limiter detection, FPS diagnostics"
            }),
            ("Stored on This PC", TrustCatalog.Files.Count + " documented files and folders", new[]
            {
                "Cookies encrypted with Windows DPAPI for your Windows account",
                "Optional password lock: AES-256-GCM, PBKDF2 600,000 rounds",
                "Histories hold aliases and places, never cookies or tickets",
                "The original of every Windows setting it changed (restorable)"
            }),
            ("Never Collected or Sent", "No telemetry, analytics or hidden reporting", new[]
            {
                "Never: Discord tokens, browser passwords or autofill",
                "Never: Microsoft account credentials",
                "Never: personal files, documents or email contents",
                "Cookies go only to roblox.com; nothing is uploaded anywhere"
            }),
            ("Hosts Contacted", TrustCatalog.Hosts.Count + " documented hosts; any other is flagged", new[]
            {
                roblox + " Roblox hosts: launch, accounts, servers and pictures",
                "GitHub: the update check and, after Update Now, the download",
                "ipinfo.io, Discord and public DNS only when you turn them on",
                "Network Activity lists every request (never contents)"
            }),
            ("Reports & Exports", "Made only when you ask, saved where you choose", new[]
            {
                "Transparency Reports and diagnostic packages are scrubbed",
                "No names, paths, IP addresses, cookies or tokens in them",
                "Account and place names are masked in shared reports",
                "Updates come only from GitHub Releases, SHA-256 checked"
            })
        };
    }

    public void ShowMode(bool on, PrivacyModeRestorePoint? restore)
    {
        _pill.SetState(on ? "ON" : "OFF", on ? StrapPalette.Emerald : StrapPalette.Muted);
        _toggle.Text = on ? "Turn Off Privacy Mode" : "Turn On Privacy Mode";
        _toggle.Kind = on ? StrapButton.ButtonKind.Secondary : StrapButton.ButtonKind.Primary;
        _effectsText = on
            ? "On since " + When(restore?.EnabledUtc) + ". Off: Rich Presence, webhooks, ipinfo.io, the automatic update check."
            : "Turns off Discord Rich Presence, webhooks, ipinfo.io, the automatic update check, public DNS.";
        _effects2Text = on
            ? "Names, places, JobIds and IPs are hidden. Turning it off restores every setting."
            : "Hides aliases, usernames, place names, JobIds and server IPs on screen. Reversible.";
        Tips.SetToolTip(_effects, string.Join("\n", PrivacyMode.Effects));
        Tips.SetToolTip(_effects2, string.Join("\n", PrivacyMode.Effects));
        LayoutPage();
    }

    protected override void LayoutPage()
    {
        if (_lines == null || _effects2 == null) return;
        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            _mode.SetBounds(0, 0, width, S(ModeHeight));
            int bw = Math.Max(S(200), TextRenderer.MeasureText("Turn Off Privacy Mode", _toggle.Font).Width + S(36));
            _toggle.SetBounds(width - S(16) - bw, _mode.ContentTop - S(4), bw, S(34));
            _learn.SetBounds(_toggle.Left - S(8) - S(120), _mode.ContentTop - S(4), S(120), S(34));
            _pill.SetBounds(width - S(16) - S(56), S(14), S(56), S(22));
            int textW = _learn.Left - S(28);
            _effects.SetBounds(S(16), _mode.ContentTop - S(6), textW, StrapFonts.Small.Height + S(4));
            Fit(_effects, _effectsText);
            _effects2.SetBounds(S(16), _mode.ContentTop - S(6) + StrapFonts.Small.Height + S(8), textW, StrapFonts.Small.Height + S(4));
            Fit(_effects2, _effects2Text);

            int top = S(ModeHeight) + gap;
            int half = (width - gap) / 2;
            int height = (S(DesignHeight) - top - 2 * gap) / 3;
            for (int c = 0; c < _cards.Length; c++)
            {
                int column = c % 2, row = c / 2;
                _cards[c].SetBounds(column == 0 ? 0 : half + gap, top + row * (height + gap), column == 0 ? half : width - half - gap, height);
                int y = _cards[c].ContentTop - S(6);
                for (int i = 0; i < _lines[c].Length; i++)
                {
                    _lines[c][i].SetBounds(S(14), y + i * S(22), _cards[c].Width - S(28), S(21));
                    Fit(_lines[c][i], "•  " + _content[c].Lines[i]);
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

// =========================================================================
// Dialogs: Learn More, the Transparency Wizard and plain lists
// =========================================================================

/// <summary>v3.0 "Why Does YTZStrap Need This?": what, why, stored, uploaded, encrypted.</summary>
public sealed record LearnMoreTopic(string Title, string What, string Why, string Stored, string Uploaded, string Encrypted);

/// <summary>v3.0: the Learn More topics of the security-sensitive pages.</summary>
public static class LearnMoreTopics
{
    public static readonly LearnMoreTopic Roblosecurity = new("ROBLOSECURITY (your Roblox cookie)",
        "The .ROBLOSECURITY cookie Roblox gives your browser when you sign in. It is what keeps you signed in.",
        "To launch an account, " + AppBrand.Name + " asks auth.roblox.com for a one-time login ticket with it, exactly like the Play button on roblox.com.",
        "Yes, in accounts.json next to the exe: only for accounts you add.",
        "Only to roblox.com, and only to request a ticket or account details. Never to anyone else; never in logs, reports or backups in clear.",
        "Yes: Windows DPAPI for your Windows account (unreadable on another PC or account), plus the optional AES-256-GCM password lock.");

    public static readonly LearnMoreTopic GraphicsAssignment = new("Graphics Assignment",
        "Windows' per-app GPU preference for Roblox (Settings > Display > Graphics), and the GPU engine counters.",
        "So Roblox renders on your dedicated GPU, and to check by measurement which GPU it really uses.",
        "The previous preference is saved in StrapData\\windows_system_backup.json before any change.",
        "No. GPU names, counters and preferences stay on this PC.",
        "Not needed: it holds no secrets (paths are saved as %LOCALAPPDATA% tokens, never your user name).");

    public static readonly LearnMoreTopic LaunchHistory = new("Launch History",
        "Each launch: time, account alias, place, launch method and mode (what " + AppBrand.Name + " did to the client), the Roblox process that appeared, the result and timings.",
        "So you can see whether a launch worked and why not, and compare the launch methods by measured success.",
        "Yes, in StrapData\\launch_history.jsonl (the newest 1,000 launches).",
        "No. It is only shown here and, masked, in reports you save yourself.",
        "Not needed: it holds no cookie, ticket or path. Aliases are hidden in Privacy Mode.");

    public static readonly LearnMoreTopic NetworkViewer = new("Network Activity Viewer",
        "Every request " + AppBrand.Name + " makes: time, host, feature, method, status, duration and size.",
        "So you can verify, not just trust, that it talks only to the documented hosts. Unexpected hosts are flagged.",
        "Yes: StrapData\\network_activity-YYYYMMDD.jsonl (30 days) and the newest 2,000 in memory.",
        "No. It records activity; it never sends anything itself.",
        "Not needed: headers, cookies, tokens, authorization data and bodies are never recorded.");

    public static readonly LearnMoreTopic DataAccess = new("Data Access Viewer",
        "Every file " + AppBrand.Name + " keeps and every kind of data it reads, with sizes, dates and the last read time.",
        "So \"what does it know about me?\" has a real, live answer.",
        "Only the times of the last reads, in StrapData\\data_access.json.",
        "No. Exports are saved only where you choose.",
        "The inventory itself is plain; the secrets it lists are encrypted (DPAPI / AES-GCM).");

    public static readonly LearnMoreTopic PrivacyModeTopic = new("Privacy Mode",
        "One switch that turns off every optional contact and hides identifying text on screen.",
        "For streaming, recording or simply wanting nothing but Roblox to be contacted.",
        "The settings it turned off, so turning it off restores each exactly (strap_settings.json).",
        "No. While it is on, Network Activity blocks and lists any request to a host other than Roblox.",
        "Not needed: it stores only on / off values.");

    public static readonly LearnMoreTopic SecurityAuditTopic = new("Security Audit",
        "A read-only check of cookie encryption, the password lock, backups, restore, folder permissions, the release, the link handler and documented hosts.",
        "To prove the security claims on the Privacy page instead of only stating them.",
        "The result is shown and, if you save one, in a Transparency Report.",
        "Only the release check asks GitHub for the published SHA-256 (not in Privacy Mode).",
        "Not needed: the audit reads; it changes nothing.");

    public static readonly LearnMoreTopic ChangeLedger = new("System Change Ledger",
        "Every change " + AppBrand.Name + " made on this PC: Windows settings, the GPU preference, the link handler, the client copy and the install.",
        "So every change can be seen and undone, one by one or all at once by Uninstall.",
        "The originals of every change, in StrapData (Windows values, graphics preference, handler).",
        "No.",
        "Not needed: originals hold no secrets.");

    public static readonly LearnMoreTopic WindowsChanges = new("Windows Optimization",
        "Documented Windows settings: power plan, Game Mode, network throttling, Game DVR, GPU scheduling and others.",
        "To reduce stutter and latency in games, only when you apply them.",
        "Every original value first, in StrapData\\windows_system_backup.json (plus an optional .reg restore file).",
        "No.",
        "Not needed: settings hold no secrets. Each change asks Windows' UAC first.");

    public static readonly LearnMoreTopic LaunchMethodsTopic = new("Launch Methods",
        "Enhanced: the full " + AppBrand.Name + " experience (client copy, FastFlags, mods, window name, tuning). RobloxPlayerBeta: the stock client exactly as Roblox starts it (Compatibility Mode) or tuned (+ Tuning). Standard: Roblox's own launcher.",
        "To choose between the full experience and maximum compatibility with tools that expect a completely normal RobloxPlayerBeta.exe.",
        "One value in strap_settings.json.",
        "No. Every method uses the same one-time Roblox login ticket.",
        "No method injects, patches or reads Roblox's memory.");

    public static readonly LearnMoreTopic Diagnostics = new("Diagnostics",
        "Health, repairs, analytics and snapshots of this PC, when you export a package.",
        "For troubleshooting or to share when asking for help.",
        "Only in the file you save.",
        "No. Nothing is sent; you decide where the package goes.",
        "Not needed: packages are scrubbed of names, paths, addresses and IDs.");
}

/// <summary>v3.0: Learn More (what, why, stored?, uploaded?, encrypted?).</summary>
public sealed class LearnMoreDialog : StrapDialogBase
{
    public LearnMoreDialog(LearnMoreTopic topic, string? nextTitle = null) : base("Why Does " + AppBrand.Name + " Need This?", new Size(560, 452))
    {
        AddLabel("Why Does " + AppBrand.Name + " Need This?", 24, 16, 512, 22, muted: true, StrapFonts.Small).UseMnemonic = false;
        Label title = AddLabel(topic.Title, 24, 38, 512, 28, font: StrapFonts.CardTitle);
        title.UseMnemonic = false;
        title.ForeColor = StrapPalette.DefaultAccent;
        int y = 80;
        foreach ((string head, string text) in new[] { ("What", topic.What), ("Why", topic.Why), ("Stored?", topic.Stored), ("Uploaded?", topic.Uploaded), ("Encrypted?", topic.Encrypted) })
        {
            AddLabel(head, 24, y, 96, 22, font: StrapFonts.BodySemibold).UseMnemonic = false;
            Label body = AddLabel(text, 124, y, 412, 54, muted: false, StrapFonts.Small);
            body.AutoEllipsis = false;
            body.UseMnemonic = false;
            y += 62;
        }

        StrapButton ok = AddButton("Got It", nextTitle == null ? 416 : 296, 400, 120, nextTitle == null ? StrapButton.ButtonKind.Primary : StrapButton.ButtonKind.Secondary);
        ok.Name = "btnYtzLearnMoreOk";
        ok.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };
        if (nextTitle != null)
        {
            // "Next topic": the page's next Learn More topic (DialogResult.Retry).
            StrapButton next = AddButton("Next Topic", 426, 400, 110);
            next.Name = "btnYtzLearnMoreNext";
            _tips.SetToolTip(next, nextTitle);
            next.Click += (_, _) =>
            {
                DialogResult = DialogResult.Retry;
                Close();
            };
        }
    }

    private readonly ToolTip _tips = new();

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>v3.0: a titled list with OK (and optional Cancel): Preview Uninstall, Privacy Mode and Restore confirmations.</summary>
public sealed class TrustListDialog : StrapDialogBase
{
    public TrustListDialog(string title, string heading, IReadOnlyList<string> lines, string okText, string? cancelText = null)
        : base(title, new Size(580, 120 + Math.Min(lines.Count, 9) * 40 + 70))
    {
        Label h = AddLabel(heading, 24, 18, 532, 44, font: StrapFonts.BodySemibold);
        h.AutoEllipsis = false;
        h.UseMnemonic = false;
        int y = 72;
        int n = 1;
        foreach (string line in lines.Take(9))
        {
            var mark = AddLabel(n++ + ".", 24, y, 28, 20, font: StrapFonts.BodySemibold);
            mark.ForeColor = StrapPalette.DefaultAccent;
            Label body = AddLabel(line, 54, y, 502, 38, muted: true, StrapFonts.Small);
            body.AutoEllipsis = false;
            body.UseMnemonic = false;
            y += 40;
        }

        int buttonsY = ClientSize.Height - 54;
        StrapButton ok = AddButton(okText, cancelText == null ? 436 : 296, buttonsY, cancelText == null ? 120 : 140);
        ok.Name = "btnYtzTrustListOk";
        ok.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };
        if (cancelText != null)
        {
            StrapButton cancel = AddButton(cancelText, 446, buttonsY, 110, StrapButton.ButtonKind.Secondary);
            cancel.Name = "btnYtzTrustListCancel";
            cancel.Click += (_, _) =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
        }
    }
}

/// <summary>
/// v3.0 Transparency Wizard: shown once on first run (and from Security &amp; Transparency). It
/// explains, in plain words, what YTZStrap accesses, why Roblox cookies are needed, what is and is
/// not stored and how encryption works. Education, not legal text.
/// </summary>
public sealed class TransparencyWizardDialog : StrapDialogBase
{
    public static readonly IReadOnlyList<(string Title, string Lead, string[] Points)> Steps = new[]
    {
        ("Welcome: See Everything", AppBrand.Name + " is built so you never have to trust it blindly.", new[]
        {
            "Every host it contacts is listed in Network Activity",
            "Every file it keeps is listed in Data Access",
            "Every change it makes is listed, with Restore, in Changes",
            "The Security Audit checks these claims for you"
        }),
        ("What " + AppBrand.Name + " Accesses", "Only what a feature you use needs, and only on this PC.", new[]
        {
            "Roblox's install folder and logs: to start clients and follow sessions",
            "Process names: to find Roblox clients (never their memory)",
            "Windows settings and counters: to show health and tune on request",
            "Never: your files, documents, email, browser or Discord data"
        }),
        ("Why Roblox Cookies Are Needed", "To launch an account without typing its password.", new[]
        {
            "Roblox keeps you signed in with a cookie called .ROBLOSECURITY",
            "To launch, " + AppBrand.Name + " trades it for a one-time login ticket",
            "That is exactly what roblox.com's Play button does",
            "The cookie is sent only to roblox.com, never to anyone else"
        }),
        ("What Is Stored, And What Is Not", "Everything stays on this PC. Nothing is uploaded.", new[]
        {
            "Stored: accounts you add, settings, histories, backups of changes",
            "Histories hold aliases and places, never cookies or tickets",
            "Not stored: passwords, browser data, Microsoft or Discord credentials",
            "No telemetry, no analytics, no hidden reporting"
        }),
        ("How Encryption Works", "Secrets are unreadable to anyone but you.", new[]
        {
            "Cookies: Windows DPAPI, tied to your Windows account and this PC",
            "Optional password lock: AES-256-GCM, key from PBKDF2 (600,000 rounds)",
            "Backups: AES-256-GCM; exported backups use a password you choose",
            "Reports are scrubbed: no names, paths, addresses or tokens"
        }),
        ("You Are In Control", "Find all of this under Security & Transparency in the sidebar.", new[]
        {
            "Privacy Mode: one switch, only Roblox is contacted, names hidden",
            "Security Audit: proof, with a recommendation for every warning",
            "Transparency Report: one file you can read or share",
            "Learn More (top right) explains any sensitive page"
        })
    };

    private readonly Label _step;
    private readonly Label _title;
    private readonly Label _lead;
    private readonly Label[] _points;
    private readonly StrapButton _back;
    private readonly StrapButton _next;
    private int _index;

    public TransparencyWizardDialog() : base(AppBrand.Name + " Transparency Wizard", new Size(580, 400))
    {
        _step = AddLabel(string.Empty, 28, 18, 524, 20, muted: true, StrapFonts.Small);
        _title = AddLabel(string.Empty, 28, 40, 524, 30, font: StrapFonts.AppTitle);
        _title.ForeColor = StrapPalette.DefaultAccent;
        _lead = AddLabel(string.Empty, 28, 76, 524, 24, font: StrapFonts.BodySemibold);
        _points = new Label[4];
        for (int i = 0; i < _points.Length; i++)
        {
            Label mark = AddLabel("◆", 28, 116 + i * 52, 20, 22, font: StrapFonts.BodySemibold);
            mark.ForeColor = StrapPalette.DefaultAccent;
            _points[i] = AddLabel(string.Empty, 54, 116 + i * 52, 498, 44, muted: true, StrapFonts.Body);
            _points[i].AutoEllipsis = false;
        }

        foreach (Label l in new[] { _step, _title, _lead }.Concat(_points)) l.UseMnemonic = false;

        _back = AddButton("Back", 302, 346, 110, StrapButton.ButtonKind.Secondary);
        _back.Name = "btnYtzWizardBack";
        _next = AddButton("Next", 422, 346, 130);
        _next.Name = "btnYtzWizardNext";
        _back.Click += (_, _) => ShowStep(_index - 1);
        _next.Click += (_, _) =>
        {
            if (_index >= Steps.Count - 1)
            {
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            ShowStep(_index + 1);
        };
        ShowStep(0);
    }

    /// <summary>Layout audit: jump to a step.</summary>
    public void ShowStep(int index)
    {
        _index = Math.Clamp(index, 0, Steps.Count - 1);
        (string title, string lead, string[] points) = Steps[_index];
        _step.Text = "Step " + (_index + 1) + " of " + Steps.Count;
        _title.Text = title;
        _lead.Text = lead;
        for (int i = 0; i < _points.Length; i++) _points[i].Text = i < points.Length ? points[i] : string.Empty;
        _back.Visible = _index > 0;
        _next.Text = _index == Steps.Count - 1 ? "Finish" : "Next";
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int StepIndex => _index;
}
