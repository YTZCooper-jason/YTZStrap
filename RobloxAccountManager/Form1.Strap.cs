// === PART 1 OF 5: START ===
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>
/// Phase 1 (Strap Launcher) settings, saved to StrapData\strap_settings.json next to the
/// executable. Kept apart from settings.json so the existing AppSettings model is unchanged.
/// </summary>
public sealed class StrapSettings
{
    public const string FileName = "strap_settings.json";

    // Engine & FastFlags
    public string ProfileOverride { get; set; } = nameof(FlagProfileOverride.Auto);
    public bool WatchdogEnabled { get; set; } = true;
    public bool StrictAllowlist { get; set; } = true;
    public bool SyncNativeFpsCap { get; set; } = true;
    public int WatchIntervalSeconds { get; set; } = 7;

    // Performance & System
    public bool TunerEnabled { get; set; } = true;
    public string MainPriority { get; set; } = "High";
    public bool DisableMainPowerThrottling { get; set; } = true;
    public bool AltIdlePriority { get; set; } = false;
    public bool ReserveCores { get; set; } = false;
    public int ReservedCoreCount { get; set; } = 2;
    public bool PeriodicTrim { get; set; } = true;
    public int TrimIntervalSeconds { get; set; } = 60;

    // Automation & Watchdog
    public bool StaleLogWatchdog { get; set; } = true;
    public bool ClientWatchdog { get; set; } = true;

    // Appearance & Behavior
    public int AccentArgb { get; set; } = StrapPalette.DefaultAccent.ToArgb();
    public bool CompactRows { get; set; } = false;
    public bool RememberSection { get; set; } = true;
    public int LastSection { get; set; } = 0;

    // Phase 2: bootstrapper. Phase2Bootstrapper = roblox-player: protocol registration (the name
    // is kept so existing strap_settings.json files load unchanged).
    public bool Phase2Bootstrapper { get; set; } = false;
    public bool BootstrapSplash { get; set; } = true;

    // Phase 2: Mods & Textures
    public bool ModsEnabled { get; set; } = true;
    public bool PotatoStripperEnabled { get; set; } = false;


    // Phase 3: Discord Rich Presence (the Phase2RichPresence name is kept for existing files)
    public bool Phase2RichPresence { get; set; } = false;
    public string DiscordClientId { get; set; } = string.Empty;
    public string DiscordPrimaryAlias { get; set; } = string.Empty;

    // Off by default: Discord never gets a city, country or server region unless this is on.
    public bool DiscordShowRegion { get; set; } = false;

    // Phase 3: server tracker
    public bool OnlineRegionLookup { get; set; } = true;

    // Phase 6: mute every Roblox client except Main and the one in focus (off by default).
    public bool AutoMuteBackgroundAlts { get; set; } = false;

    // Phase 7: "Solo" (Solo Strap) or "MultiAlt" (Multi-Alt Manager). Empty until first decided:
    // then Solo when 0 or 1 account is saved, otherwise Multi-Alt.
    public string AppMode { get; set; } = string.Empty;

    // Phase 7: Solo Home choices. Empty alias = the default Roblox client (no account cookie);
    // place 0 = the Roblox app home.
    public string SoloAccountAlias { get; set; } = string.Empty;
    public bool SoloAccountChosen { get; set; } = false;
    public long SoloPlaceId { get; set; } = 0;

    // Phase 8: Anti-AFK & key-tap macro loop (the loop itself always starts stopped).
    public string MacroAction { get; set; } = nameof(AfkAction.Jump);
    public string MacroTarget { get; set; } = nameof(AfkTarget.All);
    public string MacroCustomKey { get; set; } = "E";
    public int MacroIntervalSeconds { get; set; } = 300;
    public int MacroJitterSeconds { get; set; } = 30;

    // Phase 8: rich webhook alerts (the URL and the master switch stay in settings.json).
    public bool WebhookOnDisconnect { get; set; } = true;
    public bool WebhookOnRecovered { get; set; } = true;
    public bool WebhookOnGroupLaunch { get; set; } = true;

    // Phase 8: Streamer Privacy Mode (masks usernames, hides JobIds and server IPs in the UI).
    public bool StreamerPrivacy { get; set; } = false;

    // Phase 9: Custom Skybox (a built-in preset or an imported pack name; Vanilla = untouched).
    public string SelectedSkybox { get; set; } = SkyboxManager.VanillaPreset;

    // Phase 9: Scheduled Memory-Leak Refresh (Auto-Cycle). Off by default.
    public bool AutoCycleEnabled { get; set; } = false;
    public int AutoCycleMinutes { get; set; } = 240;
    public int AutoCycleStaggerSeconds { get; set; } = 15;

    // Phase 10 (YTZ Gold). AccentExplicit is set once the user picks a color design, so an
    // untouched Phase 9 default (Emerald) can migrate to YTZ Gold without overriding a choice.
    public bool AccentExplicit { get; set; } = false;
    public bool BrandRobloxWindow { get; set; } = true;
    public bool ClientThemeSync { get; set; } = true;

    public bool FirstRunDone { get; set; } = false;

    // v1.3: GitHub Releases updater (About > Updates & Install). v1.5: UpdateRepository is the
    // "owner/repo" slug, YTZCooper-jason/YTZStrap by default (an empty value from an older
    // settings file means the same). SkippedUpdateVersion hides one release from the startup
    // check ("Skip This Version").
    public string UpdateRepository { get; set; } = UpdateManager.DefaultGitHubRepo;
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public string SkippedUpdateVersion { get; set; } = string.Empty;

    // v1.4: Live Session HUD overlay (F9) and the Smart Server Hopper / Region Sniper.
    public bool HudEnabled { get; set; }
    public string HudCorner { get; set; } = "Top Right";
    public string SnipeRegion { get; set; } = "Oceania (AU / Sydney)";

    // v1.6: Smart Server Sniper filters, Clear Hop History, and the What's New dialog.
    // LastSeenVersion is the InformationalVersion whose "What's New" was dismissed; empty in an
    // older settings file, which counts as an upgrade from an earlier version.
    public int SniperMinPlayers { get; set; }
    public int SniperMaxPlayers { get; set; }
    public string SniperRegion { get; set; } = SniperFilters.AnyRegion;
    public bool SniperExcludeVisited { get; set; } = true;
    public DateTime HopHistoryClearedUtc { get; set; } = DateTime.MinValue;
    public string LastSeenVersion { get; set; } = string.Empty;

    // v2.0: Solo Game Boost, the HUD's opacity / scale, the Presets tab, auto-tiling after a group launch.
    public bool SoloGameBoost { get; set; } = true;
    public int HudOpacity { get; set; } = 90;
    public string HudScale { get; set; } = "Standard";
    public string ActivePreset { get; set; } = string.Empty;
    public bool AutoTileAfterGroupLaunch { get; set; } = false;

    // v2.4: Repair Wizard "Automatically Repair Safe Issues" (Auto Heal). Off until the user turns it on.
    public bool AutoHealSafeIssues { get; set; } = false;

    // v2.5: Scheduled Maintenance (driven by the Auto Heal heartbeat). Off until the user picks a schedule.
    public string MaintenanceSchedule { get; set; } = "Disabled";
    public int MaintenanceTasks { get; set; } = (int)RobloxAccountManager.MaintenanceTasks.Default;
    public DateTime? MaintenanceLastRunUtc { get; set; }
    public List<MaintenanceRunRecord> MaintenanceLog { get; set; } = new();

    // v2.7: Gaming Performance profiles and the last before / after verification.
    public string GamingProfile { get; set; } = nameof(GamingProfileId.Balanced);
    public List<string> GamingCustomTweaks { get; set; } = GamingProfiles.CustomDefault.Select(t => t.ToString()).ToList();
    public GamingVerificationRecord? LastGamingVerification { get; set; }

    // v2.8: every measured change (profiles, Windows Optimization, one-click fixes, GPU changes), newest first.
    public List<GamingVerificationRecord> GamingVerificationHistory { get; set; } = new();

    // v2.8: show the before / after result in a window after each change (the result is always recorded).
    public bool ShowVerificationResults { get; set; } = true;

    // v2.8: "Enhanced" (YTZStrap's isolated client, the default) or "Standard" (Roblox's own client and launch flow).
    // v2.9: "Enhanced", "PlayerBeta" (the stock RobloxPlayerBeta.exe, started directly: what the v2.8
    // "Standard" did, so that value migrates here) or "StandardLauncher" (Roblox's own launcher workflow).
    // A version that does not know a value uses its Enhanced default.
    public string LaunchMethod { get; set; } = RobloxAccountManager.LaunchMethods.Enhanced;

    // v2.9: set once when a v2.8 value was migrated (shown on the Launch Method page); empty otherwise.
    public string LaunchMethodMigratedFrom { get; set; } = string.Empty;

    // v2.9 Compatibility Fallback: when a Standard Roblox Launch was last seen running as RobloxPlayerBeta.exe.
    public DateTime? StandardLaunchVerifiedUtc { get; set; }

    // v3.0 launch validation: when the launch method was last chosen (UTC). Only launches since then
    // count for the Launch Method Mismatch check. MinValue: never changed in v3.0 (every launch counts).
    public DateTime LaunchMethodChangedUtc { get; set; } = DateTime.MinValue;

    // v3.0 RobloxPlayerBeta Launch Mode: "Compatibility" (default: the client runs exactly as Roblox
    // started it) or "CompatibilityTuning" (tuning kept). Unknown values read as Compatibility.
    public string PlayerBetaLaunchMode { get; set; } = RobloxAccountManager.LaunchMethods.ModeCompatibility;

    // v3.0 Privacy Mode: one switch; the settings it turned off, restored exactly when it is turned off.
    public bool PrivacyModeOn { get; set; }
    public PrivacyModeRestorePoint? PrivacyModeRestore { get; set; }

    // v3.0: the first-run Transparency Wizard was shown (or skipped).
    public bool TransparencyWizardShown { get; set; }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>
    /// Phase 10: an untouched Phase 9 default (Emerald, never picked by the user) becomes YTZ
    /// Gold. A color the user chose (AccentExplicit) or any custom color is kept. True when changed.
    /// </summary>
    public bool MigrateAccentToYtzGold()
    {
        if (AccentExplicit || AccentArgb != StrapPalette.LegacyDefaultAccent.ToArgb()) return false;
        AccentArgb = StrapPalette.DefaultAccent.ToArgb();
        return true;
    }

    /// <summary>
    /// v2.6: set when strap_settings.json could not be read. Defaults are used, and the damaged
    /// file is kept beside it (strap_settings.json.damaged) so nothing is silently lost. Not saved.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? RecoveryNote { get; private set; }

    public static StrapSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new StrapSettings();
            StrapSettings? loaded = JsonSerializer.Deserialize<StrapSettings>(File.ReadAllText(path, Encoding.UTF8), Options);
            if (loaded != null)
            {
                loaded.Validate();
                return loaded;
            }
        }
        catch
        {
            // Damaged: handled below.
        }

        var fresh = new StrapSettings();
        try
        {
            File.Copy(path, path + ".damaged", overwrite: true);
            fresh.RecoveryNote = "Your " + AppBrand.Name + " settings file could not be read, so the defaults are in use. A copy was kept as " + FileName + ".damaged.";
        }
        catch
        {
            fresh.RecoveryNote = "Your " + AppBrand.Name + " settings file could not be read, so the defaults are in use.";
        }

        return fresh;
    }

    /// <summary>
    /// v2.6: repairs values a hand-edited or older file can hold: null text and lists come back as
    /// their defaults, and the maintenance schedule, tasks, last run and log are made valid.
    /// </summary>
    public void Validate()
    {
        var defaults = new StrapSettings();
        foreach (System.Reflection.PropertyInfo p in typeof(StrapSettings).GetProperties())
        {
            if (!p.CanRead || !p.CanWrite || p.GetSetMethod() == null || p.GetIndexParameters().Length > 0) continue;
            if (p.PropertyType.IsValueType) continue;
            if (p.GetValue(this) == null && p.GetValue(defaults) is object fallback) p.SetValue(this, fallback);
        }

        MaintenanceSchedule = MaintenanceScheduler.Parse(MaintenanceSchedule).ToString();
        MaintenanceTasks &= (int)(RobloxAccountManager.MaintenanceTasks.HealthScan | RobloxAccountManager.MaintenanceTasks.DiagnosticsRefresh |
                                  RobloxAccountManager.MaintenanceTasks.SafeRepairs | RobloxAccountManager.MaintenanceTasks.ReportGeneration);
        if (MaintenanceLastRunUtc is DateTime last && last > DateTime.UtcNow.AddDays(1)) MaintenanceLastRunUtc = null; // a clock or file error
        MaintenanceLog = MaintenanceLog.Where(r => r != null).OrderByDescending(r => r.AtUtc).Take(MaintenanceScheduler.MaxLog).ToList();

        // v2.7
        GamingProfile = GamingProfiles.Parse(GamingProfile).ToString();
        GamingCustomTweaks = GamingProfiles.ParseTweaks(GamingCustomTweaks).Select(t => t.ToString()).ToList();
        if (LastGamingVerification is { } v && (v.AtUtc == default || v.AtUtc > DateTime.UtcNow.AddDays(1))) LastGamingVerification = null;

        // v2.8: the v2.7 record seeds the history once; damaged entries are dropped.
        GamingVerificationHistory = GamingVerificationHistory
            .Where(r => r != null && r.AtUtc != default && r.AtUtc <= DateTime.UtcNow.AddDays(1))
            .ToList();
        if (GamingVerificationHistory.Count == 0 && LastGamingVerification != null) GamingVerificationHistory.Add(LastGamingVerification);
        foreach (GamingVerificationRecord r in GamingVerificationHistory)
        {
            r.Kind = string.IsNullOrWhiteSpace(r.Kind) ? GamingVerificationRecord.KindProfile : r.Kind;
            r.FixId ??= string.Empty;
            r.Profile ??= string.Empty;
        }

        GamingVerificationHistory = GamingVerificationHistory.OrderByDescending(r => r.AtUtc).Take(GamingVerificationRecord.HistoryCapacity).ToList();
        // v2.9: the v2.8 "Standard" started the stock RobloxPlayerBeta.exe directly: the PlayerBeta method now.
        if (RobloxAccountManager.LaunchMethods.IsLegacyValue(LaunchMethod) && LaunchMethodMigratedFrom.Length == 0)
        {
            LaunchMethodMigratedFrom = "v2.8 Standard Roblox Launch (same behavior, now RobloxPlayerBeta Launch)";
        }

        LaunchMethod = RobloxAccountManager.LaunchMethods.Parse(LaunchMethod);
        if (StandardLaunchVerifiedUtc is DateTime verified && verified > DateTime.UtcNow.AddDays(1)) StandardLaunchVerifiedUtc = null;
    }

    public bool Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? AppContext.BaseDirectory);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Options), new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>
/// Phase 1 (Strap Launcher): the dark sidebar shell around the existing UI.
///
/// How it stays 100% compatible with Form1.cs / Form1.Automation.cs / Form1.CookieFetcher.cs:
/// - tabMain, every TabPage and every control keep their names, parents and event handlers.
///   tabMain is moved into a clipping host panel with its tab strip hidden, and the sidebar
///   simply sets tabMain.SelectedTab. Code such as tabMain.SelectedTab = tabLauncher and the
///   SelectedIndexChanged handlers (dashboard, automation stats, cookie fetcher) keep working,
///   and the sidebar follows them.
/// - The new pages (Engine & FastFlags, Performance & System, Rejoin & Watchdog, Appearance &
///   Behavior) are extra TabPages in tabMain. Settings that already exist (Auto-Rejoin, Dark
///   Mode, Minimize to Tray) are mirrored: the mirror sets the original checkbox, whose own
///   handler saves settings.json as before.
/// - Built in OnLoad before Form1_Load runs; engines start after it. Form1.cs, the Designer and
///   ProcessHelper are not edited.
/// </summary>
public partial class Form1
{
    // ---------- Layout constants (96 DPI) ----------

    private const int StrapSidebarWidth = 216; // v3.0: fits "Security & Transparency"
    private const int StrapHeaderHeight = 56;
    private const int StrapFooterHeight = 114;
    private const int StrapNavTop = 134; // Phase 7: below the Solo / Multi-Alt switcher and the profile pill.
    private const int StrapNavHeight = 36; // v3.0: twelve sections in the height of eleven

    // ---------- Engines ----------

    private FlagWatchdogEngine? _strapEngine;
    private ProcessTuner? _strapTuner;
    private StrapSettings _strapSettings = new();
    private string _strapSettingsPath = string.Empty;
    private System.Windows.Forms.Timer? _strapUiTimer;
    private int _strapTickCount;
    private bool _strapBuilt;
    private bool _strapLoadingUi;
    private bool _strapSyncingMirrors;
    private bool _strapSyncingNav;
    private bool _strapLoadingJson;
    private bool _strapJsonDirty;
    private int _strapEditingIndex;
    private bool _strapBatchHint;
    private DateTime _strapBatchHintUtc = DateTime.MinValue;
    private ToolTip? _strapTips;

    // ---------- Shell ----------

    private Panel pnlStrapSidebar = null!;
    private Panel pnlStrapContent = null!;
    private Panel pnlStrapHeader = null!;
    private Panel pnlStrapPageHost = null!;
    private Panel pnlStrapFooter = null!;
    private StrapLogo picStrapLogo = null!;
    private Label lblStrapAppTitle = null!;
    private Label lblStrapAppSub = null!;
    private StrapPill pillStrapMode = null!;
    private Label lblStrapPageTitle = null!;
    private Label lblStrapPageSub = null!;
    private StrapSegmented segStrapSubNav = null!;
    private Label lblStrapFootClients = null!;
    private Label lblStrapFootRam = null!;
    private Label lblStrapFootWatchdog = null!;
    private Label lblStrapFootSession = null!;
    private readonly List<StrapNavButton> _strapNavButtons = new();
    private readonly List<StrapSection> _strapSections = new();
    private int _strapActiveSection = -1;

    private sealed class StrapSection
    {
        public StrapSection(string title, string subtitle, string glyph)
        {
            Title = title;
            Subtitle = subtitle;
            Glyph = glyph;
        }

        public string Title { get; }
        public string Subtitle { get; set; } // v1.1: the plain-English pass rewrites it
        public string Glyph { get; }

        /// <summary>Phase 2: shown at the bottom of the sidebar, above the footer (About).</summary>
        public bool PinBottom { get; init; }

        /// <summary>Phase 7: the app modes this section's sidebar button is shown in.</summary>
        public StrapAppModes Modes { get; set; } = StrapAppModes.Both;

        /// <summary>Phase 7: position in the Solo Strap sidebar (lower first).</summary>
        public int SoloOrder { get; set; }

        /// <summary>v2.1: position in the Multi-Alt sidebar (null: the section index x 10).</summary>
        public int? MultiOrder { get; set; }

        public List<(string Label, TabPage Page)> Pages { get; } = new();
        public int LastSubIndex { get; set; }
    }

    // ---------- New pages ----------

    private TabPage tabStrapEngine = null!;
    private TabPage tabStrapPerformance = null!;
    private TabPage tabStrapWatchdog = null!;
    private TabPage tabStrapAppearance = null!;

    // Engine & FastFlags
    private StrapSegmented segStrapProfileMode = null!;
    private NumericUpDown nudStrapMainFps = null!;
    private NumericUpDown nudStrapMultiFps = null!;
    private CheckBox chkStrapWatchdog = null!;
    private CheckBox chkStrapStrict = null!;
    private CheckBox chkStrapNativeFps = null!;
    private Label lblStrapEngVersion = null!;
    private Label lblStrapEngLastSync = null!;
    private Label lblStrapEngProfile = null!;
    private Label lblStrapEngFlags = null!;
    private StrapPill pillStrapHealth = null!;
    private Label lblStrapEngNote = null!;
    private ComboBox cmbStrapEditProfile = null!;
    private NumericUpDown nudStrapWatchInterval = null!;
    private TextBox txtStrapFlagsJson = null!;
    private StrapButton btnStrapValidateApply = null!;
    private StrapButton btnStrapReloadProfile = null!;
    private StrapButton btnStrapResetProfile = null!;
    private StrapButton btnStrapOpenFolder = null!;
    private Label lblStrapValidation = null!;

