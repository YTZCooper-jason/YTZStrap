// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Text;

namespace RobloxAccountManager;

/// <summary>
/// v2.8 Performance Intelligence &amp; User Trust. Four pages, no new background work:
/// <list type="bullet">
/// <item>Windows &amp; Gaming > Intelligence: the dashboard over the v2.7 analysis (every health
/// sample feeds GamingPerformanceAnalyzer, which now also detects the limiter and diagnoses FPS),
/// with one-click recommendation fixes and the Verification History;</item>
/// <item>Windows &amp; Gaming > Graphics: the Graphics Preference Manager and the GPU optimizations;</item>
/// <item>Appearance > Launch Method: Enhanced or Standard Roblox Launch;</item>
/// <item>About > Privacy &amp; Security: what is accessed, stored and never stored.</item>
/// </list>
/// Every change goes through WindowsOptimizer (backup first, validation, read back, restore) and is
/// measured before and after (snapshots on each side, the scores, a Verification History entry).
/// </summary>
public partial class Form1
{
    private TabPage tabYtzIntelligence = null!;
    private TabPage tabYtzGraphics = null!;
    private TabPage tabYtzLaunchMethod = null!;
    private TabPage tabYtzPrivacy = null!;
    private PerformanceIntelligenceControl ytzIntelView = null!;
    private GraphicsPreferenceControl ytzGraphicsView = null!;
    private LaunchMethodControl ytzLaunchView = null!;
    private PrivacyCentreControl ytzPrivacyView = null!; // v3.0: with Privacy Mode
    private DateTime _ytzGraphicsShownUtc = DateTime.MinValue;
    private bool _ytzGraphicsRefreshing;

    private bool YtzV28GamingPageOpen => tabYtzIntelligence != null && (tabMain.SelectedTab == tabYtzIntelligence || tabMain.SelectedTab == tabYtzGraphics || YtzInsightsOpen);

    private IReadOnlyList<GamingVerificationRecord> YtzVerificationHistory => _strapSettings.GamingVerificationHistory;

    private void BuildYtzV28Pages()
    {
        Rectangle bounds = YtzScaled(new Rectangle(16, 12, GamingDashboardBase.DesignWidth, GamingDashboardBase.DesignHeight));

        tabYtzIntelligence = NewStrapPage("tabYtzIntelligence", "Performance Intelligence");
        ytzIntelView = new PerformanceIntelligenceControl { Name = "ytzPerformanceIntelligence", Bounds = bounds };
        ytzIntelView.RecheckRequested += async (_, _) => await RunYtzGamingSafelyAsync(RecheckYtzIntelligenceAsync);
        ytzIntelView.FixRequested += async (_, id) => await RunYtzGamingSafelyAsync(() => ApplyYtzFixAsync(id));
        ytzIntelView.FixAllRequested += async (_, _) => await RunYtzGamingSafelyAsync(ApplyYtzAllFixesAsync);
        tabYtzIntelligence.Controls.Add(ytzIntelView);

        tabYtzGraphics = NewStrapPage("tabYtzGraphics", "Graphics");
        ytzGraphicsView = new GraphicsPreferenceControl { Name = "ytzGraphicsPreference", Bounds = bounds };
        ytzGraphicsView.ApplyHighPerformanceRequested += async (_, _) => await RunYtzGamingSafelyAsync(() => SetYtzGraphicsPreferenceAsync(GraphicsPreference.HighPerformance, null));
        ytzGraphicsView.ApplySystemDefaultRequested += async (_, _) => await RunYtzGamingSafelyAsync(() => SetYtzGraphicsPreferenceAsync(GraphicsPreference.NotSet, null));
        ytzGraphicsView.ValidateRequested += async (_, _) => await RunYtzGamingSafelyAsync(ValidateYtzGraphicsAsync);
        ytzGraphicsView.RestoreRequested += async (_, _) => await RunYtzGamingSafelyAsync(RestoreYtzGraphicsAsync);
        ytzGraphicsView.EnableSettingRequested += async (_, tweak) => await RunYtzGamingSafelyAsync(() => EnableYtzGpuSettingAsync(tweak));
        tabYtzGraphics.Controls.Add(ytzGraphicsView);

        tabYtzLaunchMethod = NewStrapPage("tabYtzLaunchMethod", "Launch Method");
        ytzLaunchView = new LaunchMethodControl { Name = "ytzLaunchMethod", Bounds = bounds };
        ytzLaunchView.MethodSelected += (_, method) => SetYtzLaunchMethod(method);
        ytzLaunchView.ValidateRequested += (_, _) => ValidateYtzLaunchMethod();
        ytzLaunchView.RestoreDefaultRequested += (_, _) => SetYtzLaunchMethod(LaunchMethods.Enhanced, confirm: false);
        ytzLaunchView.PlayerBetaModeSelected += (_, mode) => SetYtzPlayerBetaMode(mode); // v3.0
        ytzLaunchView.RegisterHandlerRequested += (_, _) => RegisterYtzThisVersion(); // v3.0
        tabYtzLaunchMethod.Controls.Add(ytzLaunchView);

        tabYtzPrivacy = NewStrapPage("tabYtzPrivacy", "Privacy & Security");
        ytzPrivacyView = new PrivacyCentreControl { Name = "ytzPrivacySecurity", Bounds = bounds };
        tabYtzPrivacy.Controls.Add(ytzPrivacyView);

        // v3.0 fix: the saved launch method is applied by ApplyYtzLoadedRuntimeSettings right after
        // strap_settings.json is loaded. Assigning it here (the page is built before the load) put
        // the built-in Enhanced default into effect for every launch from the app.

        tabMain.SelectedIndexChanged += async (_, _) =>
        {
            if (tabMain.SelectedTab == tabYtzLaunchMethod)
            {
                ShowYtzLaunchMethod();
                return;
            }

            // Sampling and the 3-second timer: the v2.7 handler (YtzGamingPageOpen covers these pages).
            if (tabMain.SelectedTab == tabYtzGraphics) await RefreshYtzGraphicsAsync();
        };

        ShowYtzLaunchMethod();
        ytzGraphicsView.ShowVerification(YtzVerificationHistory.FirstOrDefault(r => r.Kind == GamingVerificationRecord.KindGpu));
    }

