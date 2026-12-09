// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace RobloxAccountManager;

/// <summary>
/// v2.3 Client Health Dashboard view. Five StrapCards in the app's own style:
/// <list type="bullet">
/// <item>Health Score: the 0-100 score, its band pill (Excellent / Good / Needs Attention / Poor),
/// a score bar, the time of the last sample and Refresh Now;</item>
/// <item>System Health, Process Health, Network Health and YTZStrap Status: one row per check,
/// with a colour-coded status dot (StrapPalette Emerald / Amber / Coral / Muted), the name and the
/// value; the tooltip holds the detail and the recommended fix.</item>
/// </list>
/// The control only displays ClientHealthSnapshots (ShowSnapshot); sampling is
/// ClientHealthMonitor's job. Every child is laid out from the control's width (the page's layout
/// pass stretches it to the page), and every value is fitted to its column, so nothing overlaps,
/// clips or needs a scroll bar. The design is 952 x 558 at 96 DPI.
/// </summary>
public sealed class ClientHealthControl : UserControl
{
    public const int DesignWidth = 952;
    public const int DesignHeight = 558;

    private const int Gap = 12;
    private const int RowStep = 30;
    private const int ScoreCardWidth = 300;
    private const int TopRowHeight = 160;
    private const int MiddleRowHeight = 214;
    private const int BottomRowHeight = 160;

    private sealed class HealthRow
    {
        public HealthRow(HealthCheckId id, Label dot, Label name, Label value)
        {
            Id = id;
            Dot = dot;
            Name = name;
            Value = value;
        }

        public HealthCheckId Id { get; }
        public Label Dot { get; }
        public Label Name { get; }
        public Label Value { get; }
        public string FullValue { get; set; } = "--";
    }

    private readonly StrapCard _scoreCard;
    private readonly StrapCard _systemCard;
    private readonly StrapCard _processCard;
    private readonly StrapCard _networkCard;
    private readonly StrapCard _ytzCard;

    private readonly Label _lblScore;
    private readonly Label _lblScoreMax;
    private readonly StrapPill _pillBand;
    private readonly HealthScoreBar _bar;
    private readonly Label _lblUpdated;
    private readonly StrapButton _btnRefresh;
    private readonly Label _lblAdvice;
    private readonly ToolTip _tips = new() { AutoPopDelay = 15000, InitialDelay = 300, ReshowDelay = 100 };

    private readonly Dictionary<HealthCheckId, HealthRow> _rows = new();
    private readonly Dictionary<StrapCard, (HealthCheckId[] Ids, int Columns)> _cardRows = new();
    private string _adviceText = string.Empty;
    private ClientHealthSnapshot _snapshot = ClientHealthSnapshot.Empty;

    /// <summary>Raised when the user presses Refresh Now.</summary>
    public event EventHandler? RefreshRequested;

    public ClientHealthControl()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        AutoScaleMode = AutoScaleMode.None; // Laid out in code from DeviceDpi, like every Strap page.
        BackColor = StrapPalette.Base;
        ForeColor = StrapPalette.Text;
        Size = new Size(DesignWidth, DesignHeight);

        _scoreCard = AddCard("Health Score", "0-100 from every check that applies right now");
        _systemCard = AddCard("System Health", "Windows power, scheduler, memory and uptime");
        _processCard = AddCard("Process Health", "Your Roblox clients, read-only");
        _networkCard = AddCard("Network Health", "Connection, resolver and live game ping");
        _ytzCard = AddCard(AppBrand.Name + " Status", "Profiles, theme sync, the isolated client and Windows tuning");

        _lblScore = NewLabel("--", StrapFonts.Value, muted: false);
        _lblScore.Name = "lblHealthScore";
        _lblScoreMax = NewLabel("/ 100", StrapFonts.Small, muted: true);
        _pillBand = new StrapPill { Name = "pillHealthBand" };
        _pillBand.SetState("CHECKING", StrapPalette.Blue);
        _bar = new HealthScoreBar { Name = "barHealthScore" };
        _lblUpdated = NewLabel("Checking…", StrapFonts.Small, muted: true);
        _lblUpdated.Name = "lblHealthUpdated";
        _btnRefresh = new StrapButton { Text = "Refresh Now", Kind = StrapButton.ButtonKind.Secondary, Name = "btnHealthRefresh" };
        _btnRefresh.Click += (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty);
        _tips.SetToolTip(_btnRefresh, "Checks everything again now (slow checks such as the power plan included).");
        _scoreCard.Controls.AddRange(new Control[] { _lblScore, _lblScoreMax, _pillBand, _bar, _lblUpdated, _btnRefresh });

