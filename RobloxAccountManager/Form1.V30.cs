// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace RobloxAccountManager;

/// <summary>
/// v3.0 "Trust Through Transparency". A new sidebar category, Security &amp; Transparency, holds
/// Privacy (with Privacy Mode), Transparency, the Security Audit, Network Activity, Data Access and
/// the System Change Ledger; Appearance gains Launches (Launch History, Statistics and the Live
/// Launch Monitor). Everything extends an existing system:
/// <list type="bullet">
/// <item>launches come from RobloxLauncher / LaunchMonitor (one record per launch, any source);</item>
/// <item>network activity is recorded by the one handler every HttpClient already goes through;</item>
/// <item>the audit reuses Restore Health, the Health Score formula and the update manifest;</item>
/// <item>the ledger reads the backups Windows Optimization and Graphics already keep;</item>
/// <item>the Transparency Report and the new diagnostic entries reuse the diagnostic scrubber.</item>
/// </list>
/// No telemetry, no uploads, no new background service: the pages refresh only while open.
/// </summary>
public partial class Form1
{
    private TabPage tabYtzLaunches = null!;
    private TabPage tabYtzAudit = null!;
    private TabPage tabYtzNetwork = null!;
    private TabPage tabYtzData = null!;
    private TabPage tabYtzChanges = null!;
    private LaunchHistoryControl ytzLaunchesView = null!;
    private SecurityAuditControl ytzAuditView = null!;
    private NetworkActivityControl ytzNetworkView = null!;
    private DataAccessControl ytzDataView = null!;
    private ChangeLedgerControl ytzChangesView = null!;
    private SecurityAuditReport _ytzAudit = SecurityAuditReport.Empty;
    private bool _ytzAuditBusy;
    private bool _ytzChangesBusy;
    private bool _ytzTrustDirty;
    private System.Windows.Forms.Timer? _ytzTrustTimer;
    private IReadOnlyList<LaunchRecord>? _ytzAuditDemoLaunches;