    private void ReapplyYtzV28Chrome()
    {
        if (ytzIntelView == null) return;
        foreach (TabPage page in new[] { tabYtzIntelligence, tabYtzGraphics, tabYtzLaunchMethod, tabYtzPrivacy }) ReapplyStrapChromeTo(page);
        ytzIntelView.ApplyTheme();
        ytzGraphicsView.ApplyTheme();
        ytzLaunchView.ApplyTheme();
        ytzPrivacyView.ApplyTheme();
    }

    // =====================================================================
    // Dashboard
    // =====================================================================

    private List<ActionableRecommendation> CurrentYtzActionableRecommendations() =>
        ActionableRecommendation.From(MaintenanceRecommender.RecommendGaming(_ytzGaming.Latest), YtzVerificationHistory);

    /// <summary>The v2.8 pages from the latest report (UI thread; called by ShowYtzGaming).</summary>
    private void ShowYtzV28()
    {
        if (ytzIntelView == null) return;
        ytzIntelView.ShowReport(_ytzGaming.Latest, CurrentYtzActionableRecommendations(), YtzVerificationHistory);
        if (tabMain.SelectedTab == tabYtzGraphics && DateTime.UtcNow - _ytzGraphicsShownUtc > TimeSpan.FromSeconds(15)) _ = RefreshYtzGraphicsAsync();
        if (YtzInsightsOpen) ShowYtzInsights(); // v2.9: the Insights page follows every sample
    }

    private async Task RecheckYtzIntelligenceAsync()
    {
        ytzIntelView.SetBusy(true);
        try
        {
            GpuDetector.Read(force: true);
            _ytzHealthMonitor.InvalidateSlowChecks();
            await SampleYtzGamingNowAsync();
            if (IsDisposed) return;
            ShowYtzGaming();
            PerformanceInsight i = _ytzGaming.Latest.Insight;
            lblStatus.Text = "Performance Intelligence: " + i.Limiter.Name + " (confidence " + i.Limiter.ConfidenceText + "), FPS potential " + i.Fps.Potential +
                             ", Gaming Performance " + _ytzGaming.Latest.Score + ".";
        }
        finally
        {
            if (!IsDisposed) ytzIntelView.SetBusy(false);
        }
    }

    // =====================================================================
    // Measured changes (Performance Verification)
    // =====================================================================

