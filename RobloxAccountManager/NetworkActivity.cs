// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>
/// v3.0: one request YTZStrap made. Only the facts a user needs to judge it: time, host, feature,
/// method, status, duration and size. Never a URL path or query, header, cookie, ticket, token,
/// authorization value or body.
/// </summary>
public sealed class NetworkActivityRecord
{
    public DateTime TimeUtc { get; set; }
    public string Host { get; set; } = string.Empty;
    public string Feature { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;

    /// <summary>The HTTP status code, 0 when no answer arrived.</summary>
    public int Status { get; set; }

    /// <summary>"OK", "HTTP error", "Failed", "Cancelled" or "Blocked (Privacy Mode)".</summary>
    public string Outcome { get; set; } = string.Empty;

    public int DurationMs { get; set; }

    /// <summary>Response size in bytes when the server said it (Content-Length); -1 when unknown.</summary>
    public long Bytes { get; set; } = -1;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Documented => TrustCatalog.IsDocumentedHost(Host);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Ok => Outcome == NetworkActivityLog.OutcomeOk;
}

/// <summary>v3.0: requests to one host or feature in a period.</summary>
public sealed record NetworkGroup(string Name, int Requests, int Failed, long Bytes, bool Documented, DateTime LastUtc);

/// <summary>v3.0: one day of the Network Activity log.</summary>
public sealed record NetworkDay(DateTime DayLocal, int Requests, int Failed, int Hosts, int Unexpected);

/// <summary>v3.0: the 24-hour summary ("214 requests, all to Roblox and GitHub").</summary>
public sealed record NetworkSummary(
    int Requests,
    int Failed,
    int Blocked,
    long Bytes,
    IReadOnlyList<NetworkGroup> ByHost,
    IReadOnlyList<NetworkGroup> ByFeature,
    IReadOnlyList<string> UnexpectedHosts,
    IReadOnlyList<string> Owners)
{
    public string Headline => Requests == 0
        ? "No requests in the last 24 hours"
        : Requests + " request" + (Requests == 1 ? "" : "s") + ", " +
          (UnexpectedHosts.Count > 0 ? UnexpectedHosts.Count + " to an undocumented host" : "all to " + string.Join(" and ", Owners));
}

/// <summary>
/// v3.0 Network Activity Viewer (idea #7): the one DelegatingHandler every YTZStrap HttpClient
/// sends through (RobloxLauncher, ServerTracker, ServerBrowser, UpdateManager, WebhookNotifier).
/// It times each request and records it in NetworkActivityLog. In Privacy Mode it refuses every
/// request to a host that Privacy Mode turns off (ipinfo.io, Discord, the automatic update check),
/// so the log proves the switch works. It never reads or stores a header, cookie or body.
/// </summary>
public sealed class NetworkActivityHandler : DelegatingHandler
{
    private readonly string _feature;

    public NetworkActivityHandler(HttpMessageHandler inner, string feature) : base(inner)
    {
        _feature = feature;
    }

    /// <summary>The handler for an HttpClient: new HttpClient(NetworkActivityHandler.Wrap(handler, feature)).</summary>
    public static HttpMessageHandler Wrap(HttpMessageHandler inner, string feature) => new NetworkActivityHandler(inner, feature);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string host = request.RequestUri?.Host ?? string.Empty;
        DocumentedHost? documented = TrustCatalog.FindHost(host);
        var record = new NetworkActivityRecord
        {
            TimeUtc = DateTime.UtcNow,
            Host = host.ToLowerInvariant(),
            Feature = documented?.Feature ?? _feature,
            Method = request.Method.Method
        };

        if (PrivacyMode.Blocks(documented, _feature))
        {
            record.Outcome = NetworkActivityLog.OutcomeBlocked;
            NetworkActivityLog.Add(record);
            throw new HttpRequestException(AppBrand.Name + " Privacy Mode is on: " + host + " is not contacted.");
        }

        Stopwatch watch = Stopwatch.StartNew();
        try
        {
            HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            record.Status = (int)response.StatusCode;
            record.Outcome = response.IsSuccessStatusCode ? NetworkActivityLog.OutcomeOk : NetworkActivityLog.OutcomeHttpError;
            record.Bytes = response.Content.Headers.ContentLength ?? -1;
            return response;
        }
        catch (OperationCanceledException)
        {
            record.Outcome = NetworkActivityLog.OutcomeCancelled;
            throw;
        }
        catch
        {
            record.Outcome = NetworkActivityLog.OutcomeFailed;
            throw;
        }
        finally
        {
            record.DurationMs = (int)Math.Min(int.MaxValue, watch.ElapsedMilliseconds);
            if (record.Outcome != NetworkActivityLog.OutcomeBlocked) NetworkActivityLog.Add(record);
        }
    }
}

