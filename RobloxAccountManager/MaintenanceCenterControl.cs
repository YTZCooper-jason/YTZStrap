// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.ComponentModel;
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// v2.5 Maintenance page (fourth page of Health &amp; Diagnostics), in the Diagnostics page's
/// layout and style: Maintenance Status (schedule, tasks, Run Now), Next Scheduled Maintenance,
/// Recommendations, Recommendation Summary, Recent Maintenance Activity and Snapshot Summary
/// (save / load / compare). Display only: Form1 runs everything. Design 952 x 600 at 96 DPI.
/// </summary>
public sealed class MaintenanceCenterControl : UserControl
{
    public const int DesignWidth = 952;
    public const int DesignHeight = 600;

    private const int Gap = 12;
    private const int RowAHeight = 172;
    private const int RowBHeight = 196;
    private const int RowCHeight = 208;
    private const int RowHeight = 26;
    private const int ActivityRows = 5;

    private static readonly string[] ScheduleItems = { "Disabled", "Run at Startup", "Daily", "Weekly" };
    private static readonly (MaintenanceTasks Task, string Text, string Tip)[] TaskItems =
    {
        (MaintenanceTasks.HealthScan, "Health Scan", "Health Scan: a full, fresh health sample (slow checks included)."),
        (MaintenanceTasks.DiagnosticsRefresh, "Diagnostics", "Diagnostics Refresh: recomputes history, analytics and recommendations."),
        (MaintenanceTasks.SafeRepairs, "Safe Repairs", "Safe Repairs: the Repair Wizard's safe repairs with Auto Heal's limits (each issue at most once a day, never Windows settings)."),
        (MaintenanceTasks.ReportGeneration, "Save Report", "Report Generation: saves a scrubbed diagnostic report in StrapData\\Reports (the newest 10 are kept).")
    };

    private readonly StrapCard _statusCard;
    private readonly StrapCard _nextCard;
    private readonly StrapCard _recCard;
    private readonly StrapCard _recSummaryCard;
    private readonly StrapCard _activityCard;
    private readonly StrapCard _snapshotCard;

    private readonly Label _lblSchedule;
    private readonly StrapSegmented _segSchedule;
    private readonly StrapCheckBox[] _chkTasks = new StrapCheckBox[TaskItems.Length];
    private readonly StrapButton _btnRunNow;
    private readonly Label _lblStatus;

    private readonly Label _lblNext;
    private readonly Label _lblNextTasks;
    private readonly Label _lblLastRun;

    private readonly DataGridView _gridRecs;
    private readonly (Label Dot, Label Text)[] _summaryRows = new (Label, Label)[4];
    private readonly (Label Dot, Label Text)[] _activityRows = new (Label, Label)[ActivityRows];

    private readonly StrapButton _btnSaveSnapshot;
    private readonly StrapButton _btnLoadSnapshot;
    private readonly StrapButton _btnCompare;
    private readonly Label[] _snapshotLines = new Label[4];

    private readonly ToolTip _tips = new() { AutoPopDelay = 15000, InitialDelay = 300, ReshowDelay = 100 };

    private string _statusText = "Idle.";
    private string _nextText = "Not scheduled";
    private string _nextTasksText = string.Empty;
    private string _lastRunText = "Never run.";
    private readonly string[] _summaryText = new string[4];
    private readonly string[] _activityText = new string[ActivityRows];
    private readonly string[] _snapshotText = new string[4];
    private bool _loading;
    private bool _busy;

    public event EventHandler<MaintenanceSchedule>? ScheduleChanged;
    public event EventHandler<MaintenanceTasks>? TasksChanged;
    public event EventHandler? RunNowRequested;
    public event EventHandler? SaveSnapshotRequested;
    public event EventHandler? LoadSnapshotRequested;
    public event EventHandler? CompareRequested;

    public MaintenanceCenterControl()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        AutoScaleMode = AutoScaleMode.None;
        BackColor = StrapPalette.Base;
        ForeColor = StrapPalette.Text;
        Size = new Size(DesignWidth, DesignHeight);

