// === Form1.Automation.cs | PART 1 OF 5: START ===
using System.Globalization;

namespace RobloxAccountManager;

/// <summary>
/// v2.2 automation wiring for Form1: Rolling Auto-Restart, the scheduled macro, Smart Rejoin
/// backoff, automatic client updates on a version mismatch and the "Last Note / Reason"
/// dashboard column. v2.3 adds the safety wiring: the kill switch armed on startup, a 6-second
/// launch delay floor, a jittered Anti-AFK interval, cookie quarantine and the global
/// 429/captcha cooldown. v2.4 adds startup maintenance (daily encrypted backup, log pruning),
/// the Follow-Main launcher, the live telemetry header, double-click to bring a client to the
/// front, Launch Group / Close Group, the Discord heartbeat setting and per-account custom
/// macros. v2.5 (10-Account Stealth Essentials) turns the Anti-AFK timer into a 15-second
/// scheduler tick (ProcessHelper.RunAntiAfkPulseAsync pulses each account on its own 4 to 14
/// minute NextAntiAfkUtc; v2.6: 4 to MaxAntiAfkMinutes), makes sure every automated launch
/// carries the account's persistent BrowserTrackerId, and spaces Launch Group launches a random
/// 15 to 30 seconds apart.
/// v2.6 adds the Daily Schedule (EnableSessionSchedule, ScheduleStartHour, ScheduleStopHour) and
/// Random Alt Coffee Breaks (EnableRandomCoffeeBreaks) settings in Automation & Maintenance;
/// FarmAutomationManager reads them from _settings on every pass.
/// v2.6 UI wiring: the Settings tab's "Max Anti-AFK" box sets ProcessHelper.MaxAntiAfkMinutes
/// (5 to 15, the upper bound of each account's randomized schedule) at startup and on every
/// change while the timer keeps its 15-second scheduler tick; lblStealthSummary follows the
/// theme; the "Last Note / Reason" column shows Cookie Quarantined (Re-login), Coffee Break,
/// Scheduled Sleep and Rotating... next to the last disconnect reason.
/// v2.7 (Step 6A): every toggle survives a restart. InitializeAutomation loads EnableEcoMode
/// (Auto Eco-Purge), EnableAutoRejoin, EnableAntiAfk, EnableKillSwitch, AutoThrottleHighRam,
/// SendAltsToSecondaryMonitor and SpreadAcrossServers from _settings into their checkboxes
/// (EnableAutoShrink has no checkbox and keeps its stored value) and saves each one as soon as
/// it changes; the kill switch is no longer forced on at every startup.
/// ProcessHelper.SendAltsToSecondaryMonitor follows its checkbox, and toggling it re-places the
/// running windows (ApplyWindowManagement). The Automation & Stats tab is themed and wired:
/// RefreshLifetimeStatsGrid fills dgvLifetimeStats and lblStatsSummary from
/// FarmAutomationManager.GetLifetimeStatsSnapshot (on switching to the tab and every 5 seconds
/// while it is showing), and Reset Lifetime Stats asks first. The telemetry header shows
/// "RAM: THROTTLED (>92%)" while FarmAutomationManager.IsRamThrottled is true, Launch Group
/// stops while it is, Public-mode Launch Group batches use different public servers
/// (ServerBrowser.GetDistinctHealthyServersAsync) while Spread Across Servers is on, and the
/// lifetime stats are saved when the form closes.
/// v2.8 (Step 3): Human Verification Auto-Popup wiring. ProcessHelper.HumanChallengeDetected is
/// handled by OnHumanChallengeDetected, which shows a warning in the status bar and, with Discord
/// Alerts on and a webhook URL set, sends a non-blocking "Human Verification Required" alert.
/// Every dashboard refresh copies ProcessHelper.IsAwaitingHumanVerification onto
/// AccountLiveStatus.NeedsHumanVerification; such a row shows "Human Check (Action Needed)" in the
/// "Last Note / Reason" column and is highlighted in amber/coral until the challenge clears.
/// Everything here runs on the UI thread.
/// </summary>
public partial class Form1
{
    // A client that stays up this long counts as a successful (re)join and clears the backoff.
    private const int StableSessionSeconds = 120;

    private const string MacroBusyText = "Skipped: Input busy (Anti-AFK or client launching)";

    private FarmAutomationManager? _farmManager;
    private bool _automationInitialized = false;
    private bool _clientUpdateRunning = false;
    private bool _mismatchWarningShown = false;

    // v2.3: no launch delay below this, even if settings.json holds a smaller value.
    private const int SafeMinLaunchDelaySeconds = 6;

    // v2.3: true while the last monitor tick saw the global cooldown, so its end is announced once.
    private bool _globalCooldownWasActive = false;

    // v2.4: The delegate handed to MacroBroadcaster.ResolveAliasForPid, kept so Dispose only removes its own.
    private Func<int, string?>? _aliasForPidHook;

    // v2.4: The local day the last maintenance pass (daily backup, log pruning) ran for.
    private DateTime _lastMaintenanceDate = DateTime.MinValue;
    private bool _maintenanceRunning = false;

    // v2.4: true while Launch Group or Close Group is running.
    private bool _groupActionRunning = false;

    // v2.5: Launch Group spacing: a random 15 to 30 seconds (Random.Shared.Next(15000, 30001) ms).
    private const int GroupLaunchMinJitterMs = 15000;
    private const int GroupLaunchMaxJitterMs = 30000;

    // v2.5: The Anti-AFK timer only checks the per-account schedules every 15 seconds; each
    // tracked client is pulsed on its own NextAntiAfkUtc (v2.6: 4 minutes to
    // ProcessHelper.MaxAntiAfkMinutes apart).
    private const int AntiAfkSchedulerTickMs = 15000;

    // v2.6: Allowed range of the Settings tab's Max Anti-AFK box (ProcessHelper.MaxAntiAfkMinutes).
    private const int MinMaxAntiAfkMinutes = 5;
    private const int MaxMaxAntiAfkMinutes = 15;

    // v2.6: Dashboard "Last Note / Reason" labels.
    private const string DashboardQuarantinedText = "Cookie Quarantined (Re-login)";
    private const string DashboardRotatingText = "Rotating...";

    // v2.7: the Automation & Stats grid is refreshed at most this often while its tab is showing.
    private static readonly TimeSpan LifetimeStatsRefreshInterval = TimeSpan.FromSeconds(5);
    private DateTime _lastLifetimeStatsRefreshUtc = DateTime.MinValue;

    // v2.7: Telemetry header text while system RAM is above 92% (Auto-Throttle High RAM).
    private const string RamThrottledTelemetryText = "RAM: THROTTLED (>92%)";

    // v2.7: true while ArmKillSwitchOnStartup applies the saved kill switch choice, so a hotkey
    // that cannot be registered right now does not overwrite the saved setting.
    private bool _armingKillSwitch = false;

    // v2.8: Dashboard "Last Note / Reason" text for an account waiting on a human verification
    // challenge, and the amber/coral row highlight used until it clears.
    private const string DashboardHumanCheckText = "Human Check (Action Needed)";
    private static readonly Color HumanCheckRowBackColor = Color.FromArgb(255, 183, 107);
    private static readonly Color HumanCheckRowSelectionBackColor = Color.FromArgb(240, 128, 96);
    private static readonly Color HumanCheckRowForeColor = Color.FromArgb(32, 24, 16);

    // v2.8: Aliases whose client is waiting on a human verification challenge, as of the last
    // dashboard refresh. Read by dgvDashboard_HumanCheckFormatting while the grid paints.
    private readonly HashSet<string> _humanCheckAliases = new(StringComparer.OrdinalIgnoreCase);

    // =====================================================================
    // Start / stop
    // =====================================================================

    /// <summary>
    /// Call once on the UI thread, after the accounts and settings are loaded (end of Form1_Load).
    /// Loads the v2.2 settings into their controls, wires the events and starts the farm loops.
    /// </summary>
    private void InitializeAutomation()
    {
        if (_automationInitialized || IsDisposed)
        {
            return;
        }

        _automationInitialized = true;

        LoadAutomationSettingsIntoUi();
        ApplySafeLaunchDelayFloor();

        nudRollingRestartHours.ValueChanged += AutomationSetting_Changed;
        chkExcludeMainRestart.CheckedChanged += AutomationSetting_Changed;
        nudMacroIntervalSeconds.ValueChanged += AutomationSetting_Changed;
        chkEnableScheduledMacro.CheckedChanged += AutomationSetting_Changed;
        chkAutoUpdateClient.CheckedChanged += AutomationSetting_Changed;

        // v2.4 settings.
        nudDiscordHeartbeatHours.ValueChanged += AutomationSetting_Changed;
        chkEnableFollowMain.CheckedChanged += AutomationSetting_Changed;
        chkAutoPruneLogs.CheckedChanged += AutomationSetting_Changed;
        chkAutoDailyBackup.CheckedChanged += AutomationSetting_Changed;

        // v2.6 settings: session schedule and coffee breaks, saved immediately on change.
        chkEnableSessionSchedule.CheckedChanged += AutomationSetting_Changed;
        nudScheduleStartHour.ValueChanged += AutomationSetting_Changed;
        nudScheduleStopHour.ValueChanged += AutomationSetting_Changed;
        chkEnableCoffeeBreaks.CheckedChanged += AutomationSetting_Changed;

        // v2.7: every toggle is saved as soon as it changes (loaded by LoadAutomationSettingsIntoUi).
        chkAutoTrim.CheckedChanged += persistentToggle_CheckedChanged;
        chkAutoRejoin.CheckedChanged += persistentToggle_CheckedChanged;
        chkAntiAfk.CheckedChanged += persistentToggle_CheckedChanged;
        chkAutoThrottleHighRam.CheckedChanged += persistentToggle_CheckedChanged;
        chkSendAltsToSecondaryMonitor.CheckedChanged += persistentToggle_CheckedChanged;
        chkSpreadAcrossServers.CheckedChanged += persistentToggle_CheckedChanged;

        // v2.7: Automation & Stats tab.
        btnResetLifetimeStats.Click += btnResetLifetimeStats_Click;
        tabMain.SelectedIndexChanged += automationStats_TabChanged;

        // v2.4: double-click a dashboard row to bring that client to the front.
        dgvDashboard.CellDoubleClick += dgvDashboard_CellDoubleClick;

        // v2.4: group batch buttons (the Group Filter list itself is filled by RefreshGroupFilter).
        btnLaunchGroup.Click += btnLaunchGroup_Click;
        btnCloseGroup.Click += btnCloseGroup_Click;

        // The scheduled macro uses the same Enter and key delay options as the manual macro.
        chkPressEnter.CheckedChanged += ScheduledMacroOptions_Changed;
        nudMacroDelay.ValueChanged += ScheduledMacroOptions_Changed;

        // v2.5: the Anti-AFK timer becomes a 15-second scheduler tick. Form1's antiAfkTimer_Tick
        // (one pulse of every window per interval) is swapped for antiAfkScheduler_Tick, which calls
        // ProcessHelper.RunAntiAfkPulseAsync so each account follows its own NextAntiAfkUtc. The
        // setting handlers run after Form1's own, so the 15-second tick replaces the interval
        // Form1 sets whenever Anti-AFK is turned on or its minutes change.
        antiAfkTimer.Tick -= antiAfkTimer_Tick;
        antiAfkTimer.Tick += antiAfkScheduler_Tick;
        chkAntiAfk.CheckedChanged += antiAfkScheduler_SettingChanged;
        nudAntiAfkMinutes.ValueChanged += antiAfkScheduler_SettingChanged;
        antiAfkTimer.Interval = AntiAfkSchedulerTickMs;

        // v2.6: the Max Anti-AFK box sets the upper bound of every account's random schedule.
        SyncMaxAntiAfkMinutes();
        ApplyAntiAfkSchedulerInterval(false);

        // v2.3: _settings.EnableKillSwitch follows the checkbox. v2.7: and is saved on every change,
        // and the saved choice (on or off) is restored at startup.
        chkKillSwitch.CheckedChanged += killSwitchSetting_CheckedChanged;
        ArmKillSwitchOnStartup();

        // v2.6: lblStealthSummary follows Light and Dark Mode after Form1 re-themes the form.
        chkDarkMode.CheckedChanged += automationTheme_DarkModeChanged;

        ApplyAutomationTheme();

        // v2.4: per-account custom macros need to know which window belongs to which account.
        _aliasForPidHook = _processes.GetAliasForPid;
        MacroBroadcaster.ResolveAliasForPid = _aliasForPidHook;

        _farmManager = new FarmAutomationManager(
            _processes,
            () => _settings,
            () => _accounts,
            LaunchForRollingRestartAsync,
            ShowAutomationStatus,
            LaunchForFollowMainAsync);

        SyncScheduledMacroOptions();

        _processes.ClientDisconnected += processes_ClientDisconnected;

        // v2.8: Human Verification Auto-Popup (status bar, Discord alert, amber dashboard row).
        _processes.HumanChallengeDetected += OnHumanChallengeDetected;
        dgvDashboard.CellFormatting += dgvDashboard_HumanCheckFormatting;

        // Runs after the designer's monitorTimer_Tick handler, so the process state is fresh.
        monitorTimer.Tick += automationMonitor_Tick;

        // Started here, on the UI thread, so both loops keep running on it.
        _farmManager.Start();

        // v2.4: daily encrypted backup and Roblox log pruning, off the UI thread.
        _ = RunMaintenanceIfDueAsync();

        // v2.7: show the lifetime stats right away if the app opens on that tab.
        if (tabMain.SelectedTab == tabAutomationStats)
        {
            RefreshLifetimeStatsGrid();
        }
    }

