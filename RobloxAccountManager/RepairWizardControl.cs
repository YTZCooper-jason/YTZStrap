// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.ComponentModel;
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// v2.4 Repair Wizard view, in the Health Dashboard's style (StrapCards, pills, Strap buttons and
/// theme-styled grids):
/// <list type="bullet">
/// <item>Summary: the current health score and band, how many issues are active and how many are
/// safe to fix, Fix Selected Issue / Fix All Safe Issues / Re-check, and the
/// "Automatically Repair Safe Issues" (Auto Heal) switch;</item>
/// <item>Active Issues: severity, issue, description, recommended fix and repair availability;</item>
/// <item>Repair History: date / time, issue, action taken, result and notes (local only).</item>
/// </list>
/// The control only displays and raises requests; Form1 runs the repairs through the existing
/// services. Laid out from its width (the page's layout pass stretches it); design 952 x 600 at 96 DPI.
/// </summary>
public sealed class RepairWizardControl : UserControl
{
    public const int DesignWidth = 952;
    public const int DesignHeight = 600;

    private const int Gap = 12;
    private const int SummaryHeight = 128;
    private const int IssuesHeight = 224;
    private const int HistoryHeight = 224;

    private readonly StrapCard _summaryCard;
    private readonly StrapCard _issuesCard;
    private readonly StrapCard _historyCard;
    private readonly Label _lblScore;
    private readonly Label _lblMax;
    private readonly StrapPill _pillBand;
    private readonly Label _lblIssues;
    private readonly StrapButton _btnFixSelected;
    private readonly StrapButton _btnFixAll;
    private readonly StrapButton _btnRecheck;
    private readonly StrapCheckBox _chkAutoHeal;
    private readonly Label _lblNote;
    private readonly DataGridView _gridIssues;
    private readonly DataGridView _gridHistory;
    private readonly ToolTip _tips = new() { AutoPopDelay = 15000, InitialDelay = 300, ReshowDelay = 100 };

    private IReadOnlyList<RepairCandidate> _candidates = Array.Empty<RepairCandidate>();
    private string _issuesText = "Checking…";
    private string _noteText = "Auto Heal only runs safe repairs, once per issue a day, and never changes Windows without you.";
    private bool _busy;
    private bool _settingAutoHeal;

    public event EventHandler<RepairCandidate>? FixSelectedRequested;
    public event EventHandler? FixAllSafeRequested;
    public event EventHandler? RecheckRequested;
    public event EventHandler<bool>? AutoHealChanged;

    public RepairWizardControl()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        AutoScaleMode = AutoScaleMode.None; // Laid out in code from DeviceDpi, like every Strap page.
        BackColor = StrapPalette.Base;
        ForeColor = StrapPalette.Text;
        Size = new Size(DesignWidth, DesignHeight);

        _summaryCard = AddCard("Repair Wizard", "Fixes use " + AppBrand.Name + "'s own tools only: Roblox's memory, network and program files are never touched");
        _issuesCard = AddCard("Active Issues", "From the Health Dashboard, the most costly first. Select one, then Fix Selected Issue");
        _historyCard = AddCard("Repair History", "Every repair, stored only on this PC (StrapData\\" + RepairHistoryManager.FileName + ")");

        _lblScore = NewLabel("--", StrapFonts.Value, muted: false);
        _lblScore.Name = "lblRepairScore";
        _lblScore.Tag = "dynamic"; // The band's color.
        _lblMax = NewLabel("/ 100", StrapFonts.Small, muted: true);
        _lblMax.Name = "lblRepairScoreMax";
        _pillBand = new StrapPill { Name = "pillRepairBand" };
        _pillBand.SetState("CHECKING", StrapPalette.Blue);
        _lblIssues = NewLabel(_issuesText, StrapFonts.Body, muted: false);
        _lblIssues.Name = "lblRepairIssues";