/// <summary>
/// v3.0: the Network Activity log. A ring buffer in memory (the newest 2,000) plus one small
/// JSON-lines file per day in StrapData (network_activity-YYYYMMDD.jsonl, the last 30 days), so the
/// bootstrapper process and the app share one history. Thread-safe; never throws.
/// </summary>
public static class NetworkActivityLog
{
    public const string FilePattern = "network_activity-*.jsonl";
    public const string OutcomeOk = "OK";
    public const string OutcomeHttpError = "HTTP error";
    public const string OutcomeFailed = "Failed";
    public const string OutcomeCancelled = "Cancelled";
    public const string OutcomeBlocked = "Blocked (Privacy Mode)";
    public const int MemoryCapacity = 2000;
    public const int DaysKept = 30;

    private static readonly object Gate = new();
    private static readonly LinkedList<NetworkActivityRecord> Recent = new();
    private static readonly JsonSerializerOptions JsonOptions = new();
    private static string? _folder;
    private static bool _loaded;
    private static DateTime _lastPruneUtc = DateTime.MinValue;

    /// <summary>Raised after each new record (any thread).</summary>
    public static event Action? Changed;

    /// <summary>Where the daily files go (StrapData). Null: memory only (the layout audit).</summary>
    public static string? Folder
    {
        get => _folder;
        set
        {
            lock (Gate)
            {
                _folder = value;
                _loaded = false;
            }
        }
    }

    public static void Add(NetworkActivityRecord record)
    {
        try
        {
            lock (Gate)
            {
                EnsureLoadedLocked();
                Recent.AddFirst(record);
                while (Recent.Count > MemoryCapacity) Recent.RemoveLast();
                AppendLocked(record);
            }

            Changed?.Invoke();
        }
        catch
        {
            // Recording never breaks a request.
        }
    }

    /// <summary>Records since sinceUtc, newest first (memory first, then the daily files).</summary>
    public static List<NetworkActivityRecord> Since(DateTime sinceUtc)
    {
        lock (Gate)
        {
            EnsureLoadedLocked();
            DateTime oldestInMemory = Recent.Count == 0 ? DateTime.MaxValue : Recent.Last!.Value.TimeUtc;
            var list = Recent.Where(r => r.TimeUtc >= sinceUtc).ToList();
            if (sinceUtc < oldestInMemory && Recent.Count >= MemoryCapacity)
            {
                list.AddRange(ReadFilesLocked(sinceUtc).Where(r => r.TimeUtc < oldestInMemory));
            }

            return list.OrderByDescending(r => r.TimeUtc).ToList();
        }
    }

    /// <summary>For tests and the layout audit: forget everything in memory.</summary>
    public static void ClearMemory()
    {
        lock (Gate)
        {
            Recent.Clear();
            _loaded = true;
        }
    }

    // ---------------------------------------------------------------------
    // Summaries
    // ---------------------------------------------------------------------

    public static NetworkSummary Summarize(IReadOnlyList<NetworkActivityRecord> records)
    {
        List<NetworkGroup> byHost = Group(records, r => r.Host, r => r.Documented);
        List<NetworkGroup> byFeature = Group(records, r => r.Feature, _ => true);
        List<string> unexpected = records.Where(r => !r.Documented && r.Host.Length > 0).Select(r => r.Host).Distinct().OrderBy(h => h).ToList();
        List<string> owners = records.Select(r => TrustCatalog.FindHost(r.Host)?.Owner).Where(o => o != null).Select(o => o!).Distinct().OrderBy(o => o == TrustCatalog.OwnerRoblox ? 0 : 1).ThenBy(o => o).ToList();
        return new NetworkSummary(
            records.Count(r => r.Outcome != OutcomeBlocked),
            records.Count(r => r.Outcome is OutcomeFailed or OutcomeHttpError),
            records.Count(r => r.Outcome == OutcomeBlocked),
            records.Where(r => r.Bytes > 0).Sum(r => r.Bytes),
            byHost, byFeature, unexpected, owners);
    }

    private static List<NetworkGroup> Group(IEnumerable<NetworkActivityRecord> records, Func<NetworkActivityRecord, string> key, Func<NetworkActivityRecord, bool> documented) =>
        records.Where(r => key(r).Length > 0)
            .GroupBy(key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new NetworkGroup(g.Key, g.Count(r => r.Outcome != OutcomeBlocked), g.Count(r => r.Outcome is OutcomeFailed or OutcomeHttpError),
                g.Where(r => r.Bytes > 0).Sum(r => r.Bytes), g.All(documented), g.Max(r => r.TimeUtc)))
            .OrderByDescending(g => g.Requests)
            .ThenBy(g => g.Name)
            .ToList();

    /// <summary>Per local day, the newest first (days without requests included).</summary>
    public static IReadOnlyList<NetworkDay> Daily(IReadOnlyList<NetworkActivityRecord> records, DateTime nowUtc, int days)
    {
        DateTime today = nowUtc.ToLocalTime().Date;
        var list = new List<NetworkDay>();
        for (int i = 0; i < days; i++)
        {
            DateTime day = today.AddDays(-i);
            var of = records.Where(r => r.TimeUtc.ToLocalTime().Date == day && r.Outcome != OutcomeBlocked).ToList();
            list.Add(new NetworkDay(day, of.Count, of.Count(r => !r.Ok), of.Select(r => r.Host).Distinct().Count(), of.Where(r => !r.Documented).Select(r => r.Host).Distinct().Count()));
        }

        return list;
    }