    /// <summary>
    /// Call first in Form1_FormClosed. Stops the farm loops and unhooks every event.
    /// v2.7: saves the lifetime stats (SaveLifetimeStatsNow) before the manager is disposed.
    /// Safe to call more than once.
    /// </summary>
    private void DisposeAutomation()
    {
        if (!_automationInitialized)
        {
            return;
        }

        _automationInitialized = false;

        // v2.7: the lifetime stats are saved first, while the manager is still fully alive.
        try
        {
            _farmManager?.SaveLifetimeStatsNow();
        }
        catch
        {
            // Shutting down: Dispose below tries once more.
        }

        monitorTimer.Tick -= automationMonitor_Tick;
        _processes.ClientDisconnected -= processes_ClientDisconnected;

        // v2.8
        _processes.HumanChallengeDetected -= OnHumanChallengeDetected;
        dgvDashboard.CellFormatting -= dgvDashboard_HumanCheckFormatting;
        _humanCheckAliases.Clear();

        dgvDashboard.CellDoubleClick -= dgvDashboard_CellDoubleClick;
        btnLaunchGroup.Click -= btnLaunchGroup_Click;
        btnCloseGroup.Click -= btnCloseGroup_Click;

        nudDiscordHeartbeatHours.ValueChanged -= AutomationSetting_Changed;
        chkEnableFollowMain.CheckedChanged -= AutomationSetting_Changed;
        chkAutoPruneLogs.CheckedChanged -= AutomationSetting_Changed;
        chkAutoDailyBackup.CheckedChanged -= AutomationSetting_Changed;

        // v2.6
        chkEnableSessionSchedule.CheckedChanged -= AutomationSetting_Changed;
        nudScheduleStartHour.ValueChanged -= AutomationSetting_Changed;
        nudScheduleStopHour.ValueChanged -= AutomationSetting_Changed;
        chkEnableCoffeeBreaks.CheckedChanged -= AutomationSetting_Changed;

        // v2.7
        chkAutoTrim.CheckedChanged -= persistentToggle_CheckedChanged;
        chkAutoRejoin.CheckedChanged -= persistentToggle_CheckedChanged;
        chkAntiAfk.CheckedChanged -= persistentToggle_CheckedChanged;
        chkAutoThrottleHighRam.CheckedChanged -= persistentToggle_CheckedChanged;
        chkSendAltsToSecondaryMonitor.CheckedChanged -= persistentToggle_CheckedChanged;
        chkSpreadAcrossServers.CheckedChanged -= persistentToggle_CheckedChanged;
        btnResetLifetimeStats.Click -= btnResetLifetimeStats_Click;
        tabMain.SelectedIndexChanged -= automationStats_TabChanged;

        // v2.5: the form is closing, so Form1's old per-interval handler is not hooked back.
        antiAfkTimer.Tick -= antiAfkScheduler_Tick;
        chkAntiAfk.CheckedChanged -= antiAfkScheduler_SettingChanged;
        nudAntiAfkMinutes.ValueChanged -= antiAfkScheduler_SettingChanged;
        chkKillSwitch.CheckedChanged -= killSwitchSetting_CheckedChanged;
        chkDarkMode.CheckedChanged -= automationTheme_DarkModeChanged;

        nudRollingRestartHours.ValueChanged -= AutomationSetting_Changed;
        chkExcludeMainRestart.CheckedChanged -= AutomationSetting_Changed;
        nudMacroIntervalSeconds.ValueChanged -= AutomationSetting_Changed;
        chkEnableScheduledMacro.CheckedChanged -= AutomationSetting_Changed;
        chkAutoUpdateClient.CheckedChanged -= AutomationSetting_Changed;

        chkPressEnter.CheckedChanged -= ScheduledMacroOptions_Changed;
        nudMacroDelay.ValueChanged -= ScheduledMacroOptions_Changed;

        FarmAutomationManager? manager = _farmManager;
        _farmManager = null;

        try
        {
            manager?.Dispose();
        }
        catch
        {
            // Shutting down: nothing useful to report.
        }

        if (_aliasForPidHook != null && ReferenceEquals(MacroBroadcaster.ResolveAliasForPid, _aliasForPidHook))
        {
            MacroBroadcaster.ResolveAliasForPid = null;
        }

        _aliasForPidHook = null;
    }

    // =====================================================================
    // Settings
    // =====================================================================

    private void LoadAutomationSettingsIntoUi()
    {
        // _loadingSettings stops the change handlers from saving while the values are set.
        _loadingSettings = true;
        try
        {
            nudRollingRestartHours.Value = Math.Clamp(
                _settings.RollingRestartHours,
                (int)nudRollingRestartHours.Minimum,
                (int)nudRollingRestartHours.Maximum);

            chkExcludeMainRestart.Checked = _settings.ExcludeMainFromRestart;

            nudMacroIntervalSeconds.Value = Math.Clamp(
                _settings.MacroIntervalSeconds,
                (int)nudMacroIntervalSeconds.Minimum,
                (int)nudMacroIntervalSeconds.Maximum);

            chkEnableScheduledMacro.Checked = _settings.EnableScheduledMacro;
            chkAutoUpdateClient.Checked = _settings.AutoUpdateClient;

            // v2.4
            nudDiscordHeartbeatHours.Value = Math.Clamp(
                _settings.DiscordHeartbeatHours,
                (int)nudDiscordHeartbeatHours.Minimum,
                (int)nudDiscordHeartbeatHours.Maximum);

            chkEnableFollowMain.Checked = _settings.EnableFollowMainSync;
            chkAutoPruneLogs.Checked = _settings.AutoPruneRobloxLogs;
            chkAutoDailyBackup.Checked = _settings.AutoDailyBackup;

            // v2.6
            chkEnableSessionSchedule.Checked = _settings.EnableSessionSchedule;

            nudScheduleStartHour.Value = Math.Clamp(
                _settings.ScheduleStartHour,
                (int)nudScheduleStartHour.Minimum,
                (int)nudScheduleStartHour.Maximum);

            nudScheduleStopHour.Value = Math.Clamp(
                _settings.ScheduleStopHour,
                (int)nudScheduleStopHour.Minimum,
                (int)nudScheduleStopHour.Maximum);

            chkEnableCoffeeBreaks.Checked = _settings.EnableRandomCoffeeBreaks;

            // v2.7: every toggle comes back the way it was left. Form1's own handlers still run
            // (they check no loading flag), so Auto Eco-Purge, Auto-Rejoin and Anti-AFK start
            // their timers exactly as if they had been ticked by hand; nothing is saved here.
            // The kill switch is restored by ArmKillSwitchOnStartup, which needs the hotkey.
            chkAutoTrim.Checked = _settings.EnableEcoMode;
            chkAutoRejoin.Checked = _settings.EnableAutoRejoin;
            chkAntiAfk.Checked = _settings.EnableAntiAfk;
            chkAutoThrottleHighRam.Checked = _settings.AutoThrottleHighRam;
            chkSendAltsToSecondaryMonitor.Checked = _settings.SendAltsToSecondaryMonitor;
            chkSpreadAcrossServers.Checked = _settings.SpreadAcrossServers;
        }
        finally
        {
            _loadingSettings = false;
        }

        // v2.7: shrunk and tiled alt windows use Screen 2 when this is on.
        ProcessHelper.SendAltsToSecondaryMonitor = _settings.SendAltsToSecondaryMonitor;

        // Keep the stored values in the same range the controls allow.
        _settings.RollingRestartHours = (int)nudRollingRestartHours.Value;
        _settings.MacroIntervalSeconds = (int)nudMacroIntervalSeconds.Value;
        _settings.DiscordHeartbeatHours = (int)nudDiscordHeartbeatHours.Value;
        _settings.ScheduleStartHour = (int)nudScheduleStartHour.Value;
        _settings.ScheduleStopHour = (int)nudScheduleStopHour.Value;

        // v2.6: the hour boxes are only usable while the Daily Schedule is on.
        UpdateSessionScheduleControls();
    }

    /// <summary>
    /// v2.6: Enables the start and stop hour boxes only while Daily Schedule is checked.
    /// </summary>
    private void UpdateSessionScheduleControls()
    {
        bool enabled = chkEnableSessionSchedule.Checked;

        nudScheduleStartHour.Enabled = enabled;
        nudScheduleStopHour.Enabled = enabled;
    }

    /// <summary>
    /// v2.6: Status bar text for the Daily Schedule setting.
    /// </summary>
    private string DescribeSessionSchedule()
    {
        if (!_settings.EnableSessionSchedule)
        {
            return "Daily Schedule disabled: accounts run around the clock (accounts put to sleep are brought back).";
        }

        if (_settings.ScheduleStartHour == _settings.ScheduleStopHour)
        {
            return "Daily Schedule on, but the start and stop hours are the same, so accounts stay active all day.";
        }

        string start = _settings.ScheduleStartHour.ToString("00", CultureInfo.InvariantCulture) + ":00";
        string stop = _settings.ScheduleStopHour.ToString("00", CultureInfo.InvariantCulture) + ":00";

        string main = _settings.ExcludeMainFromRestart ? " The Main account stays open." : string.Empty;

        return $"Daily Schedule on: each account starts 0 to 35 min after {start} and winds down 0 to 35 min " +
               $"after {stop} (local time), one at a time.{main}";
    }

    // === Form1.Automation.cs | PART 1 OF 5: END ===
    // === Form1.Automation.cs | PART 2 OF 5: START ===
    /// <summary>
    /// Copies the five v2.2 controls, the four v2.4 controls and the four v2.6 controls into
    /// _settings and saves settings.json. SaveSettings writes the whole _settings object, so
    /// these values are kept by every later save as well. The farm loops read _settings on every
    /// pass, so changes apply immediately.
    /// </summary>
    private void AutomationSetting_Changed(object? sender, EventArgs e)
    {
        if (_loadingSettings || IsDisposed)
        {
            return;
        }

        _settings.RollingRestartHours = (int)nudRollingRestartHours.Value;
        _settings.ExcludeMainFromRestart = chkExcludeMainRestart.Checked;
        _settings.MacroIntervalSeconds = (int)nudMacroIntervalSeconds.Value;
        _settings.EnableScheduledMacro = chkEnableScheduledMacro.Checked;
        _settings.AutoUpdateClient = chkAutoUpdateClient.Checked;
        _settings.DiscordHeartbeatHours = (int)nudDiscordHeartbeatHours.Value;
        _settings.EnableFollowMainSync = chkEnableFollowMain.Checked;
        _settings.AutoPruneRobloxLogs = chkAutoPruneLogs.Checked;
        _settings.AutoDailyBackup = chkAutoDailyBackup.Checked;

        // v2.6
        _settings.EnableSessionSchedule = chkEnableSessionSchedule.Checked;
        _settings.ScheduleStartHour = (int)nudScheduleStartHour.Value;
        _settings.ScheduleStopHour = (int)nudScheduleStopHour.Value;
        _settings.EnableRandomCoffeeBreaks = chkEnableCoffeeBreaks.Checked;

        if (ReferenceEquals(sender, chkEnableSessionSchedule))
        {
            // Enable or disable the hour boxes right away, even if the save below fails.
            UpdateSessionScheduleControls();
        }

        if (!SaveSettings())
        {
            return;
        }

        if (ReferenceEquals(sender, nudRollingRestartHours))
        {
            lblStatus.Text = _settings.RollingRestartHours > 0
                ? $"Rolling Restart: each client is restarted after {_settings.RollingRestartHours} hour(s), one at a time."
                : "Rolling Restart disabled.";
        }
        else if (ReferenceEquals(sender, chkEnableScheduledMacro) || ReferenceEquals(sender, nudMacroIntervalSeconds))
        {
            lblStatus.Text = DescribeScheduledMacro();
        }
        else if (ReferenceEquals(sender, chkAutoUpdateClient))
        {
            _mismatchWarningShown = false;
            lblStatus.Text = _settings.AutoUpdateClient
                ? "Auto-Update Client enabled: Roblox is updated before the next launch after a version mismatch."
                : "Auto-Update Client disabled.";
        }
        else if (ReferenceEquals(sender, nudDiscordHeartbeatHours))
        {
            lblStatus.Text = DescribeHeartbeat();
        }
        else if (ReferenceEquals(sender, chkEnableFollowMain))
        {
            lblStatus.Text = _settings.EnableFollowMainSync
                ? "Follow Main on: when your Main account joins a new game or server, running alts follow it one at a time."
                : "Follow Main disabled.";
        }
        else if (ReferenceEquals(sender, chkAutoPruneLogs) || ReferenceEquals(sender, chkAutoDailyBackup))
        {
            bool turnedOn = (ReferenceEquals(sender, chkAutoPruneLogs) && _settings.AutoPruneRobloxLogs) ||
                            (ReferenceEquals(sender, chkAutoDailyBackup) && _settings.AutoDailyBackup);

            if (turnedOn)
            {
                lblStatus.Text = ReferenceEquals(sender, chkAutoPruneLogs)
                    ? "Auto-Prune Roblox Logs enabled: logs older than 48 hours are deleted daily."
                    : "Daily Encrypted Backup enabled: one snapshot per day, the newest 5 are kept.";

                // Run the maintenance that was just turned on right away.
                _lastMaintenanceDate = DateTime.MinValue;
                _ = RunMaintenanceIfDueAsync();
            }
            else
            {
                lblStatus.Text = ReferenceEquals(sender, chkAutoPruneLogs)
                    ? "Auto-Prune Roblox Logs disabled."
                    : "Daily Encrypted Backup disabled.";
            }
        }
        else if (ReferenceEquals(sender, chkEnableSessionSchedule) ||
                 ReferenceEquals(sender, nudScheduleStartHour) ||
                 ReferenceEquals(sender, nudScheduleStopHour))
        {
            lblStatus.Text = DescribeSessionSchedule();
        }
        else if (ReferenceEquals(sender, chkEnableCoffeeBreaks))
        {
            lblStatus.Text = _settings.EnableRandomCoffeeBreaks
                ? "Random Alt Coffee Breaks on: after 3.5 to 6 hours online, one alt at a time goes offline for 15 to 30 minutes."
                : "Random Alt Coffee Breaks disabled (a break already running still ends on time).";
        }
    }

