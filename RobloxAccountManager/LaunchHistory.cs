// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RobloxAccountManager;

/// <summary>v3.0 Live Launch Monitor: the five stages of a launch, in order.</summary>
public enum LaunchStage
{
    TicketRequested,
    LaunchStarted,
    ProcessDetected,
    WindowDetected,
    JoinedServer
}

/// <summary>v3.0: how a launch ended (as far as YTZStrap could observe).</summary>
public static class LaunchResults
{
    public const string Running = "In progress";
    public const string Joined = "Joined";
    public const string Started = "Started";
    public const string HandedOff = "Handed to Roblox";
    public const string Failed = "Failed";

    /// <summary>A launch counts as a success once its client started (joined or not).</summary>
    public static bool IsSuccess(string result) => result is Joined or Started or HandedOff;
}

/// <summary>
/// v3.0 Launch History (idea #1): one launch, whatever started it. Holds the account alias and
/// place, the method, the process that appeared and the outcome with timings. Never a cookie,
/// ticket or path.
/// </summary>
public sealed class LaunchRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>The account alias, or "Default client" / "Browser link" for launches without one.</summary>
    public string Account { get; set; } = string.Empty;

    public long PlaceId { get; set; }
    public string Place { get; set; } = string.Empty;

    /// <summary>LaunchMethods value (Enhanced, PlayerBeta, StandardLauncher).</summary>
    public string Method { get; set; } = string.Empty;

    /// <summary>
    /// v3.0: how YTZStrap treated the client ("Full YTZStrap experience", "Compatibility Mode",
    /// "Compatibility + Tuning", "Official Roblox launcher"). Empty in records of earlier builds.
    /// </summary>
    public string Mode { get; set; } = string.Empty;

    /// <summary>App, Browser link, Auto-Rejoin, Default client…</summary>
    public string Source { get; set; } = string.Empty;

    public int Pid { get; set; }
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>v3.0: the executable that actually ran (file name only), e.g. RobloxPlayerBeta.exe. Empty when not observed.</summary>
    public string ExeName { get; set; } = string.Empty;

    /// <summary>
    /// v3.0: its folder, with %LocalAppData% / %ProgramFiles(x86)% in place of the user's path, so
    /// no user name is stored, shown or exported. Empty when not observed.
    /// </summary>
    public string ExeFolder { get; set; } = string.Empty;

    /// <summary>v3.0: ClientKinds value (Stock Roblox, Isolated Client, Other location) or empty (not observed).</summary>
    public string ClientKind { get; set; } = string.Empty;

    /// <summary>How the client was linked to this launch (v3.0 Standard Launch tracking).</summary>
    public string Attribution { get; set; } = string.Empty;

    /// <summary>LaunchResults value.</summary>
    public string LaunchResult { get; set; } = LaunchResults.Running;

    /// <summary>"Joined", "Not observed", "No server joined within 3 min" or empty while running.</summary>
    public string JoinResult { get; set; } = string.Empty;

    public string FailureReason { get; set; } = string.Empty;

    /// <summary>Milliseconds from the start to each stage (null: not reached).</summary>
    public Dictionary<string, int> StageMs { get; set; } = new();

    public bool Finished { get; set; }

    [JsonIgnore]
    public bool Success => LaunchResults.IsSuccess(LaunchResult);

    [JsonIgnore]
    public bool JoinedServer => JoinResult == LaunchResults.Joined;

    public int? Ms(LaunchStage stage) => StageMs.TryGetValue(stage.ToString(), out int ms) ? ms : null;

    public LaunchRecord Copy() => new()
    {
        Id = Id, StartedUtc = StartedUtc, Account = Account, PlaceId = PlaceId, Place = Place, Method = Method, Mode = Mode, Source = Source, Pid = Pid,
        ProcessName = ProcessName, ExeName = ExeName, ExeFolder = ExeFolder, ClientKind = ClientKind, Attribution = Attribution, LaunchResult = LaunchResult, JoinResult = JoinResult, FailureReason = FailureReason,
        StageMs = new Dictionary<string, int>(StageMs), Finished = Finished
    };
}

