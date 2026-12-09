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

    public static MaintenanceSchedule Parse(string? value) =>
        Enum.TryParse(value, ignoreCase: true, out MaintenanceSchedule s) ? s : MaintenanceSchedule.Disabled;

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

/// <summary>v2.5: one recommendation: what, why, how urgent, and what to do.</summary>
public sealed record MaintenanceRecommendation(string Id, string Title, string Reason, RecommendationSeverity Severity, string SuggestedAction)
{
    public string SeverityName => Severity.ToString();

    public Color Color => Severity switch
    {
        RecommendationSeverity.Critical => StrapPalette.Coral,
        RecommendationSeverity.Warning => StrapPalette.Amber,
        _ => StrapPalette.Blue
    };
}

/// <summary>
/// v2.5: rule-based recommendations (local rules only: no AI service, no cloud) from the data
/// the Diagnostics Center already computes: the live snapshot's issues, the score history
/// (average, last-hour trend) and the repair analytics (most common issue, most failed repair,
/// repairs this week).
/// </summary>
public static class MaintenanceRecommender
{
    public static IReadOnlyList<MaintenanceRecommendation> Recommend(ClientHealthSnapshot snapshot, HealthHistoryStats stats, RepairAnalytics analytics)
    {
        var list = new List<MaintenanceRecommendation>();
        void Add(MaintenanceRecommendation r)
        {
            if (list.All(x => x.Id != r.Id)) list.Add(r);
        }

        bool sampled = snapshot.TakenUtc != DateTime.MinValue;
        HealthItem? Issue(HealthCheckId id) => snapshot.Issues.FirstOrDefault(i => i.Id == id);
        bool CommonOrRepeated(params HealthCheckId[] ids) =>
            (analytics.MostCommonIssueId is HealthCheckId c && ids.Contains(c)) ||
            (analytics.MostRepeatedIssue7DaysId is HealthCheckId r && ids.Contains(r) && analytics.MostRepeatedIssue7DaysCount >= 3);
        int average = stats.Samples > 0 ? stats.Average : snapshot.Score;

        // Overall health first.
        if (sampled && average < 50)
        {
            Add(new("low-average", "Run maintenance now", "The average health score is " + average + " / 100 (Poor).",
                RecommendationSeverity.Critical, "Press Run Maintenance Now, then work through the Repair Wizard."));
        }

        if (stats.HourTrend is int trend && trend <= -10)
        {
            Add(new("declining", "Health is declining", "The score fell " + (-trend) + " points over the last hour.",
                RecommendationSeverity.Warning, "Save a snapshot, then compare it after the next repairs."));
        }

        // Windows Optimization (power plan / the six tweaks).
        HealthItem? opt = Issue(HealthCheckId.LastOptimization) ?? Issue(HealthCheckId.PowerPlan);
        if (opt != null || CommonOrRepeated(HealthCheckId.LastOptimization, HealthCheckId.PowerPlan) ||
            analytics.MostFailedRepairId == RepairActionId.ReapplyWindowsOptimization)
        {
            Add(new("windows-optimization", "Run Windows Optimization",
                opt != null ? opt.Label + ": " + opt.Value + "." : "Windows settings keep drifting from the recommended values.",
                average < 75 ? RecommendationSeverity.Warning : RecommendationSeverity.Info,
                "Windows Optimization > Optimize Windows for Gaming (backed up, asks for Administrator approval)."));
        }

        // Theme sync.
        HealthItem? theme = Issue(HealthCheckId.ThemeSync);
        if (theme != null || CommonOrRepeated(HealthCheckId.ThemeSync) || analytics.MostFailedRepairId == RepairActionId.RebuildThemeSync)
        {
            bool critical = theme?.Level == HealthLevel.Critical;
            Add(new("theme-sync", "Review Theme Sync",
                theme != null ? theme.Label + ": " + theme.Value + "."
                    : analytics.MostFailedRepairId == RepairActionId.RebuildThemeSync
                        ? "Theme sync repairs failed " + analytics.MostFailedRepairCount + " time" + (analytics.MostFailedRepairCount == 1 ? "" : "s") + "."
                        : "Theme sync needed repairs repeatedly.",
                critical ? RecommendationSeverity.Critical : RecommendationSeverity.Warning,
                critical ? "Appearance > Adopt / Reset Old Backup." : "Close Roblox, then Appearance > Apply Theme to Roblox Now."));
        }

        // Network.
        HealthItem? net = Issue(HealthCheckId.NetworkConnection) ?? Issue(HealthCheckId.Ping);
        if (net != null || CommonOrRepeated(HealthCheckId.NetworkConnection, HealthCheckId.Ping))
        {
            Add(new("network", "Investigate Network Health",
                net != null ? net.Label + ": " + net.Value + "." : "Network issues are among the most common.",
                net?.Level == HealthLevel.Critical ? RecommendationSeverity.Critical : RecommendationSeverity.Info,
                net?.Recommendation ?? "Use a cable, close downloads, and compare DNS resolvers on Low Latency & Network."));
        }

        // Isolated client.
        HealthItem? iso = Issue(HealthCheckId.Isolation);
        if (iso != null || analytics.MostFailedRepairId == RepairActionId.RebuildIsolatedClient || CommonOrRepeated(HealthCheckId.Isolation))
        {
            Add(new("isolated-client", "Rebuild Isolated Client",
                iso != null ? iso.Label + ": " + iso.Value + "." : "Isolated client repairs failed or repeated.",
                iso?.Level == HealthLevel.Critical ? RecommendationSeverity.Critical : RecommendationSeverity.Warning,
                iso?.Level == HealthLevel.Critical ? iso.Recommendation ?? "Install Roblox." : "Repair Wizard > Rebuild isolated client (Roblox closed)."));
        }

        // Timer / priority / Solo Boost.
        HealthItem? boost = Issue(HealthCheckId.SoloBoost) ?? Issue(HealthCheckId.TimerResolution) ?? Issue(HealthCheckId.ProcessPriority) ?? Issue(HealthCheckId.EcoQos);
        if (boost != null)
        {
            Add(new("solo-boost", "Turn on Solo Game Boost", boost.Label + ": " + boost.Value + ".",
                RecommendationSeverity.Info, "Repair Wizard > Re-apply timer configuration, or Solo Home > Solo Game Boost."));
        }

        // RAM.
        HealthItem? ram = Issue(HealthCheckId.AvailableRam);
        if (ram != null)
        {
            Add(new("memory", "Free up memory", ram.Label + ": " + ram.Value + ".",
                ram.Level == HealthLevel.Critical ? RecommendationSeverity.Critical : RecommendationSeverity.Info,
                ram.Recommendation ?? "Close unused programs or alts."));
        }

        // Repair frequency.
        if (analytics.MostRepeatedIssue7DaysCount >= 3)
        {
            Add(new("recurring", "Fix a recurring issue",
                analytics.MostRepeatedIssue7Days + " was repaired " + analytics.MostRepeatedIssue7DaysCount + " times this week.",
                RecommendationSeverity.Warning, "Repairs only treat it; check its recommended fix on the Health Dashboard."));
        }

        if (analytics.Failed >= 3 && analytics.SuccessRate is int rate && rate < 50)
        {
            Add(new("failing-repairs", "Repairs are failing", analytics.Failed + " of " + analytics.Total + " repairs failed (" + analytics.MostFailedRepair + " most).",
                RecommendationSeverity.Warning, "Close Roblox before repairing; see the notes in the Repair History."));
        }

        if (list.Count == 0)
        {
            Add(new("all-good", "No action needed",
                sampled ? "Health is " + HealthScore.BandName(snapshot.Band) + " (" + snapshot.Score + ") with no active issues." : "No issues found yet.",
                RecommendationSeverity.Info, "Keep a Weekly maintenance schedule."));
        }

        return list.OrderByDescending(r => r.Severity).ToList();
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
            File.WriteAllText(Path.Combine(Folder, name), JsonSerializer.Serialize(record, JsonOptions), new UTF8Encoding(false));
            record.FileName = name;
            Prune();
            return name;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Saved snapshots, newest first.</summary>
    public IReadOnlyList<HealthSnapshotRecord> List()
    {
        try
        {
            if (!Directory.Exists(Folder)) return Array.Empty<HealthSnapshotRecord>();
            return Directory.GetFiles(Folder, "snapshot-*.json")
                .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)
                .Select(Load)
                .Where(r => r != null)
                .Select(r => r!)
                .ToList();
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

            // A file from elsewhere is cleaned the same way, so nothing personal is shown.
            foreach (SnapshotIssue i in record.Issues)
            {
                i.Label = DiagnosticReport.Sanitize(i.Label);
                i.Value = DiagnosticReport.Sanitize(i.Value);
            }

            record.MostCommonIssue = DiagnosticReport.Sanitize(record.MostCommonIssue);
            record.AppVersion = DiagnosticReport.Sanitize(record.AppVersion);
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
        IReadOnlyList<HealthSnapshotRecord> snapshots, string appMode, DateTime nowUtc)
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
            analyticsText.AppendLine("  [" + r.SeverityName + "] " + r.Title + ": " + r.Reason + " -> " + r.SuggestedAction);
        }

        var snapText = new StringBuilder(header);
        snapText.AppendLine("SNAPSHOT INFORMATION").AppendLine();
        snapText.AppendLine(snapshots.Count + " saved snapshot" + (snapshots.Count == 1 ? "" : "s") + " (newest first, up to 10 shown).").AppendLine();
        foreach (HealthSnapshotRecord s in snapshots.Take(10)) snapText.AppendLine(s.ToText());
        if (snapshots.Count >= 2) snapText.AppendLine(new SnapshotComparison(snapshots[1], snapshots[0]).ToText());

        return new List<(string, string)>
        {
            ("Diagnostic-Report.txt", DiagnosticReport.Build(snapshot, stats, analytics, repairs, appMode, nowUtc)),
            ("Health-Summary.txt", DiagnosticReport.Sanitize(health.ToString())),
            ("Repair-History-Summary.txt", DiagnosticReport.Sanitize(repairText.ToString())),
            ("Analytics-Summary.txt", DiagnosticReport.Sanitize(analyticsText.ToString())),
            ("Snapshot-Information.txt", DiagnosticReport.Sanitize(snapText.ToString()))
        };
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