        _statusCard = AddCard("Maintenance Status", "Runs on " + AppBrand.Name + "'s one-minute health heartbeat, with Auto Heal's limits");
        _nextCard = AddCard("Next Scheduled Maintenance", "When the next run is due");
        _recCard = AddCard("Recommendations", "From your health history and repair analytics (local rules, nothing uploaded)");
        _recSummaryCard = AddCard("Recommendation Summary", "What matters most right now");
        _activityCard = AddCard("Recent Maintenance Activity", "The last scheduled and Run Now maintenance runs");
        _snapshotCard = AddCard("Snapshot Summary", "Save, load and compare health snapshots (kept on this PC)");

        // Status card.
        _lblSchedule = NewLabel("Schedule", StrapFonts.Body, "muted");
        _segSchedule = new StrapSegmented { Name = "segMaintSchedule" };
        _segSchedule.SetItems(ScheduleItems, 0);
        _segSchedule.SelectedIndexChanged += (_, _) =>
        {
            if (!_loading) ScheduleChanged?.Invoke(this, (MaintenanceSchedule)_segSchedule.SelectedIndex);
        };
        _tips.SetToolTip(_segSchedule, "Disabled: only Run Maintenance Now.\nRun at Startup: once, two minutes after " + AppBrand.Name + " opens.\n" +
                                       "Daily / Weekly: every 24 hours / 7 days while " + AppBrand.Name + " runs (a missed run happens at the next start).");
        _statusCard.Controls.Add(_lblSchedule);
        _statusCard.Controls.Add(_segSchedule);

        for (int i = 0; i < TaskItems.Length; i++)
        {
            var check = new StrapCheckBox
            {
                Name = "chkMaintTask" + i,
                Text = TaskItems[i].Text,
                Font = StrapFonts.Body,
                ForeColor = StrapPalette.Text,
                BackColor = Color.Transparent,
                UseStrapColors = true,
                AutoEllipsis = true
            };
            check.CheckedChanged += (_, _) =>
            {
                if (!_loading) TasksChanged?.Invoke(this, SelectedTasks);
            };
            _tips.SetToolTip(check, TaskItems[i].Tip);
            _chkTasks[i] = check;
            _statusCard.Controls.Add(check);
        }

        _btnRunNow = new StrapButton { Name = "btnMaintRunNow", Text = "Run Maintenance Now", Kind = StrapButton.ButtonKind.Primary };
        _btnRunNow.Click += (_, _) => RunNowRequested?.Invoke(this, EventArgs.Empty);
        _tips.SetToolTip(_btnRunNow, "Runs the selected tasks once now. Safe repairs keep Auto Heal's limits; Windows settings are never changed.");
        _lblStatus = NewLabel(_statusText, StrapFonts.Small, "muted");
        _statusCard.Controls.Add(_btnRunNow);
        _statusCard.Controls.Add(_lblStatus);

        // Next card.
        _lblNext = NewLabel(_nextText, StrapFonts.Value, "dynamic");
        _lblNext.Name = "lblMaintNext";
        _lblNextTasks = NewLabel(string.Empty, StrapFonts.Small, "muted");
        _lblLastRun = NewLabel(_lastRunText, StrapFonts.Small, "muted");
        _nextCard.Controls.AddRange(new Control[] { _lblNext, _lblNextTasks, _lblLastRun });

