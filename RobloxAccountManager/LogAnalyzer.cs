// === LogAnalyzer.cs | PART 1 OF 3: START ===
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RobloxAccountManager;

/// <summary>
/// v2.2: Why a Roblox client exited, read from the end of its log file.
/// </summary>
public sealed class DisconnectInfo
{
    // The Roblox error code as text (for example "277"), "VERSION" for an outdated client, or
    // empty when nothing was found. v2.8: also "277" for a RakNet/network drop without a code,
    // "267" for a server kick, "264" for the same account launched elsewhere, "429" / "529" /
    // "HTTP" for a Roblox service or HTTP error, and "DISCONNECT" when only a readable
    // disconnect line was found (Summary then holds that line). Empty still means a clean exit.
    public string ErrorCode { get; set; } = string.Empty;

    // Short text for the grid, the status bar and webhook alerts.
    public string Summary { get; set; } = "Clean Exit / Unknown";

    // True for error 268 or "Unexpected client behavior". Auto-Rejoin should pause this
    // account instead of rejoining again and again.
    public bool IsTaintOrSecurityBlock { get; set; } = false;

    // True when the client was too old for the server. Call RobloxLauncher.ReportVersionMismatch
    // and then RobloxLauncher.TryUpdateClientAsync before the next launch.
    public bool IsVersionMismatch { get; set; } = false;

    // The log file that was read. Empty when no matching log was found.
    public string LogFilePath { get; set; } = string.Empty;
}

/// <summary>
/// v2.2: Reads Roblox client logs in %localappdata%\Roblox\logs to find out why a client
/// disconnected. Only the last 8192 bytes of one file are read, with
/// FileShare.ReadWrite | FileShare.Delete, so it is fast and never blocks a running client
/// from writing, rotating or deleting its log. v2.4: PruneOldLogs deletes old .log files.
/// v2.7: TryDetectLiveDisconnect reads the logs of clients that are STILL running, so a silent
/// "Disconnected" popup is caught while RobloxPlayerBeta.exe keeps running.
/// v2.8: Classify recognizes more Roblox log patterns (RakNet/network drops, server kicks with
/// their kick message, the same account launched elsewhere, Roblox HTTP/throttling errors) and,
/// as a last resort, reports the readable text of the disconnect line itself, so a disconnect is
/// never shown as unknown. TryDetectHumanChallenge finds an in-client human verification
/// (captcha) challenge in a running client's log.
/// v2.8.1: TryDetectLiveDisconnect catches every in-client "Disconnected" / "Kicked" popup
/// marker in the newest ~16 KB of a running client's log (after the first 15 seconds of the
/// session, with no newer JoinGame line) and always reports a non-empty ErrorCode.
/// v2.8.2: Modern Roblox log names (..._Player_XXXXX_last.log) carry a random hex id, not the
/// Windows PID. Every lookup by process id (AnalyzeProcessExit, TryDetectLiveDisconnect,
/// TryDetectHumanChallenge, IsLogStaleSince) now falls back to the .log file created closest to
/// the session start, within 30 seconds, when no file name holds _{pid}_. IsLogStaleSince
/// reports a client whose log stopped growing (a client sitting on a "Disconnected" popup stops
/// writing to its log).
/// Never throws.
/// </summary>
public static class LogAnalyzer
{
    private const int TailBytes = 8192;

    // How far a log's creation time may be from the process start time in the fallback match.
    // v2.8.2: 30 seconds (was 20), in both directions.
    private static readonly TimeSpan MaxStartTimeDifference = TimeSpan.FromSeconds(30);

    // v2.8.2: A log whose name holds _{pid}_ only counts when it was created within this long of
    // the session start, so a log of an older session that had the same PID (or a hex id that
    // happens to read like the PID) is never used.
    private static readonly TimeSpan MaxPidMatchStartDifference = TimeSpan.FromMinutes(2);

    // v2.8.2: A log is only remembered for a session once the session is this old, so a log of
    // a neighbouring client is never cached before the session's own log exists.
    private static readonly TimeSpan LogCacheMinSessionAge = TimeSpan.FromSeconds(20);

    // v2.8.2: Remembered log paths per (process id, session start), so the 5-second watchdog
    // checks do not list the logs folder every time. Locked by LogCacheLock.
    private static readonly object LogCacheLock = new();
    private static readonly Dictionary<string, string> LogPathCache = new(StringComparer.Ordinal);
    private const int LogPathCacheMaxEntries = 256;