    /// <summary>The outcome of one change for verification: whether it ran, how many settings read back, of how many.</summary>
    private sealed record YtzChangeOutcome(WinOptRunResult Result, int Validated, int Expected, bool RestartNeeded);

    private void SetYtzV28Busy(bool busy, string? note = null)
    {
        SetYtzGamingBusy(busy, note); // the v2.7 lock: one elevated helper at a time
        ytzIntelView.SetBusy(busy);
        ytzGraphicsView.SetBusy(busy);
    }

    /// <summary>
    /// A fresh score and a "Before" snapshot, the change, then a fresh score and an "After" snapshot:
    /// the difference is recorded in the Verification History and shown. Null when nothing ran.
    /// </summary>
    private async Task<GamingVerificationRecord?> MeasureYtzChangeAsync(string kind, string name, string fixId, string busyNote, Func<Task<YtzChangeOutcome>> change)
    {
        if (_ytzGamingBusy || _ytzWinOptBusy) return null;
        if (StartupOptions.LayoutAuditFolder != null) return null; // an audit never changes Windows

        SetYtzV28Busy(true, "Measuring the score before the change…");
        try
        {
            GamingReport before = await SampleYtzGamingNowAsync();
            SaveYtzGamingSnapshot("Before " + name);

            SetYtzV28Busy(true, busyNote);
            YtzChangeOutcome outcome = await change();
            if (IsDisposed) return null;
            if (!outcome.Result.Ran)
            {
                lblStatus.Text = outcome.Result.Cancelled ? outcome.Result.Message : name + " not applied: " + outcome.Result.Message;
                return null;
            }

            SetYtzV28Busy(true, "Verifying: reading the change back and measuring the score after it…");
            _ytzHealthMonitor.InvalidateSlowChecks();
            GpuDetector.Read(force: true);
            GamingReport after = await SampleYtzGamingNowAsync();
            SaveYtzGamingSnapshot("After " + name);

            var record = new GamingVerificationRecord
            {
                AtUtc = DateTime.UtcNow,
                Kind = kind,
                FixId = fixId,
                Profile = name,
                Before = before.Score,
                After = after.Score,
                ReadinessBefore = before.Readiness,
                ReadinessAfter = after.Readiness,
                Validated = outcome.Validated,
                Expected = outcome.Expected,
                RestartNeeded = outcome.RestartNeeded
            };
            RecordYtzVerification(record);

            lblStatus.Text = (outcome.Result.Failed == 0 && outcome.Validated >= outcome.Expected ? "✓ " : "") + name + ": Gaming Performance " +
                             record.Before + " → " + record.After + " (" + record.ImprovementText + "), readiness " + record.ReadinessBefore + " → " + record.ReadinessAfter +
                             ", " + outcome.Validated + "/" + outcome.Expected + " verified. " + outcome.Result.Message +
                             (outcome.RestartNeeded ? " Restart Windows for the full effect." : string.Empty);
            ShowYtzVerificationResult(record);
            return record;
        }
        finally
        {
            if (!IsDisposed)
            {
                SetYtzV28Busy(false);
                await RefreshYtzWinOptAsync();
                await RefreshYtzGraphicsAsync();
                ShowYtzGaming();
            }
        }
    }

    /// <summary>Adds a record to the Verification History (newest first, capped) and keeps the v2.7 "last verification".</summary>
    private void RecordYtzVerification(GamingVerificationRecord record)
    {
        _strapSettings.LastGamingVerification = record;
        _strapSettings.GamingVerificationHistory.Insert(0, record);
        if (_strapSettings.GamingVerificationHistory.Count > GamingVerificationRecord.HistoryCapacity)
        {
            _strapSettings.GamingVerificationHistory.RemoveRange(GamingVerificationRecord.HistoryCapacity, _strapSettings.GamingVerificationHistory.Count - GamingVerificationRecord.HistoryCapacity);
        }

        SaveStrapSettings();
        ytzGpuProfilesView?.ShowVerification(record);
        if (record.Kind == GamingVerificationRecord.KindGpu || record.FixId == "gaming-gpu-preference") ytzGraphicsView?.ShowVerification(record);
    }

