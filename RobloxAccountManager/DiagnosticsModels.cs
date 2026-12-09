// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RobloxAccountManager;

/// <summary>v2.5: the health score history in numbers (from ClientHealthMonitor.History).</summary>
public sealed record HealthHistoryStats(int Samples, int Current, int Best, int Worst, int Average, int? HourTrend, DateTime? SinceUtc)
{
    public static readonly HealthHistoryStats Empty = new(0, 0, 0, 0, 0, null, null);

    /// <summary>"↑ +6", "↓ −4", "→ steady" or "Waiting" (fewer than two minutes of samples).</summary>
    public string TrendText => HourTrend switch
    {
        null => "Waiting",
        > 0 and var t => "↑ +" + t,
        < 0 and var t => "↓ −" + (-t),
        _ => "→ steady"
    };
}

/// <summary>v2.5: repair statistics (from RepairHistoryManager.Entries).</summary>
public sealed record RepairAnalytics(
    int Total,
    int AutoHeal,
    int Manual,
    int Failed,
    string MostCommonIssue,
    int MostCommonIssueCount,
    string MostSuccessfulRepair,
    int MostSuccessfulRepairCount,
    string MostFailedRepair = "None",
    int MostFailedRepairCount = 0,
    int RepairsLast7Days = 0,
    string MostRepeatedIssue7Days = "None",
    int MostRepeatedIssue7DaysCount = 0,
    HealthCheckId? MostCommonIssueId = null,
    RepairActionId? MostFailedRepairId = null,
    HealthCheckId? MostRepeatedIssue7DaysId = null)
{
    public int Succeeded => Total - Failed;

    /// <summary>Whole-number success rate, or null with no repairs.</summary>
    public int? SuccessRate => Total == 0 ? null : (int)Math.Round(100.0 * Succeeded / Total);
}

/// <summary>v2.5: one bar of the repair activity graph.</summary>
public readonly record struct RepairActivityBucket(DateTime StartUtc, int Succeeded, int Failed)
{
    public int Total => Succeeded + Failed;
}

/// <summary>
/// v2.5: the Diagnostics &amp; Analytics Center's numbers. Pure functions over the existing
/// stores: ClientHealthMonitor.History (scores) and RepairHistoryManager.Entries (repairs). No
/// storage of its own, so a future Scheduled Maintenance, Historical Dashboard or
/// Maintenance Recommendations reuse exactly the same numbers.
/// </summary>
public static class DiagnosticsAnalyzer
{
    public static readonly TimeSpan TrendWindow = TimeSpan.FromHours(1);

    /// <summary>Current / best / worst / average of the recorded history, and the last hour's trend.</summary>
    public static HealthHistoryStats HistoryStats(IReadOnlyList<(DateTime AtUtc, int Score)> history, int? currentScore, DateTime nowUtc)
    {
        if (history.Count == 0)
        {
            return currentScore is int c ? new HealthHistoryStats(0, c, c, c, c, null, null) : HealthHistoryStats.Empty;
        }

        int current = currentScore ?? history[^1].Score;
        int best = Math.Max(current, history.Max(p => p.Score));
        int worst = Math.Min(current, history.Min(p => p.Score));
        int average = (int)Math.Round(history.Average(p => p.Score));

        // Trend: the newer half of the last hour against the older half (smooths single dips);
        // needs at least two minutes of samples.
        List<(DateTime AtUtc, int Score)> hour = history.Where(p => nowUtc - p.AtUtc <= TrendWindow).ToList();
        int? trend = null;
        if (hour.Count >= 2 && hour[^1].AtUtc - hour[0].AtUtc >= TimeSpan.FromMinutes(2))
        {
            DateTime middle = hour[0].AtUtc + (hour[^1].AtUtc - hour[0].AtUtc) / 2;
            List<int> older = hour.Where(p => p.AtUtc <= middle).Select(p => p.Score).ToList();
            List<int> newer = hour.Where(p => p.AtUtc > middle).Select(p => p.Score).ToList();
            if (older.Count > 0 && newer.Count > 0) trend = (int)Math.Round(newer.Average() - older.Average());
        }

        return new HealthHistoryStats(history.Count, current, best, worst, average, trend, history[0].AtUtc);
    }

