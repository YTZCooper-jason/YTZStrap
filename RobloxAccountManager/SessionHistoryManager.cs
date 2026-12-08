using System.Text.Json;
using System.Text.Json.Serialization;

namespace RobloxAccountManager;

/// <summary>Phase 6: what happened in one session-history entry.</summary>
public enum SessionEventKind
{
    SessionStart,
    Disconnect,
    WatchdogClose,
    Rejoined,
    RejoinFailed,
    RejoinStopped,

    // Phase 9 (appended so stored names stay valid)
    Launch,
    AutoCycle
}

/// <summary>Phase 6: one line of StrapData\session_history.json.</summary>
public sealed class SessionHistoryEntry
{
    public DateTime TimeUtc { get; set; } = DateTime.UtcNow;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public SessionEventKind Kind { get; set; }

    public string Account { get; set; } = string.Empty;
    public string Game { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;

    /// <summary>The Roblox process id, when there was one (not shown; used to fill in the game).</summary>
    public int Pid { get; set; }

    /// <summary>v1.4: the server (JobId) and place of the session once the server tracker knows
    /// them, so Hop to New Server can avoid servers you were in recently. Null on older entries.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? JobId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long PlaceId { get; set; }

    [JsonIgnore]
    public string KindText => Kind switch
    {
        SessionEventKind.SessionStart => "Session start",
        SessionEventKind.Disconnect => "Disconnect",
        SessionEventKind.WatchdogClose => "Watchdog close",
        SessionEventKind.Rejoined => "Auto-Rejoined",
        SessionEventKind.RejoinFailed => "Rejoin failed",
        SessionEventKind.RejoinStopped => "Rejoin stopped",
        SessionEventKind.Launch => "Launch profile",
        SessionEventKind.AutoCycle => "Auto-Cycle",
        _ => Kind.ToString()
    };
}

/// <summary>
/// Phase 6 (YTZStrap v6.0): Session Uptime &amp; Watchdog Disconnect Log.
///
/// Keeps session starts, disconnects (with how long the session lasted), watchdog closes and
/// Auto-Rejoin recoveries / failures in StrapData\session_history.json, newest first, capped at
/// the latest 200 entries. Written atomically (temp file + replace) after every change. Only
/// account aliases, game names and reasons are stored: never cookies or tokens.
/// All members are thread-safe; Changed is raised on the calling thread.
/// </summary>
public sealed class SessionHistoryManager
{
    public const string FileName = "session_history.json";
    public const int MaxEntries = 200;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _lock = new();
    private readonly string _path;
    private List<SessionHistoryEntry> _entries = new();

    public SessionHistoryManager(string dataFolder)
    {
        _path = Path.Combine(dataFolder, FileName);
        Load();
    }

    /// <summary>Raised after every Add, Update or Clear.</summary>
    public event Action? Changed;

    /// <summary>Goes up by one on every change (cheap "did anything change?" check for the UI).</summary>
    public int Version { get; private set; }

    public string FilePath => _path;

    /// <summary>A copy of the entries, newest first.</summary>
    public List<SessionHistoryEntry> GetEntries()
    {
        lock (_lock) return _entries.ToList();
    }

    public int Count
    {
        get { lock (_lock) return _entries.Count; }
    }

    public SessionHistoryEntry Add(SessionEventKind kind, string? account, string? game, string? reason, int pid = 0)
    {
        var entry = new SessionHistoryEntry
        {
            TimeUtc = DateTime.UtcNow,
            Kind = kind,
            Account = Clean(account, "(unknown)"),
            Game = Clean(game, string.Empty),
            Reason = Clean(reason, string.Empty),
            Pid = pid
        };

        lock (_lock)
        {
            _entries.Insert(0, entry);
            if (_entries.Count > MaxEntries) _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
            Version++;
            SaveLocked();
        }

        Changed?.Invoke();
        return entry;
    }