    /// <summary>The before / after window, shown automatically after every measured change.</summary>
    private void ShowYtzVerificationResult(GamingVerificationRecord record)
    {
        if (!_strapSettings.ShowVerificationResults || StartupOptions.LayoutAuditFolder != null || IsDisposed) return;
        try
        {
            using var dialog = new VerificationResultDialog(record);
            dialog.ShowDialog(this);
        }
        catch
        {
            // The status bar already has the result.
        }
    }

    private async Task<YtzChangeOutcome> ApplyYtzSettingsAsync(IReadOnlyCollection<WinTweak> tweaks)
    {
        string data = StrapDataFolder;
        WinOptRunResult result = await Task.Run(() => WindowsOptimizer.Apply(data, tweaks, additive: true));
        if (!result.Ran) return new YtzChangeOutcome(result, 0, tweaks.Count, false);
        List<WinTweakStatus> states = await Task.Run(() => WindowsOptimizer.ReadStatus(data, tweaks));
        return new YtzChangeOutcome(result, states.Count(s => s.Optimized || !s.Available), tweaks.Count, tweaks.Contains(WinTweak.Hags));
    }

    private async Task<YtzChangeOutcome> ApplyYtzGraphicsAsync(GraphicsPreference preference)
    {
        string data = StrapDataFolder;
        WinOptRunResult result = await Task.Run(() => WindowsOptimizer.SetRobloxGraphicsPreference(data, preference));
        return new YtzChangeOutcome(result, result.Ok, result.Ok + result.Failed, false);
    }

    // =====================================================================
    // One-Click Recommendation Fixes
    // =====================================================================

