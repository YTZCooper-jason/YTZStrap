// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Net;
using System.Text;

namespace RobloxAccountManager;

/// <summary>v3.0: everything one Transparency Report shows (gathered by Form1).</summary>
public sealed record TransparencyReportData(
    DateTime NowUtc,
    string AppMode,
    bool PrivacyModeOn,
    IReadOnlyList<LaunchRecord> Launches,
    SecurityAuditReport Audit,
    IReadOnlyList<NetworkActivityRecord> Network24h,
    IReadOnlyList<NetworkActivityRecord> Network7d,
    DataInventory Data,
    IReadOnlyList<SystemChange> Changes,
    StrapSettings Settings,
    AppSettings AppSettings);

/// <summary>
/// v3.0 Transparency Reports (idea #10): Transparency_Report.md and Transparency_Report.html, readable
/// without YTZStrap: launch statistics, the security audit, the network summary, data stored and
/// read, system changes with their restore state, and the privacy settings in force. Built on the
/// diagnostic export's rules: DiagnosticReport.Sanitize runs over the whole text (names, paths and
/// IP addresses), and aliases and place names are always masked, so the report can be shared.
/// </summary>
public static class TransparencyReport
{
    public const string MarkdownName = "Transparency_Report.md";
    public const string HtmlName = "Transparency_Report.html";

    /// <summary>A shared report never names accounts or places.</summary>
    private static string Masked(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        if (LaunchMonitor.IsPlaceholderAccount(text)) return text;
        string t = text.Trim();
        return t.Length <= 3 ? t[..1] + "***" : t[..3] + "***";
    }

    private sealed record Section(string Title, string Intro, IReadOnlyList<string[]> Rows, string[]? Header, IReadOnlyList<string> Notes);

