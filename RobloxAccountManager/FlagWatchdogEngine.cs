// === PART 1 OF 3: START ===
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RobloxAccountManager;

/// <summary>
/// Phase 1 (Strap Launcher): which FastFlag profile is written to ClientAppSettings.json.
/// </summary>
public enum FlagProfileKind
{
    /// <summary>"Max Performance / Low Latency" for one client.</summary>
    SingleAccountMain,

    /// <summary>"Multi-Account Farming / Minimal Footprint" for 2+ clients.</summary>
    MultiAltPotato
}

/// <summary>
/// Phase 1: how the active profile is chosen. Auto follows the client count.
/// </summary>
public enum FlagProfileOverride
{
    Auto,
    ForceMain,
    ForceMultiAlt
}

/// <summary>
/// Phase 1: one FastFlag profile as stored in StrapData\flag_profiles.json.
/// </summary>
public sealed class FlagProfile
{
    public FlagProfileKind Kind { get; set; }
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Target FPS. Written as DFIntTaskSchedulerTargetFps and, when enabled, as the
    /// native FramerateCap in GlobalBasicSettings_13.xml (snapped to a value Roblox offers).</summary>
    public int FpsCap { get; set; } = 60;

    /// <summary>The flags exactly as the user sees them in the editor.</summary>
    public JsonObject Flags { get; set; } = new();

    public FlagProfile Clone()
    {
        return new FlagProfile
        {
            Kind = Kind,
            DisplayName = DisplayName,
            FpsCap = FpsCap,
            Flags = (JsonObject)(JsonNode.Parse(Flags.ToJsonString()) ?? new JsonObject())
        };
    }
}

/// <summary>
/// Phase 1: the outcome of one sync pass.
/// </summary>
public sealed record FlagSyncResult(
    bool Success,
    bool Written,
    string? VersionHash,
    FlagProfileKind Profile,
    int FlagsWritten,
    int FlagsSkipped,
    string Note);

/// <summary>Phase 4: one entry of the offline allowlist reference.</summary>
public sealed record FlagAllowlistInfo(string Category, string Description);

/// <summary>Phase 4: one analysed flag (category, plus a description or the reason it is ignored).</summary>
public sealed record FlagAllowlistItem(string Name, string Category, string Note);

/// <summary>Phase 4: Allowlisted (Active) vs Non-Allowlisted (Ignored by Roblox) flags.</summary>
public sealed record FlagAllowlistReport(IReadOnlyList<FlagAllowlistItem> Active, IReadOnlyList<FlagAllowlistItem> Ignored)
{
    public int Total => Active.Count + Ignored.Count;
}

/// <summary>
/// Phase 4: what a sync would write for a profile, without writing anything.
/// </summary>
public sealed record FlagDryRunResult(
    FlagProfileKind Profile,
    string Json,
    int FlagsWritten,
    IReadOnlyList<string> SkippedFlags,
    string? TargetPath,
    string? VersionHash,
    bool WatchdogEnabled,
    bool StrictAllowlist,
    bool SafeMode,
    bool ActiveNow,
    bool InSyncOnDisk);

/// <summary>
/// Phase 1 (Strap Launcher): External, allowlisted FastFlag + config sync watchdog.
/// No memory editing, no DLL injection: it only writes the plain ClientAppSettings.json file
/// that Roblox reads at startup (and, optionally, the FramerateCap entry of
/// GlobalBasicSettings_13.xml).
///
/// - Two profiles (SingleAccountMain, MultiAltPotato) are kept in StrapData\flag_profiles.json
///   next to the executable.
/// - Auto mode picks SingleAccountMain while at most one client is running or desired, and
///   MultiAltPotato as soon as 2+ clients are running/desired or a group/batch launch runs.
///   ProfileOverride can force either profile.
/// - A background timer (WatchIntervalSeconds, 5 to 10 s), a FileSystemWatcher on the Roblox
///   Versions folders (debounced) and InputCoordinator.ClientLaunching (immediately before every
///   client start) keep ClientSettings\ClientAppSettings.json of the active version-&lt;hash&gt;
///   folder (the same folder RobloxLauncher starts RobloxPlayerBeta.exe from) equal to the
///   active profile. A Roblox update that creates a new version folder or overwrites the file is
///   repaired on the next pass.
/// - The JSON is validated (syntax, flag name prefixes, value types) before it is written, and
///   it is written atomically (temp file + replace), so a broken profile never reaches Roblox.
/// - Roblox only honours allowlisted flags since September 2025. With StrictAllowlist on (the
///   default) only allowlisted flags are written; the rest stay in the profile but are skipped.
///
/// RobloxLauncher.cs itself still never writes ClientAppSettings.json; this engine is the only
/// writer while it is enabled. Thread-safe: every public member may be called from any thread.
/// </summary>
public sealed class FlagWatchdogEngine : IDisposable
{
    // ---------- Constants ----------

    public const string ClientSettingsFolderName = "ClientSettings";
    public const string ClientSettingsFileName = "ClientAppSettings.json";
    public const string ProfilesFileName = "flag_profiles.json";
    public const string StrapDataFolderName = "StrapData";
    public const string FpsFlagName = "DFIntTaskSchedulerTargetFps";
    public const string GlobalSettingsFileName = "GlobalBasicSettings_13.xml";

    public const int MinWatchIntervalSeconds = 5;
    public const int MaxWatchIntervalSeconds = 10;
    public const int MinFps = 15;
    public const int MaxFps = 9999;

    private const int DebounceMilliseconds = 1500;
    private const int PreLaunchLockTimeoutMs = 2500;
    private const string RobloxProcessName = "RobloxPlayerBeta";

    /// <summary>
    /// Phase 4: offline reference of the flags Roblox's client allowlist honours (announced
    /// 29 Sep 2025), with a category and a short description for the Engine page. Anything else
    /// in ClientAppSettings.json is silently ignored by the client. Update this table (and only
    /// this table) when Roblox changes the allowlist.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, FlagAllowlistInfo> AllowlistReference =
        new Dictionary<string, FlagAllowlistInfo>(StringComparer.Ordinal)
        {
            // Geometry
            ["DFIntCSGLevelOfDetailSwitchingDistance"] = new("Geometry", "Distance where unions/CSG parts switch level of detail"),
            ["DFIntCSGLevelOfDetailSwitchingDistanceL12"] = new("Geometry", "CSG level-of-detail distance, level 1 to 2"),
            ["DFIntCSGLevelOfDetailSwitchingDistanceL23"] = new("Geometry", "CSG level-of-detail distance, level 2 to 3"),
            ["DFIntCSGLevelOfDetailSwitchingDistanceL34"] = new("Geometry", "CSG level-of-detail distance, level 3 to 4"),

            // Rendering
            ["FIntDebugForceMSAASamples"] = new("Rendering", "Forces the anti-aliasing (MSAA) sample count"),
            ["FFlagDebugGraphicsPreferD3D11"] = new("Rendering", "Prefers the Direct3D 11 graphics API"),
            ["FFlagDebugGraphicsPreferVulkan"] = new("Rendering", "Prefers the Vulkan graphics API"),
            ["FFlagDebugGraphicsPreferOpenGL"] = new("Rendering", "Prefers the OpenGL graphics API"),
            ["DFIntDebugFRMQualityLevelOverride"] = new("Rendering", "Forces the graphics quality level"),
            ["FIntFRMMaxGrassDistance"] = new("Rendering", "Maximum grass draw distance (0 = no grass)"),
            ["FIntFRMMinGrassDistance"] = new("Rendering", "Minimum grass draw distance"),

            // Lighting & sky
            ["FFlagDebugSkyGray"] = new("Lighting", "Replaces the skybox with flat gray"),
            ["DFFlagDebugPauseVoxelizer"] = new("Lighting", "Pauses the lighting voxelizer (lighting stops updating)"),

            // Textures
            ["DFFlagTextureQualityOverrideEnabled"] = new("Textures", "Turns the fixed texture quality on"),
            ["DFIntTextureQualityOverride"] = new("Textures", "Fixed texture quality (0 lowest to 3 highest)"),

            // User interface & fullscreen
            ["FFlagHandleAltEnterFullscreenManually"] = new("UI & Fullscreen", "How Alt+Enter switches fullscreen"),
            ["DFFlagDisableDPIScale"] = new("UI & Fullscreen", "Renders at physical pixels (no Windows DPI scaling)"),
            ["FIntGrassMovementReducedMotionFactor"] = new("UI & Fullscreen", "Grass movement for reduced motion")
        };

