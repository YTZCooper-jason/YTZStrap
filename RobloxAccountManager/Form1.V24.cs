// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>
/// v2.4: the Repair Wizard page (Health Dashboard section, both modes) and Auto Heal.
///
/// The issues come from the v2.3 ClientHealthMonitor snapshot; RepairCatalog maps each
/// HealthCheckId to a repair that an existing YTZStrap service already performs:
/// <list type="bullet">
/// <item>Power plan / missing Windows settings: the Windows Optimization flow (consent dialog,
/// then UAC). Only on request; never part of Fix All or Auto Heal.</item>
/// <item>Timer / priority / EcoQoS / Solo Boost: Solo Game Boost (one pass now).</item>
/// <item>Theme sync: ClientThemeSyncManager.ApplyNow (with the usual lock retry).</item>
/// <item>Isolated client: IsolatedClientManager.EnsureSynced.</item>
/// </list>
/// Every repair is recorded in RepairHistoryManager (local only). Auto Heal (off by default)
/// checks every minute, runs each Safe repair at most once per issue a day, never switches on a
/// setting the user turned off, waits while Roblox runs for repairs that write client files, and
/// never runs under --no-background-tune / --layout-audit.
/// </summary>
public partial class Form1
{
    private static readonly TimeSpan YtzAutoHealInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan YtzAutoHealCooldown = TimeSpan.FromHours(24);
    private const int YtzRepairRefreshMs = 15000;

    private TabPage tabYtzRepair = null!;
    private RepairWizardControl ytzRepairView = null!;
    private RepairHistoryManager? _ytzRepairHistory;
    private System.Windows.Forms.Timer? _ytzRepairTimer;
    private System.Windows.Forms.Timer? _ytzAutoHealTimer;
    private bool _ytzRepairBusy;
    private bool _ytzRepairShown;
    private string _ytzRepairPlanKey = string.Empty;

    /// <summary>The local repair history (for future exports and analytics).</summary>
    internal RepairHistoryManager YtzRepairHistory => _ytzRepairHistory ??= new RepairHistoryManager(StrapDataFolder);

    private void BuildYtzV24Pages()
    {
        tabYtzRepair = NewStrapPage("tabYtzRepair", "Repair Wizard");

        ytzRepairView = new RepairWizardControl
        {
            Name = "ytzRepairWizard",
            Bounds = YtzScaled(new Rectangle(16, 12, RepairWizardControl.DesignWidth, RepairWizardControl.DesignHeight))
        };
        ytzRepairView.SetAutoHeal(_strapSettings.AutoHealSafeIssues);
        ytzRepairView.FixSelectedRequested += async (_, candidate) => await RunYtzRepairsAsync(new[] { candidate }, automatic: false);
        ytzRepairView.FixAllSafeRequested += async (_, _) => await FixAllYtzSafeIssuesAsync();
        ytzRepairView.RecheckRequested += async (_, _) =>
        {
            _ytzHealthMonitor.InvalidateSlowChecks();
            await RefreshYtzRepairPlanAsync(force: true);
        };
        ytzRepairView.AutoHealChanged += (_, on) => SetYtzAutoHeal(on);
        tabYtzRepair.Controls.Add(ytzRepairView);

        _ytzRepairTimer = new System.Windows.Forms.Timer(components) { Interval = YtzRepairRefreshMs };
        _ytzRepairTimer.Tick += async (_, _) => await RefreshYtzRepairPlanAsync(force: false);

        tabMain.SelectedIndexChanged += async (_, _) =>
        {
            if (_ytzRepairTimer == null) return;
            if (tabMain.SelectedTab != tabYtzRepair)
            {
                _ytzRepairTimer.Stop();
                return;
            }

            _ytzRepairTimer.Start();
            ytzRepairView.ShowHistory(YtzRepairHistory.Entries);
            await RefreshYtzRepairPlanAsync(force: true);
        };

        _ytzAutoHealTimer = new System.Windows.Forms.Timer(components) { Interval = (int)YtzAutoHealInterval.TotalMilliseconds };
        _ytzAutoHealTimer.Tick += async (_, _) => await RunYtzAutoHealAsync();
        Shown += (_, _) => UpdateYtzAutoHealTimer();

        FormClosed += (_, _) =>
        {
            _ytzRepairTimer?.Stop();
            _ytzAutoHealTimer?.Stop();
        };
    }

