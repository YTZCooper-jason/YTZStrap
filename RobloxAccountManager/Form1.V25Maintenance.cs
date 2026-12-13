// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// v2.5 Maintenance Suite (fourth page of Health &amp; Diagnostics, both modes):
/// <list type="bullet">
/// <item>Scheduled Maintenance: Disabled / Run at Startup / Daily / Weekly, driven by the existing
/// one-minute health heartbeat (the v2.4 Auto Heal timer). The last-run time is saved before a
/// run starts, so each due time runs once; Safe Repairs use exactly Auto Heal's candidates and
/// limits (once per issue a day, never Windows settings, never under --no-background-tune).</item>
/// <item>Smart Recommendations: MaintenanceRecommender over DiagnosticsAnalyzer's numbers.</item>
/// <item>Snapshots: HealthSnapshotStore (save / load / compare against now).</item>
/// </list>
/// No new monitor: every number comes from ClientHealthMonitor, RepairHistoryManager and DiagnosticsAnalyzer.
/// </summary>
public partial class Form1
{
    private const int YtzMaintReportsKept = 10;

    private TabPage tabYtzMaintenance = null!;
    private MaintenanceCenterControl ytzMaintenanceView = null!;
    private HealthSnapshotStore? _ytzSnapshots;
    private HealthSnapshotRecord? _ytzSnapshotBaseline;
    private SnapshotComparison? _ytzSnapshotComparison;
    private readonly DateTime _ytzAppStartUtc = DateTime.UtcNow;
    private bool _ytzMaintRanThisSession;
    private bool _ytzMaintBusy;

    internal HealthSnapshotStore YtzSnapshots => _ytzSnapshots ??= new HealthSnapshotStore(StrapDataFolder);

    private MaintenanceSchedule YtzMaintSchedule => MaintenanceScheduler.Parse(_strapSettings.MaintenanceSchedule);
    private MaintenanceTasks YtzMaintTasks => (MaintenanceTasks)_strapSettings.MaintenanceTasks;

    private void BuildYtzV25MaintenancePage()
    {
        tabYtzMaintenance = NewStrapPage("tabYtzMaintenance", "Maintenance");

        ytzMaintenanceView = new MaintenanceCenterControl
        {
            Name = "ytzMaintenanceCenter",
            Bounds = YtzScaled(new Rectangle(16, 12, MaintenanceCenterControl.DesignWidth, MaintenanceCenterControl.DesignHeight))
        };
        _strapSettings.MaintenanceLog ??= new List<MaintenanceRunRecord>();
        ytzMaintenanceView.SetSettings(YtzMaintSchedule, YtzMaintTasks);
        ytzMaintenanceView.ScheduleChanged += (_, schedule) =>
        {
            _strapSettings.MaintenanceSchedule = schedule.ToString();
            SaveStrapSettings();
            ShowYtzMaintenance();
            lblStatus.Text = "Scheduled maintenance: " + MaintenanceScheduler.Name(schedule) + ".";
        };
        ytzMaintenanceView.TasksChanged += (_, tasks) =>
        {
            _strapSettings.MaintenanceTasks = (int)tasks;
            SaveStrapSettings();
            ShowYtzMaintenance();
        };
        ytzMaintenanceView.RunNowRequested += async (_, _) => await RunYtzMaintenanceAsync("Run Now");
        ytzMaintenanceView.SaveSnapshotRequested += (_, _) => SaveYtzSnapshot();
        ytzMaintenanceView.LoadSnapshotRequested += (_, _) => LoadYtzSnapshot();
        ytzMaintenanceView.CompareRequested += (_, _) => CompareYtzSnapshot();
        tabYtzMaintenance.Controls.Add(ytzMaintenanceView);

        tabMain.SelectedIndexChanged += async (_, _) =>
        {
            if (tabMain.SelectedTab != tabYtzMaintenance) return;
            ShowYtzMaintenance();
            if (_ytzHealthMonitor.Latest.TakenUtc == DateTime.MinValue || DateTime.UtcNow - _ytzHealthMonitor.Latest.TakenUtc > TimeSpan.FromSeconds(30))
            {
                await _ytzHealthMonitor.SampleAsync(YtzHealthInputs()); // Sampled refreshes the page.
            }
        };

        // New samples and repairs refresh the page while it is open (same events as the Diagnostics page).
        _ytzHealthMonitor.Sampled += _ => PostYtzMaintenanceRefresh();
        YtzRepairHistory.Changed += PostYtzMaintenanceRefresh;
    }

