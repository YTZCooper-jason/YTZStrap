// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Text;

namespace RobloxAccountManager;

// =========================================================================
// Gaming Performance Profiles
// =========================================================================

/// <summary>v2.7: the Gaming Performance profiles.</summary>
public enum GamingProfileId
{
    Balanced,
    Competitive,
    MaximumPerformance,
    Streaming,
    Custom
}

/// <summary>
/// v2.7: one profile: exactly which Windows / GPU settings it turns on (everything else YTZStrap
/// changed goes back to the saved original). Every setting is one of WindowsOptimizer's, so each
/// is backed up first, validated, and restorable by any later version.
/// </summary>
public sealed record GamingProfile(GamingProfileId Id, string Name, string Summary, IReadOnlyList<WinTweak> Tweaks)
{
    public bool NeedsRestart => Tweaks.Contains(WinTweak.Hags) || Tweaks.Contains(WinTweak.ForegroundBoost) || Tweaks.Contains(WinTweak.Nagle);
}

public static class GamingProfiles
{
    public static readonly IReadOnlyList<WinTweak> CustomDefault = new[] { WinTweak.GameMode, WinTweak.Mmcss, WinTweak.WindowedOptimizations };

    private static readonly GamingProfile[] Fixed =
    {
        new(GamingProfileId.Balanced, "Balanced",
            "Game Mode, game priority and windowed optimizations; power plan and network kept.",
            new[] { WinTweak.GameMode, WinTweak.Mmcss, WinTweak.ForegroundBoost, WinTweak.WindowedOptimizations }),
        new(GamingProfileId.Competitive, "Competitive",
            "Balanced + performance plan, VRR, no capture, low-latency network.",
            new[] { WinTweak.GameMode, WinTweak.Mmcss, WinTweak.ForegroundBoost, WinTweak.WindowedOptimizations,
                    WinTweak.VariableRefreshRate, WinTweak.PowerPlan, WinTweak.GameDvr, WinTweak.NetworkThrottling, WinTweak.Nagle }), // v2.8: + VRR
        new(GamingProfileId.MaximumPerformance, "Maximum Performance",
            "Every setting, including GPU scheduling. Uses more power; best on desktops.",
            WindowsOptimizer.AllTweaks.Select(t => t.Id).ToArray()),
        new(GamingProfileId.Streaming, "Streaming",
            "Smooth frames while streaming: GPU scheduling, performance plan; capture untouched.",
            new[] { WinTweak.GameMode, WinTweak.Mmcss, WinTweak.WindowedOptimizations, WinTweak.PowerPlan, WinTweak.Hags })
    };

    public static readonly IReadOnlyList<string> Names = new[] { "Balanced", "Competitive", "Maximum", "Streaming", "Custom" };

    public static GamingProfile Get(GamingProfileId id, IEnumerable<WinTweak>? custom = null) => id == GamingProfileId.Custom
        ? new GamingProfile(GamingProfileId.Custom, "Custom", "Exactly the settings you tick.", (custom ?? CustomDefault).Distinct().OrderBy(t => t).ToList())
        : Fixed.First(p => p.Id == id);

    public static GamingProfileId Parse(string? name) =>
        name != null && !int.TryParse(name, out _) && Enum.TryParse(name, ignoreCase: true, out GamingProfileId id) && Enum.IsDefined(id) ? id : GamingProfileId.Balanced;

    public static List<WinTweak> ParseTweaks(IEnumerable<string>? names) =>
        (names ?? Array.Empty<string>()).Select(n => !int.TryParse(n, out _) && Enum.TryParse(n, out WinTweak t) && Enum.IsDefined(t) ? (WinTweak?)t : null)
            .Where(t => t != null).Select(t => t!.Value).Distinct().ToList();

    /// <summary>The fixed profile whose settings are exactly the optimized ones, if any.</summary>
    public static GamingProfileId? Match(IEnumerable<WinTweakStatus> states)
    {
        var on = new HashSet<WinTweak>(states.Where(s => s.Optimized).Select(s => s.Id));
        var known = new HashSet<WinTweak>(states.Select(s => s.Id));
        foreach (GamingProfile p in Fixed)
        {
            var wanted = new HashSet<WinTweak>(p.Tweaks.Where(known.Contains));
            if (wanted.SetEquals(on)) return p.Id;
        }

        return null;
    }

    /// <summary>What a profile changes, in plain words ("Power plan: High / Ultimate Performance", ...).</summary>
    public static string ShortTitle(WinTweak tweak) => tweak switch
    {
        WinTweak.NetworkThrottling => "Network throttling off",
        WinTweak.Nagle => "TCP packet batching off",
        WinTweak.Mmcss => "Game GPU & CPU priority",
        WinTweak.ForegroundBoost => "Foreground input boost",
        WinTweak.GameDvr => "Background capture off",
        WinTweak.PowerPlan => "Performance power plan",
        WinTweak.GameMode => "Game Mode on",
        WinTweak.Hags => "GPU scheduling (HAGS)",
        WinTweak.WindowedOptimizations => "Windowed optimizations",
        WinTweak.VariableRefreshRate => "Variable refresh rate",
        _ => tweak.ToString()
    };
}