    // Performance & System
    private StrapStatTile tileStrapClients = null!;
    private StrapStatTile tileStrapRamUsed = null!;
    private StrapStatTile tileStrapRamSaved = null!;
    private StrapStatTile tileStrapMode = null!;
    private StrapStatTile tileStrapWatchdog = null!;
    private CheckBox chkStrapTuner = null!;
    private ComboBox cmbStrapMainPriority = null!;
    private CheckBox chkStrapMainNoThrottle = null!;
    private ComboBox cmbStrapAltPriority = null!;
    private CheckBox chkStrapReserveCores = null!;
    private NumericUpDown nudStrapReservedCores = null!;
    private Label lblStrapCoreInfo = null!;
    private CheckBox chkStrapPeriodicTrim = null!;
    private NumericUpDown nudStrapTrimInterval = null!;
    private StrapButton btnStrapTrimNow = null!;
    private StrapButton btnStrapRestoreProcesses = null!;
    private Label lblStrapEcoNote = null!;
    private Label lblStrapTunerNote = null!;
    private DataGridView dgvStrapClients = null!;

    // Automation & Watchdog
    private CheckBox chkStrapAutoRejoin = null!;
    private Label lblStrapDesired = null!;
    private CheckBox chkStrapClientWatchdog = null!;
    private CheckBox chkStrapStaleLog = null!;
    private StrapButton btnStrapOpenAutomation = null!;
    private StrapButton btnStrapOpenSchedules = null!;

    // Appearance & Behavior
    private CheckBox chkStrapDark = null!;
    private readonly List<StrapSwatch> _strapSwatches = new();
    private StrapButton btnStrapCustomAccent = null!;
    private StrapSegmented segStrapDensity = null!;
    private CheckBox chkStrapTray = null!;
    private CheckBox chkStrapRememberSection = null!;
    private CheckBox chkStrapP2Bootstrapper = null!;
    private CheckBox chkStrapP2RichPresence = null!;
    private CheckBox chkStrapBootSplash = null!;
    private Label lblStrapProtocolState = null!;

    // Phase 2: Mods & Textures
    private AssetModManager? _strapMods;
    private bool _strapModsBusy;
    private TabPage tabStrapMods = null!;
    private CheckBox chkStrapModsEnabled = null!;
    private CheckBox chkStrapPotato = null!;
    private StrapPill pillStrapModsProfile = null!;
    private Label lblStrapModsVersion = null!;
    private Label lblStrapModsFiles = null!;
    private Label lblStrapPotatoInfo = null!;
    private Label lblStrapBackupInfo = null!;
    private Label lblStrapModsNote = null!;
    private StrapButton btnStrapOpenMods = null!;
    private StrapButton btnStrapOpenPotato = null!;
    private StrapButton btnStrapGeneratePotato = null!;
    private StrapButton btnStrapApplyPotato = null!;
    private StrapButton btnStrapApplyMods = null!;
    private StrapButton btnStrapRestoreVanilla = null!;
    private StrapButton btnStrapOpenBackup = null!;

    // Phase 2: About
    private TabPage tabStrapAbout = null!;
    private Label lblStrapAboutRoblox = null!;
    private Label lblStrapAboutProtocol = null!;

    // Phase 10: the 10 curated color designs (YTZ Gold first: the default).
    private static readonly Color[] StrapAccentPresets = StrapPalette.AccentThemes.Select(t => t.Primary).ToArray();
    private Label lblStrapAccentName = null!;
    private StrapButton btnStrapResetAccent = null!;

    private int S(int value) => (int)Math.Round(value * (DeviceDpi / 96f));

    // =====================================================================
    // Lifecycle
    // =====================================================================

    /// <summary>
    /// Builds the shell before Form1_Load (raised by base.OnLoad) and starts the engines after
    /// it, when accounts and settings are loaded. A failure in the shell never blocks the app:
    /// the classic tab layout is restored instead.
    /// </summary>
    protected override void OnLoad(EventArgs e)
    {
        DoubleBuffered = true;

        try
        {
            BuildStrapShell();
        }
        catch (Exception ex)
        {
            StrapFallbackToClassicLayout();
            Debug.WriteLine("Strap shell failed: " + ex);
        }

        base.OnLoad(e);

        if (!_strapBuilt) return;

        // Phase 5: Form1_Load changed captions and settings; lay every page out once more.
        ArrangeYtzAllPages();

        try
        {
            StartStrapEngines();
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Strap engines could not start: " + ex.Message;
        }
    }

    private void StrapFallbackToClassicLayout()
    {
        try
        {
            if (tabMain.Parent != this)
            {
                tabMain.Parent?.Controls.Remove(tabMain);
                Controls.Add(tabMain);
            }

            tabMain.Dock = DockStyle.Fill;
            tabMain.SizeMode = TabSizeMode.Normal;
            tabMain.BringToFront();
            statusStrip.SendToBack();
        }
        catch
        {
            // Nothing more to do.
        }

        _strapBuilt = false;
    }

    private void StrapForm_FormClosed(object? sender, FormClosedEventArgs e)
    {
        try
        {
            _strapUiTimer?.Stop();
            SaveStrapSettings();
            StopYtzPhase6(); // Unmutes the alts Auto-Mute muted.
            StopYtzPhase8(); // Stops the Anti-AFK loop, releases F8.
            StopYtzPhase9(); // Stops a running Auto-Cycle, unhooks the skybox.
            StopYtzV14();    // v1.4: closes the HUD, releases F9, unhooks the loading screen.
            StopYtzV16();    // v1.6: unhooks fonts / crosshair, stops routines.
            StopYtzPhase10(); // Puts Roblox window titles/icons back, unhooks the client theme.
            _strapEngine?.Dispose();
            _strapTuner?.Dispose();
            _strapMods?.Dispose();
            _strapDiscord?.Dispose(); // Clears the presence.
            _strapServerTracker?.Dispose();
        }
        catch
        {
            // Closing must never be blocked.
        }
    }

    // =====================================================================
    // Shell construction
    // =====================================================================

    private void BuildStrapShell()
    {
        SuspendLayout();

        // The classic layout gave each page tabMain's display area (about 992x636 at 96 DPI).
        // SizeStrapWindowToContent keeps at least that area for every page under the header.
        Size classicPageSize = tabMain.DisplayRectangle.Size;

        _strapTips = new ToolTip(components) { AutoPopDelay = 12000, InitialDelay = 400, ReshowDelay = 150 };

        // ---- Sidebar ----
        pnlStrapSidebar = new Panel
        {
            Name = "pnlStrapSidebar",
            Dock = DockStyle.Left,
            Width = S(StrapSidebarWidth),
            BackColor = StrapPalette.Surface
        };
        StrapUi.EnableDoubleBuffering(pnlStrapSidebar);
        pnlStrapSidebar.Paint += (_, pe) =>
        {
            using var pen = new Pen(StrapPalette.Border, 1f);
            pe.Graphics.DrawLine(pen, pnlStrapSidebar.Width - 1, 0, pnlStrapSidebar.Width - 1, pnlStrapSidebar.Height);
        };

        picStrapLogo = new StrapLogo { Location = new Point(S(16), S(18)), Size = new Size(S(34), S(34)) };
        lblStrapAppTitle = new Label
        {
            Text = AppBrand.Name.ToUpperInvariant(), // v1.1: "YTZSTRAP"
            Font = StrapFonts.AppTitle,
            ForeColor = StrapPalette.Text,
            Location = new Point(S(58), S(15)),
            Size = new Size(S(146), S(22)),
            AutoEllipsis = true,
            Tag = "text"
        };
        lblStrapAppSub = new Label
        {
            Text = AppBrand.Credit,
            Font = StrapFonts.Small,
            ForeColor = StrapPalette.Muted,
            Location = new Point(S(58), S(37)),
            Size = new Size(S(146), S(16)),
            AutoEllipsis = true,
            Tag = "muted"
        };
        // Phase 7: the app mode switcher, right under the logo.
        segStrapAppMode = new StrapSegmented
        {
            Name = "segStrapAppMode",
            Location = new Point(S(12), S(62)),
            Size = new Size(S(StrapSidebarWidth - 24), S(32))
        };
        segStrapAppMode.SetItems(new[] { "Solo Strap", "Multi-Alt" }, 1);
        segStrapAppMode.SelectedIndexChanged += SegStrapAppMode_SelectedIndexChanged;
        _strapTips.SetToolTip(segStrapAppMode,
            "Solo Strap: a clean single-account launcher (Main profile and Mods locked on).\n" +
            "Multi-Alt Manager: every multi-account tool. Switching never removes accounts or settings.");

        pillStrapMode = new StrapPill { Location = new Point(S(16), S(102)), Height = S(22) };
        pillStrapMode.SetState("MAIN BOOST", StrapPalette.Emerald);

        pnlStrapSidebar.Controls.Add(picStrapLogo);
        pnlStrapSidebar.Controls.Add(lblStrapAppTitle);
        pnlStrapSidebar.Controls.Add(lblStrapAppSub);
        pnlStrapSidebar.Controls.Add(segStrapAppMode);
        pnlStrapSidebar.Controls.Add(pillStrapMode);

        // Footer.
        pnlStrapFooter = new Panel
        {
            Name = "pnlStrapFooter",
            Dock = DockStyle.Bottom,
            Height = S(StrapFooterHeight),
            BackColor = StrapPalette.Surface
        };
        pnlStrapFooter.Paint += (_, pe) =>
        {
            using var pen = new Pen(StrapPalette.Border, 1f);
            pe.Graphics.DrawLine(pen, S(12), 0, pnlStrapFooter.Width - S(12), 0);
            pe.Graphics.DrawLine(pen, pnlStrapFooter.Width - 1, 0, pnlStrapFooter.Width - 1, pnlStrapFooter.Height);
        };

        lblStrapFootClients = NewStrapLabel("● 0 Roblox clients", S(16), S(12), S(140), muted: false, StrapFonts.BodySemibold);
        // v1.1: the short app version ("v1.1") in the footer's top-right corner.
        Label footVersion = NewStrapLabel(AppBrand.DisplayVersion, S(StrapSidebarWidth - 60), S(13), S(44), muted: true, StrapFonts.Small);
        footVersion.TextAlign = ContentAlignment.TopRight;
        _strapTips.SetToolTip(footVersion, AppBrand.WindowTitle + "  ·  " + AppBrand.Credit);
        pnlStrapFooter.Controls.Add(footVersion);
        lblStrapFootRam = NewStrapLabel("RAM 0 MB", S(16), S(36), S(184), muted: true, StrapFonts.Small);
        lblStrapFootWatchdog = NewStrapLabel("Watchdog starting…", S(16), S(58), S(184), muted: true, StrapFonts.Small);
        lblStrapFootClients.Tag = "dynamic";
        lblStrapFootWatchdog.Tag = "dynamic";
        lblStrapFootSession = NewStrapLabel("No live session", S(16), S(80), S(184), muted: true, StrapFonts.Small);
        lblStrapFootSession.Tag = "dynamic";
        pnlStrapFooter.Controls.Add(lblStrapFootSession);
        pnlStrapFooter.Controls.Add(lblStrapFootClients);
        pnlStrapFooter.Controls.Add(lblStrapFootRam);
        pnlStrapFooter.Controls.Add(lblStrapFootWatchdog);
        pnlStrapSidebar.Controls.Add(pnlStrapFooter);

        // ---- Content (header + page host) ----
        pnlStrapContent = new Panel { Name = "pnlStrapContent", Dock = DockStyle.Fill, BackColor = StrapPalette.Base };
        pnlStrapHeader = new Panel { Name = "pnlStrapHeader", Dock = DockStyle.Top, Height = S(StrapHeaderHeight), BackColor = StrapPalette.Base };
        StrapUi.EnableDoubleBuffering(pnlStrapHeader);
        pnlStrapHeader.Paint += (_, pe) =>
        {
            using var pen = new Pen(StrapPalette.Border, 1f);
            pe.Graphics.DrawLine(pen, 0, pnlStrapHeader.Height - 1, pnlStrapHeader.Width, pnlStrapHeader.Height - 1);
        };

        lblStrapPageTitle = new Label
        {
            Font = StrapFonts.PageTitle,
            ForeColor = StrapPalette.Text,
            Location = new Point(S(22), S(6)),
            Size = new Size(S(420), S(28)),
            AutoEllipsis = true,
            UseMnemonic = false, // "Mods & Textures", not "Mods  Textures".
            Tag = "text"
        };
        lblStrapPageSub = new Label
        {
            Font = StrapFonts.Small,
            ForeColor = StrapPalette.Muted,
            Location = new Point(S(23), S(33)),
            Size = new Size(S(420), S(18)),
            AutoEllipsis = true,
            UseMnemonic = false,
            Tag = "muted"
        };
        segStrapSubNav = new StrapSegmented { Height = S(32), Top = S(12) };
        segStrapSubNav.SelectedIndexChanged += SegStrapSubNav_SelectedIndexChanged;

        pnlStrapHeader.Controls.Add(lblStrapPageTitle);
        pnlStrapHeader.Controls.Add(lblStrapPageSub);
        pnlStrapHeader.Controls.Add(segStrapSubNav);
        pnlStrapHeader.Resize += (_, _) => LayoutStrapHeader();

        pnlStrapPageHost = new Panel { Name = "pnlStrapPageHost", Dock = DockStyle.Fill, BackColor = StrapPalette.Base };
        StrapUi.EnableDoubleBuffering(pnlStrapPageHost);

        pnlStrapContent.Controls.Add(pnlStrapPageHost);
        pnlStrapContent.Controls.Add(pnlStrapHeader);
        pnlStrapPageHost.BringToFront();

        // ---- Move tabMain into the host, hide its tab strip ----
        Controls.Remove(tabMain);
        tabMain.Dock = DockStyle.None;
        tabMain.Anchor = AnchorStyles.None;
        tabMain.SizeMode = TabSizeMode.Fixed;
        tabMain.ItemSize = new Size(0, 1);
        tabMain.Appearance = TabAppearance.FlatButtons;
        tabMain.TabStop = false;
        pnlStrapPageHost.Controls.Add(tabMain);
        pnlStrapPageHost.Resize += (_, _) => LayoutStrapTabHost();

        // ---- New pages ----
        BuildStrapEnginePage();
        BuildStrapPerformancePage();
        BuildStrapWatchdogPage();
        BuildStrapAppearancePage();
        BuildStrapModsPage();
        BuildStrapAboutPage();
        BuildYtzUpdatePages();    // v1.3: About > Updates & Install, License.
        BuildStrapSessionsPage();
        BuildStrapSoloHomePage(); // Phase 7: Solo Strap's Home & Launch page.
        BuildYtzPhase9Pages();    // Phase 9: Render & Profiles, Skybox & Slots (appended sub-pages).
        BuildYtzV14Pages();       // v1.4: Loading & Splash, Sound Studio, the HUD row on Sessions.

        // Phase 5: Quick-Join bar, Groups & Staggered Launch card (telemetry is on the Performance page).
        BuildYtzFeatures();

        // Phase 8: Server Browser quick filters + Copy Join Link (before the layout snapshot).
        BuildYtzServerFilters();

        // v1.6: Fonts & Crosshair, Squad Routines, sniper filters, packs (after the Quick-Join bar).
        BuildYtzV16Pages();

        // v2.0: Presets and Low Latency & Network pages, Reconnect Server, the current-preset pill.
        BuildYtzV20Pages();
        BuildYtzV21Pages(); // v2.1: Windows Optimization
        BuildYtzV23Pages(); // v2.3: Health Dashboard
        BuildYtzV24Pages(); // v2.4: Repair Wizard & Auto Heal
        BuildYtzV25Pages(); // v2.5: Diagnostics & Analytics Center

        foreach (TabPage page in tabMain.TabPages)
        {
            StrapUi.EnableDoubleBuffering(page);
        }

        StrapUi.EnableDoubleBuffering(dgvDashboard);
        StrapUi.EnableDoubleBuffering(dgvServers);
        StrapUi.EnableDoubleBuffering(dgvLifetimeStats);

        // ---- Sections and navigation ----
        BuildStrapSections();

        int y = S(StrapNavTop);
        for (int i = 0; i < _strapSections.Count; i++)
        {
            int index = i;
            var nav = new StrapNavButton
            {
                Name = "navStrap" + i,
                Text = _strapSections[i].Title,
                Glyph = _strapSections[i].Glyph,
                Location = new Point(S(6), y),
                Size = new Size(S(StrapSidebarWidth - 12), S(StrapNavHeight))
            };
            nav.Click += (_, _) => NavigateStrapSection(index);
            _strapNavButtons.Add(nav);
            pnlStrapSidebar.Controls.Add(nav);

            // Phase 7: LayoutStrapPinnedNav stacks the buttons of the current mode; this is only
            // the initial position.
            if (!_strapSections[i].PinBottom)
            {
                y += S(StrapNavHeight + 4);
            }
        }

        pnlStrapSidebar.Resize += (_, _) => LayoutStrapPinnedNav();

        // ---- Add to the form: statusStrip at the back (full width bottom), then sidebar, then content ----
        Controls.Add(pnlStrapSidebar);
        Controls.Add(pnlStrapContent);
        Controls.SetChildIndex(pnlStrapContent, 0);
        Controls.SetChildIndex(pnlStrapSidebar, 1);
        Controls.SetChildIndex(statusStrip, 2);

        // v1.1: plain-English names, helper lines, tags and the Beginner Presets (before the
        // layout snapshot, so the layout pass places them like every other control).
        BuildYtzV11();

        // Phase 5 layout pass: natural layout first, so the window is sized from real extents.
        InitializeYtzLayout();

        SizeStrapWindowToContent(classicPageSize);

        // ---- Hooks into existing controls (subscribed after the Designer's own handlers) ----
        tabMain.SelectedIndexChanged += (_, _) => SyncStrapNavFromTab();
        chkDarkMode.CheckedChanged += StrapOriginalDarkMode_CheckedChanged;
        chkMinimizeToTray.CheckedChanged += (_, _) => MirrorStrapCheck(chkStrapTray, chkMinimizeToTray);
        chkAutoRejoin.CheckedChanged += (_, _) => MirrorStrapCheck(chkStrapAutoRejoin, chkAutoRejoin);

        btnLaunchAll.MouseDown += StrapBatchLaunchHint;
        btnLaunchAll.Click += StrapBatchLaunchHint;
        btnLaunchGroup.MouseDown += StrapBatchLaunchHint;
        btnLaunchGroup.Click += StrapBatchLaunchHint;

        FormClosed += StrapForm_FormClosed;

        ResumeLayout(true);

        LayoutStrapTabHost();
        LayoutStrapHeader();
        LayoutStrapPinnedNav();

        // Phase 5: every page fills the final page area.
        ArrangeYtzAllPages();

        if (StartPosition == FormStartPosition.CenterScreen)
        {
            CenterToScreen();
        }

        _strapBuilt = true;
        SyncStrapNavFromTab();
    }
    // === PART 1 OF 5: END ===
    // === PART 2 OF 5: START ===
    private void BuildStrapSections()
    {
        _strapSections.Clear();

        var accounts = new StrapSection("Accounts & Launcher", "Launch, manage accounts, games, servers and cookies", "");
        // Phase 7: Modes = where each sidebar button shows; SoloOrder = its place in Solo Strap
        // (Home & Launch, Engine & FastFlags, Mods & Textures, Sessions & Discord, Appearance).
        accounts.Modes = StrapAppModes.MultiAlt;
        accounts.Pages.Add(("Launcher", tabLauncher));
        accounts.Pages.Add(("Accounts", tabAccounts));
        accounts.Pages.Add(("Games", tabGames));
        accounts.Pages.Add(("Servers", tabServers));
        accounts.Pages.Add(("Cookie Fetcher", tabCookieFetcher));

        var engine = new StrapSection("Engine & FastFlags", "Allowlisted FastFlag profiles and the config watchdog", "");
        engine.SoloOrder = 1;
        engine.Pages.Add(("FastFlag Engine", tabStrapEngine));
        engine.Pages.Add(("Render & Profiles", tabStrapRender)); // Phase 9

        var performance = new StrapSection("Performance", "CPU priority, core affinity and RAM trimming", "");
        performance.Modes = StrapAppModes.MultiAlt;
        performance.Pages.Add(("Process Tuner", tabStrapPerformance));

        var automation = new StrapSection("Automation", "Auto-Rejoin, watchdogs, breaks and schedules", "");
        automation.Modes = StrapAppModes.MultiAlt;
        automation.Pages.Add(("Rejoin & Watchdog", tabStrapWatchdog));
        automation.Pages.Add(("Automation & Stats", tabAutomationStats));
        automation.Pages.Add(("Schedules & Settings", tabSettings));

        var appearance = new StrapSection("Appearance", "Accent color, density, tray and the bootstrapper", "");
        appearance.SoloOrder = 4;
        appearance.Pages.Add(("Appearance", tabStrapAppearance));
        appearance.Pages.Add(("Launch Method", tabYtzLaunchMethod)); // v2.8
        appearance.Pages.Add(("Compatibility", tabYtzLaunchCompat)); // v2.9 Launch Compatibility
        appearance.Pages.Add(("Launches", tabYtzLaunches)); // v3.0 Launch History & Statistics

        // Phase 2 sections are appended, so the indices used above (for example
        // NavigateStrapPage(3, 1)) and a saved LastSection keep their meaning.
        var mods = new StrapSection("Mods, Sky & Audio", "Content mods, skybox, cursors, sounds, loading screen and vanilla restore", "");
        mods.SoloOrder = 2;
        mods.Pages.Add(("Mods & Textures", tabStrapMods));
        mods.Pages.Add(("Sky & Cursors", tabStrapSkybox));     // Phase 9
        mods.Pages.Add(("Sound Studio", tabStrapSound));       // v1.4
        mods.Pages.Add(("Loading & Splash", tabStrapLoading)); // v1.4
        mods.Pages.Add(("Fonts & Crosshair", tabStrapFonts));  // v1.6

        var about = new StrapSection("About", AppBrand.WindowTitle +"  ·  " + AppBrand.Credit, "") { PinBottom = true };
        about.Pages.Add(("About", tabStrapAbout));
        about.Pages.Add(("Updates & Install", tabStrapUpdates)); // v1.3
        about.Pages.Add(("License", tabStrapLicense));           // v1.3

        _strapSections.Add(accounts);
        _strapSections.Add(engine);
        _strapSections.Add(performance);
        _strapSections.Add(automation);
        _strapSections.Add(appearance);
        _strapSections.Add(mods);
        _strapSections.Add(about);

        // Phase 3 (appended; About stays pinned at the bottom, this one joins the stack).
        var sessions = new StrapSection("Sessions & Discord", "Live servers, datacenter regions and Discord Rich Presence", "");
        sessions.SoloOrder = 3;
        sessions.Pages.Add(("Sessions & Discord", tabStrapSessions));
        _strapSections.Add(sessions);

        // Phase 7 (appended: index 8): Solo Strap's home. Only shown in Solo Strap.
        var home = new StrapSection("Home & Launch",
            "Launch Roblox with your Main account (or the default client), Quick-Join and the live session",
            HomeGlyph)
        {
            Modes = StrapAppModes.Solo,
            SoloOrder = 0
        };
        home.Pages.Add(("Home & Launch", tabStrapSoloHome));
        _strapSections.Add(home);

        // v2.0 (appended: index 10): 1-click Presets and the Low Latency tools, in both modes.
        // In Solo Strap it sits right under Home (the other Solo sections move down one).
        engine.SoloOrder = 2;
        mods.SoloOrder = 3;
        sessions.SoloOrder = 4;
        appearance.SoloOrder = 5;
        var presets = new StrapSection("Presets", "1-click setups for performance, graphics, farming and safety", "")
        {
            Modes = StrapAppModes.Both,
            SoloOrder = 1
        };
        presets.Pages.Add(("Presets", tabYtzPresets));
        presets.Pages.Add(("Low Latency & Network", tabYtzLatency));
        _strapSections.Add(presets);

        // v2.1 (appended: index 11): Windows Optimization, in both modes. Solo Strap: right under
        // Presets; Multi-Alt: right under Performance (MultiOrder).
        engine.SoloOrder = 3;
        mods.SoloOrder = 4;
        sessions.SoloOrder = 5;
        appearance.SoloOrder = 6;
        // v2.7: "Windows & Gaming" (Windows + Gaming Performance Suite): two more pages beside it.
        var windows = new StrapSection("Windows & Gaming", "Measured, reversible Windows and GPU tuning","")
        {
            Modes = StrapAppModes.Both,
            SoloOrder = 2,
            MultiOrder = 25 // Performance is index 2 (20)
        };
        // v2.8: five pages; the sub-navigation labels are short so all five fit in full.
        windows.Pages.Add(("Windows", tabYtzWinOpt));
        windows.Pages.Add(("Gaming", tabYtzGaming));             // v2.7
        windows.Pages.Add(("Intelligence", tabYtzIntelligence)); // v2.8 Performance Intelligence
        windows.Pages.Add(("GPU & Profiles", tabYtzGpuProfiles)); // v2.7
        windows.Pages.Add(("Graphics", tabYtzGraphics));         // v2.8 Graphics Preference Manager
        windows.Pages.Add(("Insights", tabYtzInsights));         // v2.9 Trends, limiter explanations, hardware recommendations
        _strapSections.Add(windows);

        // v2.3 (appended: index 12): Health Dashboard, in both modes. Solo Strap: right under
        // Windows Optimization; Multi-Alt: right under Windows Optimization too (MultiOrder 27).
        engine.SoloOrder = 4;
        mods.SoloOrder = 5;
        sessions.SoloOrder = 6;
        appearance.SoloOrder = 7;
        // v2.5: renamed "Health & Diagnostics" (the sidebar has no room for another section in Multi-Alt).
        var health = new StrapSection("Health & Diagnostics","Live health of Windows, your Roblox clients, the network and " + AppBrand.Name, "")
        {
            Modes = StrapAppModes.Both,
            SoloOrder = 3,
            MultiOrder = 27
        };
        health.Pages.Add(("Health Dashboard", tabYtzHealth));
        health.Pages.Add(("Repair Wizard", tabYtzRepair)); // v2.4: next to the dashboard (sub-navigation)
        health.Pages.Add(("Diagnostics", tabYtzDiagnostics)); // v2.5: Diagnostics & Analytics Center
        health.Pages.Add(("Maintenance", tabYtzMaintenance)); // v2.5: Maintenance Suite
        health.Pages.Add(("History", tabYtzHistory)); // v2.6: Day / Week / Month trends
        _strapSections.Add(health);

        // v3.0 (appended: index 13): Security & Transparency, in both modes, last in the stack (above About).
        // Privacy & Security and Transparency move here from About.
        _strapSections.Add(BuildYtzTrustSection());
    }