        _btnFixSelected = new StrapButton { Name = "btnRepairFixSelected", Text = "Fix Selected Issue", Kind = StrapButton.ButtonKind.Primary };
        _btnFixAll = new StrapButton { Name = "btnRepairFixAll", Text = "Fix All Safe Issues", Kind = StrapButton.ButtonKind.Secondary };
        _btnRecheck = new StrapButton { Name = "btnRepairRecheck", Text = "Re-check", Kind = StrapButton.ButtonKind.Secondary };
        _btnFixSelected.Click += (_, _) =>
        {
            if (SelectedCandidate is RepairCandidate c) FixSelectedRequested?.Invoke(this, c);
        };
        _btnFixAll.Click += (_, _) => FixAllSafeRequested?.Invoke(this, EventArgs.Empty);
        _btnRecheck.Click += (_, _) => RecheckRequested?.Invoke(this, EventArgs.Empty);
        _tips.SetToolTip(_btnFixSelected, "Runs the repair for the selected issue. Windows changes show the consent dialog and Windows' UAC prompt first.");
        _tips.SetToolTip(_btnFixAll, "Runs every Safe repair (YTZStrap's own settings and files only). Windows changes are never included.");
        _tips.SetToolTip(_btnRecheck, "Checks every health item again now.");

        _chkAutoHeal = new StrapCheckBox
        {
            Name = "chkRepairAutoHeal",
            Text = "Automatically Repair Safe Issues",
            Font = StrapFonts.Body,
            ForeColor = StrapPalette.Text,
            BackColor = Color.Transparent,
            UseStrapColors = true,
            AutoEllipsis = true
        };
        _chkAutoHeal.CheckedChanged += (_, _) =>
        {
            if (!_settingAutoHeal) AutoHealChanged?.Invoke(this, _chkAutoHeal.Checked);
        };
        _tips.SetToolTip(_chkAutoHeal,
            "Auto Heal: checks health every minute and runs a Safe repair once when an issue appears. " +
            "The same issue is not repaired automatically again for 24 hours, nothing runs during automated checks, " +
            "Windows settings are never changed and a setting you switched off is never switched back on.");

        _lblNote = NewLabel(_noteText, StrapFonts.Small, muted: true);
        _lblNote.Name = "lblRepairNote";

        _summaryCard.Controls.AddRange(new Control[] { _lblScore, _lblMax, _pillBand, _lblIssues, _btnFixSelected, _btnFixAll, _btnRecheck, _chkAutoHeal, _lblNote });