    /// <summary>The allowlisted flag names (the keys of AllowlistReference).</summary>
    public static readonly IReadOnlySet<string> RobloxAllowlist =
        new HashSet<string>(AllowlistReference.Keys, StringComparer.Ordinal);

    /// <summary>
    /// Phase 4: why well-known flags outside the allowlist do nothing, so the Engine page can
    /// explain them (FPS, telemetry, lighting technology). Prefix matches.
    /// </summary>
    private static readonly (string Prefix, string Category, string Reason)[] KnownIgnoredFlags =
    {
        ("DFIntTaskSchedulerTargetFps", "FPS", "retired in v2.7 and never written: the FPS cap uses Roblox's own Maximum Frame Rate"),
        ("FFlagTaskSchedulerLimitTargetFps", "FPS", "retired in v2.7 and never written: the FPS cap uses Roblox's own Maximum Frame Rate"),
        ("FFlagDebugDisableTelemetry", "Telemetry", "not allowlisted: telemetry flags are ignored by Roblox"),
        ("FFlagDebugForceFutureIsBright", "Lighting", "not allowlisted: lighting technology cannot be forced"),
        ("DFFlagDebugRenderForceTechnology", "Lighting", "not allowlisted: lighting technology cannot be forced")
    };

    /// <summary>
    /// Phase 4: splits flag names into Allowlisted (written and honoured by Roblox) and
    /// Non-Allowlisted (ignored by Roblox; also skipped while Strict Allowlist is on).
    /// </summary>
    public static FlagAllowlistReport AnalyzeAllowlist(IEnumerable<string> flagNames)
    {
        var active = new List<FlagAllowlistItem>();
        var ignored = new List<FlagAllowlistItem>();

        foreach (string raw in flagNames)
        {
            string name = raw.Trim();
            if (name.Length == 0) continue;

            if (AllowlistReference.TryGetValue(name, out FlagAllowlistInfo? info))
            {
                active.Add(new FlagAllowlistItem(name, info.Category, info.Description));
                continue;
            }

            (string Prefix, string Category, string Reason) known =
                KnownIgnoredFlags.FirstOrDefault(k => name.StartsWith(k.Prefix, StringComparison.Ordinal));

            ignored.Add(known.Prefix != null
                ? new FlagAllowlistItem(name, known.Category, known.Reason)
                : new FlagAllowlistItem(name, "Other", "not on Roblox's allowlist: ignored by the client"));
        }

        return new FlagAllowlistReport(active, ignored);
    }

    /// <summary>
    /// The FramerateCap values Roblox's Maximum Frame Rate menu offers. The native cap is
    /// snapped to the nearest one so the client never sees an unexpected value.
    /// </summary>
    private static readonly int[] NativeFramerateCaps = { 30, 60, 75, 120, 144, 165, 240 };

    private static readonly Regex FlagNameRegex = new(
        "^(?:D|S)?F(?:Flag|Int|String|Log)[A-Za-z0-9_]+$",
        RegexOptions.CultureInvariant);