// =========================================================================
// Latency Analysis
// =========================================================================

/// <summary>v2.7: latency of the current game server, from LivePingMonitor's recent readings.</summary>
public sealed record LatencyAnalysis(
    bool InGame,
    int Samples,
    int? AveragePingMs,
    int? JitterMs,
    int LossPercent,
    int? StabilityScore,
    string ConnectionQuality,
    string Region,
    string RegionQuality,
    bool WiFi)
{
    public static LatencyAnalysis None(bool wifi) => new(false, 0, null, null, 0, null, "No game session", "Not in a game", "--", wifi);

    /// <summary>Good / Warning / Critical for the score (NotApplicable without readings).</summary>
    public HealthLevel Level => StabilityScore == null || AveragePingMs == null ? HealthLevel.NotApplicable
        : ConnectionQuality is "Excellent" or "Good" ? HealthLevel.Good
        : ConnectionQuality == "Fair" ? HealthLevel.Warning
        : HealthLevel.Critical;
}

// =========================================================================
// Backup & Restore Health
// =========================================================================

/// <summary>v2.7: one row of Backup &amp; Restore Health.</summary>
public sealed record RestoreHealthRow(string Name, string Status, HealthLevel Level, string Detail);

/// <summary>v2.7: whether everything YTZStrap changed can still be put back.</summary>
public sealed record RestoreHealthReport(IReadOnlyList<RestoreHealthRow> Rows, WinBackupValidation Backup)
{
    public static readonly RestoreHealthReport Empty = new(Array.Empty<RestoreHealthRow>(),
        new WinBackupValidation(false, false, 0, 0, 0, 0, 0, false, false, null, string.Empty, 0));

    /// <summary>True when a restore could not put everything back (shown as a warning everywhere).</summary>
    public bool Compromised => Rows.Any(r => r.Level == HealthLevel.Critical) || !Backup.Healthy;

    public string Summary => Rows.Count == 0 ? "Checking…"
        : Compromised ? "Restore capability is compromised: " + string.Join("; ", Rows.Where(r => r.Level == HealthLevel.Critical).Select(r => r.Name + " " + r.Status.ToLowerInvariant()))
        : Rows.Any(r => r.Level == HealthLevel.Warning) ? "Restorable, with warnings"
        : "Everything " + AppBrand.Name + " changed can be restored";

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Backup & Restore Health: " + Summary);
        foreach (RestoreHealthRow r in Rows) sb.AppendLine("  [" + HealthScore.LevelTag(r.Level) + "] " + r.Name + ": " + r.Status + (r.Detail.Length > 0 ? "  ·  " + r.Detail : string.Empty));
        return sb.ToString();
    }
}