    private bool ConfirmYtzChange(string title, string what, IEnumerable<string> changes, bool needsAdmin, bool needsRestart)
    {
        var text = new StringBuilder();
        text.AppendLine(what).AppendLine();
        foreach (string c in changes) text.AppendLine("  •  " + c);
        text.AppendLine().AppendLine("Your current values are saved first (StrapData\\" + WindowsOptimizer.BackupFileName + ") and the backup is validated; nothing changes otherwise. " +
                                     "The score is measured before and after, and every setting is read back." +
                                     (needsAdmin ? " Windows asks for Administrator approval once." : " No Administrator prompt is needed.") +
                                     (needsRestart ? " A restart completes the change." : string.Empty));
        text.AppendLine().Append("Restore Originals (GPU & Profiles) or the exported .reg file puts it back. Nothing in Roblox is changed.");
        return MessageBox.Show(this, text.ToString(), title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    private async Task ApplyYtzFixAsync(string recommendationId)
    {
        if (_ytzGamingBusy || _ytzWinOptBusy || StartupOptions.LayoutAuditFolder != null) return;
        RecommendationFix? fix = RecommendationFixes.For(recommendationId);
        MaintenanceRecommendation? rec = MaintenanceRecommender.RecommendGaming(_ytzGaming.Latest).FirstOrDefault(r => r.Id == recommendationId);
        if (fix == null || rec == null) return;

        if (fix.Kind == FixKind.GraphicsPreference)
        {
            await SetYtzGraphicsPreferenceAsync(GraphicsPreference.HighPerformance, rec);
            return;
        }

        bool admin = WindowsOptimizer.NeedsElevation(fix.Tweaks);
        if (!ConfirmYtzChange("Apply Fix: " + rec.Title, fix.Explanation + (rec.Impact > 0 ? " Estimated gain: " + rec.GainText + "." : string.Empty),
                fix.Tweaks.Select(t => WindowsOptimizer.Info(t).Title + "  (" + WindowsOptimizer.Info(t).Change + ")"), admin, fix.NeedsRestart))
        {
            lblStatus.Text = "Fix not applied: nothing was changed.";
            return;
        }

        await MeasureYtzChangeAsync(GamingVerificationRecord.KindFix, rec.Title, rec.Id,
            admin ? "Saving and validating your current settings, then waiting for Administrator approval…" : "Saving and validating your current settings, then applying…",
            () => ApplyYtzSettingsAsync(fix.Tweaks));
    }

    /// <summary>"Apply Supported Gaming Settings": every Windows-setting fix of the current recommendations in one run.</summary>
    private async Task ApplyYtzAllFixesAsync()
    {
        if (_ytzGamingBusy || _ytzWinOptBusy || StartupOptions.LayoutAuditFolder != null) return;
        List<WinTweak> tweaks = RecommendationFixes.SupportedSettings(MaintenanceRecommender.RecommendGaming(_ytzGaming.Latest));
        if (tweaks.Count == 0)
        {
            lblStatus.Text = "Nothing to fix in one click: no supported Windows setting is recommended right now.";
            return;
        }

        bool admin = WindowsOptimizer.NeedsElevation(tweaks);
        if (!ConfirmYtzChange("Apply Supported Gaming Settings", "Turn on every recommended Windows setting below in one run. Nothing else changes.",
                tweaks.Select(t => WindowsOptimizer.Info(t).Title + "  (" + WindowsOptimizer.Info(t).Change + ")"), admin, tweaks.Contains(WinTweak.Hags)))
        {
            lblStatus.Text = "Fixes not applied: nothing was changed.";
            return;
        }

        await MeasureYtzChangeAsync(GamingVerificationRecord.KindFix, "Supported gaming settings (" + tweaks.Count + ")", "gaming-all",
            admin ? "Saving and validating your current settings, then waiting for Administrator approval…" : "Saving and validating your current settings, then applying…",
            () => ApplyYtzSettingsAsync(tweaks));
    }

    // =====================================================================
    // Graphics Preference Manager and GPU optimizations
    // =====================================================================

    /// <summary>Reads the assignment and the GPU settings off the UI thread and shows them.</summary>
    private async Task RefreshYtzGraphicsAsync()
    {
        if (ytzGraphicsView == null || _ytzGraphicsRefreshing) return;
        _ytzGraphicsRefreshing = true;
        try
        {
            string data = StrapDataFolder;
            (GraphicsPreferenceStatus status, List<WinTweakStatus> settings) = await Task.Run(() =>
            {
                WinBackupValidation backup = WindowsOptimizer.ValidateBackup(data);
                return (GraphicsPreferenceStatus.Read(GpuDetector.Read(), backup.GraphicsEntries),
                    WindowsOptimizer.ReadStatus(data, GraphicsPreferenceControl.GpuSettings));
            });
            if (IsDisposed) return;
            ytzGraphicsView.ShowStatus(status, settings);
            _ytzLastGraphicsStatus = status; // v2.9: Insights and the diagnostic package
            _ytzGraphicsShownUtc = DateTime.UtcNow;
        }
        catch
        {
            // The next refresh tries again.
        }
        finally
        {
            _ytzGraphicsRefreshing = false;
        }
    }

    private async Task SetYtzGraphicsPreferenceAsync(GraphicsPreference preference, MaintenanceRecommendation? fromRecommendation)
    {
        if (_ytzGamingBusy || _ytzWinOptBusy || StartupOptions.LayoutAuditFolder != null) return;
        string name = preference == GraphicsPreference.HighPerformance ? "Graphics preference: High performance" : "Graphics preference: System default";
        bool high = preference == GraphicsPreference.HighPerformance;
        if (!ConfirmYtzChange(high ? "Apply High Performance" : "Apply System Default",
                high ? "Assign Roblox to the dedicated GPU (Windows Settings > System > Display > Graphics: High performance)."
                     : "Set Roblox back to Windows' \"Let Windows decide\".",
                new[] { AppBrand.Name + "'s Roblox client and the stock Roblox client: " + GpuDetector.PreferenceName(preference) }, false, false))
        {
            lblStatus.Text = "Graphics preference not changed.";
            return;
        }

        await MeasureYtzChangeAsync(fromRecommendation != null ? GamingVerificationRecord.KindFix : GamingVerificationRecord.KindGpu,
            fromRecommendation?.Title ?? name, fromRecommendation?.Id ?? string.Empty,
            "Saving and validating Roblox's current graphics preference, then applying…", () => ApplyYtzGraphicsAsync(preference));
    }

    private async Task EnableYtzGpuSettingAsync(WinTweak tweak)
    {
        if (_ytzGamingBusy || _ytzWinOptBusy || StartupOptions.LayoutAuditFolder != null) return;
        WinTweakInfo info = WindowsOptimizer.Info(tweak);
        var selection = new[] { tweak };
        bool admin = WindowsOptimizer.NeedsElevation(selection);
        if (!ConfirmYtzChange("Turn On: " + info.Title, info.What, new[] { info.Title + "  (" + info.Change + ")" }, admin, tweak == WinTweak.Hags))
        {
            lblStatus.Text = "GPU setting not changed.";
            return;
        }

        await MeasureYtzChangeAsync(GamingVerificationRecord.KindGpu, GamingProfiles.ShortTitle(tweak), string.Empty,
            admin ? "Saving and validating, then waiting for Administrator approval…" : "Saving and validating, then applying…",
            () => ApplyYtzSettingsAsync(selection));
    }

    /// <summary>Reads every Roblox client's assignment and the backup back; changes nothing.</summary>
    private async Task ValidateYtzGraphicsAsync()
    {
        string data = StrapDataFolder;
        (GraphicsPreferenceStatus status, WinBackupValidation backup) = await Task.Run(() =>
        {
            WinBackupValidation b = WindowsOptimizer.ValidateBackup(data);
            return (GraphicsPreferenceStatus.Read(GpuDetector.Read(force: true), b.GraphicsEntries), b);
        });
        if (IsDisposed) return;
        await RefreshYtzGraphicsAsync();

        int high = status.Clients.Count(c => c.Preference == GraphicsPreference.HighPerformance);
        string backupText = !backup.Exists || backup.GraphicsEntries == 0 ? "no graphics backup (nothing changed by " + AppBrand.Name + ")"
            : backup.Healthy ? "backup valid (" + backup.GraphicsEntries + " graphics value" + (backup.GraphicsEntries == 1 ? "" : "s") + ")"
            : "backup NOT valid: " + backup.Problem;
        lblStatus.Text = (status.Level == HealthLevel.Good ? "✓ " : "") + "Graphics preference: " + status.Status + " · " + high + " of " + status.Clients.Count +
                         " Roblox client" + (status.Clients.Count == 1 ? "" : "s") + " on High performance · " + backupText + ".";
    }

    private async Task RestoreYtzGraphicsAsync()
    {
        if (_ytzGamingBusy || _ytzWinOptBusy || StartupOptions.LayoutAuditFolder != null) return;
        string data = StrapDataFolder;
        await MeasureYtzChangeAsync(GamingVerificationRecord.KindRestore, "Graphics preference restored", string.Empty, "Restoring Roblox's original graphics preference…", async () =>
        {
            WinOptRunResult result = await Task.Run(() => WindowsOptimizer.RestoreRobloxGraphicsPreference(data));
            return new YtzChangeOutcome(result, result.Ok > 0 && result.Failed == 0 ? 1 : 0, 1, false);
        });
    }

    // =====================================================================
    // Launch Method
    // =====================================================================

    private void ShowYtzLaunchMethod()
    {
        if (ytzLaunchView == null) return;
        YtzLaunchState state = ReadYtzLaunchState(detectProcesses: false);
        ytzLaunchView.ShowMethod(_strapSettings.LaunchMethod, state.Report.Summary, state.Recommendation, _strapSettings.LaunchMethodMigratedFrom, _strapSettings.PlayerBetaLaunchMode);
        ytzLaunchView.ShowLaunchChecks(state.Mismatch, state.Handler); // v3.0
        ShowYtzLaunchCompatibility(state);
    }

    private void SetYtzLaunchMethod(string method, bool confirm = true)
    {
        string next = LaunchMethods.Parse(method);
        if (next == LaunchMethods.Parse(_strapSettings.LaunchMethod))
        {
            ShowYtzLaunchMethod();
            return;
        }

        if (confirm && next != LaunchMethods.Enhanced && StartupOptions.LayoutAuditFolder == null)
        {
            var text = new StringBuilder("Use the " + LaunchMethods.DisplayName(next) + "?").AppendLine().AppendLine();
            text.AppendLine(LaunchMethods.Summary(next)).AppendLine();
            text.AppendLine("What changes compared with " + LaunchMethods.DisplayName(_strapSettings.LaunchMethod) + ":");
            foreach (LaunchFeature f in LaunchMethods.Compatibility.Where(f => f.For(next) != f.For(_strapSettings.LaunchMethod)))
            {
                text.AppendLine("  •  " + f.Feature + ": " + f.For(next));
            }

            // v3.0: exactly what differs from a normal Roblox start with the new method (and its mode).
            text.AppendLine().AppendLine("With this method:");
            foreach (string d in LaunchMethods.Differences(next, RobloxLauncher.PlayerBetaTuning)) text.AppendLine("  •  " + d);
            text.AppendLine().AppendLine("Kept: account launches, sessions, Discord, health, diagnostics and Launch History.");
            text.AppendLine().Append("Nothing is deleted. Restore Default switches back at any time.");
            if (MessageBox.Show(this, text.ToString(), "Launch Method", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                ShowYtzLaunchMethod();
                return;
            }
        }

        _strapSettings.LaunchMethod = next;
        _strapSettings.LaunchMethodChangedUtc = DateTime.UtcNow; // v3.0: older launches no longer count for the mismatch check
        if (StartupOptions.LayoutAuditFolder == null) SaveStrapSettings();
        RobloxLauncher.Method = next;
        ShowYtzLaunchMethod();
        LaunchMethodValidation v = LaunchMethods.Validate(next);
        lblStatus.Text = "Launch method: " + LaunchMethods.DisplayName(next) + " from the next launch · " + v.Status.ToLowerInvariant() + ".";
    }

    /// <summary>v3.0 RobloxPlayerBeta Launch Mode (Compatibility Mode or Compatibility + Tuning), from the next launch.</summary>
    private void SetYtzPlayerBetaMode(string mode)
    {
        bool tuning = LaunchMethods.IsTuningMode(mode);
        _strapSettings.PlayerBetaLaunchMode = tuning ? LaunchMethods.ModeTuning : LaunchMethods.ModeCompatibility;
        if (StartupOptions.LayoutAuditFolder == null) SaveStrapSettings();
        RobloxLauncher.PlayerBetaTuning = tuning;
        ShowYtzLaunchMethod();
        lblStatus.Text = "RobloxPlayerBeta Launch Mode: " + LaunchMethods.ModeName(LaunchMethods.PlayerBeta, tuning) + " from the next RobloxPlayerBeta launch" +
                         (LaunchMethods.IsPlayerBeta(_strapSettings.LaunchMethod) ? "." : " (the current method is " + LaunchMethods.DisplayName(_strapSettings.LaunchMethod) + ").");
    }
    /// <summary>
    /// v3.0 [Register This Version]: roblox-player: links open this copy, so browser launches follow
    /// its launch method and settings. Same registration as the Appearance bootstrapper switch.
    /// </summary>
    private void RegisterYtzThisVersion()
    {
        HandlerOwnership before = BootstrapLauncher.ReadHandlerOwnership();
        if (StartupOptions.LayoutAuditFolder != null) return;
        string question = string.Join(Environment.NewLine, before.Warnings) + Environment.NewLine + Environment.NewLine +
                          "Register this copy (" + AppBrand.DisplayVersion + ", " + Path.Combine(ClientKinds.PortableFolder(BootstrapLauncher.ExecutablePath), Path.GetFileName(BootstrapLauncher.ExecutablePath)) +
                          ") as the roblox-player: handler?" + Environment.NewLine + Environment.NewLine +
                          "Play on Roblox.com will then follow this copy's launch method (" + LaunchMethods.DisplayName(_strapSettings.LaunchMethod) + ") and settings. " +
                          "Turning the bootstrapper off (Appearance) gives the links back to Roblox.";
        if (MessageBox.Show(this, question, "Register This Version", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) != DialogResult.Yes) return;

        bool ok = BootstrapLauncher.RegisterProtocol(out string message);
        if (ok)
        {
            _strapSettings.Phase2Bootstrapper = true;
            SaveStrapSettings();
            _strapLoadingUi = true;
            try
            {
                if (chkStrapP2Bootstrapper != null) chkStrapP2Bootstrapper.Checked = true;
            }
            finally
            {
                _strapLoadingUi = false;
            }
        }

        UpdateStrapProtocolState();
        ShowYtzLaunchMethod();
        lblStatus.Text = (ok ? "✓ " : string.Empty) + message;
    }

    private void ValidateYtzLaunchMethod()
    {
        YtzLaunchState state = ReadYtzLaunchState(detectProcesses: true);
        LaunchMethodValidation v = state.Report.Summary;
        ytzLaunchView.ShowMethod(_strapSettings.LaunchMethod, v, state.Recommendation, _strapSettings.LaunchMethodMigratedFrom, _strapSettings.PlayerBetaLaunchMode);
        ytzLaunchView.ShowLaunchChecks(state.Mismatch, state.Handler); // v3.0
        ShowYtzLaunchCompatibility(state);
        lblStatus.Text = (v.Ready ? "✓ " : "") + LaunchMethods.DisplayName(_strapSettings.LaunchMethod) + ": " + v.Status + " · " + v.Detail +
                         (state.Recommendation.Differs ? "  Recommended: " + LaunchMethods.DisplayName(state.Recommendation.Recommended) + "." : string.Empty);
    }

    // =====================================================================
    // Diagnostics and the layout audit
    // =====================================================================

    /// <summary>The v2.8 entries of the diagnostic package (scrubbed again by DiagnosticPackage).</summary>
    private IReadOnlyList<(string Name, string Text)> YtzV28DiagnosticEntries()
    {
        var intelligence = new StringBuilder();
        GamingReport report = _ytzGaming.Latest;
        intelligence.AppendLine(report.TakenUtc == DateTime.MinValue ? "No Performance Intelligence sample yet." : report.Insight.ToText());
        intelligence.AppendLine("Actionable recommendations:");
        foreach (ActionableRecommendation a in CurrentYtzActionableRecommendations())
        {
            intelligence.AppendLine("  [" + a.Recommendation.SeverityName + "] " + a.Recommendation.Title + " · " + (a.Fix?.Subsystem ?? a.Recommendation.Area) + " · " + a.Status +
                                    (a.Recommendation.Impact > 0 ? " · estimated gain " + a.Recommendation.GainText : string.Empty) + " · " + a.Validation);
        }

        var history = new StringBuilder("VERIFICATION HISTORY (newest first)").AppendLine();
        foreach (GamingVerificationRecord v in YtzVerificationHistory)
        {
            history.AppendLine(v.AtUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC  " + v.Kind + ": " + v.Describe() +
                               "; readiness " + v.ReadinessBefore + " → " + v.ReadinessAfter);
        }

        if (YtzVerificationHistory.Count == 0) history.AppendLine("No measured changes yet.");

        return new[]
        {
            ("Performance-Intelligence.txt", intelligence.ToString()),
            ("Launch-Method.txt", YtzLaunchMethodText()), // v2.9: + validation checks, recommendation, processes, tools
            ("Verification-History.txt", history.ToString())
        };
    }

    /// <summary>Layout audit: real values on the v2.8 pages before they are checked.</summary>
    private async Task WaitForYtzV28PageAsync(TabPage page)
    {
        if (page == tabYtzIntelligence || page == tabYtzGraphics)
        {
            await WaitForYtzGamingSampleAsync();
            ShowYtzV28();
            if (page == tabYtzGraphics) await RefreshYtzGraphicsAsync();
        }
        else if (page == tabYtzLaunchMethod)
        {
            ShowYtzLaunchMethod();
        }

        Application.DoEvents();
    }

    /// <summary>Layout audit: the section's sub-navigation shows every page name in full.</summary>
    private List<string> AuditYtzSubNav()
    {
        var found = new List<string>();
        if (segStrapSubNav is not { Visible: true }) return found;

        // The control scales every segment (text + padding) to its width: a label is cut only
        // when its scaled segment is narrower than the text itself.
        List<int> widths = segStrapSubNav.Items.Select(i => TextRenderer.MeasureText(i, segStrapSubNav.Font, Size.Empty, TextFormatFlags.NoPrefix).Width).ToList();
        float sum = widths.Sum(w => w + S(22));
        float scale = sum > 0 ? (segStrapSubNav.Width - S(6)) / sum : 1f;
        for (int i = 0; i < widths.Count; i++)
        {
            if ((widths[i] + S(22)) * scale < widths[i] + S(4))
            {
                found.Add("cut text: sub-navigation label \"" + segStrapSubNav.Items[i] + "\" needs " + (widths[i] + S(4)) + " px, has " +
                          (int)((widths[i] + S(22)) * scale));
            }
        }

        return found;
    }

    /// <summary>Layout audit: the verification window with demo values (nothing is measured or saved).</summary>
    private static VerificationResultDialog YtzDemoVerificationDialog() => new(new GamingVerificationRecord
    {
        AtUtc = DateTime.UtcNow,
        Kind = GamingVerificationRecord.KindFix,
        Profile = "HAGS disabled",
        Before = 74,
        After = 91,
        ReadinessBefore = 68,
        ReadinessAfter = 88,
        Validated = 1,
        Expected = 1,
        RestartNeeded = true
    });
}