    private static readonly Regex FramerateCapRegex = new(
        "(<int\\s+name=\"FramerateCap\"\\s*>)[^<]*(</int>)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    // ---------- State ----------

    private readonly object _syncLock = new();
    private readonly object _profileLock = new();
    private readonly string _dataFolder;
    private readonly string _profilesPath;
    private readonly Dictionary<FlagProfileKind, FlagProfile> _profiles = new();
    private readonly List<FileSystemWatcher> _watchers = new();

    private System.Threading.Timer? _pollTimer;
    private System.Threading.Timer? _debounceTimer;
    private bool _started;
    private bool _disposed;

    private int _desiredClientCount;
    private int _batchLaunchActive;
    private int _watchIntervalSeconds = 7;
    private int _profileOverride = (int)FlagProfileOverride.Auto;
    private int _enabled = 1;
    private int _strictAllowlist = 1;
    private int _syncNativeFpsCap = 1;

    private string? _lastWrittenProfileSignature;

    // Phase 4: Safe Mode (one launch with no FastFlags)
    private const string SafeModeBackupSuffix = ".strap-safemode-backup";
    private int _safeModeArmed;
    private long _safeModeHoldUntilTicks;
    private string? _safeModeBackupFile;
    private string? _safeModeBackupTarget;

    public FlagWatchdogEngine(string? dataFolder = null)
    {
        _dataFolder = dataFolder ?? Path.Combine(AppContext.BaseDirectory, StrapDataFolderName);
        _profilesPath = Path.Combine(_dataFolder, ProfilesFileName);
        LoadProfiles();
    }

    // ---------- Settings ----------

    /// <summary>When false the watchdog never touches any Roblox file.</summary>
    public bool Enabled
    {
        get => Volatile.Read(ref _enabled) == 1;
        set
        {
            Volatile.Write(ref _enabled, value ? 1 : 0);
            if (value) RequestSync();
        }
    }

    /// <summary>Write only flags on Roblox's allowlist (default on).</summary>
    public bool StrictAllowlist
    {
        get => Volatile.Read(ref _strictAllowlist) == 1;
        set
        {
            Volatile.Write(ref _strictAllowlist, value ? 1 : 0);
            RequestSync();
        }
    }

    /// <summary>Also set FramerateCap in GlobalBasicSettings_13.xml right before each launch.</summary>
    public bool SyncNativeFpsCap
    {
        get => Volatile.Read(ref _syncNativeFpsCap) == 1;
        set => Volatile.Write(ref _syncNativeFpsCap, value ? 1 : 0);
    }

    public FlagProfileOverride ProfileOverride
    {
        get => (FlagProfileOverride)Volatile.Read(ref _profileOverride);
        set
        {
            Volatile.Write(ref _profileOverride, (int)value);
            RequestSync();
        }
    }

    /// <summary>How often the background pass runs (clamped to 5 to 10 seconds).</summary>
    public int WatchIntervalSeconds
    {
        get => Volatile.Read(ref _watchIntervalSeconds);
        set
        {
            int clamped = Math.Clamp(value, MinWatchIntervalSeconds, MaxWatchIntervalSeconds);
            Volatile.Write(ref _watchIntervalSeconds, clamped);

            try
            {
                _pollTimer?.Change(TimeSpan.FromSeconds(clamped), TimeSpan.FromSeconds(clamped));
            }
            catch (ObjectDisposedException)
            {
                // Stopped meanwhile.
            }
        }
    }

    /// <summary>
    /// The number of clients the UI wants running (tracked + desired, for example
    /// _desiredRunningAliases). Set from the UI thread; read by the watchdog threads.
    /// </summary>
    public int DesiredClientCount
    {
        get => Volatile.Read(ref _desiredClientCount);
        set => Volatile.Write(ref _desiredClientCount, Math.Max(0, value));
    }

    /// <summary>True while a group/batch launch runs: Auto mode then uses MultiAltPotato.</summary>
    public bool BatchLaunchActive
    {
        get => Volatile.Read(ref _batchLaunchActive) == 1;
        set
        {
            int next = value ? 1 : 0;
            if (Interlocked.Exchange(ref _batchLaunchActive, next) != next && next == 1)
            {
                RequestSync();
            }
        }
    }

    // ---------- Live status (for the UI) ----------

    public DateTime? LastSyncTime { get; private set; }
    public string? ActiveVersionHash { get; private set; }
    public string? ActiveVersionFolder { get; private set; }
    public string ActiveProfileName { get; private set; } = "SingleAccountMain";
    public FlagProfileKind ActiveProfileKind { get; private set; } = FlagProfileKind.SingleAccountMain;
    public bool WatchdogHealthy { get; private set; }
    public string LastNote { get; private set; } = "Not synced yet.";
    public string? LastError { get; private set; }
    public int LastFlagCount { get; private set; }
    public int LastSkippedCount { get; private set; }
    public int SyncPasses { get; private set; }
    public int RepairCount { get; private set; }
    public string? LastNativeFpsNote { get; private set; }
    public bool IsRunning => _started && !_disposed;

    public string DataFolder => _dataFolder;
    public string ProfilesPath => _profilesPath;

    // ---------- Lifecycle ----------

    /// <summary>
    /// Starts the poll timer, the Versions folder watchers and the pre-launch hook, then syncs
    /// once in the background. Safe to call more than once.
    /// </summary>
    public void Start()
    {
        if (_disposed || _started) return;
        _started = true;

        InputCoordinator.ClientLaunching += OnClientLaunching;

        _debounceTimer = new System.Threading.Timer(_ => TimerSync("file change"), null,
            Timeout.Infinite, Timeout.Infinite);

        int interval = WatchIntervalSeconds;
        _pollTimer = new System.Threading.Timer(_ => TimerSync("watchdog tick"), null,
            TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(interval));

        EnsureWatchers();
    }

    public void Stop()
    {
        if (!_started) return;
        _started = false;

        InputCoordinator.ClientLaunching -= OnClientLaunching;

        try { _pollTimer?.Dispose(); } catch { /* ignore */ }
        try { _debounceTimer?.Dispose(); } catch { /* ignore */ }
        _pollTimer = null;
        _debounceTimer = null;

        lock (_watchers)
        {
            foreach (FileSystemWatcher watcher in _watchers)
            {
                try
                {
                    watcher.EnableRaisingEvents = false;
                    watcher.Dispose();
                }
                catch
                {
                    // Ignore.
                }
            }

            _watchers.Clear();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();

        // Phase 4: closing during a Safe Mode hold puts a set-aside file back.
        Volatile.Write(ref _safeModeArmed, 0);
        ClearSafeModeHold();
        if (Monitor.TryEnter(_syncLock, PreLaunchLockTimeoutMs))
        {
            try
            {
                RestoreSafeModeBackup();
            }
            finally
            {
                Monitor.Exit(_syncLock);
            }
        }

        _disposed = true;
    }

    // ---------- Phase 4: Safe Mode ----------

    /// <summary>
    /// True while a Safe Mode launch is armed or held: every sync writes an empty {} (even with
    /// the watchdog off, the user's own file is set aside and put back afterwards) and the
    /// native FPS cap is left alone. Saved profiles are never changed.
    /// </summary>
    public bool SafeModeActive =>
        Volatile.Read(ref _safeModeArmed) == 1 || DateTime.UtcNow.Ticks < Interlocked.Read(ref _safeModeHoldUntilTicks);

    /// <summary>Arms Safe Mode for the next launch and writes {} at once.</summary>
    public FlagSyncResult ArmSafeMode()
    {
        Volatile.Write(ref _safeModeArmed, 1);
        return SyncNow("Safe Mode");
    }

    /// <summary>
    /// Ends the armed state after the launch; {} stays for hold (Roblox reads the file while the
    /// client starts), then the next pass (or the next normal launch) writes the profile again.
    /// </summary>
    public void ReleaseSafeMode(TimeSpan hold)
    {
        Interlocked.Exchange(ref _safeModeHoldUntilTicks, (DateTime.UtcNow + hold).Ticks);
        Volatile.Write(ref _safeModeArmed, 0);
    }

    /// <summary>Ends Safe Mode now (a normal launch is starting).</summary>
    private void ClearSafeModeHold()
    {
        Interlocked.Exchange(ref _safeModeHoldUntilTicks, 0);
    }

    // ---------- Profiles ----------

    /// <summary>Phase 4: re-reads flag_profiles.json (after a config import) and syncs soon.</summary>
    public void ReloadProfiles()
    {
        LoadProfiles();
        RequestSync();
    }

    /// <summary>
    /// Phase 4: the exact ClientAppSettings.json a sync would write for kind (with flagsOverride
    /// instead of the saved flags when given, for example the unsaved editor), plus where it
    /// goes. Writes nothing.
    /// </summary>
    public FlagDryRunResult BuildDryRun(FlagProfileKind kind, JsonObject? flagsOverride = null)
    {
        FlagProfile profile;
        lock (_profileLock)
        {
            profile = _profiles[kind].Clone();
        }

        if (flagsOverride != null)
        {
            profile.Flags = (JsonObject)flagsOverride.DeepClone();
        }

        bool safe = SafeModeActive;
        bool strict = StrictAllowlist;
        var skipped = new List<string>();
        JsonObject output = safe ? new JsonObject() : BuildOutputFlags(profile, strict, out _, skipped);
        string json = output.ToJsonString(IndentedJson);

        string? target = null;
        string? hash = null;
        bool inSync = false;

        try
        {
            string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
            if (exe != null)
            {
                string versionFolder = Path.GetDirectoryName(exe) ?? string.Empty;
                hash = Path.GetFileName(versionFolder);
                target = Path.Combine(versionFolder, ClientSettingsFolderName, ClientSettingsFileName);
                inSync = File.Exists(target) && IsEquivalent(ReadAllTextShared(target), output);
            }
        }
        catch
        {
            // Preview only: no target.
        }

        return new FlagDryRunResult(kind, json, output.Count, skipped, target, hash, Enabled, strict, safe,
            ResolveActiveProfile() == kind, inSync);
    }

    /// <summary>A copy of the profile; change it with the Update/Set methods.</summary>
    public FlagProfile GetProfile(FlagProfileKind kind)
    {
        lock (_profileLock)
        {
            return _profiles[kind].Clone();
        }
    }

    /// <summary>The profile's flags as indented JSON for the editor.</summary>
    public string GetProfileJson(FlagProfileKind kind)
    {
        lock (_profileLock)
        {
            return _profiles[kind].Flags.ToJsonString(IndentedJson);
        }
    }

    /// <summary>
    /// Validates json and, when it is valid, stores it as the profile's flags, saves the
    /// profiles file and syncs at once. A DFIntTaskSchedulerTargetFps value in the JSON also
    /// updates FpsCap. Returns false (nothing changed) when the JSON is invalid.
    /// </summary>
    public bool TryUpdateProfileJson(FlagProfileKind kind, string json, out List<string> errors,
        out List<string> warnings)
    {
        if (!ValidateFlagsJson(json, out JsonObject? flags, out errors, out warnings) || flags == null)
        {
            return false;
        }

        lock (_profileLock)
        {
            FlagProfile profile = _profiles[kind];
            profile.Flags = flags;

            if (TryReadInt(flags[FpsFlagName], out int fps))
            {
                profile.FpsCap = Math.Clamp(fps, MinFps, MaxFps);
            }

            RetireFpsFlags(profile.Flags); // v2.7: the cap is kept, the flag is not.
        }

        SaveProfiles();
        RequestSync();
        return true;
    }

    /// <summary>
    /// v2.7: the FastFlag FPS unlocker is retired. DFIntTaskSchedulerTargetFps and
    /// FFlagTaskSchedulerLimitTargetFps are no longer stored or written: Roblox does not honor them
    /// reliably and they cannot be measured. The FPS cap is applied only through Roblox's own
    /// Maximum Frame Rate setting (FramerateCap in GlobalBasicSettings_13.xml).
    /// </summary>
    public static readonly IReadOnlyList<string> RetiredFpsFlags = new[] { FpsFlagName, "FFlagTaskSchedulerLimitTargetFps" };

    /// <summary>v2.7: removes the retired FPS flags from a profile's flags. True when any was removed.</summary>
    public static bool RetireFpsFlags(JsonObject flags)
    {
        bool removed = false;
        foreach (string name in RetiredFpsFlags)
        {
            removed |= flags.Remove(name);
        }

        return removed;
    }

    /// <summary>Sets the FPS cap of a profile (v2.7: applied as Roblox's native Maximum Frame Rate only).</summary>
    public void SetFpsCap(FlagProfileKind kind, int fps)
    {
        int clamped = Math.Clamp(fps, MinFps, MaxFps);

        lock (_profileLock)
        {
            FlagProfile profile = _profiles[kind];
            bool hadFlag = RetireFpsFlags(profile.Flags);
            if (profile.FpsCap == clamped && !hadFlag)
            {
                return;
            }

            profile.FpsCap = clamped;
        }

        SaveProfiles();
        RequestSync();
    }

    // ---------- Phase 9: Render & FPS Quick-Tuner ----------

    /// <summary>v2.7: Roblox's own Maximum Frame Rate values only (the 360 / 999 unlocker choices are retired).</summary>
    public static readonly int[] QuickFpsChoices = { 60, 75, 120, 144, 165, 240 };
    public static readonly string[] GraphicsApiChoices = { "Auto", "Direct3D 11", "Vulkan", "OpenGL" };
    public static readonly string[] LightingChoices = { "Default", "Voxel", "ShadowMap", "Future" };
    public static readonly string[] TextureChoices = { "Auto", "Potato (0)", "Balanced (2)", "Ultra (3)" };

    private static readonly string[] GraphicsApiFlags =
    {
        "FFlagDebugGraphicsPreferD3D11", "FFlagDebugGraphicsPreferVulkan", "FFlagDebugGraphicsPreferOpenGL"
    };

    // Lighting technology flags. None of them is on Roblox's allowlist: they are written only
    // while Strict Allowlist is off, and the client may still ignore them.
    private static readonly string[] LightingFlags =
    {
        "DFFlagDebugRenderForceTechnologyVoxel", "FFlagDebugForceFutureIsBrightPhase2", "FFlagDebugForceFutureIsBrightPhase3"
    };

    private const string TextureEnabledFlag = "DFFlagTextureQualityOverrideEnabled";
    private const string TextureLevelFlag = "DFIntTextureQualityOverride";

    /// <summary>Phase 9: the Quick-Tuner choices a profile's flags currently amount to.</summary>
    public sealed record RenderSettings(int Fps, string GraphicsApi, string Lighting, string Texture);

    public RenderSettings GetRenderSettings(FlagProfileKind kind)
    {
        lock (_profileLock)
        {
            FlagProfile profile = _profiles[kind];
            JsonObject f = profile.Flags;

            string api = "Auto";
            for (int i = 0; i < GraphicsApiFlags.Length; i++)
            {
                if (IsTrue(f[GraphicsApiFlags[i]])) { api = GraphicsApiChoices[i + 1]; break; }
            }

            string lighting = "Default";
            for (int i = 0; i < LightingFlags.Length; i++)
            {
                if (IsTrue(f[LightingFlags[i]])) { lighting = LightingChoices[i + 1]; break; }
            }

            string texture = "Auto";
            if (IsTrue(f[TextureEnabledFlag]) && TryReadInt(f[TextureLevelFlag], out int level))
            {
                texture = level <= 0 ? TextureChoices[1] : level >= 3 ? TextureChoices[3] : TextureChoices[2];
            }

            return new RenderSettings(profile.FpsCap, api, lighting, texture);
        }
    }

    /// <summary>
    /// Phase 9: writes the Quick-Tuner choices into a profile's flags (graphics APIs and lighting
    /// technologies are mutually exclusive: the other flags are removed), saves and syncs.
    /// </summary>
    public void ApplyRenderSettings(FlagProfileKind kind, RenderSettings settings)
    {
        lock (_profileLock)
        {
            FlagProfile profile = _profiles[kind];
            JsonObject f = profile.Flags;

            int fps = Math.Clamp(settings.Fps, MinFps, MaxFps);
            profile.FpsCap = fps;
            RetireFpsFlags(f); // v2.7: native Maximum Frame Rate only.

            foreach (string flag in GraphicsApiFlags) f.Remove(flag);
            int api = Array.IndexOf(GraphicsApiChoices, settings.GraphicsApi);
            if (api > 0) f[GraphicsApiFlags[api - 1]] = true;

            foreach (string flag in LightingFlags) f.Remove(flag);
            int lighting = Array.IndexOf(LightingChoices, settings.Lighting);
            if (lighting > 0) f[LightingFlags[lighting - 1]] = true;

            int texture = Array.IndexOf(TextureChoices, settings.Texture);
            if (texture <= 0)
            {
                f[TextureEnabledFlag] = false;
                f.Remove(TextureLevelFlag);
            }
            else
            {
                f[TextureEnabledFlag] = true;
                f[TextureLevelFlag] = texture == 1 ? 0 : texture == 2 ? 2 : 3;
            }
        }

        SaveProfiles();
        RequestSync();
    }

    private static bool IsTrue(JsonNode? node)
    {
        if (node is not JsonValue value) return false;
        if (value.TryGetValue(out bool b)) return b;
        if (value.TryGetValue(out string? s)) return string.Equals(s, "true", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    // ---------- Phase 9: per-group / per-place flag pack bindings ----------

    /// <summary>Phase 9: a Flag Pack layered on the profile for one group tag or one PlaceId.</summary>
    public sealed record FlagPackBinding(string Scope, string Key, string Pack)
    {
        public const string GroupScope = "Group";
        public const string PlaceScope = "Place";
        public override string ToString() => (Scope == PlaceScope ? "Place " : "Group ") + Key + "  →  " + Pack;
    }

    private static readonly TimeSpan OverlayHold = TimeSpan.FromSeconds(45);
    private readonly List<FlagPackBinding> _bindings = new();
    private JsonObject? _overlayFlags;
    private string? _overlayPack;
    private long _overlayUntilTicks;

    /// <summary>Raised on the launching thread with (alias, note) after a launch's profile is resolved.</summary>
    public event Action<string, string>? LaunchProfileResolved;

    /// <summary>"Profile: MultiAltPotato + pack 'Grind' (group Farm)" for the last launch.</summary>
    public string LastLaunchProfileNote { get; private set; } = string.Empty;

    public IReadOnlyList<FlagPackBinding> GetPackBindings()
    {
        lock (_profileLock)
        {
            return _bindings.ToList();
        }
    }

    /// <summary>Adds or replaces the binding for (scope, key) and saves flag_profiles.json.</summary>
    public bool SetPackBinding(string scope, string key, string pack, out string error)
    {
        error = string.Empty;
        key = (key ?? string.Empty).Trim();
        scope = scope == FlagPackBinding.PlaceScope ? FlagPackBinding.PlaceScope : FlagPackBinding.GroupScope;

        if (scope == FlagPackBinding.PlaceScope && (!long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out long place) || place <= 0))
        {
            error = "Enter a numeric PlaceId.";
            return false;
        }

        if (scope == FlagPackBinding.GroupScope && (key.Length == 0 || key.Length > 40))
        {
            error = "Enter a group tag (for example Main, Farm or Alt).";
            return false;
        }

        if (!new FlagPackManager(_dataFolder).Exists(pack))
        {
            error = "Flag pack '" + pack + "' does not exist.";
            return false;
        }

        lock (_profileLock)
        {
            _bindings.RemoveAll(b => b.Scope == scope && string.Equals(b.Key, key, StringComparison.OrdinalIgnoreCase));
            _bindings.Add(new FlagPackBinding(scope, key, pack));
        }

        return SaveProfiles() || Fail(out error, LastError ?? "Could not save.");
    }

    public void RemovePackBinding(FlagPackBinding binding)
    {
        lock (_profileLock)
        {
            _bindings.RemoveAll(b => b.Scope == binding.Scope && string.Equals(b.Key, binding.Key, StringComparison.OrdinalIgnoreCase));
        }

        SaveProfiles();
    }

    private static bool Fail(out string error, string message)
    {
        error = message;
        return false;
    }

    /// <summary>The binding for a launch: an exact PlaceId first, then the group tag ("Main" also matches the Main account).</summary>
    public FlagPackBinding? ResolveBinding(RobloxLauncher.LaunchContextInfo? launch)
    {
        if (launch == null) return null;

        lock (_profileLock)
        {
            if (launch.PlaceId > 0)
            {
                string place = launch.PlaceId.ToString(CultureInfo.InvariantCulture);
                FlagPackBinding? byPlace = _bindings.FirstOrDefault(b => b.Scope == FlagPackBinding.PlaceScope && b.Key == place);
                if (byPlace != null) return byPlace;
            }

            return _bindings.FirstOrDefault(b => b.Scope == FlagPackBinding.GroupScope &&
                (string.Equals(b.Key, launch.GroupTag, StringComparison.OrdinalIgnoreCase) ||
                 launch.IsMain && string.Equals(b.Key, "Main", StringComparison.OrdinalIgnoreCase)));
        }
    }

    /// <summary>v1.9: the pack overlay for RobloxLauncher.CurrentLaunch, for a sync that is not raised by ClientLaunching (browser links).</summary>
    public void PrepareOverlayForCurrentLaunch() => PrepareLaunchOverlay();

    /// <summary>Sets (or clears) the pack overlay for the launch that is about to start.</summary>
    private void PrepareLaunchOverlay()
    {
        // No account context (a client update check or a cookie-less launch): the overlay of the
        // launch before is left to run out its hold.
        RobloxLauncher.LaunchContextInfo? launch = RobloxLauncher.CurrentLaunch;
        if (launch == null) return;

        FlagPackBinding? binding = ResolveBinding(launch);
        JsonObject? flags = null;
        string? packError = null;

        if (binding != null && !new FlagPackManager(_dataFolder).TryLoad(binding.Pack, out flags, out packError))
        {
            flags = null;
        }

        lock (_profileLock)
        {
            _overlayFlags = flags;
            _overlayPack = flags != null ? binding!.Pack : null;
            Interlocked.Exchange(ref _overlayUntilTicks, flags != null ? (DateTime.UtcNow + OverlayHold).Ticks : 0);
        }

        FlagProfileKind kind = ResolveActiveProfile(1);
        string note = "Profile: " + kind +
                      (binding == null ? " (no pack binding)"
                          : flags != null ? " + pack '" + binding.Pack + "' (" + (binding.Scope == FlagPackBinding.PlaceScope ? "place " : "group ") + binding.Key + ")"
                          : " (pack '" + binding.Pack + "' skipped: " + packError + ")");
        LastLaunchProfileNote = note;

        try
        {
            LaunchProfileResolved?.Invoke(launch.Alias, note);
        }
        catch
        {
            // Logging never blocks a launch.
        }
    }

    /// <summary>The overlay pack while its hold lasts (the client reads its flags while it starts).</summary>
    private (JsonObject? Flags, string? Pack) CurrentOverlay()
    {
        lock (_profileLock)
        {
            if (_overlayFlags == null || DateTime.UtcNow.Ticks >= Interlocked.Read(ref _overlayUntilTicks)) return (null, null);
            return ((JsonObject)_overlayFlags.DeepClone(), _overlayPack);
        }
    }

    /// <summary>Puts one profile back to the built-in defaults.</summary>
    public void ResetProfile(FlagProfileKind kind)
    {
        lock (_profileLock)
        {
            _profiles[kind] = CreateDefaultProfile(kind);
        }

        SaveProfiles();
        RequestSync();
    }

    /// <summary>Writes flag_profiles.json. Never throws; returns false on failure.</summary>
    public bool SaveProfiles()
    {
        try
        {
            JsonObject root;

            lock (_profileLock)
            {
                var profiles = new JsonObject();

                foreach (FlagProfile profile in _profiles.Values)
                {
                    profiles[profile.Kind.ToString()] = new JsonObject
                    {
                        ["DisplayName"] = profile.DisplayName,
                        ["FpsCap"] = profile.FpsCap,
                        ["Flags"] = JsonNode.Parse(profile.Flags.ToJsonString())
                    };
                }

                var bindings = new JsonArray();
                foreach (FlagPackBinding binding in _bindings)
                {
                    bindings.Add(new JsonObject { ["Scope"] = binding.Scope, ["Key"] = binding.Key, ["Pack"] = binding.Pack });
                }

                root = new JsonObject
                {
                    ["Version"] = 1,
                    ["Profiles"] = profiles,
                    ["PackBindings"] = bindings // Phase 9
                };
            }

            Directory.CreateDirectory(_dataFolder);
            WriteAtomic(_profilesPath, root.ToJsonString(IndentedJson));
            return true;
        }
        catch (Exception ex)
        {
            LastError = "Could not save " + ProfilesFileName + ": " + ex.Message;
            return false;
        }
    }

    private void LoadProfiles()
    {
        lock (_profileLock)
        {
            _profiles[FlagProfileKind.SingleAccountMain] = CreateDefaultProfile(FlagProfileKind.SingleAccountMain);
            _profiles[FlagProfileKind.MultiAltPotato] = CreateDefaultProfile(FlagProfileKind.MultiAltPotato);
            _bindings.Clear();

            try
            {
                if (!File.Exists(_profilesPath)) return;

                JsonNode? root = JsonNode.Parse(File.ReadAllText(_profilesPath, Encoding.UTF8));

                // Phase 9: pack bindings (older files have none).
                if (root?["PackBindings"] is JsonArray storedBindings)
                {
                    foreach (JsonNode? node in storedBindings)
                    {
                        string? scope = node?["Scope"]?.GetValue<string>();
                        string? key = node?["Key"]?.GetValue<string>();
                        string? pack = node?["Pack"]?.GetValue<string>();
                        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(pack)) continue;
                        if (scope != FlagPackBinding.PlaceScope && scope != FlagPackBinding.GroupScope) continue;
                        _bindings.Add(new FlagPackBinding(scope, key.Trim(), pack.Trim()));
                    }
                }

                if (root?["Profiles"] is not JsonObject profiles) return;

                foreach (FlagProfileKind kind in Enum.GetValues<FlagProfileKind>())
                {
                    if (profiles[kind.ToString()] is not JsonObject stored) continue;

                    FlagProfile profile = _profiles[kind];

                    if (stored["DisplayName"] is JsonValue name &&
                        name.TryGetValue(out string? displayName) &&
                        !string.IsNullOrWhiteSpace(displayName))
                    {
                        profile.DisplayName = displayName;
                    }

                    if (TryReadInt(stored["FpsCap"], out int fps))
                    {
                        profile.FpsCap = Math.Clamp(fps, MinFps, MaxFps);
                    }

                    if (stored["Flags"] is JsonObject flags &&
                        ValidateFlagsJson(flags.ToJsonString(), out JsonObject? clean, out _, out _) &&
                        clean != null)
                    {
                        // v2.7 migration: an older profile's FPS flag becomes its cap, then goes.
                        if (stored["FpsCap"] == null && TryReadInt(clean[FpsFlagName], out int legacyFps))
                        {
                            profile.FpsCap = Math.Clamp(legacyFps, MinFps, MaxFps);
                        }

                        RetireFpsFlags(clean);
                        profile.Flags = clean;
                    }
                }
            }
            catch (Exception ex)
            {
                // A corrupt profiles file falls back to the defaults (the file is rewritten on
                // the next save).
                LastError = "Profiles file unreadable, defaults used: " + ex.Message;
            }
        }
    }
    // === PART 1 OF 3: END ===
    // === PART 2 OF 3: START ===
    /// <summary>The built-in defaults of a profile.</summary>
    public static FlagProfile CreateDefaultProfile(FlagProfileKind kind)
    {
        if (kind == FlagProfileKind.SingleAccountMain)
        {
            return new FlagProfile
            {
                Kind = kind,
                DisplayName = "Max Performance / Low Latency",
                FpsCap = 240,
                Flags = new JsonObject
                {
                    // v2.7: no FPS flag; FpsCap is applied as Roblox's native Maximum Frame Rate.
                    // Clean rendering defaults (allowlisted).
                    ["FFlagDebugGraphicsPreferD3D11"] = true,
                    ["FFlagHandleAltEnterFullscreenManually"] = false,
                    ["DFFlagTextureQualityOverrideEnabled"] = false,

                    // Telemetry / analytics off (not on the allowlist: skipped in strict mode).
                    ["FFlagDebugDisableTelemetryEphemeralCounter"] = true,
                    ["FFlagDebugDisableTelemetryEphemeralStat"] = true,
                    ["FFlagDebugDisableTelemetryEventIngest"] = true,
                    ["FFlagDebugDisableTelemetryPoint"] = true,
                    ["FFlagDebugDisableTelemetryV2Counter"] = true,
                    ["FFlagDebugDisableTelemetryV2Event"] = true,
                    ["FFlagDebugDisableTelemetryV2Stat"] = true
                }
            };
        }

        return new FlagProfile
        {
            Kind = kind,
            DisplayName = "Multi-Account Farming / Minimal Footprint",
            FpsCap = 24,
            Flags = new JsonObject
            {
                // Minimal rendering (the same allowlisted set as the Settings tab's Potato mode).
                ["DFFlagTextureQualityOverrideEnabled"] = true,
                ["DFIntTextureQualityOverride"] = 0,
                ["FIntDebugForceMSAASamples"] = 1,
                ["DFFlagDebugPauseVoxelizer"] = true,
                ["DFIntDebugFRMQualityLevelOverride"] = 1,
                ["FIntFRMMaxGrassDistance"] = 0,
                ["FIntFRMMinGrassDistance"] = 0,
                ["FFlagDebugSkyGray"] = true,

                // Render at physical pixels (no DPI upscaling) and prefer D3D11: lower GPU load.
                ["DFFlagDisableDPIScale"] = true,
                ["FFlagDebugGraphicsPreferD3D11"] = true,
                ["FIntGrassMovementReducedMotionFactor"] = 0,

                // Telemetry / analytics off (not on the allowlist: skipped in strict mode).
                ["FFlagDebugDisableTelemetryEphemeralCounter"] = true,
                ["FFlagDebugDisableTelemetryEphemeralStat"] = true,
                ["FFlagDebugDisableTelemetryEventIngest"] = true,
                ["FFlagDebugDisableTelemetryPoint"] = true,
                ["FFlagDebugDisableTelemetryV2Counter"] = true,
                ["FFlagDebugDisableTelemetryV2Event"] = true,
                ["FFlagDebugDisableTelemetryV2Stat"] = true
            }
        };
    }

    // ---------- Validation ----------

    /// <summary>
    /// Checks json: it must be one JSON object whose names look like FastFlags (FFlag, DFFlag,
    /// FInt, DFInt, FString, DFString, FLog, DFLog, SF...) and whose values match the prefix
    /// (bool or "True"/"False" for Flag, an integer for Int/Log, a string for String). Errors
    /// make it invalid; warnings (for example flags outside the allowlist) do not.
    /// </summary>
    public static bool ValidateFlagsJson(string? json, out JsonObject? flags, out List<string> errors,
        out List<string> warnings)
    {
        flags = null;
        errors = new List<string>();
        warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(json))
        {
            flags = new JsonObject();
            warnings.Add("The profile is empty: an empty {} is written.");
            return true;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow
            });
        }
        catch (JsonException ex)
        {
            errors.Add("JSON syntax error: " + ex.Message);
            return false;
        }