/// <summary>
/// v2.7: Backup &amp; Restore Health from the existing stores only: the Windows Optimization backup
/// (WindowsOptimizer.ValidateBackup), the snapshot store and the repair history file. Read-only.
/// </summary>
public static class RestoreHealthChecker
{
    public static RestoreHealthReport Check(string dataFolder, HealthSnapshotStore snapshots, IReadOnlyList<WinTweakStatus>? gpuStates = null)
    {
        var rows = new List<RestoreHealthRow>();
        WinBackupValidation backup = WindowsOptimizer.ValidateBackup(dataFolder);

        // Windows Optimization backup.
        int classic = backup.RestorableEntries - backup.GpuEntries;
        rows.Add(!backup.Exists
            ? new RestoreHealthRow("Windows Optimization Backup", "Nothing to restore", HealthLevel.Good, "No Windows setting has been changed by " + AppBrand.Name + ".")
            : !backup.Readable
                ? new RestoreHealthRow("Windows Optimization Backup", "Unreadable", HealthLevel.Critical, "The backup file cannot be read; it is kept in StrapData. Restore Windows Defaults can still reset to Windows' stock values.")
                : !backup.Healthy
                    ? new RestoreHealthRow("Windows Optimization Backup", "Needs attention", HealthLevel.Critical, backup.Problem + ".")
                    : new RestoreHealthRow("Windows Optimization Backup", "Valid · " + classic + " value" + (classic == 1 ? "" : "s") + (backup.HasPowerPlan ? " + power plan" : ""),
                        HealthLevel.Good, "Format " + backup.Version + ". Restores without this version: Export Restore File writes a standalone .reg file."));

        // GPU optimization backup (the same file; v2.7 entries).
        List<WinTweakStatus> gpuOn = (gpuStates ?? Array.Empty<WinTweakStatus>())
            .Where(s => s.Optimized && s.Id is WinTweak.Hags or WinTweak.WindowedOptimizations or WinTweak.VariableRefreshRate).ToList();
        if (backup.Exists && backup.Readable && backup.GpuEntries + backup.GraphicsEntries > 0)
        {
            // v2.8: + Roblox's graphics preference and variable refresh rate.
            int values = backup.GpuEntries + backup.GraphicsEntries;
            rows.Add(new RestoreHealthRow("GPU Optimization Backup", (backup.Healthy ? "Valid · " : "Needs attention · ") + values + " value" + (values == 1 ? "" : "s") +
                                                                     (backup.GraphicsEntries > 0 ? " incl. graphics preference" : string.Empty),
                backup.Healthy ? HealthLevel.Good : HealthLevel.Critical,
                "Game Mode, GPU scheduling, windowed optimizations, variable refresh rate and Roblox's graphics preference are saved before any change."));
        }
        else
        {
            rows.Add(gpuOn.Count > 0
                ? new RestoreHealthRow("GPU Optimization Backup", "Not changed by " + AppBrand.Name, HealthLevel.Good,
                    string.Join(", ", gpuOn.Select(s => GamingProfiles.ShortTitle(s.Id))) + " were set outside " + AppBrand.Name + "; a profile backs them up before changing them.")
                : new RestoreHealthRow("GPU Optimization Backup", "Nothing to restore", HealthLevel.Good, "No GPU setting has been changed by " + AppBrand.Name + "."));
        }

        // Snapshot store.
        try
        {
            int files = Directory.Exists(snapshots.Folder) ? Directory.GetFiles(snapshots.Folder, "snapshot-*.json").Length : 0;
            int readable = snapshots.List().Count;
            int damaged = files - readable;
            rows.Add(damaged > 0
                ? new RestoreHealthRow("Snapshot Store", readable + " of " + files + " readable", HealthLevel.Warning, damaged + " snapshot file" + (damaged == 1 ? " is" : "s are") + " damaged and skipped.")
                : new RestoreHealthRow("Snapshot Store", files == 0 ? "Empty" : "OK · " + files + " snapshot" + (files == 1 ? "" : "s"), HealthLevel.Good,
                    "Before / after verification saves a snapshot on each side of a profile change (the newest " + HealthSnapshotStore.MaxSnapshots + " are kept)."));
        }
        catch
        {
            rows.Add(new RestoreHealthRow("Snapshot Store", "Unreadable", HealthLevel.Warning, "The snapshot folder cannot be read."));
        }

        // Repair history.
        string history = Path.Combine(dataFolder, RepairHistoryManager.FileName);
        bool damagedCopy = File.Exists(history + ".damaged");
        rows.Add(!File.Exists(history)
            ? new RestoreHealthRow("Repair History", "Empty", HealthLevel.Good, "No repairs recorded yet.")
            : damagedCopy
                ? new RestoreHealthRow("Repair History", "Recovered", HealthLevel.Warning, "A damaged history was found earlier; a copy is kept as " + RepairHistoryManager.FileName + ".damaged.")
                : new RestoreHealthRow("Repair History", "OK", HealthLevel.Good, "Stored locally; never uploaded."));

        return new RestoreHealthReport(rows, backup);
    }
}

// =========================================================================
// Verification (before / after)
// =========================================================================

/// <summary>
/// v2.7: the last profile change, measured before and after (kept in the strap settings).
/// v2.8: every measured change (Kind) is kept in the Verification History; older records have no
/// Kind and read as a Gaming Profile.
/// </summary>
public sealed class GamingVerificationRecord
{
    public const string KindProfile = "Gaming Profile";
    public const string KindWindows = "Windows Optimization";
    public const string KindFix = "Recommendation Fix";
    public const string KindGpu = "GPU Change";
    public const string KindRestore = "Restore";

    public DateTime AtUtc { get; set; }

    /// <summary>v2.8: what was changed (KindProfile, KindWindows, KindFix, KindGpu, KindRestore).</summary>
    public string Kind { get; set; } = KindProfile;

    /// <summary>v2.8: the recommendation a one-click fix answered (empty otherwise).</summary>
    public string FixId { get; set; } = string.Empty;

    public string Profile { get; set; } = string.Empty;
    public int Before { get; set; }
    public int After { get; set; }
    public int ReadinessBefore { get; set; }
    public int ReadinessAfter { get; set; }
    public int Validated { get; set; }
    public int Expected { get; set; }
    public bool RestartNeeded { get; set; }

    public int Improvement => After - Before;

    public string ImprovementText => Improvement > 0 ? "+" + Improvement : Improvement < 0 ? "−" + (-Improvement) : "±0";

    public int ReadinessImprovement => ReadinessAfter - ReadinessBefore;

    public string ReadinessImprovementText => ReadinessImprovement > 0 ? "+" + ReadinessImprovement : ReadinessImprovement < 0 ? "−" + (-ReadinessImprovement) : "±0";

    /// <summary>v2.8: the Verification History keeps the newest records only.</summary>
    public const int HistoryCapacity = 25;

    public string Describe() => Profile + ": " + Before + " → " + After + " (" + ImprovementText + "), " + Validated + " of " + Expected + " settings verified" +
                                (RestartNeeded ? ", restart for the full effect" : string.Empty);
}

// =========================================================================
// The Gaming Performance report
// =========================================================================