    /// <summary>Light / dark change: the wizard's base colors and grids (called from ReapplyStrapChrome).</summary>
    private void ReapplyYtzV24Chrome()
    {
        if (ytzRepairView == null) return;
        ReapplyStrapChromeTo(tabYtzRepair);
        ytzRepairView.ApplyTheme();
        foreach (DataGridView grid in ytzRepairView.Grids) StrapUi.ApplyScrollbarTheme(grid, true);
    }

    // =====================================================================
    // Plan
    // =====================================================================

    /// <summary>Samples health and shows the issues. Rebuilds the grid only when something changed. Never throws.</summary>
    private async Task<IReadOnlyList<RepairCandidate>?> RefreshYtzRepairPlanAsync(bool force)
    {
        try
        {
            if (IsDisposed) return null;

            ClientHealthSnapshot? snapshot = await _ytzHealthMonitor.SampleAsync(YtzHealthInputs());
            if (snapshot == null || IsDisposed) return null;

            IReadOnlyList<RepairCandidate> plan = RepairCatalog.Plan(snapshot);
            string key = snapshot.Score + "|" + string.Join(";", plan.Select(c => c.Issue.Id + "=" + c.Issue.Value + "/" + c.Issue.Level));
            if (force || key != _ytzRepairPlanKey || !_ytzRepairShown)
            {
                _ytzRepairPlanKey = key;
                ytzRepairView.ShowPlan(snapshot, plan);
                _ytzRepairShown = true;
            }

            return plan;
        }
        catch
        {
            return null; // Diagnostics never break the app.
        }
    }

    /// <summary>Layout audit: waits (up to 10 s) until the wizard shows a real sample and the history.</summary>
    private async Task WaitForYtzRepairSampleAsync()
    {
        DateTime start = DateTime.UtcNow;
        ytzRepairView.ShowHistory(YtzRepairHistory.Entries);
        await RefreshYtzRepairPlanAsync(force: true);
        while (!_ytzRepairShown && DateTime.UtcNow - start < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(200);
            await RefreshYtzRepairPlanAsync(force: true);
        }

        Application.DoEvents();
    }

    // =====================================================================
    // Repairs
    // =====================================================================

    private async Task FixAllYtzSafeIssuesAsync()
    {
        IReadOnlyList<RepairCandidate>? plan = await RefreshYtzRepairPlanAsync(force: true);
        List<RepairCandidate> safe = (plan ?? Array.Empty<RepairCandidate>()).Where(c => c.Repair.Safety == RepairSafety.Safe).ToList();
        if (safe.Count == 0)
        {
            ytzRepairView.SetNote("No safe repairs are needed right now.");
            return;
        }

        await RunYtzRepairsAsync(safe, automatic: false);
    }

    /// <summary>
    /// Runs the repairs for these issues: each distinct action once, in order, with one history
    /// entry per issue. Then re-checks and shows the result. Never throws.
    /// </summary>
    private async Task RunYtzRepairsAsync(IReadOnlyList<RepairCandidate> candidates, bool automatic)
    {
        if (_ytzRepairBusy || IsDisposed || candidates.Count == 0) return;

        _ytzRepairBusy = true;
        var notes = new List<string>();
        int ok = 0, failed = 0;
        try
        {
            foreach (IGrouping<RepairActionId, RepairCandidate> group in candidates.Where(c => c.Repair.CanRun).GroupBy(c => c.Repair.Action))
            {
                RepairDefinition repair = group.First().Repair;
                ytzRepairView.SetBusy(true, (automatic ? "Auto Heal: " : "Repairing: ") + repair.Title + "…");

                RepairOutcome outcome;
                try
                {
                    outcome = await RunYtzRepairActionAsync(repair, automatic);
                }
                catch (Exception ex)
                {
                    outcome = new RepairOutcome(false, ex.Message);
                }

                if (IsDisposed) return;

                if (outcome.Recorded)
                {
                    foreach (RepairCandidate candidate in group) YtzRepairHistory.Record(candidate, outcome, automatic);
                    if (outcome.Success) ok++;
                    else failed++;
                }

                notes.Add(repair.Title + ": " + outcome.Note);
            }
        }
        finally
        {
            _ytzRepairBusy = false;
            if (!IsDisposed && automatic && ok + failed == 0)
            {
                ytzRepairView.SetBusy(false); // Auto Heal skipped everything (waiting): stay quiet.
            }
            else if (!IsDisposed)
            {
                _ytzHealthMonitor.InvalidateSlowChecks();
                string summary = notes.Count == 0 ? "Nothing to repair automatically: see the recommended fix."
                    : (automatic ? "Auto Heal: " : string.Empty) +
                      (ok + failed == 0 ? notes[^1]
                          : ok + " repair" + (ok == 1 ? "" : "s") + " done" + (failed > 0 ? ", " + failed + " failed" : string.Empty) +
                            (notes.Count == 1 ? ". " + notes[0] : ". Details are in the history below."));
                ytzRepairView.SetBusy(false, summary);
                ytzRepairView.ShowHistory(YtzRepairHistory.Entries);
                lblStatus.Text = summary;
                RefreshYtzHealth(force: true);
                if (tabMain.SelectedTab == tabYtzRepair) await RefreshYtzRepairPlanAsync(force: true);
            }
        }
    }

