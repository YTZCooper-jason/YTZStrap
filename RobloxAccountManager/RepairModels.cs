// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>v2.4: how a repair may run.</summary>
public enum RepairSafety
{
    /// <summary>Uses only YTZStrap's own settings and files: "Fix All Safe Issues" and Auto Heal may run it.</summary>
    Safe,

    /// <summary>Changes Windows: only on request, after the consent dialog and Windows' UAC prompt. Never automatic.</summary>
    NeedsApproval,

    /// <summary>Needs the user (hardware, a cable, a decision): the wizard shows the recommended fix.</summary>
    Manual,

    /// <summary>No existing YTZStrap system can do it, so YTZStrap does not.</summary>
    NotSupported
}

/// <summary>v2.4: the repair actions, each backed by an existing YTZStrap service.</summary>
public enum RepairActionId
{
    None,

    /// <summary>WindowsOptimizer Apply (consent + UAC): the recommended power plan and every missing tweak.</summary>
    ReapplyWindowsOptimization,

    /// <summary>SoloBoostEngine: Solo Game Boost on (by request only) and one boost pass (1 ms timer, High priority, no EcoQoS).</summary>
    ReapplyTimerConfiguration,

    /// <summary>ClientThemeSyncManager.ApplyNow: rebuilds the Roblox UI tint in the isolated client.</summary>
    RebuildThemeSync,

    /// <summary>IsolatedClientManager.EnsureSynced: rebuilds the isolated client for the installed Roblox version.</summary>
    RebuildIsolatedClient,

    /// <summary>Not available: YTZStrap only benchmarks resolvers; which DNS Windows uses stays the user's choice.</summary>
    ReapplyDnsProfile
}

/// <summary>v2.4: what can be done about one issue.</summary>
public sealed record RepairDefinition(RepairActionId Action, string Title, RepairSafety Safety, bool AutoHealAllowed, string Description)
{
    public bool CanRun => Action != RepairActionId.None && Safety is RepairSafety.Safe or RepairSafety.NeedsApproval;
}

/// <summary>v2.4: one active issue from the health snapshot and its repair.</summary>
public sealed record RepairCandidate(HealthItem Issue, RepairDefinition Repair)
{
    public string Severity => Issue.Level == HealthLevel.Critical ? "Critical" : "Warning";

    public string Availability => Repair.Safety switch
    {
        RepairSafety.Safe => "Safe · 1-click",
        RepairSafety.NeedsApproval => "Needs approval (UAC)",
        RepairSafety.Manual => "Manual (see fix)",
        _ => "Not available"
    };

    /// <summary>The Health Dashboard's recommendation when it has one, else the repair's description.</summary>
    public string RecommendedFix => Repair.Safety is RepairSafety.Safe or RepairSafety.NeedsApproval
        ? Repair.Title + ": " + Repair.Description
        : Issue.Recommendation ?? Repair.Description;
}

/// <summary>v2.4: the result of one repair run.</summary>
public sealed record RepairOutcome(bool Success, string Note, bool Recorded = true);

/// <summary>v2.4: one line of StrapData\repair_history.json (local only; notes are scrubbed of personal paths).</summary>
public sealed class RepairHistoryEntry
{
    public DateTime AtUtc { get; set; }
    public HealthCheckId Issue { get; set; }
    public string IssueLabel { get; set; } = string.Empty;
    public RepairActionId Action { get; set; }
    public string ActionTaken { get; set; } = string.Empty;
    public bool Success { get; set; }
    public string Notes { get; set; } = string.Empty;
    public bool Automatic { get; set; }
}

/// <summary>
/// v2.4: which repair belongs to which HealthCheckId. Only actions existing YTZStrap systems already
/// perform are offered; nothing touches Roblox's memory, network traffic, security or program files.
/// </summary>
public static class RepairCatalog
{
    private static readonly RepairDefinition Optimize = new(RepairActionId.ReapplyWindowsOptimization,
        "Re-apply Windows Optimization", RepairSafety.NeedsApproval, false,
        "restores the recommended power plan and every missing Windows setting (consent dialog, then Windows' UAC prompt; restorable in one click)");

    private static readonly RepairDefinition Timer = new(RepairActionId.ReapplyTimerConfiguration,
        "Re-apply timer configuration", RepairSafety.Safe, true,
        "Solo Game Boost's 1 ms timer, High priority and no power throttling for your Main client, re-applied now");

    private static readonly RepairDefinition Theme = new(RepairActionId.RebuildThemeSync,
        "Rebuild theme synchronization", RepairSafety.Safe, true,
        "re-tints the isolated Roblox client's UI in your color (originals stay backed up)");

    private static readonly RepairDefinition Isolation = new(RepairActionId.RebuildIsolatedClient,
        "Rebuild isolated client", RepairSafety.Safe, true,
        "rebuilds YTZStrap's own client copy from the installed Roblox (stock Roblox is only read)");

    private static readonly RepairDefinition Dns = new(RepairActionId.ReapplyDnsProfile,
        "DNS profile", RepairSafety.NotSupported, false,
        "YTZStrap never changes your DNS: compare resolvers on Low Latency & Network and set one in Windows if you like");

    private static RepairDefinition Manual(HealthItem item) => new(RepairActionId.None, "Manual fix", RepairSafety.Manual, false,
        item.Recommendation ?? "No automatic repair: see the details on the Health Dashboard.");

    /// <summary>The repair for one health item.</summary>
    public static RepairDefinition For(HealthItem item) => item.Id switch
    {
        HealthCheckId.PowerPlan or HealthCheckId.LastOptimization => Optimize,
        HealthCheckId.TimerResolution or HealthCheckId.ProcessPriority or HealthCheckId.EcoQos or HealthCheckId.SoloBoost => Timer,
        HealthCheckId.ThemeSync when item.Level == HealthLevel.Warning => Theme,
        HealthCheckId.Isolation when item.Level == HealthLevel.Warning => Isolation,
        HealthCheckId.DnsProfile => Dns,
        _ => Manual(item)
    };

    /// <summary>The active issues of a snapshot (most costly first) with their repairs.</summary>
    public static IReadOnlyList<RepairCandidate> Plan(ClientHealthSnapshot snapshot) =>
        snapshot.Issues.Select(i => new RepairCandidate(i, For(i))).ToList();
}