/// <summary>v2.7: everything the analyzer reads (gathered from the existing services).</summary>
public sealed class GamingInputs
{
    public ClientHealthSnapshot Health { get; init; } = ClientHealthSnapshot.Empty;
    public GpuReport Gpu { get; init; } = GpuReport.Empty;
    public IReadOnlyList<WinTweakStatus> Settings { get; init; } = Array.Empty<WinTweakStatus>();
    public int? CpuLoadPercent { get; init; }
    public IReadOnlyList<int> RecentCpuLoads { get; init; } = Array.Empty<int>();
    public bool InGame { get; init; }
    public IReadOnlyList<PingReading> RecentPings { get; init; } = Array.Empty<PingReading>();
    public string Region { get; init; } = string.Empty;
    public RestoreHealthReport Restore { get; init; } = RestoreHealthReport.Empty;

    // v2.8 Performance Intelligence (Windows performance counters; null when Windows does not report them).
    public int? GpuLoadPercent { get; init; }
    public int? BusiestCorePercent { get; init; }
    public IReadOnlyList<int> RecentGpuLoads { get; init; } = Array.Empty<int>();
    public IReadOnlyList<int> RecentCoreLoads { get; init; } = Array.Empty<int>();
    public DisplayModeInfo? Display { get; init; }
}

/// <summary>v2.7: one Gaming Performance sample: both scores, their checks, FPS stability and latency.</summary>
public sealed record GamingReport(
    DateTime TakenUtc,
    int Score,
    HealthBand Band,
    int Readiness,
    HealthBand ReadinessBand,
    int FrameStability,
    IReadOnlyList<string> FrameFactors,
    IReadOnlyList<HealthItem> Items,
    IReadOnlyList<HealthItem> ReadinessItems,
    LatencyAnalysis Latency,
    GpuReport Gpu,
    IReadOnlyList<WinTweakStatus> Settings,
    RestoreHealthReport Restore)
{
    public static readonly GamingReport Empty = new(DateTime.MinValue, 0, HealthBand.Poor, 0, HealthBand.Poor, 0, Array.Empty<string>(),
        Array.Empty<HealthItem>(), Array.Empty<HealthItem>(), LatencyAnalysis.None(false), GpuReport.Empty, Array.Empty<WinTweakStatus>(), RestoreHealthReport.Empty);

    public HealthItem? Get(HealthCheckId id) => Items.FirstOrDefault(i => i.Id == id) ?? ReadinessItems.FirstOrDefault(i => i.Id == id);

    /// <summary>v2.8: limiter detection and FPS diagnostics from the same sample.</summary>
    public PerformanceInsight Insight { get; init; } = PerformanceInsight.Empty;

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine(AppBrand.Name + " Gaming Performance  ·  " + TakenUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC");
        sb.AppendLine("Gaming Performance Score: " + Score + " / 100 (" + HealthScore.BandName(Band) + ")");
        sb.AppendLine("Gaming Readiness Score:   " + Readiness + " / 100 (" + HealthScore.BandName(ReadinessBand) + ")");
        sb.AppendLine("FPS Stability (system factors): " + FrameStability + " / 100" + (FrameFactors.Count > 0 ? " - " + string.Join("; ", FrameFactors) : string.Empty));
        sb.AppendLine();
        GpuAdapterInfo? gpu = Gpu.Primary;
        sb.AppendLine("GPU: " + (gpu == null ? "not detected" : gpu.Model + " (" + gpu.VendorName + "), driver " + gpu.VendorDriverVersion +
                                                               (gpu.DriverDate is DateTime d ? " from " + d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty) +
                                                               ", " + SystemMonitor.FormatBytes(gpu.DedicatedVideoBytes) + " dedicated, " + SystemMonitor.FormatBytes(gpu.SharedSystemBytes) + " shared"));
        sb.AppendLine("Roblox graphics preference: " + GpuDetector.PreferenceName(Gpu.RobloxPreference) + (Gpu.Hybrid ? " (hybrid graphics)" : string.Empty));
        sb.AppendLine();
        sb.AppendLine("Checks:");
        foreach (HealthItem i in Items) sb.AppendLine("  [" + HealthScore.LevelTag(i.Level) + "] " + i.Label + ": " + i.Value + (i.Weight > 0 ? " (weight " + i.Weight + ")" : string.Empty));
        sb.AppendLine("Readiness:");
        foreach (HealthItem i in ReadinessItems) sb.AppendLine("  [" + HealthScore.LevelTag(i.Level) + "] " + i.Label + ": " + i.Value);
        sb.AppendLine();
        sb.AppendLine("Latency: " + (Latency.AveragePingMs is int p ? "average " + p + " ms, jitter " + Latency.JitterMs + " ms, loss " + Latency.LossPercent + "%, stability " +
                                     Latency.StabilityScore + ", " + Latency.ConnectionQuality + ", region " + Latency.RegionQuality : Latency.ConnectionQuality));
        sb.AppendLine();
        sb.AppendLine(Insight.ToText());
        sb.Append(Restore.ToText());
        return sb.ToString();
    }
}