        _lblAdvice = NewLabel(string.Empty, StrapFonts.Small, muted: true);
        _lblAdvice.Name = "lblHealthAdvice";
        _lblAdvice.AutoEllipsis = false;
        _networkCard.Controls.Add(_lblAdvice);

        AddRows(_systemCard, 2, HealthCheckId.PowerPlan, HealthCheckId.GameMode, HealthCheckId.TimerResolution,
            HealthCheckId.AvailableRam, HealthCheckId.TotalRam, HealthCheckId.WindowsUptime);
        AddRows(_processCard, 1, HealthCheckId.RobloxProcess, HealthCheckId.MainClient, HealthCheckId.ProcessPriority,
            HealthCheckId.EcoQos, HealthCheckId.SoloBoost);
        AddRows(_networkCard, 1, HealthCheckId.DnsProfile, HealthCheckId.Ping, HealthCheckId.NetworkConnection);
        AddRows(_ytzCard, 2, HealthCheckId.ActiveProfile, HealthCheckId.ThemeSync, HealthCheckId.Isolation,
            HealthCheckId.LastOptimization, HealthCheckId.AppVersion);

        foreach (HealthRow row in _rows.Values)
        {
            row.Name.Text = DefaultLabel(row.Id);
            row.FullValue = "Checking…";
        }