    private static IReadOnlyList<Section> Build(TransparencyReportData d)
    {
        var sections = new List<Section>();
        LaunchStatistics stats = LaunchStatistics.From(d.Launches, d.NowUtc);
        string When(DateTime? utc) => utc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "--";

        // Summary.
        sections.Add(new Section("Summary", "What " + AppBrand.Name + " did on this PC, generated from its own records.", new List<string[]>
        {
            new[] { "Transparency Score", d.Audit.TakenUtc == DateTime.MinValue ? "not measured" : d.Audit.TransparencyScore + " / 100" },
            new[] { "Security Score", d.Audit.TakenUtc == DateTime.MinValue ? "not measured" : d.Audit.Score + " / 100 (" + d.Audit.Summary + ")" },
            new[] { "Launch success", stats.All.Text },
            new[] { "Network (24 h)", NetworkActivityLog.Summarize(d.Network24h).Headline },
            new[] { "Files stored", d.Data.Stored.Count + " (" + NetworkActivityLog.FormatBytes(d.Data.TotalBytes) + ")" + (d.Data.Undocumented > 0 ? ", " + d.Data.Undocumented + " undocumented" : ", all documented") },
            new[] { "System changes", d.Changes.Count + ", " + d.Changes.Count(c => c.RestoreAvailable) + " restorable" },
            new[] { "Privacy Mode", d.PrivacyModeOn ? "On" : "Off" },
            new[] { "Telemetry / analytics", "None. Nothing is uploaded; this report is saved only where you choose." }
        }, new[] { "Item", "Value" }, Array.Empty<string>()));

        // Launch statistics.
        var launchRows = new List<string[]>
        {
            new[] { "All launches", stats.All.Text, stats.All.Joined + " joined" },
            new[] { "Last 7 days", stats.Last7Days.Text, stats.Last7Days.Joined + " joined" },
            new[] { "Last 30 days", stats.Last30Days.Text, stats.Last30Days.Joined + " joined" }
        };
        launchRows.AddRange(stats.ByMethod.Select(m => new[] { m.Name, m.Text, m.Joined + " joined" }));
        launchRows.AddRange(stats.ByAccount.Take(8).Select(a => new[] { "Account " + Masked(a.Name), a.Text, a.Joined + " joined" }));
        var launchNotes = new List<string>
        {
            "Median time to the Roblox process: " + LaunchHistoryStore.FormatMs(stats.MedianToProcessMs) + "; to in-game: " + LaunchHistoryStore.FormatMs(stats.MedianToJoinMs) + "."
        };
        launchNotes.AddRange(stats.TopFailures.Select(f => "Failure: " + f.Reason + " (" + f.Count + "×)"));

        // v3.0: launches by mode, and exactly what each method changes compared with a normal Roblox start.
        launchNotes.AddRange(d.Launches.Where(r => r.Mode.Length > 0).GroupBy(r => r.Mode).OrderByDescending(g => g.Count())
            .Select(g => "Mode " + g.Key + ": " + g.Count() + " launch" + (g.Count() == 1 ? string.Empty : "es") + "."));
        foreach ((string method, bool tuning) in new[] { (LaunchMethods.Enhanced, false), (LaunchMethods.PlayerBeta, false), (LaunchMethods.PlayerBeta, true), (LaunchMethods.Standard, false) })
        {
            launchNotes.Add(LaunchMethods.DisplayName(method) + (LaunchMethods.IsPlayerBeta(method) ? " (" + LaunchMethods.ModeName(method, tuning) + ")" : string.Empty) + ": " +
                            string.Join("; ", LaunchMethods.Differences(method, tuning)) + ".");
        }
        sections.Add(new Section("Launch Statistics", "Every launch, whatever started it: the app, a browser link or the default client.", launchRows, new[] { "Group", "Success", "Joined a server" }, launchNotes));

        // v3.0: which executable each launch actually ran, and whether that matches the saved method.
        var exeRows = d.Launches.OrderByDescending(r => r.StartedUtc).Take(10).Select(r => new[]
        {
            When(r.StartedUtc), LaunchMethods.DisplayName(r.Method), r.Mode.Length > 0 ? r.Mode : "--",
            r.ExeName.Length > 0 ? r.ExeName : "not observed", r.ExeFolder.Length > 0 ? r.ExeFolder : "--", r.ClientKind.Length > 0 ? r.ClientKind : "--"
        }).ToList();
        var exeNotes = new List<string> { "Saved launch method: " + LaunchMethods.DisplayName(d.Settings.LaunchMethod) + "." };
        LaunchMethodMismatch? mismatch = LaunchMethodMismatch.Find(d.Settings.LaunchMethod, d.Launches, d.Settings.LaunchMethodChangedUtc);
        exeNotes.Add(mismatch != null
            ? mismatch.OneLine + " (launch of " + When(mismatch.Record.StartedUtc) + ")."
            : "No launch method mismatch in the recorded launches.");
        sections.Add(new Section("Launch Executables", "The newest launches: the executable that ran, its folder, and whether it was stock Roblox or the " + AppBrand.Name + " client copy.",
            exeRows, new[] { "Time", "Method", "Mode", "Executable", "Folder", "Client" }, exeNotes));

        // Security audit.
        sections.Add(new Section("Security Audit", d.Audit.TakenUtc == DateTime.MinValue ? "The audit has not been run." : "Run " + When(d.Audit.TakenUtc) + ". The audit only reads; it changes nothing.",
            d.Audit.Checks.Select(c => new[] { c.Name, c.LevelText, c.Result, c.Level is HealthLevel.Warning or HealthLevel.Critical ? c.Remediation : string.Empty }).ToList(),
            new[] { "Check", "Result", "Detail", "Recommendation" },
            d.Audit.Transparency.Select(t => (t.Level == HealthLevel.Good ? "✅ " : t.Level == HealthLevel.Warning ? "⚠️ " : "❌ ") + t.Name + ": " + t.Detail).ToList()));

        // Network.
        NetworkSummary net = NetworkActivityLog.Summarize(d.Network24h);
        var netRows = net.ByHost.Select(h => new[] { h.Name, h.Requests.ToString(CultureInfo.InvariantCulture), TrustCatalog.FindHost(h.Name)?.Feature ?? "UNEXPECTED", h.Documented ? "Documented" : "Not documented" }).ToList();
        var netNotes = new List<string> { net.Headline + ". Failed: " + net.Failed + ". Blocked by Privacy Mode: " + net.Blocked + "." };
        netNotes.AddRange(NetworkActivityLog.Daily(d.Network7d, d.NowUtc, 7).Select(day => day.DayLocal.ToString("ddd d MMM", CultureInfo.InvariantCulture) + ": " + day.Requests + " requests to " + day.Hosts + " hosts" + (day.Unexpected > 0 ? " (" + day.Unexpected + " undocumented)" : string.Empty)));
        netNotes.Add("Never recorded: URLs, headers, cookies, tickets, tokens, authorization data or bodies. Pings to game servers are not listed one by one.");
        sections.Add(new Section("Network Activity (last 24 hours)", "Every request " + AppBrand.Name + " made, by host.", netRows, new[] { "Host", "Requests", "Feature", "Status" }, netNotes));

        // Documented hosts (the living list).
        sections.Add(new Section("Documented Hosts", "Generated from the list the code uses: any host not on it is flagged.",
            TrustCatalog.Hosts.Select(h => new[] { h.Pattern, h.Feature, h.Purpose, h.Sent, h.TurnOff }).ToList(),
            new[] { "Host", "Feature", "Why", "What is sent", "When / how to turn off" }, Array.Empty<string>()));

        // Data.
        sections.Add(new Section("Data Stored", "Names, sizes and dates only: no file contents were read for this report.",
            d.Data.Stored.Select(s => new[] { (s.Location == DocumentedFile.StrapData ? "StrapData\\" : "") + s.Name, s.Type, NetworkActivityLog.FormatBytes(s.Bytes), s.Purpose, s.Protection, When(s.LastModifiedUtc) }).ToList(),
            new[] { "Name", "Type", "Size", "Purpose", "Protection", "Last modified" }, Array.Empty<string>()));
        sections.Add(new Section("Data Read", "What " + AppBrand.Name + " reads on this PC, why and when. Nothing is uploaded.",
            d.Data.Read.Select(r => new[] { r.Read.Category, r.Read.What, r.Read.Why, r.Read.When, When(r.LastUtc) }).ToList(),
            new[] { "Category", "What", "Why", "When", "Last read" }, Array.Empty<string>()));

        // Changes.
        sections.Add(new Section("System Changes", d.Changes.Count == 0 ? AppBrand.Name + " has not changed anything on this PC outside its own folders." : "Every supported change and how to undo it.",
            d.Changes.Select(c => new[] { c.Area, c.Changed, When(c.WhenUtc), c.Why, c.RestoreAvailable ? "Yes: " + c.RestoreNote : "No: " + c.RestoreNote }).ToList(),
            new[] { "Area", "Changed", "When", "Why", "Restore available" },
            SystemChangeLedger.PreviewUninstall(d.Changes).Select((s, i) => "Uninstall step " + (i + 1) + ": " + s).ToList()));

        // Privacy settings in force.
        sections.Add(new Section("Privacy Settings In Force", "What is on right now.", new List<string[]>
        {
            new[] { "Privacy Mode", d.PrivacyModeOn ? "On" : "Off" },
            new[] { "Online region lookup (ipinfo.io)", d.Settings.OnlineRegionLookup && !d.PrivacyModeOn ? "On" : "Off" },
            new[] { "Discord Rich Presence", d.Settings.Phase2RichPresence ? "On" : "Off" },
            new[] { "Discord webhook alerts", d.AppSettings.EnableWebhookAlerts ? "On" : "Off" },
            new[] { "Automatic update check", d.Settings.CheckUpdatesOnStartup && !d.PrivacyModeOn ? "On (api.github.com)" : "Off" },
            new[] { "Streamer privacy (names masked on screen)", d.Settings.StreamerPrivacy || d.PrivacyModeOn ? "On" : "Off" },
            new[] { "Launch method", LaunchMethods.DisplayName(d.Settings.LaunchMethod) },
            new[] { "App mode", d.AppMode }
        }, new[] { "Setting", "State" }, Array.Empty<string>()));

        return sections;
    }

