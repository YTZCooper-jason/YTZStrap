// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Text;

namespace RobloxAccountManager;

/// <summary>
/// v2.7 Gaming Performance &amp; GPU Optimization Suite: the "Gaming Performance" and "GPU &amp; Profiles"
/// pages of the Windows &amp; Gaming section (both modes). Nothing new runs in the background:
/// <list type="bullet">
/// <item>analysis: every ClientHealthMonitor sample (the one-minute heartbeat, or every 3 s while a
/// health or gaming page is open through the Diagnostics timer) feeds GamingPerformanceAnalyzer;</item>
/// <item>latency: LivePingMonitor's recent readings; GPU: GpuDetector (cached); CPU load:
/// SystemMonitor; settings and backups: WindowsOptimizer; snapshots: HealthSnapshotStore;</item>
/// <item>profiles apply through WindowsOptimizer's backup, validation and elevated helper, with a
/// snapshot and a score on each side (Performance Verification).</item>
/// </list>
/// Nothing reads, patches or injects into Roblox.
/// </summary>
public partial class Form1
{
    private TabPage tabYtzGaming = null!;
    private TabPage tabYtzGpuProfiles = null!;
    private GamingPerformanceControl ytzGamingView = null!;
    private GpuProfilesControl ytzGpuProfilesView = null!;
    private readonly GamingPerformanceAnalyzer _ytzGaming = new();
    private int _ytzGamingAnalyzing;
    private bool _ytzGamingBusy;

    /// <summary>The Gaming Performance analysis (latest report and score history).</summary>
    internal GamingPerformanceAnalyzer YtzGaming => _ytzGaming;

    private bool YtzGamingPageOpen => tabYtzGaming != null && (tabMain.SelectedTab == tabYtzGaming || tabMain.SelectedTab == tabYtzGpuProfiles || YtzV28GamingPageOpen);

    /// <summary>The settings read on every analysis (registry only; the power plan comes from the health sample).</summary>
    private static readonly WinTweak[] YtzGamingLiveSettings = { WinTweak.GameMode, WinTweak.Hags, WinTweak.WindowedOptimizations, WinTweak.VariableRefreshRate, WinTweak.Mmcss, WinTweak.GameDvr };

    private void BuildYtzV27Pages()
    {
        tabYtzGaming = NewStrapPage("tabYtzGaming", "Gaming Performance");
        ytzGamingView = new GamingPerformanceControl
        {
            Name = "ytzGamingPerformance",
            Bounds = YtzScaled(new Rectangle(16, 12, GamingDashboardBase.DesignWidth, GamingDashboardBase.DesignHeight))
        };
        ytzGamingView.RecheckRequested += async (_, _) => await RecheckYtzGamingAsync();
        tabYtzGaming.Controls.Add(ytzGamingView);

        tabYtzGpuProfiles = NewStrapPage("tabYtzGpuProfiles", "GPU & Profiles");
        ytzGpuProfilesView = new GpuProfilesControl
        {
            Name = "ytzGpuProfiles",
            Bounds = YtzScaled(new Rectangle(16, 12, GamingDashboardBase.DesignWidth, GamingDashboardBase.DesignHeight))
        };
        ytzGpuProfilesView.ProfileSelected += (_, id) =>
        {
            _strapSettings.GamingProfile = id.ToString();
            SaveStrapSettings();
            ShowYtzGamingProfile();
        };
        ytzGpuProfilesView.CustomChanged += (_, tweaks) =>
        {
            _strapSettings.GamingCustomTweaks = tweaks.Select(t => t.ToString()).ToList();
            SaveStrapSettings();
            ShowYtzGamingProfile();
        };
        ytzGpuProfilesView.ApplyRequested += async (_, _) => await RunYtzGamingSafelyAsync(ApplyYtzGamingProfileAsync);
        ytzGpuProfilesView.ValidateRequested += async (_, _) => await RunYtzGamingSafelyAsync(ValidateYtzGamingProfileAsync);
        ytzGpuProfilesView.RestoreRequested += async (_, _) => await RunYtzGamingSafelyAsync(RestoreYtzGamingAsync);
        ytzGpuProfilesView.ExportRestoreRequested += (_, _) => ExportYtzRestoreFile();
        tabYtzGpuProfiles.Controls.Add(ytzGpuProfilesView);

        // Every health sample (any page or the heartbeat) feeds the analysis.
        _ytzHealthMonitor.Sampled += snapshot => PostYtzGamingAnalysis(snapshot);

        tabMain.SelectedIndexChanged += async (_, _) =>
        {
            if (!YtzGamingPageOpen) return;

            // Reuses the Diagnostics page's 3-second timer while a gaming page is open.
            _ytzDiagnosticsTimer?.Start();
            ShowYtzGaming();
            await _ytzHealthMonitor.SampleAsync(YtzHealthInputs()); // Sampled -> analysis -> page.
        };

        // v2.7 Restore Principle: an older backup is migrated forward once (the original is kept beside it).
        if (StartupOptions.LayoutAuditFolder == null)
        {
            string data = StrapDataFolder;
            _ = Task.Run(() => WindowsOptimizer.MigrateBackupFile(data));
        }

        ShowYtzGamingProfile();
        ytzGpuProfilesView.ShowVerification(_strapSettings.LastGamingVerification);
    }