        if (root is not JsonObject obj)
        {
            errors.Add("The top level must be a JSON object: { \"FlagName\": value, ... }.");
            return false;
        }

        var clean = new JsonObject();

        foreach (KeyValuePair<string, JsonNode?> pair in obj)
        {
            string name = pair.Key.Trim();

            if (!FlagNameRegex.IsMatch(name))
            {
                errors.Add($"\"{pair.Key}\" is not a FastFlag name (expected FFlag/DFFlag/FInt/DFInt/FString/DFString/FLog...).");
                continue;
            }

            if (clean.ContainsKey(name))
            {
                errors.Add($"\"{name}\" appears twice.");
                continue;
            }

            if (!TryNormalizeValue(name, pair.Value, out JsonNode? value, out string? problem))
            {
                errors.Add(problem ?? $"\"{name}\" has an invalid value.");
                continue;
            }

            if (!RobloxAllowlist.Contains(name))
            {
                warnings.Add($"\"{name}\" is not on Roblox's allowlist (ignored by the client; skipped while Strict Allowlist is on).");
            }

            clean[name] = value;
        }

        if (errors.Count > 0)
        {
            return false;
        }

        flags = clean;
        return true;
    }

    private static bool TryNormalizeValue(string name, JsonNode? node, out JsonNode? value, out string? problem)
    {
        value = null;
        problem = null;

        string kindPart = name.TrimStart('D', 'S');

        if (node is not JsonValue jsonValue)
        {
            problem = $"\"{name}\" must be a plain value (not an object or array).";
            return false;
        }

        if (kindPart.StartsWith("FFlag", StringComparison.Ordinal))
        {
            if (jsonValue.TryGetValue(out bool b))
            {
                value = b;
                return true;
            }

            if (jsonValue.TryGetValue(out string? s) && bool.TryParse(s, out bool parsed))
            {
                value = parsed;
                return true;
            }

            problem = $"\"{name}\" is a Flag and needs true/false.";
            return false;
        }

        if (kindPart.StartsWith("FInt", StringComparison.Ordinal) ||
            kindPart.StartsWith("FLog", StringComparison.Ordinal))
        {
            if (TryReadInt(jsonValue, out int i))
            {
                value = i;
                return true;
            }

            problem = $"\"{name}\" is an Int and needs a whole number.";
            return false;
        }

        // FString
        if (jsonValue.TryGetValue(out string? text))
        {
            value = text;
            return true;
        }

        value = jsonValue.ToJsonString();
        return true;
    }

    private static bool TryReadInt(JsonNode? node, out int result)
    {
        result = 0;

        if (node is not JsonValue v) return false;

        if (v.TryGetValue(out int i))
        {
            result = i;
            return true;
        }

        if (v.TryGetValue(out long l) && l >= int.MinValue && l <= int.MaxValue)
        {
            result = (int)l;
            return true;
        }

        if (v.TryGetValue(out double d) && d == Math.Floor(d) && d >= int.MinValue && d <= int.MaxValue)
        {
            result = (int)d;
            return true;
        }

        if (v.TryGetValue(out string? s) &&
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            result = parsed;
            return true;
        }

        return false;
    }

    // ---------- Profile choice ----------

    /// <summary>
    /// The profile that applies now. extraLaunching counts a client that is about to start
    /// (1 in the pre-launch hook).
    /// </summary>
    public FlagProfileKind ResolveActiveProfile(int extraLaunching = 0)
    {
        switch (ProfileOverride)
        {
            case FlagProfileOverride.ForceMain:
                return FlagProfileKind.SingleAccountMain;
            case FlagProfileOverride.ForceMultiAlt:
                return FlagProfileKind.MultiAltPotato;
        }

        if (BatchLaunchActive)
        {
            return FlagProfileKind.MultiAltPotato;
        }

        int running = CountRunningClients();
        int total = Math.Max(running + Math.Max(0, extraLaunching), DesiredClientCount);

        return total >= 2 ? FlagProfileKind.MultiAltPotato : FlagProfileKind.SingleAccountMain;
    }

    private static int CountRunningClients()
    {
        Process[] processes = Array.Empty<Process>();
        int count = 0;

        try
        {
            processes = Process.GetProcessesByName(RobloxProcessName);

            foreach (Process process in processes)
            {
                try
                {
                    if (!process.HasExited) count++;
                }
                catch
                {
                    // Access denied or exited: still counts as a client that was there.
                    count++;
                }
            }
        }
        catch
        {
            // Could not list processes.
        }
        finally
        {
            foreach (Process process in processes)
            {
                process.Dispose();
            }
        }

        return count;
    }

    // ---------- Sync ----------

    /// <summary>Asks for a sync soon (debounced), on a background thread.</summary>
    public void RequestSync()
    {
        try
        {
            _debounceTimer?.Change(DebounceMilliseconds, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // Stopped.
        }
    }

    /// <summary>
    /// Brings ClientAppSettings.json of the active version folder in line with the active
    /// profile now. Blocks until done (at most a few milliseconds of file work). Never throws.
    /// </summary>
    public FlagSyncResult SyncNow(string reason = "manual", int extraLaunching = 0, bool includeNativeFps = false)
    {
        if (!Monitor.TryEnter(_syncLock, PreLaunchLockTimeoutMs))
        {
            return new FlagSyncResult(false, false, ActiveVersionHash, ActiveProfileKind, 0, 0,
                "Skipped: another sync is still running.");
        }

        try
        {
            return SyncCore(reason, extraLaunching, includeNativeFps);
        }
        finally
        {
            Monitor.Exit(_syncLock);
        }
    }

    private void TimerSync(string reason)
    {
        if (_disposed || !_started) return;

        // The tick never waits: if a pre-launch sync is running, this pass is skipped.
        if (!Monitor.TryEnter(_syncLock)) return;

        try
        {
            EnsureWatchers();
            SyncCore(reason, 0, false);
        }
        catch
        {
            // Never let a timer thread throw.
        }
        finally
        {
            Monitor.Exit(_syncLock);
        }
    }

    /// <summary>
    /// Raised by InputCoordinator.NotifyClientLaunching right before RobloxLauncher starts a
    /// client (and before a client update check). Runs on the launching thread.
    /// </summary>
    private void OnClientLaunching()
    {
        if (_disposed) return;

        bool safeLaunch = Volatile.Read(ref _safeModeArmed) == 1;

        // Phase 4: a normal launch ends a Safe Mode hold, so it gets its flags again.
        if (!safeLaunch) ClearSafeModeHold();

        // Phase 9: the per-group / per-place Flag Pack for this launch (logged even when the
        // watchdog is off, so the launch log always says which profile applied).
        if (!safeLaunch)
        {
            try
            {
                PrepareLaunchOverlay();
            }
            catch
            {
                // Never blocks a launch.
            }
        }

        // Off: the files are left alone, except to put back a file Safe Mode set aside.
        if (!Enabled && !safeLaunch && _safeModeBackupFile == null) return;

        try
        {
            SyncNow(safeLaunch ? "Safe Mode pre-launch" : "pre-launch", extraLaunching: 1,
                includeNativeFps: SyncNativeFpsCap && !safeLaunch);
        }
        catch
        {
            // A launch must never fail because of the watchdog.
        }
    }

    private FlagSyncResult SyncCore(string reason, int extraLaunching, bool includeNativeFps)
    {
        FlagProfileKind kind = ResolveActiveProfile(extraLaunching);
        ActiveProfileKind = kind;
        ActiveProfileName = kind.ToString();

        // Phase 4: Safe Mode writes {} whatever the watchdog switch says.
        if (SafeModeActive)
        {
            return SafeModeSync(kind, reason);
        }

        RestoreSafeModeBackup();

        if (!Enabled)
        {
            WatchdogHealthy = true;
            LastNote = "Watchdog off: Roblox files are left alone.";
            return new FlagSyncResult(true, false, ActiveVersionHash, kind, 0, 0, LastNote);
        }

        SyncPasses++;

        try
        {
            string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
            if (exe == null)
            {
                WatchdogHealthy = false;
                ActiveVersionFolder = null;
                ActiveVersionHash = null;
                LastNote = "No Roblox version folder found (install or launch Roblox once).";
                return new FlagSyncResult(false, false, null, kind, 0, 0, LastNote);
            }

            string versionFolder = Path.GetDirectoryName(exe) ?? string.Empty;
            string versionHash = Path.GetFileName(versionFolder);

            bool versionChanged = !string.Equals(versionHash, ActiveVersionHash, StringComparison.OrdinalIgnoreCase);
            ActiveVersionFolder = versionFolder;
            ActiveVersionHash = versionHash;

            JsonObject output;
            int skipped;
            FlagProfile profile;

            lock (_profileLock)
            {
                profile = _profiles[kind].Clone();
            }

            // Phase 9: the launch's bound Flag Pack on top of the profile while its hold lasts.
            (JsonObject? overlay, string? overlayPack) = CurrentOverlay();
            if (overlay != null)
            {
                profile.Flags = FlagPackManager.Merge(profile.Flags, overlay);
                profile.DisplayName += " + pack '" + overlayPack + "'";
            }

            output = BuildOutputFlags(profile, StrictAllowlist, out skipped);

            string json = output.ToJsonString(IndentedJson);

            // Syntax guard: what is written must parse back to the same object.
            if (JsonNode.Parse(json) is not JsonObject)
            {
                throw new InvalidDataException("Generated JSON did not round-trip.");
            }

            string settingsFolder = Path.Combine(versionFolder, ClientSettingsFolderName);
            string settingsFile = Path.Combine(settingsFolder, ClientSettingsFileName);

            bool written = false;
            string? existing = File.Exists(settingsFile) ? ReadAllTextShared(settingsFile) : null;

            if (!IsEquivalent(existing, output))
            {
                Directory.CreateDirectory(settingsFolder);
                WriteAtomic(settingsFile, json);
                written = true;

                string signature = kind + "|" + versionHash;
                if (existing != null && signature == _lastWrittenProfileSignature && !versionChanged)
                {
                    // Our own file for the same profile was changed by someone else: a repair.
                    RepairCount++;
                }

                _lastWrittenProfileSignature = signature;
            }
            else
            {
                _lastWrittenProfileSignature = kind + "|" + versionHash;
            }

            if (includeNativeFps)
            {
                LastNativeFpsNote = TrySyncNativeFramerateCap(profile.FpsCap);
            }

            LastFlagCount = output.Count;
            LastSkippedCount = skipped;
            LastSyncTime = DateTime.Now;
            LastError = null;
            WatchdogHealthy = true;

            LastNote = (written ? "Applied " : "In sync: ") + profile.DisplayName + " (" + output.Count +
                       " flags" + (skipped > 0 ? ", " + skipped + " skipped" : string.Empty) + ") to " +
                       versionHash + " [" + reason + "]";

            return new FlagSyncResult(true, written, versionHash, kind, output.Count, skipped, LastNote);
        }
        catch (Exception ex)
        {
            WatchdogHealthy = false;
            LastError = ex.Message;
            LastNote = "Sync failed (" + reason + "): " + ex.Message;
            return new FlagSyncResult(false, false, ActiveVersionHash, kind, 0, 0, LastNote);
        }
    }

    /// <summary>
    /// Phase 4: writes an empty {} for a Safe Mode launch. With the watchdog off the existing
    /// file is the user's own: it is copied aside once (or noted as absent) and put back by
    /// RestoreSafeModeBackup when Safe Mode ends. Runs under _syncLock.
    /// </summary>
    private FlagSyncResult SafeModeSync(FlagProfileKind kind, string reason)
    {
        try
        {
            string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
            if (exe == null)
            {
                WatchdogHealthy = false;
                LastNote = "Safe Mode: no Roblox version folder found.";
                return new FlagSyncResult(false, false, null, kind, 0, 0, LastNote);
            }

            string versionFolder = Path.GetDirectoryName(exe) ?? string.Empty;
            string versionHash = Path.GetFileName(versionFolder);
            ActiveVersionFolder = versionFolder;
            ActiveVersionHash = versionHash;

            string settingsFolder = Path.Combine(versionFolder, ClientSettingsFolderName);
            string settingsFile = Path.Combine(settingsFolder, ClientSettingsFileName);
            var empty = new JsonObject();
            string? existing = File.Exists(settingsFile) ? ReadAllTextShared(settingsFile) : null;

            if (!Enabled && _safeModeBackupTarget == null)
            {
                _safeModeBackupTarget = settingsFile;

                if (existing != null)
                {
                    string backup = settingsFile + SafeModeBackupSuffix;
                    File.Copy(settingsFile, backup, overwrite: true);
                    _safeModeBackupFile = backup;
                }
            }

            bool written = false;
            if (!IsEquivalent(existing, empty))
            {
                Directory.CreateDirectory(settingsFolder);
                WriteAtomic(settingsFile, "{}");
                written = true;
            }

            // Not counted as a repair when the profile is written again afterwards.
            _lastWrittenProfileSignature = "safe|" + versionHash;

            LastFlagCount = 0;
            LastSkippedCount = 0;
            LastSyncTime = DateTime.Now;
            LastError = null;
            WatchdogHealthy = true;
            LastNote = "Safe Mode: no FastFlags (empty ClientAppSettings.json) for " + versionHash + " [" + reason + "]";
            return new FlagSyncResult(true, written, versionHash, kind, 0, 0, LastNote);
        }
        catch (Exception ex)
        {
            WatchdogHealthy = false;
            LastError = ex.Message;
            LastNote = "Safe Mode write failed (" + reason + "): " + ex.Message;
            return new FlagSyncResult(false, false, ActiveVersionHash, kind, 0, 0, LastNote);
        }
    }

    /// <summary>
    /// Phase 4: after Safe Mode, puts the user's own ClientAppSettings.json back (watchdog off)
    /// or removes the {} Safe Mode created where there was none. With the watchdog on the
    /// profile is written right after, so the copy is just deleted. Runs under _syncLock.
    /// </summary>
    private void RestoreSafeModeBackup()
    {
        string? target = _safeModeBackupTarget;
        string? backup = _safeModeBackupFile;
        if (target == null) return;

        try
        {
            if (backup != null)
            {
                if (!Enabled && File.Exists(backup))
                {
                    WriteAtomic(target, ReadAllTextShared(backup));
                }

                if (File.Exists(backup)) File.Delete(backup);
            }
            else if (!Enabled && File.Exists(target) && IsEquivalent(ReadAllTextShared(target), new JsonObject()))
            {
                File.Delete(target); // There was no file before Safe Mode.
            }

            _safeModeBackupTarget = null;
            _safeModeBackupFile = null;
        }
        catch (Exception ex)
        {
            LastError = "Safe Mode could not put ClientAppSettings.json back: " + ex.Message;
        }
    }

    private static JsonObject BuildOutputFlags(FlagProfile profile, bool strict, out int skipped,
        List<string>? skippedNames = null)
    {
        skipped = 0;
        var output = new JsonObject();

        foreach (KeyValuePair<string, JsonNode?> pair in profile.Flags)
        {
            // v2.7: the retired FPS unlocker flags are never written (a pack overlay may carry them).
            if (RetiredFpsFlags.Contains(pair.Key, StringComparer.OrdinalIgnoreCase)) continue;

            if (strict && !RobloxAllowlist.Contains(pair.Key))
            {
                skipped++;
                skippedNames?.Add(pair.Key);
                continue;
            }

            output[pair.Key] = pair.Value == null ? null : JsonNode.Parse(pair.Value.ToJsonString());
        }

        return output;
    }

    /// <summary>
    /// True when existing is valid JSON with exactly the same names and values as wanted
    /// (order does not matter). Corrupt or missing files are never equivalent.
    /// </summary>
    private static bool IsEquivalent(string? existing, JsonObject wanted)
    {
        if (existing == null) return false;

        try
        {
            if (JsonNode.Parse(existing) is not JsonObject current) return false;
            if (current.Count != wanted.Count) return false;

            foreach (KeyValuePair<string, JsonNode?> pair in wanted)
            {
                if (!current.TryGetPropertyValue(pair.Key, out JsonNode? value)) return false;

                string a = pair.Value?.ToJsonString() ?? "null";
                string b = value?.ToJsonString() ?? "null";

                if (!string.Equals(a, b, StringComparison.Ordinal)) return false;
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Sets FramerateCap in GlobalBasicSettings_13.xml to the supported value nearest fps. Only
    /// an existing entry is changed (nothing is inserted). Returns a short note. Never throws.
    /// </summary>
    private static string TrySyncNativeFramerateCap(int fps)
    {
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Roblox", GlobalSettingsFileName);

            if (!File.Exists(path))
            {
                return GlobalSettingsFileName + " not found.";
            }

            int snapped = SnapNativeCap(fps);
            string xml = ReadAllTextShared(path);

            if (!FramerateCapRegex.IsMatch(xml))
            {
                return "FramerateCap entry not found (open Roblox Settings once).";
            }

            string updated = FramerateCapRegex.Replace(xml,
                "${1}" + snapped.ToString(CultureInfo.InvariantCulture) + "${2}");

            if (!string.Equals(xml, updated, StringComparison.Ordinal))
            {
                File.WriteAllText(path, updated, new UTF8Encoding(false));
            }

            return "Native FramerateCap = " + snapped;
        }
        catch (Exception ex)
        {
            return "FramerateCap not changed: " + ex.Message;
        }
    }

    /// <summary>The Roblox menu value nearest fps (30, 60, 75, 120, 144, 165 or 240).</summary>
    public static int SnapNativeCap(int fps)
    {
        int best = NativeFramerateCaps[0];

        foreach (int cap in NativeFramerateCaps)
        {
            if (Math.Abs(cap - fps) < Math.Abs(best - fps)) best = cap;
        }

        return best;
    }

    // ---------- File helpers ----------

    private static string ReadAllTextShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
    // === PART 2 OF 3: END ===
    // === PART 3 OF 3: START ===
    /// <summary>Writes text to a temp file next to path, then swaps it in. Retries once.</summary>
    private static void WriteAtomic(string path, string text)
    {
        string temp = path + ".strap.tmp";

        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));

                if (File.Exists(path))
                {
                    // A read-only copy (some tools lock it this way) is made writable first.
                    FileAttributes attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.ReadOnly) != 0)
                    {
                        File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                    }

                    try
                    {
                        File.Replace(temp, path, null, ignoreMetadataErrors: true);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        File.Copy(temp, path, overwrite: true);
                        File.Delete(temp);
                    }
                }
                else
                {
                    File.Move(temp, path);
                }

                return;
            }
            catch (IOException) when (attempt == 0)
            {
                Thread.Sleep(150);
            }
            finally
            {
                try
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                catch
                {
                    // Leftover temp file; overwritten next time.
                }
            }
        }
    }

    // ---------- Versions folder watchers ----------

    private void EnsureWatchers()
    {
        if (!_started || _disposed) return;

        // v1.9: the stock folders are watched for Roblox updates (read only: a new version is
        // cloned into the isolated client), and the isolated client folder for the FastFlags file.
        string[] roots =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Roblox", "Versions"),
            IsolatedClientManager.ClientRoot
        };

        lock (_watchers)
        {
            foreach (string root in roots)
            {
                if (_watchers.Any(w => string.Equals(w.Path, root, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                try
                {
                    if (!Directory.Exists(root)) continue;

                    var watcher = new FileSystemWatcher(root)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName | NotifyFilters.LastWrite,
                        InternalBufferSize = 16384
                    };

                    watcher.Created += OnVersionsChanged;
                    watcher.Changed += OnVersionsChanged;
                    watcher.Deleted += OnVersionsChanged;
                    watcher.Renamed += OnVersionsChanged;
                    watcher.Error += OnWatcherError;
                    watcher.EnableRaisingEvents = true;

                    _watchers.Add(watcher);
                }
                catch
                {
                    // No access: the poll timer still covers it.
                }
            }
        }
    }

    private void OnVersionsChanged(object sender, FileSystemEventArgs e)
    {
        string name = e.Name ?? string.Empty;

        // Our own temp file is not a reason to sync again.
        if (name.EndsWith(".strap.tmp", StringComparison.OrdinalIgnoreCase)) return;

        bool relevant =
            e.ChangeType != WatcherChangeTypes.Changed ||
            name.EndsWith(ClientSettingsFileName, StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("RobloxPlayerBeta.exe", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("AppSettings.xml", StringComparison.OrdinalIgnoreCase);

        if (relevant) RequestSync();
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        // Buffer overflow or the folder went away: drop the watcher, EnsureWatchers recreates it.
        if (sender is not FileSystemWatcher broken) return;

        lock (_watchers)
        {
            _watchers.Remove(broken);
        }

        try
        {
            broken.EnableRaisingEvents = false;
            broken.Dispose();
        }
        catch
        {
            // Ignore.
        }

        RequestSync();
    }
}
// === PART 3 OF 3: END ===