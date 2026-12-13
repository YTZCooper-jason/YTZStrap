// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RobloxAccountManager;

// =========================================================================
// Scheduled Maintenance
// =========================================================================

/// <summary>v2.5: when scheduled maintenance runs.</summary>
public enum MaintenanceSchedule
{
    Disabled,
    Startup,
    Daily,
    Weekly
}

/// <summary>v2.5: what a maintenance run does.</summary>
[Flags]
public enum MaintenanceTasks
{
    None = 0,
    HealthScan = 1,
    DiagnosticsRefresh = 2,
    SafeRepairs = 4,
    ReportGeneration = 8,
    Default = HealthScan | DiagnosticsRefresh | SafeRepairs
}

/// <summary>v2.5: one maintenance run (the last 10 are kept in the strap settings).</summary>
public sealed class MaintenanceRunRecord
{
    public DateTime AtUtc { get; set; }
    public string Trigger { get; set; } = string.Empty;
    public int Score { get; set; }
    public int Repairs { get; set; }
    public int RepairsFailed { get; set; }
    public bool ReportSaved { get; set; }
    public string Note { get; set; } = string.Empty;
}

/// <summary>
/// v2.5: the schedule rules. Runs are driven by the existing one-minute health heartbeat (the
/// v2.4 Auto Heal timer); each due time triggers exactly one run, and the last-run time is saved
/// before any task starts, so a failing run can never repeat in a loop.
/// </summary>
public static class MaintenanceScheduler
{
    public const int MaxLog = 10;

    /// <summary>A run at startup waits this long after the window opens (the app settles first).</summary>
    public static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(2);

    public static string Name(MaintenanceSchedule schedule) => schedule switch
    {
        MaintenanceSchedule.Startup => "Run at Startup",
        MaintenanceSchedule.Daily => "Daily",
        MaintenanceSchedule.Weekly => "Weekly",
        _ => "Disabled"
    };

    /// <summary>The saved enum name; anything else (numbers, unknown text) is Disabled.</summary>
    public static MaintenanceSchedule Parse(string? value) =>
        value != null && !int.TryParse(value, out _) && Enum.TryParse(value, ignoreCase: true, out MaintenanceSchedule s) && Enum.IsDefined(s)
            ? s : MaintenanceSchedule.Disabled;

    public static string TaskNames(MaintenanceTasks tasks)
    {
        var names = new List<string>();
        if (tasks.HasFlag(MaintenanceTasks.HealthScan)) names.Add("Health Scan");
        if (tasks.HasFlag(MaintenanceTasks.DiagnosticsRefresh)) names.Add("Diagnostics Refresh");
        if (tasks.HasFlag(MaintenanceTasks.SafeRepairs)) names.Add("Safe Repairs");
        if (tasks.HasFlag(MaintenanceTasks.ReportGeneration)) names.Add("Report");
        return names.Count == 0 ? "No tasks selected" : string.Join(", ", names);
    }

    /// <summary>
    /// The next due time (UTC), or null when nothing is scheduled. Startup: once per app start,
    /// StartupDelay after it. Daily / Weekly: 24 h / 7 days after the last run (a missed run happens
    /// at the next heartbeat after the app starts).
    /// </summary>
    public static DateTime? NextRunUtc(MaintenanceSchedule schedule, DateTime? lastRunUtc, DateTime appStartUtc, bool ranThisSession)
    {
        switch (schedule)
        {
            case MaintenanceSchedule.Startup:
                return ranThisSession ? null : appStartUtc + StartupDelay;
            case MaintenanceSchedule.Daily:
            case MaintenanceSchedule.Weekly:
                TimeSpan every = schedule == MaintenanceSchedule.Daily ? TimeSpan.FromDays(1) : TimeSpan.FromDays(7);
                DateTime earliest = appStartUtc + StartupDelay;
                if (lastRunUtc is not DateTime last) return earliest;
                DateTime due = last + every;
                return due < earliest ? earliest : due;
            default:
                return null;
        }
    }

    /// <summary>"Today 14:05", "Tomorrow 09:00", "Mon 12 Jan 09:00", "Next app start" or "Not scheduled".</summary>
    public static string DescribeNext(DateTime? nextUtc, MaintenanceSchedule schedule, DateTime nowUtc)
    {
        if (nextUtc is not DateTime next)
        {
            return schedule == MaintenanceSchedule.Startup ? "Next app start" : "Not scheduled";
        }

        if (next <= nowUtc) return "Due now";
        DateTime local = next.ToLocalTime();
        DateTime today = nowUtc.ToLocalTime().Date;
        string time = local.ToString("HH:mm", CultureInfo.CurrentCulture);
        if (local.Date == today) return "Today " + time;
        if (local.Date == today.AddDays(1)) return "Tomorrow " + time;
        return local.ToString("ddd d MMM", CultureInfo.CurrentCulture) + " " + time;
    }
}

// =========================================================================
// Smart Recommendations
// =========================================================================

public enum RecommendationSeverity
{
    Info,
    Warning,
    Critical
}

