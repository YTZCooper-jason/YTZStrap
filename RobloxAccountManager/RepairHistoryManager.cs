// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RobloxAccountManager;

/// <summary>
/// v2.4: the local repair history, StrapData\repair_history.json (newest first, at most 200 entries).
/// Date/time, issue, action taken, success and notes; every note goes through CrashLog.Scrub, so
/// no user name or personal path is stored. No telemetry and no cloud sync: the file never leaves
/// the PC. Thread-safe. Also answers Auto Heal's loop guard ("was this tried automatically lately?").
/// </summary>
public sealed class RepairHistoryManager
{
    public const string FileName = "repair_history.json";
    public const int MaxEntries = 200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _path;
    private readonly object _gate = new();
    private List<RepairHistoryEntry>? _entries;

    public RepairHistoryManager(string dataFolder)
    {
        _path = Path.Combine(dataFolder, FileName);
    }

    /// <summary>Raised (on the recording thread) after the history changed.</summary>
    public event Action? Changed;

    /// <summary>Every entry, newest first.</summary>
    public IReadOnlyList<RepairHistoryEntry> Entries
    {
        get
        {
            lock (_gate) return Load().ToList();
        }
    }

    /// <summary>Adds one repair run and saves the file. Never throws.</summary>
    public RepairHistoryEntry Record(RepairCandidate candidate, RepairOutcome outcome, bool automatic)
    {
        var entry = new RepairHistoryEntry
        {
            AtUtc = DateTime.UtcNow,
            Issue = candidate.Issue.Id,
            IssueLabel = candidate.Issue.Label,
            Action = candidate.Repair.Action,
            ActionTaken = candidate.Repair.Title,
            Success = outcome.Success,
            Notes = Clean(outcome.Note),
            Automatic = automatic
        };

        lock (_gate)
        {
            List<RepairHistoryEntry> list = Load();
            list.Insert(0, entry);
            if (list.Count > MaxEntries) list.RemoveRange(MaxEntries, list.Count - MaxEntries);
            Save(list);
        }

        try
        {
            Changed?.Invoke();
        }
        catch
        {
            // A listener's problem.
        }

        return entry;
    }

    /// <summary>Auto Heal's loop guard: true when this issue was repaired automatically within the window.</summary>
    public bool AttemptedAutomaticallyWithin(HealthCheckId issue, TimeSpan window)
    {
        DateTime since = DateTime.UtcNow - window;
        lock (_gate) return Load().Any(e => e.Automatic && e.Issue == issue && e.AtUtc >= since);
    }

    /// <summary>Deletes every entry.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries = new List<RepairHistoryEntry>();
            Save(_entries);
        }

        Changed?.Invoke();
    }

    /// <summary>One line, no personal paths, at most 300 characters.</summary>
    private static string Clean(string note)
    {
        string text;
        try
        {
            text = CrashLog.Scrub(note ?? string.Empty);
        }
        catch
        {
            text = string.Empty;
        }

        text = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return text.Length <= 300 ? text : text[..297] + "...";
    }

    private List<RepairHistoryEntry> Load()
    {
        if (_entries != null) return _entries;

        try
        {
            _entries = File.Exists(_path)
                ? JsonSerializer.Deserialize<List<RepairHistoryEntry>>(File.ReadAllText(_path), JsonOptions) ?? new List<RepairHistoryEntry>()
                : new List<RepairHistoryEntry>();

            // v2.6: drop entries a hand-edited or damaged file can hold (null, no time, in the future);
            // newest first, at most MaxEntries.
            DateTime limit = DateTime.UtcNow.AddDays(1);
            _entries = _entries.Where(e => e != null && e.AtUtc != default && e.AtUtc < limit)
                .OrderByDescending(e => e.AtUtc).Take(MaxEntries).ToList();
            foreach (RepairHistoryEntry e in _entries)
            {
                e.IssueLabel ??= string.Empty;
                e.ActionTaken ??= string.Empty;
                e.Notes ??= string.Empty;
            }
        }
        catch
        {
            // A damaged file starts over (it is only a log); v2.6: a copy is kept, not overwritten.
            try
            {
                File.Copy(_path, _path + ".damaged", overwrite: true);
            }
            catch
            {
                // Nothing more to keep.
            }

            _entries = new List<RepairHistoryEntry>();
        }

        return _entries;
    }

    private void Save(List<RepairHistoryEntry> list)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(list, JsonOptions), new UTF8Encoding(false));
            File.Move(temp, _path, overwrite: true);
        }
        catch
        {
            // Kept in memory; saved with the next entry.
        }
    }
}