    private void ReapplyYtzGamingChrome()
    {
        if (ytzGamingView == null) return;
        ReapplyStrapChromeTo(tabYtzGaming);
        ReapplyStrapChromeTo(tabYtzGpuProfiles);
        ytzGamingView.ApplyTheme();
        ytzGpuProfilesView.ApplyTheme();
    }

    // =====================================================================
    // Analysis
    // =====================================================================

    private GamingProfile CurrentYtzGamingProfile() =>
        GamingProfiles.Get(GamingProfiles.Parse(_strapSettings.GamingProfile), GamingProfiles.ParseTweaks(_strapSettings.GamingCustomTweaks));

    /// <summary>From the sampling thread: gathers the UI-side inputs on the UI thread, analyzes on a worker.</summary>
    private void PostYtzGamingAnalysis(ClientHealthSnapshot snapshot)
    {
        try
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(async () =>
            {
                if (IsDisposed) return;
                GamingReport? report = await AnalyzeYtzGamingAsync(snapshot);
                if (report != null && !IsDisposed && YtzGamingPageOpen) ShowYtzGaming();
            }));
        }
        catch
        {
            // Closing.
        }
    }

    /// <summary>One analysis (null when one is already running). UI thread in, worker inside. Never throws.</summary>
    private async Task<GamingReport?> AnalyzeYtzGamingAsync(ClientHealthSnapshot snapshot)
    {
        if (Interlocked.Exchange(ref _ytzGamingAnalyzing, 1) == 1) return null;
        try
        {
            ServerSession? session = PickStrapPrimarySession();
            bool inGame = session != null && session.InGame && session.ServerIp.Length > 0;
            IReadOnlyList<PingReading> pings = inGame ? (_ytzLivePing?.Recent ?? Array.Empty<PingReading>()) : Array.Empty<PingReading>();
            if (inGame) pings = pings.Where(p => p.Ip == session!.ServerIp).ToList();
            string region = session?.ServerRegion ?? string.Empty;
            string data = StrapDataFolder;
            HealthSnapshotStore snapshots = YtzSnapshots;

            return await Task.Run(() =>
            {
                int? cpu = SystemMonitor.SampleCpuLoadPercent();
                _ytzGaming.AddCpuSample(cpu);

                // v2.8: GPU 3D-engine load and the busiest core (Windows performance counters) for limiter detection.
                (int? gpuLoad, int? busiestCore) = SystemMonitor.SamplePerformanceCounters();
                _ytzGaming.AddPerformanceSample(gpuLoad, busiestCore);

                var settings = WindowsOptimizer.ReadStatus(data, YtzGamingLiveSettings);
                if (snapshot.Get(HealthCheckId.PowerPlan) is { } power && power.Level != HealthLevel.NotApplicable)
                {
                    settings.Add(new WinTweakStatus(WinTweak.PowerPlan, power.Level == HealthLevel.Good, false, true, "Now: " + power.Value));
                }

                return _ytzGaming.Record(new GamingInputs
                {
                    Health = snapshot,
                    Gpu = GpuDetector.Read(),
                    Settings = settings,
                    CpuLoadPercent = cpu,
                    RecentCpuLoads = _ytzGaming.RecentCpu,
                    GpuLoadPercent = gpuLoad,
                    BusiestCorePercent = busiestCore,
                    RecentGpuLoads = _ytzGaming.RecentGpu,
                    RecentCoreLoads = _ytzGaming.RecentCore,
                    Display = SystemMonitor.ReadDisplayMode(),
                    InGame = inGame,
                    RecentPings = pings,
                    Region = region,
                    Restore = RestoreHealthChecker.Check(data, snapshots, settings)
                });
            });
        }
        catch
        {
            return null;
        }
        finally
        {
            Interlocked.Exchange(ref _ytzGamingAnalyzing, 0);
        }
    }

    /// <summary>A fresh health sample and analysis, waiting for both (Apply / Re-check / audit).</summary>
    private async Task<GamingReport> SampleYtzGamingNowAsync()
    {
        ClientHealthSnapshot? snapshot = null;
        for (int i = 0; i < 25 && snapshot == null; i++)
        {
            snapshot = await _ytzHealthMonitor.SampleAsync(YtzHealthInputs());
            if (snapshot == null) await Task.Delay(200); // another sample was running
        }

        snapshot ??= _ytzHealthMonitor.Latest;
        for (int i = 0; i < 25; i++)
        {
            GamingReport? report = await AnalyzeYtzGamingAsync(snapshot);
            if (report != null) return report;
            await Task.Delay(200);
        }

        return _ytzGaming.Latest;
    }

    /// <summary>Both pages from the latest report (UI thread; no sampling).</summary>
    private void ShowYtzGaming()
    {
        if (ytzGamingView == null) return;
        try
        {
            DateTime now = DateTime.UtcNow;
            GamingReport report = _ytzGaming.Latest;

            // Score history: the live hour plus snapshots that carry a gaming score.
            List<(DateTime AtUtc, int Score)> history = _ytzGaming.History
                .Concat(YtzSnapshots.List().Where(s => s.GamingScore is int && now - s.TakenUtc <= DiagnosticsAnalyzer.TrendWindow)
                    .Select(s => (s.TakenUtc, s.GamingScore!.Value)))
                .OrderBy(p => p.Item1).ToList();

            IReadOnlyList<MaintenanceRecommendation> recommendations = MaintenanceRecommender.RecommendGaming(report);
            ytzGamingView.ShowReport(report, history, _strapSettings.LastGamingVerification, recommendations, now);
            ytzGpuProfilesView.ShowReport(report, now);
            ShowYtzGamingProfile();
            ShowYtzV28(); // v2.8: Intelligence and Graphics pages
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Gaming Performance could not be shown: " + CrashLog.Scrub(ex.Message);
        }
    }

    private void ShowYtzGamingProfile()
    {
        if (ytzGpuProfilesView == null) return;
        GamingProfile profile = CurrentYtzGamingProfile();
        ytzGpuProfilesView.ShowProfile(profile, GamingProfiles.ParseTweaks(_strapSettings.GamingCustomTweaks), _ytzGaming.Latest);
    }

    private async Task RecheckYtzGamingAsync()
    {
        ytzGamingView.SetBusy(true);
        try
        {
            GpuDetector.Read(force: true);
            _ytzHealthMonitor.InvalidateSlowChecks();
            await SampleYtzGamingNowAsync();
            if (IsDisposed) return;
            ShowYtzGaming();
            GamingReport r = _ytzGaming.Latest;
            lblStatus.Text = "Gaming Performance " + r.Score + " / 100 (" + HealthScore.BandName(r.Band) + "), readiness " + r.Readiness + ".";
        }
        finally
        {
            if (!IsDisposed) ytzGamingView.SetBusy(false);
        }
    }

    /// <summary>Layout audit: a real analysis before the page is checked.</summary>
    private async Task WaitForYtzGamingSampleAsync()
    {
        DateTime start = DateTime.UtcNow;
        while (_ytzGaming.Latest.TakenUtc == DateTime.MinValue && DateTime.UtcNow - start < TimeSpan.FromSeconds(10))
        {
            await SampleYtzGamingNowAsync();
            await Task.Delay(100);
        }

        ShowYtzGaming();
        Application.DoEvents();
    }

    // =====================================================================
    // Profiles: apply, validate, restore, export
    // =====================================================================

    private async Task RunYtzGamingSafelyAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            try
            {
                if (IsDisposed) return;
                lblStatus.Text = "Gaming Performance: " + CrashLog.Scrub(ex.Message);
                SetYtzGamingBusy(false);
            }
            catch
            {
                // The window is closing.
            }
        }
    }

    private void SetYtzGamingBusy(bool busy, string? note = null)
    {
        _ytzGamingBusy = busy;
        _ytzWinOptBusy = busy; // the Windows Optimization page shares the elevated helper
        ytzGpuProfilesView.SetBusy(busy);
        if (note != null) lblStatus.Text = note;
    }

    /// <summary>
    /// Before: a fresh score and a "Before" snapshot. Then the backup, validation and one elevated run
    /// (WindowsOptimizer.Apply with the profile's settings). After: the settings read back
    /// (validation), a fresh score and an "After" snapshot; the difference is the verification.
    /// </summary>
    private async Task ApplyYtzGamingProfileAsync()
    {
        if (_ytzGamingBusy || _ytzWinOptBusy) return;
        if (StartupOptions.LayoutAuditFolder != null) return; // an audit never changes Windows

        GamingProfile profile = CurrentYtzGamingProfile();
        if (profile.Tweaks.Count == 0)
        {
            lblStatus.Text = "The Custom profile has no settings ticked: nothing to apply.";
            return;
        }

        var text = new StringBuilder();
        text.AppendLine("Apply the " + profile.Name + " profile?").AppendLine();
        text.AppendLine("Turned on:");
        foreach (WinTweak t in profile.Tweaks) text.AppendLine("  •  " + WindowsOptimizer.Info(t).Title + "  (" + WindowsOptimizer.Info(t).Change + ")");
        text.AppendLine().AppendLine("Any other setting " + AppBrand.Name + " changed before goes back to your saved original.");
        text.AppendLine().AppendLine("Your current values are saved first (StrapData\\" + WindowsOptimizer.BackupFileName + ") and the backup is validated. " +
                                     "Restore Originals, or the exported .reg file, puts everything back. Windows asks for Administrator approval once." +
                                     (profile.NeedsRestart ? " A restart completes some of these changes." : string.Empty));
        text.AppendLine().Append("Nothing in Roblox is changed.");
        if (MessageBox.Show(this, text.ToString(), "Apply Gaming Performance Profile", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            lblStatus.Text = "Profile not applied: nothing was changed.";
            return;
        }

        SetYtzGamingBusy(true, "Measuring the score before the change…");
        try
        {
            GamingReport before = await SampleYtzGamingNowAsync();
            SaveYtzGamingSnapshot("Before " + profile.Name);

            SetYtzGamingBusy(true, "Saving and validating your current settings, then waiting for Administrator approval…");
            string data = StrapDataFolder;
            WinOptRunResult result = await Task.Run(() => WindowsOptimizer.Apply(data, profile.Tweaks));
            if (IsDisposed) return;

            if (!result.Ran)
            {
                lblStatus.Text = result.Cancelled ? result.Message : "Profile not applied: " + result.Message;
                return;
            }

            SetYtzGamingBusy(true, "Verifying: reading the settings back and measuring the score after the change…");
            _ytzHealthMonitor.InvalidateSlowChecks();
            List<WinTweakStatus> states = await Task.Run(() => WindowsOptimizer.ReadStatus(data, profile.Tweaks));
            int validated = states.Count(s => s.Optimized || !s.Available);
            GamingReport after = await SampleYtzGamingNowAsync();
            SaveYtzGamingSnapshot("After " + profile.Name);

            var record = new GamingVerificationRecord
            {
                AtUtc = DateTime.UtcNow,
                Kind = GamingVerificationRecord.KindProfile,
                Profile = profile.Name,
                Before = before.Score,
                After = after.Score,
                ReadinessBefore = before.Readiness,
                ReadinessAfter = after.Readiness,
                Validated = validated,
                Expected = profile.Tweaks.Count,
                RestartNeeded = profile.NeedsRestart
            };
            RecordYtzVerification(record); // v2.8: Verification History (also the v2.7 last verification)
            ShowYtzGaming();
            lblStatus.Text = (result.Failed == 0 && validated == profile.Tweaks.Count ? "✓ " : "") + profile.Name + " applied: Gaming Performance " +
                             record.Before + " → " + record.After + " (" + record.ImprovementText + "), " + validated + "/" + profile.Tweaks.Count + " settings verified. " +
                             result.Message + (profile.NeedsRestart ? " Restart Windows for the full effect." : string.Empty);
            ShowYtzVerificationResult(record);
        }
        finally
        {
            if (!IsDisposed)
            {
                SetYtzGamingBusy(false);
                await RefreshYtzWinOptAsync();
                ShowYtzGaming();
            }
        }
    }

    /// <summary>Reads every setting of the profile and the backup back; changes nothing.</summary>
    private async Task ValidateYtzGamingProfileAsync()
    {
        if (_ytzGamingBusy) return;
        GamingProfile profile = CurrentYtzGamingProfile();
        SetYtzGamingBusy(true, "Validating " + profile.Name + "…");
        try
        {
            string data = StrapDataFolder;
            (List<WinTweakStatus> states, WinBackupValidation backup) = await Task.Run(() =>
                (WindowsOptimizer.ReadStatus(data, WindowsOptimizer.AllTweaks.Select(t => t.Id)), WindowsOptimizer.ValidateBackup(data)));
            if (IsDisposed) return;

            List<WinTweakStatus> wanted = states.Where(s => profile.Tweaks.Contains(s.Id)).ToList();
            List<WinTweakStatus> missing = wanted.Where(s => s.Available && !s.Optimized).ToList();
            List<WinTweakStatus> extra = states.Where(s => !profile.Tweaks.Contains(s.Id) && s.Optimized && s.Id != WinTweak.GameMode).ToList();
            GamingProfileId? match = GamingProfiles.Match(states);

            string backupText = !backup.Exists ? "no backup (nothing changed by " + AppBrand.Name + ")"
                : backup.Healthy ? "backup valid (" + backup.RestorableEntries + " values" + (backup.HasPowerPlan ? " + power plan" : "") + ")"
                : "backup NOT valid: " + backup.Problem;
            lblStatus.Text = (missing.Count == 0 ? "✓ " + profile.Name + " is active" : profile.Name + ": " + missing.Count + " of " + wanted.Count + " not active (" +
                                                                                       string.Join(", ", missing.Select(s => GamingProfiles.ShortTitle(s.Id))) + ")") +
                             (extra.Count > 0 ? "; also on: " + string.Join(", ", extra.Select(s => GamingProfiles.ShortTitle(s.Id))) : string.Empty) +
                             (match is GamingProfileId m && m != profile.Id ? "; matches " + GamingProfiles.Get(m).Name : string.Empty) +
                             "  ·  " + backupText + ".";
        }
        finally
        {
            if (!IsDisposed) SetYtzGamingBusy(false);
        }

        await SampleYtzGamingNowAsync();
        if (!IsDisposed) ShowYtzGaming();
    }

    /// <summary>The Windows Optimization restore (validated, every saved original back, GPU settings included).</summary>
    private async Task RestoreYtzGamingAsync()
    {
        if (_ytzGamingBusy) return;
        GamingReport before = _ytzGaming.Latest;
        ytzGpuProfilesView.SetBusy(true);
        try
        {
            await RestoreYtzWindowsAsync();
        }
        finally
        {
            if (!IsDisposed) ytzGpuProfilesView.SetBusy(false);
        }

        if (IsDisposed) return;
        _ytzHealthMonitor.InvalidateSlowChecks();
        GamingReport after = await SampleYtzGamingNowAsync();
        if (IsDisposed) return;
        ShowYtzGaming();
        if (before.TakenUtc != DateTime.MinValue && (lblStatus.Text ?? string.Empty).StartsWith("✓", StringComparison.Ordinal))
        {
            lblStatus.Text += "  Gaming Performance " + before.Score + " → " + after.Score + ".";
        }
    }

    private void ExportYtzRestoreFile()
    {
        if (StartupOptions.LayoutAuditFolder != null) return;
        string data = StrapDataFolder;
        WinBackupValidation validation = WindowsOptimizer.ValidateBackup(data);
        WindowsSystemBackup? backup = WindowsOptimizer.LoadBackup(data);
        if (backup == null || !validation.Readable)
        {
            lblStatus.Text = validation.Exists ? "The backup cannot be read, so no restore file was made." : "Nothing to export: no setting has been changed by " + AppBrand.Name + ".";
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Title = "Export Restore File",
            FileName = AppBrand.Name + "-Restore-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".reg",
            Filter = "Registry file (*.reg)|*.reg",
            DefaultExt = "reg",
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            // .reg files are UTF-16 LE with a byte-order mark (what Registry Editor writes).
            File.WriteAllText(dialog.FileName, WindowsOptimizer.BuildRegRestoreFile(backup), Encoding.Unicode);
            lblStatus.Text = "Restore file saved as " + Path.GetFileName(dialog.FileName) + ": " + validation.RestorableEntries + " values" +
                             (validation.HasPowerPlan ? " and the power plan command" : string.Empty) + ". It works without " + AppBrand.Name + ".";
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Restore file not saved: " + DiagnosticReport.Sanitize(ex.Message);
        }
    }

    /// <summary>A snapshot on one side of a profile change (the snapshot store; skipped in audits).</summary>
    private void SaveYtzGamingSnapshot(string note)
    {
        if (StartupOptions.LayoutAuditFolder != null || _ytzHealthMonitor.Latest.TakenUtc == DateTime.MinValue) return;
        try
        {
            HealthSnapshotRecord record = CurrentYtzSnapshotRecord();
            record.Note = note;
            YtzSnapshots.Save(record);
        }
        catch
        {
            // Verification still uses the measured scores.
        }
    }
}