/// <summary>
/// v2.5: one recommendation: what, why, how urgent, and what to do. v2.6: Area groups it
/// (Overall, System, Network, YTZStrap, Repairs) and Impact is the score points its issues cost now.
/// </summary>
public sealed record MaintenanceRecommendation(string Id, string Title, string Reason, RecommendationSeverity Severity, string SuggestedAction,
    string Area = "Overall", int Impact = 0, string Effect = "")
{
    /// <summary>v2.7: the expected gain in score points ("+6 pts"), or empty.</summary>
    public string GainText => Impact > 0 ? "+" + Impact + " pt" + (Impact == 1 ? "" : "s") : string.Empty;

    public string SeverityName => Severity.ToString();

    public Color Color => Severity switch
    {
        RecommendationSeverity.Critical => StrapPalette.Coral,
        RecommendationSeverity.Warning => StrapPalette.Amber,
        _ => StrapPalette.Blue
    };

    /// <summary>Tooltip and report text: area, severity, impact, reason and action.</summary>
    public string Explain() =>
        Area + "  ·  " + SeverityName + (Impact > 0 ? "  ·  costs " + Impact + " point" + (Impact == 1 ? "" : "s") : string.Empty) +
        (Effect.Length > 0 ? "  ·  affects " + Effect : string.Empty) + "\n" +
        Reason + "\nSuggested: " + SuggestedAction;
}

/// <summary>
/// v2.5: rule-based recommendations (local rules only: no AI service, no cloud) from the data
/// the Diagnostics Center already computes: the live snapshot's issues, the score history
/// (average, last-hour trend) and the repair analytics (most common issue, most failed repair,
/// repairs this week).
/// v2.6: severity follows the issue's own health level and goes up one step when the issue keeps
/// coming back; each one says how many score points it costs; the list is ordered by severity,
/// then by those points, then by area, so the most useful fix is always on top.
/// </summary>
public static class MaintenanceRecommender
{
    private static readonly string[] AreaOrder = { "Overall", "System", "Network", "YTZStrap", "Repairs" };