    /// <summary>Totals, the most common issue and the repair that succeeded most often.</summary>
    public static RepairAnalytics Repairs(IReadOnlyList<RepairHistoryEntry> entries, DateTime? nowUtc = null)
    {
        DateTime now = nowUtc ?? DateTime.UtcNow;
        int total = entries.Count;
        int auto = entries.Count(e => e.Automatic);
        int failed = entries.Count(e => !e.Success);

        var common = entries.GroupBy(e => e.IssueLabel.Length > 0 ? e.IssueLabel : e.Issue.ToString())
            .Select(g => (Name: g.Key, Count: g.Count(), Last: g.Max(e => e.AtUtc)))
            .OrderByDescending(g => g.Count).ThenByDescending(g => g.Last)
            .FirstOrDefault();

        var successful = entries.Where(e => e.Success)
            .GroupBy(e => e.ActionTaken.Length > 0 ? e.ActionTaken : e.Action.ToString())
            .Select(g => (Name: g.Key, Count: g.Count(), Last: g.Max(e => e.AtUtc)))
            .OrderByDescending(g => g.Count).ThenByDescending(g => g.Last)
            .FirstOrDefault();

        // v2.5 (Smart Recommendations): the repair that failed most, and how often repairs ran this week.
        var mostFailed = entries.Where(e => !e.Success)
            .GroupBy(e => e.ActionTaken.Length > 0 ? e.ActionTaken : e.Action.ToString())
            .Select(g => (Name: g.Key, Count: g.Count(), Last: g.Max(e => e.AtUtc)))
            .OrderByDescending(g => g.Count).ThenByDescending(g => g.Last)
            .FirstOrDefault();
        List<RepairHistoryEntry> week = entries.Where(e => now - e.AtUtc <= TimeSpan.FromDays(7)).ToList();
        var repeated = week.GroupBy(e => e.IssueLabel.Length > 0 ? e.IssueLabel : e.Issue.ToString())
            .Select(g => (Name: g.Key, Count: g.Count()))
            .OrderByDescending(g => g.Count)
            .FirstOrDefault();

        return new RepairAnalytics(total, auto, total - auto, failed,
            common.Count > 0 ? common.Name : "None yet", common.Count,
            successful.Count > 0 ? successful.Name : "None yet", successful.Count,
            mostFailed.Count > 0 ? mostFailed.Name : "None", mostFailed.Count,
            week.Count, repeated.Count > 0 ? repeated.Name : "None", repeated.Count,
            common.Count > 0 ? IssueIdOf(entries, common.Name) : null,
            mostFailed.Count > 0 ? entries.First(e => !e.Success && (e.ActionTaken.Length > 0 ? e.ActionTaken : e.Action.ToString()) == mostFailed.Name).Action : null,
            repeated.Count > 0 ? IssueIdOf(week, repeated.Name) : null);
    }

    private static HealthCheckId? IssueIdOf(IEnumerable<RepairHistoryEntry> entries, string name) =>
        entries.Where(e => (e.IssueLabel.Length > 0 ? e.IssueLabel : e.Issue.ToString()) == name).Select(e => (HealthCheckId?)e.Issue).FirstOrDefault();