/// <summary>
/// v2.7 Gaming Performance analysis. Pure functions (plus a small in-memory history, like
/// ClientHealthMonitor's): every check is a HealthItem scored with HealthScore's own formula, so
/// the Gaming Performance Score reads exactly like the Health Score (90+ Excellent, 75+ Good, 50+
/// Needs Attention). Everything is measured from Windows: nothing reads or changes Roblox.
/// </summary>
public sealed class GamingPerformanceAnalyzer
{
    public const int HistoryCapacity = 240;
    public const int CpuWindow = 20;

    private readonly object _gate = new();
    private readonly Queue<(DateTime AtUtc, int Score)> _history = new();
    private readonly Queue<int> _cpu = new();
    private GamingReport _latest = GamingReport.Empty;

    public GamingReport Latest
    {
        get { lock (_gate) return _latest; }
    }

    /// <summary>Recent Gaming Performance Scores, oldest first (one point per 15 s, the last hour).</summary>
    public IReadOnlyList<(DateTime AtUtc, int Score)> History
    {
        get { lock (_gate) return _history.ToList(); }
    }

    /// <summary>Recent CPU loads (for FPS stability), oldest first.</summary>
    public IReadOnlyList<int> RecentCpu
    {
        get { lock (_gate) return _cpu.ToList(); }
    }

    public void AddCpuSample(int? percent)
    {
        if (percent is not int p) return;
        lock (_gate)
        {
            _cpu.Enqueue(p);
            while (_cpu.Count > CpuWindow) _cpu.Dequeue();
        }
    }

    // v2.8 Performance Intelligence: the GPU 3D load and the busiest core, same window as the CPU load.
    private readonly Queue<int> _gpu = new();
    private readonly Queue<int> _core = new();

    public IReadOnlyList<int> RecentGpu
    {
        get { lock (_gate) return _gpu.ToList(); }
    }

    public IReadOnlyList<int> RecentCore
    {
        get { lock (_gate) return _core.ToList(); }
    }

    public void AddPerformanceSample(int? gpuPercent, int? busiestCorePercent)
    {
        lock (_gate)
        {
            if (gpuPercent is int g)
            {
                _gpu.Enqueue(g);
                while (_gpu.Count > CpuWindow) _gpu.Dequeue();
            }

            if (busiestCorePercent is int c)
            {
                _core.Enqueue(c);
                while (_core.Count > CpuWindow) _core.Dequeue();
            }
        }
    }

    /// <summary>Analyzes and records the report (thread-safe).</summary>
    public GamingReport Record(GamingInputs inputs)
    {
        GamingReport report = Analyze(inputs, DateTime.UtcNow);
        lock (_gate)
        {
            _latest = report;
            if (_history.Count == 0 || report.TakenUtc - _history.Last().AtUtc >= ClientHealthMonitor.HistorySpacing - TimeSpan.FromMilliseconds(500))
            {
                _history.Enqueue((report.TakenUtc, report.Score));
                while (_history.Count > HistoryCapacity) _history.Dequeue();
            }
        }

        return report;
    }

    // =====================================================================
    // Analysis
    // =====================================================================