    public static IReadOnlyList<MaintenanceRecommendation> Recommend(ClientHealthSnapshot snapshot, HealthHistoryStats stats, RepairAnalytics analytics)
    {
        var list = new List<MaintenanceRecommendation>();
        void Add(MaintenanceRecommendation r)
        {
            if (list.All(x => x.Id != r.Id)) list.Add(r);
        }

        bool sampled = snapshot.TakenUtc != DateTime.MinValue;
        HealthItem? Issue(HealthCheckId id) => snapshot.Issues.FirstOrDefault(i => i.Id == id);
        bool Recurring(params HealthCheckId[] ids) =>
            (analytics.MostCommonIssueId is HealthCheckId c && ids.Contains(c) && analytics.Total >= 3) ||
            (analytics.MostRepeatedIssue7DaysId is HealthCheckId r && ids.Contains(r) && analytics.MostRepeatedIssue7DaysCount >= 3);
        bool FailedMost(RepairActionId action) => analytics.MostFailedRepairId == action && analytics.MostFailedRepairCount > 0;
        int average = stats.Samples > 0 ? stats.Average : snapshot.Score;

        // The issue's level sets the severity; a recurring issue goes up one step.
        static RecommendationSeverity FromLevel(HealthLevel? level) => level switch
        {
            HealthLevel.Critical => RecommendationSeverity.Critical,
            HealthLevel.Warning => RecommendationSeverity.Warning,
            _ => RecommendationSeverity.Info
        };
        static RecommendationSeverity Raise(RecommendationSeverity s, bool raise) =>
            raise && s < RecommendationSeverity.Critical ? s + 1 : s;

        string Because(HealthItem? item, int points, bool recurring, string fallback)
        {
            string text = item != null ? item.Label + " is " + item.Value + "." : fallback;
            if (points > 0) text += " It costs " + points + " point" + (points == 1 ? "" : "s") + " of the health score.";
            if (recurring) text += " It keeps coming back after repairs.";
            return text;
        }

        // Overall health first.
        if (sampled && average < 50)
        {
            Add(new("low-average", "Run maintenance now",
                "The average health score is " + average + " / 100 (Poor), so several things need attention.",
                RecommendationSeverity.Critical, "Press Run Maintenance Now, then fix what is left in the Repair Wizard.", "Overall", 100 - average));
        }

        if (stats.HourTrend is int trend && trend <= -10)
        {
            Add(new("declining", "Health is going down",
                "The score fell " + (-trend) + " points in the last hour.",
                trend <= -25 ? RecommendationSeverity.Critical : RecommendationSeverity.Warning,
                "Save a snapshot now, repair, then press Compare to see what changed.", "Overall", -trend));
        }

        // Windows Optimization (power plan / the six tweaks).
        HealthItem? opt = Issue(HealthCheckId.PowerPlan) ?? Issue(HealthCheckId.LastOptimization);
        bool optRecurring = Recurring(HealthCheckId.LastOptimization, HealthCheckId.PowerPlan);
        if (opt != null || optRecurring || FailedMost(RepairActionId.ReapplyWindowsOptimization))
        {
            int points = PointsLost(snapshot, HealthCheckId.PowerPlan, HealthCheckId.LastOptimization);
            Add(new("windows-optimization", "Run Windows Optimization",
                Because(opt, points, optRecurring, "Windows settings keep drifting from the recommended values."),
                Raise(FromLevel(opt?.Level), optRecurring),
                "Windows Optimization > Optimize Windows for Gaming (backed up first, asks for Administrator approval).", "System", points));
        }

        // Theme sync.
        HealthItem? theme = Issue(HealthCheckId.ThemeSync);
        bool themeRecurring = Recurring(HealthCheckId.ThemeSync);
        if (theme != null || themeRecurring || FailedMost(RepairActionId.RebuildThemeSync))
        {
            bool critical = theme?.Level == HealthLevel.Critical;
            int points = PointsLost(snapshot, HealthCheckId.ThemeSync);
            Add(new("theme-sync", "Review Theme Sync",
                Because(theme, points, themeRecurring,
                    FailedMost(RepairActionId.RebuildThemeSync)
                        ? "Theme sync repairs failed " + analytics.MostFailedRepairCount + " time" + (analytics.MostFailedRepairCount == 1 ? "" : "s") + "."
                        : "Theme sync needed repairs repeatedly."),
                Raise(theme == null ? RecommendationSeverity.Warning : FromLevel(theme.Level), themeRecurring),
                critical ? "Appearance > Adopt / Reset Old Backup." : "Close Roblox, then Appearance > Apply Theme to Roblox Now.", "YTZStrap", points));
        }

        // Network: a bad ping counts; Wi-Fi alone is a choice, so it stays Info unless it keeps causing issues.
        HealthItem? ping = Issue(HealthCheckId.Ping);
        HealthItem? link = Issue(HealthCheckId.NetworkConnection);
        HealthItem? net = ping ?? link;
        bool netRecurring = Recurring(HealthCheckId.NetworkConnection, HealthCheckId.Ping);
        if (net != null || netRecurring)
        {
            int points = PointsLost(snapshot, HealthCheckId.NetworkConnection, HealthCheckId.Ping);
            RecommendationSeverity severity = link?.Level == HealthLevel.Critical ? RecommendationSeverity.Critical
                : ping != null ? FromLevel(ping.Level) : RecommendationSeverity.Info;
            Add(new("network", "Investigate Network Health",
                Because(net, points, netRecurring, "Network issues are among the most common."),
                Raise(severity, netRecurring),
                net?.Recommendation ?? "Use a cable, close downloads, and compare DNS resolvers on Low Latency & Network.", "Network", points));
        }

        // Isolated client.
        HealthItem? iso = Issue(HealthCheckId.Isolation);
        bool isoRecurring = Recurring(HealthCheckId.Isolation);
        if (iso != null || isoRecurring || FailedMost(RepairActionId.RebuildIsolatedClient))
        {
            int points = PointsLost(snapshot, HealthCheckId.Isolation);
            Add(new("isolated-client", "Rebuild Isolated Client",
                Because(iso, points, isoRecurring, "Isolated client repairs failed or repeated."),
                Raise(iso == null ? RecommendationSeverity.Warning : FromLevel(iso.Level), isoRecurring),
                iso?.Level == HealthLevel.Critical ? iso.Recommendation ?? "Install Roblox." : "Repair Wizard > Rebuild isolated client (with Roblox closed).",
                "YTZStrap", points));
        }

        // Timer / priority / Solo Boost: an opt-in feature, so Info unless it is repeatedly needed.
        HealthItem? boost = Issue(HealthCheckId.SoloBoost) ?? Issue(HealthCheckId.TimerResolution) ?? Issue(HealthCheckId.ProcessPriority) ?? Issue(HealthCheckId.EcoQos);
        if (boost != null)
        {
            bool boostRecurring = Recurring(HealthCheckId.SoloBoost, HealthCheckId.TimerResolution, HealthCheckId.ProcessPriority, HealthCheckId.EcoQos);
            int points = PointsLost(snapshot, HealthCheckId.SoloBoost, HealthCheckId.TimerResolution, HealthCheckId.ProcessPriority, HealthCheckId.EcoQos);
            Add(new("solo-boost", "Turn on Solo Game Boost", Because(boost, points, boostRecurring, string.Empty),
                Raise(RecommendationSeverity.Info, boostRecurring),
                "Repair Wizard > Re-apply timer configuration, or Solo Home > Solo Game Boost.", "System", points));
        }

        // RAM.
        HealthItem? ram = Issue(HealthCheckId.AvailableRam);
        if (ram != null)
        {
            int points = PointsLost(snapshot, HealthCheckId.AvailableRam);
            Add(new("memory", "Free up memory", Because(ram, points, false, string.Empty),
                FromLevel(ram.Level), ram.Recommendation ?? "Close unused programs or alts.", "System", points));
        }

        // Repair frequency.
        if (analytics.MostRepeatedIssue7DaysCount >= 3)
        {
            Add(new("recurring", "Fix a recurring issue",
                analytics.MostRepeatedIssue7Days + " was repaired " + analytics.MostRepeatedIssue7DaysCount + " times this week: repairs only treat it.",
                analytics.MostRepeatedIssue7DaysCount >= 7 ? RecommendationSeverity.Critical : RecommendationSeverity.Warning,
                "Open the Health Dashboard and follow that issue's recommended fix.", "Repairs", 0));
        }

        if (analytics.Failed >= 3 && analytics.SuccessRate is int rate && rate < 50)
        {
            Add(new("failing-repairs", "Repairs are failing",
                analytics.Failed + " of " + analytics.Total + " repairs failed, " + analytics.MostFailedRepair + " most often.",
                RecommendationSeverity.Warning, "Close Roblox before repairing, and read the notes in the Repair History.", "Repairs", 0));
        }

        if (list.Count == 0)
        {
            Add(new("all-good", "No action needed",
                sampled ? "Health is " + HealthScore.BandName(snapshot.Band) + " (" + snapshot.Score + ") with no active issues." : "No issues found yet.",
                RecommendationSeverity.Info, "Keep a Weekly maintenance schedule to stay on top of it.", "Overall", 0));
        }

        return list
            .OrderByDescending(r => r.Severity)
            .ThenByDescending(r => r.Impact)
            .ThenBy(r => Array.IndexOf(AreaOrder, r.Area))
            .ToList();
    }