    /// <summary>Repairs per hour, the last <paramref name="hours"/> hours, oldest first (the current hour last).</summary>
    public static IReadOnlyList<RepairActivityBucket> HourlyActivity(IReadOnlyList<RepairHistoryEntry> entries, DateTime nowUtc, int hours = 24)
    {
        DateTime currentHour = new(nowUtc.Year, nowUtc.Month, nowUtc.Day, nowUtc.Hour, 0, 0, DateTimeKind.Utc);
        DateTime first = currentHour.AddHours(-(hours - 1));
        var ok = new int[hours];
        var bad = new int[hours];

        foreach (RepairHistoryEntry e in entries)
        {
            if (e.AtUtc < first || e.AtUtc >= currentHour.AddHours(1)) continue;
            int index = (int)((e.AtUtc - first).TotalHours);
            if (index < 0 || index >= hours) continue;
            if (e.Success) ok[index]++;
            else bad[index]++;
        }

        return Enumerable.Range(0, hours).Select(i => new RepairActivityBucket(first.AddHours(i), ok[i], bad[i])).ToList();
    }
}

/// <summary>
/// v2.5: "Export Diagnostic Report": YTZStrap-Diagnostic-YYYYMMDD-HHMMSS.txt. Built from the live
/// snapshot, the score history and the repair history, then scrubbed: user and machine names,
/// profile and other file paths, and IPv4 / IPv6 addresses never reach the file.
/// </summary>
public static class DiagnosticReport
{
    public const int MaxRepairLines = 50;

    private static readonly Regex DrivePath = new(@"(?i)\b[a-z]:\\[^\s""'<>|]*", RegexOptions.Compiled);
    private static readonly Regex UncPath = new(@"\\\\[^\s""'<>|]+", RegexOptions.Compiled);
    private static readonly Regex PlaceholderPath = new(@"%[A-Z]+%(\\[^\s""'<>|]*)?", RegexOptions.Compiled);
    private static readonly Regex Ipv4 = new(@"\b(?:\d{1,3}\.){3}\d{1,3}\b", RegexOptions.Compiled);
    private static readonly Regex Ipv6 = new(@"(?i)\b(?:[0-9a-f]{1,4}:){3,7}[0-9a-f]{1,4}\b|(?i)\b[0-9a-f]{1,4}::(?:[0-9a-f]{1,4}:?)*", RegexOptions.Compiled);

    /// <summary>The file name for a report made at this local time.</summary>
    public static string FileNameFor(DateTime local) =>
        "YTZStrap-Diagnostic-" + local.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt";

    /// <summary>Removes user / machine names, paths and IP addresses (applied to the whole report).</summary>
    public static string Sanitize(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        string scrubbed;
        try
        {
            scrubbed = CrashLog.Scrub(text); // user / machine names and profile folders -> placeholders
        }
        catch
        {
            scrubbed = text;
        }

        scrubbed = PlaceholderPath.Replace(scrubbed, "<path>");
        scrubbed = DrivePath.Replace(scrubbed, "<path>");
        scrubbed = UncPath.Replace(scrubbed, "<path>");
        scrubbed = Ipv4.Replace(scrubbed, "<ip>");
        scrubbed = Ipv6.Replace(scrubbed, "<ip>");
        return scrubbed.Replace("<user>", "<removed>").Replace("<machine>", "<removed>");
    }