    public static string ToMarkdown(TransparencyReportData d)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# " + AppBrand.Name + " Transparency Report");
        sb.AppendLine();
        sb.AppendLine("Version " + AppBrand.Version + "  ·  generated " + d.NowUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "  ·  " + AppBrand.Credit);
        sb.AppendLine();
        sb.AppendLine("> Scrubbed for sharing: no user or machine names, paths, IP addresses, cookies or tokens. Account and place names are masked.");
        foreach (Section s in Build(d))
        {
            sb.AppendLine();
            sb.AppendLine("## " + s.Title);
            sb.AppendLine();
            sb.AppendLine(s.Intro);
            if (s.Rows.Count > 0 && s.Header != null)
            {
                sb.AppendLine();
                sb.AppendLine("| " + string.Join(" | ", s.Header) + " |");
                sb.AppendLine("|" + string.Concat(s.Header.Select(_ => "---|")));
                foreach (string[] row in s.Rows) sb.AppendLine("| " + string.Join(" | ", row.Select(Cell)) + " |");
            }

            if (s.Notes.Count > 0)
            {
                sb.AppendLine();
                foreach (string note in s.Notes) sb.AppendLine("- " + note);
            }
        }

        return DiagnosticReport.Sanitize(sb.ToString());
    }

    private static string Cell(string text) => text.Replace("|", "/").Replace("\r", " ").Replace("\n", " ");

    public static string ToHtml(TransparencyReportData d)
    {
        static string E(string text) => WebUtility.HtmlEncode(text);
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.Append("<title>").Append(E(AppBrand.Name + " Transparency Report")).Append("</title><style>");
        sb.Append(":root{color-scheme:dark}body{margin:0;background:#09090b;color:#ececef;font:15px/1.5 'Segoe UI',system-ui,sans-serif}");
        sb.Append("main{max-width:1040px;margin:0 auto;padding:32px 24px 64px}h1{color:#f59e0b;font-size:28px;margin:0 0 4px}");
        sb.Append("h2{font-size:19px;margin:36px 0 6px;padding-top:12px;border-top:1px solid #27272a}.muted{color:#8e8e99}");
        sb.Append(".note{background:#111114;border:1px solid #27272a;border-radius:8px;padding:10px 14px;margin:16px 0}");
        sb.Append("table{width:100%;border-collapse:collapse;margin:10px 0;font-size:13.5px}th,td{text-align:left;vertical-align:top;padding:7px 10px;border-bottom:1px solid #27272a}");
        sb.Append("th{color:#8e8e99;font-weight:600;background:#111114}.pass{color:#10b981}.warn{color:#f59e0b}.fail{color:#ef4444}ul{padding-left:20px}");
        sb.Append("@media print{body{background:#fff;color:#000}.note,th{background:#f4f4f5}h1{color:#b45309}}</style></head><body><main>");
        sb.Append("<h1>").Append(E(AppBrand.Name + " Transparency Report")).Append("</h1>");
        sb.Append("<div class=\"muted\">Version ").Append(E(AppBrand.Version)).Append(" · generated ").Append(E(d.NowUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))).Append(" · ").Append(E(AppBrand.Credit)).Append("</div>");
        sb.Append("<div class=\"note\">Scrubbed for sharing: no user or machine names, paths, IP addresses, cookies or tokens. Account and place names are masked. Readable without ").Append(E(AppBrand.Name)).Append(".</div>");
        foreach (Section s in Build(d))
        {
            sb.Append("<h2>").Append(E(s.Title)).Append("</h2><p class=\"muted\">").Append(E(s.Intro)).Append("</p>");
            if (s.Rows.Count > 0 && s.Header != null)
            {
                sb.Append("<table><thead><tr>");
                foreach (string h in s.Header) sb.Append("<th>").Append(E(h)).Append("</th>");
                sb.Append("</tr></thead><tbody>");
                foreach (string[] row in s.Rows)
                {
                    sb.Append("<tr>");
                    foreach (string cell in row)
                    {
                        string cls = cell switch { "Pass" => " class=\"pass\"", "Warning" => " class=\"warn\"", "Failure" or "Not documented" => " class=\"fail\"", _ => string.Empty };
                        sb.Append("<td").Append(cls).Append('>').Append(E(cell)).Append("</td>");
                    }

                    sb.Append("</tr>");
                }

                sb.Append("</tbody></table>");
            }

            if (s.Notes.Count > 0)
            {
                sb.Append("<ul>");
                foreach (string note in s.Notes) sb.Append("<li>").Append(E(note)).Append("</li>");
                sb.Append("</ul>");
            }
        }

        sb.Append("</main></body></html>\n");
        return DiagnosticReport.Sanitize(sb.ToString());
    }

    /// <summary>Writes both files into folder (temp file + replace). Returns their paths.</summary>
    public static (string Markdown, string Html) Write(string folder, TransparencyReportData d)
    {
        Directory.CreateDirectory(folder);
        string md = Path.Combine(folder, MarkdownName);
        string html = Path.Combine(folder, HtmlName);
        foreach ((string path, string text) in new[] { (md, ToMarkdown(d)), (html, ToHtml(d)) })
        {
            File.WriteAllText(path + ".tmp", text, new UTF8Encoding(false));
            File.Move(path + ".tmp", path, overwrite: true);
        }

        return (md, html);
    }
}