    /// <summary>
    /// v2.7: Gaming Performance recommendations, from the same rules engine: severity from the
    /// check's level, impact (the expected gain) from the points the check costs in the Gaming
    /// Performance Score, Effect = what it changes in game. Ordered like the health ones.
    /// </summary>
    public static IReadOnlyList<MaintenanceRecommendation> RecommendGaming(GamingReport report)
    {
        var list = new List<MaintenanceRecommendation>();
        if (report.TakenUtc == DateTime.MinValue) return list;

        HealthItem? Issue(HealthCheckId id) => report.Get(id) is { Scored: true, Level: HealthLevel.Warning or HealthLevel.Critical } i ? i : null;
        int Gain(HealthCheckId id) => PointsLost(report.Items, id);
        static RecommendationSeverity FromLevel(HealthLevel level) => level == HealthLevel.Critical ? RecommendationSeverity.Critical
            : level == HealthLevel.Warning ? RecommendationSeverity.Warning : RecommendationSeverity.Info;

        void Rule(HealthCheckId id, string key, string title, string effect, string area, RecommendationSeverity? cap = null)
        {
            if (Issue(id) is not { } item) return;
            RecommendationSeverity severity = FromLevel(item.Level);
            if (cap is RecommendationSeverity c && severity > c) severity = c;
            list.Add(new MaintenanceRecommendation(key, title, item.Label + " is " + item.Value + ". " + item.Detail, severity,
                item.Recommendation ?? "Apply a Gaming Performance profile.", area, Gain(id), effect));
        }

        Rule(HealthCheckId.RestoreCapability, "gaming-restore", "Restore capability compromised", "safety", "Backup");
        Rule(HealthCheckId.PowerPlan, "gaming-power", "Power plan mismatch", "frame pacing", "System");
        Rule(HealthCheckId.GameMode, "gaming-game-mode", "Game Mode disabled", "frame rate", "System");
        Rule(HealthCheckId.Hags, "gaming-hags", "HAGS disabled", "frame latency", "GPU", RecommendationSeverity.Warning);
        Rule(HealthCheckId.GpuDriver, "gaming-driver", "Driver outdated", "stability and frame rate", "GPU");
        Rule(HealthCheckId.GpuProfile, "gaming-gpu-profile", "GPU profile not optimized", "frame pacing", "GPU");
        Rule(HealthCheckId.GraphicsPreference, "gaming-gpu-preference", "Roblox may use the integrated GPU", "frame rate", "GPU");
        Rule(HealthCheckId.WindowedOptimizations, "gaming-windowed", "Windowed optimizations off", "input latency", "GPU", RecommendationSeverity.Info);
        Rule(HealthCheckId.VariableRefreshRate, "gaming-vrr", "Variable refresh rate off", "tearing and latency", "GPU", RecommendationSeverity.Info); // v2.8
        Rule(HealthCheckId.AvailableRam, "gaming-memory", "Memory pressure", "stutter", "System");
        Rule(HealthCheckId.BackgroundLoad, "gaming-load", "Heavy background load", "frame rate", "System");
        Rule(HealthCheckId.LatencyQuality, "gaming-latency", "Unstable connection", "network latency", "Network");

        if (list.Count == 0)
        {
            list.Add(new MaintenanceRecommendation("gaming-all-good", "No action needed",
                "Gaming Performance is " + HealthScore.BandName(report.Band) + " (" + report.Score + ") with nothing left to tune.",
                RecommendationSeverity.Info, "Check again after a driver or Windows update.", "Overall", 0, string.Empty));
        }

        string[] areas = { "Backup", "System", "GPU", "Network", "Overall" };
        return list.OrderByDescending(r => r.Severity).ThenByDescending(r => r.Impact).ThenBy(r => Array.IndexOf(areas, r.Area)).ToList();
    }