    public static GamingReport Analyze(GamingInputs inputs, DateTime nowUtc)
    {
        ClientHealthSnapshot health = inputs.Health;
        WinTweakStatus? Setting(WinTweak t) => inputs.Settings.FirstOrDefault(s => s.Id == t);

        LatencyAnalysis latency = AnalyzeLatency(inputs.InGame, inputs.RecentPings, inputs.Region,
            health.Get(HealthCheckId.NetworkConnection)?.Value.StartsWith("Wi-Fi", StringComparison.Ordinal) == true);

        var items = new List<HealthItem>();
        void Add(HealthItem? item)
        {
            if (item != null) items.Add(item);
        }

        // Power plan and memory: the health checks, re-weighted for gaming.
        Add(Reweigh(health.Get(HealthCheckId.PowerPlan), 15, "Power plan mismatch: a power-saving plan lets the CPU clock down mid-game."));
        Add(SettingItem(HealthCheckId.GameMode, "Game Mode", Setting(WinTweak.GameMode), 10,
            "Windows gives the game priority and holds back updates while you play.", "Turn Game Mode on (any profile does)."));
        Add(SettingItem(HealthCheckId.Hags, "GPU Scheduling (HAGS)", Setting(WinTweak.Hags), 10,
            "Hardware-accelerated GPU scheduling lowers frame latency on supported GPUs.", "Maximum Performance or Streaming turns it on (restart needed)."));
        Add(DriverItem(inputs.Gpu, nowUtc));
        Add(GpuProfileItem(Setting(WinTweak.Mmcss), Setting(WinTweak.GameDvr)));
        Add(PreferenceItem(inputs.Gpu));
        Add(SettingItem(HealthCheckId.WindowedOptimizations, "Windowed Game Optimizations", Setting(WinTweak.WindowedOptimizations), 5,
            "Flip-model presentation for windowed and borderless games: lower latency.", "Any profile turns it on."));
        // v2.8
        Add(SettingItem(HealthCheckId.VariableRefreshRate, "Variable Refresh Rate", Setting(WinTweak.VariableRefreshRate), 3,
            "Windows' VRR switch: tear-free frames on a G-SYNC / FreeSync display for games without native VRR.", "One click on Performance Intelligence, or the Graphics page."));
        Add(Reweigh(health.Get(HealthCheckId.AvailableRam), 15, null));
        HealthItem? load = LoadItem(inputs.CpuLoadPercent, inputs.InGame);
        Add(load);
        Add(new HealthItem(HealthCheckId.LatencyQuality, HealthSectionId.Network, "Latency Quality",
            latency.AveragePingMs is int ms ? latency.ConnectionQuality + " · " + ms + " ms" : latency.ConnectionQuality, latency.Level, 10,
            latency.AveragePingMs != null ? "Average ping, jitter and loss of the current game server." : "Measured while you are in a game.",
            latency.Level is HealthLevel.Warning or HealthLevel.Critical ? "Use a cable, close downloads or streams, or hop to a closer server." : null));

        int score = HealthScore.Calculate(items);

        // Readiness: can a game start and run well right now.
        var ready = new List<HealthItem>();
        void Ready(HealthItem? item, int weight)
        {
            if (item != null) ready.Add(item with { Weight = weight });
        }

        Ready(health.Get(HealthCheckId.AvailableRam), 25);
        Ready(load, 20);
        Ready(health.Get(HealthCheckId.NetworkConnection), 15);
        Ready(health.Get(HealthCheckId.Isolation), 10);
        Ready(items.FirstOrDefault(i => i.Id == HealthCheckId.GpuDriver), 10);
        Ready(RestoreItem(inputs.Restore), 20);
        int readiness = HealthScore.Calculate(ready);

        (int stability, List<string> factors) = FrameStabilityOf(health, inputs.RecentCpuLoads, Setting(WinTweak.GameDvr));

        var report = new GamingReport(nowUtc, score, HealthScore.BandOf(score), readiness, HealthScore.BandOf(readiness), stability, factors,
            items, ready, latency, inputs.Gpu, inputs.Settings, inputs.Restore);

        // v2.8: Performance Intelligence on the same measurements.
        return report with { Insight = PerformanceIntelligence.Analyze(report, inputs) };
    }

    /// <summary>
    /// The score the settings of a profile would give (the measured checks with the profile's
    /// settings counted as on). Shown as the profile's expected impact before it is applied.
    /// </summary>
    public static int Predict(GamingReport report, IEnumerable<WinTweak> tweaks)
    {
        if (report.TakenUtc == DateTime.MinValue) return 0;
        var on = new HashSet<WinTweak>(tweaks);
        IEnumerable<HealthItem> predicted = report.Items.Select(i =>
        {
            bool fixedByProfile = i.Id switch
            {
                HealthCheckId.PowerPlan => on.Contains(WinTweak.PowerPlan),
                HealthCheckId.GameMode => on.Contains(WinTweak.GameMode),
                HealthCheckId.Hags => on.Contains(WinTweak.Hags),
                HealthCheckId.WindowedOptimizations => on.Contains(WinTweak.WindowedOptimizations),
                HealthCheckId.VariableRefreshRate => on.Contains(WinTweak.VariableRefreshRate),
                HealthCheckId.GpuProfile => on.Contains(WinTweak.Mmcss) && on.Contains(WinTweak.GameDvr),
                _ => false
            };
            return fixedByProfile && i.Level != HealthLevel.NotApplicable ? i with { Level = HealthLevel.Good } : i;
        });
        return HealthScore.Calculate(predicted);
    }

    private static HealthItem? Reweigh(HealthItem? item, int weight, string? detail) =>
        item == null ? null : item with { Weight = weight, Detail = item.Level == HealthLevel.Good || detail == null ? item.Detail : detail };