    // Smallest default client area (96 DPI); grows when a page needs more.
    private const int StrapMinClientWidth = 1120;
    private const int StrapMinClientHeight = 740;

    /// <summary>
    /// Sizes the window so every page (the classic Designer pages and the strap pages) fits in
    /// the page area without scroll bars: the page area is at least the classic page size and at
    /// least the extent of every page's controls plus a small margin. The window is resizable,
    /// with this size as MinimumSize. Only when the screen's working area is smaller than that
    /// is the window clamped to it, and then the strap pages get scroll bars back as a fallback.
    /// </summary>
    private void SizeStrapWindowToContent(Size classicPageSize)
    {
        Size need = classicPageSize;

        foreach (TabPage page in tabMain.TabPages)
        {
            page.AutoScroll = false;

            foreach (Control control in page.Controls)
            {
                if (control.Dock != DockStyle.None) continue; // Fills the page; never overflows.

                need.Width = Math.Max(need.Width, control.Right + S(16));
                need.Height = Math.Max(need.Height, control.Bottom + S(12));
            }
        }

        // The sidebar must also fit its stacked nav buttons, the pinned About button and the footer.
        // Phase 7: the busier of the two app modes decides.
        int buttons = Math.Max(
            _strapSections.Count(s => s.Modes.HasFlag(StrapAppModes.Solo)),
            _strapSections.Count(s => s.Modes.HasFlag(StrapAppModes.MultiAlt)));
        int sidebarNeed = S(StrapNavTop) + buttons * S(StrapNavHeight + 4) + S(16) + S(StrapFooterHeight);

        int chromeHeight = statusStrip.Height + S(StrapHeaderHeight);
        var client = new Size(
            Math.Max(S(StrapMinClientWidth), S(StrapSidebarWidth) + need.Width),
            Math.Max(S(StrapMinClientHeight), Math.Max(chromeHeight + need.Height, statusStrip.Height + sidebarNeed)));

        ClientSize = client;

        Rectangle area = Screen.FromControl(this).WorkingArea;
        if (Width > area.Width || Height > area.Height)
        {
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));