    private string DescribeHeartbeat()
    {
        if (_settings.DiscordHeartbeatHours <= 0)
        {
            return "Discord Heartbeat disabled.";
        }

        if (!_settings.EnableWebhookAlerts || !WebhookNotifier.IsValidWebhookUrl(_settings.DiscordWebhookUrl))
        {
            return $"Discord Heartbeat set to every {_settings.DiscordHeartbeatHours} hour(s). " +
                   "Turn on Discord Alerts with a valid webhook URL for it to be sent.";
        }

        return $"Discord Heartbeat: a farm status report is sent every {_settings.DiscordHeartbeatHours} hour(s).";
    }

    private string DescribeScheduledMacro()
    {
        if (!_settings.EnableScheduledMacro)
        {
            return "Auto-Repeat Macro disabled.";
        }

        if (_settings.MacroIntervalSeconds <= 0)
        {
            return "Auto-Repeat Macro is on, but Repeat Every is 0. Set an interval to start it.";
        }

        if (string.IsNullOrWhiteSpace(txtMacro.Text))
        {
            return BuildPerAccountMacroOverrides().Count > 0
                ? $"Auto-Repeat Macro: sending each account's custom macro every {Math.Max(5, _settings.MacroIntervalSeconds)} seconds (accounts without one get nothing)."
                : "Auto-Repeat Macro is on, but the macro text is empty.";
        }

        int interval = Math.Max(5, _settings.MacroIntervalSeconds);
        return $"Auto-Repeat Macro: sending the saved macro every {interval} seconds (Main account skipped).";
    }

    private void ScheduledMacroOptions_Changed(object? sender, EventArgs e)
    {
        SyncScheduledMacroOptions();
    }

    private void SyncScheduledMacroOptions()
    {
        if (_farmManager == null)
        {
            return;
        }

        _farmManager.ScheduledMacroPressEnter = chkPressEnter.Checked;
        _farmManager.ScheduledMacroKeyDelayMs = (int)nudMacroDelay.Value;

        // A timer never types into the window you are playing in.
        _farmManager.ScheduledMacroExcludeMain = true;
    }

    /// <summary>
    /// Styles the groups that hold the new controls. ApplyTheme(this, ...) in Form1 already
    /// covers them on every theme switch; this makes sure they match from the first frame.
    /// </summary>
    private void ApplyAutomationTheme()
    {
        bool dark = _settings.DarkMode;

        ThemeManager.ApplyTheme(grpSession, dark);
        ThemeManager.ApplyTheme(grpMacro, dark);
        ThemeManager.ApplyTheme(grpClientUpdate, dark);

        // v2.4
        ThemeManager.ApplyTheme(grpMaintenance, dark);
        ThemeManager.ApplyTheme(grpLaunch, dark);
        ThemeManager.ApplyTheme(grpDashboard, dark);
        ThemeManager.ApplyTheme(grpEditor, dark);

        // v2.6: the schedule and coffee break controls inside Automation & Maintenance.
        ThemeManager.ApplyTheme(chkEnableSessionSchedule, dark);
        ThemeManager.ApplyTheme(nudScheduleStartHour, dark);
        ThemeManager.ApplyTheme(nudScheduleStopHour, dark);
        ThemeManager.ApplyTheme(chkEnableCoffeeBreaks, dark);

        // v2.6: the read-only stealth summary at the bottom of the Settings tab.
        ApplyStealthSummaryTheme(dark);

        // v2.7: the Automation & Stats tab.
        ApplyAutomationStatsTheme(dark);
    }

    /// <summary>
    /// v2.6: Styles lblStealthSummary with ThemeManager for Light or Dark Mode (ThemeManager's
    /// dark colors, or the default system colors in Light Mode), so the read-only line matches
    /// the rest of the Settings tab either way.
    /// </summary>
    private void ApplyStealthSummaryTheme(bool dark)
    {
        if (IsDisposed || lblStealthSummary == null)
        {
            return;
        }

        ThemeManager.ApplyTheme(lblStealthSummary, dark);
    }

    /// <summary>
    /// v2.6: Runs after Form1's chkDarkMode_CheckedChanged (which re-themes the whole form), so
    /// lblStealthSummary always ends up in the new theme. v2.7: the Automation & Stats tab too
    /// (Form1's ApplyTheme does not give dgvLifetimeStats the dashboard grid colors).
    /// </summary>
    private void automationTheme_DarkModeChanged(object? sender, EventArgs e)
    {
        ApplyStealthSummaryTheme(chkDarkMode.Checked);
        ApplyAutomationStatsTheme(chkDarkMode.Checked);
    }

    // =====================================================================
    // v2.7: Toggles that persist across restarts
    // =====================================================================

    /// <summary>
    /// v2.7: Saves the six persistent checkboxes (Auto Eco-Purge, Auto-Rejoin, Anti-AFK,
    /// Auto-Throttle High RAM, Send Alts to Secondary Monitor, Spread Across Servers) into
    /// _settings and settings.json as soon as one changes, so they come back the same way after a
    /// restart. Form1's own handlers for Auto Eco-Purge, Auto-Rejoin and Anti-AFK run first and
    /// do the actual work and status text. The kill switch is saved by
    /// killSwitchSetting_CheckedChanged, and EnableAutoShrink (no checkbox) keeps its stored value.
    /// </summary>
    private void persistentToggle_CheckedChanged(object? sender, EventArgs e)
    {
        if (_loadingSettings || _killing || IsDisposed)
        {
            return;
        }

        _settings.EnableEcoMode = chkAutoTrim.Checked;
        _settings.EnableAutoRejoin = chkAutoRejoin.Checked;
        _settings.EnableAntiAfk = chkAntiAfk.Checked;
        _settings.AutoThrottleHighRam = chkAutoThrottleHighRam.Checked;
        _settings.SendAltsToSecondaryMonitor = chkSendAltsToSecondaryMonitor.Checked;
        _settings.SpreadAcrossServers = chkSpreadAcrossServers.Checked;

        if (ReferenceEquals(sender, chkSendAltsToSecondaryMonitor))
        {
            // Applied before the save, so the windows move even if settings.json is locked.
            ProcessHelper.SendAltsToSecondaryMonitor = _settings.SendAltsToSecondaryMonitor;
        }

        bool saved = SaveSettings();

        if (ReferenceEquals(sender, chkSendAltsToSecondaryMonitor))
        {
            int moved = ApplyWindowManagement();

            if (saved && moved >= 0)
            {
                lblStatus.Text = DescribeSecondaryMonitorSetting(moved);
            }
        }
        else if (!saved)
        {
            // SaveSettings already wrote why into the status bar.
            return;
        }
        else if (ReferenceEquals(sender, chkAutoThrottleHighRam))
        {
            lblStatus.Text = _settings.AutoThrottleHighRam
                ? "Auto-Throttle High RAM on: Auto-Rejoin, rolling restarts, Follow-Main and Launch Group wait while system RAM is above 92%."
                : "Auto-Throttle High RAM disabled (takes effect within 5 seconds).";
        }
        else if (ReferenceEquals(sender, chkSpreadAcrossServers))
        {
            lblStatus.Text = _settings.SpreadAcrossServers
                ? "Spread Across Servers on: Launch Group sends each alt to a different healthy public server (Public mode)."
                : "Spread Across Servers disabled: Launch Group lets Roblox pick the public server.";
        }
    }

    /// <summary>
    /// v2.7: Status bar text after Send Alts to Secondary Monitor changed.
    /// </summary>
    private string DescribeSecondaryMonitorSetting(int moved)
    {
        string movedNote = moved > 0
            ? $" {moved.ToString(CultureInfo.InvariantCulture)} window(s) re-placed."
            : string.Empty;

        if (!_settings.SendAltsToSecondaryMonitor)
        {
            return "Send Alts to Secondary Monitor disabled: alt windows stay on the primary monitor." + movedNote;
        }

        return Screen.AllScreens.Length > 1
            ? "Send Alts to Secondary Monitor on: shrunk and tiled alt windows go to Screen 2." + movedNote
            : "Send Alts to Secondary Monitor on, but only one monitor is connected, so the windows stay where they are.";
    }

    /// <summary>
    /// v2.7: Re-places the running Roblox windows after Send Alts to Secondary Monitor changed:
    /// with EnableAutoShrink the alt windows are shrunk again (ProcessHelper.ShrinkAltWindowsToMicroSize,
    /// which uses the secondary monitor grid when the setting is on), otherwise every window is
    /// tiled again (TileAllRobloxWindows: Main on the primary monitor, alts on Screen 2 when on).
    /// Does nothing while no Roblox client is running. Returns the number of windows moved, or -1
    /// after an error (the status bar says why).
    /// </summary>
    private int ApplyWindowManagement()
    {
        if (IsDisposed || _killing)
        {
            return 0;
        }

        try
        {
            if (ProcessHelper.SnapshotRobloxPids().Count == 0)
            {
                return 0;
            }

            return _settings.EnableAutoShrink
                ? _processes.ShrinkAltWindowsToMicroSize()
                : _processes.TileAllRobloxWindows();
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Could not re-place the Roblox windows: " + ex.Message;
            return -1;
        }
    }

    // =====================================================================
    // v2.3 safety: kill switch and launch delay floor
    // =====================================================================

    /// <summary>
    /// Restores the kill switch at startup. v2.7: the saved choice wins: with
    /// _settings.EnableKillSwitch on (the default) it picks F6 when no key is stored and registers
    /// the global hotkey now; with it off the checkbox stays unchecked and no hotkey is
    /// registered (before v2.7 it was forced on at every startup). A hotkey that cannot be
    /// registered right now unchecks the box for this session without changing the saved
    /// choice. Needs the window handle, which exists by Form1_Load.
    /// </summary>
    private void ArmKillSwitchOnStartup()
    {
        if (string.IsNullOrWhiteSpace(_settings.KillSwitchKey))
        {
            _settings.KillSwitchKey = StorageManager.DefaultKillSwitchKey;
        }

        // Select the stored key without letting cmbKillKey_SelectedIndexChanged save or re-register.
        int keyIndex = cmbKillKey.Items.IndexOf(_settings.KillSwitchKey);
        if (keyIndex < 0)
        {
            keyIndex = cmbKillKey.Items.IndexOf(StorageManager.DefaultKillSwitchKey);
        }

        if (keyIndex >= 0 && cmbKillKey.SelectedIndex != keyIndex)
        {
            _suppressKillEvents = true;
            try
            {
                cmbKillKey.SelectedIndex = keyIndex;
            }
            finally
            {
                _suppressKillEvents = false;
            }
        }

        _settings.KillSwitchKey = cmbKillKey.SelectedItem as string ?? StorageManager.DefaultKillSwitchKey;

        if (!_settings.EnableKillSwitch)
        {
            // v2.7: turned off last time, so it stays off.
            if (chkKillSwitch.Checked)
            {
                _suppressKillEvents = true;
                try
                {
                    chkKillSwitch.Checked = false;
                }
                finally
                {
                    _suppressKillEvents = false;
                }
            }

            if (_hotkeyRegistered)
            {
                UnregisterKillHotkey();
            }

            return;
        }

        if (!IsHandleCreated)
        {
            return;
        }

        _armingKillSwitch = true;
        try
        {
            ArmSavedKillSwitch();
        }
        finally
        {
            _armingKillSwitch = false;
        }
    }