        LayoutDashboard();
    }

    /// <summary>The snapshot on screen.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ClientHealthSnapshot Snapshot => _snapshot;

    private int S(float value) => (int)Math.Round(value * (DeviceDpi / 96f));

    private StrapCard AddCard(string title, string subtitle)
    {
        var card = new StrapCard { Title = title, Subtitle = subtitle };
        Controls.Add(card);
        return card;
    }

    private static Label NewLabel(string text, Font font, bool muted) => new()
    {
        Text = text,
        Font = font,
        ForeColor = muted ? StrapPalette.Muted : StrapPalette.Text,
        BackColor = Color.Transparent,
        AutoSize = false,
        AutoEllipsis = false,
        UseMnemonic = false,
        TextAlign = ContentAlignment.MiddleLeft,
        Tag = muted ? "muted" : "dynamic"
    };

    private void AddRows(StrapCard card, int columns, params HealthCheckId[] ids)
    {
        foreach (HealthCheckId id in ids)
        {
            Label dot = NewLabel("●", StrapFonts.Small, muted: true);
            dot.Name = "dotHealth" + id;
            dot.Tag = "dynamic";
            dot.TextAlign = ContentAlignment.MiddleCenter;
            Label name = NewLabel(DefaultLabel(id), StrapFonts.Body, muted: true);
            name.Name = "lblHealthName" + id;
            Label value = NewLabel("--", StrapFonts.BodySemibold, muted: false);
            value.Name = "lblHealthValue" + id;
            card.Controls.AddRange(new Control[] { dot, name, value });
            _rows[id] = new HealthRow(id, dot, name, value);
        }

        _cardRows[card] = (ids, columns);
    }

    private static string DefaultLabel(HealthCheckId id) => id switch
    {
        HealthCheckId.PowerPlan => "Current Power Plan",
        HealthCheckId.GameMode => "Game Mode Status",
        HealthCheckId.TimerResolution => "Timer Resolution",
        HealthCheckId.AvailableRam => "Available RAM",
        HealthCheckId.TotalRam => "Total RAM",
        HealthCheckId.WindowsUptime => "Windows Uptime",
        HealthCheckId.RobloxProcess => "Roblox Process",
        HealthCheckId.MainClient => "Main Protected Client",
        HealthCheckId.ProcessPriority => "Current Process Priority",
        HealthCheckId.EcoQos => "EcoQoS Status",
        HealthCheckId.SoloBoost => "Solo Boost Status",
        HealthCheckId.DnsProfile => "Active DNS Profile",
        HealthCheckId.Ping => "Current Ping",
        HealthCheckId.NetworkConnection => "Network Connection",
        HealthCheckId.ActiveProfile => "Active Profile",
        HealthCheckId.ThemeSync => "Theme Sync Status",
        HealthCheckId.Isolation => "Isolation Manager",
        HealthCheckId.LastOptimization => "Last Optimization",
        _ => "Current Version"
    };

    // =====================================================================
    // Showing a snapshot
    // =====================================================================

    /// <summary>Shows a snapshot (UI thread).</summary>
    public void ShowSnapshot(ClientHealthSnapshot snapshot)
    {
        if (IsDisposed) return;
        _snapshot = snapshot;

        Color band = HealthScore.ColorOf(snapshot.Band);
        _lblScore.Text = snapshot.Score.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _lblScore.ForeColor = band;
        _pillBand.SetState(HealthScore.BandName(snapshot.Band).ToUpperInvariant(), band);
        _bar.SetScore(snapshot.Score, band);
        _lblUpdated.Text = "Updated " + snapshot.TakenUtc.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.CurrentCulture);
        _tips.SetToolTip(_pillBand, "90-100 Excellent · 75-89 Good · 50-74 Needs Attention · 0-49 Poor");

        foreach (HealthRow row in _rows.Values)
        {
            HealthItem? item = snapshot.Get(row.Id);
            row.FullValue = item?.Value ?? "--";
            row.Dot.ForeColor = HealthScore.ColorOf(item?.Level ?? HealthLevel.NotApplicable);
            row.Value.ForeColor = item?.Level == HealthLevel.Critical ? StrapPalette.Coral : StrapPalette.Text;

            string tip = item == null ? string.Empty
                : item.Label + ": " + item.Value + (item.Detail.Length > 0 ? "\n" + item.Detail : string.Empty) +
                  (item.Recommendation != null ? "\nFix: " + item.Recommendation : string.Empty) +
                  (item.Scored ? string.Empty : "\n(Not part of the score right now.)");
            foreach (Control c in new Control[] { row.Dot, row.Name, row.Value }) _tips.SetToolTip(c, tip);
        }

        HealthItem? top = snapshot.Issues.FirstOrDefault(i => i.Recommendation != null);
        _adviceText = top == null
            ? "No issues found: everything that applies is healthy."
            : "Top fix: " + top.Recommendation;
        _tips.SetToolTip(_lblAdvice, top == null ? _adviceText : top.Label + ": " + top.Value + "\n" + top.Recommendation);

        LayoutDashboard();
    }

    /// <summary>Shown before the first sample, and in automated checks before sampling finishes.</summary>
    public void ShowChecking(string note)
    {
        _lblUpdated.Text = note;
        LayoutDashboard();
    }

    // =====================================================================
    // Layout (all from the current width; the height is fixed by design)
    // =====================================================================

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutDashboard();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        LayoutDashboard();
    }

    private void LayoutDashboard()
    {
        if (_scoreCard == null) return; // During construction.

        SuspendLayout();
        try
        {
            int width = Math.Max(S(600), ClientSize.Width);
            int gap = S(Gap);

            // Row 1: the score card (fixed share) and System Health.
            int scoreWidth = (int)Math.Round(width * (ScoreCardWidth / (double)DesignWidth));
            int y = 0;
            _scoreCard.SetBounds(0, y, scoreWidth, S(TopRowHeight));
            _systemCard.SetBounds(scoreWidth + gap, y, width - scoreWidth - gap, S(TopRowHeight));
            y += S(TopRowHeight) + gap;

            // Row 2: Process and Network, half each.
            int half = (width - gap) / 2;
            _processCard.SetBounds(0, y, half, S(MiddleRowHeight));
            _networkCard.SetBounds(half + gap, y, width - half - gap, S(MiddleRowHeight));
            y += S(MiddleRowHeight) + gap;

            // Row 3: YTZStrap Status, full width.
            _ytzCard.SetBounds(0, y, width, S(BottomRowHeight));

            LayoutScoreCard();
            foreach ((StrapCard card, (HealthCheckId[] ids, int columns)) in _cardRows) LayoutRows(card, ids, columns);
            LayoutAdvice();
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }

    private void LayoutScoreCard()
    {
        int inner = _scoreCard.Width - S(32);
        int top = _scoreCard.ContentTop;

        Size scoreSize = TextRenderer.MeasureText("100", _lblScore.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        _lblScore.SetBounds(S(16), top - S(4), scoreSize.Width + S(4), scoreSize.Height + S(4));
        Size maxSize = TextRenderer.MeasureText(_lblScoreMax.Text, _lblScoreMax.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        _lblScoreMax.SetBounds(_lblScore.Right, _lblScore.Bottom - maxSize.Height - S(6), maxSize.Width + S(4), maxSize.Height + S(2));

        _pillBand.Height = S(22);
        _pillBand.Location = new Point(_scoreCard.Width - S(16) - _pillBand.Width, _lblScore.Top + (_lblScore.Height - _pillBand.Height) / 2);

        _bar.SetBounds(S(16), _lblScore.Bottom + S(6), inner, S(8));

        int buttonWidth = S(108);
        _btnRefresh.SetBounds(_scoreCard.Width - S(16) - buttonWidth, _scoreCard.Height - S(14) - S(30), buttonWidth, S(30));
        int labelHeight = _lblUpdated.Font.Height + S(4);
        _lblUpdated.SetBounds(S(16), _btnRefresh.Top + (_btnRefresh.Height - labelHeight) / 2, Math.Max(S(40), _btnRefresh.Left - S(24)), labelHeight);
        Fit(_lblUpdated, _lblUpdated.Text);
    }

    private void LayoutRows(StrapCard card, HealthCheckId[] ids, int columns)
    {
        int left = S(16);
        int columnGap = S(20);
        int inner = card.Width - S(32);
        int columnWidth = (inner - (columns - 1) * columnGap) / columns;
        int rowsPerColumn = (ids.Length + columns - 1) / columns;
        int top = card.ContentTop;
        int rowHeight = _rows[ids[0]].Value.Font.Height + S(6);

        for (int i = 0; i < ids.Length; i++)
        {
            HealthRow row = _rows[ids[i]];
            int column = i / rowsPerColumn;
            int x = left + column * (columnWidth + columnGap);
            int y = top + (i % rowsPerColumn) * S(RowStep);

            int dotWidth = S(14);
            int nameWidth = (int)Math.Round(columnWidth * 0.44);
            int valueLeft = x + dotWidth + S(4) + nameWidth + S(6);
            int valueWidth = Math.Max(S(20), x + columnWidth - valueLeft);

            row.Dot.SetBounds(x, y, dotWidth, rowHeight);
            row.Name.SetBounds(x + dotWidth + S(4), y, nameWidth, rowHeight);
            row.Value.SetBounds(valueLeft, y, valueWidth, rowHeight);

            Fit(row.Name, DefaultLabel(row.Id));
            Fit(row.Value, row.FullValue);
        }
    }

    private void LayoutAdvice()
    {
        int rows = _cardRows[_networkCard].Ids.Length;
        int top = _networkCard.ContentTop + rows * S(RowStep) + S(6);
        int lineHeight = _lblAdvice.Font.Height;
        int height = Math.Min(lineHeight * 2 + S(6), _networkCard.Height - top - S(10));
        int width = _networkCard.Width - S(32);
        _lblAdvice.SetBounds(S(16), top, width, Math.Max(lineHeight + S(4), height));

        // Two lines at most (the layout audit allows lines x width); longer text ends in "…".
        string text = _adviceText;
        int budget = (int)(width * 2 * 0.9);
        if (MeasureLine(text, _lblAdvice.Font) > budget)
        {
            while (text.Length > 1 && MeasureLine(text + "…", _lblAdvice.Font) > budget) text = text[..^1];
            text = text.TrimEnd() + "…";
        }

        _lblAdvice.Text = text;
    }

    private static int MeasureLine(string text, Font font) =>
        TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;

    /// <summary>Sets the text, shortened with "…" until it fits the label on one line (the full text is in the tooltip).</summary>
    private static void Fit(Label label, string text)
    {
        int room = label.Width;
        if (MeasureLine(text, label.Font) <= room)
        {
            label.Text = text;
            return;
        }

        string cut = text;
        while (cut.Length > 1 && MeasureLine(cut.TrimEnd() + "…", label.Font) > room) cut = cut[..^1];
        label.Text = cut.TrimEnd() + "…";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>v2.3: the health score as a thin rounded bar in its band colour (StrapPalette styling).</summary>
public sealed class HealthScoreBar : StrapControlBase
{
    private int _score;
    private Color _color = StrapPalette.Muted;

    public HealthScoreBar()
    {
        Size = new Size(200, 8);
    }

    public void SetScore(int score, Color color)
    {
        score = Math.Clamp(score, 0, 100);
        if (_score == score && _color.ToArgb() == color.ToArgb()) return;
        _score = score;
        _color = color;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ParentBack);
        StrapUi.HighQuality(g);

        var track = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (GraphicsPath path = StrapUi.RoundedRect(track, track.Height / 2f))
        using (var back = new SolidBrush(StrapPalette.Border))
        {
            g.FillPath(back, path);
        }

        if (_score <= 0) return;
        var fill = new RectangleF(track.X, track.Y, Math.Max(track.Height, track.Width * _score / 100f), track.Height);
        using GraphicsPath bar = StrapUi.RoundedRect(fill, fill.Height / 2f);
        using var brush = new SolidBrush(_color);
        g.FillPath(brush, bar);
    }
}