    public static string FormatBytes(long bytes) => bytes < 0 ? "--"
        : bytes < 1024 ? bytes + " B"
        : bytes < 1048576 ? (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB"
        : (bytes / 1048576.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB";

    /// <summary>Plain-text summary for the Transparency Report and the diagnostic package.</summary>
    public static string ToText(DateTime nowUtc)
    {
        List<NetworkActivityRecord> day = Since(nowUtc.AddHours(-24));
        NetworkSummary s = Summarize(day);
        var sb = new StringBuilder();
        sb.AppendLine("NETWORK ACTIVITY (last 24 hours): " + s.Headline);
        sb.AppendLine("  Failed: " + s.Failed + "  ·  Blocked by Privacy Mode: " + s.Blocked + "  ·  Received: " + FormatBytes(s.Bytes));
        sb.AppendLine("  By host:");
        foreach (NetworkGroup g in s.ByHost) sb.AppendLine("    " + g.Name.PadRight(30) + g.Requests.ToString(CultureInfo.InvariantCulture).PadLeft(5) + (g.Documented ? "" : "  UNEXPECTED (not documented)"));
        sb.AppendLine("  By feature:");
        foreach (NetworkGroup g in s.ByFeature) sb.AppendLine("    " + g.Name.PadRight(30) + g.Requests.ToString(CultureInfo.InvariantCulture).PadLeft(5));
        sb.AppendLine("  Daily (last 7 days):");
        foreach (NetworkDay d in Daily(Since(nowUtc.AddDays(-7)), nowUtc, 7)) sb.AppendLine("    " + d.DayLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "  " + d.Requests + " requests, " + d.Hosts + " hosts" + (d.Unexpected > 0 ? ", " + d.Unexpected + " undocumented" : string.Empty));
        sb.AppendLine("  Never recorded: URLs, headers, cookies, tickets, tokens, authorization data or bodies.");
        return sb.ToString();
    }

    // ---------------------------------------------------------------------
    // Storage
    // ---------------------------------------------------------------------

    private static string FileFor(DateTime utc) => Path.Combine(_folder!, "network_activity-" + utc.ToLocalTime().ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".jsonl");

    private static void EnsureLoadedLocked()
    {
        if (_loaded) return;
        _loaded = true;
        if (_folder == null) return;
        foreach (NetworkActivityRecord r in ReadFilesLocked(DateTime.UtcNow.AddDays(-2)).OrderByDescending(r => r.TimeUtc).Take(MemoryCapacity).Reverse())
        {
            Recent.AddFirst(r);
        }
    }

    private static void AppendLocked(NetworkActivityRecord record)
    {
        if (_folder == null) return;
        try
        {
            Directory.CreateDirectory(_folder);
            string line = JsonSerializer.Serialize(record, JsonOptions) + "\n";
            using (var stream = new FileStream(FileFor(record.TimeUtc), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            {
                byte[] bytes = Encoding.UTF8.GetBytes(line);
                stream.Write(bytes, 0, bytes.Length);
            }

            if (DateTime.UtcNow - _lastPruneUtc > TimeSpan.FromHours(6)) PruneLocked();
        }
        catch
        {
            // Memory still has it.
        }
    }

    private static IEnumerable<NetworkActivityRecord> ReadFilesLocked(DateTime sinceUtc)
    {
        var list = new List<NetworkActivityRecord>();
        if (_folder == null || !Directory.Exists(_folder)) return list;
        try
        {
            DateTime firstDay = sinceUtc.ToLocalTime().Date;
            foreach (string file in Directory.GetFiles(_folder, FilePattern))
            {
                if (!TryDayOf(file, out DateTime day) || day < firstDay) continue;
                foreach (string line in ReadLinesShared(file))
                {
                    try
                    {
                        NetworkActivityRecord? r = JsonSerializer.Deserialize<NetworkActivityRecord>(line, JsonOptions);
                        if (r != null && r.TimeUtc >= sinceUtc) list.Add(r);
                    }
                    catch
                    {
                        // A damaged line is skipped.
                    }
                }
            }
        }
        catch
        {
            // Unreadable folder.
        }

        return list;
    }

    internal static IEnumerable<string> ReadLinesShared(string file)
    {
        var lines = new List<string>();
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length > 0) lines.Add(line);
            }
        }
        catch
        {
            // Unreadable file.
        }

        return lines;
    }

    private static bool TryDayOf(string file, out DateTime day)
    {
        string name = Path.GetFileNameWithoutExtension(file);
        int dash = name.LastIndexOf('-');
        return DateTime.TryParseExact(dash >= 0 ? name[(dash + 1)..] : string.Empty, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
    }

    private static void PruneLocked()
    {
        _lastPruneUtc = DateTime.UtcNow;
        try
        {
            DateTime keep = DateTime.Now.Date.AddDays(-DaysKept);
            foreach (string file in Directory.GetFiles(_folder!, FilePattern))
            {
                if (TryDayOf(file, out DateTime day) && day < keep) File.Delete(file);
            }
        }
        catch
        {
            // The next prune tries again.
        }
    }
}