    private void ReapplyYtzMaintenanceChrome()
    {
        if (ytzMaintenanceView == null) return;
        ReapplyStrapChromeTo(tabYtzMaintenance);
        ytzMaintenanceView.ApplyTheme();
        StrapUi.ApplyScrollbarTheme(ytzMaintenanceView.RecommendationsGrid, true);
    }

    private void PostYtzMaintenanceRefresh()
    {
        try
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(() =>
            {
                if (!IsDisposed && tabMain.SelectedTab == tabYtzMaintenance) ShowYtzMaintenance();
            }));
        }
        catch
        {
            // Closing.
        }
    }

    /// <summary>The page from the current data (no sampling).</summary>
    private void ShowYtzMaintenance()
    {
        if (ytzMaintenanceView == null) return;

        DateTime now = DateTime.UtcNow;
        (ClientHealthSnapshot snapshot, HealthHistoryStats stats, RepairAnalytics analytics, IReadOnlyList<RepairHistoryEntry> entries) = YtzDiagnosticsData(now);

        MaintenanceSchedule schedule = YtzMaintSchedule;
        DateTime? next = MaintenanceScheduler.NextRunUtc(schedule, _strapSettings.MaintenanceLastRunUtc, _ytzAppStartUtc, _ytzMaintRanThisSession);
        string nextText = schedule == MaintenanceSchedule.Disabled ? "Not scheduled" : MaintenanceScheduler.DescribeNext(next, schedule, now);
        string tasks = MaintenanceScheduler.Name(schedule) + "  ·  " + MaintenanceScheduler.TaskNames(YtzMaintTasks);
        MaintenanceRunRecord? last = _strapSettings.MaintenanceLog.FirstOrDefault();
        string lastText = last == null ? "Last run: never" :
            "Last run: " + last.AtUtc.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture) + " (" + last.Trigger + "), score " + last.Score;
        ytzMaintenanceView.ShowSchedule(nextText, schedule == MaintenanceSchedule.Disabled ? StrapPalette.Muted : StrapPalette.Accent, tasks, lastText);
        if (!_ytzMaintBusy)
        {
            ytzMaintenanceView.SetStatus(schedule == MaintenanceSchedule.Disabled
                ? "Idle  ·  schedule off"
                : "Idle  ·  next run " + nextText.ToLowerInvariant(), busy: false);
        }

        ytzMaintenanceView.ShowActivity(_strapSettings.MaintenanceLog);
        ytzMaintenanceView.ShowRecommendations(MaintenanceRecommender.Recommend(snapshot, stats, analytics), stats, analytics);

        IReadOnlyList<HealthSnapshotRecord> saved = YtzSnapshots.List();
        _ytzSnapshotBaseline ??= saved.FirstOrDefault();
        ytzMaintenanceView.ShowSnapshot(_ytzSnapshotBaseline, saved.Count, _ytzSnapshotComparison);
    }

    /// <summary>The live snapshot and the numbers every Diagnostics / Maintenance view uses.</summary>
    private (ClientHealthSnapshot Snapshot, HealthHistoryStats Stats, RepairAnalytics Analytics, IReadOnlyList<RepairHistoryEntry> Entries) YtzDiagnosticsData(DateTime nowUtc)
    {
        ClientHealthSnapshot snapshot = _ytzHealthMonitor.Latest;
        IReadOnlyList<RepairHistoryEntry> entries = YtzRepairHistory.Entries;
        HealthHistoryStats stats = DiagnosticsAnalyzer.HistoryStats(_ytzHealthMonitor.History,
            snapshot.TakenUtc == DateTime.MinValue ? null : snapshot.Score, nowUtc);
        return (snapshot, stats, DiagnosticsAnalyzer.Repairs(entries, nowUtc), entries);
    }

    /// <summary>Layout audit: a real sample before the page is checked.</summary>
    private async Task WaitForYtzMaintenanceSampleAsync()
    {
        DateTime start = DateTime.UtcNow;
        while (_ytzHealthMonitor.Latest.TakenUtc == DateTime.MinValue && DateTime.UtcNow - start < TimeSpan.FromSeconds(10))
        {
            await _ytzHealthMonitor.SampleAsync(YtzHealthInputs());
            await Task.Delay(200);
        }

        ShowYtzMaintenance();
        Application.DoEvents();
    }

    // =====================================================================
    // Scheduled maintenance
    // =====================================================================

    /// <summary>Called by the heartbeat: runs maintenance when the schedule says it is due. True when it ran.</summary>
    private async Task<bool> RunYtzScheduledMaintenanceIfDueAsync()
    {
        MaintenanceSchedule schedule = YtzMaintSchedule;
        if (schedule == MaintenanceSchedule.Disabled || _ytzMaintBusy || StartupOptions.LayoutAuditFolder != null) return false;

        DateTime? next = MaintenanceScheduler.NextRunUtc(schedule, _strapSettings.MaintenanceLastRunUtc, _ytzAppStartUtc, _ytzMaintRanThisSession);
        if (next is not DateTime due || DateTime.UtcNow < due) return false;

        await RunYtzMaintenanceAsync(MaintenanceScheduler.Name(schedule));
        return true;
    }

    /// <summary>
    /// One maintenance run with the selected tasks. The run is marked (last-run time saved) before
    /// any task starts, so a failure can never make it repeat. Never throws.
    /// </summary>
    private async Task RunYtzMaintenanceAsync(string trigger)
    {
        if (_ytzMaintBusy || IsDisposed) return;
        _ytzMaintBusy = true;

        MaintenanceTasks tasks = YtzMaintTasks;
        var record = new MaintenanceRunRecord { AtUtc = DateTime.UtcNow, Trigger = trigger };
        var notes = new List<string>();

        _ytzMaintRanThisSession = true;
        _strapSettings.MaintenanceLastRunUtc = record.AtUtc;
        SaveStrapSettings();
        ytzMaintenanceView?.SetStatus("Running maintenance…", busy: true);

        try
        {
            // 1. Health Scan: a fresh sample with the slow checks re-read.
            ClientHealthSnapshot snapshot = _ytzHealthMonitor.Latest;
            if (tasks.HasFlag(MaintenanceTasks.HealthScan) || snapshot.TakenUtc == DateTime.MinValue)
            {
                _ytzHealthMonitor.InvalidateSlowChecks();
                ClientHealthSnapshot? fresh = await _ytzHealthMonitor.SampleAsync(YtzHealthInputs());
                if (fresh == null)
                {
                    await Task.Delay(1500); // Another sample was running; use it.
                    fresh = _ytzHealthMonitor.Latest;
                }

                snapshot = fresh;
                notes.Add("health " + snapshot.Score + " (" + snapshot.Issues.Count + " issue" + (snapshot.Issues.Count == 1 ? "" : "s") + ")");
            }

            record.Score = snapshot.Score;

            // 2. Safe Repairs: Auto Heal's candidates and limits.
            if (tasks.HasFlag(MaintenanceTasks.SafeRepairs))
            {
                if (LiveClientGuard.BackgroundTuneDisabled)
                {
                    notes.Add("repairs skipped (--no-background-tune)");
                }
                else
                {
                    List<RepairCandidate> due = YtzAutoHealCandidates(snapshot);
                    if (due.Count == 0)
                    {
                        notes.Add("no safe repairs due");
                    }
                    else
                    {
                        DateTime before = DateTime.UtcNow;
                        await RunYtzRepairsAsync(due, automatic: true);
                        List<RepairHistoryEntry> made = YtzRepairHistory.Entries.Where(e => e.Automatic && e.AtUtc >= before).ToList();
                        record.Repairs = made.Count;
                        record.RepairsFailed = made.Count(e => !e.Success);
                        notes.Add(made.Count + " safe repair" + (made.Count == 1 ? "" : "s") + (record.RepairsFailed > 0 ? ", " + record.RepairsFailed + " failed" : string.Empty));
                        snapshot = _ytzHealthMonitor.Latest;
                        record.Score = snapshot.Score;
                    }
                }
            }

            // 3. Diagnostics Refresh: history, analytics and recommendations recomputed and shown.
            if (tasks.HasFlag(MaintenanceTasks.DiagnosticsRefresh))
            {
                if (tabMain.SelectedTab == tabYtzDiagnostics) ShowYtzDiagnostics(repairs: true);
                notes.Add("diagnostics refreshed");
            }

            // 4. Report Generation: a scrubbed report in StrapData\Reports (the newest 10 kept).
            if (tasks.HasFlag(MaintenanceTasks.ReportGeneration) && StartupOptions.LayoutAuditFolder == null)
            {
                string? name = await Task.Run(() => SaveYtzMaintenanceReport(snapshot));
                record.ReportSaved = name != null;
                notes.Add(name != null ? "report " + name : "report not saved");
            }
        }
        catch (Exception ex)
        {
            notes.Add("stopped: " + DiagnosticReport.Sanitize(ex.Message));
        }
        finally
        {
            record.Note = DiagnosticReport.Sanitize(string.Join("; ", notes));
            _strapSettings.MaintenanceLog ??= new List<MaintenanceRunRecord>();
            _strapSettings.MaintenanceLog.Insert(0, record);
            if (_strapSettings.MaintenanceLog.Count > MaintenanceScheduler.MaxLog)
            {
                _strapSettings.MaintenanceLog.RemoveRange(MaintenanceScheduler.MaxLog, _strapSettings.MaintenanceLog.Count - MaintenanceScheduler.MaxLog);
            }

            SaveStrapSettings();
            _ytzMaintBusy = false;

            if (!IsDisposed)
            {
                string summary = "Maintenance (" + trigger + "): " + (notes.Count == 0 ? "nothing to do" : string.Join(", ", notes)) + ".";
                lblStatus.Text = summary;
                ytzMaintenanceView?.SetStatus("Done " + record.AtUtc.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture) + ": " +
                                              (notes.Count == 0 ? "nothing to do" : string.Join(", ", notes)) + ".", busy: false);
                if (tabMain.SelectedTab == tabYtzMaintenance) ShowYtzMaintenanceKeepStatus();
            }
        }
    }

    /// <summary>Refreshes the page but keeps the "Done …" status line.</summary>
    private void ShowYtzMaintenanceKeepStatus()
    {
        _ytzMaintBusy = true; // ShowYtzMaintenance leaves the status line alone while busy.
        try
        {
            ShowYtzMaintenance();
        }
        finally
        {
            _ytzMaintBusy = false;
        }
    }

    /// <summary>StrapData\Reports\YTZStrap-Diagnostic-*.txt; returns the file name. Keeps the newest 10.</summary>
    private string? SaveYtzMaintenanceReport(ClientHealthSnapshot snapshot)
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            (_, HealthHistoryStats stats, RepairAnalytics analytics, IReadOnlyList<RepairHistoryEntry> entries) = YtzDiagnosticsData(now);
            string folder = Path.Combine(StrapDataFolder, "Reports");
            Directory.CreateDirectory(folder);
            string name = DiagnosticReport.FileNameFor(DateTime.Now);
            File.WriteAllText(Path.Combine(folder, name),
                DiagnosticReport.Build(snapshot, stats, analytics, entries, IsStrapSoloMode ? "Solo Strap" : "Multi-Alt", now),
                new System.Text.UTF8Encoding(false));

            foreach (string old in Directory.GetFiles(folder, "YTZStrap-Diagnostic-*.txt").OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase).Skip(YtzMaintReportsKept))
            {
                try
                {
                    File.Delete(old);
                }
                catch
                {
                    // Next run.
                }
            }

            return name;
        }
        catch
        {
            return null;
        }
    }

    // =====================================================================
    // Snapshots
    // =====================================================================

    private HealthSnapshotRecord CurrentYtzSnapshotRecord()
    {
        (ClientHealthSnapshot snapshot, HealthHistoryStats stats, RepairAnalytics analytics, _) = YtzDiagnosticsData(DateTime.UtcNow);
        HealthSnapshotRecord record = HealthSnapshotRecord.From(snapshot, stats, analytics);

        // v2.7: snapshots also keep the Gaming Performance and Readiness scores (Score History, verification).
        GamingReport gaming = _ytzGaming.Latest;
        if (gaming.TakenUtc != DateTime.MinValue)
        {
            record.GamingScore = gaming.Score;
            record.GamingReadiness = gaming.Readiness;
            record.FpsStability = gaming.FrameStability; // v2.9 Performance Trends
            record.LatencyQuality = gaming.Latency.StabilityScore;
        }

        return record;
    }

    private void SaveYtzSnapshot()
    {
        if (StartupOptions.LayoutAuditFolder != null) return;
        if (_ytzHealthMonitor.Latest.TakenUtc == DateTime.MinValue)
        {
            lblStatus.Text = "No health sample yet: wait a moment, then save the snapshot.";
            return;
        }

        HealthSnapshotRecord? previous = _ytzSnapshotBaseline ?? YtzSnapshots.List().FirstOrDefault();
        HealthSnapshotRecord record = CurrentYtzSnapshotRecord();
        string? name = YtzSnapshots.Save(record);
        lblStatus.Text = name != null ? "Snapshot saved: " + name + " (StrapData\\" + HealthSnapshotStore.FolderName + ")." : "The snapshot could not be saved.";

        // The earlier snapshot stays the baseline, so Compare shows the change since then.
        _ytzSnapshotBaseline = previous ?? record;
        _ytzSnapshotComparison = previous != null ? new SnapshotComparison(previous, record) : null;
        ShowYtzMaintenance();
    }

    private void LoadYtzSnapshot()
    {
        if (StartupOptions.LayoutAuditFolder != null) return;
        Directory.CreateDirectory(YtzSnapshots.Folder);
        using var dialog = new OpenFileDialog
        {
            Title = "Load Health Snapshot",
            Filter = "YTZStrap health snapshot (*.json)|*.json",
            InitialDirectory = YtzSnapshots.Folder,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        HealthSnapshotRecord? record = HealthSnapshotStore.Load(dialog.FileName);
        if (record == null)
        {
            lblStatus.Text = "That file is not a " + AppBrand.Name + " health snapshot.";
            return;
        }

        _ytzSnapshotBaseline = record;
        _ytzSnapshotComparison = null;
        lblStatus.Text = "Baseline: " + record.Describe() + ". Press Compare to check it against now.";
        ShowYtzMaintenance();
    }

    private void CompareYtzSnapshot()
    {
        if (_ytzSnapshotBaseline == null) return;
        _ytzSnapshotComparison = new SnapshotComparison(_ytzSnapshotBaseline, CurrentYtzSnapshotRecord());
        lblStatus.Text = "Compared with " + _ytzSnapshotBaseline.Describe() + ": " + _ytzSnapshotComparison.Verdict +
                         " (score " + SnapshotComparison.Delta(_ytzSnapshotComparison.ScoreDelta, true).Text + ").";
        ShowYtzMaintenance();
    }
}