    private static HealthItem SettingItem(HealthCheckId id, string label, WinTweakStatus? state, int weight, string detail, string fix)
    {
        if (state == null || !state.Available)
        {
            return new HealthItem(id, HealthSectionId.System, label, state == null ? "Checking…" : "Not available", HealthLevel.NotApplicable, weight,
                state == null ? detail : "Not offered by this Windows version or driver.");
        }

        string now = state.Now.StartsWith("Now: ", StringComparison.Ordinal) ? state.Now[5..] : state.Now;
        return state.Optimized
            ? new HealthItem(id, HealthSectionId.System, label, "On", HealthLevel.Good, weight, detail)
            : new HealthItem(id, HealthSectionId.System, label, Capitalize(now), HealthLevel.Warning, weight, detail, fix);
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static HealthItem DriverItem(GpuReport gpu, DateTime nowUtc)
    {
        GpuAdapterInfo? primary = gpu.Primary;
        if (primary == null)
        {
            return new HealthItem(HealthCheckId.GpuDriver, HealthSectionId.System, "Graphics Driver", gpu.TakenUtc == DateTime.MinValue ? "Checking…" : "Not detected",
                HealthLevel.NotApplicable, 10, "No graphics adapter was reported.");
        }

        if (primary.DriverAgeDays(nowUtc) is not int days)
        {
            return new HealthItem(HealthCheckId.GpuDriver, HealthSectionId.System, "Graphics Driver", primary.VendorDriverVersion, HealthLevel.NotApplicable, 10,
                "Windows did not report the driver date.");
        }

        string value = primary.VendorDriverVersion + " · " + AgeText(days);
        string fix = "Update the driver with " + (primary.Vendor switch
        {
            GpuVendor.Nvidia => "the NVIDIA App",
            GpuVendor.Amd => "AMD Software: Adrenalin Edition",
            GpuVendor.Intel => "Intel Driver & Support Assistant",
            _ => "your GPU maker's app"
        }) + " or Windows Update.";
        return days <= 180
            ? new HealthItem(HealthCheckId.GpuDriver, HealthSectionId.System, "Graphics Driver", value, HealthLevel.Good, 10, "A recent driver with current game fixes.")
            : days <= 365
                ? new HealthItem(HealthCheckId.GpuDriver, HealthSectionId.System, "Graphics Driver", value, HealthLevel.Warning, 10,
                    "Driver outdated: newer drivers carry performance and stability fixes.", fix)
                : new HealthItem(HealthCheckId.GpuDriver, HealthSectionId.System, "Graphics Driver", value, HealthLevel.Critical, 10,
                    "Driver over a year old: games can stutter or crash on old drivers.", fix);
    }

    public static string AgeText(int days) => days switch
    {
        < 1 => "today",
        < 45 => days + " day" + (days == 1 ? "" : "s") + " old",
        < 730 => (int)Math.Round(days / 30.4) + " months old",
        _ => (days / 365.25).ToString("0.#", CultureInfo.InvariantCulture) + " years old"
    };

    private static HealthItem GpuProfileItem(WinTweakStatus? mmcss, WinTweakStatus? dvr)
    {
        if (mmcss == null || dvr == null)
        {
            return new HealthItem(HealthCheckId.GpuProfile, HealthSectionId.System, "GPU Profile", "Checking…", HealthLevel.NotApplicable, 10, string.Empty);
        }

        int on = (mmcss.Optimized ? 1 : 0) + (dvr.Optimized ? 1 : 0);
        string value = on == 2 ? "Optimized" : on == 1 ? (mmcss.Optimized ? "Capture still on" : "Default priority") : "Windows default";
        return on == 2
            ? new HealthItem(HealthCheckId.GpuProfile, HealthSectionId.System, "GPU Profile", value, HealthLevel.Good, 10,
                "Games get high GPU priority and the GPU is not recording in the background.")
            : new HealthItem(HealthCheckId.GpuProfile, HealthSectionId.System, "GPU Profile", value, HealthLevel.Warning, 10,
                "GPU profile not optimized: " + (mmcss.Optimized ? "" : "games get default GPU priority") + (on == 0 ? " and " : "") +
                (dvr.Optimized ? "" : "Game Bar records in the background") + ".",
                "Competitive or Maximum Performance sets both.");
    }

    private static HealthItem PreferenceItem(GpuReport gpu)
    {
        string value = GpuDetector.PreferenceName(gpu.RobloxPreference);
        if (!gpu.Hybrid)
        {
            return new HealthItem(HealthCheckId.GraphicsPreference, HealthSectionId.System, "Roblox Graphics Preference", value, HealthLevel.NotApplicable, 5,
                "One GPU: Roblox always uses it.");
        }

        return gpu.RobloxPreference == GraphicsPreference.HighPerformance
            ? new HealthItem(HealthCheckId.GraphicsPreference, HealthSectionId.System, "Roblox Graphics Preference", value, HealthLevel.Good, 5,
                "Roblox runs on the dedicated GPU.")
            : new HealthItem(HealthCheckId.GraphicsPreference, HealthSectionId.System, "Roblox Graphics Preference", value, HealthLevel.Warning, 5,
                "On a PC with two GPUs, Windows may run Roblox on the slower integrated one.",
                "Windows & Gaming > Graphics: Apply High Performance (one click, restorable).");
    }

    private static HealthItem LoadItem(int? cpu, bool inGame)
    {
        if (cpu is not int p)
        {
            return new HealthItem(HealthCheckId.BackgroundLoad, HealthSectionId.System, "Background Load", "Measuring…", HealthLevel.NotApplicable, 10,
                "CPU load is measured between two health samples.");
        }

        // With a game running, part of the load is the game itself.
        int good = inGame ? 60 : 35, warn = inGame ? 85 : 70;
        HealthLevel level = p < good ? HealthLevel.Good : p < warn ? HealthLevel.Warning : HealthLevel.Critical;
        return new HealthItem(HealthCheckId.BackgroundLoad, HealthSectionId.System, "Background Load", "CPU " + p + "%" + (inGame ? " (game running)" : string.Empty), level, 10,
            level == HealthLevel.Good ? "Plenty of CPU time is free for the game." : "Background programs are using CPU time the game needs.",
            level == HealthLevel.Good ? null : "Close downloads, browsers and launchers you are not using (Task Manager > Processes, sort by CPU).");
    }

    private static HealthItem RestoreItem(RestoreHealthReport restore) => restore.Rows.Count == 0
        ? new HealthItem(HealthCheckId.RestoreCapability, HealthSectionId.YtzStrap, "Restore Capability", "Checking…", HealthLevel.NotApplicable, 20, string.Empty)
        : restore.Compromised
            ? new HealthItem(HealthCheckId.RestoreCapability, HealthSectionId.YtzStrap, "Restore Capability", "Compromised", HealthLevel.Critical, 20,
                restore.Summary, "Windows & Gaming > GPU & Profiles: Export Restore File, then fix or remove the damaged backup.")
            : new HealthItem(HealthCheckId.RestoreCapability, HealthSectionId.YtzStrap, "Restore Capability", "Restorable", HealthLevel.Good, 20, restore.Summary);

    /// <summary>
    /// FPS Stability from the system factors that cause frame-time spikes (YTZStrap never reads
    /// Roblox's frames): CPU load swings and saturation, memory pressure, a power-saving plan, a
    /// coarse timer while a game runs, and background capture. 100 = none of them present.
    /// </summary>
    public static (int Score, List<string> Factors) FrameStabilityOf(ClientHealthSnapshot health, IReadOnlyList<int> cpu, WinTweakStatus? dvr)
    {
        double penalty = 0;
        var factors = new List<string>();

        if (cpu.Count >= 3)
        {
            double mean = cpu.Average();
            double sd = Math.Sqrt(cpu.Average(c => (c - mean) * (c - mean)));
            if (sd >= 8)
            {
                penalty += Math.Min(30, sd * 1.5);
                factors.Add("CPU load swings ±" + (int)Math.Round(sd) + "%");
            }

            if (mean > 70)
            {
                penalty += Math.Min(25, mean - 70);
                factors.Add("CPU busy " + (int)Math.Round(mean) + "%");
            }
        }

        if (health.Get(HealthCheckId.AvailableRam) is { } ram && ram.Level is HealthLevel.Warning or HealthLevel.Critical)
        {
            penalty += ram.Level == HealthLevel.Critical ? 25 : 12;
            factors.Add("low free memory");
        }

        if (health.Get(HealthCheckId.PowerPlan) is { Level: HealthLevel.Warning })
        {
            penalty += 15;
            factors.Add("power-saving plan");
        }

        if (health.Get(HealthCheckId.TimerResolution) is { Level: HealthLevel.Warning })
        {
            penalty += 10;
            factors.Add("coarse timer");
        }

        if (dvr is { Available: true, Optimized: false })
        {
            penalty += 10;
            factors.Add("background capture on");
        }

        return ((int)Math.Round(Math.Clamp(100 - penalty, 0, 100)), factors);
    }

    /// <summary>Average, jitter (mean change between readings), loss, stability and quality of the current server.</summary>
    public static LatencyAnalysis AnalyzeLatency(bool inGame, IReadOnlyList<PingReading> readings, string region, bool wifi)
    {
        if (!inGame) return LatencyAnalysis.None(wifi);

        List<int> ms = readings.Where(r => r.Measured).Select(r => r.Milliseconds!.Value).ToList();
        if (ms.Count == 0)
        {
            return new LatencyAnalysis(true, readings.Count, null, null, readings.Count == 0 ? 0 : 100, null,
                readings.Count == 0 ? "Measuring…" : "Server filters pings", RegionName(region), "--", wifi);
        }

        int average = (int)Math.Round(ms.Average());
        int? jitter = ms.Count >= 2 ? (int)Math.Round(ms.Zip(ms.Skip(1), (a, b) => Math.Abs(b - a)).Average()) : null;
        int loss = readings.Count == 0 ? 0 : (int)Math.Round(100.0 * readings.Count(r => !r.Measured) / readings.Count);
        int stability = (int)Math.Round(Math.Clamp(100 - (jitter ?? 0) * 3.0 - loss * 2.0 - Math.Max(0, average - 150) * 0.2, 0, 100));

        string quality = average < 50 && (jitter ?? 0) < 5 && loss == 0 ? "Excellent"
            : average < 90 && (jitter ?? 0) < 15 && loss < 5 ? "Good"
            : average < 150 && (jitter ?? 0) < 30 && loss < 15 ? "Fair"
            : "Poor";
        string regionQuality = average < 40 ? "Nearby" : average < 90 ? "Good" : average < 160 ? "Distant" : "Very distant";
        return new LatencyAnalysis(true, readings.Count, average, jitter, loss, stability, quality, RegionName(region), regionQuality, wifi);
    }

    private static string RegionName(string region) =>
        string.IsNullOrWhiteSpace(region) || region.StartsWith("Locating", StringComparison.Ordinal) ? "Locating…" : DiagnosticReport.Sanitize(region);
}