/// <summary>
/// v3.0: where the executable of a launch ran from: Roblox's own install (Stock Roblox), the
/// YTZStrap client copy (Isolated Client) or anywhere else. Read from the process's image path
/// (PROCESS_QUERY_LIMITED_INFORMATION only; nothing else of the process is read).
/// </summary>
public static class ClientKinds
{
    public const string Stock = "Stock Roblox";
    public const string Isolated = "Isolated Client";
    public const string Other = "Other location";

    public static string Classify(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return string.Empty;
        string full;
        try
        {
            full = Path.GetFullPath(exePath);
        }
        catch
        {
            return Other;
        }

        if (IsUnder(full, IsolatedClientManager.ClientRoot)) return Isolated;
        foreach (string root in StockRoots())
        {
            if (IsUnder(full, root)) return Stock;
        }

        return Other;
    }

    /// <summary>The folder with the user's own path replaced by an environment variable.</summary>
    public static string PortableFolder(string? exePath)
    {
        string? folder = string.IsNullOrWhiteSpace(exePath) ? null : Path.GetDirectoryName(exePath);
        if (string.IsNullOrEmpty(folder)) return string.Empty;
        foreach ((Environment.SpecialFolder special, string name) in new[]
                 {
                     (Environment.SpecialFolder.LocalApplicationData, "%LocalAppData%"),
                     (Environment.SpecialFolder.ProgramFilesX86, "%ProgramFiles(x86)%"),
                     (Environment.SpecialFolder.ProgramFiles, "%ProgramFiles%"),
                     (Environment.SpecialFolder.UserProfile, "%UserProfile%")
                 })
        {
            string root = Environment.GetFolderPath(special).TrimEnd('\\');
            if (root.Length > 0 && (folder.Equals(root, StringComparison.OrdinalIgnoreCase) || folder.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                return name + folder[root.Length..];
            }
        }

        return folder;
    }

    private static IEnumerable<string> StockRoots()
    {
        yield return IsolatedClientManager.StockVersionsRoot;
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Roblox", "Versions");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Roblox", "Versions");
    }

    private static bool IsUnder(string path, string root)
    {
        string r = root.TrimEnd('\\') + "\\";
        return r.Length > 1 && path.StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>v3.0: every executable fact of a launch, one per line (tooltips, reports, diagnostics).</summary>
    public static string Describe(LaunchRecord r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Executable: " + (r.ExeName.Length > 0 ? r.ExeName : "not observed"));
        sb.AppendLine("Folder: " + (r.ExeFolder.Length > 0 ? r.ExeFolder : "not observed"));
        sb.AppendLine("Client: " + (r.ClientKind.Length > 0 ? r.ClientKind : "not observed"));
        sb.AppendLine("Launch method: " + LaunchMethods.DisplayName(r.Method));
        sb.Append("Launch mode: " + (r.Mode.Length > 0 ? r.Mode : "not recorded"));
        return sb.ToString();
    }

    /// <summary>The client a launch method is expected to run, or empty when either is valid.</summary>
    public static string Expected(string? method) => LaunchMethods.IsPlayerBeta(method) ? Stock : string.Empty;
}

/// <summary>
/// v3.0 launch validation: the saved method is RobloxPlayerBeta Launch, but the newest launch
/// since the method was chosen ran the isolated client.
/// </summary>
public sealed record LaunchMethodMismatch(LaunchRecord Record, string Expected, string Actual)
{
    public const string Title = "⚠ Launch Method Mismatch";

    public string Text => Title + "\nExpected:\n" + Expected + "\n\nActual:\n" + Actual;

    public string OneLine => Title + ": expected " + Expected + ", actual " + Actual;