    private static string YtzProgramFolder => AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);

    /// <summary>The trust logs live in StrapData; the layout audit writes nothing.</summary>
    private void InitYtzTrust()
    {
        string? folder = StartupOptions.LayoutAuditFolder != null ? null : StrapDataFolder;
        NetworkActivityLog.Folder = folder;
        LaunchHistoryStore.Folder = folder;
        DataAccessLog.Folder = folder;
        // v3.0 fix: PrivacyMode.Active is set by ApplyYtzLoadedRuntimeSettings after the load (here
        // the settings were still the defaults, so a saved Privacy Mode was off after every restart).
        LaunchMonitor.PlaceName = placeId =>
        {
            try
            {
                return _games.ToList().FirstOrDefault(g => g.PlaceId == placeId)?.Name;
            }
            catch
            {
                return null;
            }
        };
    }

    private void BuildYtzV30Pages()
    {
        InitYtzTrust();
        Rectangle bounds = YtzScaled(new Rectangle(16, 12, GamingDashboardBase.DesignWidth, GamingDashboardBase.DesignHeight));

        tabYtzLaunches = NewStrapPage("tabYtzLaunches", "Launches");
        ytzLaunchesView = new LaunchHistoryControl { Name = "ytzLaunchHistory", Bounds = bounds };
        ytzLaunchesView.ExportRequested += (_, _) => ExportYtzText("Launch_History.txt", YtzLaunchHistoryText(LaunchHistoryStore.Load()));
        ytzLaunchesView.LearnMoreRequested += (_, _) => ShowYtzLearnMore(LearnMoreTopics.LaunchHistory, LearnMoreTopics.LaunchMethodsTopic);
        tabYtzLaunches.Controls.Add(ytzLaunchesView);

        tabYtzAudit = NewStrapPage("tabYtzAudit", "Security Audit");
        ytzAuditView = new SecurityAuditControl { Name = "ytzSecurityAudit", Bounds = bounds };
        ytzAuditView.RunRequested += async (_, _) => await RunYtzSecurityAuditAsync(online: true);
        ytzAuditView.ReportRequested += async (_, _) => await ExportYtzTransparencyReportAsync();
        ytzAuditView.FixRequested += (_, fix) => ApplyYtzAuditFix(fix);
        ytzAuditView.LearnMoreRequested += (_, _) => ShowYtzLearnMore(LearnMoreTopics.SecurityAuditTopic, LearnMoreTopics.Roblosecurity);
        tabYtzAudit.Controls.Add(ytzAuditView);

        tabYtzNetwork = NewStrapPage("tabYtzNetwork", "Network Activity");
        ytzNetworkView = new NetworkActivityControl { Name = "ytzNetworkActivity", Bounds = bounds };
        ytzNetworkView.RefreshRequested += (_, _) => ShowYtzNetwork();
        ytzNetworkView.ExportRequested += (_, _) => ExportYtzText("Network_Activity.txt", NetworkActivityLog.ToText(DateTime.UtcNow));
        ytzNetworkView.LearnMoreRequested += (_, _) => ShowYtzLearnMore(LearnMoreTopics.NetworkViewer, LearnMoreTopics.PrivacyModeTopic);
        tabYtzNetwork.Controls.Add(ytzNetworkView);

        tabYtzData = NewStrapPage("tabYtzData", "Data Access");
        ytzDataView = new DataAccessControl { Name = "ytzDataAccess", Bounds = bounds };
        ytzDataView.OpenFolderRequested += (_, _) => OpenYtzFolder(StrapDataFolder);
        ytzDataView.ExportRequested += async (_, _) => ExportYtzText("Data_Access.txt", (await Task.Run(() => DataInventory.Take(StrapDataFolder, YtzProgramFolder))).ToText());
        ytzDataView.LearnMoreRequested += (_, _) => ShowYtzLearnMore(LearnMoreTopics.DataAccess, LearnMoreTopics.Roblosecurity);
        tabYtzData.Controls.Add(ytzDataView);

        tabYtzChanges = NewStrapPage("tabYtzChanges", "System Change Ledger");
        ytzChangesView = new ChangeLedgerControl { Name = "ytzChangeLedger", Bounds = bounds };
        ytzChangesView.RefreshRequested += async (_, _) => await ShowYtzChangesAsync();
        ytzChangesView.PreviewUninstallRequested += async (_, _) => await PreviewYtzUninstallAsync();
        ytzChangesView.RestoreRequested += async (_, change) => await RestoreYtzChangeAsync(change);
        ytzChangesView.LearnMoreRequested += (_, _) => ShowYtzLearnMore(LearnMoreTopics.ChangeLedger, LearnMoreTopics.WindowsChanges, LearnMoreTopics.GraphicsAssignment);
        tabYtzChanges.Controls.Add(ytzChangesView);

        // Privacy & Security (v2.8) gains Privacy Mode; Transparency (v2.9) is generated from the catalogs.
        if (ytzPrivacyView != null)
        {
            ytzPrivacyView.ToggleRequested += (_, _) => ToggleYtzPrivacyMode();
            ytzPrivacyView.LearnMoreRequested += (_, _) => ShowYtzLearnMore(LearnMoreTopics.PrivacyModeTopic, LearnMoreTopics.Roblosecurity, LearnMoreTopics.GraphicsAssignment);
            ytzPrivacyView.ShowMode(_strapSettings.PrivacyModeOn, _strapSettings.PrivacyModeRestore);
        }

        tabMain.SelectedIndexChanged += async (_, _) =>
        {
            TabPage? page = tabMain.SelectedTab;
            bool live = page == tabYtzLaunches || page == tabYtzNetwork;
            if (_ytzTrustTimer != null) _ytzTrustTimer.Enabled = live;
            if (page == tabYtzLaunches) ShowYtzLaunches();
            else if (page == tabYtzNetwork) ShowYtzNetwork();
            else if (page == tabYtzData) await ShowYtzDataAsync();
            else if (page == tabYtzChanges) await ShowYtzChangesAsync();
            else if (page == tabYtzAudit && _ytzAudit.TakenUtc == DateTime.MinValue) await RunYtzSecurityAuditAsync(online: false);
        };

        // Live pages: redrawn at most every 1.5 s while open, only when something changed.
        _ytzTrustTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _ytzTrustTimer.Tick += (_, _) =>
        {
            if (!_ytzTrustDirty) return;
            _ytzTrustDirty = false;
            if (tabMain.SelectedTab == tabYtzLaunches) ShowYtzLaunches();
            else if (tabMain.SelectedTab == tabYtzNetwork) ShowYtzNetwork();
        };
        LaunchMonitor.StageChanged += _ => _ytzTrustDirty = true;
        LaunchHistoryStore.Changed += () => _ytzTrustDirty = true;
        NetworkActivityLog.Changed += () => _ytzTrustDirty = true;

        // v3.0 Standard Launch tracking: a client found behind Roblox's launcher is attributed and
        // verified at once (the v2.9 20-second check stays as the fallback).
        RobloxLauncher.HandOffAttributed += _ =>
        {
            if (StartupOptions.LayoutAuditFolder != null) return;
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(new Action(async () =>
                {
                    if (!IsDisposed) VerifyYtzStandardLaunch(await Task.Run(() => RobloxProcessIdentity.Detect(_strapSettings.LaunchMethod)));
                }));
            }
            catch
            {
                // Closing.
            }
        };

        FormClosed += (_, _) =>
        {
            _ytzTrustTimer?.Stop();
            DataAccessLog.Flush();
        };

        ShowYtzLaunches();
        ytzAuditView.ShowReport(_ytzAudit);
    }

    /// <summary>v3.0 sidebar category (both modes; last in the stack, above About).</summary>
    private StrapSection BuildYtzTrustSection()
    {
        var trust = new StrapSection("Security & Transparency",
            "See and verify everything " + AppBrand.Name + " does on this PC", "") // Shield
        {
            Modes = StrapAppModes.Both,
            SoloOrder = 8
        };
        // Short labels so all six fit in the sub-navigation in full.
        trust.Pages.Add(("Privacy", tabYtzPrivacy));           // v2.8 Privacy & Security + v3.0 Privacy Mode
        trust.Pages.Add(("Transparency", tabYtzTransparency)); // v2.9, generated from the catalogs in v3.0
        trust.Pages.Add(("Audit", tabYtzAudit));
        trust.Pages.Add(("Network", tabYtzNetwork));
        trust.Pages.Add(("Data", tabYtzData));
        trust.Pages.Add(("Changes", tabYtzChanges));
        return trust;
    }

    private void ReapplyYtzV30Chrome()
    {
        if (ytzAuditView == null) return;
        foreach (TabPage page in new[] { tabYtzLaunches, tabYtzAudit, tabYtzNetwork, tabYtzData, tabYtzChanges }) ReapplyStrapChromeTo(page);
        ytzLaunchesView.ApplyTheme();
        ytzAuditView.ApplyTheme();
        ytzNetworkView.ApplyTheme();
        ytzDataView.ApplyTheme();
        ytzChangesView.ApplyTheme();
    }

    // =====================================================================
    // Pages
    // =====================================================================

    private void ShowYtzLaunches()
    {
        if (ytzLaunchesView == null) return;
        IReadOnlyList<LaunchRecord> records = _ytzAuditDemoLaunches ?? LaunchHistoryStore.Load();
        LaunchRecord? live = _ytzAuditDemoLaunches == null ? LaunchMonitor.Active.FirstOrDefault() : null;
        ytzLaunchesView.ShowHistory(records, live, DateTime.UtcNow, YtzScreenName);
    }

    /// <summary>On screen: masked in Privacy Mode or Streamer Privacy.</summary>
    private string YtzScreenName(string name) =>
        LaunchMonitor.IsPlaceholderAccount(name) ? name : PrivacyMode.Active ? PrivacyMode.Mask(name) : YtzName(name);

    /// <summary>In shared files (diagnostics, exports): always masked.</summary>
    private static string YtzSharedName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        if (LaunchMonitor.IsPlaceholderAccount(name)) return name;
        string t = name.Trim();
        return t.Length <= 3 ? t[..1] + "***" : t[..3] + "***";
    }

    private static string YtzLaunchHistoryText(IReadOnlyList<LaunchRecord> records) =>
        LaunchStatistics.From(records, DateTime.UtcNow).ToText() + Environment.NewLine + LaunchHistoryStore.ToText(records, 200, YtzSharedName);

    private void ShowYtzNetwork()
    {
        if (ytzNetworkView == null) return;
        DateTime now = DateTime.UtcNow;
        List<NetworkActivityRecord> week = NetworkActivityLog.Since(now.AddDays(-7));
        List<NetworkActivityRecord> day = week.Where(r => r.TimeUtc >= now.AddHours(-24)).ToList();
        ytzNetworkView.ShowActivity(day, week, now, PrivacyMode.Active);
    }

    private async Task ShowYtzDataAsync()
    {
        if (ytzDataView == null) return;
        try
        {
            DataInventory data = await Task.Run(() => DataInventory.Take(StrapDataFolder, YtzProgramFolder));
            if (!IsDisposed) ytzDataView.ShowInventory(data);
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Data Access could not be read: " + CrashLog.Scrub(ex.Message);
        }
    }

    private async Task<IReadOnlyList<SystemChange>> ReadYtzChangesAsync()
    {
        ClientThemeStatus? theme = null;
        try
        {
            theme = _ytzClientTheme?.GetStatus();
        }
        catch
        {
            // Shown without the theme row.
        }

        StrapSettings settings = _strapSettings;
        return await Task.Run(() => SystemChangeLedger.Build(StrapDataFolder, settings, theme));
    }

    private async Task ShowYtzChangesAsync()
    {
        if (ytzChangesView == null || _ytzChangesBusy) return;
        try
        {
            IReadOnlyList<SystemChange> changes = await ReadYtzChangesAsync();
            int values = await Task.Run(() => WindowsOptimizer.LoadBackup(StrapDataFolder)?.Values.Count ?? 0);
            if (!IsDisposed) ytzChangesView.ShowChanges(changes, values);
        }
        catch (Exception ex)
        {
            lblStatus.Text = "The change ledger could not be read: " + CrashLog.Scrub(ex.Message);
        }
    }

    // =====================================================================
    // Security Audit and the Transparency Report
    // =====================================================================

    private async Task RunYtzSecurityAuditAsync(bool online)
    {
        if (_ytzAuditBusy || ytzAuditView == null) return;
        _ytzAuditBusy = true;
        ytzAuditView.SetBusy(true);
        try
        {
            UpdateCheckResult? release = _ytzLastUpdate;
            if (online && release is not { Success: true } && !PrivacyMode.Active && StartupOptions.LayoutAuditFolder == null)
            {
                try
                {
                    // A manual action: the published SHA-256 of this release (api.github.com, listed in Network).
                    using IDisposable allowed = PrivacyMode.AllowManualUpdateCheck();
                    release = await UpdateManager.CheckAsync(_strapSettings.UpdateRepository);
                    if (release.Success) _ytzLastUpdate = release;
                }
                catch
                {
                    // Offline: the release check shows Info.
                }
            }

            var inputs = new AuditInputs(StrapDataFolder, YtzProgramFolder, _accounts.ToList(), _settings, _strapSettings,
                _ytzAuditDemoLaunches ?? LaunchHistoryStore.Load(),
                NetworkActivityLog.Since(DateTime.UtcNow.AddDays(-30)).Select(r => r.Host).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                YtzSnapshots, release, Environment.ProcessPath ?? Application.ExecutablePath);
            _ytzAudit = await Task.Run(() => SecurityAudit.Run(inputs));
            if (!IsDisposed)
            {
                ytzAuditView.ShowReport(_ytzAudit);
                lblStatus.Text = "Security Audit: " + _ytzAudit.Summary + ". Transparency Score " + _ytzAudit.TransparencyScore + " / 100.";
            }
        }
        catch (Exception ex)
        {
            lblStatus.Text = "The Security Audit could not run: " + CrashLog.Scrub(ex.Message);
        }
        finally
        {
            _ytzAuditBusy = false;
            if (!IsDisposed) ytzAuditView.SetBusy(false);
        }
    }

    private void ApplyYtzAuditFix(AuditFix fix)
    {
        switch (fix)
        {
            case AuditFix.DataAccess:
                tabMain.SelectedTab = tabYtzData;
                break;
            case AuditFix.ChangeLedger:
                tabMain.SelectedTab = tabYtzChanges;
                break;
            case AuditFix.NetworkActivity:
                tabMain.SelectedTab = tabYtzNetwork;
                break;
            case AuditFix.PasswordLock:
                btnStartupPassword.PerformClick(); // the existing password lock window
                break;
            case AuditFix.Updates:
                tabMain.SelectedTab = tabStrapUpdates;
                break;
            case AuditFix.Appearance:
                tabMain.SelectedTab = tabYtzLaunchMethod;
                break;
        }
    }

    private async Task<TransparencyReportData> BuildYtzTransparencyDataAsync()
    {
        IReadOnlyList<SystemChange> changes = await ReadYtzChangesAsync();
        DateTime now = DateTime.UtcNow;
        List<NetworkActivityRecord> week = NetworkActivityLog.Since(now.AddDays(-7));
        DataInventory data = await Task.Run(() => DataInventory.Take(StrapDataFolder, YtzProgramFolder));
        return new TransparencyReportData(now, IsStrapSoloMode ? "Solo Strap" : "Multi-Alt Manager", _strapSettings.PrivacyModeOn,
            LaunchHistoryStore.Load(), _ytzAudit, week.Where(r => r.TimeUtc >= now.AddHours(-24)).ToList(), week, data, changes, _strapSettings, _settings);
    }

    /// <summary>Transparency_Report.md + .html, saved where the user chooses (nothing is uploaded).</summary>
    private async Task ExportYtzTransparencyReportAsync()
    {
        if (_ytzAudit.TakenUtc == DateTime.MinValue) await RunYtzSecurityAuditAsync(online: false);

        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose a folder for Transparency_Report.md and Transparency_Report.html",
            UseDescriptionForTitle = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            DataAccessLog.Note("own-logs");
            TransparencyReportData data = await BuildYtzTransparencyDataAsync();
            string folder = dialog.SelectedPath;
            (string md, string html) = await Task.Run(() => TransparencyReport.Write(folder, data));
            lblStatus.Text = "Transparency Report saved: " + Path.GetFileName(md) + " and " + Path.GetFileName(html) + " (scrubbed; nothing was uploaded).";
            try
            {
                Process.Start(new ProcessStartInfo(html) { UseShellExecute = true });
            }
            catch
            {
                // Saved; just not opened.
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "The Transparency Report could not be saved: " + CrashLog.Scrub(ex.Message), AppBrand.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // =====================================================================
    // System Change Ledger actions
    // =====================================================================

    private async Task PreviewYtzUninstallAsync()
    {
        IReadOnlyList<SystemChange> changes = await ReadYtzChangesAsync();
        using var preview = new TrustListDialog("Preview Uninstall", "Uninstall (About > Updates & Install) will do this. Nothing is changed now.",
            SystemChangeLedger.PreviewUninstall(changes), "Close");
        preview.ShowDialog(this);
    }

    private async Task RestoreYtzChangeAsync(SystemChange change)
    {
        if (_ytzChangesBusy) return;
        if (change.Restore == ChangeRestore.Uninstall)
        {
            tabMain.SelectedTab = tabStrapUpdates;
            return;
        }

        using (var confirm = new TrustListDialog("Restore This Change", change.Area + ": " + change.Changed,
                   new[] { "Why it was changed: " + change.Why, "Restore: " + change.RestoreNote }, "Restore", "Cancel"))
        {
            if (confirm.ShowDialog(this) != DialogResult.OK) return;
        }

        _ytzChangesBusy = true;
        ytzChangesView.SetBusy(true);
        try
        {
            switch (change.Restore)
            {
                case ChangeRestore.WindowsOptimization:
                    await RestoreYtzWindowsAsync(); // the v2.1 restore (UAC asks first)
                    break;
                case ChangeRestore.GraphicsPreference:
                    await RestoreYtzGraphicsAsync(); // the v2.8 restore
                    break;
                case ChangeRestore.ProtocolHandler:
                    if (chkStrapP2Bootstrapper.Checked) chkStrapP2Bootstrapper.Checked = false; // unregisters (Roblox's own launcher is used again)
                    else if (!BootstrapLauncher.UnregisterProtocol(out string note)) lblStatus.Text = note;
                    break;
                case ChangeRestore.IsolatedClient:
                    if (RobloxProcessIdentity.AnyGameClientRunning())
                    {
                        MessageBox.Show(this, "Close every Roblox client first: the client copy is in use.", AppBrand.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        break;
                    }

                    lblStatus.Text = await Task.Run(IsolatedClientManager.RemoveAllClients);
                    break;
            }
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Restore failed: " + CrashLog.Scrub(ex.Message);
        }
        finally
        {
            _ytzChangesBusy = false;
            ytzChangesView.SetBusy(false);
        }

        await ShowYtzChangesAsync();
    }

    // =====================================================================
    // Privacy Mode
    // =====================================================================

    private void ToggleYtzPrivacyMode()
    {
        bool on = !_strapSettings.PrivacyModeOn;
        PrivacyModeRestorePoint? r = _strapSettings.PrivacyModeRestore;
        IReadOnlyList<string> lines = on
            ? PrivacyMode.Effects
            : new[]
            {
                "Discord Rich Presence: " + OnOff(r?.RichPresence),
                "Discord webhook alerts: " + OnOff(r?.WebhookAlerts),
                "Online region lookup (ipinfo.io): " + OnOff(r?.OnlineRegionLookup),
                "Automatic update check: " + OnOff(r?.CheckUpdatesOnStartup),
                "Streamer Privacy (names masked): " + OnOff(r?.StreamerPrivacy),
                "Public DNS resolvers in the DNS Benchmark: available again"
            };
        using var confirm = new TrustListDialog(on ? "Turn On Privacy Mode" : "Turn Off Privacy Mode",
            on ? "Privacy Mode: only Roblox is contacted, and names are hidden on screen." : "Each setting goes back exactly as it was before Privacy Mode:",
            lines, on ? "Turn On" : "Turn Off", "Cancel");
        if (confirm.ShowDialog(this) != DialogResult.OK) return;
        SetYtzPrivacyMode(on);

        static string OnOff(bool? v) => v == true ? "back on" : "stays off";
    }

    private void SetYtzPrivacyMode(bool on)
    {
        if (on == _strapSettings.PrivacyModeOn) return;

        if (on)
        {
            _strapSettings.PrivacyModeRestore = new PrivacyModeRestorePoint
            {
                EnabledUtc = DateTime.UtcNow,
                StreamerPrivacy = _strapSettings.StreamerPrivacy,
                OnlineRegionLookup = _strapSettings.OnlineRegionLookup,
                RichPresence = _strapSettings.Phase2RichPresence,
                WebhookAlerts = _settings.EnableWebhookAlerts,
                CheckUpdatesOnStartup = _strapSettings.CheckUpdatesOnStartup
            };
            _strapSettings.PrivacyModeOn = true;
            PrivacyMode.Active = true;
            SaveStrapSettings();
            ApplyYtzPrivacyModeSettings(richPresence: false, webhooks: false, onlineRegion: false, updateCheck: false);
            if (!_strapSettings.StreamerPrivacy) SetYtzPrivacy(true);
        }
        else
        {
            PrivacyModeRestorePoint r = _strapSettings.PrivacyModeRestore ?? new PrivacyModeRestorePoint();
            _strapSettings.PrivacyModeOn = false;
            _strapSettings.PrivacyModeRestore = null;
            PrivacyMode.Active = false;
            SaveStrapSettings();
            ApplyYtzPrivacyModeSettings(r.RichPresence, r.WebhookAlerts, r.OnlineRegionLookup, r.CheckUpdatesOnStartup);
            if (_strapSettings.StreamerPrivacy != r.StreamerPrivacy) SetYtzPrivacy(r.StreamerPrivacy);
        }

        ytzPrivacyView?.ShowMode(_strapSettings.PrivacyModeOn, _strapSettings.PrivacyModeRestore);
        RefreshStrapVisiblePage();
        lblStatus.Text = on
            ? "Privacy Mode on: only Roblox is contacted; names, places, JobIds and IPs are hidden."
            : "Privacy Mode off: every setting is back as it was.";
    }

    /// <summary>Through the existing check boxes, so each feature starts or stops exactly as from its own page.</summary>
    private void ApplyYtzPrivacyModeSettings(bool richPresence, bool webhooks, bool onlineRegion, bool updateCheck)
    {
        static void Set(CheckBox? box, bool value)
        {
            if (box != null && box.Checked != value) box.Checked = value;
        }

        Set(chkStrapP2RichPresence, richPresence);
        Set(chkWebhookAlerts, webhooks);
        Set(chkStrapOnlineRegion, onlineRegion);
        Set(chkYtzUpdateOnStart, updateCheck);

        // The settings follow even if a box already showed the value.
        bool save = false;
        if (_strapSettings.Phase2RichPresence != richPresence)
        {
            _strapSettings.Phase2RichPresence = richPresence;
            _strapDiscord?.Configure(richPresence, _strapSettings.DiscordClientId);
            save = true;
        }

        if (_strapSettings.OnlineRegionLookup != onlineRegion)
        {
            _strapSettings.OnlineRegionLookup = onlineRegion;
            save = true;
        }

        if (_strapServerTracker != null) _strapServerTracker.OnlineRegionLookup = onlineRegion;
        if (_strapSettings.CheckUpdatesOnStartup != updateCheck)
        {
            _strapSettings.CheckUpdatesOnStartup = updateCheck;
            save = true;
        }

        if (save) SaveStrapSettings();
        if (_settings.EnableWebhookAlerts != webhooks)
        {
            _settings.EnableWebhookAlerts = webhooks;
            SaveSettings();
        }
    }

    // =====================================================================
    // Dialogs, export helpers
    // =====================================================================

    private void ShowYtzLearnMore(params LearnMoreTopic[] topics)
    {
        for (int i = 0; i < topics.Length; i++)
        {
            using var dialog = new LearnMoreDialog(topics[i], i < topics.Length - 1 ? "Next: " + topics[i + 1].Title : null);
            if (dialog.ShowDialog(this) != DialogResult.Retry) return; // Retry = "Next topic"
        }
    }

    /// <summary>First run (and the first start of v3.0): the Transparency Wizard, once.</summary>
    private void ShowYtzTransparencyWizardOnce()
    {
        if (_strapSettings.TransparencyWizardShown || StartupOptions.LayoutAuditFolder != null || IsDisposed || !Visible) return;
        _strapSettings.TransparencyWizardShown = true;
        SaveStrapSettings();
        using var wizard = new TransparencyWizardDialog();
        wizard.ShowDialog(this);
    }

    /// <summary>Saves a scrubbed text export where the user chooses.</summary>
    private void ExportYtzText(string fileName, string text)
    {
        using var dialog = new SaveFileDialog
        {
            FileName = fileName,
            Filter = "Text files (*.txt)|*.txt",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            string body = AppBrand.Name + " " + AppBrand.Version + "  ·  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) +
                          Environment.NewLine + "Scrubbed: no user or machine names, paths, IP addresses, cookies or tokens." + Environment.NewLine + Environment.NewLine + text;
            File.WriteAllText(dialog.FileName, DiagnosticReport.Sanitize(body), new UTF8Encoding(false));
            lblStatus.Text = "Saved " + Path.GetFileName(dialog.FileName) + " (nothing was uploaded).";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not save: " + CrashLog.Scrub(ex.Message), AppBrand.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>The v3.0 entries of the diagnostic package (scrubbed again by DiagnosticPackage).</summary>
    /// <summary>
    /// v3.0 diagnostics: the saved and the in-effect launch method (they must match), the newest
    /// launch's executable, the Launch Method Mismatch check and who owns roblox-player:.
    /// </summary>
    private string YtzLaunchValidationText()
    {
        var sb = new StringBuilder("LAUNCH VALIDATION").AppendLine();
        sb.AppendLine("Saved launch method: " + LaunchMethods.DisplayName(_strapSettings.LaunchMethod) + " (" + LaunchMethods.Parse(_strapSettings.LaunchMethod) + ")");
        sb.AppendLine("Launch method in effect: " + LaunchMethods.DisplayName(RobloxLauncher.Method) + " (" + RobloxLauncher.Method + ")" +
                      (LaunchMethods.Parse(_strapSettings.LaunchMethod) == RobloxLauncher.Method ? string.Empty : "  ⚠ differs from the saved method"));
        sb.AppendLine("RobloxPlayerBeta Launch Mode: " + LaunchMethods.ModeChoiceName(_strapSettings.PlayerBetaLaunchMode) +
                      " (in effect: " + (RobloxLauncher.PlayerBetaTuning ? "Compatibility + Tuning" : "Compatibility Mode") + ")");
        sb.AppendLine("Method chosen: " + (_strapSettings.LaunchMethodChangedUtc == DateTime.MinValue ? "before v3.0 (all launches count)" : _strapSettings.LaunchMethodChangedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
        sb.AppendLine();

        List<LaunchRecord> records = LaunchHistoryStore.Load();
        LaunchRecord? newest = records.OrderByDescending(r => r.StartedUtc).FirstOrDefault();
        sb.AppendLine("Newest launch: " + (newest == null ? "none recorded" : newest.StartedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " · " + newest.Source));
        if (newest != null) sb.AppendLine(ClientKinds.Describe(newest));
        sb.AppendLine();

        LaunchMethodMismatch? mismatch = LaunchMethodMismatch.Find(_strapSettings.LaunchMethod, records, _strapSettings.LaunchMethodChangedUtc);
        sb.AppendLine(mismatch == null ? "Launch Method Mismatch: none" : mismatch.Text);
        sb.AppendLine();

        HandlerOwnership handler = BootstrapLauncher.ReadHandlerOwnership();
        sb.AppendLine("Browser links (roblox-player:): " + handler.Status + " · " + handler.OwnerDisplay);
        sb.AppendLine(handler.Detail);
        return sb.ToString();
    }

    private IReadOnlyList<(string Name, string Text)> YtzV30DiagnosticEntries()
    {
        DataAccessLog.Note("own-logs");
        var entries = new List<(string, string)>();

        void Add(string name, Func<string> text)
        {
            try
            {
                entries.Add((name, text()));
            }
            catch (Exception ex)
            {
                entries.Add((name, "Not available: " + CrashLog.Scrub(ex.Message)));
            }
        }

        Add("Launch-History.txt", () => YtzLaunchHistoryText(LaunchHistoryStore.Load()));
        Add("Launch-Validation.txt", YtzLaunchValidationText); // v3.0: executable, method mismatch, handler ownership
        Add("Network-Activity.txt", () => NetworkActivityLog.ToText(DateTime.UtcNow));
        Add("Data-Access.txt", () => DataInventory.Take(StrapDataFolder, YtzProgramFolder).ToText());
        Add("Change-Ledger.txt", () => SystemChangeLedger.ToText(SystemChangeLedger.Build(StrapDataFolder, _strapSettings, _ytzClientTheme?.GetStatus())));
        Add("Security-Audit.txt", () => _ytzAudit.TakenUtc == DateTime.MinValue ? "The Security Audit has not been run in this session." : _ytzAudit.ToText());
        Add("Documented-Hosts-And-Files.txt", TrustCatalog.ToText);
        Add("Privacy-Mode.txt", () => "Privacy Mode: " + (_strapSettings.PrivacyModeOn ? "On" : "Off") + Environment.NewLine + string.Join(Environment.NewLine, PrivacyMode.Effects));
        return entries;
    }

    // =====================================================================
    // Layout audit
    // =====================================================================

    /// <summary>Layout audit: real (or demo) values on the v3.0 pages before they are checked.</summary>
    private async Task WaitForYtzV30PageAsync(TabPage page)
    {
        _ytzAuditDemoLaunches ??= YtzDemoLaunches();
        if (page == tabYtzLaunches) ShowYtzLaunches();
        else if (page == tabYtzNetwork) ShowYtzNetwork();
        else if (page == tabYtzData) await ShowYtzDataAsync();
        else if (page == tabYtzChanges) await ShowYtzChangesAsync();
        else if (page == tabYtzAudit && _ytzAudit.TakenUtc == DateTime.MinValue) await RunYtzSecurityAuditAsync(online: false);
        else if (page == tabYtzPrivacy) ytzPrivacyView?.ShowMode(_strapSettings.PrivacyModeOn, _strapSettings.PrivacyModeRestore);
        Application.DoEvents();
    }

    /// <summary>Layout audit: long demo values in every column (nothing is saved).</summary>
    private static IReadOnlyList<LaunchRecord> YtzDemoLaunches()
    {
        DateTime now = DateTime.UtcNow;
        var list = new List<LaunchRecord>();
        string[] methods = { LaunchMethods.Enhanced, LaunchMethods.PlayerBeta, LaunchMethods.Standard };
        for (int i = 0; i < 30; i++)
        {
            bool failed = i % 7 == 3;
            var r = new LaunchRecord
            {
                StartedUtc = now.AddHours(-i * 5),
                Account = i % 3 == 0 ? "VeryLongAccountAliasForAudit" : "Main",
                PlaceId = 920587237,
                Place = "Demo Place With A Fairly Long Name",
                Method = methods[i % 3],
                Source = i % 4 == 0 ? "Browser link" : "Account launch",
                Pid = 4000 + i,
                ProcessName = failed ? string.Empty : "RobloxPlayerBeta",
                // v3.0: the executable facts; i == 4 is a RobloxPlayerBeta launch on the isolated client (a mismatch row).
                ExeName = failed ? string.Empty : RobloxLauncher.PlayerExeFileName,
                ExeFolder = failed ? string.Empty : methods[i % 3] == LaunchMethods.Enhanced || i == 4
                    ? @"%LocalAppData%\" + AppBrand.Name + @"\Client\version-demo"
                    : @"%LocalAppData%\Roblox\Versions\version-demo",
                ClientKind = failed ? string.Empty : methods[i % 3] == LaunchMethods.Enhanced || i == 4 ? ClientKinds.Isolated : ClientKinds.Stock,
                Mode = LaunchMethods.ModeName(methods[i % 3], false),
                Attribution = i % 3 == 2 ? "Handed off; found by parent process" : "Started by " + AppBrand.Name,
                LaunchResult = failed ? LaunchResults.Failed : i % 3 == 2 ? LaunchResults.HandedOff : i % 2 == 0 ? LaunchResults.Joined : LaunchResults.Started,
                JoinResult = failed ? string.Empty : i % 2 == 0 ? LaunchResults.Joined : "No server joined within 3 min",
                FailureReason = failed ? "Roblox rejected the login ticket (the cookie may have expired)" : string.Empty,
                Finished = i > 0
            };
            r.StageMs["TicketRequested"] = 180;
            r.StageMs["LaunchStarted"] = 640;
            if (!failed)
            {
                r.StageMs["ProcessDetected"] = 1450;
                r.StageMs["WindowDetected"] = 5200;
                if (i % 2 == 0) r.StageMs["JoinedServer"] = 14800;
            }

            list.Add(r);
        }

        return list;
    }

    /// <summary>Layout audit: the v3.0 dialogs (nothing is changed or saved).</summary>
    private async Task<int> AuditYtzV30WindowsAsync(Func<Form, string, Task<int>> check)
    {
        int problems = 0;
        problems += await check(new LearnMoreDialog(LearnMoreTopics.Roblosecurity, "Next: " + LearnMoreTopics.GraphicsAssignment.Title), "Window - Learn More (ROBLOSECURITY)");
        problems += await check(new LearnMoreDialog(LearnMoreTopics.GraphicsAssignment, null), "Window - Learn More (Graphics Assignment)");
        problems += await check(new LearnMoreDialog(LearnMoreTopics.SecurityAuditTopic, null), "Window - Learn More (Security Audit)");
        problems += await check(new TrustListDialog("Turn On Privacy Mode", "Privacy Mode: only Roblox is contacted, and names are hidden on screen.", PrivacyMode.Effects, "Turn On", "Cancel"), "Window - Privacy Mode");
        problems += await check(new TrustListDialog("Preview Uninstall", "Uninstall (About > Updates & Install) will do this. Nothing is changed now.",
            SystemChangeLedger.PreviewUninstall(await ReadYtzChangesAsync()), "Close"), "Window - Preview Uninstall");
        for (int step = 0; step < TransparencyWizardDialog.Steps.Count; step++)
        {
            var wizard = new TransparencyWizardDialog();
            wizard.ShowStep(step);
            problems += await check(wizard, "Window - Transparency Wizard " + (step + 1));
        }

        // v3.0 launch validation and handler ownership: the Launch Method page with each warning
        // (demo data: nothing is registered, and no launch is recorded).
        if (ytzLaunchView != null)
        {
            YtzLaunchState state = ReadYtzLaunchState(detectProcesses: false);
            var demoRecord = new LaunchRecord
            {
                Method = LaunchMethods.Enhanced, Mode = LaunchMethods.ModeName(LaunchMethods.Enhanced, false), ClientKind = ClientKinds.Isolated,
                ExeName = RobloxLauncher.PlayerExeFileName, ExeFolder = @"%LocalAppData%\" + AppBrand.Name + @"\Client\version-demo"
            };
            var otherCopy = new HandlerOwnership(HandlerOwner.OtherCopy, Path.Combine(Path.GetTempPath(), AppBrand.Name, AppBrand.Name + ".exe"), "2.8");
            foreach ((string name, LaunchMethodMismatch? mismatch) in new[]
                     {
                         ("Window - Launch Method (mismatch + handler)", new LaunchMethodMismatch(demoRecord, ClientKinds.Stock, ClientKinds.Isolated)),
                         ("Window - Launch Method (handler only)", (LaunchMethodMismatch?)null)
                     })
            {
                var host = new Form
                {
                    Text = "Launch Method", ClientSize = ytzLaunchView.Size, FormBorderStyle = FormBorderStyle.FixedDialog,
                    StartPosition = FormStartPosition.CenterParent, BackColor = StrapPalette.Base, ShowInTaskbar = false
                };
                var view = new LaunchMethodControl { Bounds = new Rectangle(Point.Empty, ytzLaunchView.Size) };
                host.Controls.Add(view);
                view.ShowMethod(LaunchMethods.PlayerBeta, state.Report.Summary, state.Recommendation, string.Empty, LaunchMethods.ModeCompatibility);
                view.ShowLaunchChecks(mismatch, otherCopy);
                problems += await check(host, name);
            }
        }

        return problems;
    }
}
