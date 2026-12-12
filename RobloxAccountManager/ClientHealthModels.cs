// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Text;

namespace RobloxAccountManager;

/// <summary>v2.3: how one health check stands. NotApplicable is shown but never scored.</summary>
public enum HealthLevel
{
    NotApplicable,
    Good,
    Warning,
    Critical
}

/// <summary>v2.3: the four dashboard sections.</summary>
public enum HealthSectionId
{
    System,
    Process,
    Network,
    YtzStrap
}

/// <summary>v2.3: the score bands (90-100 Excellent, 75-89 Good, 50-74 Needs Attention, 0-49 Poor).</summary>
public enum HealthBand
{
    Excellent,
    Good,
    NeedsAttention,
    Poor
}

/// <summary>
/// v2.3: every check the dashboard shows, by a stable id. Future Auto Heal / Repair Wizard steps
/// and Historical Tracking key on these ids, never on the display text.
/// </summary>
public enum HealthCheckId
{
    PowerPlan,
    GameMode,
    TimerResolution,
    AvailableRam,
    TotalRam,
    WindowsUptime,
    RobloxProcess,
    MainClient,
    ProcessPriority,
    EcoQos,
    SoloBoost,
    DnsProfile,
    Ping,
    NetworkConnection,
    ActiveProfile,
    ThemeSync,
    Isolation,
    LastOptimization,
    AppVersion,

    // v2.7: Gaming Performance checks (appended; scored only in the Gaming Performance Score, never in the health score).
    GpuDriver,
    Hags,
    GraphicsPreference,
    WindowedOptimizations,
    BackgroundLoad,
    LatencyQuality,
    GpuProfile,
    FrameStability,
    RestoreCapability,

    // v2.8 (appended; Gaming Performance Score only)
    VariableRefreshRate
}

/// <summary>
/// v2.3: one dashboard row. Weight is its share of the health score (0: shown only).
/// Recommendation is the plain-English fix (the seed of a future Repair Wizard step).
/// Values never contain user names, machine names, paths or IP addresses.
/// </summary>
public sealed record HealthItem(
    HealthCheckId Id,
    HealthSectionId Section,
    string Label,
    string Value,
    HealthLevel Level,
    int Weight,
    string Detail,
    string? Recommendation = null)
{
    public bool Scored => Level != HealthLevel.NotApplicable && Weight > 0;
}

/// <summary>v2.3: one complete sample of every check, with its score.</summary>
public sealed record ClientHealthSnapshot(DateTime TakenUtc, IReadOnlyList<HealthItem> Items, int Score, HealthBand Band)
{
    public static readonly ClientHealthSnapshot Empty = new(DateTime.MinValue, Array.Empty<HealthItem>(), 0, HealthBand.Poor);

    public IEnumerable<HealthItem> InSection(HealthSectionId section) => Items.Where(i => i.Section == section);

    public HealthItem? Get(HealthCheckId id) => Items.FirstOrDefault(i => i.Id == id);

    /// <summary>Warnings and critical items, the most costly to the score first (the Auto Heal queue).</summary>
    public IReadOnlyList<HealthItem> Issues => Items
        .Where(i => i.Scored && i.Level is HealthLevel.Warning or HealthLevel.Critical)
        .OrderByDescending(i => i.Weight * (i.Level == HealthLevel.Critical ? 2 : 1))
        .ToList();