    /// <summary>
    /// Null when there is nothing to report. Only launches since the method was chosen
    /// (sinceUtc) and with an observed client count; records of earlier builds have none.
    /// </summary>
    public static LaunchMethodMismatch? Find(string? savedMethod, IReadOnlyList<LaunchRecord> records, DateTime sinceUtc)
    {
        string expected = ClientKinds.Expected(savedMethod);
        if (expected.Length == 0) return null;
        LaunchRecord? newest = records.Where(r => r.StartedUtc >= sinceUtc && r.ClientKind.Length > 0)
            .OrderByDescending(r => r.StartedUtc).FirstOrDefault();
        return newest != null && newest.ClientKind == ClientKinds.Isolated ? new LaunchMethodMismatch(newest, expected, newest.ClientKind) : null;
    }
}

/// <summary>v3.0: success of one group (method, account or period).</summary>
public sealed record LaunchRate(string Name, int Launches, int Successes, int Joined)
{
    public int Percent => Launches == 0 ? 0 : (int)Math.Round(100.0 * Successes / Launches, MidpointRounding.AwayFromZero);
    public string Text => Launches == 0 ? "No launches" : Percent + "%  ·  " + Successes + " of " + Launches;
}

/// <summary>v3.0 Launch Success Statistics.</summary>
public sealed record LaunchStatistics(
    LaunchRate All,
    LaunchRate Last7Days,
    LaunchRate Last30Days,
    IReadOnlyList<LaunchRate> ByMethod,
    IReadOnlyList<LaunchRate> ByAccount,
    int? MedianToProcessMs,
    int? MedianToJoinMs,
    IReadOnlyList<(string Reason, int Count)> TopFailures)
{
    public static LaunchStatistics From(IReadOnlyList<LaunchRecord> records, DateTime nowUtc)
    {
        static LaunchRate Rate(string name, IEnumerable<LaunchRecord> of)
        {
            var list = of.Where(r => r.Finished || r.LaunchResult != LaunchResults.Running).ToList();
            return new LaunchRate(name, list.Count, list.Count(r => r.Success), list.Count(r => r.JoinedServer));
        }

        static int? Median(IEnumerable<int> values)
        {
            var sorted = values.OrderBy(v => v).ToList();
            return sorted.Count == 0 ? null : sorted[sorted.Count / 2];
        }

        return new LaunchStatistics(
            Rate("All", records),
            Rate("Last 7 days", records.Where(r => r.StartedUtc >= nowUtc.AddDays(-7))),
            Rate("Last 30 days", records.Where(r => r.StartedUtc >= nowUtc.AddDays(-30))),
            LaunchMethods.All.Select(m => Rate(LaunchMethods.DisplayName(m), records.Where(r => LaunchMethods.Parse(r.Method) == m))).ToList(),
            records.GroupBy(r => r.Account, StringComparer.OrdinalIgnoreCase).Select(g => Rate(g.Key, g)).OrderByDescending(r => r.Launches).ToList(),
            Median(records.Select(r => r.Ms(LaunchStage.ProcessDetected)).Where(v => v != null).Select(v => v!.Value)),
            Median(records.Select(r => r.Ms(LaunchStage.JoinedServer)).Where(v => v != null).Select(v => v!.Value)),
            records.Where(r => r.LaunchResult == LaunchResults.Failed && r.FailureReason.Length > 0)
                .GroupBy(r => r.FailureReason).Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).Take(5).ToList());
    }

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("LAUNCH SUCCESS STATISTICS");
        sb.AppendLine("  Success rate: " + All.Text + "  ·  joined a server: " + All.Joined);
        sb.AppendLine("  Last 7 days: " + Last7Days.Text);
        sb.AppendLine("  Last 30 days: " + Last30Days.Text);
        sb.AppendLine("  By method:");
        foreach (LaunchRate r in ByMethod) sb.AppendLine("    " + r.Name + ": " + r.Text);
        sb.AppendLine("  Time to process (median): " + LaunchHistoryStore.FormatMs(MedianToProcessMs) + "  ·  to in-game: " + LaunchHistoryStore.FormatMs(MedianToJoinMs));
        if (TopFailures.Count > 0)
        {
            sb.AppendLine("  Most common failures:");
            foreach ((string reason, int count) in TopFailures) sb.AppendLine("    " + count + " × " + reason);
        }

        return sb.ToString();
    }
}

/// <summary>
/// v3.0: StrapData\launch_history.jsonl. Append-only JSON lines (a record is appended again when it
/// changes; the newest line of an id wins), shared by the app and the bootstrapper process, so a
/// browser link is recorded too (it fixes the v2.9 gap where the bootstrapper's NoteLaunch was lost).
/// Compacted to the newest 1,000 launches. Thread-safe; never throws.
/// </summary>
public static class LaunchHistoryStore
{
    public const string FileName = "launch_history.jsonl";
    public const int MaxRecords = 1000;

    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new();
    private static string? _folder;
    private static int _appendsSinceCompact;

    /// <summary>Raised after each change (any thread).</summary>
    public static event Action? Changed;