    /// <summary>One repair through the existing service. Outcomes with Recorded = false were not attempted (declined, skipped).</summary>
    private async Task<RepairOutcome> RunYtzRepairActionAsync(RepairDefinition repair, bool automatic)
    {
        if (LiveClientGuard.BackgroundTuneDisabled)
        {
            return new RepairOutcome(false, "Repairs are " + LiveClientGuard.SkippedNote + ".", Recorded: false);
        }

        if (automatic && (repair.Safety != RepairSafety.Safe || !repair.AutoHealAllowed))
        {
            return new RepairOutcome(false, "Not run automatically: it needs your approval.", Recorded: false);
        }

        switch (repair.Action)
        {
            case RepairActionId.ReapplyWindowsOptimization:
            {
                // The existing flow: consent dialog, backup, then Windows' UAC prompt.
                WinOptRunResult? result = await OptimizeYtzWindowsAsync();
                if (result == null) return new RepairOutcome(false, "Cancelled: nothing was changed.", Recorded: false);
                if (result.Cancelled) return new RepairOutcome(false, result.Message, Recorded: false);
                return new RepairOutcome(result.Ran && result.Failed == 0, result.Message);
            }

            case RepairActionId.ReapplyTimerConfiguration:
            {
                SoloBoostEngine? boost = _ytzBoost;
                if (boost == null) return new RepairOutcome(false, "Solo Game Boost is not running yet.", Recorded: false);

                bool switchedOn = false;
                if (!_strapSettings.SoloGameBoost)
                {
                    if (automatic) return new RepairOutcome(false, "Solo Game Boost is off: Auto Heal never turns it back on.", Recorded: false);
                    SetYtzSoloBoost(true); // The user asked for this fix.
                    switchedOn = true;
                }

                await Task.Run(() => boost.Tick(ProcessTuner.GetProtectedMainPids()));
                SoloBoostStatus status = boost.Status;
                return new RepairOutcome(true, (switchedOn ? "Solo Game Boost switched on. " : string.Empty) +
                    (status.Active ? "1 ms timer, High priority and no power throttling re-applied to your Main client."
                                   : "Ready: applied as soon as your Main client runs."));
            }

            case RepairActionId.RebuildThemeSync:
            {
                ClientThemeSyncManager? theme = _ytzClientTheme;
                if (theme == null) return new RepairOutcome(false, "Client theme sync is not available.", Recorded: false);
                if (_ytzThemeBusy) return new RepairOutcome(false, "The theme is already being updated: try again in a moment.", Recorded: false);
                if (automatic && IsYtzRobloxRunning()) return new RepairOutcome(false, "Waiting until Roblox is closed.", Recorded: false);

                _ytzThemeBusy = true;
                try
                {
                    ClientThemeResult result = await RunYtzWithLockRetryAsync(() => theme.ApplyNow("repair wizard"), r => r.Locked);
                    return new RepairOutcome(result.Success, result.Note);
                }
                finally
                {
                    _ytzThemeBusy = false;
                    if (!IsDisposed) RefreshYtzClientThemeStatus(keepNote: true);
                }
            }

            case RepairActionId.RebuildIsolatedClient:
            {
                if (automatic && IsYtzRobloxRunning()) return new RepairOutcome(false, "Waiting until Roblox is closed.", Recorded: false);
                IsolatedSyncResult result = await Task.Run(IsolatedClientManager.EnsureSynced);
                return new RepairOutcome(result.Success, result.Note);
            }

            default:
                return new RepairOutcome(false, "No automatic repair: " + repair.Description + ".", Recorded: false);
        }
    }