    /// <summary>
    /// v2.7: The part of ArmKillSwitchOnStartup that ticks the box and registers the hotkey,
    /// run while _armingKillSwitch keeps the saved setting unchanged.
    /// </summary>
    private void ArmSavedKillSwitch()
    {
        if (!chkKillSwitch.Checked)
        {
            // Form1's chkKillSwitch_CheckedChanged registers the hotkey, or unchecks the box and
            // says why when the key is taken. v2.7: the saved choice is left as it is either way.
            chkKillSwitch.Checked = true;
        }
        else if (!_hotkeyRegistered)
        {
            if (RegisterKillHotkey())
            {
                lblStatus.Text = $"Kill switch armed on {cmbKillKey.SelectedItem}. " +
                                 "Pressing it closes all Roblox clients and this manager.";
            }
            else
            {
                _suppressKillEvents = true;
                try
                {
                    chkKillSwitch.Checked = false;
                }
                finally
                {
                    _suppressKillEvents = false;
                }

                // v2.7: _settings.EnableKillSwitch keeps the saved choice for the next start.
                lblStatus.Text = "Kill switch could not be enabled (the hotkey is in use). It is tried again at the next start.";
            }
        }
    }

    /// <summary>
    /// Keeps _settings.EnableKillSwitch in step with the checkbox. Runs after Form1's handler, so
    /// it sees the final state (unchecked again when the hotkey could not be registered).
    /// v2.7: the change is saved to settings.json, so it is kept across restarts. Changes made
    /// by ArmKillSwitchOnStartup itself are not saved.
    /// </summary>
    private void killSwitchSetting_CheckedChanged(object? sender, EventArgs e)
    {
        if (_armingKillSwitch)
        {
            return;
        }

        _settings.EnableKillSwitch = chkKillSwitch.Checked;

        if (!_loadingSettings && !_killing && !IsDisposed)
        {
            SaveSettings();
        }
    }

    /// <summary>
    /// Raises the Launch Delay minimum to 6 seconds. Form1's GetLaunchDelaySeconds reads this
    /// control, so batch launches and rejoins never space accounts closer than 6 seconds.
    /// </summary>
    private void ApplySafeLaunchDelayFloor()
    {
        _settings.LaunchDelaySeconds = Math.Max(SafeMinLaunchDelaySeconds, _settings.LaunchDelaySeconds);

        _loadingSettings = true;
        try
        {
            if (nudLaunchDelay.Maximum < SafeMinLaunchDelaySeconds)
            {
                nudLaunchDelay.Maximum = SafeMinLaunchDelaySeconds;
            }

            // Raising Minimum above Value also raises Value; _loadingSettings keeps that from saving.
            if (nudLaunchDelay.Minimum < SafeMinLaunchDelaySeconds)
            {
                nudLaunchDelay.Minimum = SafeMinLaunchDelaySeconds;
            }

            nudLaunchDelay.Value = Math.Clamp(
                _settings.LaunchDelaySeconds,
                (int)nudLaunchDelay.Minimum,
                (int)nudLaunchDelay.Maximum);
        }
        finally
        {
            _loadingSettings = false;
        }

        _settings.LaunchDelaySeconds = (int)nudLaunchDelay.Value;
    }

    // =====================================================================
    // v2.5: 15-second Anti-AFK scheduler (independent per-account schedules)
    // =====================================================================