    /// <summary>Fills in a better game name for an entry added earlier (for example once the
    /// server tracker has looked up the title). Returns true when it changed.</summary>
    public bool UpdateGame(SessionHistoryEntry entry, string game)
    {
        if (string.IsNullOrWhiteSpace(game)) return false;

        lock (_lock)
        {
            if (!_entries.Contains(entry) || entry.Game == game) return false;
            entry.Game = Clean(game, string.Empty);
            Version++;
            SaveLocked();
        }

        Changed?.Invoke();
        return true;
    }

    /// <summary>v1.4: records the server of an entry (once). Returns true when it changed.</summary>
    public bool UpdateServer(SessionHistoryEntry entry, long placeId, string jobId)
    {
        if (string.IsNullOrWhiteSpace(jobId)) return false;

        lock (_lock)
        {
            if (!_entries.Contains(entry) || string.Equals(entry.JobId, jobId, StringComparison.OrdinalIgnoreCase)) return false;
            entry.JobId = jobId.Trim();
            entry.PlaceId = placeId;
            Version++;
            SaveLocked();
        }

        Changed?.Invoke();
        return true;
    }

    /// <summary>v1.4: the servers (JobIds) of placeId seen since sinceUtc, newest first.</summary>
    public HashSet<string> RecentJobIds(long placeId, DateTime sinceUtc)
    {
        lock (_lock)
        {
            return _entries
                .Where(e => e.TimeUtc >= sinceUtc && !string.IsNullOrEmpty(e.JobId) && (placeId <= 0 || e.PlaceId == placeId || e.PlaceId == 0))
                .Select(e => e.JobId!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
            Version++;
            SaveLocked();
        }

        Changed?.Invoke();
    }

    /// <summary>Counts since sinceUtc: disconnects (watchdog closes included), watchdog closes
    /// alone, Auto-Rejoin recoveries and rejoin failures (stops included).</summary>
    public (int Disconnects, int Watchdog, int Recoveries, int Failures) CountSince(DateTime sinceUtc)
    {
        lock (_lock)
        {
            var recent = _entries.Where(e => e.TimeUtc >= sinceUtc).ToList();
            return (
                recent.Count(e => e.Kind is SessionEventKind.Disconnect or SessionEventKind.WatchdogClose),
                recent.Count(e => e.Kind == SessionEventKind.WatchdogClose),
                recent.Count(e => e.Kind == SessionEventKind.Rejoined),
                recent.Count(e => e.Kind is SessionEventKind.RejoinFailed or SessionEventKind.RejoinStopped));
        }
    }

    /// <summary>"3h 12m", "14m 05s" or "42s".</summary>
    public static string FormatUptime(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        if (span.TotalHours >= 24) return $"{(int)span.TotalDays}d {span.Hours}h {span.Minutes:00}m";
        if (span.TotalHours >= 1) return $"{(int)span.TotalHours}h {span.Minutes:00}m";
        if (span.TotalMinutes >= 1) return $"{span.Minutes}m {span.Seconds:00}s";
        return $"{span.Seconds}s";
    }

    // ---------------------------------------------------------------------
    // Storage
    // ---------------------------------------------------------------------

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;

            List<SessionHistoryEntry>? loaded =
                JsonSerializer.Deserialize<List<SessionHistoryEntry>>(File.ReadAllText(_path), JsonOptions);

            _entries = (loaded ?? new List<SessionHistoryEntry>())
                .Where(e => e != null)
                .OrderByDescending(e => e.TimeUtc)
                .Take(MaxEntries)
                .ToList();
        }
        catch
        {
            // A damaged file is kept aside (never deleted) and the log starts empty.
            try
            {
                File.Copy(_path, _path + ".bad", overwrite: true);
            }
            catch
            {
                // Best effort.
            }

            _entries = new List<SessionHistoryEntry>();
        }
    }

    private void SaveLocked()
    {
        try
        {
            string? folder = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_entries, JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
        catch
        {
            // Logging must never break automation; the next change tries again.
        }
    }

    private static string Clean(string? text, string fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        string single = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return single.Length > 300 ? single[..300] : single;
    }
}