    private static bool IsYtzRobloxRunning()
    {
        System.Diagnostics.Process[] running = System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta");
        foreach (System.Diagnostics.Process p in running) p.Dispose();
        return running.Length > 0;
    }

    // =====================================================================
    // Auto Heal
    // =====================================================================

    private void SetYtzAutoHeal(bool on)
    {
        _strapSettings.AutoHealSafeIssues = on;
        SaveStrapSettings();
        UpdateYtzAutoHealTimer();
        string note = on
            ? "Auto Heal on: safe issues are repaired once when they appear (checked every minute)."
            : "Auto Heal off: repairs run only when you press a Fix button.";
        ytzRepairView.SetNote(note);
        lblStatus.Text = note;
    }

    /// <summary>
    /// v2.5: the one-minute health heartbeat (this timer) always samples, so the Diagnostics
    /// history covers the last hour; it repairs only when Auto Heal is on. Idle during a layout audit.
    /// </summary>
    private void UpdateYtzAutoHealTimer()
    {
        if (_ytzAutoHealTimer == null) return;
        _ytzAutoHealTimer.Enabled = StartupOptions.LayoutAuditFolder == null;
    }

    /// <summary>
    /// One heartbeat / Auto Heal pass: the Safe issues not repaired automatically in the last 24 hours, each
    /// repaired once (the cool-down stops repair loops, also when a repair fails). Never throws.
    /// </summary>
    private async Task RunYtzAutoHealAsync()
    {
        try
        {
            if (IsDisposed || _ytzRepairBusy) return;

            // v2.5 heartbeat: a read-only sample for the health history (skipped while a health page polls anyway).
            bool pagePolls = tabMain.SelectedTab == tabYtzHealth || tabMain.SelectedTab == tabYtzRepair ||
                             tabMain.SelectedTab == tabYtzDiagnostics || tabMain.SelectedTab == tabYtzMaintenance;
            ClientHealthSnapshot? snapshot = pagePolls ? _ytzHealthMonitor.Latest : await _ytzHealthMonitor.SampleAsync(YtzHealthInputs(background: true));
            if (snapshot == null || snapshot.TakenUtc == DateTime.MinValue || IsDisposed) return;

            // v2.5: scheduled maintenance rides on the same tick (one run per due time; it has its own safe repairs).
            if (await RunYtzScheduledMaintenanceIfDueAsync()) return;

            if (!_strapSettings.AutoHealSafeIssues || LiveClientGuard.BackgroundTuneDisabled) return;

            List<RepairCandidate> due = YtzAutoHealCandidates(snapshot);
            if (due.Count > 0) await RunYtzRepairsAsync(due, automatic: true);
        }
        catch
        {
            // The next pass tries again.
        }
    }

    /// <summary>
    /// The safe issues Auto Heal may repair now: Safe and allowed automatically, Solo Game Boost not
    /// switched back on, and not repaired automatically in the last 24 hours. v2.5: also used by
    /// scheduled maintenance, so both share the same limits.
    /// </summary>
    private List<RepairCandidate> YtzAutoHealCandidates(ClientHealthSnapshot snapshot) => RepairCatalog.Plan(snapshot)
        .Where(c => c.Repair.Safety == RepairSafety.Safe && c.Repair.AutoHealAllowed)
        .Where(c => c.Repair.Action != RepairActionId.ReapplyTimerConfiguration || _strapSettings.SoloGameBoost)
        .Where(c => !YtzRepairHistory.AttemptedAutomaticallyWithin(c.Issue.Id, YtzAutoHealCooldown))
        .ToList();
}