    /// <summary>The score points these checks cost right now (HealthScore's own weighting).</summary>
    public static int PointsLost(ClientHealthSnapshot snapshot, params HealthCheckId[] ids) => PointsLost(snapshot.Items, ids);

    /// <summary>v2.7: the same, over any scored list (the Gaming Performance checks).</summary>
    public static int PointsLost(IEnumerable<HealthItem> items, params HealthCheckId[] ids)
    {
        double total = 0, lost = 0;
        foreach (HealthItem item in items)
        {
            if (!item.Scored) continue;
            total += item.Weight;
            if (ids.Contains(item.Id)) lost += item.Weight * (1.0 - HealthScore.Factor(item.Level));
        }

        return total <= 0 ? 0 : (int)Math.Round(100.0 * lost / total, MidpointRounding.AwayFromZero);
    }
}
// =========================================================================
// Snapshots
// =========================================================================

/// <summary>v2.5: one issue as stored in a snapshot (labels and values only).</summary>
public sealed class SnapshotIssue
{
    public HealthCheckId Id { get; set; }
    public string Label { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public HealthLevel Level { get; set; }
}

/// <summary>
/// v2.5: a saved health snapshot (StrapData\Snapshots\snapshot-YYYYMMDD-HHMMSS.json): score,
/// band, active issues, a diagnostics summary and repair statistics. Every text goes through
/// DiagnosticReport.Sanitize, so a snapshot holds no names, paths or addresses.
/// </summary>
public sealed class HealthSnapshotRecord
{
    public int Format { get; set; } = 1;
    public DateTime TakenUtc { get; set; }
    public string AppVersion { get; set; } = string.Empty;
    public int Score { get; set; }
    public HealthBand Band { get; set; }
    public List<SnapshotIssue> Issues { get; set; } = new();

    // Diagnostics summary.
    public int HistorySamples { get; set; }
    public int BestScore { get; set; }
    public int WorstScore { get; set; }
    public int AverageScore { get; set; }
    public int? HourTrend { get; set; }

    // Repair statistics.
    public int RepairsTotal { get; set; }
    public int RepairsAutoHeal { get; set; }
    public int RepairsManual { get; set; }
    public int RepairsFailed { get; set; }
    public string MostCommonIssue { get; set; } = string.Empty;

    // v2.7: Gaming Performance (absent in older snapshots, which still load).
    public int? GamingScore { get; set; }
    public int? GamingReadiness { get; set; }

    // v2.9 Performance Trends: FPS stability and the latency stability score (absent in older snapshots).
    public int? FpsStability { get; set; }
    public int? LatencyQuality { get; set; }

    /// <summary>v2.7: why it was saved ("Before Competitive", "After Competitive"); empty for a manual snapshot.</summary>
    public string Note { get; set; } = string.Empty;

    [JsonIgnore]
    public string FileName { get; set; } = string.Empty;

    public static HealthSnapshotRecord From(ClientHealthSnapshot snapshot, HealthHistoryStats stats, RepairAnalytics analytics) => new()
    {
        TakenUtc = snapshot.TakenUtc == DateTime.MinValue ? DateTime.UtcNow : snapshot.TakenUtc,
        AppVersion = AppBrand.DisplayVersion,
        Score = snapshot.Score,
        Band = snapshot.Band,
        Issues = snapshot.Issues.Select(i => new SnapshotIssue
        {
            Id = i.Id,
            Label = DiagnosticReport.Sanitize(i.Label),
            Value = DiagnosticReport.Sanitize(i.Value),
            Level = i.Level
        }).ToList(),
        HistorySamples = stats.Samples,
        BestScore = stats.Best,
        WorstScore = stats.Worst,
        AverageScore = stats.Average,
        HourTrend = stats.HourTrend,
        RepairsTotal = analytics.Total,
        RepairsAutoHeal = analytics.AutoHeal,
        RepairsManual = analytics.Manual,
        RepairsFailed = analytics.Failed,
        MostCommonIssue = DiagnosticReport.Sanitize(analytics.MostCommonIssue)
    };

