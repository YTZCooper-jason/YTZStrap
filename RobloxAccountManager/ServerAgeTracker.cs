// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>v2.0: what YTZStrap knows about one server's age.</summary>
public sealed record ServerAgeInfo(TimeSpan MinimumAge, DateTime FirstSeenLocal, bool SeenBeforeJoin, string Freshness)
{
    /// <summary>"≥ 42 min old · Older server" (short, for the HUD and Solo Home).</summary>
    public string Describe() => "≥ " + SessionHistoryManager.FormatUptime(MinimumAge) + " old · " + Freshness;
}

/// <summary>
/// v2.0: Server Uptime / Freshness Indicator. Roblox does not publish when a server started, so
/// the age is a lower bound from what this PC has seen: the first time a JobId appeared in any
/// server list YTZStrap fetched (Server Browser, hopper, sniper, HUD ping), in a session join or
/// in the session history. StrapData\server_seen.json keeps it for 7 days (at most 4000 servers).
/// - Older server: YTZStrap saw it 5+ minutes before you joined.
/// - Likely fresh: first seen when you joined, and the server list showed it at most a third full.
/// - Otherwise: "age unknown before you joined" (the lower bound is your own time in it).
/// </summary>
public static class ServerAgeTracker
{
    public const string FileName = "server_seen.json";
    private static readonly TimeSpan Keep = TimeSpan.FromDays(7);
    private const int MaxEntries = 4000;

    private sealed class SeenEntry
    {
        public DateTime FirstUtc { get; set; }
        public int Playing { get; set; } = -1;
        public int MaxPlayers { get; set; }
        public DateTime FillAtUtc { get; set; }
    }

    private static readonly object Lock = new();
    private static Dictionary<string, SeenEntry> _seen = new(StringComparer.OrdinalIgnoreCase);
    private static string? _path;
    private static DateTime _savedUtc = DateTime.MinValue;
    private static bool _dirty;

    public static void Initialize(string dataFolder)
    {
        lock (Lock)
        {
            _path = Path.Combine(dataFolder, FileName);
            try
            {
                if (File.Exists(_path))
                {
                    _seen = JsonSerializer.Deserialize<Dictionary<string, SeenEntry>>(File.ReadAllText(_path))
                            ?? new Dictionary<string, SeenEntry>();
                    _seen = new Dictionary<string, SeenEntry>(_seen.Where(p => DateTime.UtcNow - p.Value.FirstUtc < Keep), StringComparer.OrdinalIgnoreCase);
                }
            }
            catch
            {
                _seen = new Dictionary<string, SeenEntry>(StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    /// <summary>A server list page: every JobId's first-seen time (and its latest fill).</summary>
    public static void Observe(IEnumerable<PublicServerInfo> servers)
    {
        DateTime now = DateTime.UtcNow;
        lock (Lock)
        {
            foreach (PublicServerInfo s in servers)
            {
                if (string.IsNullOrEmpty(s.JobId)) continue;
                if (!_seen.TryGetValue(s.JobId, out SeenEntry? entry)) _seen[s.JobId] = entry = new SeenEntry { FirstUtc = now };
                entry.Playing = s.Playing;
                entry.MaxPlayers = s.MaxPlayers;
                entry.FillAtUtc = now;
            }

            _dirty = true;
            SaveIfDue(now);
        }
    }

    /// <summary>A session's server (the join itself counts as a sighting).</summary>
    public static void ObserveJoin(string jobId, DateTime joinedUtc)
    {
        if (string.IsNullOrEmpty(jobId)) return;
        lock (Lock)
        {
            if (_seen.TryGetValue(jobId, out SeenEntry? entry))
            {
                if (joinedUtc < entry.FirstUtc) entry.FirstUtc = joinedUtc;
                return;
            }

            _seen[jobId] = new SeenEntry { FirstUtc = joinedUtc };
            _dirty = true;
            SaveIfDue(DateTime.UtcNow);
        }
    }

    /// <summary>The estimate for a server you joined at joinedLocal; historyFirstUtc is the earliest session-history entry for it (if any).</summary>
    public static ServerAgeInfo? Estimate(string jobId, DateTime joinedLocal, DateTime? historyFirstUtc = null)
    {
        if (string.IsNullOrEmpty(jobId)) return null;
        DateTime joinedUtc = joinedLocal.ToUniversalTime();
        ObserveJoin(jobId, joinedUtc);

        SeenEntry entry;
        lock (Lock)
        {
            if (!_seen.TryGetValue(jobId, out SeenEntry? found)) return null;
            if (historyFirstUtc.HasValue && historyFirstUtc.Value < found.FirstUtc) found.FirstUtc = historyFirstUtc.Value;
            entry = new SeenEntry { FirstUtc = found.FirstUtc, Playing = found.Playing, MaxPlayers = found.MaxPlayers, FillAtUtc = found.FillAtUtc };
        }

        DateTime now = DateTime.UtcNow;
        TimeSpan age = now - entry.FirstUtc;
        if (age < TimeSpan.Zero) age = TimeSpan.Zero;

        bool before = joinedUtc - entry.FirstUtc >= TimeSpan.FromMinutes(5);
        bool fillNearJoin = entry.Playing >= 0 && entry.MaxPlayers > 0 && (entry.FillAtUtc - joinedUtc).Duration() <= TimeSpan.FromMinutes(3);
        string freshness = before ? "Older server"
            : fillNearJoin && entry.Playing * 3 <= entry.MaxPlayers ? "Likely fresh"
            : "age unknown before you joined";

        return new ServerAgeInfo(age, entry.FirstUtc.ToLocalTime(), before, freshness);
    }

    private static void SaveIfDue(DateTime now)
    {
        if (!_dirty || _path == null || now - _savedUtc < TimeSpan.FromSeconds(30)) return;
        _savedUtc = now;
        _dirty = false;

        if (_seen.Count > MaxEntries)
        {
            _seen = new Dictionary<string, SeenEntry>(_seen.OrderByDescending(p => p.Value.FirstUtc).Take(MaxEntries), StringComparer.OrdinalIgnoreCase);
        }

        string json = JsonSerializer.Serialize(_seen);
        string path = _path;
        Task.Run(() =>
        {
            try
            {
                File.WriteAllText(path + ".tmp", json, new UTF8Encoding(false));
                File.Move(path + ".tmp", path, overwrite: true);
            }
            catch
            {
                // Next save.
            }
        });
    }
}