        // Recommendations.
        _gridRecs = NewGrid("gridMaintRecommendations");
        AddColumn(_gridRecs, "colRecSeverity", "Severity", 58);
        AddColumn(_gridRecs, "colRecTitle", "Recommendation", 182);
        AddColumn(_gridRecs, "colRecReason", "Reason", 206);
        AddColumn(_gridRecs, "colRecAction", "Suggested Action", 186);
        _gridRecs.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 0 || e.CellStyle == null || _gridRecs.Rows[e.RowIndex].Tag is not MaintenanceRecommendation r) return;
            e.CellStyle.ForeColor = e.CellStyle.SelectionForeColor = r.Color;
        };
        _recCard.Controls.Add(_gridRecs);

        for (int i = 0; i < _summaryRows.Length; i++)
        {
            _summaryRows[i] = (NewLabel("●", StrapFonts.Small, "dynamic"), NewLabel(string.Empty, i == 0 ? StrapFonts.BodySemibold : StrapFonts.Body, i == 0 ? "text" : "muted"));
            _summaryText[i] = string.Empty;
            _recSummaryCard.Controls.Add(_summaryRows[i].Dot);
            _recSummaryCard.Controls.Add(_summaryRows[i].Text);
        }

        _summaryText[0] = "Checking…";

        for (int i = 0; i < ActivityRows; i++)
        {
            _activityRows[i] = (NewLabel("●", StrapFonts.Small, "dynamic"), NewLabel(string.Empty, StrapFonts.Body, "text"));
            _activityText[i] = string.Empty;
            _activityCard.Controls.Add(_activityRows[i].Dot);
            _activityCard.Controls.Add(_activityRows[i].Text);
        }

        _activityText[0] = "No maintenance has run yet.";

        // Snapshots.
        _btnSaveSnapshot = new StrapButton { Name = "btnMaintSaveSnapshot", Text = "Save Snapshot", Kind = StrapButton.ButtonKind.Secondary };
        _btnLoadSnapshot = new StrapButton { Name = "btnMaintLoadSnapshot", Text = "Load Snapshot", Kind = StrapButton.ButtonKind.Secondary };
        _btnCompare = new StrapButton { Name = "btnMaintCompare", Text = "Compare", Kind = StrapButton.ButtonKind.Secondary };
        _btnSaveSnapshot.Click += (_, _) => SaveSnapshotRequested?.Invoke(this, EventArgs.Empty);
        _btnLoadSnapshot.Click += (_, _) => LoadSnapshotRequested?.Invoke(this, EventArgs.Empty);
        _btnCompare.Click += (_, _) => CompareRequested?.Invoke(this, EventArgs.Empty);
        _tips.SetToolTip(_btnSaveSnapshot, "Saves score, band, active issues, the diagnostics summary and repair statistics to StrapData\\" + HealthSnapshotStore.FolderName + " (no names, paths or addresses).");
        _tips.SetToolTip(_btnLoadSnapshot, "Picks a saved snapshot as the baseline to compare against.");
        _tips.SetToolTip(_btnCompare, "Compares the baseline with your health right now: score, issue and repair differences.");
        _snapshotCard.Controls.AddRange(new Control[] { _btnSaveSnapshot, _btnLoadSnapshot, _btnCompare });
        for (int i = 0; i < _snapshotLines.Length; i++)
        {
            _snapshotLines[i] = NewLabel(string.Empty, i == 1 ? StrapFonts.BodySemibold : StrapFonts.Body, i == 1 ? "dynamic" : i == 0 ? "text" : "muted");
            _snapshotText[i] = string.Empty;
            _snapshotCard.Controls.Add(_snapshotLines[i]);
        }

        _snapshotText[0] = "No snapshot saved yet.";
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

    private static DataGridView NewGrid(string name)
    {
        var grid = new DataGridView
        {
            Name = name,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BorderStyle = BorderStyle.None,
            BackgroundColor = StrapPalette.Surface,
            ScrollBars = ScrollBars.None
        };
        StrapUi.EnableDoubleBuffering(grid);
        ThemeManager.StyleDataGridView(grid, true);
        grid.BackgroundColor = StrapPalette.Surface;
        grid.VisibleChanged += (_, _) =>
        {
            if (grid.Visible) grid.ClearSelection();
        };
        return grid;
    }

    private static void AddColumn(DataGridView grid, string name, string header, int weight)
    {
        int index = grid.Columns.Add(name, header);
        grid.Columns[index].FillWeight = weight;
        grid.Columns[index].SortMode = DataGridViewColumnSortMode.NotSortable;
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public MaintenanceTasks SelectedTasks
    {
        get
        {
            MaintenanceTasks tasks = MaintenanceTasks.None;
            for (int i = 0; i < TaskItems.Length; i++)
            {
                if (_chkTasks[i].Checked) tasks |= TaskItems[i].Task;
            }

            return tasks;
        }
    }

    /// <summary>The grid (for Form1's scroll bar theming).</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public DataGridView RecommendationsGrid => _gridRecs;

    // =====================================================================
    // Data
    // =====================================================================

    /// <summary>The schedule and tasks (without raising the change events).</summary>
    public void SetSettings(MaintenanceSchedule schedule, MaintenanceTasks tasks)
    {
        _loading = true;
        try
        {
            _segSchedule.SetSelectedSilently((int)schedule);
            for (int i = 0; i < TaskItems.Length; i++) _chkTasks[i].Checked = tasks.HasFlag(TaskItems[i].Task);
        }
        finally
        {
            _loading = false;
        }
    }

    public void ShowSchedule(string next, Color nextColor, string tasks, string lastRun)
    {
        _nextText = next;
        _lblNext.ForeColor = nextColor;
        _nextTasksText = tasks;
        _lastRunText = lastRun;
        _tips.SetToolTip(_lblNextTasks, tasks);
        LayoutCenter();
    }

    public void SetStatus(string status, bool busy)
    {
        _statusText = status;
        _busy = busy;
        _btnRunNow.Enabled = !busy;
        _tips.SetToolTip(_lblStatus, status);
        LayoutCenter();
    }

    public void ShowActivity(IReadOnlyList<MaintenanceRunRecord> runs)
    {
        for (int i = 0; i < ActivityRows; i++)
        {
            MaintenanceRunRecord? r = i < runs.Count ? runs[i] : null;
            _activityText[i] = r == null ? (i == 0 ? "No maintenance has run yet." : string.Empty)
                : r.AtUtc.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture) + "  " + r.Trigger + "  ·  score " + r.Score +
                  "  ·  " + r.Repairs + " repair" + (r.Repairs == 1 ? "" : "s") + (r.RepairsFailed > 0 ? " (" + r.RepairsFailed + " failed)" : string.Empty) +
                  (r.ReportSaved ? "  ·  report" : string.Empty);
            _activityRows[i].Dot.ForeColor = r == null ? StrapPalette.Muted : r.RepairsFailed > 0 ? StrapPalette.Amber : StrapPalette.Emerald;
            _tips.SetToolTip(_activityRows[i].Text, r?.Note ?? string.Empty);
        }

        LayoutCenter();
    }

    public void ShowRecommendations(IReadOnlyList<MaintenanceRecommendation> recs, HealthHistoryStats stats, RepairAnalytics analytics)
    {
        if (GridRefresh.Changed(_gridRecs, recs.Select(r => r.SeverityName + "|" + r.Title + "|" + r.Reason + "|" + r.SuggestedAction + "|" + r.Area + "|" + r.Impact)))
        {
            _gridRecs.SuspendLayout();
            _gridRecs.Rows.Clear();
            foreach (MaintenanceRecommendation r in recs)
            {
                int row = _gridRecs.Rows.Add(r.SeverityName, r.Title, r.Reason, r.SuggestedAction);
                _gridRecs.Rows[row].Tag = r;
                foreach (DataGridViewCell cell in _gridRecs.Rows[row].Cells) cell.ToolTipText = r.Title + "\n" + r.Explain();
            }

            _gridRecs.ClearSelection();
            _gridRecs.ResumeLayout();
        }

        MaintenanceRecommendation? top = recs.FirstOrDefault();
        int critical = recs.Count(r => r.Severity == RecommendationSeverity.Critical);
        int warning = recs.Count(r => r.Severity == RecommendationSeverity.Warning);
        int info = recs.Count(r => r.Severity == RecommendationSeverity.Info);

        _summaryText[0] = top == null ? "No recommendations" : "Top: " + top.Title;
        _summaryRows[0].Dot.ForeColor = top?.Color ?? StrapPalette.Emerald;
        _summaryText[1] = critical + " critical  ·  " + warning + " warning  ·  " + info + " info";
        _summaryRows[1].Dot.ForeColor = critical > 0 ? StrapPalette.Coral : warning > 0 ? StrapPalette.Amber : StrapPalette.Blue;
        _summaryText[2] = stats.Samples == 0 ? "Average score: collecting samples"
            : "Average score " + stats.Average + (stats.HourTrend == null ? "  ·  trend in a few minutes" : "  ·  trend " + stats.TrendText);
        _summaryRows[2].Dot.ForeColor = stats.Samples > 0 ? HealthScore.ColorOf(HealthScore.BandOf(stats.Average)) : StrapPalette.Muted;
        _summaryText[3] = analytics.Total == 0 ? "No repairs recorded yet"
            : "Most failed repair: " + analytics.MostFailedRepair + (analytics.MostFailedRepairCount > 0 ? " (" + analytics.MostFailedRepairCount + "x)" : string.Empty);
        _summaryRows[3].Dot.ForeColor = analytics.MostFailedRepairCount > 0 ? StrapPalette.Coral : StrapPalette.Emerald;
        _tips.SetToolTip(_summaryRows[0].Text, top == null ? string.Empty : top.Explain());
        for (int i = 1; i < _summaryRows.Length; i++) _tips.SetToolTip(_summaryRows[i].Text, _summaryText[i]);
        LayoutCenter();
    }

    /// <summary>The snapshot lines: baseline, verdict, differences, resolved / new issues.</summary>
    public void ShowSnapshot(HealthSnapshotRecord? baseline, int savedCount, SnapshotComparison? comparison)
    {
        _snapshotText[0] = baseline == null
            ? (savedCount == 0 ? "No snapshot saved yet." : savedCount + " saved: load one as the baseline.")
            : "Baseline: " + baseline.Describe();
        _tips.SetToolTip(_snapshotLines[0], baseline?.ToText() ?? string.Empty);

        if (comparison == null)
        {
            _snapshotText[1] = baseline == null ? "Save one now, then again after changes to compare." : "Press Compare to check it against now.";
            _snapshotLines[1].ForeColor = StrapPalette.Muted;
            _snapshotText[2] = savedCount + " snapshot" + (savedCount == 1 ? "" : "s") + " saved (newest " + HealthSnapshotStore.MaxSnapshots + " kept)";
            _snapshotText[3] = string.Empty;
        }
        else
        {
            _snapshotText[1] = "Now vs baseline: " + comparison.Verdict;
            _snapshotLines[1].ForeColor = comparison.Direction > 0 ? StrapPalette.Emerald : comparison.Direction < 0 ? StrapPalette.Coral : StrapPalette.Text;
            _snapshotText[2] = "Score " + SnapshotComparison.Delta(comparison.ScoreDelta, true).Text +
                               "   ·   Issues " + SnapshotComparison.Delta(comparison.IssueDelta, false).Text +
                               "   ·   Repairs " + SnapshotComparison.Delta(comparison.RepairDelta, true).Text;
            _snapshotText[3] = comparison.Resolved.Count + comparison.NewIssues.Count == 0 ? "Same issues as the baseline."
                : (comparison.Resolved.Count > 0 ? "Resolved: " + string.Join(", ", comparison.Resolved) : string.Empty) +
                  (comparison.Resolved.Count > 0 && comparison.NewIssues.Count > 0 ? "  ·  " : string.Empty) +
                  (comparison.NewIssues.Count > 0 ? "New: " + string.Join(", ", comparison.NewIssues) : string.Empty);
            _tips.SetToolTip(_snapshotLines[3], _snapshotText[3]);
        }

        _btnCompare.Enabled = baseline != null;
        LayoutCenter();
    }

    public void SetSnapshotBusy(bool busy)
    {
        _btnSaveSnapshot.Enabled = _btnLoadSnapshot.Enabled = !busy;
    }

    public void ApplyTheme()
    {
        BackColor = StrapPalette.Base;
        ForeColor = StrapPalette.Text;
        ThemeManager.StyleDataGridView(_gridRecs, true);
        _gridRecs.BackgroundColor = StrapPalette.Surface;
        Invalidate(true);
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
        if (_snapshotCard == null) return;

        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int y = 0;

            int statusWidth = (width - gap) * 58 / 100;
            _statusCard.SetBounds(0, y, statusWidth, S(RowAHeight));
            _nextCard.SetBounds(statusWidth + gap, y, width - statusWidth - gap, S(RowAHeight));
            y += S(RowAHeight) + gap;

            int recWidth = (width - gap) * 64 / 100;
            _recCard.SetBounds(0, y, recWidth, S(RowBHeight));
            _recSummaryCard.SetBounds(recWidth + gap, y, width - recWidth - gap, S(RowBHeight));
            y += S(RowBHeight) + gap;

            int half = (width - gap) / 2;
            _activityCard.SetBounds(0, y, half, S(RowCHeight));
            _snapshotCard.SetBounds(half + gap, y, width - half - gap, S(RowCHeight));

            LayoutStatus();
            LayoutNext();
            _gridRecs.SetBounds(S(16), _recCard.ContentTop, _recCard.Width - S(32), _recCard.Height - _recCard.ContentTop - S(14));
            LayoutDotRows(_recSummaryCard, _summaryRows, _summaryText);
            LayoutDotRows(_activityCard, _activityRows, _activityText);
            LayoutSnapshot();
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }

    private void LayoutStatus()
    {
        int top = _statusCard.ContentTop;
        int left = S(16);
        int inner = _statusCard.Width - S(32);

        int labelWidth = TextRenderer.MeasureText(_lblSchedule.Text, _lblSchedule.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + S(6);
        _lblSchedule.SetBounds(left, top, labelWidth, S(30));
        int segLeft = left + labelWidth + S(8);
        _segSchedule.SetBounds(segLeft, top, Math.Min(_segSchedule.PreferredContentWidth(), _statusCard.Width - S(16) - segLeft), S(30));

        int checkTop = top + S(38);
        int checkWidth = inner / _chkTasks.Length;
        for (int i = 0; i < _chkTasks.Length; i++)
        {
            _chkTasks[i].SetBounds(left + i * checkWidth, checkTop, Math.Min(checkWidth - S(6), Math.Max(S(60), _chkTasks[i].NeededWidth() + S(4))), S(24));
        }

        int buttonTop = checkTop + S(32);
        _btnRunNow.SetBounds(left, buttonTop, S(196), S(32));
        int statusLeft = _btnRunNow.Right + S(14);
        _lblStatus.SetBounds(statusLeft, buttonTop, Math.Max(S(20), _statusCard.Width - S(16) - statusLeft), S(32));
        Fit(_lblStatus, _statusText);
    }

    private void LayoutNext()
    {
        int top = _nextCard.ContentTop - S(4);
        int inner = _nextCard.Width - S(32);
        _lblNext.SetBounds(S(16), top, inner, StrapFonts.Value.Height + S(6));
        Fit(_lblNext, _nextText);
        int lineHeight = StrapFonts.Small.Height + S(6);
        _lblNextTasks.SetBounds(S(16), _lblNext.Bottom + S(4), inner, lineHeight);
        Fit(_lblNextTasks, _nextTasksText);
        _lblLastRun.SetBounds(S(16), _lblNextTasks.Bottom + S(2), inner, lineHeight);
        Fit(_lblLastRun, _lastRunText);
        _tips.SetToolTip(_lblLastRun, _lastRunText);
    }

    private void LayoutSnapshot()
    {
        int top = _snapshotCard.ContentTop;
        int inner = _snapshotCard.Width - S(32);
        int buttonWidth = (inner - S(20)) / 3;
        _btnSaveSnapshot.SetBounds(S(16), top, buttonWidth, S(32));
        _btnLoadSnapshot.SetBounds(S(16) + buttonWidth + S(10), top, buttonWidth, S(32));
        _btnCompare.SetBounds(S(16) + 2 * (buttonWidth + S(10)), top, inner - 2 * (buttonWidth + S(10)), S(32));

        int y = top + S(40);
        for (int i = 0; i < _snapshotLines.Length; i++)
        {
            _snapshotLines[i].SetBounds(S(16), y + i * S(24), inner, S(22));
            Fit(_snapshotLines[i], _snapshotText[i]);
        }
    }

    private void LayoutDotRows(StrapCard card, (Label Dot, Label Text)[] rows, string[] texts)
    {
        int top = card.ContentTop - S(2);
        int dot = S(16);
        for (int i = 0; i < rows.Length; i++)
        {
            int y = top + i * S(RowHeight);
            rows[i].Dot.SetBounds(S(14), y, dot, S(RowHeight) - S(2));
            rows[i].Dot.Visible = texts[i].Length > 0; // (Visible reads false while the page is hidden, so it is set, never read.)
            int textLeft = S(14) + dot + S(2);
            rows[i].Text.SetBounds(textLeft, y, card.Width - textLeft - S(14), S(RowHeight) - S(2));
            Fit(rows[i].Text, texts[i]);
        }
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