    public string Describe() =>
        TakenUtc.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture) + "  ·  " + Score + " " + HealthScore.BandName(Band) +
        "  ·  " + Issues.Count + " issue" + (Issues.Count == 1 ? "" : "s");

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Snapshot " + TakenUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC  (" + AppVersion + ")");
        sb.AppendLine("Health Score " + Score + " / 100 (" + HealthScore.BandName(Band) + ")");
        if (GamingScore is int g) sb.AppendLine("Gaming Performance " + g + " / 100" + (GamingReadiness is int r ? ", Readiness " + r + " / 100" : string.Empty));
        if (FpsStability is int fs) sb.AppendLine("FPS Stability " + fs + " / 100" + (LatencyQuality is int lq ? ", Latency Quality " + lq + " / 100" : string.Empty));
        if (Note.Length > 0) sb.AppendLine("Note: " + Note);
        sb.AppendLine("History: " + HistorySamples + " samples, best " + BestScore + ", worst " + WorstScore + ", average " + AverageScore +
                      (HourTrend is int t ? ", last-hour trend " + (t >= 0 ? "+" : "") + t : string.Empty));
        sb.AppendLine("Repairs: " + RepairsTotal + " total, " + RepairsAutoHeal + " Auto Heal, " + RepairsManual + " manual, " + RepairsFailed + " failed" +
                      (MostCommonIssue.Length > 0 ? ", most common issue " + MostCommonIssue : string.Empty));
        sb.AppendLine("Active issues: " + (Issues.Count == 0 ? "none" : string.Empty));
        foreach (SnapshotIssue i in Issues) sb.AppendLine("  [" + HealthScore.LevelTag(i.Level) + "] " + i.Label + ": " + i.Value);
        return sb.ToString();
    }
}

/// <summary>v2.5: two snapshots compared (newer minus older).</summary>
public sealed record SnapshotComparison(HealthSnapshotRecord Older, HealthSnapshotRecord Newer)
{
    public int ScoreDelta => Newer.Score - Older.Score;
    public int IssueDelta => Newer.Issues.Count - Older.Issues.Count;
    public int RepairDelta => Newer.RepairsTotal - Older.RepairsTotal;

    public IReadOnlyList<string> Resolved => Older.Issues.Where(o => Newer.Issues.All(n => n.Id != o.Id)).Select(o => o.Label).ToList();
    public IReadOnlyList<string> NewIssues => Newer.Issues.Where(n => Older.Issues.All(o => o.Id != n.Id)).Select(n => n.Label).ToList();

    /// <summary>+1 improved, -1 declined, 0 unchanged (score first, then issue count).</summary>
    public int Direction => ScoreDelta != 0 ? Math.Sign(ScoreDelta) : -Math.Sign(IssueDelta);

    public string Verdict => Direction switch
    {
        > 0 => "Improved",
        < 0 => "Declined",
        _ => "Unchanged"
    };

    /// <summary>"↑ +6", "↓ −2", "→ 0"; for issues, fewer is better (good = true when it improved).</summary>
    public static (string Text, bool? Good) Delta(int delta, bool higherIsBetter) => delta switch
    {
        > 0 => ("↑ +" + delta, higherIsBetter),
        < 0 => ("↓ −" + (-delta), !higherIsBetter),
        _ => ("→ 0", null)
    };

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Compared: " + Older.Describe() + "  ->  " + Newer.Describe());
        sb.AppendLine("Verdict: " + Verdict);
        sb.AppendLine("Score difference: " + Delta(ScoreDelta, true).Text);
        sb.AppendLine("Issue count difference: " + Delta(IssueDelta, false).Text);
        sb.AppendLine("Repair count difference: " + Delta(RepairDelta, true).Text);
        if (Resolved.Count > 0) sb.AppendLine("Resolved: " + string.Join(", ", Resolved));
        if (NewIssues.Count > 0) sb.AppendLine("New: " + string.Join(", ", NewIssues));
        return sb.ToString();
    }
}

/// <summary>v2.5: the snapshot files in StrapData\Snapshots (the newest 30 are kept). Never throws.</summary>
public sealed class HealthSnapshotStore
{
    public const string FolderName = "Snapshots";
    public const int MaxSnapshots = 30;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public HealthSnapshotStore(string dataFolder)
    {
        Folder = Path.Combine(dataFolder, FolderName);
    }

    public string Folder { get; }

    /// <summary>Saves the snapshot; returns its file name (no folder), or null when it could not be written.</summary>
    public string? Save(HealthSnapshotRecord record)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            string name = "snapshot-" + record.TakenUtc.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json";
            string path = Path.Combine(Folder, name);