    // "Error Code: 277", "error code 267", "Disconnect reason: 279",
    // "Disconnection Notification. Reason: 277", "Sending disconnect with reason: 260".
    private static readonly Regex ErrorCodeRegex = new(
        @"(?:error\s*code|disconnect(?:ion)?[^\r\n]{0,40}?reason)\s*[:=]?\s*\(?(\d{3})\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex UnexpectedBehaviorRegex = new(
        @"unexpected\s+client\s+behavio(?:u)?r",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Narrow phrases only: the plain word "version" appears in almost every Roblox log line
    // (for example the version banner at the top), so matching it alone would flag every exit.
    private static readonly Regex VersionMismatchRegex = new(
        @"out\s*of\s*date|outdated\s+client|client\s+is\s+outdated|version\s+mismatch|" +
        @"incompatible\s+(?:client\s+)?version|(?:client\s+)?update\s+required|" +
        @"please\s+update\s+(?:roblox|your\s+client)|new\s+version\s+(?:is\s+)?(?:available|required)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex KickRegex = new(
        @"\bkick(?:ed)?\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // ---------- v2.8: Richer disconnect reasons ----------

    private const string NetworkDropSummary = "Connection Lost / Network Timeout (277)";
    private const string KickedSummary = "Kicked by Game Server (267)";
    private const string SameAccountSummary = "Same Account Launched Elsewhere (264)";
    private const string HttpErrorSummary = "Roblox Service / HTTP Error";

    // The longest kick message or disconnect line kept in a summary.
    private const int MaxReasonTextLength = 80;

    // RakNet / network drops without an error code.
    private static readonly Regex NetworkDropRegex = new(
        @"ID_DISCONNECTION_NOTIFICATION|ID_CONNECTION_LOST|connection\s+lost|lost\s+connection|" +
        @"disconnected\s+from\s+(?:the\s+)?server|connection\s+(?:timed?\s*out|timeout)|" +
        @"(?:raknet|replicator|server|network)[^\r\n]{0,80}?\b(?:timed\s+out|time\s*out)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Server kicks. The named group "msg" holds the text after the marker (it may be empty or
    // only a code, in which case "Kicked by Game Server (267)" is used).
    private static readonly Regex KickMessageRegex = new(
        @"(?:you\s+(?:were|have\s+been)\s+kicked(?:\s+from\s+(?:this|the)\s+(?:experience|game|server))?|" +
        @"sending\s+disconnect\s+with\s+reason|server\s+kick(?:ed)?(?:\s+message)?|kick\s+message)" +
        @"\s*[:=\-]?\s*(?<msg>[^\r\n]*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Duplicate session: the same account joined from another client or device.
    private static readonly Regex SameAccountRegex = new(
        @"same\s+account|logged\s+in\s+(?:from\s+)?(?:another|elsewhere|a\s+different)|" +
        @"(?:launched|joined)\s+(?:the\s+|this\s+)?(?:experience|game)\s+(?:from|on)\s+(?:a\s+)?(?:different|another)\s+device",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Roblox HTTP / throttling errors on a join, auth, ticket or teleport request (one line).
    // HTTP errors for assets and analytics are common in healthy sessions, so a line counts only
    // when it is about joining. The named group "code" holds 429 / 529 when the line has it.
    private static readonly Regex HttpErrorRegex = new(
        @"^(?=[^\r\n]*(?:httperror|http\s*(?:error|status)|status\s*code|too\s+many\s+requests|\b429\b|\b529\b))" +
        @"(?=[^\r\n]*(?:join|auth|ticket|teleport|placelauncher|game\s*server|matchmak))" +
        @"[^\r\n]*?(?:\b(?<code>429|529)\b[^\r\n]*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Compiled);

    // Any line that says the client disconnected, for the readable-line fallback.
    private static readonly Regex DisconnectLineRegex = new(
        @"^[^\r\n]*(?:client\s+disconnect|disconnect(?:ed|ion)?\b|connection\s+(?:lost|closed|failed))[^\r\n]*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Compiled);

    // The prefix of a Roblox log line: "2024-05-01T12:34:56.789Z,123.456,1a2b,6 " and any
    // "[FLog::Network]" style tags after it.
    private static readonly Regex LogLinePrefixRegex = new(
        @"^\s*\d{4}-\d{2}-\d{2}T[\d:.]+Z?,[^ \t]*\s*(?:\[[^\]]*\]\s*)*|^\s*(?:\[[^\]]*\]\s*)+",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // The timestamp at the start of a Roblox log line (UTC).
    private static readonly Regex LogLineTimestampRegex = new(
        @"^\s*(?<ts>\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?Z)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Dictionary<string, string> KnownCodes = new(StringComparer.Ordinal)
    {
        ["260"] = "Error 260 (Data Receive Problem)",
        ["262"] = "Error 262 (Data Send Problem)",
        ["264"] = SameAccountSummary,
        ["267"] = KickedSummary,
        ["268"] = "Error 268 (Client Taint/Security)",
        ["273"] = "Error 273 (Logged In Elsewhere)",
        ["277"] = NetworkDropSummary,
        ["279"] = "Error 279 (Failed To Connect)"
    };

    /// <summary>
    /// The Roblox logs folder: %localappdata%\Roblox\logs.
    /// </summary>
    public static string LogsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");

    /// <summary>
    /// Finds the log of the exited client and reads why it disconnected.
    /// The log is the .log file whose name contains _{processId}_ (if several do, because a
    /// PID was reused, the one created closest to processStartTimeUtc), otherwise the .log file
    /// created closest to processStartTimeUtc, within 30 seconds (v2.8.2: modern log names
    /// carry a random hex id instead of the PID, so this fallback is the usual match). Returns the default
    /// "Clean Exit / Unknown" result when no log is found or nothing matches.
    /// </summary>
    public static DisconnectInfo AnalyzeProcessExit(int processId, DateTime processStartTimeUtc)
    {
        var info = new DisconnectInfo();

        try
        {
            string? logPath = FindLogFile(processId, processStartTimeUtc);
            if (logPath == null)
            {
                return info;
            }

            info.LogFilePath = logPath;

            string tail = ReadTail(logPath);
            if (tail.Length == 0)
            {
                return info;
            }

            Classify(tail, info);
        }
        catch (Exception)
        {
            // Never let log parsing break the process monitor. Keep what was found so far.
        }

        return info;
    }

    // ---------- v2.7: Live disconnect detection ----------

    // At most this many of the most recently written logs are read per call.
    private const int LiveScanMaxFiles = 12;

    // v2.8.1: How much of each log TryDetectLiveDisconnect reads (the newest ~16 KB).
    private const int LiveTailBytes = 16 * 1024;

    // v2.8.1: Lines logged in the first 15 seconds of a session (loading, joining) are ignored.
    private static readonly TimeSpan LiveDisconnectSettleTime = TimeSpan.FromSeconds(15);

    // v2.8.1: Every in-client disconnect / kick marker that puts up the "Disconnected" or
    // "Kicked" popup: "Disconnected", "Connection lost", ID_DISCONNECTION_NOTIFICATION,
    // ID_CONNECTION_LOST, "Sending disconnect", "Player:Kick", "You were kicked", "Server Kick",
    // "Error code:" / "ErrorCode" (not followed by 0, which healthy HTTP lines log) and a
    // ClientReplicator or NetworkClient disconnect line. "Client Disconnect" and
    // "Disconnect reason" still count too.
    private static readonly Regex LiveDisconnectMarkerRegex = new(
        @"\bdisconnected\b|connection\s+lost|ID_DISCONNECTION_NOTIFICATION|ID_CONNECTION_LOST|" +
        @"sending\s+disconnect|player\s*:\s*kick|you\s+(?:were|have\s+been)\s+kicked|server\s+kick|" +
        @"error\s*code\s*:(?!\s*0\b)|\berrorcode\b(?!\s*[:=]?\s*0\b)|" +
        @"client\s+disconnect|disconnect(?:ion)?\s+reason|" +
        @"(?:clientreplicator|networkclient)[^\r\n]*disconnect|disconnect[^\r\n]*(?:clientreplicator|networkclient)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // v2.8.1: Markers that mean the server kicked the client (reported as "267").
    private static readonly Regex LiveKickMarkerRegex = new(
        @"player\s*:\s*kick|you\s+(?:were|have\s+been)\s+kicked|server\s+kick|\bkicked\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // v2.8.1: Markers that mean the connection dropped (reported as "277").
    private static readonly Regex LiveConnectionLostRegex = new(
        @"connection\s+lost|lost\s+connection|ID_CONNECTION_LOST|ID_DISCONNECTION_NOTIFICATION|" +
        @"connection\s+(?:timed?\s*out|timeout)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // v2.8.1: A (re)join of a game. A disconnect marker logged before the newest join is stale
    // (for example a teleport between places), so it is ignored.
    private static readonly Regex LiveJoinGameRegex = new(
        @"\bjoin\s*game\b|joingame",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// v2.7: Looks for a disconnect in the logs of clients that are still running. Scans the .log
    /// files in %localappdata%\Roblox\logs last written after sessionStartUtc (newest first, at
    /// most 12), opening each with FileShare.ReadWrite | FileShare.Delete so an open Roblox log
    /// never throws IOException.
    /// v2.8.1: Reads the newest ~16 KB of each log, line by line. Only lines logged at least 15
    /// seconds after sessionStartUtc count, and only when no newer JoinGame line follows them.
    /// Any of these markers is a disconnect: "Disconnected", "Connection lost",
    /// ID_DISCONNECTION_NOTIFICATION, ID_CONNECTION_LOST, "Sending disconnect", "Player:Kick",
    /// "You were kicked", "Server Kick", "Error code:", "ErrorCode", or a ClientReplicator or
    /// NetworkClient disconnect line. On a match, info is filled in from the lines after the
    /// newest join (error code, summary, taint and version flags, log path) and true is returned,
    /// so ProcessHelper can catch a "Disconnected" or "Kicked" popup while RobloxPlayerBeta.exe is
    /// still running. info.ErrorCode is never empty then: the code Classify found (for example
    /// "268" or "VERSION"), otherwise "267" for a kick, "277" for a lost connection, or
    /// "DISCONNECT". Returns false (with a default info) otherwise.
    /// With several clients running, every client's log written since sessionStartUtc is
    /// considered; use the overload with a process id to look only at one client's log.
    /// A sessionStartUtc of Kind Local is converted to UTC. Never throws.
    /// </summary>
    public static bool TryDetectLiveDisconnect(DateTime sessionStartUtc, out DisconnectInfo info)
    {
        return TryDetectLiveDisconnect(0, sessionStartUtc, out info);
    }

    // === LogAnalyzer.cs | PART 1 OF 3: END ===
    // === LogAnalyzer.cs | PART 2 OF 3: START ===
    /// <summary>
    /// v2.7: Same as TryDetectLiveDisconnect(sessionStartUtc, out info), but when processId is
    /// above 0 only that one client's log is read, so one client's disconnect is never reported
    /// for another.
    /// v2.8.2: That log is the .log file whose name contains _{processId}_ (older Roblox
    /// versions) or, when no name does (modern names such as ..._Player_A1B2C_last.log carry a
    /// random hex id), the .log file created closest to sessionStartUtc within 30 seconds
    /// (FindLogFile). Its tail is checked for any disconnect / kick line: "Disconnected",
    /// "Connection lost", "ErrorCode", "Error code", "Sending disconnect", "Player:Kick",
    /// ID_DISCONNECTION_NOTIFICATION or ID_CONNECTION_LOST (plus the other v2.8.1 markers).
    /// </summary>
    public static bool TryDetectLiveDisconnect(int processId, DateTime sessionStartUtc, out DisconnectInfo info)
    {
        info = new DisconnectInfo();

        try
        {
            string folder = LogsFolder;
            if (!Directory.Exists(folder))
            {
                return false;
            }

            DateTime startUtc = sessionStartUtc.Kind == DateTimeKind.Local
                ? sessionStartUtc.ToUniversalTime()
                : sessionStartUtc;

            // v2.8.2: one client's own log, found by PID in the name or by creation time.
            if (processId > 0)
            {
                string? ownLog = FindLogFile(processId, startUtc);
                if (ownLog == null)
                {
                    return false;
                }

                DateTime ownWritten = SafeLastWriteTimeUtc(new FileInfo(ownLog));
                if (ownWritten == DateTime.MinValue ||
                    (startUtc != DateTime.MinValue && ownWritten <= startUtc))
                {
                    // The client has written nothing yet in this session; it is still loading.
                    // (A lazily updated LastWriteTimeUtc only delays this, it never misses it.)
                    return false;
                }

                if (TryFindLiveDisconnectInLog(ownLog, startUtc, ownWritten, out DisconnectInfo ownFound))
                {
                    info = ownFound;
                    return true;
                }

                return false;
            }

            List<(FileInfo File, DateTime WrittenUtc)> candidates = new();

            foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles("*.log", SearchOption.TopDirectoryOnly))
            {
                if (!file.Extension.Equals(".log", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                DateTime written = SafeLastWriteTimeUtc(file);
                if (written == DateTime.MinValue || written <= startUtc)
                {
                    continue;
                }

                candidates.Add((file, written));
            }

            foreach (var candidate in candidates
                         .OrderByDescending(c => c.WrittenUtc)
                         .Take(LiveScanMaxFiles))
            {
                if (TryFindLiveDisconnectInLog(candidate.File.FullName, startUtc, candidate.WrittenUtc,
                        out DisconnectInfo found))
                {
                    info = found;
                    return true;
                }
            }
        }
        catch (Exception)
        {
            // Never let log parsing break the process monitor.
        }

        return false;
    }

    /// <summary>
    /// v2.8.1: Reads the newest ~16 KB of one log. True when a disconnect / kick marker was logged
    /// at least 15 seconds after startUtc with no JoinGame line after it; info then holds the
    /// classified reason with a non-empty ErrorCode. A line without a timestamp takes the
    /// timestamp of the line before it, or the file's last write time. Never throws.
    /// </summary>
    private static bool TryFindLiveDisconnectInLog(string path, DateTime startUtc, DateTime writtenUtc,
        out DisconnectInfo info)
    {
        info = new DisconnectInfo { LogFilePath = path };

        try
        {
            string tail = ReadTail(path, LiveTailBytes, out bool startsMidLine);
            if (tail.Length == 0)
            {
                return false;
            }

            string[] lines = tail.Split('\n');
            int first = startsMidLine && lines.Length > 1 ? 1 : 0;

            DateTime cutoffUtc = startUtc == DateTime.MinValue
                ? DateTime.MinValue
                : startUtc + LiveDisconnectSettleTime;

            DateTime? lastTimestamp = null;
            int segmentStart = -1;
            bool sawMarker = false;
            bool sawKick = false;
            bool sawConnectionLost = false;

            for (int i = first; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                if (line.Length == 0)
                {
                    continue;
                }

                if (TryParseLineTimestamp(line, out DateTime stamp))
                {
                    lastTimestamp = stamp;
                }

                DateTime lineUtc = lastTimestamp ?? writtenUtc;
                if (lineUtc < cutoffUtc)
                {
                    // Still loading: too early to count.
                    continue;
                }

                if (segmentStart < 0)
                {
                    segmentStart = i;
                }

                if (LiveJoinGameRegex.IsMatch(line))
                {
                    // A newer join: everything before it is stale.
                    sawMarker = false;
                    sawKick = false;
                    sawConnectionLost = false;
                    segmentStart = i + 1;
                    continue;
                }

                if (LiveDisconnectMarkerRegex.IsMatch(line))
                {
                    sawMarker = true;
                    sawKick |= LiveKickMarkerRegex.IsMatch(line);
                    sawConnectionLost |= LiveConnectionLostRegex.IsMatch(line);
                }
            }

            if (!sawMarker || segmentStart < 0 || segmentStart >= lines.Length)
            {
                return false;
            }

            string segment = string.Join("\n", lines, segmentStart, lines.Length - segmentStart);
            Classify(segment, info);

            bool generic = string.IsNullOrEmpty(info.ErrorCode) ||
                           string.Equals(info.ErrorCode, "DISCONNECT", StringComparison.Ordinal);

            if (generic && sawKick)
            {
                info.ErrorCode = "267";
                info.Summary = DescribeKick(segment);
            }
            else if (generic && sawConnectionLost)
            {
                info.ErrorCode = "277";
                info.Summary = NetworkDropSummary;
            }
            else if (string.IsNullOrEmpty(info.ErrorCode))
            {
                info.ErrorCode = "DISCONNECT";
                info.Summary = "Disconnected (Client Disconnect)";
            }

            return true;
        }
        catch (Exception)
        {
            info = new DisconnectInfo();
            return false;
        }
    }

    private static DateTime SafeLastWriteTimeUtc(FileInfo file)
    {
        try
        {
            file.Refresh();
            return file.Exists ? file.LastWriteTimeUtc : DateTime.MinValue;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    // ---------- v2.8.2: Stale log detection ----------

    // A running client gets this long after its session start before its log is watched.
    private static readonly TimeSpan StaleLogWarmup = TimeSpan.FromSeconds(45);

    // Smallest maxIdle IsLogStaleSince accepts (smaller values are raised to it).
    private static readonly TimeSpan MinStaleIdle = TimeSpan.FromSeconds(10);

    // v2.8.2: The length each watched log had when last seen, and when (UTC) it last changed.
    // Windows can update a log's LastWriteTimeUtc lazily while Roblox keeps the file open, so
    // the log's real length (read from an open handle) is tracked too. Locked by StaleLogLock.
    private static readonly object StaleLogLock = new();
    private static readonly Dictionary<string, (long Length, DateTime ChangedUtc, DateTime SeenUtc)> StaleLogState =
        new(StringComparer.OrdinalIgnoreCase);
    private const int StaleLogStateMaxEntries = 512;

    /// <summary>
    /// v2.8.2: True when the log matched to the session that started at sessionStartUtc (the
    /// .log file created closest to it, within 30 seconds) has not been written to for maxIdle,
    /// counted from sessionStartUtc + 45 seconds at the earliest. An in-game Roblox client keeps
    /// writing to its log, while a client sitting on a "Disconnected" popup stops.
    /// With several clients running, use the overload with a process id.
    /// Returns false when no log is found or it cannot be read (nothing is ever reported as
    /// stale on a guess). A sessionStartUtc of Kind Local is converted to UTC. Never throws.
    /// </summary>
    public static bool IsLogStaleSince(DateTime sessionStartUtc, TimeSpan maxIdle)
    {
        return IsLogStaleSince(0, sessionStartUtc, maxIdle);
    }

    /// <summary>
    /// v2.8.2: Same as IsLogStaleSince(sessionStartUtc, maxIdle), for one client's own log: the
    /// .log file whose name contains _{processId}_, otherwise the one created closest to
    /// sessionStartUtc within 30 seconds. The last activity is the latest of the log's
    /// LastWriteTimeUtc, the last time its length was seen to change (Windows may update the time
    /// stamp of an open file lazily), and sessionStartUtc + 45 seconds. Stale means no activity
    /// for maxIdle (at least 10 seconds). The first call for a log only starts watching its
    /// length, so a log is never reported stale on its first check. Never throws.
    /// </summary>
    public static bool IsLogStaleSince(int processId, DateTime sessionStartUtc, TimeSpan maxIdle)
    {
        try
        {
            if (sessionStartUtc == DateTime.MinValue)
            {
                return false;
            }

            DateTime startUtc = sessionStartUtc.Kind == DateTimeKind.Local
                ? sessionStartUtc.ToUniversalTime()
                : sessionStartUtc;

            if (maxIdle < MinStaleIdle)
            {
                maxIdle = MinStaleIdle;
            }

            DateTime nowUtc = DateTime.UtcNow;
            DateTime watchFromUtc = startUtc + StaleLogWarmup;

            if (nowUtc - watchFromUtc < maxIdle)
            {
                return false;
            }

            string? logPath = FindLogFile(processId, startUtc);
            if (logPath == null)
            {
                return false;
            }

            long length = SafeOpenLength(logPath);
            if (length < 0)
            {
                return false;
            }

            DateTime writtenUtc = SafeLastWriteTimeUtc(new FileInfo(logPath));
            DateTime changedUtc;

            lock (StaleLogLock)
            {
                if (StaleLogState.TryGetValue(logPath, out var seen) && seen.Length == length)
                {
                    changedUtc = seen.ChangedUtc;
                    StaleLogState[logPath] = (length, changedUtc, nowUtc);
                }
                else
                {
                    // First look, or it grew (or was rewritten): active right now.
                    changedUtc = nowUtc;
                    StaleLogState[logPath] = (length, nowUtc, nowUtc);
                }

                if (StaleLogState.Count > StaleLogStateMaxEntries)
                {
                    foreach (string old in StaleLogState
                                 .Where(e => nowUtc - e.Value.SeenUtc > TimeSpan.FromHours(1))
                                 .Select(e => e.Key)
                                 .ToList())
                    {
                        StaleLogState.Remove(old);
                    }
                }
            }

            DateTime lastActivityUtc = watchFromUtc;

            if (writtenUtc > lastActivityUtc)
            {
                lastActivityUtc = writtenUtc;
            }

            if (changedUtc > lastActivityUtc)
            {
                lastActivityUtc = changedUtc;
            }

            return nowUtc - lastActivityUtc >= maxIdle;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// v2.8.2: Returns the information to show the watchdog's reason for a client whose log went
    /// silent: ErrorCode "DISCONNECT" (the normal disconnect backoff) and the log path.
    /// </summary>
    public static DisconnectInfo CreateStaleLogDisconnect(int processId, DateTime sessionStartUtc, TimeSpan maxIdle)
    {
        var info = new DisconnectInfo
        {
            ErrorCode = "DISCONNECT",
            Summary = "Disconnected (log silent for " +
                      ((int)Math.Round(Math.Max(maxIdle.TotalSeconds, MinStaleIdle.TotalSeconds)))
                          .ToString(CultureInfo.InvariantCulture) +
                      " s, stuck on a popup)"
        };

        try
        {
            DateTime startUtc = sessionStartUtc.Kind == DateTimeKind.Local
                ? sessionStartUtc.ToUniversalTime()
                : sessionStartUtc;

            info.LogFilePath = FindLogFile(processId, startUtc) ?? string.Empty;
        }
        catch (Exception)
        {
            // The path is only informational.
        }

        return info;
    }

    // v2.8.2: The current length of a file from an open handle (accurate even while Roblox keeps
    // writing to it), or -1 when it cannot be opened.
    private static long SafeOpenLength(string path)
    {
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 1);

            return stream.Length;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                   ex is System.Security.SecurityException)
        {
            return -1;
        }
    }

    // ---------- v2.4: Pruning old logs ----------

    /// <summary>
    /// Deletes .log files in %localappdata%\Roblox\logs whose last write is more than
    /// maxAgeHours ago (48 by default; values below 1 are treated as 1). A file that is locked
    /// by a running Roblox client, read-only or already gone is skipped silently. Only the top
    /// folder is scanned. Returns the number of files deleted. Never throws.
    /// </summary>
    public static int PruneOldLogs(int maxAgeHours = 48)
    {
        int deleted = 0;

        try
        {
            string folder = LogsFolder;
            if (!Directory.Exists(folder))
            {
                return 0;
            }

            DateTime cutoffUtc = DateTime.UtcNow.AddHours(-Math.Max(1, maxAgeHours));

            foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles("*.log", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    // "*.log" also matches names like "x.logold" on Windows; keep only real .log files.
                    if (!file.Extension.Equals(".log", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    file.Refresh();
                    if (!file.Exists || file.LastWriteTimeUtc >= cutoffUtc)
                    {
                        continue;
                    }

                    File.Delete(file.FullName);
                    deleted++;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                           ex is System.Security.SecurityException)
                {
                    // Locked by an active client, read-only or removed meanwhile: skip it.
                }
            }
        }
        catch (Exception)
        {
            // The folder could not be listed: report what was deleted so far.
        }

        return deleted;
    }

    // === LogAnalyzer.cs | PART 2 OF 3: END ===
    // === LogAnalyzer.cs | PART 3 OF 3: START ===
    // ---------- Finding the log ----------

    /// <summary>
    /// The log of one client session. v2.8.2:
    /// 1. A .log file whose name contains _{processId}_ (older Roblox versions put the PID in the
    ///    name). If several do, the one created closest to processStartTimeUtc. When the start
    ///    time is known it must have been created within 2 minutes of it.
    /// 2. Otherwise (modern names such as ..._Player_A1B2C_last.log carry a random hex id) the
    ///    .log file created closest to processStartTimeUtc, within 30 seconds either way. Client
    ///    ("Player") logs are preferred over other logs in that window.
    /// A match found once the session is at least 20 seconds old is remembered for that
    /// (process id, start time), as long as the file still exists. Never throws.
    /// </summary>
    private static string? FindLogFile(int processId, DateTime processStartTimeUtc)
    {
        try
        {
            bool haveStartTime = processStartTimeUtc != DateTime.MinValue;
            DateTime startUtc = processStartTimeUtc.Kind == DateTimeKind.Local
                ? processStartTimeUtc.ToUniversalTime()
                : processStartTimeUtc;

            string cacheKey = processId.ToString(CultureInfo.InvariantCulture) + "|" +
                              startUtc.Ticks.ToString(CultureInfo.InvariantCulture);

            if (haveStartTime)
            {
                lock (LogCacheLock)
                {
                    if (LogPathCache.TryGetValue(cacheKey, out string? cached))
                    {
                        if (File.Exists(cached))
                        {
                            return cached;
                        }

                        LogPathCache.Remove(cacheKey);
                    }
                }
            }

            string? found = FindLogFileUncached(processId, startUtc, haveStartTime);

            if (found != null && haveStartTime && DateTime.UtcNow - startUtc >= LogCacheMinSessionAge)
            {
                lock (LogCacheLock)
                {
                    if (LogPathCache.Count >= LogPathCacheMaxEntries)
                    {
                        LogPathCache.Clear();
                    }

                    LogPathCache[cacheKey] = found;
                }
            }

            return found;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? FindLogFileUncached(int processId, DateTime startUtc, bool haveStartTime)
    {
        string folder = LogsFolder;
        if (!Directory.Exists(folder))
        {
            return null;
        }

        List<FileInfo> logs;
        try
        {
            logs = new DirectoryInfo(folder)
                .EnumerateFiles("*.log", SearchOption.TopDirectoryOnly)
                .Where(f => f.Extension.Equals(".log", StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                   ex is System.Security.SecurityException)
        {
            return null;
        }

        if (logs.Count == 0)
        {
            return null;
        }

        // 1. Name contains _{pid}_.
        if (processId > 0)
        {
            string pidToken = "_" + processId.ToString(CultureInfo.InvariantCulture) + "_";

            List<FileInfo> byPid = logs
                .Where(f => f.Name.Contains(pidToken, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (haveStartTime)
            {
                byPid = byPid
                    .Where(f => AbsDifference(SafeCreationTimeUtc(f), startUtc) <= MaxPidMatchStartDifference)
                    .ToList();
            }

            if (byPid.Count == 1)
            {
                return byPid[0].FullName;
            }

            if (byPid.Count > 1)
            {
                FileInfo best = haveStartTime
                    ? byPid.OrderBy(f => AbsDifference(SafeCreationTimeUtc(f), startUtc)).First()
                    : byPid.OrderByDescending(SafeCreationTimeUtc).First();
                return best.FullName;
            }
        }

        // 2. Created closest to the process start time, within 30 seconds either way.
        if (!haveStartTime)
        {
            return null;
        }

        FileInfo? closest = null;
        TimeSpan closestDifference = TimeSpan.MaxValue;
        bool closestIsPlayer = false;

        foreach (FileInfo file in logs)
        {
            DateTime created = SafeCreationTimeUtc(file);
            if (created == DateTime.MinValue)
            {
                continue;
            }

            TimeSpan difference = AbsDifference(created, startUtc);
            if (difference > MaxStartTimeDifference)
            {
                continue;
            }

            bool isPlayer = file.Name.Contains("Player", StringComparison.OrdinalIgnoreCase);

            // A client ("Player") log always wins over another kind of log in the window.
            bool better = closest == null ||
                          (isPlayer && !closestIsPlayer) ||
                          (isPlayer == closestIsPlayer && difference < closestDifference);

            if (better)
            {
                closest = file;
                closestDifference = difference;
                closestIsPlayer = isPlayer;
            }
        }

        return closest?.FullName;
    }

    private static DateTime SafeCreationTimeUtc(FileInfo file)
    {
        try
        {
            file.Refresh();
            return file.Exists ? file.CreationTimeUtc : DateTime.MinValue;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    private static TimeSpan AbsDifference(DateTime a, DateTime b)
    {
        if (a == DateTime.MinValue || b == DateTime.MinValue)
        {
            return TimeSpan.MaxValue;
        }

        return a >= b ? a - b : b - a;
    }

    // ---------- Reading the tail ----------

    /// <summary>
    /// The last 8192 bytes of the file as text. Opened read-only with
    /// FileShare.ReadWrite | FileShare.Delete so the client can keep writing to it.
    /// Returns an empty string if the file cannot be read.
    /// </summary>
    private static string ReadTail(string path)
    {
        return ReadTail(path, TailBytes, out _);
    }

    /// <summary>
    /// v2.8: The last maxBytes bytes of the file as text, opened the same safe way.
    /// startsMidLine is true when the tail does not start at the beginning of the file, so its
    /// first line may be cut off. Returns an empty string if the file cannot be read.
    /// </summary>
    private static string ReadTail(string path, int maxBytes, out bool startsMidLine)
    {
        startsMidLine = false;

        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 4096,
                FileOptions.SequentialScan);

            long length = stream.Length;
            if (length <= 0)
            {
                return string.Empty;
            }

            long start = Math.Max(0, length - Math.Max(1, maxBytes));
            startsMidLine = start > 0;
            stream.Seek(start, SeekOrigin.Begin);

            int toRead = (int)(length - start);
            byte[] buffer = new byte[toRead];
            int total = 0;

            while (total < toRead)
            {
                int read = stream.Read(buffer, total, toRead - total);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            // A cut in the middle of a UTF-8 character only garbles that one character.
            return Encoding.UTF8.GetString(buffer, 0, total);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                   ex is System.Security.SecurityException)
        {
            return string.Empty;
        }
    }

    // ---------- Classifying ----------

    /// <summary>
    /// Order of precedence: taint/security (268 or "Unexpected client behavior") first, then a
    /// version mismatch, then the LAST error code in the tail (the most recent one; 267 keeps the
    /// kick message when there is one). v2.8: without a code, then the same account launched
    /// elsewhere (264), a server kick (its message, or "Kicked by Game Server (267)"), a
    /// RakNet/network drop ("Connection Lost / Network Timeout (277)"), a Roblox HTTP or
    /// throttling error on a join request ("Roblox Service / HTTP Error"), and finally the
    /// readable text of the last disconnect line. A tail with none of these keeps the default
    /// "Clean Exit / Unknown" (the client was closed normally).
    /// </summary>
    private static void Classify(string tail, DisconnectInfo info)
    {
        string? lastCode = null;
        bool saw268 = false;

        foreach (Match match in ErrorCodeRegex.Matches(tail))
        {
            string code = match.Groups[1].Value;
            lastCode = code;

            if (code == "268")
            {
                saw268 = true;
            }
        }

        bool sawUnexpectedBehavior = UnexpectedBehaviorRegex.IsMatch(tail);
        bool sawVersionMismatch = VersionMismatchRegex.IsMatch(tail);

        if (saw268 || sawUnexpectedBehavior)
        {
            info.IsTaintOrSecurityBlock = true;
            info.ErrorCode = "268";
            info.Summary = KnownCodes["268"];
            info.IsVersionMismatch = sawVersionMismatch;
            return;
        }

        if (sawVersionMismatch)
        {
            info.IsVersionMismatch = true;
            info.ErrorCode = "VERSION";
            info.Summary = "Version Mismatch (Update Required)";
            return;
        }

        if (lastCode != null)
        {
            info.ErrorCode = lastCode;

            if (lastCode == "267")
            {
                info.Summary = DescribeKick(tail);
                return;
            }

            info.Summary = KnownCodes.TryGetValue(lastCode, out string? known)
                ? known
                : $"Error {lastCode} (Disconnected)";
            return;
        }

        // v2.8: no error code in the tail.
        if (SameAccountRegex.IsMatch(tail))
        {
            info.ErrorCode = "264";
            info.Summary = SameAccountSummary;
            return;
        }

        if (KickMessageRegex.IsMatch(tail) || KickRegex.IsMatch(tail))
        {
            info.ErrorCode = "267";
            info.Summary = DescribeKick(tail);
            return;
        }

        if (NetworkDropRegex.IsMatch(tail))
        {
            info.ErrorCode = "277";
            info.Summary = NetworkDropSummary;
            return;
        }

        Match? http = LastMatch(HttpErrorRegex, tail);
        if (http != null)
        {
            string httpCode = http.Groups["code"].Success ? http.Groups["code"].Value : string.Empty;
            info.ErrorCode = httpCode.Length > 0 ? httpCode : "HTTP";
            info.Summary = HttpErrorSummary;
            return;
        }

        Match? line = LastMatch(DisconnectLineRegex, tail);
        if (line != null)
        {
            string text = CleanLogText(line.Value);

            if (text.Length > 0)
            {
                info.ErrorCode = "DISCONNECT";
                info.Summary = "Disconnected: " + text;
            }
        }
    }

    /// <summary>
    /// v2.8: "Kicked: {message} (267)" with the last readable kick message in the tail, or
    /// "Kicked by Game Server (267)" when there is none (or it is only a code).
    /// </summary>
    private static string DescribeKick(string tail)
    {
        string? message = null;

        foreach (Match match in KickMessageRegex.Matches(tail))
        {
            string text = CleanLogText(match.Groups["msg"].Value);

            // A bare code or a few symbols is not a message.
            if (text.Length >= 3 && text.Any(char.IsLetter))
            {
                message = text;
            }
        }

        return message == null ? KickedSummary : $"Kicked: {message} (267)";
    }

    /// <summary>
    /// v2.8: The readable part of a log line: no timestamp, no "[FLog::...]" tags, no quotes or
    /// trailing punctuation, single spaces, at most 80 characters.
    /// </summary>
    private static string CleanLogText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string cleaned = LogLinePrefixRegex.Replace(text, string.Empty);
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
        cleaned = cleaned.Trim('"', '\'', ' ', '.', ',', ':', ';', '-', '|');

        if (cleaned.Length > MaxReasonTextLength)
        {
            cleaned = cleaned.Substring(0, MaxReasonTextLength - 3).TrimEnd() + "...";
        }

        return cleaned;
    }

    // The last match of a regex in the text, or null.
    private static Match? LastMatch(Regex regex, string text)
    {
        Match? last = null;

        foreach (Match match in regex.Matches(text))
        {
            last = match;
        }

        return last;
    }

    // ---------- v2.8: In-client human verification (captcha) ----------

    /// <summary>
    /// The reason TryDetectHumanChallenge returns.
    /// </summary>
    public const string HumanChallengeReason = "Human Verification Challenge";

    // How much of the log TryDetectHumanChallenge reads.
    private const int ChallengeTailBytes = 12 * 1024;

    // A challenge line counts only when it was logged this recently.
    private static readonly TimeSpan ChallengeMaxAge = TimeSpan.FromSeconds(45);

    // Challenge / verification markers. "WebView" alone is used by Roblox for many in-game
    // pages, so it only counts on a line that also mentions a challenge or verification.
    private static readonly Regex HumanChallengeRegex = new(
        @"confirm\s+(?:that\s+)?you(?:'|’)?re\s+(?:a\s+)?human|confirm\s+you\s+are\s+(?:a\s+)?human|" +
        @"hold\s+(?:the\s+)?button|arkose|rblx-challenge|captcha|securityverification|" +
        @"webview[^\r\n]*(?:challenge|verif|captcha|security|human)|" +
        @"(?:challenge|verif|captcha|security|human)[^\r\n]*webview",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // A challenge that was finished, or a successful join after it.
    private static readonly Regex ChallengeClearedRegex = new(
        @"challenge\s+(?:completed|complete|succeeded|success|passed|solved)|" +
        @"verification\s+(?:completed|complete|succeeded|success|passed)|joingame|join\s*game\s+(?:success|complete)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// v2.8: True when the log of the running client pid shows an in-client human verification
    /// challenge ("confirm you're human", "hold button", Arkose, rblx-challenge, captcha,
    /// SecurityVerification, or a verification WebView) logged within the last 45 seconds and
    /// after sessionStartUtc, with no "Challenge completed" or JoinGame line after it.
    /// challengeReason is then "Human Verification Challenge", so ProcessHelper can bring the
    /// window up to a usable size in front for the user to solve it.
    /// The log is the .log file whose name contains _{pid}_ (otherwise the one created closest
    /// to sessionStartUtc, within 30 seconds; v2.8.2), last written after sessionStartUtc. Only its newest ~12 KB are read,
    /// opened with FileShare.ReadWrite | FileShare.Delete, so the running client is never
    /// blocked. A line without a timestamp takes the timestamp of the line before it, or the
    /// file's last write time. A sessionStartUtc of Kind Local is converted to UTC.
    /// Returns false (challengeReason empty) when nothing is found. Never throws.
    /// </summary>
    public static bool TryDetectHumanChallenge(int pid, DateTime sessionStartUtc, out string challengeReason)
    {
        challengeReason = string.Empty;

        try
        {
            if (pid <= 0)
            {
                return false;
            }

            DateTime startUtc = sessionStartUtc.Kind == DateTimeKind.Local
                ? sessionStartUtc.ToUniversalTime()
                : sessionStartUtc;

            string? logPath = FindLogFile(pid, startUtc);
            if (logPath == null)
            {
                return false;
            }

            DateTime writtenUtc = SafeLastWriteTimeUtc(new FileInfo(logPath));
            if (writtenUtc == DateTime.MinValue || (startUtc != DateTime.MinValue && writtenUtc <= startUtc))
            {
                return false;
            }

            DateTime nowUtc = DateTime.UtcNow;

            // Nothing written in the last 45 seconds means no recent challenge line either.
            if (nowUtc - writtenUtc > ChallengeMaxAge)
            {
                return false;
            }

            string tail = ReadTail(logPath, ChallengeTailBytes, out bool startsMidLine);
            if (tail.Length == 0)
            {
                return false;
            }

            string[] lines = tail.Split('\n');
            int first = startsMidLine && lines.Length > 1 ? 1 : 0;

            DateTime? lastTimestamp = null;
            DateTime? challengeAtUtc = null;

            for (int i = first; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0)
                {
                    continue;
                }

                if (TryParseLineTimestamp(line, out DateTime stamp))
                {
                    lastTimestamp = stamp;
                }

                if (HumanChallengeRegex.IsMatch(line))
                {
                    challengeAtUtc = lastTimestamp ?? writtenUtc;
                }
                else if (challengeAtUtc != null && ChallengeClearedRegex.IsMatch(line))
                {
                    // Solved, or the client joined the game after it.
                    challengeAtUtc = null;
                }
            }

            if (challengeAtUtc == null)
            {
                return false;
            }

            DateTime at = challengeAtUtc.Value;

            if (at < startUtc || nowUtc - at > ChallengeMaxAge)
            {
                return false;
            }

            challengeReason = HumanChallengeReason;
            return true;
        }
        catch (Exception)
        {
            // Never let log parsing break the process monitor.
            challengeReason = string.Empty;
            return false;
        }
    }

    // The UTC timestamp at the start of a Roblox log line.
    private static bool TryParseLineTimestamp(string line, out DateTime utc)
    {
        utc = DateTime.MinValue;

        Match match = LogLineTimestampRegex.Match(line);
        if (!match.Success)
        {
            return false;
        }

        return DateTime.TryParse(
            match.Groups["ts"].Value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
            out utc);
    }
    // === LogAnalyzer.cs | PART 3 OF 3: END ===
    // === LogAnalyzer.cs | PART 4 (Phase 3 server sessions): START ===

    // ---------- Phase 3: server session (PlaceId, JobId, server IP) ----------
    //
    // Read-only and separate from everything above: it has its own per-file state and reads the
    // log forward from where the previous call stopped, opened with
    // FileShare.ReadWrite | FileShare.Delete. It never touches the stale-log state, the
    // disconnect classification or the human-challenge check.

    // "[FLog::Output] ! Joining game '<jobId>' place <placeId> at <ip>"
    private static readonly Regex SessionJoiningRegex = new(
        @"Joining game '(?<job>[0-9a-fA-F\-]{32,40})' place (?<place>\d+) at (?<ip>\d{1,3}(?:\.\d{1,3}){3})",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // "[FLog::Network] UDMUX Address = 128.116.x.x, Port = 1234 | RCC Server Address = 10.x.x.x, Port = 5678"
    private static readonly Regex SessionUdmuxRegex = new(
        @"UDMUX Address = (?<udmux>\d{1,3}(?:\.\d{1,3}){3}),\s*Port = (?<port>\d{1,5})\s*\|\s*RCC Server Address = (?<rcc>\d{1,3}(?:\.\d{1,3}){3})",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // "[FLog::Network] serverId: 10.x.x.x|1234" (the client is in the server).
    private static readonly Regex SessionJoinedRegex = new(
        @"serverId:\s*(?<ip>\d{1,3}(?:\.\d{1,3}){3})\|\d+",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Left the server (disconnect, kick or the start of a teleport).
    private static readonly Regex SessionLeftRegex = new(
        @"Time to disconnect replication data|Disconnection Notification|initiateTeleport|Client:Disconnect",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // The most read from one log in one call (a fresh multi-MB log is caught up over a few calls).
    private const int SessionReadMaxBytes = 4 * 1024 * 1024;
    private const int SessionStateMaxEntries = 64;

    private static readonly object SessionLock = new();
    private static readonly Dictionary<string, SessionLogState> SessionStates = new(StringComparer.OrdinalIgnoreCase);

    private sealed class SessionLogState
    {
        public long Offset;
        public string Remainder = string.Empty;
        public DateTime? LastTimestampUtc;
        public LogServerSession Session = new();
    }

    /// <summary>
    /// Phase 3: the server the running client pid is in, from its own log (found the same way as
    /// TryDetectHumanChallenge). session.HasServer is false until a "Joining game" line was
    /// logged; InGame is false after a disconnect or while a teleport is under way. Never throws.
    /// </summary>
    public static bool TryReadServerSession(int pid, DateTime sessionStartUtc, out LogServerSession session)
    {
        DataAccessLog.Note("roblox-logs"); // v3.0 Data Access Viewer
        session = new LogServerSession();

        try
        {
            if (pid <= 0)
            {
                return false;
            }

            DateTime startUtc = sessionStartUtc.Kind == DateTimeKind.Local
                ? sessionStartUtc.ToUniversalTime()
                : sessionStartUtc;

            string? logPath = FindLogFile(pid, startUtc);
            if (logPath == null)
            {
                return false;
            }

            lock (SessionLock)
            {
                if (!SessionStates.TryGetValue(logPath, out SessionLogState? state))
                {
                    if (SessionStates.Count >= SessionStateMaxEntries)
                    {
                        foreach (string stale in SessionStates.Keys.Where(k => !File.Exists(k)).ToList())
                        {
                            SessionStates.Remove(stale);
                        }

                        if (SessionStates.Count >= SessionStateMaxEntries)
                        {
                            SessionStates.Clear();
                        }
                    }

                    state = new SessionLogState();
                    SessionStates[logPath] = state;
                }

                ReadSessionLines(logPath, state);

                session = state.Session.Clone();
                session.LogFilePath = logPath;
                return session.HasServer;
            }
        }
        catch (Exception)
        {
            session = new LogServerSession();
            return false;
        }
    }

    private static void ReadSessionLines(string path, SessionLogState state)
    {
        string text;

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, bufferSize: 64 * 1024, FileOptions.SequentialScan);

            long length = stream.Length;
            if (length < state.Offset)
            {
                // A new file under the same name: start over.
                state.Offset = 0;
                state.Remainder = string.Empty;
                state.Session = new LogServerSession();
            }

            if (length == state.Offset)
            {
                return;
            }

            int toRead = (int)Math.Min(SessionReadMaxBytes, length - state.Offset);
            stream.Seek(state.Offset, SeekOrigin.Begin);

            byte[] buffer = new byte[toRead];
            int total = 0;
            while (total < toRead)
            {
                int read = stream.Read(buffer, total, toRead - total);
                if (read == 0) break;
                total += read;
            }

            // Stop at the last complete line so a UTF-8 character or line is never split.
            int lastNewline = Array.LastIndexOf(buffer, (byte)'\n', Math.Max(0, total - 1));
            if (lastNewline < 0)
            {
                if (total < SessionReadMaxBytes) return; // Wait for the line to finish.
                lastNewline = total - 1;
            }

            int used = lastNewline + 1;
            state.Offset += used;
            text = state.Remainder + Encoding.UTF8.GetString(buffer, 0, used);
            state.Remainder = string.Empty;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                   ex is System.Security.SecurityException)
        {
            return;
        }

        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;

            if (TryParseLineTimestamp(line, out DateTime stamp))
            {
                state.LastTimestampUtc = stamp;
            }

            DateTime at = state.LastTimestampUtc ?? DateTime.UtcNow;
            LogServerSession s = state.Session;

            Match joining = SessionJoiningRegex.Match(line);
            if (joining.Success)
            {
                // A new server (first join or a teleport): forget the previous one.
                state.Session = new LogServerSession
                {
                    JobId = joining.Groups["job"].Value,
                    PlaceId = long.TryParse(joining.Groups["place"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long place) ? place : 0,
                    RccIp = joining.Groups["ip"].Value,
                    ServerIp = joining.Groups["ip"].Value,
                    JoiningAtUtc = at,
                    ConnectedAtUtc = at,
                    InGame = false
                };
                continue;
            }

            if (!s.HasServer) continue;

            Match udmux = SessionUdmuxRegex.Match(line);
            if (udmux.Success)
            {
                s.UdmuxIp = udmux.Groups["udmux"].Value;
                s.ServerIp = s.UdmuxIp;
                s.UdmuxPort = int.TryParse(udmux.Groups["port"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int port) ? port : 0; // v2.0: live ping
                s.RccIp = udmux.Groups["rcc"].Value;
                continue;
            }

            if (SessionJoinedRegex.IsMatch(line))
            {
                s.InGame = true;
                s.ConnectedAtUtc = at;
                continue;
            }

            if (s.InGame && SessionLeftRegex.IsMatch(line))
            {
                s.InGame = false;
                s.LeftAtUtc = at;
            }
        }
    }
}

/// <summary>Phase 3: the server a client is in, as read from its log by LogAnalyzer.</summary>
public sealed class LogServerSession
{
    public long PlaceId { get; set; }
    public string JobId { get; set; } = string.Empty;

    /// <summary>The public game server address: the UDMUX address when logged, else the join address.</summary>
    public string ServerIp { get; set; } = string.Empty;

    public string UdmuxIp { get; set; } = string.Empty;

    /// <summary>v2.0: the UDMUX port (0 when not logged), for the live TCP ping.</summary>
    public int UdmuxPort { get; set; }

    public string RccIp { get; set; } = string.Empty;
    public DateTime JoiningAtUtc { get; set; }
    public DateTime ConnectedAtUtc { get; set; }
    public DateTime? LeftAtUtc { get; set; }
    public bool InGame { get; set; }
    public string LogFilePath { get; set; } = string.Empty;

    public bool HasServer => PlaceId > 0 && JobId.Length > 0;

    public LogServerSession Clone() => (LogServerSession)MemberwiseClone();
}
// === LogAnalyzer.cs | PART 4 (Phase 3 server sessions): END ===