    /// <summary>The full report text (already sanitized).</summary>
    public static string Build(ClientHealthSnapshot snapshot, HealthHistoryStats stats, RepairAnalytics analytics,
        IReadOnlyList<RepairHistoryEntry> repairs, string appMode, DateTime nowUtc)
    {
        var sb = new StringBuilder();
        void Line(string text = "") => sb.AppendLine(text);
        void Heading(string text)
        {
            Line();
            Line(text);
            Line(new string('-', text.Length));
        }

        Line(AppBrand.Name + " Diagnostic Report");
        Line(AppBrand.Credit + "  ·  GPL-3.0");
        Line("Created " + nowUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC");
        Line("No user names, profile names, file paths, IP addresses or machine identifiers are included.");

        Heading("Version Information");
        Line("App:      " + AppBrand.Name + " " + AppBrand.DisplayVersion + " (" + appMode + " mode)");
        Line("Windows:  " + WindowsVersion());
        Line(".NET:     " + Environment.Version.ToString(3) + (Environment.Is64BitProcess ? " (64-bit)" : " (32-bit)"));

        Heading("Health Summary");
        if (snapshot.TakenUtc == DateTime.MinValue)
        {
            Line("No health sample yet.");
        }
        else
        {
            Line("Current Health Score: " + snapshot.Score + " / 100");
            Line("Health Band:          " + HealthScore.BandName(snapshot.Band));
            Line("Sampled:              " + snapshot.TakenUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC");
        }

        Heading("Health History (last hour)");
        if (stats.Samples == 0)
        {
            Line("No history yet.");
        }
        else
        {
            Line("Samples: " + stats.Samples + " since " + stats.SinceUtc!.Value.ToString("HH:mm", CultureInfo.InvariantCulture) + " UTC");
            Line("Current " + stats.Current + "  ·  Best " + stats.Best + "  ·  Worst " + stats.Worst + "  ·  Average " + stats.Average +
                 "  ·  Last-hour trend " + stats.TrendText);
        }

        Heading("Active Issues");
        IReadOnlyList<HealthItem> issues = snapshot.Issues;
        if (issues.Count == 0) Line("None.");
        foreach (HealthItem item in issues)
        {
            Line("[" + HealthScore.LevelTag(item.Level) + "] " + item.Label + ": " + item.Value);
            if (item.Detail.Length > 0) Line("    " + item.Detail);
            if (!string.IsNullOrEmpty(item.Recommendation)) Line("    Fix: " + item.Recommendation);
        }

        foreach (HealthSectionId section in Enum.GetValues<HealthSectionId>())
        {
            Heading(HealthScore.SectionTitle(section));
            List<HealthItem> items = snapshot.InSection(section).ToList();
            if (items.Count == 0) Line("Not sampled.");
            foreach (HealthItem item in items)
            {
                Line("[" + HealthScore.LevelTag(item.Level) + "] " + item.Label + ": " + item.Value);
            }
        }

        Heading("Repair Analytics");
        Line("Total repairs: " + analytics.Total + "  ·  Auto Heal " + analytics.AutoHeal + "  ·  Manual " + analytics.Manual +
             "  ·  Failed " + analytics.Failed + (analytics.SuccessRate is int rate ? "  ·  Success rate " + rate + "%" : string.Empty));
        Line("Most common issue:       " + analytics.MostCommonIssue + (analytics.MostCommonIssueCount > 0 ? " (" + analytics.MostCommonIssueCount + "x)" : string.Empty));
        Line("Most successful repair:  " + analytics.MostSuccessfulRepair + (analytics.MostSuccessfulRepairCount > 0 ? " (" + analytics.MostSuccessfulRepairCount + "x)" : string.Empty));

        Heading("Repair History (newest first" + (repairs.Count > MaxRepairLines ? ", latest " + MaxRepairLines + " of " + repairs.Count : string.Empty) + ")");
        if (repairs.Count == 0) Line("No repairs yet.");
        foreach (RepairHistoryEntry e in repairs.Take(MaxRepairLines))
        {
            Line(e.AtUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC  " + (e.Success ? "OK    " : "FAILED") + "  " +
                 e.IssueLabel + " -> " + e.ActionTaken + (e.Automatic ? " (Auto Heal)" : string.Empty) +
                 (e.Notes.Length > 0 ? "  ·  " + e.Notes : string.Empty));
        }

        Line();
        Line("End of report.");
        return Sanitize(sb.ToString());
    }

    private static string WindowsVersion()
    {
        Version v = Environment.OSVersion.Version;
        string name = v.Major >= 10 && v.Build >= 22000 ? "Windows 11" : v.Major >= 10 ? "Windows 10" : "Windows";
        return name + " (build " + v.Build.ToString(CultureInfo.InvariantCulture) + ")";
    }
}