            // v2.6: written to a temporary file first, so a crash or full disk never leaves half a snapshot.
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(record, JsonOptions), new UTF8Encoding(false));
            File.Move(path + ".tmp", path, overwrite: true);
            record.FileName = name;
            Prune();
            return name;
        }
        catch
        {
            return null;
        }
    }

    // v2.6: parsed snapshots by file name, reused while the file's size and time are unchanged
    // (the Maintenance page and packages list the folder often; each file is parsed once).
    private readonly Dictionary<string, (long Length, DateTime WriteUtc, HealthSnapshotRecord? Record)> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _cacheGate = new();

    /// <summary>Saved snapshots, newest first. Unreadable or damaged files are skipped.</summary>
    public IReadOnlyList<HealthSnapshotRecord> List()
    {
        try
        {
            var dir = new DirectoryInfo(Folder);
            if (!dir.Exists) return Array.Empty<HealthSnapshotRecord>();

            FileInfo[] files = dir.GetFiles("snapshot-*.json");
            Array.Sort(files, (a, b) => StringComparer.OrdinalIgnoreCase.Compare(b.Name, a.Name));
            var result = new List<HealthSnapshotRecord>(files.Length);
            lock (_cacheGate)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (FileInfo f in files)
                {
                    seen.Add(f.Name);
                    if (!_cache.TryGetValue(f.Name, out var hit) || hit.Length != f.Length || hit.WriteUtc != f.LastWriteTimeUtc)
                    {
                        hit = (f.Length, f.LastWriteTimeUtc, Load(f.FullName));
                        _cache[f.Name] = hit;
                    }

                    if (hit.Record != null) result.Add(hit.Record);
                }

                foreach (string gone in _cache.Keys.Where(k => !seen.Contains(k)).ToList()) _cache.Remove(gone);
            }

            return result;
        }
        catch
        {
            return Array.Empty<HealthSnapshotRecord>();
        }
    }

    /// <summary>Reads one snapshot file (any folder); null when it is not a snapshot.</summary>
    public static HealthSnapshotRecord? Load(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 1024 * 1024) return null;
            HealthSnapshotRecord? record = JsonSerializer.Deserialize<HealthSnapshotRecord>(File.ReadAllText(path), JsonOptions);
            if (record == null || record.Format < 1 || record.TakenUtc == default) return null;

            // v2.6: missing parts of a hand-edited file become empty instead of failing the load.
            record.Issues = (record.Issues ?? new List<SnapshotIssue>()).Where(i => i != null).Take(100).ToList();
            record.Score = Math.Clamp(record.Score, 0, 100);
            record.Band = HealthScore.BandOf(record.Score);
            if (record.FpsStability is int fps) record.FpsStability = Math.Clamp(fps, 0, 100);       // v2.9
            if (record.LatencyQuality is int latency) record.LatencyQuality = Math.Clamp(latency, 0, 100);

            // A file from elsewhere is cleaned the same way, so nothing personal is shown.
            foreach (SnapshotIssue i in record.Issues)
            {
                i.Label = DiagnosticReport.Sanitize(i.Label ?? string.Empty);
                i.Value = DiagnosticReport.Sanitize(i.Value ?? string.Empty);
            }

            record.MostCommonIssue = DiagnosticReport.Sanitize(record.MostCommonIssue ?? string.Empty);
            record.Note = DiagnosticReport.Sanitize(record.Note ?? string.Empty);
            if (record.GamingScore is int g) record.GamingScore = Math.Clamp(g, 0, 100);
            if (record.GamingReadiness is int r) record.GamingReadiness = Math.Clamp(r, 0, 100);
            record.AppVersion = DiagnosticReport.Sanitize(record.AppVersion ?? string.Empty);
            record.FileName = info.Name;
            return record;
        }
        catch
        {
            return null;
        }
    }

    private void Prune()
    {
        foreach (string old in Directory.GetFiles(Folder, "snapshot-*.json").OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase).Skip(MaxSnapshots))
        {
            try
            {
                File.Delete(old);
            }
            catch
            {
                // Next time.
            }
        }
    }
}

// =========================================================================
// Diagnostic Package
// =========================================================================

/// <summary>
/// v2.5: "Export Diagnostic Package": YTZStrap-Diagnostic-Package-YYYYMMDD-HHMMSS.zip with the
/// Diagnostic Report and four summaries. Every entry is built from already-sanitized text and
/// sanitized again before it is written: no user or machine names, paths or IP addresses.
/// </summary>
public static class DiagnosticPackage
{
    public static string FileNameFor(DateTime local) =>
        "YTZStrap-Diagnostic-Package-" + local.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".zip";