    /// <summary>
    /// v2.5: Every 15 seconds: asks ProcessHelper.RunAntiAfkPulseAsync to pulse only the tracked
    /// clients whose own NextAntiAfkUtc has passed (each account 4 minutes to MaxAntiAfkMinutes
    /// apart (v2.6), never in
    /// its 25 s boot grace period, never the window you are using). Most ticks find nobody due
    /// and change nothing on screen. The Test Anti-AFK button still runs Form1's manual pulse.
    /// </summary>
    private async void antiAfkScheduler_Tick(object? sender, EventArgs e)
    {
        if (_pulseRunning || _killing || IsDisposed || !chkAntiAfk.Checked)
        {
            return;
        }

        _pulseRunning = true;

        try
        {
            AntiAfkResult result = await _processes.RunAntiAfkPulseAsync(
                count =>
                {
                    if (!IsDisposed)
                    {
                        lblStatus.Text = $"Anti-AFK: pulsing {count} due account(s)...";
                    }
                },
                () => _killing || IsDisposed);

            if (_killing || IsDisposed || result.WindowCount == 0)
            {
                return;
            }

            string stamp = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            string skippedNote = result.Skipped > 0 ? $", {result.Skipped} in use" : string.Empty;
            string busyNote = result.SkippedBusy ? ", some retry soon (input busy)" : string.Empty;

            lblAntiAfkStatus.Text =
                $"Last anti-AFK pulse: {stamp} ({result.Succeeded}/{result.WindowCount} account(s){skippedNote}{busyNote})";
            lblStatus.Text =
                $"Anti-AFK: {result.Succeeded}/{result.WindowCount} due account(s) pulsed{skippedNote}{busyNote}. " +
                DescribeNextAntiAfkDue();

            UpdateRamLabel();
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                lblStatus.Text = "Anti-AFK scheduler error: " + ex.Message;
            }
        }
        finally
        {
            _pulseRunning = false;
        }
    }

    // === Form1.Automation.cs | PART 2 OF 5: END ===
    // === Form1.Automation.cs | PART 3 OF 5: START ===
    /// <summary>
    /// v2.5: After Form1 turns Anti-AFK on or changes its minutes, puts the 15-second scheduler
    /// tick back in place of the interval Form1 just set, and rewrites the status text.
    /// v2.6: a change of the Max Anti-AFK box also sets ProcessHelper.MaxAntiAfkMinutes. Form1's
    /// nudAntiAfkMinutes_ValueChanged runs first and saves the box into _settings.AntiAfkMinutes.
    /// </summary>
    private void antiAfkScheduler_SettingChanged(object? sender, EventArgs e)
    {
        if (ReferenceEquals(sender, nudAntiAfkMinutes))
        {
            SyncMaxAntiAfkMinutes();

            if (!_loadingSettings && !IsDisposed && !_killing)
            {
                int max = ProcessHelper.MaxAntiAfkMinutes;

                lblStatus.Text =
                    $"Max Anti-AFK saved ({max.ToString(CultureInfo.InvariantCulture)} min). " +
                    $"Each account now waits a random 4-{max.ToString(CultureInfo.InvariantCulture)} min " +
                    "between pulses (from its next pulse), checked every 15 seconds.";
            }

            ApplyAntiAfkSchedulerInterval(false);
            return;
        }

        ApplyAntiAfkSchedulerInterval(true);
    }

    /// <summary>
    /// v2.6: ProcessHelper.MaxAntiAfkMinutes = Math.Clamp(_settings.AntiAfkMinutes, 5, 15), the
    /// upper bound of each account's randomized Anti-AFK window. The about 15% natural 16 to 18
    /// minute idle stretch is separate and unchanged. Already scheduled pulses keep their time;
    /// the new bound applies from each account's next pulse.
    /// </summary>
    private void SyncMaxAntiAfkMinutes()
    {
        ProcessHelper.MaxAntiAfkMinutes = Math.Clamp(_settings.AntiAfkMinutes, MinMaxAntiAfkMinutes, MaxMaxAntiAfkMinutes);
    }

    /// <summary>
    /// v2.5: Sets antiAfkTimer.Interval to 15000 ms (it is only a scheduler check now). When
    /// updateStatusText is true and Anti-AFK is on, Form1's "Next pulse at" text is replaced with
    /// the per-account schedule and the next due time.
    /// </summary>
    private void ApplyAntiAfkSchedulerInterval(bool updateStatusText)
    {
        if (IsDisposed || _killing)
        {
            return;
        }

        if (antiAfkTimer.Interval != AntiAfkSchedulerTickMs)
        {
            antiAfkTimer.Interval = AntiAfkSchedulerTickMs;
        }

        if (!updateStatusText || !antiAfkTimer.Enabled)
        {
            return;
        }

        const string marker = "Next pulse at ";
        string text = lblStatus.Text ?? string.Empty;
        int index = text.LastIndexOf(marker, StringComparison.Ordinal);

        string schedule =
            $"Each account is pulsed on its own random 4-{ProcessHelper.MaxAntiAfkMinutes.ToString(CultureInfo.InvariantCulture)} min " +
            "schedule (checked every 15s). " + DescribeNextAntiAfkDue();

        if (index >= 0)
        {
            // Form1's "(every N min)" no longer applies: the schedule is per account now.
            string prefix = System.Text.RegularExpressions.Regex.Replace(
                text.Substring(0, index), @"\s*\(every \d+ min\)", string.Empty);

            lblStatus.Text = prefix + schedule;
        }
        else
        {
            lblStatus.Text = "Anti-AFK: " + schedule;
        }
    }

    /// <summary>
    /// v2.5: "Next account due at HH:mm:ss." for the running tracked client with the earliest
    /// NextAntiAfkUtc, or a note when no tracked client is running yet.
    /// </summary>
    private string DescribeNextAntiAfkDue()
    {
        DateTime? next = null;

        foreach (TrackedClient client in _processes.GetTrackedClients())
        {
            if (client.Exited || !_processes.IsAccountRunning(client.Alias))
            {
                continue;
            }

            if (next == null || client.NextAntiAfkUtc < next.Value)
            {
                next = client.NextAntiAfkUtc;
            }
        }

        if (next == null)
        {
            return "No tracked clients to keep active yet.";
        }

        DateTime local = next.Value.ToLocalTime();

        return local <= DateTime.Now
            ? "Next account is due now."
            : $"Next account due at {local.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}.";
    }

    // =====================================================================
    // v2.3 safety: cookie quarantine and the global cooldown
    // =====================================================================

    /// <summary>
    /// Call after a cookie was saved (new account, edited account). A cookie the user saved again
    /// is trusted again: its quarantine is lifted so automation may use it.
    /// </summary>
    private void OnAccountCookieSaved(string? cookie)
    {
        if (string.IsNullOrWhiteSpace(cookie))
        {
            return;
        }

        bool wasQuarantined = RobloxLauncher.IsCookieQuarantined(cookie);
        RobloxLauncher.ClearQuarantine(cookie);

        if (wasQuarantined && !IsDisposed)
        {
            lblStatus.Text = "Cookie saved. Its quarantine was cleared, so automation can use it again.";
        }
    }

    /// <summary>
    /// The status text while the global 429/captcha cooldown runs.
    /// </summary>
    private static string DescribeGlobalCooldown()
    {
        int seconds = Math.Max(1, (int)Math.Ceiling(RobloxLauncher.GlobalCooldownRemaining.TotalSeconds));
        return $"Global Cooldown active (429/Captcha protection): {seconds.ToString(CultureInfo.InvariantCulture)}s remaining";
    }

    /// <summary>
    /// Shows the cooldown countdown on every monitor tick while it runs, and says once when it ends.
    /// </summary>
    private void UpdateGlobalCooldownStatus()
    {
        if (RobloxLauncher.IsGlobalCooldownActive)
        {
            _globalCooldownWasActive = true;
            lblStatus.Text = DescribeGlobalCooldown();
        }
        else if (_globalCooldownWasActive)
        {
            _globalCooldownWasActive = false;
            lblStatus.Text = "Global Cooldown ended. Automated launches resumed.";
        }
    }

    // =====================================================================
    // v2.5: Persistent BrowserTrackerId for every automated launch
    // =====================================================================

    /// <summary>
    /// v2.5: Makes sure the account about to be launched carries its persistent
    /// SavedAccount.BrowserTrackerId. Every launch in this file goes through Form1's
    /// LaunchTargetAndTrackAsync, whose RobloxLauncher account overloads (LaunchAsync,
    /// LaunchJobIdAsync, LaunchFollowUserAsync) pass account.BrowserTrackerId on to
    /// RobloxLauncher.LaunchClientAsync(..., browserTrackerId), which starts the client with
    /// -b {id}. A snapshot copy (Launch Group clones its accounts) takes the saved account's ID.
    /// A saved account that has none yet (StorageManager backfills them on load, so this is rare)
    /// gets a new unique 10-digit ID, which is written to accounts.json without a dialog.
    /// Returns the ID that will be used; 0 means RobloxLauncher falls back to a random ID for
    /// this one launch.
    /// </summary>
    private long EnsureLaunchTrackerId(SavedAccount account)
    {
        if (account == null)
        {
            return 0;
        }

        SavedAccount? saved = _accounts.FirstOrDefault(a => a != null &&
            string.Equals(a.Alias, account.Alias, StringComparison.OrdinalIgnoreCase));

        if (saved == null)
        {
            // Not a saved account: keep whatever it carries.
            return account.BrowserTrackerId > 0 ? account.BrowserTrackerId : 0;
        }

        if (saved.BrowserTrackerId > 0)
        {
            account.BrowserTrackerId = saved.BrowserTrackerId;
            return saved.BrowserTrackerId;
        }

        bool copyIsUsable = account.BrowserTrackerId > 0 &&
            !_accounts.Any(a => a != null && !ReferenceEquals(a, saved) &&
                                a.BrowserTrackerId == account.BrowserTrackerId);

        long id = copyIsUsable
            ? account.BrowserTrackerId
            : StorageManager.GenerateUniqueTrackerId(_accounts);

        saved.BrowserTrackerId = id;
        account.BrowserTrackerId = id;

        if (!SaveAccountsQuietly(out string? error))
        {
            lblStatus.Text = $"'{account.Alias}' got a new browser tracker ID, but accounts.json could not be saved: {error}";
        }

        return id;
    }

    /// <summary>
    /// v2.5: Saves accounts.json like Form1's SaveAccountsToDisk (encrypted when a startup
    /// password is active), but without a message box, because automation runs unattended.
    /// </summary>
    private bool SaveAccountsQuietly(out string? error)
    {
        try
        {
            return _accountsPassword != null
                ? StorageManager.SaveAccountsWithPassword(_accounts, _accountsPassword, out error)
                : StorageManager.SaveAccounts(_accounts, out error);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    // =====================================================================
    // Rolling restart launch
    // =====================================================================

    /// <summary>
    /// Relaunches an account for a rolling restart with the same target, auto-minimize choice and
    /// tracking as its last launch. Returns false (the manager retries once, then hands the account
    /// to Auto-Rejoin) when another launch is running or no previous target is known.
    /// v2.3: also returns false during the global cooldown or for a quarantined cookie.
    /// v2.5: FarmAutomationManager has already waited a random 15 to 30 seconds, and the launch
    /// carries the account's persistent BrowserTrackerId (-b).
    /// Exceptions are caught by FarmAutomationManager.
    /// </summary>
    private async Task<bool> LaunchForRollingRestartAsync(SavedAccount account)
    {
        if (account == null || IsDisposed || _killing || _launchRunning || _launchCts.IsCancellationRequested)
        {
            return false;
        }

        if (RobloxLauncher.IsGlobalCooldownActive)
        {
            lblStatus.Text = DescribeGlobalCooldown();
            return false;
        }

        if (_farmManager != null && _farmManager.IsAccountQuarantined(account.Alias))
        {
            lblStatus.Text = $"Rolling Restart: '{account.Alias}' skipped. {FarmAutomationManager.QuarantinedReasonText}.";
            return false;
        }

        if (!_processes.TryGetTrackedClient(account.Alias, out TrackedClient? client) || client == null)
        {
            return false;
        }

        LaunchTarget target = _processes.GetRejoinTarget(client);
        if (target == null)
        {
            return false;
        }

        if (_settings.AutoUpdateClient && RobloxLauncher.IsVersionMismatchReported)
        {
            await UpdateClientIfMismatchAsync();
        }

        // v2.5: the persistent tracker ID reaches LaunchClientAsync through the account overloads.
        EnsureLaunchTrackerId(account);

        _launchRunning = true;
        try
        {
            await LaunchTargetAndTrackAsync(account, target, false, 0, client.AutoMinimize);
            return true;
        }
        finally
        {
            _launchRunning = false;
        }
    }

    private void ShowAutomationStatus(string text)
    {
        if (IsDisposed || _killing || string.IsNullOrEmpty(text))
        {
            return;
        }

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(new Action(() => ShowAutomationStatus(text)));
            }
            catch (InvalidOperationException)
            {
                // The window is closing.
            }

            return;
        }

        lblStatus.Text = text;
    }

    // =====================================================================
    // Disconnects, rejoin backoff and stable sessions
    // =====================================================================

    /// <summary>
    /// ProcessHelper raises this (inside Refresh, on the UI thread) for every unexpected exit.
    /// Rolling restarts and Close All are intentional closes and never reach here.
    /// </summary>
    private void processes_ClientDisconnected(TrackedClient client, DisconnectInfo info)
    {
        // Phase 6: session / watchdog log (read-only; never changes the rejoin decision).
        YtzLogDisconnect(client, info);

        if (_farmManager == null || client == null)
        {
            return;
        }

        var status = new AccountLiveStatus { Alias = client.Alias };
        _farmManager.RecordRejoinResult(status, false, info);
    }

    /// <summary>
    /// True when Auto-Rejoin may relaunch this account now. While the global cooldown, the backoff
    /// (or the 30-minute security pause) is running, the cookie is quarantined or the account is
    /// being rotated, it returns false and says why. v2.7: also while system RAM is above 92%
    /// with Auto-Throttle High RAM on.
    /// </summary>
    private bool CanAutomationRejoin(string alias)
    {
        // v2.3: no automated launch at all until the global cooldown expires.
        if (RobloxLauncher.IsGlobalCooldownActive)
        {
            _globalCooldownWasActive = true;
            lblStatus.Text = DescribeGlobalCooldown();
            return false;
        }

        if (_farmManager == null)
        {
            return true;
        }

        var status = new AccountLiveStatus { Alias = alias };

        if (_farmManager.CanAttemptRejoin(status))
        {
            return true;
        }

        if (status.IsCookieQuarantined || _farmManager.IsAccountQuarantined(alias))
        {
            lblStatus.Text = $"Auto-Rejoin: '{alias}' stopped. {FarmAutomationManager.QuarantinedReasonText}.";
        }
        else if (status.IsRotating)
        {
            lblStatus.Text = $"Auto-Rejoin: '{alias}' is being restarted by Rolling Restart.";
        }
        else if (_farmManager.IsRamThrottled)
        {
            // v2.7: System RAM Safety Guard.
            lblStatus.Text = $"Auto-Rejoin: '{alias}' on hold: system RAM is above 92% (Auto-Throttle High RAM).";
        }
        else
        {
            TimeSpan wait = status.NextAllowedRejoinUtc - DateTime.UtcNow;
            int seconds = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));
            string reason = string.IsNullOrEmpty(status.LastDisconnectReason)
                ? string.Empty
                : $" ({status.LastDisconnectReason})";

            lblStatus.Text = seconds >= 120
                ? $"Auto-Rejoin: '{alias}' paused{reason}, next try in {Math.Ceiling(seconds / 60.0).ToString(CultureInfo.InvariantCulture)} min."
                : $"Auto-Rejoin: '{alias}' backing off{reason}, next try in {seconds}s.";
        }

        return false;
    }

    /// <summary>
    /// After the normal monitor refresh: an account whose client has been up for
    /// StableSessionSeconds counts as a successful rejoin, so its failure count and backoff reset.
    /// v2.3: also keeps the global cooldown countdown in the status bar.
    /// </summary>
    private void automationMonitor_Tick(object? sender, EventArgs e)
    {
        if (_farmManager == null || IsDisposed || _killing)
        {
            return;
        }

        try
        {
            List<AccountLiveStatus> statuses = _processes.GetAllAccountLiveStatuses(_accounts);
            _farmManager.ApplyStateTo(statuses);

            // v2.8: keep the amber dashboard highlight in step with the live challenge state.
            ApplyHumanVerificationTo(statuses);

            DateTime now = DateTime.UtcNow;

            foreach (AccountLiveStatus status in statuses)
            {
                if (status.ConsecutiveFailures <= 0 || status.IsRotating)
                {
                    continue;
                }

                if (_processes.TryGetTrackedClient(status.Alias, out TrackedClient? client) && client != null &&
                    !client.Exited && _processes.IsAccountRunning(status.Alias) &&
                    (now - client.LaunchTime).TotalSeconds >= StableSessionSeconds)
                {
                    _farmManager.RecordRejoinResult(status, true, null);
                }
            }

            if (RobloxLauncher.IsVersionMismatchReported && !_settings.AutoUpdateClient && !_mismatchWarningShown)
            {
                _mismatchWarningShown = true;
                lblStatus.Text =
                    "A client was kicked for an outdated Roblox version. Turn on Auto-Update Client, " +
                    "or open Roblox once to update it.";
            }

            // v2.4: once per local day (the app can run for days), back up and prune again.
            if (_lastMaintenanceDate != DateTime.Today)
            {
                _ = RunMaintenanceIfDueAsync();
            }

            // v2.7: the Automation & Stats grid, every 5 seconds while that tab is showing.
            RefreshLifetimeStatsIfVisible();

            // Last, so the countdown is what stays on screen while the cooldown runs.
            UpdateGlobalCooldownStatus();
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Automation error: " + ex.Message;
        }
    }

    // =====================================================================
    // v2.8: Human Verification Auto-Popup
    // =====================================================================

    /// <summary>
    /// v2.8: ProcessHelper raises this (inside Refresh) once per challenge, after the client's
    /// window was already brought to the front at 1024 x 768 on the primary monitor. Shows the
    /// warning in the status bar on the UI thread, refreshes the dashboard so the row turns amber
    /// right away, and with Discord Alerts on and a webhook URL set sends a non-blocking
    /// "Human Verification Required" alert. Never throws.
    /// </summary>
    private void OnHumanChallengeDetected(string alias, string reason)
    {
        if (IsDisposed || _killing || string.IsNullOrWhiteSpace(alias))
        {
            return;
        }

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(new Action(() => OnHumanChallengeDetected(alias, reason)));
            }
            catch (InvalidOperationException)
            {
                // The window is closing.
            }

            return;
        }

        try
        {
            lblStatus.Text = $"⚠ Human verification required on {alias} — hold button in popped-up window!";

            _humanCheckAliases.Add(alias.Trim());
            UpdateDashboard();
            dgvDashboard.Invalidate();

            if (_settings.EnableWebhookAlerts && !string.IsNullOrWhiteSpace(_settings.DiscordWebhookUrl))
            {
                string why = string.IsNullOrWhiteSpace(reason) ? LogAnalyzer.HumanChallengeReason : reason.Trim();
                string message =
                    $"**{alias}** is waiting on a human verification challenge ({why}).\n" +
                    "Its window was brought to the front on the primary monitor. " +
                    "Hold the button in that window to continue farming.";

                // Fire and forget: WebhookNotifier never throws and the UI never waits on Discord.
                _ = SendHumanVerificationAlertAsync(_settings.DiscordWebhookUrl.Trim(), message);
            }
        }
        catch (Exception ex)
        {
            try
            {
                lblStatus.Text = $"Human verification required on {alias} (alert error: {ex.Message}).";
            }
            catch
            {
                // Closing.
            }
        }
    }

    /// <summary>
    /// v2.8: Sends the "Human Verification Required" Discord alert. Never throws.
    /// </summary>
    private static async Task SendHumanVerificationAlertAsync(string webhookUrl, string message)
    {
        try
        {
            await WebhookNotifier.SendDiscordAlertAsync(
                webhookUrl,
                "⚠ Human Verification Required",
                message,
                WebhookNotifier.ColorWarning).ConfigureAwait(false);
        }
        catch
        {
            // Alerts are best effort.
        }
    }

    /// <summary>
    /// v2.8: Copies ProcessHelper.IsAwaitingHumanVerification onto each status
    /// (status.NeedsHumanVerification) and remembers which aliases are flagged, so the dashboard
    /// row is highlighted until the challenge clears. Repaints the grid when the set changes.
    /// Never throws.
    /// </summary>
    private void ApplyHumanVerificationTo(List<AccountLiveStatus> statuses)
    {
        if (statuses == null)
        {
            return;
        }

        var flagged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (AccountLiveStatus status in statuses)
        {
            if (status == null || string.IsNullOrWhiteSpace(status.Alias))
            {
                continue;
            }

            try
            {
                status.NeedsHumanVerification = _processes.IsAwaitingHumanVerification(status.Alias);
            }
            catch
            {
                status.NeedsHumanVerification = false;
            }

            if (status.NeedsHumanVerification)
            {
                flagged.Add(status.Alias.Trim());
            }
        }

        if (_humanCheckAliases.SetEquals(flagged))
        {
            return;
        }

        _humanCheckAliases.Clear();
        _humanCheckAliases.UnionWith(flagged);

        try
        {
            if (!IsDisposed)
            {
                dgvDashboard.Invalidate();
            }
        }
        catch
        {
            // Repainting is cosmetic.
        }
    }

    // === Form1.Automation.cs | PART 3 OF 5: END ===
    // === Form1.Automation.cs | PART 4 OF 5: START ===
    /// <summary>
    /// v2.8: Paints every cell of a dashboard row amber/coral (dark text) while that account is
    /// waiting on a human verification challenge. Other rows keep their normal (theme) colors.
    /// </summary>
    private void dgvDashboard_HumanCheckFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= dgvDashboard.Rows.Count || e.CellStyle == null ||
            _humanCheckAliases.Count == 0)
        {
            return;
        }

        string? alias = GetDashboardRowAlias(e.RowIndex);
        if (string.IsNullOrWhiteSpace(alias) || !_humanCheckAliases.Contains(alias.Trim()))
        {
            return;
        }

        e.CellStyle.BackColor = HumanCheckRowBackColor;
        e.CellStyle.ForeColor = HumanCheckRowForeColor;
        e.CellStyle.SelectionBackColor = HumanCheckRowSelectionBackColor;
        e.CellStyle.SelectionForeColor = HumanCheckRowForeColor;
    }

    // =====================================================================
    // Client update on version mismatch
    // =====================================================================

    /// <summary>
    /// When a version mismatch was reported and Auto-Update Client is on, updates Roblox before
    /// the next launch (up to about 90 seconds). Does nothing otherwise. Never throws.
    /// </summary>
    private async Task UpdateClientIfMismatchAsync()
    {
        if (_clientUpdateRunning || IsDisposed || _killing ||
            !_settings.AutoUpdateClient || !RobloxLauncher.IsVersionMismatchReported)
        {
            return;
        }

        _clientUpdateRunning = true;
        lblStatus.Text = "Roblox reported an outdated client. Updating Roblox before launching...";

        try
        {
            bool updated = await RobloxLauncher.TryUpdateClientAsync(_launchCts.Token);

            if (IsDisposed)
            {
                return;
            }

            string message = RobloxLauncher.LastUpdateMessage;

            lblStatus.Text = updated
                ? (string.IsNullOrEmpty(message) ? "Roblox client updated." : message)
                : (string.IsNullOrEmpty(message) ? "Roblox client update failed. Launching anyway." : message);

            _mismatchWarningShown = false;
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                lblStatus.Text = "Roblox client update failed: " + ex.Message;
            }
        }
        finally
        {
            _clientUpdateRunning = false;
        }
    }

    // =====================================================================
    // v2.4: Startup and daily maintenance (backup rotation, log pruning)
    // =====================================================================

    /// <summary>
    /// Runs the daily encrypted backup (StorageManager.RunDailyBackupRotation, keeps 5) and prunes
    /// Roblox logs older than 48 hours (LogAnalyzer.PruneOldLogs), each only when its setting is
    /// on. Runs at startup and again whenever the local date changes. Both steps run on a worker
    /// thread and never throw; the result is shown in the status bar.
    /// </summary>
    private async Task RunMaintenanceIfDueAsync()
    {
        if (_maintenanceRunning || IsDisposed || _killing || _lastMaintenanceDate == DateTime.Today)
        {
            return;
        }

        _maintenanceRunning = true;
        _lastMaintenanceDate = DateTime.Today;

        bool backup = _settings.AutoDailyBackup;
        bool prune = _settings.AutoPruneRobloxLogs;

        try
        {
            if (!backup && !prune)
            {
                return;
            }

            (string? backupError, int pruned) = await Task.Run(() =>
            {
                string? error = null;
                int deleted = 0;

                if (backup)
                {
                    StorageManager.RunDailyBackupRotation(true);
                    error = StorageManager.LastDailyBackupError;
                }

                if (prune)
                {
                    deleted = LogAnalyzer.PruneOldLogs(48);
                }

                return (error, deleted);
            });

            if (IsDisposed || _killing)
            {
                return;
            }

            var parts = new List<string>();

            if (backupError != null)
            {
                parts.Add(backupError);
            }

            if (pruned > 0)
            {
                parts.Add($"Pruned {pruned.ToString(CultureInfo.InvariantCulture)} old Roblox log file(s).");
            }

            if (parts.Count > 0)
            {
                lblStatus.Text = string.Join(" ", parts);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                lblStatus.Text = "Maintenance error: " + ex.Message;
            }
        }
        finally
        {
            _maintenanceRunning = false;
        }
    }

    // =====================================================================
    // v2.4: Follow-Main launcher
    // =====================================================================

    /// <summary>
    /// The followMainCallback for FarmAutomationManager: launches the alt into the Main account's
    /// current target (ProcessHelper.TryGetAccountCurrentTarget). The manager has already closed
    /// the alt's old client, checked the cooldown and quarantine, and (v2.5) waited a random 15 to
    /// 30 seconds. The launch carries the alt's persistent BrowserTrackerId (-b).
    /// Returns false when another launch is running, Main is not running, or a guard says no.
    /// Exceptions are caught by FarmAutomationManager.
    /// </summary>
    private async Task<bool> LaunchForFollowMainAsync(SavedAccount alt, SavedAccount main)
    {
        if (alt == null || main == null || IsDisposed || _killing || _launchRunning ||
            _launchCts.IsCancellationRequested)
        {
            return false;
        }

        if (RobloxLauncher.IsGlobalCooldownActive)
        {
            lblStatus.Text = DescribeGlobalCooldown();
            return false;
        }

        if (_farmManager != null && _farmManager.IsAccountQuarantined(alt.Alias))
        {
            lblStatus.Text = $"Follow Main: '{alt.Alias}' skipped. {FarmAutomationManager.QuarantinedReasonText}.";
            return false;
        }

        if (!_processes.TryGetAccountCurrentTarget(main.Alias, out var target) || target == null)
        {
            return false;
        }

        // Keep the alt's own auto-minimize choice from its last client when there is one.
        bool autoMinimize = _processes.TryGetTrackedClient(alt.Alias, out TrackedClient? oldClient) && oldClient != null
            ? oldClient.AutoMinimize
            : chkAutoMinimize.Checked;

        if (_settings.AutoUpdateClient && RobloxLauncher.IsVersionMismatchReported)
        {
            await UpdateClientIfMismatchAsync();
        }

        // v2.5: the persistent tracker ID reaches LaunchClientAsync through the account overloads.
        EnsureLaunchTrackerId(alt);

        _launchRunning = true;
        try
        {
            await LaunchTargetAndTrackAsync(alt, target, false, 0, autoMinimize);
            lblStatus.Text = $"Follow Main: launched '{alt.Alias}' into {target.Describe()}.";
            return true;
        }
        finally
        {
            _launchRunning = false;
        }
    }

    // =====================================================================
    // v2.4: Live farm telemetry header
    // =====================================================================

    /// <summary>
    /// Writes the farm summary above the dashboard grid. Call on every dashboard refresh with the
    /// statuses the grid was built from. v2.6: "Online: 3/5 | Total RAM: 1,234 MB | Next Restart:
    /// ... | Next Macro: ... | API Gate: Ready (or Cooldown Ns) | Kill Switch: F6 ON (or OFF)",
    /// the same layout as the designer's placeholder text. v2.7: starts with
    /// "RAM: THROTTLED (>92%) | " while FarmAutomationManager.IsRamThrottled is true.
    /// </summary>
    private void UpdateFarmTelemetryHeader(List<AccountLiveStatus> statuses)
    {
        if (IsDisposed || statuses == null)
        {
            return;
        }

        // v2.8: Form1.UpdateDashboard calls this before it writes the rows, so the flag set here
        // reaches GetDisconnectReasonText ("Human Check (Action Needed)") for the same statuses.
        ApplyHumanVerificationTo(statuses);

        int online = statuses.Count(s => s.IsInGame);
        int total = statuses.Count;
        long totalRam = statuses.Where(s => s.IsInGame).Sum(s => s.RamMb);

        string restart = _farmManager?.NextRollingRestartSummary ?? "Off";
        string macro = _farmManager?.NextMacroSummary ?? "Off";

        string gate = RobloxLauncher.IsGlobalCooldownActive
            ? $"Cooldown {Math.Max(1, (int)Math.Ceiling(RobloxLauncher.GlobalCooldownRemaining.TotalSeconds)).ToString(CultureInfo.InvariantCulture)}s"
            : "Ready";

        string killKey = string.IsNullOrWhiteSpace(_settings.KillSwitchKey)
            ? StorageManager.DefaultKillSwitchKey
            : _settings.KillSwitchKey;
        // v2.7: the checkbox, not the saved choice, so a hotkey that could not be registered shows OFF.
        string killSwitch = chkKillSwitch.Checked ? $"{killKey} ON" : "OFF";

        // v1.4: two short lines that fit the 364 px label (the v1.3 layout audit found the single
        // line cut off at "Next Restart"); the full line is the tooltip.
        string line1 =
            $"Online {online.ToString(CultureInfo.InvariantCulture)}/{total.ToString(CultureInfo.InvariantCulture)} · " +
            $"RAM {totalRam.ToString("N0", CultureInfo.InvariantCulture)} MB · API {gate}";
        string line2 = $"Restart {restart} · Macro {macro} · Kill {killSwitch}";

        // v2.7: System RAM Safety Guard, first so it is never cut off by the ellipsis.
        if (_farmManager != null && _farmManager.IsRamThrottled)
        {
            line1 = RamThrottledTelemetryText + " · " + line1;
        }

        string text = line1 + "\n" + line2;
        string full =
            $"Online: {online.ToString(CultureInfo.InvariantCulture)}/{total.ToString(CultureInfo.InvariantCulture)} | " +
            $"Total RAM: {totalRam.ToString("N0", CultureInfo.InvariantCulture)} MB | " +
            $"Next Restart: {restart} | Next Macro: {macro} | API Gate: {gate} | Kill Switch: {killSwitch}";
        if (!string.Equals(_strapTips?.GetToolTip(lblFarmTelemetry), full, StringComparison.Ordinal)) _strapTips?.SetToolTip(lblFarmTelemetry, full);

        if (!string.Equals(lblFarmTelemetry.Text, text, StringComparison.Ordinal))
        {
            lblFarmTelemetry.Text = text;
        }
    }

    // =====================================================================
    // v2.7: Automation & Stats tab (lifetime stats grid)
    // =====================================================================

    /// <summary>
    /// v2.7: Styles the Automation & Stats tab with ThemeManager: the tab page, the Advanced
    /// group, the action bar, the Reset button and the lifetime stats grid (the grid also gets
    /// the same cell and header colors as the dashboard through StyleGrid).
    /// </summary>
    private void ApplyAutomationStatsTheme(bool dark)
    {
        if (IsDisposed)
        {
            return;
        }

        ThemeManager.ApplyTheme(tabAutomationStats, dark);
        ThemeManager.ApplyTheme(grpAdvancedStealth, dark);
        ThemeManager.ApplyTheme(pnlStatsBottom, dark);
        ThemeManager.ApplyTheme(btnResetLifetimeStats, dark);
        ThemeManager.ApplyTheme(dgvLifetimeStats, dark);
        StyleGrid(dgvLifetimeStats, dark);
    }

    /// <summary>
    /// v2.7: Refreshes the lifetime stats as soon as the Automation & Stats tab is opened.
    /// </summary>
    private void automationStats_TabChanged(object? sender, EventArgs e)
    {
        if (tabMain.SelectedTab == tabAutomationStats)
        {
            RefreshLifetimeStatsGrid();
        }
    }

    /// <summary>
    /// v2.7: Called on every monitor tick; refreshes the lifetime stats every 5 seconds while the
    /// Automation & Stats tab is showing (never while the window is hidden in the tray).
    /// </summary>
    private void RefreshLifetimeStatsIfVisible()
    {
        if (_hiddenInTray || !Visible || tabMain.SelectedTab != tabAutomationStats)
        {
            return;
        }

        if (DateTime.UtcNow - _lastLifetimeStatsRefreshUtc < LifetimeStatsRefreshInterval)
        {
            return;
        }

        RefreshLifetimeStatsGrid();
    }

    /// <summary>
    /// v2.7: Fills dgvLifetimeStats from FarmAutomationManager.GetLifetimeStatsSnapshot(): one row
    /// per account with its alias, farmed time as "Xh Ym", sessions, disconnects and last error
    /// ("-" when there is none). Saved accounts come first in list order (an account with nothing
    /// recorded yet shows zeros), followed by stats of accounts that are no longer saved. Rows are
    /// updated in place, so the selection and scroll position are kept. lblStatsSummary shows the
    /// farmed time of all accounts together. Never throws.
    /// </summary>
    private void RefreshLifetimeStatsGrid()
    {
        if (IsDisposed || _killing)
        {
            return;
        }

        _lastLifetimeStatsRefreshUtc = DateTime.UtcNow;

        List<AccountLifetimeStats> snapshot;
        try
        {
            snapshot = _farmManager?.GetLifetimeStatsSnapshot() ?? new List<AccountLifetimeStats>();
        }
        catch (Exception ex)
        {
            lblStatsSummary.Text = "Lifetime stats could not be read: " + ex.Message;
            return;
        }

        List<AccountLifetimeStats> rows = BuildLifetimeStatsRows(snapshot);

        try
        {
            if (dgvLifetimeStats.Rows.Count != rows.Count)
            {
                dgvLifetimeStats.Rows.Clear();

                for (int i = 0; i < rows.Count; i++)
                {
                    dgvLifetimeStats.Rows.Add();
                }
            }

            long totalSeconds = 0;
            long totalSessions = 0;
            long totalDisconnects = 0;

            for (int i = 0; i < rows.Count; i++)
            {
                AccountLifetimeStats stats = rows[i];
                DataGridViewRow row = dgvLifetimeStats.Rows[i];

                totalSeconds += Math.Max(0, stats.TotalFarmedSeconds);
                totalSessions += Math.Max(0, stats.TotalSessions);
                totalDisconnects += Math.Max(0, stats.TotalDisconnects);

                string lastError = string.IsNullOrWhiteSpace(stats.LastErrorSummary)
                    ? "-"
                    : stats.LastErrorSummary.Trim();

                SetStatsCell(row, colStatAlias.Index, YtzName(stats.Alias));
                SetStatsCell(row, colStatFarmedTime.Index, FormatFarmedTime(stats.TotalFarmedSeconds));
                SetStatsCell(row, colStatSessions.Index, Math.Max(0, stats.TotalSessions).ToString("N0", CultureInfo.InvariantCulture));
                SetStatsCell(row, colStatDisconnects.Index, Math.Max(0, stats.TotalDisconnects).ToString("N0", CultureInfo.InvariantCulture));
                SetStatsCell(row, colStatLastError.Index, lastError);
            }

            string summary =
                $"Total Farmed Across All Accounts: {FormatFarmedTime(totalSeconds)} | " +
                $"Sessions: {totalSessions.ToString("N0", CultureInfo.InvariantCulture)} | " +
                $"Disconnects: {totalDisconnects.ToString("N0", CultureInfo.InvariantCulture)}";

            if (!string.Equals(lblStatsSummary.Text, summary, StringComparison.Ordinal))
            {
                lblStatsSummary.Text = summary;
            }
        }
        catch (Exception ex)
        {
            lblStatsSummary.Text = "Lifetime stats could not be shown: " + ex.Message;
        }
    }

    /// <summary>
    /// v2.7: The grid rows: every saved account in list order (zeros when nothing is recorded
    /// yet), then the remaining snapshot entries (accounts that were deleted or renamed outside
    /// the app), in the snapshot's alias order.
    /// </summary>
    private List<AccountLifetimeStats> BuildLifetimeStatsRows(List<AccountLifetimeStats> snapshot)
    {
        var byAlias = new Dictionary<string, AccountLifetimeStats>(StringComparer.OrdinalIgnoreCase);

        foreach (AccountLifetimeStats stats in snapshot)
        {
            if (stats != null && !string.IsNullOrWhiteSpace(stats.Alias))
            {
                byAlias.TryAdd(stats.Alias.Trim(), stats);
            }
        }

        var rows = new List<AccountLifetimeStats>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (SavedAccount account in _accounts)
        {
            string alias = (account?.Alias ?? string.Empty).Trim();

            if (alias.Length == 0 || !used.Add(alias))
            {
                continue;
            }

            rows.Add(byAlias.TryGetValue(alias, out AccountLifetimeStats? stats)
                ? stats
                : new AccountLifetimeStats { Alias = alias });
        }

        foreach (AccountLifetimeStats stats in snapshot)
        {
            if (stats != null && !string.IsNullOrWhiteSpace(stats.Alias) && used.Add(stats.Alias.Trim()))
            {
                rows.Add(stats);
            }
        }

        return rows;
    }

    // Writes a cell only when its text changed, so the grid does not flicker.
    private static void SetStatsCell(DataGridViewRow row, int columnIndex, string text)
    {
        if (columnIndex < 0 || columnIndex >= row.Cells.Count)
        {
            return;
        }

        DataGridViewCell cell = row.Cells[columnIndex];

        if (!string.Equals(cell.Value as string, text, StringComparison.Ordinal))
        {
            cell.Value = text;
        }
    }

    /// <summary>
    /// v2.7: Farmed time as "Xh Ym" (hours are not wrapped at 24, for example "53h 7m").
    /// </summary>
    private static string FormatFarmedTime(long totalSeconds)
    {
        long seconds = Math.Max(0, totalSeconds);
        long hours = seconds / 3600;
        long minutes = (seconds % 3600) / 60;

        return $"{hours.ToString(CultureInfo.InvariantCulture)}h {minutes.ToString(CultureInfo.InvariantCulture)}m";
    }

    /// <summary>
    /// v2.7: Reset Lifetime Stats: asks first, then clears every account's lifetime stats
    /// (FarmAutomationManager.ResetLifetimeStats, which saves stats.json) and refreshes the grid.
    /// </summary>
    private void btnResetLifetimeStats_Click(object? sender, EventArgs e)
    {
        if (_farmManager == null || IsDisposed || _killing)
        {
            return;
        }

        var confirm = MessageBox.Show(
            "Reset the lifetime stats of every account?\n\n" +
            "Total farmed time, sessions, disconnects and the last error are set back to zero. " +
            "This cannot be undone.",
            "Reset Lifetime Stats", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.Yes)
        {
            return;
        }

        bool saved;
        try
        {
            saved = _farmManager.ResetLifetimeStats();
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Lifetime stats could not be reset: " + ex.Message;
            return;
        }

        RefreshLifetimeStatsGrid();

        lblStatus.Text = saved
            ? "Lifetime stats reset for every account."
            : "Lifetime stats reset, but stats.json could not be saved (it is tried again within a minute).";
    }

    // =====================================================================
    // v2.4: Double-click a dashboard row to bring its client to the front
    // =====================================================================

    private void dgvDashboard_CellDoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= dgvDashboard.Rows.Count || IsDisposed || _killing)
        {
            return;
        }

        string? alias = GetDashboardRowAlias(e.RowIndex);
        if (string.IsNullOrWhiteSpace(alias))
        {
            return;
        }

        try
        {
            lblStatus.Text = _processes.RestoreAndBringToFront(alias)
                ? $"Brought '{alias}' to the front."
                : $"'{alias}' has no running Roblox window to bring to the front.";
        }
        catch (Exception ex)
        {
            lblStatus.Text = $"Could not bring '{alias}' to the front: {ex.Message}";
        }
    }

    /// <summary>
    /// The alias shown in a dashboard row. UpdateDashboard builds one row per saved account in
    /// list order, so the row index maps to _accounts; the Alias cell is the fallback.
    /// </summary>
    private string? GetDashboardRowAlias(int rowIndex)
    {
        if (rowIndex >= 0 && rowIndex < _accounts.Count && dgvDashboard.Rows.Count == _accounts.Count)
        {
            return _accounts[rowIndex].Alias;
        }

        string cellText = dgvDashboard.Rows[rowIndex].Cells[0].Value as string ?? string.Empty;
        const string mainPrefix = "[MAIN] ";

        if (cellText.StartsWith(mainPrefix, StringComparison.Ordinal))
        {
            cellText = cellText.Substring(mainPrefix.Length);
        }

        cellText = cellText.Trim();
        return cellText.Length == 0 ? null : cellText;
    }

    // === Form1.Automation.cs | PART 4 OF 5: END ===
    // === Form1.Automation.cs | PART 5 OF 5: START ===
    // =====================================================================
    // v2.4: Launch Group / Close Group
    // =====================================================================

    /// <summary>
    /// Launches the accounts that match the Group Filter (All, Main, Alts or a Group Tag) with
    /// each account's custom targets. Accounts that are already running are skipped, and so are
    /// quarantined ones. v2.5: launches are spaced a random 15 to 30 seconds apart
    /// (Random.Shared.Next(15000, 30001) ms; a longer Launch Delay setting still wins), every
    /// launch carries the account's persistent BrowserTrackerId (-b), and the batch stops when
    /// the global cooldown starts.
    /// v2.7: the batch does not start, or stops, while system RAM is above 92% (Auto-Throttle
    /// High RAM). With Spread Across Servers on, Public-mode launches go to different healthy
    /// public servers (GetSpreadJobIdsAsync); the rest use a normal public server.
    /// </summary>
    private async void btnLaunchGroup_Click(object? sender, EventArgs e)
    {
        if (_launchRunning || _groupActionRunning || _killing || IsDisposed)
        {
            return;
        }

        if (RobloxLauncher.IsGlobalCooldownActive)
        {
            lblStatus.Text = DescribeGlobalCooldown();
            return;
        }

        if (_farmManager != null && _farmManager.IsRamThrottled)
        {
            lblStatus.Text = "Launch Group on hold: system RAM is above 92% (Auto-Throttle High RAM). Try again when it drops.";
            return;
        }

        if (!TryBuildLaunchTarget(out LaunchTarget baseTarget))
        {
            return;
        }

        List<SavedAccount> group = GetAccountsForGroupFilter(out string description);

        // Snapshot, so edits during the batch cannot affect the loop.
        List<SavedAccount> batch = group
            .Where(a => !_processes.IsAccountRunning(a.Alias) && !_processes.HasPendingLaunch(a.Alias))
            .Select(a => a.Clone())
            .ToList();

        int alreadyRunning = group.Count - batch.Count;

        if (batch.Count == 0)
        {
            lblStatus.Text = group.Count == 0
                ? $"Launch Group: no accounts match the Group Filter ({description})."
                : $"Launch Group: every account in {description} is already running.";
            return;
        }

        int delaySeconds = Math.Max(SafeMinLaunchDelaySeconds, GetLaunchDelaySeconds());
        bool autoMinimize = chkAutoMinimize.Checked;

        _groupActionRunning = true;
        _launchRunning = true;
        SetLaunchButtonsEnabled(false);
        btnLaunchGroup.Enabled = false;
        btnCloseGroup.Enabled = false;

        var failures = new List<string>();
        int launched = 0;
        int skipped = 0;
        bool stopped = false;
        bool ramStopped = false;
        bool cancelled = false;
        string? spreadNote = null;

        try
        {
            await UpdateClientIfMismatchAsync();

            // v2.7: Spread Across Servers: one cached server list per place, before the first launch.
            (Dictionary<long, Queue<string>> JobIds, string? Note) spread = await GetSpreadJobIdsAsync(batch, baseTarget);
            Dictionary<long, Queue<string>> spreadJobIds = spread.JobIds;
            spreadNote = spread.Note;

            for (int i = 0; i < batch.Count; i++)
            {
                if (_launchCts.IsCancellationRequested || _killing || IsDisposed)
                {
                    cancelled = true;
                    break;
                }

                if (RobloxLauncher.IsGlobalCooldownActive)
                {
                    stopped = true;
                    break;
                }

                // v2.7: System RAM Safety Guard.
                if (_farmManager != null && _farmManager.IsRamThrottled)
                {
                    ramStopped = true;
                    break;
                }

                SavedAccount account = batch[i];

                if (_farmManager != null && _farmManager.IsAccountQuarantined(account.Alias))
                {
                    skipped++;
                    failures.Add($"{account.Alias}: {FarmAutomationManager.QuarantinedReasonText}");
                    continue;
                }

                lblStatus.Text = $"Launch Group ({description}): {i + 1} of {batch.Count}: {account.Alias}...";

                try
                {
                    LaunchTarget? target = ResolveAccountTarget(account, baseTarget, out string targetError);

                    if (target == null)
                    {
                        failures.Add($"{account.Alias}: {targetError}");
                        continue;
                    }

                    // v2.7: a different public server for each alt while Spread Across Servers is on.
                    target = ApplySpreadServer(target, spreadJobIds);

                    // v2.5: the persistent tracker ID reaches LaunchClientAsync through the
                    // account overloads.
                    EnsureLaunchTrackerId(account);

                    await LaunchTargetAndTrackAsync(account, target, false, 0, autoMinimize);
                    launched++;
                }
                catch (Exception ex)
                {
                    string message = RobloxLauncher.DescribeLaunchError(ex, out string title);
                    failures.Add($"{account.Alias} ({title}): {message.Split('\n')[0]}");
                }

                if (i < batch.Count - 1)
                {
                    // v2.5: a random 15 to 30 seconds (Random.Shared.Next(15000, 30001) ms).
                    int jitterMs = Random.Shared.Next(GroupLaunchMinJitterMs, GroupLaunchMaxJitterMs + 1);
                    TimeSpan wait = TimeSpan.FromMilliseconds(Math.Max(jitterMs, delaySeconds * 1000L));

                    lblStatus.Text =
                        $"Launch Group ({description}): {i + 1} of {batch.Count} done. " +
                        $"Waiting {wait.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}s before the next account...";

                    try
                    {
                        await Task.Delay(wait, _launchCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        cancelled = true;
                        break;
                    }
                }
            }
        }
        finally
        {
            _launchRunning = false;
            _groupActionRunning = false;

            if (!IsDisposed)
            {
                SetLaunchButtonsEnabled(true);
                btnLaunchGroup.Enabled = true;
                btnCloseGroup.Enabled = true;
            }
        }

        if (cancelled || IsDisposed)
        {
            return;
        }

        string runningNote = alreadyRunning > 0 ? $", {alreadyRunning} already running" : string.Empty;
        string skippedNote = skipped > 0 ? $", {skipped} quarantined" : string.Empty;

        if (stopped)
        {
            lblStatus.Text = $"Launch Group stopped ({description}): {launched} launched before the Global Cooldown started{runningNote}.";
            return;
        }

        if (ramStopped)
        {
            lblStatus.Text = $"Launch Group stopped ({description}): {launched} launched before system RAM went above 92%{runningNote}.";
            return;
        }

        int failed = failures.Count - skipped;
        string spreadText = spreadNote == null ? string.Empty : $" Spread Across Servers: {spreadNote}.";

        lblStatus.Text = failed <= 0
            ? $"Launch Group complete ({description}): {launched} of {batch.Count} launched{runningNote}{skippedNote}.{spreadText}"
            : $"Launch Group finished ({description}): {launched} of {batch.Count} launched, {failed} failed{runningNote}{skippedNote}.{spreadText}";

        if (failures.Count > 0)
        {
            MessageBox.Show(
                $"{launched} of {batch.Count} account(s) launched ({description}).\n\n" +
                "The following account(s) were not launched:\n\n" + string.Join("\n", failures),
                "Launch Group", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>
    /// Closes the running clients of the accounts that match the Group Filter, one at a time.
    /// Each client is marked as closed on purpose (no Auto-Rejoin), asked to close, and
    /// force-killed after 5 seconds if it is still running.
    /// v2.8.3: every account of the group is removed from _desiredRunningAliases (Form1.cs), so
    /// Auto-Rejoin does not bring it back.
    /// </summary>
    private async void btnCloseGroup_Click(object? sender, EventArgs e)
    {
        if (_closingAll || _groupActionRunning || _killing || IsDisposed)
        {
            return;
        }

        List<SavedAccount> group = GetAccountsForGroupFilter(out string description);
        List<string> running = group
            .Where(a => _processes.IsAccountRunning(a.Alias))
            .Select(a => a.Alias)
            .ToList();

        if (running.Count == 0)
        {
            // v2.8.3: closing the group also means its offline accounts (for example ones waiting
            // on a rejoin backoff) are no longer wanted online.
            int forgotten = group.Count(a => ForgetDesiredRunning(a.Alias));

            lblStatus.Text = forgotten > 0
                ? $"Close Group: no running clients in {description}. Auto-Rejoin will no longer bring back {forgotten} offline account(s)."
                : $"Close Group: no running clients in {description}.";
            return;
        }

        var confirm = MessageBox.Show(
            $"Close {running.Count} running Roblox client(s) in {description}?",
            "Close Group", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes)
        {
            return;
        }

        // v2.8.3: the whole group is closed by hand, so Auto-Rejoin must not bring any of it back
        // (running or not). Done before closing, so a rejoin cannot start in between.
        foreach (SavedAccount account in group)
        {
            ForgetDesiredRunning(account.Alias);
        }

        _closingAll = true;
        _groupActionRunning = true;
        btnCloseGroup.Enabled = false;
        btnLaunchGroup.Enabled = false;
        btnCloseAll.Enabled = false;
        btnCloseAllAlts.Enabled = false;
        menuCloseAll.Enabled = false;

        int closed = 0;
        var failures = new List<string>();

        try
        {
            for (int i = 0; i < running.Count; i++)
            {
                if (_killing || IsDisposed)
                {
                    return;
                }

                string alias = running[i];
                lblStatus.Text = $"Close Group ({description}): closing {i + 1} of {running.Count}: {alias}...";

                try
                {
                    if (await _processes.CloseAccountClientGracefullyAsync(alias))
                    {
                        closed++;
                    }
                    else
                    {
                        failures.Add(alias);
                    }
                }
                catch (Exception ex)
                {
                    failures.Add($"{alias}: {ex.Message}");
                }
            }

            if (IsDisposed)
            {
                return;
            }

            lblStatus.Text = failures.Count == 0
                ? $"Close Group ({description}): closed {closed} client(s)."
                : $"Close Group ({description}): closed {closed} client(s), {failures.Count} could not be closed.";

            if (failures.Count > 0)
            {
                MessageBox.Show(
                    "These clients could not be closed:\n\n" + string.Join("\n", failures) + "\n\n" +
                    "If Roblox is running as Administrator, run this manager as Administrator too.",
                    "Close Group", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            _closingAll = false;
            _groupActionRunning = false;

            if (!IsDisposed)
            {
                btnCloseGroup.Enabled = true;
                btnLaunchGroup.Enabled = true;
                btnCloseAll.Enabled = true;
                btnCloseAllAlts.Enabled = true;
                menuCloseAll.Enabled = true;
                RefreshProcessState();
                UpdateRamLabel();
            }
        }
    }

    // =====================================================================
    // v2.7: Spread Across Servers (Launch Group)
    // =====================================================================

    /// <summary>
    /// v2.7: While Spread Across Servers is on, gets different healthy public server JobIds for
    /// the Public-mode launches of this batch: for each PlaceId that two or more accounts would
    /// launch into as a public server (the Launcher's Public mode, or a Custom Place ID), ONE
    /// ServerBrowser.GetDistinctHealthyServersAsync call (cached server list, global cooldown
    /// respected) returns up to that many JobIds. Accounts that get no JobId (not enough healthy
    /// servers, or the list could not be fetched) launch into a normal public server. note says
    /// what could not be spread, or is null. Never throws.
    /// </summary>
    private async Task<(Dictionary<long, Queue<string>> JobIds, string? Note)> GetSpreadJobIdsAsync(
        List<SavedAccount> batch, LaunchTarget baseTarget)
    {
        var jobIds = new Dictionary<long, Queue<string>>();

        if (!_settings.SpreadAcrossServers || batch.Count < 2)
        {
            return (jobIds, null);
        }

        var counts = new Dictionary<long, int>();

        foreach (SavedAccount account in batch)
        {
            if (_farmManager != null && _farmManager.IsAccountQuarantined(account.Alias))
            {
                continue;
            }

            LaunchTarget? target = ResolveAccountTarget(account, baseTarget, out _);

            if (target == null || target.Mode != LaunchMode.Public || target.PlaceId <= 0)
            {
                continue;
            }

            counts[target.PlaceId] = counts.TryGetValue(target.PlaceId, out int count) ? count + 1 : 1;
        }

        var notes = new List<string>();

        foreach (KeyValuePair<long, int> place in counts)
        {
            if (place.Value < 2)
            {
                continue;
            }

            if (_launchCts.IsCancellationRequested || _killing || IsDisposed || RobloxLauncher.IsGlobalCooldownActive)
            {
                break;
            }

            string placeText = place.Key.ToString(CultureInfo.InvariantCulture);
            lblStatus.Text = $"Spread Across Servers: getting public servers for place {placeText}...";

            try
            {
                List<string> found = await ServerBrowser.GetDistinctHealthyServersAsync(
                    place.Key, place.Value, _launchCts.Token);

                if (found.Count > 0)
                {
                    jobIds[place.Key] = new Queue<string>(found);
                }

                if (found.Count < place.Value)
                {
                    notes.Add($"{(place.Value - found.Count).ToString(CultureInfo.InvariantCulture)} alt(s) for place " +
                              $"{placeText} use a normal public server (not enough healthy servers)");
                }
            }
            catch (OperationCanceledException) when (_launchCts.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                notes.Add($"the server list for place {placeText} could not be fetched ({ex.Message.Split('\n')[0]}), " +
                          "so those alts use a normal public server");
            }
        }

        return (jobIds, notes.Count == 0 ? null : string.Join("; ", notes));
    }

    /// <summary>
    /// v2.7: Swaps a public-server target for the next spread JobId of its place, if any is left.
    /// Any other target (private server, JobId, follow) is returned unchanged.
    /// </summary>
    private static LaunchTarget ApplySpreadServer(LaunchTarget target, Dictionary<long, Queue<string>> jobIds)
    {
        if (target.Mode != LaunchMode.Public ||
            !jobIds.TryGetValue(target.PlaceId, out Queue<string>? queue) ||
            queue.Count == 0)
        {
            return target;
        }

        return LaunchTarget.ForJob(target.PlaceId, queue.Dequeue());
    }

    // =====================================================================
    // v2.4: Per-account custom macro
    // =====================================================================

    /// <summary>
    /// Copies txtCustomMacro onto the account. With keepWhenBlank (adding a cookie to an account
    /// that already exists), a blank box keeps the old custom macro, like the other optional
    /// fields; otherwise blank clears it.
    /// </summary>
    private void ApplyCustomMacroFromUi(SavedAccount acc, bool keepWhenBlank = false)
    {
        if (acc == null)
        {
            return;
        }

        string text = txtCustomMacro.Text ?? string.Empty;

        if (text.Trim().Length == 0)
        {
            if (!keepWhenBlank)
            {
                acc.CustomMacroText = string.Empty;
            }

            return;
        }

        acc.CustomMacroText = text.Length > txtCustomMacro.MaxLength
            ? text.Substring(0, txtCustomMacro.MaxLength)
            : text;
    }

    /// <summary>
    /// Shows the account's custom macro in txtCustomMacro, or clears the box for null.
    /// </summary>
    private void LoadCustomMacroIntoUi(SavedAccount? acc)
    {
        string text = acc?.CustomMacroText ?? string.Empty;

        txtCustomMacro.Text = text.Length > txtCustomMacro.MaxLength
            ? text.Substring(0, txtCustomMacro.MaxLength)
            : text;
    }

    /// <summary>
    /// Alias -> CustomMacroText for every saved account with a non-blank custom macro, for the
    /// manual macro broadcast.
    /// </summary>
    private Dictionary<string, string> BuildPerAccountMacroOverrides()
    {
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (SavedAccount account in _accounts)
        {
            if (account == null ||
                string.IsNullOrWhiteSpace(account.Alias) ||
                string.IsNullOrWhiteSpace(account.CustomMacroText))
            {
                continue;
            }

            overrides[account.Alias.Trim()] = account.CustomMacroText;
        }

        return overrides;
    }

    /// <summary>
    /// The manual macro broadcast with per-account custom macros. Without any custom macro it is
    /// the plain v2.2 broadcast. With them, each account's window gets its own macro and the
    /// others get text (when text is blank and Press Enter is off, they get nothing).
    /// Throws ArgumentException like MacroBroadcaster for an empty or invalid macro.
    /// </summary>
    private async Task<MacroResult> BroadcastManualMacroAsync(string text, bool pressEnter, int delayMs,
        ISet<int>? exclude, Func<bool> shouldAbort)
    {
        Dictionary<string, string> overrides = BuildPerAccountMacroOverrides();

        if (overrides.Count == 0)
        {
            return await MacroBroadcaster.BroadcastKeySequenceAsync(text, pressEnter, delayMs, exclude, shouldAbort);
        }

        return await MacroBroadcaster.BroadcastKeySequenceAsync(
            text ?? string.Empty, pressEnter, delayMs, exclude, shouldAbort, overrides, _processes.GetAliasForPid);
    }

    // =====================================================================
    // Dashboard and macro text
    // =====================================================================

    /// <summary>
    /// The text for the dashboard's "Last Note / Reason" column.
    /// v2.6: the account's state comes first, in this order, followed by its last disconnect
    /// reason when there is one that the state does not already say:
    /// "Cookie Quarantined (Re-login)", "Rotating...", "Coffee Break (Xm left)" or
    /// "Scheduled Sleep". For example "Rotating... | Error 277 (Lost Connection)". With no state
    /// it is the last disconnect reason alone, or "-".
    /// v2.8: "Human Check (Action Needed)" comes before every other state while
    /// status.NeedsHumanVerification is true.
    /// </summary>
    private static string GetDisconnectReasonText(AccountLiveStatus status)
    {
        if (status == null)
        {
            return "-";
        }

        string reason = (status.LastDisconnectReason ?? string.Empty).Trim();

        // FarmAutomationManager writes its long quarantine text into the reason; it is shown
        // as the state instead, so it is never repeated.
        if (string.Equals(reason, FarmAutomationManager.QuarantinedReasonText, StringComparison.Ordinal))
        {
            reason = string.Empty;
        }

        string? state = null;

        if (status.NeedsHumanVerification)
        {
            state = DashboardHumanCheckText;
        }
        else if (status.IsCookieQuarantined)
        {
            state = DashboardQuarantinedText;
        }
        else if (status.IsRotating)
        {
            state = DashboardRotatingText;
        }
        else if (reason.StartsWith(FarmAutomationManager.CoffeeBreakText, StringComparison.Ordinal))
        {
            // "Coffee Break (Xm left)" from FarmAutomationManager, minutes included.
            state = reason;
            reason = string.Empty;
        }
        else if (string.Equals(reason, FarmAutomationManager.ScheduledSleepText, StringComparison.Ordinal))
        {
            state = FarmAutomationManager.ScheduledSleepText;
            reason = string.Empty;
        }

        if (state == null)
        {
            return reason.Length == 0 ? "-" : reason;
        }

        return reason.Length == 0 ? state : $"{state} | {reason}";
    }

    /// <summary>
    /// The status text for a manual macro that reached no window.
    /// </summary>
    private static string DescribeEmptyMacroResult(MacroResult result)
    {
        if (result.SkippedBusy)
        {
            return MacroBusyText;
        }

        if (result.SkippedBooting > 0)
        {
            return $"Macro: skipped {result.SkippedBooting} window(s) that are still loading. Try again in a few seconds.";
        }

        return "Macro: no Roblox windows found.";
    }
}
// === Form1.Automation.cs | PART 5 OF 5: END ===