            foreach (TabPage page in new[] { tabStrapEngine, tabStrapPerformance, tabStrapWatchdog, tabStrapAppearance,
                         tabStrapMods, tabStrapAbout, tabStrapUpdates, tabStrapLicense, tabStrapSessions, tabStrapSoloHome,
                         tabStrapSound, tabStrapLoading, tabStrapFonts })
            {
                page.AutoScroll = true;
            }
        }

        MinimumSize = Size;
    }

    /// <summary>
    /// Stacks the sidebar buttons of the current app mode from the top (Phase 7: Solo Strap uses
    /// SoloOrder, Multi-Alt Manager the section order) and keeps pinned buttons (About) just above
    /// the footer. Buttons of the other mode are hidden.
    /// </summary>
    private void LayoutStrapPinnedNav()
    {
        if (pnlStrapSidebar == null || pnlStrapFooter == null) return;

        bool solo = IsStrapSoloMode;
        var stacked = new List<int>();

        for (int i = 0; i < _strapSections.Count && i < _strapNavButtons.Count; i++)
        {
            bool shown = IsStrapSectionShown(i);
            _strapNavButtons[i].Visible = shown;
            if (shown && !_strapSections[i].PinBottom) stacked.Add(i);
        }

        if (solo) stacked = stacked.OrderBy(i => _strapSections[i].SoloOrder).ThenBy(i => i).ToList();
        else stacked = stacked.OrderBy(i => _strapSections[i].MultiOrder ?? i * 10).ThenBy(i => i).ToList();

        int top = S(StrapNavTop);
        foreach (int i in stacked)
        {
            _strapNavButtons[i].Top = top;
            top += S(StrapNavHeight + 4);
        }

        int stackBottom = top;
        int y = pnlStrapSidebar.ClientSize.Height - pnlStrapFooter.Height - S(StrapNavHeight) - S(8);
        for (int i = _strapSections.Count - 1; i >= 0 && i < _strapNavButtons.Count; i--)
        {
            if (!_strapSections[i].PinBottom || !IsStrapSectionShown(i)) continue;

            _strapNavButtons[i].Top = Math.Max(stackBottom, y);
            y -= S(StrapNavHeight + 4);
        }
    }

    /// <summary>
    /// Sizes tabMain so that its page area exactly fills the host: the hidden tab strip and the
    /// 3D border fall outside the host and are clipped.
    /// </summary>
    private void LayoutStrapTabHost()
    {
        if (pnlStrapPageHost == null || tabMain.Parent != pnlStrapPageHost) return;

        Size host = pnlStrapPageHost.ClientSize;
        if (host.Width <= 0 || host.Height <= 0) return;

        Rectangle display = tabMain.DisplayRectangle;
        int extraWidth = Math.Max(0, tabMain.Width - display.Width);
        int extraHeight = Math.Max(0, tabMain.Height - display.Height);

        tabMain.SetBounds(-display.X, -display.Y, host.Width + extraWidth, host.Height + extraHeight);
    }

    private void LayoutStrapHeader()
    {
        if (pnlStrapHeader == null || segStrapSubNav == null) return;

        int right = S(20);
        int width = Math.Min(segStrapSubNav.PreferredContentWidth(), Math.Max(S(120), pnlStrapHeader.Width - S(380)));
        segStrapSubNav.SetBounds(pnlStrapHeader.Width - width - right, (pnlStrapHeader.Height - S(32)) / 2, width, S(32));

        int titleWidth = Math.Max(S(120), segStrapSubNav.Visible ? segStrapSubNav.Left - S(40) : pnlStrapHeader.Width - S(44));
        lblStrapPageTitle.Width = titleWidth;
        lblStrapPageSub.Width = titleWidth;

        LayoutYtzUpdateBanner(); // v1.5: the banner covers the title area, never the sub-page switcher.
    }

    // =====================================================================
    // Navigation
    // =====================================================================

    private void NavigateStrapSection(int sectionIndex)
    {
        if (sectionIndex < 0 || sectionIndex >= _strapSections.Count) return;

        StrapSection section = _strapSections[sectionIndex];
        int sub = Math.Clamp(section.LastSubIndex, 0, section.Pages.Count - 1);
        NavigateStrapPage(sectionIndex, sub);
    }

    private void NavigateStrapPage(int sectionIndex, int subIndex)
    {
        if (sectionIndex < 0 || sectionIndex >= _strapSections.Count) return;

        StrapSection section = _strapSections[sectionIndex];
        if (subIndex < 0 || subIndex >= section.Pages.Count) return;

        TabPage page = section.Pages[subIndex].Page;

        if (tabMain.SelectedTab == page)
        {
            SyncStrapNavFromTab();
        }
        else
        {
            tabMain.SelectedTab = page; // SelectedIndexChanged runs SyncStrapNavFromTab.
        }

        if (_strapSettings.RememberSection && !_strapLoadingUi)
        {
            _strapSettings.LastSection = sectionIndex;
        }
    }

    /// <summary>
    /// Makes the sidebar, header and sub navigation match tabMain.SelectedTab, whoever changed
    /// it (the sidebar, Ctrl+Tab, or existing code such as tabMain.SelectedTab = tabLauncher).
    /// </summary>
    private void SyncStrapNavFromTab()
    {
        if (!_strapBuilt && _strapSections.Count == 0) return;

        TabPage? selected = tabMain.SelectedTab;
        if (selected == null) return;

        for (int s = 0; s < _strapSections.Count; s++)
        {
            StrapSection section = _strapSections[s];

            for (int p = 0; p < section.Pages.Count; p++)
            {
                if (section.Pages[p].Page != selected) continue;

                section.LastSubIndex = p;

                for (int n = 0; n < _strapNavButtons.Count; n++)
                {
                    _strapNavButtons[n].Active = n == s;
                }

                _strapSyncingNav = true;
                try
                {
                    if (_strapActiveSection != s)
                    {
                        segStrapSubNav.SetItems(section.Pages.Select(x => x.Label), p);
                        _strapActiveSection = s;
                    }
                    else
                    {
                        segStrapSubNav.SetSelectedSilently(p);
                    }
                }
                finally
                {
                    _strapSyncingNav = false;
                }

                segStrapSubNav.Visible = section.Pages.Count > 1;
                lblStrapPageTitle.Text = section.Pages.Count > 1 ? section.Title + "  ·  " + section.Pages[p].Label : section.Title;
                lblStrapPageSub.Text = section.Subtitle;
                LayoutStrapHeader();

                RefreshStrapVisiblePage();
                return;
            }
        }
    }

    private void SegStrapSubNav_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_strapSyncingNav || _strapActiveSection < 0) return;
        NavigateStrapPage(_strapActiveSection, segStrapSubNav.SelectedIndex);
    }

    // =====================================================================
    // Control factory helpers
    // =====================================================================

    private TabPage NewStrapPage(string name, string text)
    {
        var page = new TabPage(text)
        {
            Name = name,
            BackColor = StrapPalette.Base,
            ForeColor = StrapPalette.Text,
            AutoScroll = false, // Sized to fit (SizeStrapWindowToContent).
            UseVisualStyleBackColor = false,
            Padding = new Padding(0)
        };

        StrapUi.EnableDoubleBuffering(page);
        tabMain.TabPages.Add(page);
        return page;
    }

    private static StrapCard NewStrapCard(Control parent, string title, string subtitle, Rectangle bounds)
    {
        var card = new StrapCard { Title = title, Subtitle = subtitle, Bounds = bounds };
        parent.Controls.Add(card);
        return card;
    }

    private static Label NewStrapLabel(string text, int x, int y, int width, bool muted, Font? font = null, int height = 0)
    {
        Font f = font ?? StrapFonts.Body;
        return new Label
        {
            Text = text,
            Font = f,
            ForeColor = muted ? StrapPalette.Muted : StrapPalette.Text,
            BackColor = Color.Transparent,
            Location = new Point(x, y),
            Size = new Size(width, height > 0 ? height : f.Height + 4),
            AutoEllipsis = height <= 0,
            Tag = muted ? "muted" : "text"
        };
    }

    private Label AddStrapLabel(Control parent, string text, int x, int y, int width, bool muted = false,
        Font? font = null, int height = 0)
    {
        Label label = NewStrapLabel(text, S(x), S(y), S(width), muted, font, height > 0 ? S(height) : 0);
        parent.Controls.Add(label);
        return label;
    }

    private CheckBox AddStrapCheck(Control parent, string text, int x, int y, int width)
    {
        var check = new StrapCheckBox
        {
            Text = text,
            Font = StrapFonts.Body,
            Location = new Point(S(x), S(y)),
            Size = new Size(S(width), S(24)),
            AutoEllipsis = true,
            UseStrapColors = true
        };
        StyleStrapCheck(check);
        parent.Controls.Add(check);
        return check;
    }

    private NumericUpDown AddStrapNumeric(Control parent, int x, int y, int width, int min, int max, int value)
    {
        var numeric = new NumericUpDown
        {
            Location = new Point(S(x), S(y)),
            Width = S(width),
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            Font = StrapFonts.Body,
            TextAlign = HorizontalAlignment.Center
        };
        StyleStrapInput(numeric);
        parent.Controls.Add(numeric);
        return numeric;
    }

    private ComboBox AddStrapCombo(Control parent, int x, int y, int width, params string[] items)
    {
        var combo = new ComboBox
        {
            Location = new Point(S(x), S(y)),
            Width = S(width),
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = StrapFonts.Body
        };
        combo.Items.AddRange(items);
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        StyleStrapInput(combo);
        parent.Controls.Add(combo);
        return combo;
    }

    private StrapButton AddStrapButton(Control parent, string text, int x, int y, int width,
        StrapButton.ButtonKind kind = StrapButton.ButtonKind.Primary)
    {
        var button = new StrapButton
        {
            Text = text,
            Kind = kind,
            Location = new Point(S(x), S(y)),
            Size = new Size(S(width), S(34))
        };
        parent.Controls.Add(button);
        return button;
    }

    private static void StyleStrapCheck(CheckBox check)
    {
        check.ForeColor = StrapPalette.Text;
        check.BackColor = Color.Transparent;

        if (check is StrapCheckBox strap)
        {
            strap.UseStrapColors = true; // Owner-drawn: dark box, green fill + white check.
            strap.Invalidate();
            return;
        }

        // Fallback for a stock CheckBox that somehow ends up on a strap page.
        check.FlatStyle = FlatStyle.Flat;
        check.FlatAppearance.BorderColor = StrapPalette.Muted;
        check.FlatAppearance.CheckedBackColor = StrapPalette.Emerald;
        check.FlatAppearance.MouseOverBackColor = StrapPalette.Border;
        check.Cursor = Cursors.Hand;
    }

    private static void StyleStrapInput(Control input)
    {
        input.BackColor = StrapPalette.Input;
        input.ForeColor = StrapPalette.Text;

        switch (input)
        {
            case TextBox textBox:
                textBox.BorderStyle = BorderStyle.FixedSingle;
                break;
            case NumericUpDown numeric:
                numeric.BorderStyle = BorderStyle.FixedSingle;
                break;
            case ComboBox combo:
                combo.FlatStyle = FlatStyle.Flat;
                break;
        }
    }

    // =====================================================================
    // Page: Engine & FastFlags
    // =====================================================================

    private void BuildStrapEnginePage()
    {
        tabStrapEngine = NewStrapPage("tabStrapEngine", "Engine & FastFlags");

        // ---- Active Profile ----
        StrapCard profile = cardStrapProfile = NewStrapCard(tabStrapEngine, "Active Profile",
            "Auto uses Multi-Alt at 2+ clients or during a group launch",
            new Rectangle(S(16), S(12), S(470), S(196)));
        int top = 58;

        AddStrapLabel(profile, "Profile mode", 16, top, 200, muted: true, StrapFonts.Small);
        segStrapProfileMode = new StrapSegmented
        {
            Location = new Point(S(16), S(top + 20)),
            Size = new Size(S(438), S(32))
        };
        segStrapProfileMode.SetItems(new[] { "Auto", "Force Main", "Force Multi-Alt" }, 0);
        segStrapProfileMode.SelectedIndexChanged += StrapProfileMode_Changed;
        profile.Controls.Add(segStrapProfileMode);

        AddStrapLabel(profile, "Main FPS cap", 16, top + 68, 96);
        nudStrapMainFps = AddStrapNumeric(profile, 112, top + 66, 72, FlagWatchdogEngine.MinFps, FlagWatchdogEngine.MaxFps, 240);
        AddStrapLabel(profile, "Multi-Alt FPS cap", 210, top + 68, 120);
        nudStrapMultiFps = AddStrapNumeric(profile, 330, top + 66, 72, FlagWatchdogEngine.MinFps, FlagWatchdogEngine.MaxFps, 24);
        nudStrapMainFps.ValueChanged += (_, _) => StrapFps_Changed(FlagProfileKind.SingleAccountMain, nudStrapMainFps);
        nudStrapMultiFps.ValueChanged += (_, _) => StrapFps_Changed(FlagProfileKind.MultiAltPotato, nudStrapMultiFps);

        chkStrapWatchdog = AddStrapCheck(profile, "Config watchdog", 16, top + 104, 150);
        chkStrapStrict = AddStrapCheck(profile, "Strict allowlist", 170, top + 104, 140);
        chkStrapNativeFps = AddStrapCheck(profile, "Native FPS cap", 316, top + 104, 140);
        chkStrapWatchdog.CheckedChanged += StrapEngineToggle_Changed;
        chkStrapStrict.CheckedChanged += StrapEngineToggle_Changed;
        chkStrapNativeFps.CheckedChanged += StrapEngineToggle_Changed;

        _strapTips?.SetToolTip(chkStrapWatchdog,
            "Keeps ClientSettings\\ClientAppSettings.json of the active Roblox version folder equal to the active profile (every 5-10 s, on file changes and right before every launch).");
        _strapTips?.SetToolTip(chkStrapStrict,
            "Roblox only honours allowlisted FastFlags. When on, other flags stay in the profile but are not written.");
        _strapTips?.SetToolTip(chkStrapNativeFps,
            "Right before each launch, sets Roblox's own Maximum Frame Rate (FramerateCap in GlobalBasicSettings_13.xml) to the nearest menu value: 30, 60, 75, 120, 144, 165 or 240.");

        // ---- Watchdog Status ----
        StrapCard status = NewStrapCard(tabStrapEngine, "Watchdog Status", string.Empty,
            new Rectangle(S(498), S(12), S(470), S(196)));
        top = 44;
        string[] keys = { "Roblox version", "Last sync", "Active profile", "Flags", "Health" };
        for (int i = 0; i < keys.Length; i++)
        {
            AddStrapLabel(status, keys[i], 16, top + i * 24, 110, muted: true);
        }

        lblStrapEngVersion = AddStrapLabel(status, "--", 130, top, 324);
        lblStrapEngLastSync = AddStrapLabel(status, "--", 130, top + 24, 324);
        lblStrapEngProfile = AddStrapLabel(status, "--", 130, top + 48, 324);
        lblStrapEngFlags = AddStrapLabel(status, "--", 130, top + 72, 324);
        pillStrapHealth = new StrapPill { Location = new Point(S(130), S(top + 96)), Height = S(22) };
        pillStrapHealth.SetState("STARTING", StrapPalette.Muted);
        status.Controls.Add(pillStrapHealth);
        lblStrapEngNote = AddStrapLabel(status, string.Empty, 16, top + 122, 438, muted: true, StrapFonts.Small, height: 28);
        lblStrapEngNote.AutoEllipsis = true;

        // ---- FastFlag Editor ----
        StrapCard editor = NewStrapCard(tabStrapEngine, "FastFlag Editor",
            "JSON is validated before it is saved and before every write; a broken profile never reaches Roblox",
            new Rectangle(S(16), S(220), S(952), S(396)));
        top = 60;

        AddStrapLabel(editor, "Editing", 16, top + 4, 60, muted: true);
        cmbStrapEditProfile = AddStrapCombo(editor, 80, top, 300,
            "SingleAccountMain  (Max Performance)", "MultiAltPotato  (Minimal Footprint)");
        cmbStrapEditProfile.SelectedIndexChanged += StrapEditProfile_Changed;

        // Phase 4: live allowlist badge for the JSON in the editor.
        pillStrapAllowlist = new StrapPill { Location = new Point(S(392), S(top + 3)), Height = S(22) };
        pillStrapAllowlist.SetState("ALLOWLIST: --", StrapPalette.Muted);
        editor.Controls.Add(pillStrapAllowlist);

        AddStrapLabel(editor, "Watch every", 718, top + 4, 86, muted: true);
        nudStrapWatchInterval = AddStrapNumeric(editor, 810, top, 56,
            FlagWatchdogEngine.MinWatchIntervalSeconds, FlagWatchdogEngine.MaxWatchIntervalSeconds, 7);
        AddStrapLabel(editor, "s", 872, top + 4, 30, muted: true);
        nudStrapWatchInterval.ValueChanged += StrapWatchInterval_Changed;

        // Phase 4: Saved Flag Packs row.
        BuildStrapFlagPackRow(editor, top + 36);

        txtStrapFlagsJson = new TextBox
        {
            Location = new Point(S(16), S(top + 80)),
            Size = new Size(S(920), S(166)),
            Multiline = true,
            AcceptsTab = true,
            AcceptsReturn = true,
            WordWrap = false,
            ScrollBars = ScrollBars.Both,
            Font = StrapFonts.Mono
        };
        StyleStrapInput(txtStrapFlagsJson);
        txtStrapFlagsJson.TextChanged += StrapFlagsJson_TextChanged;
        editor.Controls.Add(txtStrapFlagsJson);

        btnStrapValidateApply = AddStrapButton(editor, "Validate & Apply Now", 16, top + 256, 180);
        btnStrapReloadProfile = AddStrapButton(editor, "Reload", 206, top + 256, 100, StrapButton.ButtonKind.Secondary);
        btnStrapResetProfile = AddStrapButton(editor, "Reset to Defaults", 316, top + 256, 150, StrapButton.ButtonKind.Danger);
        btnStrapOpenFolder = AddStrapButton(editor, "Open Version Folder", 476, top + 256, 170, StrapButton.ButtonKind.Secondary);

        // Phase 4: 1-click Safe Mode launch (selected account, no FastFlags, vanilla content\).
        btnStrapSafeLaunch = AddStrapButton(editor, "Launch in Safe Mode", 756, top + 256, 180, StrapButton.ButtonKind.Secondary);
        btnStrapSafeLaunch.Click += async (_, _) => await LaunchStrapSafeModeAsync();
        _strapTips?.SetToolTip(btnStrapSafeLaunch,
            "Launches the account selected on the Accounts page once with no FastFlags (empty ClientAppSettings.json) and vanilla textures/mods. " +
            "Saved profiles, packs and mod folders are not touched; the next normal launch uses them again.");
        btnStrapValidateApply.Click += BtnStrapValidateApply_Click;
        btnStrapReloadProfile.Click += (_, _) => LoadStrapJsonEditor(force: true);
        btnStrapResetProfile.Click += BtnStrapResetProfile_Click;
        btnStrapOpenFolder.Click += BtnStrapOpenFolder_Click;

        lblStrapValidation = AddStrapLabel(editor, string.Empty, 16, top + 294, 920, muted: true, StrapFonts.Small, height: 32);
        lblStrapValidation.Tag = "dynamic";
    }

    // =====================================================================
    // Page: Performance & System
    // =====================================================================
    // === PART 2 OF 5: END ===
    // === PART 3 OF 5: START ===
    private void BuildStrapPerformancePage()
    {
        tabStrapPerformance = NewStrapPage("tabStrapPerformance", "Performance & System");

        StrapStatTile NewTile(int index)
        {
            var tile = new StrapStatTile
            {
                Location = new Point(S(16 + index * 193), S(12)),
                Size = new Size(S(181), S(88))
            };
            tabStrapPerformance.Controls.Add(tile);
            return tile;
        }

        tileStrapClients = NewTile(0);
        tileStrapRamUsed = NewTile(1);
        tileStrapRamSaved = NewTile(2);
        tileStrapMode = NewTile(3);
        tileStrapWatchdog = NewTile(4);

        // ---- Process Priority ----
        // Phase 5: the live telemetry strip sits at y=108; the cards below moved down 46 px.
        BuildYtzTelemetryStrip(tabStrapPerformance, new Rectangle(S(16), S(108), S(952), S(38)));

        StrapCard priority = NewStrapCard(tabStrapPerformance, "Process Priority", string.Empty,
            new Rectangle(S(16), S(154), S(470), S(224)));
        int top = 44;

        chkStrapTuner = AddStrapCheck(priority, "Enable process tuner", 16, top, 430);
        AddStrapLabel(priority, "Main client priority", 16, top + 36, 170);
        cmbStrapMainPriority = AddStrapCombo(priority, 200, top + 32, 160, "High", "AboveNormal", "Normal");
        chkStrapMainNoThrottle = AddStrapCheck(priority, "Disable Windows power throttling for Main", 16, top + 66, 430);
        AddStrapLabel(priority, "Alt priority (Multi-Alt)", 16, top + 104, 170);
        cmbStrapAltPriority = AddStrapCombo(priority, 200, top + 100, 160, "BelowNormal", "Idle");
        AddStrapLabel(priority,
            "Main Boost (one client): Main priority on all cores. Multi-Alt (2+ clients): Main keeps its boost and alts are lowered. New clients get a 25 s boot grace.",
            16, top + 134, 438, muted: true, StrapFonts.Small, height: 46);

        chkStrapTuner.CheckedChanged += StrapTunerToggle_Changed;
        chkStrapMainNoThrottle.CheckedChanged += StrapTunerSetting_Changed;
        cmbStrapMainPriority.SelectedIndexChanged += StrapTunerSetting_Changed;
        cmbStrapAltPriority.SelectedIndexChanged += StrapTunerSetting_Changed;

        // ---- CPU Affinity & RAM ----
        StrapCard affinity = NewStrapCard(tabStrapPerformance, "CPU Affinity & RAM", string.Empty,
            new Rectangle(S(498), S(154), S(470), S(224)));

        chkStrapReserveCores = AddStrapCheck(affinity, "Keep alts off the first", 16, top, 175);
        nudStrapReservedCores = AddStrapNumeric(affinity, 195, top - 1, 50, 1, 4, 2);
        AddStrapLabel(affinity, "cores (Windows + Main)", 252, top + 2, 200);
        lblStrapCoreInfo = AddStrapLabel(affinity, string.Empty, 16, top + 28, 438, muted: true, StrapFonts.Small);

        chkStrapPeriodicTrim = AddStrapCheck(affinity, "Trim alt RAM every", 16, top + 58, 150);
        nudStrapTrimInterval = AddStrapNumeric(affinity, 170, top + 57, 60, 30, 600, 60);
        AddStrapLabel(affinity, "seconds", 236, top + 60, 100);

        btnStrapTrimNow = AddStrapButton(affinity, "Trim All Alt RAM Now", 16, top + 96, 196);
        btnStrapRestoreProcesses = AddStrapButton(affinity, "Turn Off & Restore", 222, top + 96, 170, StrapButton.ButtonKind.Secondary);

        lblStrapEcoNote = AddStrapLabel(affinity, string.Empty, 16, top + 138, 438, muted: true, StrapFonts.Small, height: 34);
        lblStrapEcoNote.Tag = "dynamic";

        chkStrapReserveCores.CheckedChanged += StrapTunerSetting_Changed;
        nudStrapReservedCores.ValueChanged += StrapTunerSetting_Changed;
        chkStrapPeriodicTrim.CheckedChanged += StrapTunerSetting_Changed;
        nudStrapTrimInterval.ValueChanged += StrapTunerSetting_Changed;
        btnStrapTrimNow.Click += BtnStrapTrimNow_Click;
        btnStrapRestoreProcesses.Click += (_, _) => chkStrapTuner.Checked = false;

        // ---- Live Clients (Phase 6: shares the row with Window Grid & Audio) ----
        StrapCard clients = NewStrapCard(tabStrapPerformance, "Live Clients", string.Empty,
            new Rectangle(S(16), S(390), S(580), S(252)));

        lblStrapTunerNote = AddStrapLabel(clients, "Tuner idle.", 16, 40, 548, muted: true);

        BuildYtzWindowCard(tabStrapPerformance, new Rectangle(608, 390, 360, 252));

        dgvStrapClients = new DataGridView
        {
            Location = new Point(S(16), S(68)),
            Size = new Size(S(548), S(168)),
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
        dgvStrapClients.Columns.Add("colStrapPid", "PID");
        dgvStrapClients.Columns.Add("colStrapAlias", "Account");
        dgvStrapClients.Columns.Add("colStrapRole", "Role");
        dgvStrapClients.Columns.Add("colStrapRam", "RAM MB");
        dgvStrapClients.Columns.Add("colStrapCpu", "CPU %");     // Phase 9: client health
        dgvStrapClients.Columns.Add("colStrapUptime", "Uptime"); // Phase 9
        dgvStrapClients.Columns.Add("colStrapRegion", "Region"); // Phase 9
        dgvStrapClients.Columns.Add("colStrapPriority", "Priority");
        dgvStrapClients.Columns["colStrapPid"]!.FillWeight = 50;
        dgvStrapClients.Columns["colStrapAlias"]!.FillWeight = 96;
        dgvStrapClients.Columns["colStrapRole"]!.FillWeight = 48;
        dgvStrapClients.Columns["colStrapRam"]!.FillWeight = 56;
        dgvStrapClients.Columns["colStrapCpu"]!.FillWeight = 50;
        dgvStrapClients.Columns["colStrapUptime"]!.FillWeight = 62;
        dgvStrapClients.Columns["colStrapRegion"]!.FillWeight = 120;
        dgvStrapClients.Columns["colStrapPriority"]!.FillWeight = 82;
        StrapUi.EnableDoubleBuffering(dgvStrapClients);
        clients.Controls.Add(dgvStrapClients);
    }

    // =====================================================================
    // Page: Automation & Watchdog (Rejoin & Watchdog)
    // =====================================================================

    private void BuildStrapWatchdogPage()
    {
        tabStrapWatchdog = NewStrapPage("tabStrapWatchdog", "Rejoin & Watchdog");

        // Phase 6: two columns on top, the session / watchdog log fills the rest of the page.
        // Phase 9: the top row is shorter (the long notes moved into tooltips) to make room for
        // the Scheduled Memory-Leak Refresh card at the bottom.
        StrapCard rejoin = NewStrapCard(tabStrapWatchdog, "Auto-Rejoin",
            "The same switch as the Launcher page's Auto-Rejoin checkbox",
            new Rectangle(S(16), S(16), S(470), S(176)));
        int top = 60;

        chkStrapAutoRejoin = AddStrapCheck(rejoin, "Auto-Rejoin disconnected clients", 16, top, 430);
        chkStrapAutoRejoin.CheckedChanged += (_, _) => PushStrapMirror(chkStrapAutoRejoin, chkAutoRejoin);
        _strapTips?.SetToolTip(chkStrapAutoRejoin,
            "Every account you start (Launch, Launch Group, Follow Main, Rolling Restart) is brought back when it drops, unless it is paused, on a coffee break, outside the daily schedule or its cookie is quarantined.");
        lblStrapDesired = AddStrapLabel(rejoin, "Desired running: 0 accounts", 16, top + 30, 430);

        // Rolling restarts, scheduled macros, Anti-AFK, schedules and lifetime stats live there.
        btnStrapOpenAutomation = AddStrapButton(rejoin, "Open Automation & Stats", 16, top + 62, 212);
        btnStrapOpenSchedules = AddStrapButton(rejoin, "Schedules & Settings", 238, top + 62, 200, StrapButton.ButtonKind.Secondary);
        btnStrapOpenAutomation.Click += (_, _) => NavigateStrapPage(3, 1);
        btnStrapOpenSchedules.Click += (_, _) => NavigateStrapPage(3, 2);
        _strapTips?.SetToolTip(btnStrapOpenAutomation, "Rolling restarts, scheduled macros and lifetime stats.");
        _strapTips?.SetToolTip(btnStrapOpenSchedules, "Anti-AFK, daily schedule and coffee breaks.");

        StrapCard watchdog = NewStrapCard(tabStrapWatchdog, "Client Watchdog",
            "Detects frozen clients and silent disconnects",
            new Rectangle(S(498), S(16), S(470), S(176)));

        chkStrapClientWatchdog = AddStrapCheck(watchdog,
            "Client watchdog (frozen at 0% CPU for " + ProcessHelper.WatchdogFrozenSeconds + " s)", 16, top, 438);
        chkStrapStaleLog = AddStrapCheck(watchdog,
            "Stale-log check (no log output for " + ProcessHelper.WatchdogStaleLogSeconds + " s)", 16, top + 30, 438);
        string watchdogNote = "Clients younger than " + ProcessHelper.WatchdogStaleMinUptimeSeconds +
                              " s are never called stale. A detection closes the client and Auto-Rejoin brings it back. The stale-log check needs the client watchdog on.";
        _strapTips?.SetToolTip(chkStrapClientWatchdog, watchdogNote);
        _strapTips?.SetToolTip(chkStrapStaleLog, watchdogNote);

        lblYtzWatchdogStats = AddStrapLabel(watchdog, "Last 24 h: --", 16, top + 68, 438, height: 22);
        lblYtzWatchdogStats.Tag = "dynamic";

        chkStrapClientWatchdog.CheckedChanged += StrapWatchdogToggle_Changed;
        chkStrapStaleLog.CheckedChanged += StrapWatchdogToggle_Changed;

        // Phase 8: the event log shares its row with the Macro & Anti-AFK card.
        BuildYtzHistoryCard(tabStrapWatchdog, new Rectangle(16, 204, 580, 300));
        BuildYtzMacroCard(tabStrapWatchdog, new Rectangle(608, 204, 360, 300));

        // Phase 9: Scheduled Memory-Leak Refresh (Auto-Cycle) across the bottom.
        BuildYtzAutoCycleCard(tabStrapWatchdog, new Rectangle(16, 516, 952, 150));
    }

    // =====================================================================
    // Page: Appearance & Behavior
    // =====================================================================

    private void BuildStrapAppearancePage()
    {
        tabStrapAppearance = NewStrapPage("tabStrapAppearance", "Appearance & Behavior");

        // Phase 10: three rows: Color Design | Layout, Bootstrapper | Roblox Client Theme, and the
        // Live Preview across the bottom.
        StrapCard theme = NewStrapCard(tabStrapAppearance, "Color Design", string.Empty,
            new Rectangle(S(16), S(16), S(470), S(184)));
        int top = 44;

        chkStrapDark = AddStrapCheck(theme, "Dark mode for every page", 16, top, 300);
        chkStrapDark.CheckedChanged += (_, _) => PushStrapMirror(chkStrapDark, chkDarkMode);

        // The active design's name, top right.
        lblStrapAccentName = AddStrapLabel(theme, StrapPalette.AccentThemeName(StrapPalette.Accent), 300, top + 2, 154,
            font: StrapFonts.BodySemibold);
        lblStrapAccentName.TextAlign = ContentAlignment.TopRight;
        lblStrapAccentName.Tag = "dynamic";

        // The 10 curated designs as swatch cards (accent band over Obsidian Black).
        for (int i = 0; i < StrapAccentPresets.Length; i++)
        {
            Color color = StrapAccentPresets[i];
            var swatch = new StrapSwatch
            {
                SwatchColor = color,
                Location = new Point(S(14 + i * 44), S(top + 32)),
                Size = new Size(S(40), S(32))
            };
            swatch.Click += (_, _) => SetStrapAccent(color);
            AccentTheme design = StrapPalette.AccentThemes[i];
            _strapTips?.SetToolTip(swatch, design.Name + (i == 0 ? " (default)" : string.Empty) + "  " +
                                           ColorTranslator.ToHtml(design.Primary) + " / " + ColorTranslator.ToHtml(design.Highlight));
            _strapSwatches.Add(swatch);
            theme.Controls.Add(swatch);
        }

        btnStrapCustomAccent = AddStrapButton(theme, "Custom...", 14, top + 76, 96, StrapButton.ButtonKind.Secondary);
        btnStrapCustomAccent.Click += BtnStrapCustomAccent_Click;
        btnStrapResetAccent = AddStrapButton(theme, "Reset to Default (Gold)", 120, top + 76, 230);
        btnStrapResetAccent.Click += (_, _) => SetStrapAccent(StrapPalette.DefaultAccent, explicitChoice: false);
        _strapTips?.SetToolTip(btnStrapResetAccent, "Gold (#F59E0B / #FCD34D) on Obsidian Black: the default color design.");

        AddStrapLabel(theme, "Buttons, checkboxes, pills, tabs, the YTZ emblem and the Roblox UI tint.",
            16, top + 116, 438, muted: true, StrapFonts.Small);

        StrapCard layout = NewStrapCard(tabStrapAppearance, "Layout & Behavior", string.Empty,
            new Rectangle(S(498), S(16), S(470), S(184)));

        AddStrapLabel(layout, "Row density", 16, top + 6, 110);
        segStrapDensity = new StrapSegmented
        {
            Location = new Point(S(130), S(top)),
            Size = new Size(S(260), S(32))
        };
        segStrapDensity.SetItems(new[] { "Comfortable", "Compact" }, 0);
        segStrapDensity.SelectedIndexChanged += StrapDensity_Changed;
        layout.Controls.Add(segStrapDensity);
        _strapTips?.SetToolTip(segStrapDensity, "Compact rows apply to every grid in the app.");

        chkStrapTray = AddStrapCheck(layout, "Minimize to tray", 16, top + 48, 430);
        chkStrapTray.CheckedChanged += (_, _) => PushStrapMirror(chkStrapTray, chkMinimizeToTray);
        chkStrapRememberSection = AddStrapCheck(layout, "Reopen on the last sidebar section", 16, top + 78, 430);
        chkStrapRememberSection.CheckedChanged += StrapAppearanceToggle_Changed;
        BuildYtzPrivacyControls(layout, top + 108); // Phase 8: Streamer Privacy Mode (+ sidebar footer eye).

        // Phase 6: Bootstrapper (Phase 10: beside the Roblox Client Theme card).
        StrapCard phase2 = NewStrapCard(tabStrapAppearance, "Bootstrapper",
            "How Roblox starts, and the Play button on Roblox.com",
            new Rectangle(S(16), S(212), S(470), S(318))); // v1.1: taller row for the color preview
        top = 60;

        chkStrapBootSplash = AddStrapCheck(phase2, "Show the bootstrapper splash", 16, top, 438);
        AddStrapLabel(phase2, "Single-Account Main launches only; Multi-Alt and batch launches stay silent.",
            38, top + 26, 416, muted: true, StrapFonts.Small, height: 34);
        chkStrapP2Bootstrapper = AddStrapCheck(phase2, "Register as the roblox-player: handler", 16, top + 68, 438);
        AddStrapLabel(phase2, "Play on Roblox.com then launches through " + AppBrand.Name + " with the Main profile and Mods.",
            38, top + 94, 416, muted: true, StrapFonts.Small, height: 34);
        lblStrapProtocolState = AddStrapLabel(phase2, string.Empty, 38, top + 132, 416, muted: true, StrapFonts.Small, height: 34);
        lblStrapProtocolState.Tag = "dynamic";

        BuildYtzClientThemeCard(tabStrapAppearance, new Rectangle(498, 212, 470, 318)); // Phase 10 / v1.1
        BuildYtzPreviewCard(tabStrapAppearance, new Rectangle(16, 542, 952, 127));      // v1.1: compact

        chkStrapBootSplash.CheckedChanged += StrapAppearanceToggle_Changed;
        chkStrapP2Bootstrapper.CheckedChanged += StrapProtocolToggle_Changed;

        _strapTips?.SetToolTip(chkStrapP2Bootstrapper,
            "Writes HKCU\\Software\\Classes\\roblox-player (your user only, no admin). The previous Roblox handler is remembered and put back when you turn this off. Roblox updates re-register themselves; Strap re-applies this while it is on.");
    }

    // =====================================================================
    // Engines start
    // =====================================================================

    /// <summary>
    /// v3.0 settings initialization fix. The pages are built (BuildStrapShell) before
    /// StartStrapEngines loads strap_settings.json, so anything a page builder took from
    /// _strapSettings was the built-in default. Runtime state that launches and requests depend on
    /// is applied here, immediately after every StrapSettings.Load (start-up and Config Backup
    /// import). Nothing here needs the UI.
    /// </summary>
    private void ApplyYtzLoadedRuntimeSettings()
    {
        RobloxLauncher.Method = _strapSettings.LaunchMethod;
        RobloxLauncher.PlayerBetaTuning = LaunchMethods.IsTuningMode(_strapSettings.PlayerBetaLaunchMode);
        PrivacyMode.Active = _strapSettings.PrivacyModeOn;
    }

    /// <summary>
    /// v3.0 settings initialization fix: the controls a page builder filled from the defaults
    /// (and that nothing refreshes later) show the loaded values. Silent: no handler saves.
    /// </summary>
    private void RefreshYtzBuildTimeSettingsUi()
    {
        bool wasLoading = _strapLoadingUi;
        _strapLoadingUi = true;
        try
        {
            if (cmbYtzHudCorner != null) cmbYtzHudCorner.SelectedItem = HudOverlayForm.Corners.Contains(_strapSettings.HudCorner) ? _strapSettings.HudCorner : "Top Right";
            if (cmbYtzHudOpacity != null) cmbYtzHudOpacity.SelectedItem = HudOverlayForm.OpacityChoices.OrderBy(p => Math.Abs(p - _strapSettings.HudOpacity)).First() + "%";
            if (cmbYtzHudScale != null) cmbYtzHudScale.SelectedItem = HudOverlayForm.Scales.Contains(_strapSettings.HudScale) ? _strapSettings.HudScale : "Standard";
            if (cmbYtzSnipeRegion != null) cmbYtzSnipeRegion.SelectedItem = ServerHopper.FindRegion(_strapSettings.SnipeRegion)?.Name ?? ServerHopper.Regions[0].Name;
            if (chkYtzSoloBoost != null) chkYtzSoloBoost.Checked = _strapSettings.SoloGameBoost;
            if (chkYtzBoostPage != null) chkYtzBoostPage.Checked = _strapSettings.SoloGameBoost;
            ytzRepairView?.SetAutoHeal(_strapSettings.AutoHealSafeIssues);
            ytzMaintenanceView?.SetSettings(YtzMaintSchedule, YtzMaintTasks);
            ytzGpuProfilesView?.ShowVerification(_strapSettings.LastGamingVerification);
            ShowYtzGamingProfile(); // the saved Gaming Profile and custom tweaks (BuildYtzV27Pages showed Balanced)
            ytzGraphicsView?.ShowVerification(YtzVerificationHistory.FirstOrDefault(r => r.Kind == GamingVerificationRecord.KindGpu)); // BuildYtzV28Pages: empty history
            ytzPrivacyView?.ShowMode(_strapSettings.PrivacyModeOn, _strapSettings.PrivacyModeRestore);
            if (ytzLaunchView != null) ShowYtzLaunchMethod();
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Settings UI refresh: " + ex.Message);
        }
        finally
        {
            _strapLoadingUi = wasLoading;
        }
    }

    private void StartStrapEngines()
    {
        string dataFolder = Path.Combine(AppContext.BaseDirectory, FlagWatchdogEngine.StrapDataFolderName);
        _strapSettingsPath = Path.Combine(dataFolder, StrapSettings.FileName);
        _strapSettings = StrapSettings.Load(_strapSettingsPath);
        ApplyYtzLoadedRuntimeSettings(); // v3.0 fix: the saved launch method and Privacy Mode apply from the first launch
        if (_strapSettings.RecoveryNote is string note)
        {
            // v2.6: say so instead of silently starting over (shown once the window is up).
            Shown += (_, _) => { lblStatus.Text = note; lblStatus.ForeColor = StrapPalette.Amber; };
        }

        ResolveStrapAppMode(); // Phase 7: --solo / --multialt, saved mode, or the first-run default.

        _strapEngine = new FlagWatchdogEngine(dataFolder);
        _strapTuner = new ProcessTuner(_processes);
        _strapMods = new AssetModManager(dataFolder);
        _strapMods.EnsureFolders();
        _strapServerTracker = new ServerTracker(dataFolder);
        _strapDiscord = new DiscordRpcManager();

        ApplyStrapSettingsToEngines();
        LoadStrapSettingsIntoUi();
        RefreshYtzBuildTimeSettingsUi(); // v3.0 fix: controls the page builders filled before the load
        StartYtzPhase6(dataFolder); // Phase 6: session log + Auto-Mute Background Alts.
        StartYtzPhase8();           // Phase 8: Anti-AFK loop + F8, webhook card, tray actions, privacy.
        RefreshStrapFlagPackList(); // Phase 4: creates the built-in packs when missing.

        _strapEngine.DesiredClientCount = _desiredRunningAliases.Count;
        if (StartupOptions.LayoutAuditFolder == null) _strapEngine.Start(); // v1.1: an audit writes nothing Roblox uses

        // Phase 2: mods follow the FastFlag profile. Subscribed after the engine's own pre-launch
        // hook, so ClientAppSettings.json is written first, then content\.
        _strapMods.AttachPreLaunchHook(() => _strapEngine?.ResolveActiveProfile(1) ?? FlagProfileKind.SingleAccountMain);
        StartYtzPhase9(dataFolder); // Phase 9: skybox hook (after Mods), favorites, Auto-Cycle, render tuner.
        StartYtzV14(dataFolder);    // v1.4: loading screen hook (after the skybox, before the UI tint), HUD.
        StartYtzV16(dataFolder);    // v1.6: fonts + crosshair hooks (before the UI tint), routines.
        StartYtzPhase10(dataFolder); // Phase 10: Roblox UI tint hook (after the skybox), window branding.
        _processes.AllClientsClosed += StrapAllClientsClosed;
        if (StartupOptions.LayoutAuditFolder == null) EnsureStrapProtocolRegistration(quiet: true);

        _strapUiTimer = new System.Windows.Forms.Timer(components) { Interval = 1000 };
        _strapUiTimer.Tick += StrapUiTimer_Tick;
        _strapUiTimer.Start();

        // First strap run: the shell is designed for dark mode.
        if (!_strapSettings.FirstRunDone)
        {
            _strapSettings.FirstRunDone = true;
            if (!chkDarkMode.Checked)
            {
                chkDarkMode.Checked = true; // Form1's own handler themes and saves settings.json.
            }

            SaveStrapSettings();
        }

        UpdateStrapLegacyPerfButtons();
        ReapplyStrapChrome();
        ApplyStrapDensity();
        ApplyStrapScrollbars();

        // Phase 7: the sidebar, Mods page and Solo Home for the current mode, then the start page
        // (the remembered section when this mode shows it, otherwise the mode's home).
        ApplyStrapAppModeUi();
        int section = _strapSettings.RememberSection ? Math.Clamp(_strapSettings.LastSection, 0, _strapSections.Count - 1) : -1;
        NavigateStrapSection(section >= 0 && IsStrapSectionShown(section) ? section : StrapModeHomeSection);

        _strapTuner.Tick();
        RefreshStrapSidebar();

        StartYtzUpdateCheckOnStartup(); // v1.3: GitHub Releases (only when a repository is set)
    }

    private void ApplyStrapSettingsToEngines()
    {
        if (_strapEngine == null || _strapTuner == null) return;

        StrapSettings s = _strapSettings;

        _strapEngine.Enabled = s.WatchdogEnabled;
        _strapEngine.StrictAllowlist = s.StrictAllowlist;
        _strapEngine.SyncNativeFpsCap = s.SyncNativeFpsCap;
        _strapEngine.WatchIntervalSeconds = s.WatchIntervalSeconds;
        _strapEngine.ProfileOverride = Enum.TryParse(s.ProfileOverride, out FlagProfileOverride mode)
            ? mode
            : FlagProfileOverride.Auto;

        // Phase 7: Solo Strap locks FastFlags (and so Mods) to Single-Account Main. The saved
        // choice in s.ProfileOverride is kept and comes back in Multi-Alt Manager.
        if (IsStrapSoloMode) _strapEngine.ProfileOverride = FlagProfileOverride.ForceMain;

        _strapTuner.Enabled = s.TunerEnabled;
        _strapTuner.MainPriority = Enum.TryParse(s.MainPriority, out ProcessPriorityClass priority)
            ? priority
            : ProcessPriorityClass.High;
        _strapTuner.DisableMainPowerThrottling = s.DisableMainPowerThrottling;
        _strapTuner.UseIdlePriorityForAlts = s.AltIdlePriority;
        _strapTuner.ReserveCoresForMain = s.ReserveCores;
        _strapTuner.ReservedCoreCount = Math.Clamp(s.ReservedCoreCount, 1, 4);
        _strapTuner.EnablePeriodicTrim = s.PeriodicTrim;
        _strapTuner.TrimIntervalSeconds = Math.Clamp(s.TrimIntervalSeconds, 30, 600);

        ProcessHelper.EnableStaleLogWatchdog = s.StaleLogWatchdog;
        _processes.EnableClientWatchdog = s.ClientWatchdog;

        // Phase 10: an untouched Emerald default migrates to YTZ Gold (saved once).
        if (s.MigrateAccentToYtzGold()) SaveStrapSettings();
        StrapPalette.Accent = Color.FromArgb(s.AccentArgb);
        ApplyYtzPhase10Settings();

        if (_strapMods != null)
        {
            _strapMods.ModsEnabled = s.ModsEnabled;
            _strapMods.PotatoEnabled = s.PotatoStripperEnabled && !IsStrapSoloMode; // Phase 7
        }

        if (_strapServerTracker != null) _strapServerTracker.OnlineRegionLookup = s.OnlineRegionLookup;
        _strapDiscord?.Configure(s.Phase2RichPresence, s.DiscordClientId);
    }

    private void LoadStrapSettingsIntoUi()
    {
        if (_strapEngine == null) return;

        _strapLoadingUi = true;
        try
        {
            StrapSettings s = _strapSettings;

            segStrapProfileMode.SetSelectedSilently((int)_strapEngine.ProfileOverride);
            nudStrapMainFps.Value = ClampNud(nudStrapMainFps, _strapEngine.GetProfile(FlagProfileKind.SingleAccountMain).FpsCap);
            nudStrapMultiFps.Value = ClampNud(nudStrapMultiFps, _strapEngine.GetProfile(FlagProfileKind.MultiAltPotato).FpsCap);
            chkStrapWatchdog.Checked = s.WatchdogEnabled;
            chkStrapStrict.Checked = s.StrictAllowlist;
            chkStrapNativeFps.Checked = s.SyncNativeFpsCap;
            nudStrapWatchInterval.Value = ClampNud(nudStrapWatchInterval, s.WatchIntervalSeconds);

            _strapEditingIndex = 0;
            cmbStrapEditProfile.SelectedIndex = 0;
            LoadStrapJsonEditor(force: true);

            chkStrapTuner.Checked = s.TunerEnabled;
            cmbStrapMainPriority.SelectedItem = cmbStrapMainPriority.Items.Contains(s.MainPriority) ? s.MainPriority : "High";
            chkStrapMainNoThrottle.Checked = s.DisableMainPowerThrottling;
            cmbStrapAltPriority.SelectedIndex = s.AltIdlePriority ? 1 : 0;
            chkStrapReserveCores.Checked = s.ReserveCores;
            nudStrapReservedCores.Value = ClampNud(nudStrapReservedCores, s.ReservedCoreCount);
            chkStrapPeriodicTrim.Checked = s.PeriodicTrim;
            nudStrapTrimInterval.Value = ClampNud(nudStrapTrimInterval, s.TrimIntervalSeconds);

            chkStrapClientWatchdog.Checked = s.ClientWatchdog;
            chkStrapStaleLog.Checked = s.StaleLogWatchdog;
            chkStrapStaleLog.Enabled = s.ClientWatchdog;
            chkStrapAutoRejoin.Checked = chkAutoRejoin.Checked;

            chkStrapDark.Checked = chkDarkMode.Checked;
            chkStrapTray.Checked = chkMinimizeToTray.Checked;
            chkStrapRememberSection.Checked = s.RememberSection;
            segStrapDensity.SetSelectedSilently(s.CompactRows ? 1 : 0);
            chkStrapP2Bootstrapper.Checked = s.Phase2Bootstrapper;
            chkStrapP2RichPresence.Checked = s.Phase2RichPresence;
            chkStrapBootSplash.Checked = s.BootstrapSplash;
            chkStrapModsEnabled.Checked = s.ModsEnabled;
            chkStrapPotato.Checked = s.PotatoStripperEnabled;
            txtStrapDiscordClientId.Text = s.DiscordClientId;
            chkStrapOnlineRegion.Checked = s.OnlineRegionLookup;
            chkStrapDiscordRegion.Checked = s.DiscordShowRegion;
            FillStrapPrimaryCombo();

            UpdateStrapSwatches();
            UpdateStrapCoreInfo();
        }
        finally
        {
            _strapLoadingUi = false;
        }
    }

    private static decimal ClampNud(NumericUpDown nud, int value)
    {
        return Math.Clamp(value, nud.Minimum, nud.Maximum);
    }

    private void SaveStrapSettings()
    {
        if (string.IsNullOrEmpty(_strapSettingsPath)) return;
        _strapSettings.Save(_strapSettingsPath);
    }

    // =====================================================================
    // Live refresh (1 s UI timer; the tuner runs every 5th tick)
    // =====================================================================

    private void StrapUiTimer_Tick(object? sender, EventArgs e)
    {
        if (_strapEngine == null || _strapTuner == null) return;

        _strapTickCount++;
        DateTime now = DateTime.UtcNow;

        // Feed Auto mode: desired clients (Auto-Rejoin set) and group/batch launches.
        _strapEngine.DesiredClientCount = _desiredRunningAliases.Count;

        if (_strapBatchHint && !_launchRunning && !_groupActionRunning &&
            (now - _strapBatchHintUtc).TotalSeconds >= 5)
        {
            _strapBatchHint = false;
        }

        _strapEngine.BatchLaunchActive = _groupActionRunning || _strapBatchHint;

        if (_strapTickCount % 5 == 0)
        {
            _strapTuner.ProfileHint = _strapEngine.ActiveProfileKind;
            _ = _strapTuner.TickAsync(); // v1.9: Win32 process work off the UI thread

            // Phase 3: read the servers from the client logs, then update Discord. Runs even
            // while hidden in the tray, so presence stays live.
            RefreshStrapServerTracking();
        }

        // Phase 2: Roblox re-registers roblox-player: when it updates; take it back once a minute.
        if (_strapTickCount % 60 == 0 && StartupOptions.LayoutAuditFolder == null)
        {
            EnsureStrapProtocolRegistration(quiet: true);
        }

        // Phase 6: session starts and Auto-Rejoin recoveries (also while hidden in the tray).
        TickYtzPhase6();
        TickYtzPhase8(); // Anti-AFK loop (also while hidden in the tray).
        TickYtzPhase9(); // Auto-Cycle schedule (also while hidden in the tray).
        TickYtzV14();    // v1.4: recent servers for the hopper, HUD data.

        if (_hiddenInTray || !Visible || WindowState == FormWindowState.Minimized) return;

        RefreshStrapSidebar();

        if (_strapTickCount % 2 == 0)
        {
            RefreshStrapVisiblePage();
        }
    }

    private void StrapBatchLaunchHint(object? sender, EventArgs e)
    {
        _strapBatchHint = true;
        _strapBatchHintUtc = DateTime.UtcNow;

        if (_strapEngine != null)
        {
            _strapEngine.BatchLaunchActive = true;
        }
    }

    private void RefreshStrapSidebar()
    {
        if (_strapEngine == null || _strapTuner == null) return;

        bool multi = _strapEngine.ActiveProfileKind == FlagProfileKind.MultiAltPotato;
        pillStrapMode.SetState(multi ? "MULTI-ALT POTATO" : "MAIN BOOST", multi ? StrapPalette.Amber : StrapPalette.Emerald);

        int clients = _strapTuner.ActiveClientCount;
        lblStrapFootClients.Text = "● " + clients + (clients == 1 ? " Roblox client" : " Roblox clients");
        lblStrapFootClients.ForeColor = clients > 0 ? StrapPalette.Emerald : StrapPalette.Muted;
        lblStrapFootRam.Text = "RAM " + _strapTuner.TotalRobloxRamMB.ToString("N0") + " MB  ·  " +
                               SystemMonitor.CurrentRamUsagePercent.ToString("0") + "% system";

        (string text, Color color) = DescribeStrapWatchdog();
        lblStrapFootWatchdog.Text = text;
        lblStrapFootWatchdog.ForeColor = color;
    }

    private (string Text, Color Color) DescribeStrapWatchdog()
    {
        if (_strapEngine == null) return ("Watchdog starting…", StrapPalette.Muted);
        if (!_strapEngine.Enabled) return ("Watchdog off", StrapPalette.Muted);

        if (!_strapEngine.WatchdogHealthy)
        {
            return ("Watchdog: needs attention", StrapPalette.Amber);
        }

        string when = _strapEngine.LastSyncTime?.ToString("HH:mm:ss") ?? "--";
        return ("Watchdog OK  ·  " + when, StrapPalette.Emerald);
    }

    private void RefreshStrapVisiblePage()
    {
        if (_strapEngine == null || _strapTuner == null) return;

        TabPage? page = tabMain.SelectedTab;

        if (page == tabStrapEngine) RefreshStrapEnginePage();
        else if (page == tabStrapPerformance) RefreshStrapPerformancePage();
        else if (page == tabStrapWatchdog) RefreshStrapWatchdogPage();
        else if (page == tabStrapMods) RefreshStrapModsPage();
        else if (page == tabStrapAbout) RefreshStrapAboutPage();
        else if (page == tabStrapUpdates) RefreshYtzUpdatesPage(); // v1.3
        else if (page == tabStrapSessions) RefreshStrapSessionsPage();
        else if (page == tabStrapSoloHome) RefreshStrapSoloHome();

        RefreshYtzPhase6Page(page);
        RefreshYtzPhase9Page(page);
        RefreshYtzV14Page(page); // v1.4
        RefreshYtzV16Page(page); // v1.6
        if (page == tabStrapAppearance) RefreshYtzClientThemeStatus(); // Phase 10
    }
    // === PART 3 OF 5: END ===
    // === PART 4 OF 5: START ===
    private void RefreshStrapEnginePage()
    {
        if (_strapEngine == null) return;

        FlagWatchdogEngine engine = _strapEngine;

        lblStrapEngVersion.Text = engine.ActiveVersionHash ?? "Not found";
        lblStrapEngLastSync.Text = engine.LastSyncTime.HasValue
            ? engine.LastSyncTime.Value.ToString("HH:mm:ss") + "  (" + engine.SyncPasses + " passes, " + engine.RepairCount + " repairs)"
            : "--";
        lblStrapEngProfile.Text = engine.ActiveProfileName +
                                  (engine.ProfileOverride == FlagProfileOverride.Auto ? "  (Auto)" : "  (forced)");
        lblStrapEngFlags.Text = engine.LastFlagCount + " written" +
                                (engine.LastSkippedCount > 0 ? ", " + engine.LastSkippedCount + " skipped (not allowlisted)" : string.Empty);

        if (!engine.Enabled) pillStrapHealth.SetState("OFF", StrapPalette.Muted);
        else if (engine.WatchdogHealthy) pillStrapHealth.SetState("HEALTHY", StrapPalette.Emerald);
        else pillStrapHealth.SetState("ATTENTION", StrapPalette.Amber);

        string note = engine.LastNote;
        if (!string.IsNullOrEmpty(engine.LastNativeFpsNote)) note += "  ·  " + engine.LastNativeFpsNote;
        lblStrapEngNote.Text = note;
        _strapTips?.SetToolTip(lblStrapEngNote, note);
    }

    private void RefreshStrapPerformancePage()
    {
        if (_strapEngine == null || _strapTuner == null) return;

        ProcessTuner tuner = _strapTuner;

        RefreshYtzTelemetry();

        tileStrapClients.SetValues("Active Clients", tuner.ActiveClientCount.ToString(),
            _desiredRunningAliases.Count + " desired", StrapPalette.Accent);
        tileStrapRamUsed.SetValues("Roblox RAM", tuner.TotalRobloxRamMB.ToString("N0") + " MB",
            SystemMonitor.CurrentRamUsagePercent.ToString("0") + "% system used", StrapPalette.Blue);
        tileStrapRamSaved.SetValues("RAM Saved", tuner.TotalRamSavedMB.ToString("N0") + " MB",
            tuner.LastTrimTime.HasValue ? "last trim " + tuner.LastTrimTime.Value.ToString("HH:mm:ss") : "no trim yet",
            StrapPalette.Emerald);

        string mode = tuner.CurrentTuningMode switch
        {
            ProcessTuningMode.SingleAccountMain => "Main Boost",
            ProcessTuningMode.MultiAltFarming => "Multi-Alt",
            _ => tuner.Enabled ? "Idle" : "Off"
        };
        tileStrapMode.SetValues("Tuning Mode", mode,
            _processes.EcoModeEnabled ? "Eco Mode owns alts" : "tuner owns alts",
            tuner.CurrentTuningMode == ProcessTuningMode.MultiAltFarming ? StrapPalette.Amber : StrapPalette.Emerald);

        (string wdText, Color wdColor) = DescribeStrapWatchdog();
        tileStrapWatchdog.SetValues("Watchdog",
            !_strapEngine.Enabled ? "Off" : (_strapEngine.WatchdogHealthy ? "Healthy" : "Attention"),
            wdText, wdColor);

        lblStrapTunerNote.Text = tuner.LastNote;

        if (_processes.EcoModeEnabled)
        {
            lblStrapEcoNote.Text = "Eco Mode is on: alts keep the silent 4 s Eco-Purge, 400 MB cap and Eco cores. The tuner only boosts Main.";
            lblStrapEcoNote.ForeColor = StrapPalette.Amber;
        }
        else
        {
            lblStrapEcoNote.Text = "Eco Mode is off: the tuner sets alt priority, reserved cores and the periodic trim.";
            lblStrapEcoNote.ForeColor = StrapPalette.Muted;
        }

        RefreshStrapClientGrid(tuner.Clients);
    }

    private void RefreshStrapClientGrid(IReadOnlyList<TunedClientInfo> rows)
    {
        List<TunedClientInfo> ordered = rows
            .OrderByDescending(r => r.IsMain)
            .ThenBy(r => r.Alias ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Rebuild only when something visible changed, so the selection does not flicker.
        if (dgvStrapClients.Rows.Count == ordered.Count)
        {
            bool same = true;
            for (int i = 0; i < ordered.Count && same; i++)
            {
                same = Equals(dgvStrapClients.Rows[i].Tag, ordered[i]);
            }

            if (same) return;
        }

        dgvStrapClients.SuspendLayout();
        dgvStrapClients.Rows.Clear();

        // Phase 9: per-PID health (uptime, CPU, region). The tuner state is in the row tooltip.
        IReadOnlyList<ServerSession> sessions = _strapServerTracker?.Sessions ?? Array.Empty<ServerSession>();
        DateTime nowLocal = DateTime.Now;

        foreach (TunedClientInfo info in ordered)
        {
            string state = info.InBootGrace ? "Booting (grace)" : (info.OwnedByEco ? "Eco Mode" : "Tuned");
            ServerSession? session = sessions.FirstOrDefault(s => s.Pid == info.Pid);
            string region = session == null || string.IsNullOrEmpty(session.ServerRegion) ? "--" : session.ServerRegion;
            string uptime = info.StartTime.HasValue ? SessionHistoryManager.FormatUptime(nowLocal - info.StartTime.Value) : "--";
            string cpu = info.CpuPercent < 0 ? "--" : info.CpuPercent.ToString("0.0");

            // v1.9: Solo Strap launches are protected Main clients: a gold MAIN badge.
            string role = info.IsSoloMain ? "★ MAIN" : (info.IsMain ? "Main" : "Alt");
            int index = dgvStrapClients.Rows.Add(info.Pid,
                info.Alias == null ? (info.IsSoloMain ? "Solo Strap" : "(untracked)") : YtzName(info.Alias),
                role + (info.InBootGrace ? " · boot" : string.Empty),
                info.WorkingSetMb.ToString("N0"), cpu, uptime, region, info.Priority);
            dgvStrapClients.Rows[index].Tag = info;
            foreach (DataGridViewCell cell in dgvStrapClients.Rows[index].Cells)
            {
                cell.ToolTipText = info.IsSoloMain
                    ? "Protected Main (Solo Strap): never purged, throttled, minimized, tiled or muted."
                    : "Tuner: " + state;
            }

            if (info.IsSoloMain)
            {
                DataGridViewCell badge = dgvStrapClients.Rows[index].Cells["colStrapRole"];
                badge.Style.ForeColor = StrapPalette.DefaultAccent;
                badge.Style.SelectionForeColor = StrapPalette.DefaultAccent;
                badge.Style.Font = StrapFonts.BodySemibold;
            }
        }

        int height = S(_strapSettings.CompactRows ? 22 : 28);
        foreach (DataGridViewRow row in dgvStrapClients.Rows)
        {
            row.Height = height;
        }

        dgvStrapClients.ResumeLayout();
    }

    private void RefreshStrapWatchdogPage()
    {
        int desired = _desiredRunningAliases.Count;
        int offline = _desiredRunningAliases.Count(alias => !_processes.IsAccountRunning(alias));
        lblStrapDesired.Text = "Desired running: " + desired + (desired == 1 ? " account" : " accounts") +
                               "  ·  offline now: " + offline;
    }

    // =====================================================================
    // Engine & FastFlags handlers
    // =====================================================================

    private FlagProfileKind StrapEditingKind =>
        cmbStrapEditProfile.SelectedIndex == 1 ? FlagProfileKind.MultiAltPotato : FlagProfileKind.SingleAccountMain;

    private void StrapProfileMode_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi || _strapEngine == null || IsStrapSoloMode) return;

        _strapEngine.ProfileOverride = (FlagProfileOverride)Math.Clamp(segStrapProfileMode.SelectedIndex, 0, 2);
        _strapSettings.ProfileOverride = _strapEngine.ProfileOverride.ToString();
        SaveStrapSettings();
        lblStatus.Text = "FastFlag profile mode: " + segStrapProfileMode.Items[segStrapProfileMode.SelectedIndex] + ".";
    }

    private void StrapFps_Changed(FlagProfileKind kind, NumericUpDown source)
    {
        if (_strapLoadingUi || _strapEngine == null) return;

        _strapEngine.SetFpsCap(kind, (int)source.Value);

        if (StrapEditingKind == kind && !_strapJsonDirty)
        {
            LoadStrapJsonEditor(force: true);
        }
    }

    private void StrapEngineToggle_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi || _strapEngine == null) return;

        _strapSettings.WatchdogEnabled = chkStrapWatchdog.Checked;
        _strapSettings.StrictAllowlist = chkStrapStrict.Checked;
        _strapSettings.SyncNativeFpsCap = chkStrapNativeFps.Checked;

        _strapEngine.Enabled = chkStrapWatchdog.Checked;
        _strapEngine.StrictAllowlist = chkStrapStrict.Checked;
        _strapEngine.SyncNativeFpsCap = chkStrapNativeFps.Checked;

        SaveStrapSettings();
        UpdateStrapLegacyPerfButtons();
        RefreshStrapEnginePage();
    }

    private void StrapWatchInterval_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi || _strapEngine == null) return;

        _strapEngine.WatchIntervalSeconds = (int)nudStrapWatchInterval.Value;
        _strapSettings.WatchIntervalSeconds = _strapEngine.WatchIntervalSeconds;
        SaveStrapSettings();
    }

    private void StrapEditProfile_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi || _strapEngine == null) return;
        if (cmbStrapEditProfile.SelectedIndex == _strapEditingIndex) return;

        if (_strapJsonDirty)
        {
            DialogResult answer = MessageBox.Show(
                "The JSON editor has unsaved changes. Discard them and switch profile?",
                "Unsaved FastFlags", MessageBoxButtons.YesNo, MessageBoxIcon.Question);

            if (answer != DialogResult.Yes)
            {
                _strapLoadingUi = true;
                try
                {
                    cmbStrapEditProfile.SelectedIndex = _strapEditingIndex;
                }
                finally
                {
                    _strapLoadingUi = false;
                }

                return;
            }
        }

        _strapEditingIndex = cmbStrapEditProfile.SelectedIndex;
        LoadStrapJsonEditor(force: true);
    }

    private void LoadStrapJsonEditor(bool force)
    {
        if (_strapEngine == null) return;
        if (_strapJsonDirty && !force) return;

        _strapLoadingJson = true;
        try
        {
            txtStrapFlagsJson.Text = _strapEngine.GetProfileJson(StrapEditingKind).Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");
            _strapJsonDirty = false;
        }
        finally
        {
            _strapLoadingJson = false;
        }

        FlagProfile profile = _strapEngine.GetProfile(StrapEditingKind);
        SetStrapValidation("Editing " + profile.Kind + " (" + profile.DisplayName + "), FPS cap " + profile.FpsCap +
                           ". Profiles file: " + _strapEngine.ProfilesPath, StrapPalette.Muted);
    }

    private void StrapFlagsJson_TextChanged(object? sender, EventArgs e)
    {
        QueueStrapAllowlistBadge();
        if (_strapLoadingJson) return;

        if (!_strapJsonDirty)
        {
            _strapJsonDirty = true;
            SetStrapValidation("Unsaved changes. Press Validate & Apply Now to check and save them.", StrapPalette.Amber);
        }
    }

    private async void BtnStrapValidateApply_Click(object? sender, EventArgs e)
    {
        if (_strapEngine == null) return;

        FlagProfileKind kind = StrapEditingKind;

        if (!_strapEngine.TryUpdateProfileJson(kind, txtStrapFlagsJson.Text, out List<string> errors, out List<string> warnings))
        {
            SetStrapValidation("Not saved. " + string.Join("  ", errors.Take(3)) +
                               (errors.Count > 3 ? "  (+" + (errors.Count - 3) + " more)" : string.Empty), StrapPalette.Coral);
            return;
        }

        _strapJsonDirty = false;
        LoadStrapJsonEditor(force: true);

        // The JSON may have changed the FPS flag: keep the numeric box in step.
        _strapLoadingUi = true;
        try
        {
            NumericUpDown nud = kind == FlagProfileKind.MultiAltPotato ? nudStrapMultiFps : nudStrapMainFps;
            nud.Value = ClampNud(nud, _strapEngine.GetProfile(kind).FpsCap);
        }
        finally
        {
            _strapLoadingUi = false;
        }

        btnStrapValidateApply.Enabled = false;
        FlagSyncResult result;
        try
        {
            FlagWatchdogEngine engine = _strapEngine;
            result = await Task.Run(() => engine.SyncNow("Validate & Apply Now"));
        }
        finally
        {
            btnStrapValidateApply.Enabled = true;
        }

        var text = new StringBuilder("Valid and saved. ");
        if (warnings.Count > 0)
        {
            text.Append(warnings.Count).Append(" warning(s): ").Append(warnings[0]).Append(' ');
        }

        if (result.Profile != kind)
        {
            text.Append("Active profile is ").Append(result.Profile).Append("; ").Append(kind).Append(" is written when it becomes active. ");
        }

        text.Append(result.Note);
        SetStrapValidation(text.ToString(), result.Success ? (warnings.Count > 0 ? StrapPalette.Amber : StrapPalette.Emerald) : StrapPalette.Coral);
        RefreshStrapEnginePage();
    }

    private void BtnStrapResetProfile_Click(object? sender, EventArgs e)
    {
        if (_strapEngine == null) return;

        FlagProfileKind kind = StrapEditingKind;
        DialogResult answer = MessageBox.Show(
            "Put " + kind + " back to its built-in FastFlags and FPS cap?",
            "Reset Profile", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        _strapEngine.ResetProfile(kind);

        _strapLoadingUi = true;
        try
        {
            NumericUpDown nud = kind == FlagProfileKind.MultiAltPotato ? nudStrapMultiFps : nudStrapMainFps;
            nud.Value = ClampNud(nud, _strapEngine.GetProfile(kind).FpsCap);
        }
        finally
        {
            _strapLoadingUi = false;
        }

        LoadStrapJsonEditor(force: true);
        lblStatus.Text = kind + " FastFlags reset to defaults.";
    }

    private void BtnStrapOpenFolder_Click(object? sender, EventArgs e)
    {
        string? folder = _strapEngine?.ActiveVersionFolder;

        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            lblStatus.Text = "No Roblox version folder found yet.";
            return;
        }

        try
        {
            string settings = Path.Combine(folder, FlagWatchdogEngine.ClientSettingsFolderName);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "\"" + (Directory.Exists(settings) ? settings : folder) + "\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Could not open the folder: " + ex.Message;
        }
    }

    private void SetStrapValidation(string text, Color color)
    {
        lblStrapValidation.Text = text;
        lblStrapValidation.ForeColor = color;
    }

    /// <summary>
    /// The Settings tab's Potato Apply/Reset buttons write the same ClientAppSettings.json; while
    /// the watchdog is on it would undo them within seconds, so they are disabled and explained.
    /// </summary>
    private void UpdateStrapLegacyPerfButtons()
    {
        bool managed = _strapEngine?.Enabled == true;

        btnApplyPerf.Enabled = !managed;
        btnResetPerf.Enabled = !managed;

        string tip = managed
            ? "Managed by Engine & FastFlags while the Config Watchdog is on (the MultiAltPotato profile holds the same Potato flags). Turn the watchdog off to use these buttons."
            : "Writes the Potato flags once (the Config Watchdog is off).";
        _strapTips?.SetToolTip(grpPerf, tip);
        _strapTips?.SetToolTip(chkPotato, tip);
    }

    // =====================================================================
    // Performance & System handlers
    // =====================================================================

    private void StrapTunerToggle_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi || _strapTuner == null) return;

        _strapTuner.Enabled = chkStrapTuner.Checked;
        _strapSettings.TunerEnabled = chkStrapTuner.Checked;
        SaveStrapSettings();

        if (!chkStrapTuner.Checked)
        {
            _strapTuner.RestoreAllNow();
            lblStatus.Text = "Process tuner off: Roblox clients are back to Normal priority and all cores.";
        }
        else
        {
            _ = _strapTuner.TickAsync();
            lblStatus.Text = "Process tuner on.";
        }

        RefreshStrapPerformancePage();
    }

    private void StrapTunerSetting_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi || _strapTuner == null) return;

        string mainPriority = cmbStrapMainPriority.SelectedItem as string ?? "High";
        _strapTuner.MainPriority = Enum.TryParse(mainPriority, out ProcessPriorityClass p) ? p : ProcessPriorityClass.High;
        _strapTuner.DisableMainPowerThrottling = chkStrapMainNoThrottle.Checked;
        _strapTuner.UseIdlePriorityForAlts = cmbStrapAltPriority.SelectedIndex == 1;
        _strapTuner.ReserveCoresForMain = chkStrapReserveCores.Checked;
        _strapTuner.ReservedCoreCount = (int)nudStrapReservedCores.Value;
        _strapTuner.EnablePeriodicTrim = chkStrapPeriodicTrim.Checked;
        _strapTuner.TrimIntervalSeconds = (int)nudStrapTrimInterval.Value;

        _strapSettings.MainPriority = mainPriority;
        _strapSettings.DisableMainPowerThrottling = chkStrapMainNoThrottle.Checked;
        _strapSettings.AltIdlePriority = cmbStrapAltPriority.SelectedIndex == 1;
        _strapSettings.ReserveCores = chkStrapReserveCores.Checked;
        _strapSettings.ReservedCoreCount = (int)nudStrapReservedCores.Value;
        _strapSettings.PeriodicTrim = chkStrapPeriodicTrim.Checked;
        _strapSettings.TrimIntervalSeconds = (int)nudStrapTrimInterval.Value;
        SaveStrapSettings();

        UpdateStrapCoreInfo();
    }

    private void UpdateStrapCoreInfo()
    {
        int cores = Environment.ProcessorCount;
        int reserved = (int)nudStrapReservedCores.Value;
        IntPtr mask = ProcessTuner.GetAltAffinityMask(reserved);

        lblStrapCoreInfo.Text = mask == IntPtr.Zero
            ? cores + " logical cores: too few to reserve " + reserved + " (alts keep every core)."
            : cores + " logical cores. Alts use " + reserved + "-" + (Math.Min(cores, 64) - 1) +
              "; 0-" + (reserved - 1) + " stay free for Windows and Main.";
    }

    private void BtnStrapTrimNow_Click(object? sender, EventArgs e)
    {
        if (_strapTuner == null) return;

        Cursor = Cursors.WaitCursor;
        try
        {
            (int trimmed, long savedMb) = _strapTuner.TrimAllAltsNow();
            lblStatus.Text = "Trimmed " + trimmed + " alt client(s), about " + savedMb.ToString("N0") + " MB freed.";
        }
        finally
        {
            Cursor = Cursors.Default;
        }

        RefreshStrapPerformancePage();
    }

    // =====================================================================
    // Automation & Watchdog handlers
    // =====================================================================

    private void StrapWatchdogToggle_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi) return;

        _strapSettings.ClientWatchdog = chkStrapClientWatchdog.Checked;
        _strapSettings.StaleLogWatchdog = chkStrapStaleLog.Checked;
        _processes.EnableClientWatchdog = chkStrapClientWatchdog.Checked;
        ProcessHelper.EnableStaleLogWatchdog = chkStrapStaleLog.Checked;
        chkStrapStaleLog.Enabled = chkStrapClientWatchdog.Checked;
        SaveStrapSettings();

        lblStatus.Text = "Client watchdog " + (chkStrapClientWatchdog.Checked ? "on" : "off") +
                         ", stale-log check " + (chkStrapStaleLog.Checked ? "on" : "off") + ".";
    }

    // =====================================================================
    // Mirrors of existing checkboxes
    // =====================================================================

    /// <summary>A strap mirror changed: set the original, whose own handler saves settings.json.</summary>
    private void PushStrapMirror(CheckBox mirror, CheckBox original)
    {
        if (_strapLoadingUi || _strapSyncingMirrors) return;
        if (original.Checked == mirror.Checked) return;

        _strapSyncingMirrors = true;
        try
        {
            original.Checked = mirror.Checked;
        }
        finally
        {
            _strapSyncingMirrors = false;
        }
    }

    /// <summary>The original changed (from anywhere): update the strap mirror silently.</summary>
    private void MirrorStrapCheck(CheckBox? mirror, CheckBox original)
    {
        if (mirror == null || _strapSyncingMirrors || mirror.Checked == original.Checked) return;

        _strapSyncingMirrors = true;
        try
        {
            mirror.Checked = original.Checked;
        }
        finally
        {
            _strapSyncingMirrors = false;
        }
    }

    private void StrapOriginalDarkMode_CheckedChanged(object? sender, EventArgs e)
    {
        MirrorStrapCheck(chkStrapDark, chkDarkMode);

        // Form1's handler (subscribed first) has just re-themed every control; put the strap
        // colors back on the shell and the new pages.
        ReapplyStrapChrome();
        ApplyStrapDensity();
        ApplyStrapScrollbars();
    }

    // =====================================================================
    // Appearance & Behavior handlers
    // =====================================================================

    private void SetStrapAccent(Color color, bool explicitChoice = true)
    {
        StrapPalette.Accent = color;
        _strapSettings.AccentArgb = color.ToArgb();
        _strapSettings.AccentExplicit = explicitChoice; // Phase 10: Reset to Default clears it.
        SaveStrapSettings();
        ReapplyStrapChrome();
        UpdateStrapSwatches(); // After the chrome pass: the theme name label is drawn in the accent.
        OnYtzDesignChanged(); // Phase 10: icons, branded Roblox windows and the Roblox client tint.
    }

    private void UpdateStrapSwatches()
    {
        int accent = StrapPalette.Accent.ToArgb();
        foreach (StrapSwatch swatch in _strapSwatches)
        {
            swatch.Selected = swatch.SwatchColor.ToArgb() == accent;
        }

        if (lblStrapAccentName != null)
        {
            lblStrapAccentName.Text = StrapPalette.AccentThemeName(StrapPalette.Accent);
            lblStrapAccentName.ForeColor = StrapPalette.Accent;
        }
    }

    private void BtnStrapCustomAccent_Click(object? sender, EventArgs e)
    {
        using var dialog = new ColorDialog
        {
            Color = StrapPalette.Accent,
            FullOpen = true,
            AnyColor = true
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            SetStrapAccent(dialog.Color);
        }
    }
    // === PART 4 OF 5: END ===
    // === PART 5 OF 5: START ===
    private void StrapDensity_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi) return;

        _strapSettings.CompactRows = segStrapDensity.SelectedIndex == 1;
        SaveStrapSettings();
        ApplyStrapDensity();
    }

    private void StrapAppearanceToggle_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi) return;

        _strapSettings.RememberSection = chkStrapRememberSection.Checked;
        _strapSettings.BootstrapSplash = chkStrapBootSplash.Checked;
        SaveStrapSettings();
    }

    /// <summary>Row height for every grid: 22 px (compact) or 28 px (comfortable), DPI scaled.</summary>
    private void ApplyStrapDensity()
    {
        int height = S(_strapSettings.CompactRows ? 22 : 28);

        foreach (DataGridView grid in new[] { dgvDashboard, dgvServers, dgvLifetimeStats, dgvStrapClients, dgvStrapSessions }
                     .Concat(YtzPhase6Grids()))
        {
            if (grid == null) continue;

            try
            {
                grid.RowTemplate.Height = height;
                foreach (DataGridViewRow row in grid.Rows)
                {
                    row.Height = height;
                }
            }
            catch
            {
                // A grid in the middle of a refresh; the next refresh uses RowTemplate.
            }
        }
    }

    /// <summary>Dark scroll bars on scrollable controls while Dark Mode is on.</summary>
    private void ApplyStrapScrollbars()
    {
        bool dark = chkDarkMode.Checked;

        // The strap pages are always dark.
        StrapUi.ApplyScrollbarTheme(txtStrapFlagsJson, true);
        StrapUi.ApplyScrollbarTheme(dgvStrapClients, true);
        StrapUi.ApplyScrollbarTheme(tabStrapEngine, true);
        StrapUi.ApplyScrollbarTheme(tabStrapPerformance, true);
        StrapUi.ApplyScrollbarTheme(tabStrapWatchdog, true);
        StrapUi.ApplyScrollbarTheme(tabStrapAppearance, true);
        StrapUi.ApplyScrollbarTheme(tabStrapMods, true);
        StrapUi.ApplyScrollbarTheme(tabStrapAbout, true);
        StrapUi.ApplyScrollbarTheme(tabStrapSessions, true);
        StrapUi.ApplyScrollbarTheme(dgvStrapSessions, true);
        foreach (DataGridView grid in YtzPhase6Grids()) StrapUi.ApplyScrollbarTheme(grid, true);

        foreach (Control control in new Control[] { lstAccounts, lstGames, lstPlayers, dgvDashboard, dgvServers, dgvLifetimeStats, txtMacro, txtCustomMacro })
        {
            StrapUi.ApplyScrollbarTheme(control, dark);
        }
    }

    /// <summary>
    /// Puts the strap colors back on the sidebar, header and the new pages (ThemeManager walks
    /// the whole form when Dark Mode changes). Existing pages keep ThemeManager's styling.
    /// </summary>
    private void ReapplyStrapChrome()
    {
        if (!_strapBuilt) return;

        pnlStrapSidebar.BackColor = StrapPalette.Surface;
        pnlStrapFooter.BackColor = StrapPalette.Surface;
        pnlStrapHeader.BackColor = YtzHeaderBackColor; // v1.5: gold tint while the update banner is up.
        pnlStrapContent.BackColor = StrapPalette.Base;
        pnlStrapPageHost.BackColor = StrapPalette.Base;

        foreach (Control root in new Control[] { pnlStrapSidebar, pnlStrapHeader, tabStrapEngine, tabStrapPerformance, tabStrapWatchdog, tabStrapAppearance, tabStrapMods, tabStrapAbout, tabStrapSessions })
        {
            ReapplyStrapChromeTo(root);
        }

        // Phase 5: the YTZStrap cards on the classic Launcher and Accounts pages.
        foreach (Control root in YtzChromeRoots())
        {
            ReapplyStrapChromeTo(root);
        }

        ThemeManager.StyleDataGridView(dgvStrapClients, true);
        dgvStrapClients.BackgroundColor = StrapPalette.Surface;
        ThemeManager.StyleDataGridView(dgvStrapSessions, true);
        dgvStrapSessions.BackgroundColor = StrapPalette.Surface;
        StyleYtzPhase6Grids();
        ReapplyYtzV24Chrome(); // v2.4: Repair Wizard
        ReapplyYtzV25Chrome(); // v2.5: Diagnostics
        ReapplyYtzMaintenanceChrome(); // v2.5: Maintenance
        ReapplyYtzHistoryChrome();     // v2.6: History
        ReapplyYtzGamingChrome();      // v2.7: Gaming Performance, GPU & Profiles
        ReapplyYtzV28Chrome();         // v2.8: Intelligence, Graphics, Launch Method, Privacy & Security
        ReapplyYtzV29Chrome();         // v2.9: Compatibility, Insights, Transparency
        ReapplyYtzV30Chrome();         // v3.0: Launches, Audit, Network, Data, Changes

        pnlStrapSidebar.Invalidate(true);
        pnlStrapHeader.Invalidate(true);
        tabMain.SelectedTab?.Invalidate(true);
    }

    private static void ReapplyStrapChromeTo(Control control)
    {
        switch (control)
        {
            case TabPage page:
                page.BackColor = StrapPalette.Base;
                page.ForeColor = StrapPalette.Text;
                break;

            case StrapCard card:
                card.BackColor = StrapPalette.Surface;
                card.Invalidate();
                break;

            case StrapControlBase custom:
                custom.Invalidate();
                break;

            case Label label:
                string tag = label.Tag as string ?? "text";
                if (tag != "dynamic")
                {
                    label.ForeColor = tag == "muted" ? StrapPalette.Muted : StrapPalette.Text;
                }
                break;

            case CheckBox check:
                StyleStrapCheck(check);
                break;

            case TextBox:
            case NumericUpDown:
            case ComboBox:
                StyleStrapInput(control);
                break;
        }

        foreach (Control child in control.Controls)
        {
            ReapplyStrapChromeTo(child);
        }
    }
    // === PART 5 OF 5: END ===
    // === PART 6 OF 6 (Phase 2): START ===

    // =====================================================================
    // Phase 2 page: Mods & Textures
    // =====================================================================

    private DateTime _strapModsRefreshUtc = DateTime.MinValue;

    private void BuildStrapModsPage()
    {
        tabStrapMods = NewStrapPage("tabStrapMods", "Mods & Textures");

        // ---- Mods folder ----
        StrapCard mods = NewStrapCard(tabStrapMods, "Mods Folder",
            "StrapData\\Mods mirrors Roblox's content\\ folder (fonts, sounds, textures...)",
            new Rectangle(S(16), S(16), S(470), S(232)));
        int top = 60;

        chkStrapModsEnabled = AddStrapCheck(mods, "Apply the Mods folder to Roblox (every launch)", 16, top, 430);
        lblStrapModsVersion = AddStrapLabel(mods, "Roblox version: --", 16, top + 32, 438, muted: true);
        lblStrapModsFiles = AddStrapLabel(mods, "--", 16, top + 56, 438, muted: true);
        AddStrapLabel(mods, "Applied now", 16, top + 86, 100, muted: true);
        pillStrapModsProfile = new StrapPill { Location = new Point(S(120), S(top + 84)), Height = S(22) };
        pillStrapModsProfile.SetState("VANILLA", StrapPalette.Muted);
        mods.Controls.Add(pillStrapModsProfile);

        btnStrapOpenMods = AddStrapButton(mods, "Open Mods Folder", 16, top + 124, 180);
        btnStrapApplyMods = AddStrapButton(mods, "Apply Now", 206, top + 124, 130, StrapButton.ButtonKind.Secondary);

        chkStrapModsEnabled.CheckedChanged += StrapModsToggle_Changed;
        btnStrapOpenMods.Click += (_, _) => OpenStrapFolder(_strapMods?.ModsFolder);
        btnStrapApplyMods.Click += async (_, _) => await ApplyStrapModsNowAsync("Apply Now");

        // ---- Potato stripper ----
        StrapCard potato = cardStrapPotato = NewStrapCard(tabStrapMods, "Multi-Alt Potato Texture Stripper",
            "1x1 neutral textures for alts: less RAM and VRAM per client",
            new Rectangle(S(498), S(16), S(470), S(232)));

        chkStrapPotato = AddStrapCheck(potato, "Strip textures in Multi-Alt mode (Mods-Potato)", 16, top, 430);
        lblStrapPotatoInfo = AddStrapLabel(potato, "--", 16, top + 32, 438, muted: true, StrapFonts.Small, height: 34);
        lblStrapPotatoInfo.Tag = "dynamic";
        AddStrapLabel(potato,
            "Main launches keep vanilla textures. Interface images, fonts and cursors are never stripped. Switches automatically right before each launch.",
            16, top + 70, 438, muted: true, StrapFonts.Small, height: 46);

        btnStrapGeneratePotato = AddStrapButton(potato, "Generate Potato Textures", 16, top + 124, 206);
        btnStrapApplyPotato = AddStrapButton(potato, "Apply Potato Textures Now", 232, top + 124, 222,
            StrapButton.ButtonKind.Secondary);
        // Phase 6: "Open Mods-Potato" became the Mod Files card's Open Folder button.

        chkStrapPotato.CheckedChanged += StrapPotatoToggle_Changed;
        btnStrapGeneratePotato.Click += async (_, _) => await GenerateStrapPotatoAsync();
        btnStrapApplyPotato.Click += async (_, _) => await ApplyStrapPotatoNowAsync();

        _strapTips?.SetToolTip(btnStrapGeneratePotato,
            "Generates (or refreshes) Mods-Potato from the vanilla textures, then applies the active profile.");
        _strapTips?.SetToolTip(btnStrapApplyPotato,
            "Test: copies Mods-Potato over content\\ now, even with one or no client and the stripper off (generates the set first if needed). " +
            "Undo with Restore Vanilla Assets, or Apply Now / the next launch to return to the active profile.");

        _strapTips?.SetToolTip(chkStrapPotato,
            "With 2+ clients (or a group launch) the Multi-Alt profile copies Mods-Potato over content\\. The content folder is shared by every client of that Roblox version, so a running Main client may pick up potato textures for assets it loads afterwards.");

        // ---- Backup & restore ----
        // Phase 6: Backup & Restore and Mod Files side by side, filling the rest of the page.
        StrapCard backup = NewStrapCard(tabStrapMods, "Vanilla Backup & Restore",
            "Originals kept in ModsBackup\\<version>\\, SHA-256 checked",
            new Rectangle(S(16), S(260), S(470), S(300)));

        lblStrapBackupInfo = AddStrapLabel(backup, "--", 16, 58, 438, height: 38);
        btnStrapRestoreVanilla = AddStrapButton(backup, "Restore Vanilla Assets", 16, 102, 200, StrapButton.ButtonKind.Danger);
        btnStrapOpenBackup = AddStrapButton(backup, "Open Backup Folder", 226, 102, 180, StrapButton.ButtonKind.Secondary);
        lblStrapModsNote = AddStrapLabel(backup, string.Empty, 16, 146, 438, muted: true, StrapFonts.Small, height: 36);
        lblStrapModsNote.Tag = "dynamic";
        AddStrapLabel(backup,
            "•  Before a mod or potato file replaces a Roblox file, the original is copied to ModsBackup.\n" +
            "•  Restore copies every original back and checks each one's SHA-256 first.\n" +
            "•  Restore also turns off Apply Mods and the Potato Stripper.",
            16, 190, 438, muted: true, StrapFonts.Small, height: 94);

        BuildYtzModFilesCard(tabStrapMods, new Rectangle(498, 260, 470, 300));

        btnStrapRestoreVanilla.Click += async (_, _) => await RestoreStrapVanillaAsync();
        btnStrapOpenBackup.Click += (_, _) => OpenStrapFolder(_strapMods?.BackupRoot);
    }

    private void RefreshStrapModsPage(bool force = false)
    {
        if (_strapMods == null || _strapModsBusy) return;

        DateTime now = DateTime.UtcNow;
        if (!force && (now - _strapModsRefreshUtc).TotalSeconds < 4) return;
        _strapModsRefreshUtc = now;

        ModStatus status = _strapMods.GetStatus();

        lblStrapModsVersion.Text = "Roblox version: " + (status.VersionHash ?? "not found (install or launch Roblox once)");
        lblStrapModsFiles.Text = status.ModFileCount + " file(s) in Mods  ·  " + status.PotatoFileCount + " in Mods-Potato";

        switch (status.AppliedProfile)
        {
            case "Multi-Alt Potato":
                pillStrapModsProfile.SetState("MULTI-ALT POTATO", StrapPalette.Amber);
                break;
            case "Vanilla":
                pillStrapModsProfile.SetState("VANILLA", StrapPalette.Muted);
                break;
            default:
                pillStrapModsProfile.SetState("MAIN + MODS", StrapPalette.Emerald);
                break;
        }

        if (status.PotatoVersionHash == null)
        {
            lblStrapPotatoInfo.Text = "No potato set yet: press Generate / Refresh Potato Textures.";
            lblStrapPotatoInfo.ForeColor = chkStrapPotato.Checked ? StrapPalette.Amber : StrapPalette.Muted;
        }
        else if (status.VersionHash != null &&
                 !string.Equals(status.PotatoVersionHash, status.VersionHash, StringComparison.OrdinalIgnoreCase))
        {
            lblStrapPotatoInfo.Text = "The potato set was made for " + status.PotatoVersionHash + "; Roblox updated, so refresh it.";
            lblStrapPotatoInfo.ForeColor = StrapPalette.Amber;
        }
        else
        {
            lblStrapPotatoInfo.Text = "Potato set ready: " + status.PotatoFileCount + " file(s) for " + status.PotatoVersionHash + ".";
            lblStrapPotatoInfo.ForeColor = chkStrapPotato.Checked ? StrapPalette.Emerald : StrapPalette.Muted;
        }

        lblStrapBackupInfo.Text = status.BackedUpCount > 0
            ? status.BackedUpCount + " vanilla file(s) backed up and SHA-256 verified for " + status.VersionHash + "."
            : "Nothing backed up: content\\ is vanilla for this Roblox version.";

        if (lblStrapModsNote.ForeColor != StrapPalette.Coral)
        {
            lblStrapModsNote.Text = status.LastNote;
            lblStrapModsNote.ForeColor = StrapPalette.Muted;
        }
    }

    private FlagProfileKind CurrentStrapModProfile()
    {
        return _strapEngine?.ResolveActiveProfile(0) ?? FlagProfileKind.SingleAccountMain;
    }

    private void SetStrapModsButtonsEnabled(bool enabled)
    {
        foreach (Control control in new Control[]
                 {
                     btnStrapApplyMods, btnStrapGeneratePotato, btnStrapApplyPotato, btnStrapRestoreVanilla,
                     chkStrapModsEnabled, chkStrapPotato
                 })
        {
            control.Enabled = enabled;
        }
    }

    /// <summary>Runs a mods operation on a worker thread with the page buttons disabled.</summary>
    private async Task RunStrapModsOperationAsync(string busyText, Func<AssetModManager, (string Note, bool Success)> operation)
    {
        if (_strapMods == null || _strapModsBusy) return;

        AssetModManager mods = _strapMods;
        _strapModsBusy = true;
        SetStrapModsButtonsEnabled(false);
        lblStrapModsNote.Text = busyText;
        lblStrapModsNote.ForeColor = StrapPalette.Muted;
        Cursor = Cursors.AppStarting;

        try
        {
            (string note, bool success) = await Task.Run(() => operation(mods));
            lblStrapModsNote.Text = note;
            lblStrapModsNote.ForeColor = success ? StrapPalette.Emerald : StrapPalette.Coral;
            lblStatus.Text = note;
        }
        catch (Exception ex)
        {
            lblStrapModsNote.Text = "Mods operation failed: " + ex.Message;
            lblStrapModsNote.ForeColor = StrapPalette.Coral;
        }
        finally
        {
            _strapModsBusy = false;
            Cursor = Cursors.Default;

            if (!IsDisposed)
            {
                SetStrapModsButtonsEnabled(true);
                RefreshStrapModsPage(force: true);
            }
        }
    }

    private Task ApplyStrapModsNowAsync(string reason)
    {
        FlagProfileKind kind = CurrentStrapModProfile();
        return RunStrapModsOperationAsync("Applying mods for " + kind + "…", mods =>
        {
            ModApplyResult result = mods.ApplyProfile(kind, reason);
            return (result.Note, result.Success);
        });
    }

    private void StrapModsToggle_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi || _strapMods == null) return;

        _strapSettings.ModsEnabled = chkStrapModsEnabled.Checked;
        _strapMods.ModsEnabled = chkStrapModsEnabled.Checked;
        SaveStrapSettings();
        _ = ApplyStrapModsNowAsync(chkStrapModsEnabled.Checked ? "Mods on" : "Mods off");
    }

    private void StrapPotatoToggle_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi || _strapMods == null) return;

        bool enabled = chkStrapPotato.Checked;
        _strapSettings.PotatoStripperEnabled = enabled;
        _strapMods.PotatoEnabled = enabled;
        SaveStrapSettings();

        FlagProfileKind kind = CurrentStrapModProfile();
        _ = RunStrapModsOperationAsync(enabled ? "Preparing the potato set…" : "Turning the potato set off…", mods =>
        {
            string prefix = string.Empty;

            if (enabled)
            {
                ModStatus status = mods.GetStatus();
                if (status.PotatoVersionHash == null ||
                    !string.Equals(status.PotatoVersionHash, status.VersionHash, StringComparison.OrdinalIgnoreCase))
                {
                    PotatoGenerateResult generated = mods.GeneratePotatoTextures();
                    if (!generated.Success) return (generated.Note, false);
                    prefix = generated.Note + "  ";
                }
            }

            ModApplyResult result = mods.ApplyProfile(kind, enabled ? "Potato on" : "Potato off");
            return (prefix + result.Note, result.Success);
        });
    }

    private Task GenerateStrapPotatoAsync()
    {
        FlagProfileKind kind = CurrentStrapModProfile();
        return RunStrapModsOperationAsync("Generating potato textures from the vanilla files…", mods =>
        {
            PotatoGenerateResult generated = mods.GeneratePotatoTextures();
            if (!generated.Success) return (generated.Note, false);

            ModApplyResult result = mods.ApplyProfile(kind, "potato refresh");
            return (generated.Note + "  " + result.Note, result.Success);
        });
    }

    /// <summary>
    /// Manual test of the potato set: generates it first when it is missing or from an older
    /// Roblox version, then copies it over content\ now (Mods\ underneath when enabled).
    /// </summary>
    private Task ApplyStrapPotatoNowAsync()
    {
        return RunStrapModsOperationAsync("Applying potato textures (manual test)…", mods =>
        {
            string prefix = string.Empty;
            ModStatus status = mods.GetStatus();

            if (status.PotatoVersionHash == null ||
                !string.Equals(status.PotatoVersionHash, status.VersionHash, StringComparison.OrdinalIgnoreCase))
            {
                PotatoGenerateResult generated = mods.GeneratePotatoTextures();
                if (!generated.Success) return (generated.Note, false);
                prefix = generated.Note + "  ";
            }

            ModApplyResult result = mods.ApplyPotatoNow();
            string note = prefix + result.Note;

            if (result.Success && !mods.PotatoEnabled)
            {
                note += "  The stripper is off, so the next launch or Apply Now puts the active profile back.";
            }

            return (note, result.Success);
        });
    }

    private async Task RestoreStrapVanillaAsync()
    {
        if (_strapMods == null || _strapModsBusy) return;

        DialogResult answer = MessageBox.Show(
            "Put every Roblox file Strap changed back to its SHA-256 verified vanilla copy and remove files mods added?\n\n" +
            "\"Apply the Mods folder\" and the Potato Texture Stripper are turned off, so the next launch stays vanilla. " +
            "Your Mods and Mods-Potato folders are not deleted.",
            "Restore Vanilla Assets", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        _strapLoadingUi = true;
        try
        {
            chkStrapModsEnabled.Checked = false;
            chkStrapPotato.Checked = false;
        }
        finally
        {
            _strapLoadingUi = false;
        }

        _strapSettings.ModsEnabled = false;
        _strapSettings.PotatoStripperEnabled = false;
        _strapMods.ModsEnabled = false;
        _strapMods.PotatoEnabled = false;
        SaveStrapSettings();

        await RunStrapModsOperationAsync("Restoring vanilla assets…", mods =>
        {
            ModApplyResult result = mods.RestoreVanilla();
            return (result.Note, result.Success);
        });
    }

    /// <summary>ProcessHelper.AllClientsClosed: follow the profile again (normally back to Main).</summary>
    private void StrapAllClientsClosed()
    {
        AssetModManager? mods = _strapMods;
        if (mods == null || _strapModsBusy) return;

        // Phase 4: a Safe Mode launch is under way: content\ stays vanilla for it.
        if (_strapSafeLaunchRunning || mods.SafeModeArmed) return;

        FlagProfileKind kind = CurrentStrapModProfile();
        _ = Task.Run(() => mods.ApplyProfile(kind, "all clients closed", 3000));
    }

    private void OpenStrapFolder(string? folder)
    {
        if (string.IsNullOrEmpty(folder)) return;

        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "\"" + folder + "\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Could not open the folder: " + ex.Message;
        }
    }

    // =====================================================================
    // Phase 2: bootstrapper (splash + roblox-player: protocol)
    // =====================================================================

    /// <summary>
    /// The splash is for Single-Account Main launches: the option is on, no group action runs
    /// and the engine would pick SingleAccountMain for this one extra client.
    /// </summary>
    private bool ShouldShowStrapBootstrapSplash()
    {
        return _strapBuilt && _strapEngine != null && _strapSettings.BootstrapSplash && !_groupActionRunning &&
               _strapEngine.ResolveActiveProfile(1) == FlagProfileKind.SingleAccountMain;
    }

    /// <summary>
    /// LaunchTargetAndTrackAsync inside the bootstrapper splash. Returns false when the user
    /// cancelled before the launch started; launch errors are thrown to the caller as before.
    /// </summary>
    private async Task<bool> LaunchWithStrapSplashAsync(SavedAccount account, LaunchTarget target, bool autoMinimize)
    {
        FlagWatchdogEngine? engine = _strapEngine;
        AssetModManager? mods = _strapMods;

        BootstrapOutcome outcome = await BootstrapLauncher.RunWithSplashAsync(this,
            "Bootstrapper  ·  Single-Account Main  ·  " + account.Alias,
            async (splash, ct) =>
            {
                splash.SetStep(0, BootstrapLauncher.StepCheckClient);
                bool ready = await RobloxLauncher.TryUpdateClientAsync(ct);
                ct.ThrowIfCancellationRequested();
                splash.SetStatus(ready ? "Roblox client is ready." : "Roblox client check did not finish; launching anyway.");

                // v1.4: 2. Mods (incl. Sound Pack Studio slots), the loading screen and the UI tint.
                FlagProfileKind kind = engine?.ResolveActiveProfile(1) ?? FlagProfileKind.SingleAccountMain;
                LoadingScreenManager? loading = _ytzLoading;
                ClientThemeSyncManager? theme = _ytzClientTheme;
                bool safeMode = engine?.SafeModeActive == true;

                splash.SetStep(1, BootstrapLauncher.StepSyncUi);
                string uiNote = await Task.Run(() =>
                {
                    var parts = new List<string>();

                    if (mods != null)
                    {
                        ModApplyResult applied = mods.ApplyProfile(kind, "bootstrapper");
                        parts.Add(applied.Success ? "Mods & sounds: " + (applied.Copied + applied.Unchanged) + " file(s)" : applied.Note);
                    }

                    if (loading != null)
                    {
                        LoadingApplyResult screen = safeMode ? loading.RestoreVanilla("Safe Mode") : loading.EnsureSelectedApplied("bootstrapper");
                        parts.Add(screen.NothingToDo ? "Loading screen: " + loading.SelectedPreset : screen.Note);
                    }

                    if (theme != null)
                    {
                        ClientThemeResult tint = theme.EnsureForLaunch("bootstrapper");
                        parts.Add(tint.Tinted + tint.Restored + tint.Failed > 0 ? tint.Note : "Gold UI & fonts in place");
                    }

                    return string.Join("  ·  ", parts);
                }, ct);

                splash.SetStatus(uiNote);
                ct.ThrowIfCancellationRequested();

                // v1.4: 3. The skybox and FastFlags.
                SkyboxManager? sky = _ytzSky;
                splash.SetStep(2, BootstrapLauncher.StepSkyFlags);
                string note = await Task.Run(() =>
                {
                    var parts = new List<string>();

                    if (sky != null && !safeMode)
                    {
                        SkyApplyResult skyResult = sky.EnsureSelectedApplied("bootstrapper");
                        parts.Add(skyResult.NothingToDo ? "Skybox: " + sky.SelectedPreset : skyResult.Note);
                    }

                    if (engine != null)
                    {
                        FlagSyncResult flags = engine.SyncNow("bootstrapper", 1, engine.SyncNativeFpsCap);
                        parts.Add(flags.Success ? "FastFlags: " + flags.Profile + " (" + flags.FlagsWritten + " flags)" : flags.Note);
                    }

                    return string.Join("  ·  ", parts);
                }, ct);

                splash.SetStatus(note);
                ct.ThrowIfCancellationRequested();

                splash.SetStep(3, BootstrapLauncher.StepConnect);
                splash.LockCancel();
                await LaunchTargetAndTrackAsync(account, target, false, 0, autoMinimize);
            });

        return outcome == BootstrapOutcome.Launched;
    }

    private void StrapProtocolToggle_Changed(object? sender, EventArgs e)
    {
        if (_strapLoadingUi) return;

        bool wanted = chkStrapP2Bootstrapper.Checked;
        bool ok = wanted
            ? BootstrapLauncher.RegisterProtocol(out string message)
            : BootstrapLauncher.UnregisterProtocol(out message);

        if (ok)
        {
            _strapSettings.Phase2Bootstrapper = wanted;
            SaveStrapSettings();
        }
        else
        {
            _strapLoadingUi = true;
            try
            {
                chkStrapP2Bootstrapper.Checked = !wanted;
            }
            finally
            {
                _strapLoadingUi = false;
            }
        }

        lblStatus.Text = message;
        UpdateStrapProtocolState();
    }

    /// <summary>Re-registers roblox-player: when the option is on and Roblox took it back.</summary>
    private void EnsureStrapProtocolRegistration(bool quiet)
    {
        try
        {
            if (_strapSettings.Phase2Bootstrapper && !BootstrapLauncher.IsProtocolRegistered())
            {
                bool ok = BootstrapLauncher.RegisterProtocol(out string message);
                if (!quiet || !ok) lblStatus.Text = message;
            }
        }
        catch
        {
            // Registry access is best effort.
        }

        UpdateStrapProtocolState();
    }

    private void UpdateStrapProtocolState()
    {
        if (lblStrapProtocolState == null) return;

        bool registered = BootstrapLauncher.IsProtocolRegistered();
        string text;
        Color color;

        if (registered)
        {
            text = "Active: Play on Roblox.com opens " + AppBrand.Name + " (" + Path.GetFileName(BootstrapLauncher.ExecutablePath) + ").";
            color = StrapPalette.Emerald;
        }
        else if (_strapSettings.Phase2Bootstrapper)
        {
            text = "Not active: Roblox took the handler back. Strap re-applies it within a minute.";
            color = StrapPalette.Amber;
        }
        else
        {
            text = "Off: Roblox handles roblox-player: links itself.";
            color = StrapPalette.Muted;
        }

        lblStrapProtocolState.Text = text;
        lblStrapProtocolState.ForeColor = color;

        if (lblStrapAboutProtocol != null)
        {
            lblStrapAboutProtocol.Text = registered ? "Registered" : "Not registered";
        }
    }

    // =====================================================================
    // Phase 2 page: About
    // =====================================================================

    private Label lblStrapAboutCredit = null!;

    private static string StrapAppVersion => AppBrand.Version;

    private void BuildStrapAboutPage()
    {
        tabStrapAbout = NewStrapPage("tabStrapAbout", "About");

        // ---- Hero ----
        StrapCard hero = NewStrapCard(tabStrapAbout, string.Empty, string.Empty,
            new Rectangle(S(16), S(16), S(952), S(176)));

        hero.Controls.Add(new StrapLogo { Location = new Point(S(28), S(28)), Size = new Size(S(76), S(76)) });
        AddStrapLabel(hero, AppBrand.WindowTitle, 124, 28, 600, muted: false, StrapFonts.PageTitle);
        AddStrapLabel(hero, AppBrand.Description, 125, 58, 780, muted: true);
        AddStrapLabel(hero, "Version " + AppBrand.DisplayVersion + "  ·  Obsidian Black && Gold, 10 color designs, in-game Roblox UI tint, beginner presets", 125, 82, 780, muted: true, StrapFonts.Small);

        // v1.1: "YTZStrap v1.1 — Built by YTZ / Cooper_jason", in the color design.
        lblStrapAboutCredit = AddStrapLabel(hero, AppBrand.WindowTitle + RobloxWindowBrander.TitleSeparator + AppBrand.Credit, 124, 118, 600, muted: false, StrapFonts.CardTitle);
        lblStrapAboutCredit.Tag = "dynamic";
        lblStrapAboutCredit.ForeColor = StrapPalette.Accent;
        StrapPalette.AccentChanged += (_, _) =>
        {
            if (!lblStrapAboutCredit.IsDisposed) lblStrapAboutCredit.ForeColor = StrapPalette.Accent;
        };

        // v1.3: the license line (full notice on About > License).
        AddStrapLabel(hero, AppBrand.Copyright + "  ·  Free software under " + AppBrand.License +
                            ": forks must stay open source and keep this credit (see About > License).",
            125, 146, 800, muted: true, StrapFonts.Small);

        // ---- Build info ----
        StrapCard build = NewStrapCard(tabStrapAbout, "Build Info", string.Empty,
            new Rectangle(S(16), S(204), S(470), S(292)));
        int top = 46;
        string[] keys = { "App version", "Runtime", "Roblox version", "roblox-player:", "Data folder" };
        for (int i = 0; i < keys.Length; i++)
        {
            AddStrapLabel(build, keys[i], 16, top + i * 28, 120, muted: true);
        }

        AddStrapLabel(build, AppBrand.DisplayVersion, 140, top, 314);
        AddStrapLabel(build, System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, 140, top + 28, 314);
        lblStrapAboutRoblox = AddStrapLabel(build, "--", 140, top + 56, 314);
        lblStrapAboutProtocol = AddStrapLabel(build, "--", 140, top + 84, 314);
        Label data = AddStrapLabel(build, FlagWatchdogEngine.StrapDataFolderName + "\\", 140, top + 112, 314);
        _strapTips?.SetToolTip(data, Path.Combine(AppContext.BaseDirectory, FlagWatchdogEngine.StrapDataFolderName));

        // ---- What's inside ----
        StrapCard inside = NewStrapCard(tabStrapAbout, "What's Inside", string.Empty,
            new Rectangle(S(498), S(204), S(470), S(292)));
        AddStrapLabel(inside,
            "•  Phase 1: dark shell, FastFlag watchdog, process tuner, 75 s stale-log Auto-Rejoin.\n" +
            "•  Phase 2: bootstrapper, roblox-player: handler, Mods, Potato Stripper, SHA-256 backups.\n" +
            "•  Phase 3: live server tracker and Discord Rich Presence.\n" +
            "•  Phase 4: allowlist validator, Flag Packs, Safe Mode, config backup.\n" +
            "•  Phase 5: dashboard UI, Quick-Join, staggered group launch, live telemetry.\n" +
            "•  Phase 6: window grids, auto-mute for background alts, session && watchdog log.\n" +
            "•  Phase 7: Solo Strap / Multi-Alt Manager modes, Solo Home launcher.\n" +
            "•  Phase 8: Anti-AFK loop (F8), webhook alerts, server filters, tray actions, privacy.\n" +
            "•  Phase 9: skyboxes, cursor && sound slots, render tuner, Auto-Cycle, client health, pins.\n" +
            "•  Phase 10: 10 color designs, Roblox logo && UI tint, branded Roblox windows.\n" +
            "•  v1.2–v2.5: installer, HUD, Presets, Windows tuning, Health, Repair Wizard, Diagnostics.",
            16, 46, 438, muted: true, StrapFonts.Small, height: 236);

        // ---- Phase 4: Config Backup ----
        StrapCard backup = NewStrapCard(tabStrapAbout, "Config Backup",
            "Settings, FastFlag profiles, Flag Packs, Mods, Mods-Potato and the Roblox UI theme backups. Never accounts, cookies, tokens or .dat files.",
            new Rectangle(S(16), S(508), S(952), S(150)));

        btnStrapExportConfig = AddStrapButton(backup, "Export Config Backup (.zip)", 16, 60, 240);
        btnStrapImportConfig = AddStrapButton(backup, "Import Config Backup (.zip)", 266, 60, 240, StrapButton.ButtonKind.Secondary);
        StrapButton openBackups = AddStrapButton(backup, "Open Safety Backups", 516, 60, 180, StrapButton.ButtonKind.Secondary);
        btnStrapExportConfig.Click += async (_, _) => await ExportStrapConfigAsync();
        btnStrapImportConfig.Click += async (_, _) => await ImportStrapConfigAsync();
        openBackups.Click += (_, _) => OpenStrapSafetyBackups();

        lblStrapBackupStatus = AddStrapLabel(backup,
            "Import saves your current config to StrapData\\ConfigBackups\\ first, so it can be undone.",
            16, 104, 920, muted: true, StrapFonts.Small, height: 32);
        lblStrapBackupStatus.Tag = "dynamic";
        lblStrapBackupStatus.ForeColor = StrapPalette.Muted;
    }

    private void RefreshStrapAboutPage()
    {
        // v1.1: the same detector as Client Health (Render & Profiles). The engine's
        // ActiveVersionHash is only set after its first sync, so About used to say "not found"
        // while Client Health showed the installed version-xxxx.
        lblStrapAboutRoblox.Text = DetectInstalledRobloxVersion() ?? _strapEngine?.ActiveVersionHash ?? "Not found";
        lblStrapAboutCredit.ForeColor = StrapPalette.Accent;
        UpdateStrapProtocolState();
    }
}
// === PART 6 OF 6 (Phase 2): END ===