    /// <summary>The package entries (file name, text).</summary>
    public static IReadOnlyList<(string Name, string Text)> Build(
        ClientHealthSnapshot snapshot, HealthHistoryStats stats, RepairAnalytics analytics,
        IReadOnlyList<RepairHistoryEntry> repairs, IReadOnlyList<MaintenanceRecommendation> recommendations,
        IReadOnlyList<HealthSnapshotRecord> snapshots, string appMode, DateTime nowUtc, GamingReport? gaming = null,
        IReadOnlyList<(string Name, string Text)>? extra = null)
    {
        string header = AppBrand.Name + " " + AppBrand.DisplayVersion + "  ·  " + AppBrand.Credit + "  ·  GPL-3.0" + Environment.NewLine +
                        "Created " + nowUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC. " +
                        "No user names, machine names, file paths or IP addresses are included." + Environment.NewLine + Environment.NewLine;

        var health = new StringBuilder(header);
        health.AppendLine("HEALTH SUMMARY").AppendLine();
        health.AppendLine(snapshot.TakenUtc == DateTime.MinValue ? "No health sample yet." : snapshot.ToReport());
        health.AppendLine("Last hour: " + stats.Samples + " samples, current " + stats.Current + ", best " + stats.Best + ", worst " + stats.Worst +
                          ", average " + stats.Average + ", trend " + stats.TrendText);

        var repairText = new StringBuilder(header);
        repairText.AppendLine("REPAIR HISTORY SUMMARY").AppendLine();
        repairText.AppendLine(analytics.Total + " repairs: " + analytics.AutoHeal + " Auto Heal, " + analytics.Manual + " manual, " + analytics.Failed + " failed.");
        repairText.AppendLine("Last 7 days: " + analytics.RepairsLast7Days + ".").AppendLine();
        foreach (var group in repairs.GroupBy(r => r.ActionTaken).OrderByDescending(g => g.Count()))
        {
            repairText.AppendLine(group.Key + ": " + group.Count() + " (" + group.Count(r => r.Success) + " ok, " + group.Count(r => !r.Success) + " failed)");
        }

        var analyticsText = new StringBuilder(header);
        analyticsText.AppendLine("ANALYTICS SUMMARY").AppendLine();
        analyticsText.AppendLine("Most common issue: " + analytics.MostCommonIssue + (analytics.MostCommonIssueCount > 0 ? " (" + analytics.MostCommonIssueCount + "x)" : ""));
        analyticsText.AppendLine("Most successful repair: " + analytics.MostSuccessfulRepair + (analytics.MostSuccessfulRepairCount > 0 ? " (" + analytics.MostSuccessfulRepairCount + "x)" : ""));
        analyticsText.AppendLine("Most failed repair: " + analytics.MostFailedRepair + (analytics.MostFailedRepairCount > 0 ? " (" + analytics.MostFailedRepairCount + "x)" : ""));
        analyticsText.AppendLine("Success rate: " + (analytics.SuccessRate is int rate ? rate + "%" : "n/a"));
        analyticsText.AppendLine().AppendLine("Recommendations:");
        foreach (MaintenanceRecommendation r in recommendations)
        {
            analyticsText.AppendLine("  [" + r.SeverityName + "] [" + r.Area + "] " + r.Title + (r.Impact > 0 ? " (" + r.Impact + " pts)" : string.Empty) + ": " + r.Reason + " -> " + r.SuggestedAction);
        }

        var snapText = new StringBuilder(header);
        snapText.AppendLine("SNAPSHOT INFORMATION").AppendLine();
        snapText.AppendLine(snapshots.Count + " saved snapshot" + (snapshots.Count == 1 ? "" : "s") + " (newest first, up to 10 shown).").AppendLine();
        foreach (HealthSnapshotRecord s in snapshots.Take(10)) snapText.AppendLine(s.ToText());
        if (snapshots.Count >= 2) snapText.AppendLine(new SnapshotComparison(snapshots[1], snapshots[0]).ToText());

        var entries = new List<(string, string)>
        {
            ("Diagnostic-Report.txt", DiagnosticReport.Build(snapshot, stats, analytics, repairs, appMode, nowUtc)),
            ("Health-Summary.txt", DiagnosticReport.Sanitize(health.ToString())),
            ("Repair-History-Summary.txt", DiagnosticReport.Sanitize(repairText.ToString())),
            ("Analytics-Summary.txt", DiagnosticReport.Sanitize(analyticsText.ToString())),
            ("Snapshot-Information.txt", DiagnosticReport.Sanitize(snapText.ToString()))
        };

        // v2.7: Gaming Performance and Backup & Restore Health.
        if (gaming != null && gaming.TakenUtc != DateTime.MinValue)
        {
            var gamingText = new StringBuilder(header);
            gamingText.AppendLine("GAMING PERFORMANCE").AppendLine();
            gamingText.AppendLine(gaming.ToText());
            gamingText.AppendLine("Recommendations:");
            foreach (MaintenanceRecommendation r in MaintenanceRecommender.RecommendGaming(gaming))
            {
                gamingText.AppendLine("  [" + r.SeverityName + "] [" + r.Area + "] " + r.Title + (r.Impact > 0 ? " (expected gain " + r.GainText + ")" : string.Empty) + ": " + r.SuggestedAction);
            }

            entries.Add(("Gaming-Performance.txt", DiagnosticReport.Sanitize(gamingText.ToString())));
            entries.Add(("Backup-Restore-Health.txt", DiagnosticReport.Sanitize(header + gaming.Restore.ToText())));
        }

        // v2.8: Performance Intelligence, the launch method and the verification history (scrubbed like the rest).
        foreach ((string name, string text) in extra ?? Array.Empty<(string, string)>())
        {
            entries.Add((name, DiagnosticReport.Sanitize(header + text)));
        }

        return entries;
    }

    /// <summary>Writes the entries as a zip (replacing the file).</summary>
    public static void Write(string zipPath, IReadOnlyList<(string Name, string Text)> entries)
    {
        string temp = zipPath + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            foreach ((string name, string text) in entries)
            {
                ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = DateTimeOffset.Now;
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(DiagnosticReport.Sanitize(text));
            }
        }

        File.Move(temp, zipPath, overwrite: true);
    }
}