    /// <summary>StrapData. Null (the layout audit): nothing is written.</summary>
    public static string? Folder
    {
        get => _folder;
        set => _folder = value;
    }

    public static string? FilePath => _folder == null ? null : Path.Combine(_folder, FileName);

    public static void Save(LaunchRecord record)
    {
        try
        {
            string? path = FilePath;
            if (path == null) return;
            lock (Gate)
            {
                // Another process may append at the same time: a named mutex keeps lines whole.
                using var mutex = new Mutex(false, @"Local\YTZStrap.LaunchHistory");
                bool owned = false;
                try
                {
                    try
                    {
                        owned = mutex.WaitOne(TimeSpan.FromSeconds(2));
                    }
                    catch (AbandonedMutexException)
                    {
                        owned = true;
                    }

                    Directory.CreateDirectory(_folder!);
                    byte[] line = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(record, JsonOptions) + "\n");
                    using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                    {
                        stream.Write(line, 0, line.Length);
                    }

                    if (++_appendsSinceCompact >= 200) CompactLocked(path);
                }
                finally
                {
                    if (owned) mutex.ReleaseMutex();
                }
            }
        }
        catch
        {
            // History never breaks a launch.
        }

        try
        {
            Changed?.Invoke();
        }
        catch
        {
            // A listener's problem never breaks a launch.
        }
    }

    /// <summary>Every launch, newest first.</summary>
    public static List<LaunchRecord> Load()
    {
        string? path = FilePath;
        if (path == null || !File.Exists(path)) return new List<LaunchRecord>();
        var byId = new Dictionary<string, LaunchRecord>();
        foreach (string line in NetworkActivityLog.ReadLinesShared(path))
        {
            try
            {
                LaunchRecord? r = JsonSerializer.Deserialize<LaunchRecord>(line, JsonOptions);
                if (r != null && r.Id.Length > 0) byId[r.Id] = r;
            }
            catch
            {
                // A damaged line is skipped.
            }
        }

        DateTime stale = DateTime.UtcNow.AddMinutes(-10);
        foreach (LaunchRecord r in byId.Values.Where(r => !r.Finished && r.StartedUtc < stale))
        {
            // The app closed while it was still watching: what was seen stands.
            r.Finished = true;
            if (r.LaunchResult == LaunchResults.Running) r.LaunchResult = r.Pid > 0 ? LaunchResults.Started : LaunchResults.Failed;
            if (r.JoinResult.Length == 0) r.JoinResult = "Not observed";
        }

        return byId.Values.OrderByDescending(r => r.StartedUtc).Take(MaxRecords).ToList();
    }

    private static void CompactLocked(string path)
    {
        _appendsSinceCompact = 0;
        try
        {
            List<LaunchRecord> keep = Load();
            string temp = path + ".tmp";
            File.WriteAllLines(temp, keep.OrderBy(r => r.StartedUtc).Select(r => JsonSerializer.Serialize(r, JsonOptions)), new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            // The next compaction tries again.
        }
    }

    public static string FormatMs(int? ms) => ms is not int v ? "--" : v < 1000 ? v + " ms" : (v / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s";

    public static string ToText(IReadOnlyList<LaunchRecord> records, int max, Func<string, string> name)
    {
        var sb = new StringBuilder("LAUNCH HISTORY (newest " + Math.Min(max, records.Count) + " of " + records.Count + ")").AppendLine();
        foreach (LaunchRecord r in records.Take(max))
        {
            sb.AppendLine("  " + r.StartedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + name(r.Account) + "  ·  " +
                          (r.Place.Length > 0 ? name(r.Place) : r.PlaceId > 0 ? "place " + r.PlaceId : "Roblox app") + "  ·  " + LaunchMethods.DisplayName(r.Method) + (r.Mode.Length > 0 ? " (" + r.Mode + ")" : string.Empty) + "  ·  " +
                          (r.ProcessName.Length > 0 ? r.ProcessName + ".exe" : "no process") + "  ·  " + r.LaunchResult +
                          (r.JoinResult.Length > 0 ? " / " + r.JoinResult : string.Empty) + (r.FailureReason.Length > 0 ? "  ·  " + r.FailureReason : string.Empty));
            if (r.ExeName.Length > 0) sb.AppendLine("      " + r.ExeName + "  ·  " + r.ExeFolder + "  ·  " + r.ClientKind); // v3.0
        }

        return sb.ToString();
    }
}

/// <summary>
/// v3.0 Live Launch Monitor (idea #13) and Standard Launch tracking (idea #3). One attempt per
/// launch: Begin (the ticket is requested), Started (a client was started or handed to Roblox's
/// launcher), then a short watch of that one launch (at most 3 minutes; no background service)
/// finds the process, its window and the "Joining game" line of its log. A hand-off to Roblox's
/// launcher is linked to the client it starts by parent process (RobloxPlayerLauncher) and a
/// start-time window, which gives the Standard launch a PID, Solo protection and a definite result.
/// </summary>
public static class LaunchMonitor
{
    public static readonly TimeSpan WatchLimit = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan HandOffWindow = TimeSpan.FromSeconds(60);

    private static readonly AsyncLocal<LaunchRecord?> CurrentAttempt = new();
    private static readonly object Gate = new();
    private static readonly List<LaunchRecord> Live = new();

    /// <summary>Who starts launches without an account in this process ("Default client" in the app, "Browser link" in the bootstrapper).</summary>
    public static string DefaultSource { get; set; } = "Default client";

    /// <summary>Labels used for launches without a saved account: not a name, so never masked.</summary>
    public static bool IsPlaceholderAccount(string? name) => name is "Default client" or "Browser link" or "Cookie launch";

    /// <summary>False in the bootstrapper process (it exits right after the start): no follow-up watch.</summary>
    public static bool WatchAfterStart { get; set; } = true;

    /// <summary>Resolves a place id to a name for display (the app's game cache); may return null.</summary>
    public static Func<long, string?>? PlaceName { get; set; }

    /// <summary>Raised on every stage change of a live launch (any thread).</summary>
    public static event Action<LaunchRecord>? StageChanged;

    /// <summary>The launches being watched now, newest first (copies).</summary>
    public static IReadOnlyList<LaunchRecord> Active
    {
        get
        {
            lock (Gate) return Live.Select(r => r.Copy()).OrderByDescending(r => r.StartedUtc).ToList();
        }
    }

    /// <summary>The newest launch of this session, live or finished (a copy), or null.</summary>
    public static LaunchRecord? Latest { get; private set; }

    /// <summary>A launch with an account cookie: called before the ticket is requested.</summary>
    public static LaunchRecord Begin(string? account, long placeId, string method, string source)
    {
        var record = new LaunchRecord
        {
            Account = string.IsNullOrWhiteSpace(account) ? DefaultSource : account.Trim(),
            PlaceId = placeId,
            Place = placeId > 0 ? PlaceName?.Invoke(placeId) ?? string.Empty : string.Empty,
            Method = LaunchMethods.Parse(method),
            Source = source
        };
        // Only an account launch requests a login ticket; the default client and browser links do not.
        if (!string.IsNullOrWhiteSpace(account)) Mark(record, LaunchStage.TicketRequested);
        CurrentAttempt.Value = record;
        lock (Gate) Live.Add(record);
        Publish(record);
        return record;
    }

    /// <summary>The attempt of this async flow (set by Begin), or null.</summary>
    public static LaunchRecord? Current => CurrentAttempt.Value;

    /// <summary>Ends the current flow's attempt as failed (the launch threw).</summary>
    public static void Fail(Exception ex)
    {
        LaunchRecord? record = CurrentAttempt.Value;
        CurrentAttempt.Value = null;
        if (record == null) return;
        string reason;
        try
        {
            RobloxLauncher.DescribeLaunchError(ex, out string title);
            reason = title;
        }
        catch
        {
            reason = ex.GetType().Name;
        }

        Finish(record, LaunchResults.Failed, "Not joined", DiagnosticReport.Sanitize(reason));
    }

    /// <summary>A launch outside an account flow that failed to start (default client, browser link).</summary>
    public static void FailWithoutAttempt(string method, string reason, long placeId = 0)
    {
        LaunchRecord record = Begin(null, placeId, method, DefaultSource);
        CurrentAttempt.Value = null;
        Finish(record, LaunchResults.Failed, "Not joined", DiagnosticReport.Sanitize(reason));
    }

    /// <summary>
    /// Called by RobloxLauncher.NoteLaunch for every client start (pid) or hand-off (pid null).
    /// Uses the flow's attempt, or opens one for a launch without an account.
    /// </summary>
    public static void Started(string method, int? pid, long placeId = 0)
    {
        LaunchRecord record = CurrentAttempt.Value ?? Begin(null, placeId, method, DefaultSource);
        CurrentAttempt.Value = null;
        record.Method = LaunchMethods.Parse(method);
        record.Mode = LaunchMethods.ModeName(record.Method, RobloxLauncher.PlayerBetaTuning); // v3.0: what YTZStrap does to this client
        Mark(record, LaunchStage.LaunchStarted);

        if (pid is int id && id > 0)
        {
            record.Pid = id;
            record.Attribution = "Started by " + AppBrand.Name + " (process id)";
            record.ProcessName = TryProcessName(id) ?? string.Empty;
            NoteExecutable(record, id);
            if (record.ProcessName.Length > 0) Mark(record, LaunchStage.ProcessDetected);
            record.LaunchResult = LaunchResults.Started;
        }
        else
        {
            record.LaunchResult = LaunchResults.HandedOff;
            record.Attribution = "Handed to Roblox's launcher";
        }

        Publish(record);

        if (!WatchAfterStart || LiveClientGuard.BackgroundTuneDisabled)
        {
            Finish(record, record.LaunchResult, "Not observed", string.Empty);
            return;
        }

        DateTime startedUtc = record.StartedUtc;
        _ = Task.Run(() => WatchAsync(record, startedUtc));
    }

    private static async Task WatchAsync(LaunchRecord record, DateTime startedUtc)
    {
        try
        {
            DateTime limit = DateTime.UtcNow + WatchLimit;
            DateTime handOffUtc = DateTime.UtcNow;
            HashSet<int> before = record.Pid > 0 ? new HashSet<int>() : RunningClientPids();
            bool window = false;
            while (DateTime.UtcNow < limit)
            {
                await Task.Delay(1000).ConfigureAwait(false);

                // v3.0 Standard Launch tracking: link Roblox's launcher's new client to this launch.
                if (record.Pid == 0)
                {
                    if (DateTime.UtcNow - handOffUtc > HandOffWindow)
                    {
                        Finish(record, LaunchResults.HandedOff, "Not observed (no client appeared within 60 s)", string.Empty);
                        return;
                    }

                    (int pid, string name, string how)? found = FindHandOffClient(before, handOffUtc);
                    if (found is { } f)
                    {
                        record.Pid = f.pid;
                        record.ProcessName = f.name;
                        NoteExecutable(record, f.pid);
                        record.Attribution = f.how;
                        record.LaunchResult = LaunchResults.Started;
                        Mark(record, LaunchStage.ProcessDetected);
                        RobloxLauncher.AttributeHandOff(f.pid, record.Method);
                        Publish(record);
                    }

                    continue;
                }

                if (!ProcessAlive(record.Pid))
                {
                    Finish(record, record.JoinedServer ? LaunchResults.Joined : LaunchResults.Started,
                        record.JoinedServer ? LaunchResults.Joined : "Closed before joining", string.Empty);
                    return;
                }

                if (!window && HasWindow(record.Pid))
                {
                    window = true;
                    Mark(record, LaunchStage.WindowDetected);
                    Publish(record);
                }

                if (LogAnalyzer.TryReadServerSession(record.Pid, startedUtc.AddSeconds(-5), out LogServerSession session) && session.HasServer && (session.InGame || session.ConnectedAtUtc > DateTime.MinValue))
                {
                    if (!window) Mark(record, LaunchStage.WindowDetected);
                    Mark(record, LaunchStage.JoinedServer);
                    if (record.PlaceId == 0 && session.PlaceId > 0)
                    {
                        record.PlaceId = session.PlaceId;
                        record.Place = PlaceName?.Invoke(session.PlaceId) ?? string.Empty;
                    }

                    Finish(record, LaunchResults.Joined, LaunchResults.Joined, string.Empty);
                    return;
                }
            }

            Finish(record, record.Pid > 0 ? LaunchResults.Started : LaunchResults.HandedOff, "No server joined within 3 min", string.Empty);
        }
        catch
        {
            Finish(record, record.LaunchResult == LaunchResults.Running ? LaunchResults.Started : record.LaunchResult, "Not observed", string.Empty);
        }
    }

    private static void Mark(LaunchRecord record, LaunchStage stage)
    {
        int ms = (int)Math.Max(0, Math.Min(int.MaxValue, (DateTime.UtcNow - record.StartedUtc).TotalMilliseconds));
        lock (Gate) record.StageMs.TryAdd(stage.ToString(), ms);
    }

    private static void Finish(LaunchRecord record, string result, string join, string reason)
    {
        lock (Gate)
        {
            record.LaunchResult = result;
            record.JoinResult = join;
            if (reason.Length > 0) record.FailureReason = reason;
            record.Finished = true;
            Live.Remove(record);
        }

        Publish(record);
    }

    private static void Publish(LaunchRecord record)
    {
        LaunchRecord copy;
        lock (Gate) copy = record.Copy();
        Latest = copy;
        LaunchHistoryStore.Save(copy);
        try
        {
            StageChanged?.Invoke(copy);
        }
        catch
        {
            // A listener's problem never breaks a launch.
        }
    }

    // ---------------------------------------------------------------------
    // Process facts (names, start times and parents only; no process memory is read)
    // ---------------------------------------------------------------------

    /// <summary>v3.0: the executable that actually ran (image path only), stored without the user's path.</summary>
    private static void NoteExecutable(LaunchRecord record, int pid)
    {
        try
        {
            string? path = IsolatedClientManager.TryGetImagePath(pid);
            if (string.IsNullOrEmpty(path)) return;
            record.ExeName = Path.GetFileName(path);
            record.ExeFolder = ClientKinds.PortableFolder(path);
            record.ClientKind = ClientKinds.Classify(path);
        }
        catch
        {
            // History never fails a launch.
        }
    }

    private static string? TryProcessName(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    private static bool ProcessAlive(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static bool HasWindow(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            p.Refresh();
            return p.MainWindowHandle != IntPtr.Zero;
        }
        catch
        {
            return false;
        }
    }

    private static HashSet<int> RunningClientPids()
    {
        var set = new HashSet<int>();
        foreach (Process p in RobloxProcessIdentity.GetGameProcesses())
        {
            set.Add(p.Id);
            p.Dispose();
        }

        return set;
    }

    /// <summary>A Roblox client that appeared after the hand-off: by parent (Roblox's launcher) first, else by start time.</summary>
    private static (int, string, string)? FindHandOffClient(HashSet<int> before, DateTime handOffUtc)
    {
        Dictionary<int, (int Parent, string Name)> table = ProcessParents();
        (int, string, string)? byTime = null;
        foreach (Process p in RobloxProcessIdentity.GetGameProcesses())
        {
            try
            {
                if (before.Contains(p.Id) || RobloxLauncher.LaunchedBy(p.Id) != null) continue;
                DateTime started = p.StartTime.ToUniversalTime();
                if (started < handOffUtc.AddSeconds(-5)) continue;
                if (table.TryGetValue(p.Id, out var entry) && table.TryGetValue(entry.Parent, out var parent) &&
                    parent.Name.StartsWith("RobloxPlayerLauncher", StringComparison.OrdinalIgnoreCase))
                {
                    return (p.Id, p.ProcessName, "Parent process RobloxPlayerLauncher.exe");
                }

                byTime ??= (p.Id, p.ProcessName, "Started within the hand-off window (" + (int)(started - handOffUtc).TotalSeconds + " s)");
            }
            catch
            {
                // Exited or not readable.
            }
            finally
            {
                p.Dispose();
            }
        }

        return byTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>pid → (parent pid, exe name) from Windows' process snapshot (names only).</summary>
    private static Dictionary<int, (int, string)> ProcessParents()
    {
        var table = new Dictionary<int, (int, string)>();
        IntPtr snapshot = CreateToolhelp32Snapshot(0x2 /* TH32CS_SNAPPROCESS */, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return table;
        try
        {
            var entry = new ProcessEntry32 { dwSize = (uint)Marshal.SizeOf<ProcessEntry32>() };
            if (!Process32FirstW(snapshot, ref entry)) return table;
            do
            {
                table[(int)entry.th32ProcessID] = ((int)entry.th32ParentProcessID, entry.szExeFile ?? string.Empty);
            }
            while (Process32NextW(snapshot, ref entry));
        }
        catch
        {
            // Partial table.
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return table;
    }
}