    /// <summary>
    /// A plain-text report for a future Diagnostics Export: the same scrubbed values the dashboard
    /// shows (no user names, machine names, paths or addresses).
    /// </summary>
    public string ToReport()
    {
        var sb = new StringBuilder();
        sb.Append(AppBrand.Name).Append(" Client Health  ·  ").Append(AppBrand.Credit).AppendLine();
        sb.Append("Taken ").Append(TakenUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append(" UTC  ·  Score ")
          .Append(Score).Append(" / 100 (").Append(HealthScore.BandName(Band)).AppendLine(")");

        foreach (HealthSectionId section in Enum.GetValues<HealthSectionId>())
        {
            sb.AppendLine().AppendLine(HealthScore.SectionTitle(section));
            foreach (HealthItem item in InSection(section))
            {
                sb.Append("  [").Append(HealthScore.LevelTag(item.Level)).Append("] ").Append(item.Label).Append(": ").AppendLine(item.Value);
            }
        }

        return sb.ToString();
    }
}

/// <summary>
/// v2.3: the 0-100 health score. Every scored item contributes its Weight: Good counts fully,
/// Warning half, Critical nothing; NotApplicable items (no game running, a feature switched off)
/// are left out of both sides, so they never pull the score down.
/// score = round(100 x sum(weight x factor) / sum(weight)).
/// </summary>
public static class HealthScore
{
    public static double Factor(HealthLevel level) => level switch
    {
        HealthLevel.Good => 1.0,
        HealthLevel.Warning => 0.5,
        _ => 0.0
    };

    public static int Calculate(IEnumerable<HealthItem> items)
    {
        double total = 0, earned = 0;
        foreach (HealthItem item in items)
        {
            if (!item.Scored) continue;
            total += item.Weight;
            earned += item.Weight * Factor(item.Level);
        }

        return total <= 0 ? 100 : (int)Math.Round(100.0 * earned / total, MidpointRounding.AwayFromZero);
    }

    public static HealthBand BandOf(int score) => score switch
    {
        >= 90 => HealthBand.Excellent,
        >= 75 => HealthBand.Good,
        >= 50 => HealthBand.NeedsAttention,
        _ => HealthBand.Poor
    };

    public static string BandName(HealthBand band) => band switch
    {
        HealthBand.Excellent => "Excellent",
        HealthBand.Good => "Good",
        HealthBand.NeedsAttention => "Needs Attention",
        _ => "Poor"
    };

    /// <summary>The theme color of a band (the same status colors every YTZStrap pill uses).</summary>
    public static Color ColorOf(HealthBand band) => band switch
    {
        HealthBand.Excellent => StrapPalette.Emerald,
        HealthBand.Good => StrapPalette.Blue,
        HealthBand.NeedsAttention => StrapPalette.Amber,
        _ => StrapPalette.Coral
    };

    public static Color ColorOf(HealthLevel level) => level switch
    {
        HealthLevel.Good => StrapPalette.Emerald,
        HealthLevel.Warning => StrapPalette.Amber,
        HealthLevel.Critical => StrapPalette.Coral,
        _ => StrapPalette.Muted
    };

    public static string LevelTag(HealthLevel level) => level switch
    {
        HealthLevel.Good => "OK",
        HealthLevel.Warning => "WARN",
        HealthLevel.Critical => "FAIL",
        _ => "INFO"
    };

    public static string SectionTitle(HealthSectionId section) => section switch
    {
        HealthSectionId.System => "System Health",
        HealthSectionId.Process => "Process Health",
        HealthSectionId.Network => "Network Health",
        _ => AppBrand.Name + " Status"
    };
}

/// <summary>
/// v2.3: the app-level state the monitor cannot read on its own, gathered by Form1 on the UI
/// thread from the services it already runs (no logic is repeated in the monitor).
/// </summary>
public sealed class ClientHealthInputs
{
    public string DataFolder { get; init; } = string.Empty;
    public IReadOnlyCollection<int> MainPids { get; init; } = Array.Empty<int>();
    public SoloBoostStatus Boost { get; init; } = SoloBoostStatus.Off;
    public bool InGame { get; init; }
    public int? PingMs { get; init; }
    public string PingSource { get; init; } = string.Empty;
    public string ActiveProfile { get; init; } = string.Empty;
    public string? ActivePreset { get; init; }
    public ClientThemeSyncManager? Theme { get; init; }
    public bool ThemeSyncEnabled { get; init; }

    /// <summary>
    /// v2.6: true for the one-minute heartbeat while no health page is open. Its slow checks (powercfg,
    /// the theme manifest, the isolated client) then live five minutes instead of one, so the
    /// heartbeat no longer starts powercfg every minute.
    /// </summary>
    public bool Background { get; init; }
}