        _gridIssues = NewGrid("gridRepairIssues");
        AddColumn(_gridIssues, "colRepairSeverity", "Severity", 62);
        AddColumn(_gridIssues, "colRepairIssue", "Issue", 105);
        AddColumn(_gridIssues, "colRepairDescription", "Description", 190);
        AddColumn(_gridIssues, "colRepairFix", "Recommended Fix", 250);
        AddColumn(_gridIssues, "colRepairAvailability", "Repair", 110);
        _gridIssues.SelectionChanged += (_, _) => UpdateButtons();
        _gridIssues.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && SelectedCandidate is RepairCandidate c && c.Repair.CanRun && !_busy) FixSelectedRequested?.Invoke(this, c);
        };
        _gridIssues.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.CellStyle == null || _gridIssues.Rows[e.RowIndex].Tag is not RepairCandidate c) return;
            Color? color = e.ColumnIndex switch
            {
                0 => HealthScore.ColorOf(c.Issue.Level),
                4 => c.Repair.Safety switch
                {
                    RepairSafety.Safe => StrapPalette.Emerald,
                    RepairSafety.NeedsApproval => StrapPalette.Amber,
                    _ => StrapPalette.Muted
                },
                _ => null
            };
            if (color != null) e.CellStyle.ForeColor = e.CellStyle.SelectionForeColor = color.Value;
        };
        _issuesCard.Controls.Add(_gridIssues);

        _gridHistory = NewGrid("gridRepairHistory");
        AddColumn(_gridHistory, "colRepairWhen", "Date / Time", 95);
        AddColumn(_gridHistory, "colRepairHistIssue", "Issue", 105);
        AddColumn(_gridHistory, "colRepairAction", "Action Taken", 150);
        AddColumn(_gridHistory, "colRepairResult", "Result", 70);
        AddColumn(_gridHistory, "colRepairNotes", "Notes", 280);
        _gridHistory.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 3 || e.CellStyle == null || _gridHistory.Rows[e.RowIndex].Tag is not RepairHistoryEntry h) return;
            e.CellStyle.ForeColor = e.CellStyle.SelectionForeColor = h.Success ? StrapPalette.Emerald : StrapPalette.Coral;
        };
        _historyCard.Controls.Add(_gridHistory);

        UpdateButtons();
        LayoutWizard();
    }

    private int S(float value) => (int)Math.Round(value * (DeviceDpi / 96f));

    /// <summary>The selected issue, or null.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public RepairCandidate? SelectedCandidate =>
        _gridIssues.SelectedRows.Count > 0 ? _gridIssues.SelectedRows[0].Tag as RepairCandidate : null;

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
        Tag = muted ? "muted" : "text" // ReapplyStrapChrome recolors these on a theme change.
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
            BackgroundColor = StrapPalette.Surface
        };
        StrapUi.EnableDoubleBuffering(grid);
        ThemeManager.StyleDataGridView(grid, true);
        grid.BackgroundColor = StrapPalette.Surface;
        return grid;
    }

    private static void AddColumn(DataGridView grid, string name, string header, int weight)
    {
        int index = grid.Columns.Add(name, header);
        grid.Columns[index].FillWeight = weight;
        grid.Columns[index].SortMode = DataGridViewColumnSortMode.NotSortable;
    }

    // =====================================================================
    // State
    // =====================================================================

    /// <summary>Shows the latest health snapshot and its repair plan (UI thread). The selection is kept by issue.</summary>
    public void ShowPlan(ClientHealthSnapshot snapshot, IReadOnlyList<RepairCandidate> candidates)
    {
        if (IsDisposed) return;

        HealthCheckId? selected = SelectedCandidate?.Issue.Id;
        _candidates = candidates;

        Color band = HealthScore.ColorOf(snapshot.Band);
        _lblScore.Text = snapshot.Score.ToString(CultureInfo.InvariantCulture);
        _lblScore.ForeColor = band;
        _pillBand.SetState(HealthScore.BandName(snapshot.Band).ToUpperInvariant(), band);

        int safe = candidates.Count(c => c.Repair.Safety == RepairSafety.Safe);
        _issuesText = candidates.Count == 0
            ? "No active issues"
            : candidates.Count + " active issue" + (candidates.Count == 1 ? "" : "s") + " · " + safe + " safe to fix";

        if (GridRefresh.Changed(_gridIssues, candidates.Select(c => c.Severity + "|" + c.Issue.Label + "|" + c.Issue.Value + "|" + c.Issue.Detail + "|" + c.RecommendedFix + "|" + c.Availability)))
        {
            _gridIssues.SuspendLayout();
            _gridIssues.Rows.Clear();
            foreach (RepairCandidate c in candidates)
            {
                int row = _gridIssues.Rows.Add(c.Severity, c.Issue.Label + ": " + c.Issue.Value, c.Issue.Detail, c.RecommendedFix, c.Availability);
                DataGridViewRow r = _gridIssues.Rows[row];
                r.Tag = c; // Colored in CellFormatting.
                foreach (DataGridViewCell cell in r.Cells) cell.ToolTipText = c.Issue.Label + ": " + c.Issue.Value + "\n" + c.RecommendedFix;
            }

            _gridIssues.ClearSelection();
            if (selected != null)
            {
                foreach (DataGridViewRow r in _gridIssues.Rows)
                {
                    if (r.Tag is RepairCandidate c && c.Issue.Id == selected) r.Selected = true;
                }
            }

            _gridIssues.ResumeLayout();
        }
        else
        {
            // v2.6: same rows: only the row tags move to the new candidates (the selection is kept as it is).
            for (int i = 0; i < _gridIssues.Rows.Count && i < candidates.Count; i++) _gridIssues.Rows[i].Tag = candidates[i];
        }

        UpdateButtons();
        LayoutWizard();
    }

    /// <summary>Shows the repair history, newest first.</summary>
    public void ShowHistory(IReadOnlyList<RepairHistoryEntry> history)
    {
        if (IsDisposed) return;
        if (!GridRefresh.Changed(_gridHistory, history.Select(e => e.AtUtc.Ticks + "|" + e.Success + "|" + e.Notes))) return; // v2.6: unchanged

        _gridHistory.SuspendLayout();
        _gridHistory.Rows.Clear();
        foreach (RepairHistoryEntry e in history)
        {
            int row = _gridHistory.Rows.Add(
                e.AtUtc.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture),
                e.IssueLabel,
                e.ActionTaken + (e.Automatic ? " (Auto Heal)" : string.Empty),
                e.Success ? "Success" : "Failed",
                e.Notes);
            _gridHistory.Rows[row].Tag = e;
            _gridHistory.Rows[row].Cells[4].ToolTipText = e.Notes;
        }

        _gridHistory.ClearSelection();
        _gridHistory.ResumeLayout();
    }

    /// <summary>Busy while a repair runs: the buttons are locked and the note says what is happening.</summary>
    public void SetBusy(bool busy, string? note = null)
    {
        _busy = busy;
        if (note != null) _noteText = note;
        UpdateButtons();
        LayoutWizard();
    }

    /// <summary>The note line (result of the last repair, or what Auto Heal does).</summary>
    public void SetNote(string note)
    {
        _noteText = note;
        LayoutWizard();
    }

    /// <summary>Sets the Auto Heal box without raising AutoHealChanged.</summary>
    public void SetAutoHeal(bool on)
    {
        _settingAutoHeal = true;
        try
        {
            _chkAutoHeal.Checked = on;
        }
        finally
        {
            _settingAutoHeal = false;
        }
    }

    /// <summary>The two grids (for Form1's grid and scroll bar theming).</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IEnumerable<DataGridView> Grids => new[] { _gridIssues, _gridHistory };

    /// <summary>After a light / dark theme change: base colors and grids (cards, labels and pills follow ReapplyStrapChrome).</summary>
    public void ApplyTheme()
    {
        BackColor = StrapPalette.Base;
        ForeColor = StrapPalette.Text;
        foreach (DataGridView grid in Grids)
        {
            ThemeManager.StyleDataGridView(grid, true);
            grid.BackgroundColor = StrapPalette.Surface;
        }

        Invalidate(true);
    }

    private void UpdateButtons()
    {
        RepairCandidate? selected = SelectedCandidate;
        _btnFixSelected.Enabled = !_busy && selected != null && selected.Repair.CanRun;
        _btnFixAll.Enabled = !_busy && _candidates.Any(c => c.Repair.Safety == RepairSafety.Safe);
        _btnRecheck.Enabled = !_busy;
        _tips.SetToolTip(_btnFixSelected, selected == null
            ? "Select an issue first."
            : selected.Repair.CanRun ? selected.Repair.Title + ": " + selected.Repair.Description
            : "No automatic repair for this one: " + selected.RecommendedFix);
    }

    // =====================================================================
    // Layout
    // =====================================================================

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutWizard();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        LayoutWizard();
    }

    private void LayoutWizard()
    {
        if (_summaryCard == null) return; // During construction.

        SuspendLayout();
        try
        {
            int width = Math.Max(S(700), ClientSize.Width);
            int gap = S(Gap);
            int y = 0;
            _summaryCard.SetBounds(0, y, width, S(SummaryHeight));
            y += S(SummaryHeight) + gap;
            _issuesCard.SetBounds(0, y, width, S(IssuesHeight));
            y += S(IssuesHeight) + gap;
            _historyCard.SetBounds(0, y, width, S(HistoryHeight));

            LayoutSummary();
            _gridIssues.SetBounds(S(16), _issuesCard.ContentTop, _issuesCard.Width - S(32), _issuesCard.Height - _issuesCard.ContentTop - S(16));
            _gridHistory.SetBounds(S(16), _historyCard.ContentTop, _historyCard.Width - S(32), _historyCard.Height - _historyCard.ContentTop - S(16));
        }
        finally
        {
            ResumeLayout(false);
        }

        Invalidate(true);
    }

    private void LayoutSummary()
    {
        int top = _summaryCard.ContentTop - S(4);
        int right = _summaryCard.Width - S(16);

        // Buttons, right-aligned on the score row.
        int buttonHeight = S(34);
        int buttonTop = top + S(2);
        _btnRecheck.SetBounds(right - S(100), buttonTop, S(100), buttonHeight);
        _btnFixAll.SetBounds(_btnRecheck.Left - S(10) - S(170), buttonTop, S(170), buttonHeight);
        _btnFixSelected.SetBounds(_btnFixAll.Left - S(10) - S(170), buttonTop, S(170), buttonHeight);

        // Score, "/ 100", band pill, issue count.
        Size scoreSize = TextRenderer.MeasureText("100", _lblScore.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        _lblScore.SetBounds(S(16), top, scoreSize.Width + S(4), scoreSize.Height + S(4));
        Size maxSize = TextRenderer.MeasureText(_lblMax.Text, _lblMax.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        _lblMax.SetBounds(_lblScore.Right, _lblScore.Bottom - maxSize.Height - S(6), maxSize.Width + S(4), maxSize.Height + S(2));
        _pillBand.Height = S(22);
        _pillBand.Location = new Point(_lblMax.Right + S(12), _lblScore.Top + (_lblScore.Height - _pillBand.Height) / 2);

        int issuesLeft = _pillBand.Right + S(14);
        int issuesHeight = _lblIssues.Font.Height + S(6);
        _lblIssues.SetBounds(issuesLeft, _lblScore.Top + (_lblScore.Height - issuesHeight) / 2,
            Math.Max(S(20), _btnFixSelected.Left - S(12) - issuesLeft), issuesHeight);
        Fit(_lblIssues, _issuesText);

        // Auto Heal and the note line.
        int rowTop = Math.Max(_lblScore.Bottom, _btnRecheck.Bottom) + S(6);
        int checkWidth = Math.Max(S(250), _chkAutoHeal.NeededWidth() + S(4));
        _chkAutoHeal.SetBounds(S(16), rowTop, checkWidth, S(24));
        int noteLeft = _chkAutoHeal.Right + S(16);
        int noteHeight = _lblNote.Font.Height + S(4);
        _lblNote.SetBounds(noteLeft, rowTop + (S(24) - noteHeight) / 2, Math.Max(S(20), right - noteLeft), noteHeight);
        Fit(_lblNote, _noteText);
        _tips.SetToolTip(_lblNote, _noteText);
    }

    private static int MeasureLine(string text, Font font) =>
        TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;

    /// <summary>Sets the text, shortened with "…" until it fits the label on one line.</summary>
    private static void Fit(Label label, string text)
    {
        if (MeasureLine(text, label.Font) <= label.Width)
        {
            label.Text = text;
            return;
        }

        string cut = text;
        while (cut.Length > 1 && MeasureLine(cut.TrimEnd() + "…", label.Font) > label.Width) cut = cut[..^1];
        label.Text = cut.TrimEnd() + "…";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }
}
