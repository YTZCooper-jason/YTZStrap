// === PART 1 OF 3: START ===
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RobloxAccountManager;

/// <summary>
/// Thrown when Roblox rejects a cookie or does not hand back the expected ticket headers.
/// v2.3: no longer sealed, so CookieQuarantinedException can derive from it and every existing
/// "catch InvalidCookieException" / IsFatalLaunchError check still covers a quarantined cookie.
/// </summary>
public class InvalidCookieException : Exception
{
    public InvalidCookieException(string message) : base(message) { }
}

/// <summary>
/// v2.3: Thrown when a cookie is in RobloxLauncher's quarantine (it got a 401 or a 403
/// captcha/challenge). Raised locally, without contacting Roblox. Fatal: retrying cannot help
/// until RobloxLauncher.ClearQuarantine is called for the cookie.
/// </summary>
public sealed class CookieQuarantinedException : InvalidCookieException
{
    public string Reason { get; }

    public CookieQuarantinedException(string reason)
        : base("This account's cookie is quarantined: " + reason + "\n\n" +
               "No request was sent to Roblox. Refresh the cookie (or log in again in a browser), " +
               "then clear the quarantine before launching this account again.")
    {
        Reason = reason;
    }
}

/// <summary>
/// v2.3: Thrown while the global web-API cooldown is active (Roblox answered 429 or sent a
/// rblx-challenge-type header). Derives from HttpRequestException so existing callers treat it as
/// a temporary network problem (never as an expired cookie) and retry later.
/// </summary>
public sealed class RobloxRateLimitedException : HttpRequestException
{
    public TimeSpan Remaining { get; }

    public RobloxRateLimitedException(string message, TimeSpan remaining) : base(message)
    {
        Remaining = remaining;
    }
}

/// <summary>
/// Talks to Roblox: CSRF challenge, authentication ticket, cookie health check, private
/// server link parsing, and starting the client. EVERY launch (Main, Alt, Single, Public,
/// Private, JobId, FollowUser) goes through the one helper LaunchClientAsync, which runs
/// RobloxPlayerBeta.exe directly. The roblox-player: URI exists only inside that helper and is
/// used only when no usable RobloxPlayerBeta.exe is found on the PC. Also switches the
/// graphics profile in GlobalBasicSettings_13.xml between alt and main. This class never shows UI.
/// v2.2: Before every client start, InputCoordinator.NotifyClientLaunching pauses background
/// Anti-AFK and macros so the new window can take focus. TryUpdateClientAsync is the only other
/// place that uses a roblox-player: URI, and only to let Roblox's bootstrapper install an update.
/// v2.3 (Anti-Flag Safety): every roblox.com web request sends consistent Windows Chrome headers,
/// goes through one app-wide web gate (one request at a time, 2.5 to 4.5 s randomized gap), stops
/// for 5 minutes app-wide after a 429 or a challenge, and quarantines a cookie after a 401 or a
/// non-CSRF 403 so it is never sent to Roblox again until cleared.
/// v2.6.1 (Guaranteed Windowed Boot): StartClient calls EnsureWindowedBoot right before every
/// client start, so GlobalBasicSettings_13.xml always says Fullscreen = false when Roblox reads
/// it, even for launches that did not switch the graphics profile first. A missing file is
/// created with just that entry. ClientAppSettings.json is still never created or changed.
/// </summary>
public static partial class RobloxLauncher
{
    // Pause between accounts in batch launches, so Roblox's auth API is not rate-limited.
    // v2.3: 6 seconds, matching the new AppSettings.LaunchDelaySeconds default.
    public const int LaunchDelayMilliseconds = 6000;

    private const string TicketUrl = "https://auth.roblox.com/v1/authentication-ticket";
    private const string AuthenticatedUserUrl = "https://users.roblox.com/v1/users/authenticated";
    private const string PlaceLauncherBase = "https://www.roblox.com/Game/PlaceLauncher.ashx";

    // Appended to every PlaceLauncher URL so all launch types share the same trailing parameter.
    private const string PlaceLauncherTrailer = "&isPlayTogetherGame=false";

    private const string GlobalSettingsFileName = "GlobalBasicSettings_13.xml";
    private const string PlayerExeName = "RobloxPlayerBeta.exe";
    private const string AppSettingsFileName = "AppSettings.xml";

    /// <summary>
    /// How the last launch started the client: "RobloxPlayerBeta.exe (path)" or
    /// "roblox-player: URI (RobloxPlayerBeta.exe not found)". For diagnostics in the status bar.
    /// </summary>
    public static string LastLaunchMethod { get; private set; } = string.Empty;

    /// <summary>
    /// v2.9 Launch Method Selection (LaunchMethods.Enhanced, PlayerBeta or Standard). Set by Form1
    /// from StrapSettings.LaunchMethod. Enhanced (the default) keeps the launch of every earlier
    /// version; PlayerBeta starts the stock RobloxPlayerBeta.exe directly (the v2.8 "Standard");
    /// Standard hands a roblox-player: link to Roblox's own launcher.
    /// </summary>
    public static string Method
    {
        get => _method;
        set => _method = LaunchMethods.Parse(value);
    }

    private static string _method = LaunchMethods.Enhanced;

    /// <summary>
    /// v3.0 RobloxPlayerBeta Launch Mode: false = Compatibility Mode (the default: the client is
    /// never branded, tuned, trimmed or timer-boosted), true = Compatibility + Tuning (tuned as
    /// usual, still never branded). Set by Form1 and the bootstrapper from StrapSettings.
    /// </summary>
    public static bool PlayerBetaTuning { get; set; }

    /// <summary>v2.8 compatibility: true when the method starts Roblox's own (stock) client.</summary>
    public static bool StandardLaunch => LaunchMethods.UsesStockClient(_method);

    public const string PlayerExeFileName = PlayerExeName;
    public const string PlayerLauncherExeName = "RobloxPlayerLauncher.exe";

    // v2.9: which method started which client (this process only), for Detected Launch Method.
    private static readonly object LaunchNotesGate = new();
    private static readonly Dictionary<int, string> LaunchedPids = new();

    /// <summary>v2.9: when the last Standard Roblox Launch handed a link to Roblox's launcher (its pid is Roblox's).</summary>
    public static DateTime LastStandardHandOffUtc { get; private set; } = DateTime.MinValue;

    /// <summary>v2.9: raised after a client was started (or handed to Roblox's launcher), with the method.</summary>
    public static event Action<string>? ClientStarted;

    /// <summary>v2.9: records which method started a client (pid null: handed to Roblox's launcher).</summary>
    public static void NoteLaunch(string method, int? pid)
    {
        lock (LaunchNotesGate)
        {
            if (pid is int id) LaunchedPids[id] = LaunchMethods.Parse(method);
            else LastStandardHandOffUtc = DateTime.UtcNow;
            if (LaunchedPids.Count > 256) LaunchedPids.Clear();
        }

        // v3.0 RobloxPlayerBeta Launch Mode: the stock client keeps Roblox's identity (title, icon)
        // and, in Compatibility Mode, is left exactly as Roblox started it. Shared with the app when
        // the bootstrapper (browser link) starts it.
        if (pid is int stockPid && LaunchMethods.IsPlayerBeta(method))
        {
            try
            {
                ProcessTuner.MarkStockClient(stockPid, PlayerBetaTuning);
            }
            catch
            {
                // Never fails a launch.
            }
        }

        // v3.0 Launch History / Live Launch Monitor: every start and hand-off is recorded.
        try
        {
            LaunchMonitor.Started(method, pid, CurrentLaunch?.PlaceId ?? 0);
        }
        catch
        {
            // History never fails a launch.
        }

        try
        {
            ClientStarted?.Invoke(LaunchMethods.Parse(method));
        }
        catch
        {
            // A listener's problem never fails a launch.
        }
    }

    /// <summary>
    /// v3.0 Standard Launch tracking: the client Roblox's launcher started for a hand-off (found by
    /// LaunchMonitor by parent process and start time) is recorded as that launch's, so Detected
    /// Launch Method, the Compatibility verification and Solo Strap protection see it.
    /// </summary>
    public static void AttributeHandOff(int pid, string method)
    {
        lock (LaunchNotesGate)
        {
            LaunchedPids[pid] = LaunchMethods.Parse(method);
        }

        try
        {
            if (SoloMainLaunches) ProcessTuner.ProtectMainPid(pid, "Solo Standard launch");
        }
        catch
        {
            // Protection is best effort.
        }

        try
        {
            HandOffAttributed?.Invoke(pid);
        }
        catch
        {
            // A listener's problem never fails a launch.
        }
    }

    /// <summary>v3.0: raised when a Standard hand-off was linked to its client (pid).</summary>
    public static event Action<int>? HandOffAttributed;

    /// <summary>v2.9: the method that started this pid in this session, or null.</summary>
    public static string? LaunchedBy(int pid)
    {
        lock (LaunchNotesGate) return LaunchedPids.TryGetValue(pid, out string? m) ? m : null;
    }

    /// <summary>
    /// v2.6.1: What EnsureWindowedBoot reported for the most recent client start.
    /// </summary>
    public static string LastWindowedBootNote { get; private set; } = string.Empty;

    // ---------- v2.2: client update ----------

    // Only one update check at a time. Normal launches also take it for the moment the client
    // process starts (see LaunchClientAsync), so a launch never starts a half-installed client
    // and the update cleanup never closes a client that a normal launch just started.
    private static readonly SemaphoreSlim UpdateLock = new(1, 1);

    // 1 after ReportVersionMismatch, back to 0 once an update attempt has run.
    private static int _versionMismatchFlag;

    // v1.1: 1 while TryUpdateClientAsync is waiting for Roblox's installer.
    private static int _clientUpdateInProgress;

    /// <summary>
    /// v1.1: true while the client update check runs. Its ClientLaunching notifications only pause
    /// background input; disk hooks that prepare a client's files (the Roblox UI tint) skip them,
    /// because Roblox's installer is still writing the new version folder.
    /// </summary>
    public static bool ClientUpdateInProgress => Volatile.Read(ref _clientUpdateInProgress) == 1;

    private const int UpdatePollIntervalMs = 2000;
    private const int UpdateTimeoutSeconds = 90;

    // Pause for background input during an update check. Renewed on every poll, so it ends
    // shortly after the check finishes.
    private const int UpdateInputPauseSeconds = 15;

    // Processes that the update check may have started and that are closed afterwards. Only
    // PIDs that were not running before the check are touched.
    private static readonly string[] UpdateProcessNames =
    {
        "RobloxPlayerBeta",
        "RobloxPlayerLauncher",
        "RobloxPlayerInstaller"
    };

    /// <summary>
    /// What the last TryUpdateClientAsync call did, for the status bar.
    /// </summary>
    public static string LastUpdateMessage { get; private set; } = string.Empty;

    /// <summary>
    /// True while an update check is running.
    /// </summary>
    public static bool IsUpdatingClient => UpdateLock.CurrentCount == 0;

    /// <summary>
    /// True when a version mismatch was reported and no update attempt has run since.
    /// </summary>
    public static bool IsVersionMismatchReported => Volatile.Read(ref _versionMismatchFlag) == 1;

    /// <summary>
    /// Call when LogAnalyzer reports IsVersionMismatch for an exited client. The next
    /// TryUpdateClientAsync call will then run the update even though an exe exists.
    /// </summary>
    public static void ReportVersionMismatch()
    {
        Interlocked.Exchange(ref _versionMismatchFlag, 1);
    }

    // UseCookies = false so the Cookie header is controlled manually per request.
    private static readonly HttpClient Http = new(NetworkActivityHandler.Wrap(new HttpClientHandler { UseCookies = false }, TrustCatalog.FeatureLaunch)) // v3.0: Network Activity
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    // ---------- v2.3: browser-consistent headers ----------

    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
        "Chrome/131.0.0.0 Safari/537.36";

    private const string BrowserAccept = "application/json, text/plain, */*";
    private const string RobloxOrigin = "https://www.roblox.com";
    private const string RobloxReferer = "https://www.roblox.com/";

    /// <summary>
    /// Puts the same Windows Chrome header set on every roblox.com request. referer defaults to
    /// the Roblox home page; the ticket request passes the game or profile page instead, which is
    /// what a browser sends from that page.
    /// </summary>
    private static void ApplyBrowserHeaders(HttpRequestMessage request, string? referer = null)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        request.Headers.TryAddWithoutValidation("Accept", BrowserAccept);
        request.Headers.TryAddWithoutValidation("Origin", RobloxOrigin);
        request.Headers.TryAddWithoutValidation("Referer",
            string.IsNullOrWhiteSpace(referer) ? RobloxReferer : referer);
    }

    // ---------- v2.3: global web API rate limiter with jitter ----------

    // One Roblox web operation at a time, app-wide (batch launches, rejoins, rolling restarts and
    // cookie checks all share it).
    private static readonly SemaphoreSlim WebGate = new(1, 1);

    private const int MinWebGapMilliseconds = 2500;
    private const int MaxWebGapMilliseconds = 4500;

    // UTC ticks before which the next web request may not start. Only changed while WebGate is held.
    private static long _nextWebSlotTicks;

    private static TimeSpan NextWebGap()
    {
        return TimeSpan.FromMilliseconds(
            Random.Shared.Next(MinWebGapMilliseconds, MaxWebGapMilliseconds + 1));
    }

    /// <summary>
    /// Waits for the next free Roblox web slot: at most one request at a time across the whole app,
    /// with a randomized 2.5 to 4.5 second gap after the previous one. Use it before any roblox.com
    /// request made outside this class (for example the server browser). Throws
    /// RobloxRateLimitedException while the global cooldown is active, and
    /// OperationCanceledException when ct is cancelled.
    /// </summary>
    public static async Task WaitForWebSlotAsync(CancellationToken ct = default)
    {
        ThrowIfGlobalCooldown();

        await WebGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await WaitForSpacingAsync(ct).ConfigureAwait(false);

            // An outside caller sends its request after this returns, so the gap counts from now.
            Interlocked.Exchange(ref _nextWebSlotTicks, (DateTime.UtcNow + NextWebGap()).Ticks);
        }
        finally
        {
            WebGate.Release();
        }
    }

    /// <summary>
    /// Waits out the remaining gap, then re-checks the cooldown (it may have started meanwhile).
    /// Call only while holding WebGate.
    /// </summary>
    private static async Task WaitForSpacingAsync(CancellationToken ct)
    {
        TimeSpan wait = new DateTime(Interlocked.Read(ref _nextWebSlotTicks), DateTimeKind.Utc) - DateTime.UtcNow;
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, ct).ConfigureAwait(false);
        }

        ThrowIfGlobalCooldown();
    }

    /// <summary>
    /// Runs one Roblox web operation (one request, or the two halves of a CSRF handshake) while
    /// holding the web gate, so no other request can overlap it. The next request may start 2.5 to
    /// 4.5 seconds after this one FINISHES.
    /// </summary>
    private static async Task<T> RunWebOperationAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        ThrowIfGlobalCooldown();

        await WebGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await WaitForSpacingAsync(ct).ConfigureAwait(false);
            return await operation().ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Exchange(ref _nextWebSlotTicks, (DateTime.UtcNow + NextWebGap()).Ticks);
            WebGate.Release();
        }
    }

    // ---------- v2.3: global panic cooldown (429 / challenge) ----------

    private static readonly TimeSpan GlobalCooldownDuration = TimeSpan.FromMinutes(5);

    // UTC ticks until which every Roblox web request is refused locally. 0 = no cooldown.
    private static long _globalCooldownUntilTicks;

    /// <summary>
    /// True while the 5-minute app-wide pause after a 429 or a Roblox challenge is running. No
    /// account should launch, rejoin or check its cookie while this is true.
    /// </summary>
    public static bool IsGlobalCooldownActive => GlobalCooldownRemaining > TimeSpan.Zero;

    /// <summary>
    /// Time left on the global cooldown, or TimeSpan.Zero when none is active.
    /// </summary>
    public static TimeSpan GlobalCooldownRemaining
    {
        get
        {
            long until = Interlocked.Read(ref _globalCooldownUntilTicks);
            if (until == 0) return TimeSpan.Zero;

            TimeSpan left = new DateTime(until, DateTimeKind.Utc) - DateTime.UtcNow;
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>
    /// Why the last global cooldown started (for the status bar). Empty if none has started.
    /// </summary>
    public static string LastCooldownReason { get; private set; } = string.Empty;

    /// <summary>
    /// Starts (or extends, never shortens) the 5-minute app-wide web pause.
    /// </summary>
    private static void ActivateGlobalCooldown(string reason)
    {
        long until = (DateTime.UtcNow + GlobalCooldownDuration).Ticks;

        while (true)
        {
            long current = Interlocked.Read(ref _globalCooldownUntilTicks);
            if (current >= until) break;
            if (Interlocked.CompareExchange(ref _globalCooldownUntilTicks, until, current) == current) break;
        }

        LastCooldownReason = reason;
    }

    private static void ThrowIfGlobalCooldown()
    {
        TimeSpan left = GlobalCooldownRemaining;
        if (left > TimeSpan.Zero)
        {
            throw new RobloxRateLimitedException(
                "Roblox web requests are paused for safety (" +
                (LastCooldownReason.Length > 0 ? LastCooldownReason : "rate limit") +
                $"). Try again in {FormatRemaining(left)}.",
                left);
        }
    }

    private static string FormatRemaining(TimeSpan left)
    {
        return left.TotalMinutes >= 1
            ? $"{(int)left.TotalMinutes} min {left.Seconds:D2} s"
            : $"{Math.Max(1, (int)Math.Ceiling(left.TotalSeconds))} s";
    }

    private static bool HasChallengeHeader(HttpResponseMessage response)
    {
        return response.Headers.Contains("rblx-challenge-type");
    }

    /// <summary>
    /// Checks every Roblox response for an IP-level rate limit or challenge. On HTTP 429 or a
    /// rblx-challenge-type header it starts the global cooldown and throws
    /// RobloxRateLimitedException. A 403 that carries a challenge also quarantines the cookie
    /// that triggered it (that cookie is being asked for a captcha).
    /// </summary>
    private static void ThrowIfPanicResponse(HttpResponseMessage response, string cookie, string endpoint)
    {
        bool tooMany = response.StatusCode == HttpStatusCode.TooManyRequests;
        bool challenge = HasChallengeHeader(response);

        if (!tooMany && !challenge) return;

        string reason = tooMany
            ? $"HTTP 429 Too Many Requests from {endpoint}"
            : $"captcha/challenge from {endpoint}";

        ActivateGlobalCooldown(reason);

        if (challenge && response.StatusCode == HttpStatusCode.Forbidden)
        {
            QuarantineCookie(cookie, $"403 captcha/challenge from {endpoint}");
        }

        throw new RobloxRateLimitedException(
            $"Roblox answered with a {(tooMany ? "rate limit (429)" : "captcha/challenge")}. " +
            "All Roblox web requests are paused for 5 minutes so no other account launches or " +
            "rejoins during the spike.",
            GlobalCooldownDuration);
    }

    // ---------- v2.3: per-cookie quarantine circuit breaker ----------

    // Key: SHA-256 of the trimmed cookie (so the raw cookie is not kept in yet another place in
    // memory). Value: why it was quarantined.
    private static readonly ConcurrentDictionary<string, string> QuarantinedCookies =
        new(StringComparer.Ordinal);

    private static string CookieKey(string cookie)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes((cookie ?? string.Empty).Trim()));
        return Convert.ToHexString(hash);
    }

    private static void QuarantineCookie(string cookie, string reason)
    {
        if (string.IsNullOrWhiteSpace(cookie)) return;

        QuarantinedCookies[CookieKey(cookie)] =
            reason + " at " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

        // v2.6: a quarantined cookie must never reuse its old CSRF token.
        RemoveCachedCsrfToken(cookie);
    }

    // ---------- v2.6: per-cookie x-csrf-token cache ----------

    /// <summary>
    /// v2.6: How long a CSRF token from Roblox is reused for the same cookie.
    /// </summary>
    private static readonly TimeSpan CsrfTokenLifetime = TimeSpan.FromMinutes(10);

    // Key: CookieKey (SHA-256 of the trimmed cookie), so the raw cookie is not stored here.
    // Value: the last valid x-csrf-token for that cookie and the UTC time it stops being reused.
    private static readonly ConcurrentDictionary<string, (string Token, DateTime ExpiresUtc)> CsrfTokenCache =
        new(StringComparer.Ordinal);

    /// <summary>
    /// v2.6: The cached x-csrf-token for this cookie, or null when there is none or it is older
    /// than 10 minutes (an expired entry is removed).
    /// </summary>
    private static string? TryGetCachedCsrfToken(string cookie)
    {
        if (string.IsNullOrWhiteSpace(cookie)) return null;

        string key = CookieKey(cookie);

        if (CsrfTokenCache.TryGetValue(key, out var entry))
        {
            if (entry.ExpiresUtc > DateTime.UtcNow && !string.IsNullOrEmpty(entry.Token))
            {
                return entry.Token;
            }

            // Only remove the exact stale entry, so a fresh token stored meanwhile survives.
            CsrfTokenCache.TryRemove(new KeyValuePair<string, (string Token, DateTime ExpiresUtc)>(key, entry));
        }

        return null;
    }

    /// <summary>
    /// v2.6: Remembers a fresh x-csrf-token from Roblox for this cookie for 10 minutes.
    /// </summary>
    private static void CacheCsrfToken(string cookie, string? token)
    {
        if (string.IsNullOrWhiteSpace(cookie) || string.IsNullOrEmpty(token)) return;

        CsrfTokenCache[CookieKey(cookie)] = (token, DateTime.UtcNow.Add(CsrfTokenLifetime));
    }

    /// <summary>
    /// v2.6: Forgets the cached x-csrf-token for this cookie.
    /// </summary>
    private static void RemoveCachedCsrfToken(string cookie)
    {
        if (string.IsNullOrWhiteSpace(cookie)) return;
        CsrfTokenCache.TryRemove(CookieKey(cookie), out _);
    }

    /// <summary>
    /// v2.6: Clears every cached x-csrf-token (for example after a global cooldown).
    /// </summary>
    public static void ClearCsrfTokenCache()
    {
        CsrfTokenCache.Clear();
    }

    /// <summary>
    /// v2.6: Number of cookies with a cached x-csrf-token (expired entries included until they
    /// are next looked up).
    /// </summary>
    public static int CachedCsrfTokenCount => CsrfTokenCache.Count;

    /// <summary>
    /// True when this cookie got a 401 or a non-CSRF 403 and has not been cleared since. Purely
    /// local: never contacts Roblox.
    /// </summary>
    public static bool IsCookieQuarantined(string cookie)
    {
        return !string.IsNullOrWhiteSpace(cookie) && QuarantinedCookies.ContainsKey(CookieKey(cookie));
    }

    /// <summary>
    /// The reason a cookie was quarantined, or null when it is not quarantined.
    /// </summary>
    public static string? GetQuarantineReason(string cookie)
    {
        if (string.IsNullOrWhiteSpace(cookie)) return null;
        return QuarantinedCookies.TryGetValue(CookieKey(cookie), out string? reason) ? reason : null;
    }

    /// <summary>
    /// Lets a quarantined cookie talk to Roblox again (for example after the user refreshed it or
    /// solved the captcha in a browser).
    /// </summary>
    public static void ClearQuarantine(string cookie)
    {
        if (string.IsNullOrWhiteSpace(cookie)) return;
        QuarantinedCookies.TryRemove(CookieKey(cookie), out _);
    }

    /// <summary>
    /// Clears every quarantined cookie.
    /// </summary>
    public static void ClearAllQuarantines()
    {
        QuarantinedCookies.Clear();
    }

    /// <summary>
    /// Number of cookies currently quarantined.
    /// </summary>
    public static int QuarantinedCookieCount => QuarantinedCookies.Count;

    private static void ThrowIfQuarantined(string cookie)
    {
        string? reason = GetQuarantineReason(cookie);
        if (reason != null)
        {
            throw new CookieQuarantinedException(reason);
        }
    }

    /// <summary>
    /// A 403 is a CSRF challenge only when Roblox hands back an x-csrf-token header with it.
    /// </summary>
    private static bool IsCsrfChallenge(HttpResponseMessage response, out string? csrfToken)
    {
        csrfToken = null;

        if (response.StatusCode == HttpStatusCode.Forbidden &&
            response.Headers.TryGetValues("x-csrf-token", out var values))
        {
            csrfToken = values.FirstOrDefault();
            return !string.IsNullOrEmpty(csrfToken);
        }

        return false;
    }

    // ---------- Private server link parsing ----------
    private static readonly Regex LinkCodeParamRegex = new(
        "(?:privateServerLinkCode|linkCode)=([^&#\\s]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex RawCodeRegex = new(
        "^[A-Za-z0-9_\\-]+$",
        RegexOptions.CultureInvariant);

    // ---------- GlobalBasicSettings_13.xml ----------
    private static readonly Regex QualityLevelRegex = new(
        "(<token\\s+name=\"SavedQualityLevel\"\\s*>)[^<]*(</token>)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex MasterVolumeRegex = new(
        "(<float\\s+name=\"MasterVolume\"\\s*>)[^<]*(</float>)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // v2.5: <bool name="Fullscreen">...</bool>, forced to false so clients boot windowed.
    private static readonly Regex FullscreenRegex = new(
        "(<bool\\s+name=\"Fullscreen\"\\s*>)[^<]*(</bool>)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // v2.6: <float name="MouseSensitivity">...</float>, varied slightly per launch so the
    // clients do not all report identical settings.
    private static readonly Regex MouseSensitivityRegex = new(
        "(<float\\s+name=\"MouseSensitivity\"\\s*>)[^<]*(</float>)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// v2.6: Range for the per-launch MouseSensitivity value.
    /// </summary>
    private const double MinMouseSensitivity = 0.85;
    private const double MaxMouseSensitivity = 1.15;

    // v2.5: The first <Properties> tag, where a missing Fullscreen entry is added.
    private static readonly Regex PropertiesOpenRegex = new(
        "<Properties\\s*>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // v2.6.1: Attempts and pause for writing GlobalBasicSettings_13.xml while a running client
    // briefly holds it open.
    private const int GlobalSettingsWriteAttempts = 3;
    private const int GlobalSettingsWriteRetryMs = 100;

    /// <summary>
    /// Accepts a full private server link containing privateServerLinkCode=... (or
    /// linkCode=...), or just the raw link code. Returns the bare link code.
    /// </summary>
    public static bool TryParsePrivateServerCode(string input, out string? code, out string error)
    {
        code = null;
        error = string.Empty;

        input = (input ?? string.Empty).Trim();

        if (input.Length == 0)
        {
            error = "Paste a private server link or the raw link code into the Private Server box.";
            return false;
        }

        string candidate;
        Match match = LinkCodeParamRegex.Match(input);

        if (match.Success)
        {
            candidate = Uri.UnescapeDataString(match.Groups[1].Value).Trim();
        }
        else if (input.Contains("://") || input.Contains('/') || input.Contains('?'))
        {
            if (input.Contains("share?code=", StringComparison.OrdinalIgnoreCase) ||
                input.Contains("/share", StringComparison.OrdinalIgnoreCase))
            {
                error =
                    "This looks like a newer \"share\" link, which hides the link code.\n\n" +
                    "Open it in your browser, wait for the game page to load, then copy the address " +
                    "bar URL. It will contain privateServerLinkCode=... . Paste that instead.";
            }
            else
            {
                error =
                    "No link code was found in that link.\n\n" +
                    "Paste a link containing privateServerLinkCode=... , or paste just the raw link code.";
            }

            return false;
        }
        else
        {
            candidate = input;
        }

        if (candidate.Length == 0 || !RawCodeRegex.IsMatch(candidate))
        {
            error = "The link code contains unexpected characters. " +
                    "It should only be letters, numbers, dashes or underscores.";
            return false;
        }

        code = candidate;
        return true;
    }
    // ---------- Input validation for JobId and Follow User launches ----------

    /// <summary>
    /// Checks a server JobId (a GUID such as 3f2b8c1e-5a4d-4e7a-9c1b-0d2e6f7a8b9c) and returns it
    /// in lower-case canonical form.
    /// </summary>
    public static bool TryParseJobId(string input, out string jobId, out string error)
    {
        jobId = string.Empty;
        error = string.Empty;

        string text = (input ?? string.Empty).Trim();

        if (text.Length == 0)
        {
            error = "Enter a server JobId.";
            return false;
        }

        if (!Guid.TryParse(text, out Guid guid))
        {
            error = "A JobId looks like 3f2b8c1e-5a4d-4e7a-9c1b-0d2e6f7a8b9c (a GUID).";
            return false;
        }

        jobId = guid.ToString("D", CultureInfo.InvariantCulture);
        return true;
    }

    // === PART 1 OF 3: END ===
    // === PART 2 OF 3: START ===
    /// <summary>
    /// Checks a numeric Roblox user id.
    /// </summary>
    public static bool TryParseUserId(string input, out long userId, out string error)
    {
        error = string.Empty;

        string text = (input ?? string.Empty).Trim();

        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out userId) || userId <= 0)
        {
            userId = 0;
            error = "Enter a valid numeric Roblox user id.";
            return false;
        }

        return true;
    }

    private static bool TryParsePlaceId(string input, out long placeId, out string error)
    {
        error = string.Empty;

        string text = (input ?? string.Empty).Trim();

        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out placeId) || placeId <= 0)
        {
            placeId = 0;
            error = "Enter a valid numeric PlaceId.";
            return false;
        }

        return true;
    }

    // ---------- Alt / Main graphics profile ----------

    /// <summary>
    /// Switches the graphics profile in %localappdata%\Roblox\GlobalBasicSettings_13.xml. This is
    /// the only file touched; ClientAppSettings.json is never created or changed.
    /// isAlt = true:  SavedQualityLevel = 1 and MasterVolume = 0 (low graphics, muted).
    /// isAlt = false: SavedQualityLevel = 0 (Automatic) so the Main account gets full graphics;
    ///                MasterVolume is left as it is.
    /// v2.5: For both, Fullscreen = false, so every client boots windowed and never triggers an
    /// exclusive-fullscreen black-screen flash during multi-account launches. If the file has no
    /// Fullscreen entry, one is added right after its first Properties tag.
    /// v2.6: For both, MouseSensitivity (when the file has that entry) gets a fresh random value
    /// between 0.85 and 1.15, written as invariant 0.00, so the clients do not all report
    /// identical XML settings. A missing MouseSensitivity entry is left missing.
    /// v2.6.1: Fullscreen = false is now guaranteed. A missing file is created with only that
    /// entry (Roblox fills in the rest), a file without a Properties tag gets a UserGameSettings
    /// block with it, a read-only file is written and set read-only again, and a write that
    /// collides with a running client is retried. StartClient also calls EnsureWindowedBoot right
    /// before every client start, in case Roblox rewrote the file in between.
    /// Roblox reads this file when a client starts, so call it BEFORE launching the account it is
    /// meant for, and wait for that client to finish loading before switching the profile again
    /// (all clients share the one file). Roblox can also rewrite the file while it runs or when
    /// a client exits, so the quality and volume values are not guaranteed to stick.
    /// Never throws. Returns a short description of what happened, for the status bar.
    /// </summary>
    public static string SetAltGraphicsProfile(bool isAlt)
    {
        try
        {
            string path = GetGlobalSettingsPath();

            if (!File.Exists(path))
            {
                string created = CreateWindowedGlobalSettings(path);
                return (isAlt ? "Alt graphics profile: " : "Main graphics profile: ") + created;
            }

            string xml = File.ReadAllText(path, Encoding.UTF8);
            string updated = xml;

            int quality = isAlt ? 1 : 0;

            bool qualityFound = QualityLevelRegex.IsMatch(updated);
            if (qualityFound)
            {
                updated = QualityLevelRegex.Replace(updated, "${1}" + quality + "${2}");
            }

            bool volumeFound = true;
            if (isAlt)
            {
                volumeFound = MasterVolumeRegex.IsMatch(updated);
                if (volumeFound)
                {
                    updated = MasterVolumeRegex.Replace(updated, "${1}0${2}");
                }
            }

            // v2.5 / v2.6.1: Always windowed (alt and main), to avoid the fullscreen black-screen
            // flash and the display mode switch.
            updated = ForceWindowedXml(updated, out string fullscreenNote);

            // v2.6: Fingerprint variance. A slightly different mouse sensitivity per launch.
            string? sensitivityNote = null;
            if (MouseSensitivityRegex.IsMatch(updated))
            {
                double sensitivity = MinMouseSensitivity +
                    Random.Shared.NextDouble() * (MaxMouseSensitivity - MinMouseSensitivity);
                string sensitivityText = Math.Round(sensitivity, 2, MidpointRounding.AwayFromZero)
                    .ToString("0.00", CultureInfo.InvariantCulture);

                updated = MouseSensitivityRegex.Replace(updated, "${1}" + sensitivityText + "${2}");
                sensitivityNote = "MouseSensitivity = " + sensitivityText;
            }

            if (!string.Equals(xml, updated, StringComparison.Ordinal))
            {
                WriteGlobalSettings(path, updated);
            }

            var notes = new List<string>
            {
                qualityFound
                    ? $"SavedQualityLevel = {quality}"
                    : "SavedQualityLevel entry not found"
            };

            if (isAlt)
            {
                notes.Add(volumeFound ? "MasterVolume = 0" : "MasterVolume entry not found");
            }

            notes.Add(fullscreenNote);

            if (sensitivityNote != null)
            {
                notes.Add(sensitivityNote);
            }

            return (isAlt ? "Alt graphics profile: " : "Main graphics profile: ") + string.Join(", ", notes) + ".";
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return "Could not edit " + GlobalSettingsFileName + ": " + ex.Message;
        }
        catch (Exception ex)
        {
            return "Graphics profile failed: " + ex.Message;
        }
    }

    /// <summary>
    /// v2.6.1: Makes sure GlobalBasicSettings_13.xml says Fullscreen = false and changes nothing
    /// else (no quality, volume or sensitivity change), creating the file when it is missing.
    /// StartClient calls it right before every client start, so Windows never switches to an
    /// exclusive-fullscreen / MPO display mode when a client launches or is clicked.
    /// Never throws. Returns a short description of what happened.
    /// </summary>
    public static string EnsureWindowedBoot()
    {
        try
        {
            string path = GetGlobalSettingsPath();

            if (!File.Exists(path))
            {
                return CreateWindowedGlobalSettings(path);
            }

            string xml = File.ReadAllText(path, Encoding.UTF8);
            string updated = ForceWindowedXml(xml, out string note);

            if (!string.Equals(xml, updated, StringComparison.Ordinal))
            {
                WriteGlobalSettings(path, updated);
            }

            return note + ".";
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return "Could not edit " + GlobalSettingsFileName + ": " + ex.Message;
        }
        catch (Exception ex)
        {
            return "Windowed boot check failed: " + ex.Message;
        }
    }

    /// <summary>
    /// %localappdata%\Roblox\GlobalBasicSettings_13.xml.
    /// </summary>
    private static string GetGlobalSettingsPath()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Roblox", GlobalSettingsFileName);
    }

    /// <summary>
    /// v2.6.1: Returns the XML with every Fullscreen entry set to false. A missing entry is
    /// added right after the first Properties tag; with no Properties tag at all, a
    /// UserGameSettings item holding the entry is added before the closing roblox tag.
    /// </summary>
    private static string ForceWindowedXml(string xml, out string note)
    {
        if (FullscreenRegex.IsMatch(xml))
        {
            note = "Fullscreen = false";
            return FullscreenRegex.Replace(xml, "${1}false${2}");
        }

        Match properties = PropertiesOpenRegex.Match(xml);
        if (properties.Success)
        {
            note = "Fullscreen = false (added)";
            int insertAt = properties.Index + properties.Length;
            return xml.Insert(insertAt, "\n\t\t\t<bool name=\"Fullscreen\">false</bool>");
        }

        int rootClose = xml.LastIndexOf("</roblox>", StringComparison.OrdinalIgnoreCase);
        if (rootClose >= 0)
        {
            note = "Fullscreen = false (settings block added)";
            return xml.Insert(rootClose, BuildUserGameSettingsItem());
        }

        note = "Fullscreen entry could not be added (unrecognized file format)";
        return xml;
    }

    /// <summary>
    /// v2.6.1: Creates a minimal GlobalBasicSettings_13.xml that only says Fullscreen = false.
    /// Roblox adds every other setting with its defaults the first time a client starts.
    /// </summary>
    private static string CreateWindowedGlobalSettings(string path)
    {
        string? folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        string xml =
            "<roblox xmlns:xmime=\"http://www.w3.org/2005/05/xmlmime\" " +
            "xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" " +
            "xsi:noNamespaceSchemaLocation=\"http://www.roblox.com/roblox.xsd\" version=\"4\">\n" +
            "\t<External>null</External>\n" +
            "\t<External>nil</External>" +
            BuildUserGameSettingsItem() +
            "</roblox>\n";

        WriteGlobalSettings(path, xml);
        return GlobalSettingsFileName + " created with Fullscreen = false.";
    }

    /// <summary>
    /// A UserGameSettings item whose only property is Fullscreen = false.
    /// </summary>
    private static string BuildUserGameSettingsItem()
    {
        string referent = "RBX" + Guid.NewGuid().ToString("N").ToUpperInvariant();

        return "\n\t<Item class=\"UserGameSettings\" referent=\"" + referent + "\">\n" +
               "\t\t<Properties>\n" +
               "\t\t\t<bool name=\"Fullscreen\">false</bool>\n" +
               "\t\t</Properties>\n" +
               "\t</Item>\n";
    }

    /// <summary>
    /// v2.6.1: Writes GlobalBasicSettings_13.xml as UTF-8 without a BOM. A read-only file is made
    /// writable for the write and set read-only again afterwards. A sharing violation (a running
    /// client has the file open for a moment) is retried up to 3 times, 100 ms apart; the last
    /// failure is thrown to the caller.
    /// </summary>
    private static void WriteGlobalSettings(string path, string xml)
    {
        for (int attempt = 1; ; attempt++)
        {
            bool restoreReadOnly = false;

            try
            {
                if (File.Exists(path))
                {
                    FileAttributes attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.ReadOnly) != 0)
                    {
                        File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                        restoreReadOnly = true;
                    }
                }

                File.WriteAllText(path, xml, new UTF8Encoding(false));
                return;
            }
            catch (IOException) when (attempt < GlobalSettingsWriteAttempts)
            {
                Thread.Sleep(GlobalSettingsWriteRetryMs);
            }
            finally
            {
                if (restoreReadOnly)
                {
                    try
                    {
                        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
                    }
                    catch (Exception)
                    {
                        // The file stays writable; nothing else depends on it.
                    }
                }
            }
        }
    }

    // ---------- Cookie health check ----------

    /// <summary>
    /// Checks whether a decrypted .ROBLOSECURITY cookie is still valid by asking Roblox who it
    /// belongs to (GET users.roblox.com/v1/users/authenticated).
    /// Returns (true, username) on HTTP 200, using the "name" field of the JSON response.
    /// Returns (false, "EXPIRED") on HTTP 401 or 403, or when the cookie is blank.
    /// Any other outcome (server error, rate limit, no network, unreadable response) throws
    /// HttpRequestException or TaskCanceledException instead of guessing, so a temporary
    /// problem is never reported as an expired cookie.
    /// v2.3: this is the cookie validation call. A quarantined cookie returns (false, "EXPIRED")
    /// at once, without any request. A 401 or a non-CSRF 403 quarantines the cookie. The request
    /// goes through the web gate, and a 429 or challenge starts the global cooldown and throws
    /// RobloxRateLimitedException (an HttpRequestException, so it is never read as expired).
    /// </summary>
    public static async Task<(bool isValid, string username)> CheckCookieHealthAsync(
        string decryptedCookie, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(decryptedCookie))
        {
            return (false, "EXPIRED");
        }

        string cookie = decryptedCookie.Trim();

        if (IsCookieQuarantined(cookie))
        {
            return (false, "EXPIRED");
        }

        // null = Roblox refused the cookie (401/403); otherwise the 200 response body.
        string? body = await RunWebOperationAsync<string?>(async () =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, AuthenticatedUserUrl);
            request.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
            ApplyBrowserHeaders(request);

            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);

            ThrowIfPanicResponse(response, cookie, "users.roblox.com");

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                QuarantineCookie(cookie, "401 Unauthorized from users.roblox.com");
                return null;
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                if (!IsCsrfChallenge(response, out _))
                {
                    QuarantineCookie(cookie, "403 Forbidden (not a CSRF challenge) from users.roblox.com");
                }

                return null;
            }

            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new HttpRequestException(
                    $"Unexpected response from Roblox: {(int)response.StatusCode} {response.ReasonPhrase}");
            }

            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        if (body == null)
        {
            return (false, "EXPIRED");
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);

            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("name", out JsonElement nameElement) &&
                nameElement.ValueKind == JsonValueKind.String)
            {
                string? name = nameElement.GetString();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return (true, name);
                }
            }
        }
        catch (JsonException)
        {
            // Fall through to the error below.
        }

        throw new HttpRequestException(
            "Roblox accepted the cookie but the response did not contain a username.");
    }

    // ---------- Ticket request ----------
    private static HttpRequestMessage BuildTicketRequest(string token, string referer, string? csrfToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, TicketUrl);
        request.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + token);
        ApplyBrowserHeaders(request, referer);

        if (!string.IsNullOrEmpty(csrfToken))
        {
            request.Headers.TryAddWithoutValidation("x-csrf-token", csrfToken);
        }

        request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        return request;
    }

    private static string? ExtractTicket(HttpResponseMessage response)
    {
        return response.Headers.TryGetValues("rbx-authentication-ticket", out var values)
            ? values.FirstOrDefault()
            : null;
    }

    /// <summary>
    /// Fetches an rbx-authentication-ticket for a place. The first POST normally fails with 403
    /// and returns an x-csrf-token header; the request is then retried with that header.
    /// v2.6: a valid x-csrf-token is cached per cookie for up to 10 minutes, so most launches
    /// send the cached token straight away and need only one POST. If Roblox answers 403 with a
    /// new token, the token is refreshed and the request is retried once, as before.
    /// Throws InvalidCookieException, HttpRequestException or TaskCanceledException on failure.
    /// v2.3: also throws CookieQuarantinedException (an InvalidCookieException) for a quarantined
    /// cookie, without contacting Roblox, and RobloxRateLimitedException (an HttpRequestException)
    /// during the global cooldown.
    /// </summary>
    public static Task<string> GetAuthenticationTicketAsync(string token, long placeId,
        CancellationToken ct = default)
    {
        return GetTicketAsync(token, "https://www.roblox.com/games/" + placeId, ct);
    }

    /// <summary>
    /// v2.6: Tries the cached x-csrf-token for this cookie first (no intentional 403 preflight);
    /// a stale token falls back to the normal 403 refresh.
    /// v2.3: The ticket exchange. Fails fast for a quarantined cookie, then runs both halves of
    /// the CSRF handshake as ONE web-gate operation (the retry follows straight away, like a
    /// browser does; the 2.5 to 4.5 s gap applies before the next operation). A 401, or a 403
    /// that is not a CSRF challenge, quarantines the cookie. A 429 or challenge header starts the
    /// global cooldown.
    /// </summary>
    private static async Task<string> GetTicketAsync(string token, string referer, CancellationToken ct = default)
    {
        string cookie = (token ?? string.Empty).Trim();

        if (cookie.Length == 0)
        {
            throw new InvalidCookieException("No cookie was provided.");
        }

        ThrowIfQuarantined(cookie);

        return await RunWebOperationAsync(() => GetTicketCoreAsync(cookie, referer, ct), ct).ConfigureAwait(false);
    }

    private static async Task<string> GetTicketCoreAsync(string cookie, string referer, CancellationToken ct)
    {
        // Re-check inside the gate: another account's request may have quarantined this cookie
        // (same cookie saved twice) while this one waited.
        ThrowIfQuarantined(cookie);

        // v2.6: send the cached x-csrf-token first. With no cached token this is the classic
        // preflight that Roblox answers with 403 and a fresh token.
        string? cachedCsrf = TryGetCachedCsrfToken(cookie);
        bool usedCachedToken = cachedCsrf != null;
        string? csrf = null;

        using (var firstRequest = BuildTicketRequest(cookie, referer, cachedCsrf))
        using (var firstResponse = await Http.SendAsync(firstRequest, ct).ConfigureAwait(false))
        {
            ThrowIfPanicResponse(firstResponse, cookie, "auth.roblox.com");

            if (firstResponse.StatusCode == HttpStatusCode.Unauthorized)
            {
                QuarantineCookie(cookie, "401 Unauthorized from auth.roblox.com");
                throw new InvalidCookieException(
                    "Roblox rejected the .ROBLOSECURITY cookie (401 Unauthorized). " +
                    "It is invalid, expired, or has been logged out. The cookie has been quarantined.");
            }

            if (firstResponse.StatusCode == HttpStatusCode.Forbidden)
            {
                // v2.6: a stale cached token gets the same 403 + new token as the preflight, so
                // this is also the "refresh the token" fallback.
                RemoveCachedCsrfToken(cookie);
                IsCsrfChallenge(firstResponse, out csrf);
            }
            else if (firstResponse.IsSuccessStatusCode)
            {
                // v2.6: the normal case when the cached token is still valid. Without a cached
                // token this is rare: a ticket returned without a CSRF challenge.
                string? ticketDirect = ExtractTicket(firstResponse);
                if (ticketDirect != null) return ticketDirect;

                if (usedCachedToken)
                {
                    // Roblox accepted the token but sent no ticket: do not reuse that token.
                    RemoveCachedCsrfToken(cookie);
                    throw new InvalidCookieException(
                        "The response did not contain an rbx-authentication-ticket header. " +
                        "The cookie may be invalid or the account may require re-verification.");
                }
            }
            else
            {
                throw new HttpRequestException(
                    $"Unexpected response from Roblox: {(int)firstResponse.StatusCode} {firstResponse.ReasonPhrase}");
            }
        }

        if (string.IsNullOrEmpty(csrf))
        {
            // A 403 without an x-csrf-token is not the CSRF handshake: Roblox refused the cookie
            // itself (captcha, challenge or a dead session).
            QuarantineCookie(cookie, "403 Forbidden without a CSRF token from auth.roblox.com");
            throw new InvalidCookieException(
                "Roblox did not return an x-csrf-token. The cookie is most likely invalid or expired, " +
                "or the account is being asked for a captcha. The cookie has been quarantined.");
        }

        // v2.6: remember the fresh token, so the next launch of this cookie can skip the 403.
        CacheCsrfToken(cookie, csrf);

        using var secondRequest = BuildTicketRequest(cookie, referer, csrf);
        using var secondResponse = await Http.SendAsync(secondRequest, ct).ConfigureAwait(false);

        ThrowIfPanicResponse(secondResponse, cookie, "auth.roblox.com");

        if (secondResponse.StatusCode == HttpStatusCode.Unauthorized)
        {
            QuarantineCookie(cookie, "401 Unauthorized from auth.roblox.com");
            throw new InvalidCookieException(
                "Roblox rejected the .ROBLOSECURITY cookie (401 Unauthorized). The cookie has been quarantined.");
        }

        if (secondResponse.StatusCode == HttpStatusCode.Forbidden && !IsCsrfChallenge(secondResponse, out _))
        {
            // The CSRF token was already sent, so this 403 is a refusal of the account itself.
            QuarantineCookie(cookie, "403 Forbidden after the CSRF handshake from auth.roblox.com");
            throw new InvalidCookieException(
                "Roblox refused the ticket request (403 Forbidden) even with a valid CSRF token. " +
                "The account may need a captcha or re-verification. The cookie has been quarantined.");
        }

        if (!secondResponse.IsSuccessStatusCode)
        {
            // v2.6: a token that did not work is not reused.
            RemoveCachedCsrfToken(cookie);
            string body = await secondResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new HttpRequestException(
                $"Ticket request failed: {(int)secondResponse.StatusCode} {secondResponse.ReasonPhrase}\n{body}");
        }

        string? ticket = ExtractTicket(secondResponse);
        if (string.IsNullOrEmpty(ticket))
        {
            RemoveCachedCsrfToken(cookie);
            throw new InvalidCookieException(
                "The response did not contain an rbx-authentication-ticket header. " +
                "The cookie may be invalid or the account may require re-verification.");
        }

        return ticket;
    }

    // ---------- PlaceLauncher URLs (raw, never URL-encoded as a whole) ----------

    /// <summary>
    /// Public server: request=RequestGame&amp;placeId=... . With a non-null linkCode it is a
    /// private server (VIP) launch instead: request=RequestPrivateGame&amp;placeId=...&amp;linkCode=... .
    /// Both end with the shared trailer &amp;isPlayTogetherGame=false. This is the raw URL that goes
    /// straight into -j.
    /// </summary>
    private static string BuildPlaceLauncherUrl(long placeId, string? linkCode)
    {
        return string.IsNullOrEmpty(linkCode)
            ? $"{PlaceLauncherBase}?request=RequestGame&placeId={placeId}{PlaceLauncherTrailer}"
            : $"{PlaceLauncherBase}?request=RequestPrivateGame&placeId={placeId}" +
              $"&linkCode={Uri.EscapeDataString(linkCode.Trim())}{PlaceLauncherTrailer}";
    }

    /// <summary>
    /// Specific server: request=RequestGameJob&amp;placeId=...&amp;gameId={jobId}, with the JobId
    /// escaped and the same trailing parameter as the public URL (raw URL).
    /// </summary>
    private static string BuildJobIdPlaceLauncherUrl(long placeId, string jobId)
    {
        return $"{PlaceLauncherBase}?request=RequestGameJob&placeId={placeId}" +
               $"&gameId={Uri.EscapeDataString(jobId.Trim())}{PlaceLauncherTrailer}";
    }

    /// <summary>
    /// Follow a user into their game: request=RequestFollowUser&amp;userId=..., with the same
    /// trailing parameter as the public URL (raw URL).
    /// </summary>
    private static string BuildFollowUserPlaceLauncherUrl(long userId)
    {
        return $"{PlaceLauncherBase}?request=RequestFollowUser&userId={userId}{PlaceLauncherTrailer}";
    }

    // === PART 2 OF 3: END ===
    // === PART 3 OF 3: START ===
    // ---------- Finding RobloxPlayerBeta.exe ----------

    /// <summary>
    /// Reads the version of an exe from its file version resource. The numeric parts
    /// (major.minor.build.private) are used first; if they are all zero, the FileVersion text is
    /// parsed instead (Roblox writes it either as "0.600.0.6000123" or "0, 600, 0, 6000123").
    /// Returns 0.0 if no version can be read, so such a folder sorts last.
    /// </summary>
    private static Version ReadFileVersion(string exePath)
    {
        try
        {
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(exePath);

            if (info.FileMajorPart != 0 || info.FileMinorPart != 0 ||
                info.FileBuildPart != 0 || info.FilePrivatePart != 0)
            {
                return new Version(
                    info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
            }

            string raw = (info.FileVersion ?? string.Empty)
                .Replace(" ", string.Empty)
                .Replace(',', '.');

            if (Version.TryParse(raw, out Version? parsed) && parsed != null)
            {
                return parsed;
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                   ex is ArgumentException)
        {
            // Unreadable version resource; treated as the oldest.
        }

        return new Version(0, 0);
    }

    /// <summary>
    /// Every RobloxPlayerBeta.exe found under %localappdata%\Roblox\Versions and
    /// C:\Program Files (x86)\Roblox\Versions, from sub folders that contain BOTH
    /// RobloxPlayerBeta.exe and AppSettings.xml (an incomplete or half-updated folder has no
    /// AppSettings.xml and is ignored). Sorted by the exe's file version, newest first, so a stale
    /// version folder is never chosen over the current one after an update. If two have the same
    /// version, the one written last wins.
    /// </summary>
    private static List<string> FindVanillaPlayerBetaCandidates()
    {
        string[] roots =
        {
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Roblox", "Versions"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Roblox", "Versions")
        };

        var found = new List<(string path, Version version, DateTime written)>();

        foreach (string root in roots)
        {
            try
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }

                foreach (DirectoryInfo directory in new DirectoryInfo(root).GetDirectories())
                {
                    string exe = Path.Combine(directory.FullName, PlayerExeName);
                    string settings = Path.Combine(directory.FullName, AppSettingsFileName);

                    try
                    {
                        if (File.Exists(exe) && File.Exists(settings))
                        {
                            found.Add((exe, ReadFileVersion(exe), File.GetLastWriteTimeUtc(exe)));
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        // Skip this folder.
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Try the next location.
            }
        }

        return found
            .OrderByDescending(f => f.version)
            .ThenByDescending(f => f.written)
            .Select(f => f.path)
            .ToList();
    }

    /// <summary>
    /// v1.9: the newest complete STOCK RobloxPlayerBeta.exe (highest file version, in a folder
    /// that also has AppSettings.xml), or null if there is none. Only for reading the stock
    /// install (update checks, the isolated client sync, handing links back to Roblox): YTZStrap
    /// never writes into this folder.
    /// </summary>
    public static string? FindVanillaRobloxPlayerBetaPath()
    {
        return FindVanillaPlayerBetaCandidates().FirstOrDefault();
    }

    /// <summary>
    /// v1.9: the RobloxPlayerBeta.exe YTZStrap works on and launches: the isolated copy in
    /// %LocalAppData%\YTZStrap\Client\version-xxxx\ (cloned from stock when needed, see
    /// IsolatedClientManager), or null when Roblox is not installed or the copy cannot be made.
    /// Every mod manager resolves its version folder through this, so stock Roblox stays vanilla.
    /// </summary>
    public static string? FindRobloxPlayerBetaPath()
    {
        return IsolatedClientManager.ResolvePlayerPath();
    }

    /// <summary>
    /// A random 10-digit browser tracker id for the -b argument. v2.5: used only as the fallback
    /// when the account has no saved BrowserTrackerId.
    /// </summary>
    private static string NewBrowserTrackerId()
    {
        return Random.Shared.NextInt64(1_000_000_000L, 10_000_000_000L)
            .ToString(CultureInfo.InvariantCulture);
    }
    // ---------- v2.2: client update ----------

    /// <summary>
    /// Folder of the newest complete version (exe + AppSettings.xml) and its exe version, or
    /// (null, 0.0) if there is none.
    /// </summary>
    private static (string? folder, Version version) GetNewestVersionFolder()
    {
        string? exe = FindVanillaRobloxPlayerBetaPath(); // v1.9: Roblox's updater writes the stock folder
        if (exe == null)
        {
            return (null, new Version(0, 0));
        }

        return (Path.GetDirectoryName(exe), ReadFileVersion(exe));
    }

    private static HashSet<int> SnapshotUpdateProcessPids()
    {
        var pids = new HashSet<int>();

        foreach (string name in UpdateProcessNames)
        {
            Process[] processes;
            try
            {
                processes = Process.GetProcessesByName(name);
            }
            catch (Exception ex) when (ex is InvalidOperationException ||
                                       ex is System.ComponentModel.Win32Exception)
            {
                continue;
            }

            foreach (Process process in processes)
            {
                try
                {
                    pids.Add(process.Id);
                }
                catch (InvalidOperationException)
                {
                    // Already exited.
                }
                finally
                {
                    process.Dispose();
                }
            }
        }

        return pids;
    }

    /// <summary>
    /// Closes every installer, launcher or client process that was not in the baseline, that is,
    /// everything the update check itself started. Never throws.
    /// </summary>
    private static int CloseUpdateSpawnedProcesses(HashSet<int> baseline)
    {
        int closed = 0;

        foreach (string name in UpdateProcessNames)
        {
            Process[] processes;
            try
            {
                processes = Process.GetProcessesByName(name);
            }
            catch (Exception ex) when (ex is InvalidOperationException ||
                                       ex is System.ComponentModel.Win32Exception)
            {
                continue;
            }

            foreach (Process process in processes)
            {
                try
                {
                    if (baseline.Contains(process.Id) || process.HasExited)
                    {
                        continue;
                    }

                    process.Kill(entireProcessTree: true);
                    closed++;
                }
                catch (Exception ex) when (ex is InvalidOperationException ||
                                           ex is System.ComponentModel.Win32Exception ||
                                           ex is NotSupportedException ||
                                           ex is AggregateException)
                {
                    // Already gone, or not ours to close. Skip it.
                }
                finally
                {
                    process.Dispose();
                }
            }
        }

        return closed;
    }

    /// <summary>
    /// v2.2: Lets Roblox's own bootstrapper install a client update, then gets out of the way so
    /// normal launches can start RobloxPlayerBeta.exe directly again. Thread-safe: only one
    /// check runs at a time; a second caller waits for the first, then returns true at once if a
    /// complete exe is now present and no new mismatch was reported.
    /// Runs only when it is needed: no complete version folder (RobloxPlayerBeta.exe +
    /// AppSettings.xml) exists, or ReportVersionMismatch was called. Otherwise returns true
    /// straight away.
    /// When it runs:
    /// 1. Records the newest complete version folder (if any).
    /// 2. Starts roblox-player:1+launchmode:app once (UseShellExecute = true). This is the only
    ///    roblox-player: URI here besides the no-exe fallback in LaunchClientAsync.
    /// 3. Every 2 seconds, for up to 90 seconds, looks for a newer complete version folder. It
    ///    must be seen on two polls in a row, so a folder that is still being written is not used.
    /// 4. Closes every installer or client window that the check started (only new PIDs).
    /// Returns true when a newer complete exe is ready (or none was needed), false on timeout,
    /// when the URI could not be started, or when ct is cancelled. ClientAppSettings.json is
    /// never touched. Never throws.
    /// </summary>
    public static async Task<bool> TryUpdateClientAsync(CancellationToken ct = default)
    {
        if (LiveClientGuard.BackgroundTuneDisabled) return false; // v1.8: never starts Roblox's updater either

        if (!IsVersionMismatchReported && FindVanillaRobloxPlayerBetaPath() != null)
        {
            return true;
        }

        try
        {
            await UpdateLock.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            LastUpdateMessage = "Client update cancelled.";
            return false;
        }

        HashSet<int>? baseline = null;

        try
        {
            // Another caller may have finished an update while this one waited.
            if (!IsVersionMismatchReported && FindVanillaRobloxPlayerBetaPath() != null)
            {
                return true;
            }

            // Clear the flag now so a failed attempt does not loop. A new mismatch report sets it again.
            Interlocked.Exchange(ref _versionMismatchFlag, 0);

            (string? oldFolder, Version oldVersion) = GetNewestVersionFolder();
            baseline = SnapshotUpdateProcessPids();

            Volatile.Write(ref _clientUpdateInProgress, 1);
            InputCoordinator.NotifyClientLaunching(UpdateInputPauseSeconds);

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "roblox-player:1+launchmode:app",
                    UseShellExecute = true
                })?.Dispose();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception ||
                                       ex is InvalidOperationException)
            {
                LastUpdateMessage = "Could not start the Roblox updater: " + ex.Message;
                return false;
            }

            DateTime deadline = DateTime.UtcNow.AddSeconds(UpdateTimeoutSeconds);
            string? seenOnce = null;

            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    await Task.Delay(UpdatePollIntervalMs, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    LastUpdateMessage = "Client update cancelled.";
                    return false;
                }

                InputCoordinator.NotifyClientLaunching(UpdateInputPauseSeconds);

                (string? newFolder, Version newVersion) = GetNewestVersionFolder();

                bool isNewer = newFolder != null &&
                               (oldFolder == null ||
                                (!string.Equals(newFolder, oldFolder, StringComparison.OrdinalIgnoreCase) &&
                                 newVersion > oldVersion));

                if (!isNewer)
                {
                    seenOnce = null;
                    continue;
                }

                if (!string.Equals(seenOnce, newFolder, StringComparison.OrdinalIgnoreCase))
                {
                    // First sighting; confirm on the next poll.
                    seenOnce = newFolder;
                    continue;
                }

                LastUpdateMessage = oldFolder == null
                    ? $"Roblox installed (version {newVersion})."
                    : $"Roblox updated from {oldVersion} to {newVersion}.";
                return true;
            }

            LastUpdateMessage = oldFolder == null
                ? "Roblox did not finish installing within 90 seconds."
                : "No newer Roblox version appeared within 90 seconds (the client may already be up to date).";
            return false;
        }
        finally
        {
            Volatile.Write(ref _clientUpdateInProgress, 0);

            if (baseline != null)
            {
                // Give the bootstrapper a moment to hand off to the client it may start, then
                // close everything the check started.
                try
                {
                    await Task.Delay(1000, CancellationToken.None).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Not cancellable; ignore.
                }

                CloseUpdateSpawnedProcesses(baseline);
            }

            UpdateLock.Release();
        }
    }

    // ---------- THE single launch helper ----------

    /// <summary>
    /// The only place in this class that starts a Roblox client. Every public launch method
    /// (Main, Alt, Single, Public, Private, JobId, FollowUser) calls it.
    /// 1. A fresh authentication ticket is fetched for the account's cookie (referer is the page
    ///    the ticket is requested for).
    /// 2. The newest complete RobloxPlayerBeta.exe (highest file version, folder also containing
    ///    AppSettings.xml) is started directly:
    ///    --app -t {ticket} -j "{placeLauncherUrl}" -b {browserTrackerId}, UseShellExecute = false,
    ///    with the RAW placeLauncherUrl (not URL-encoded as a whole). If that copy cannot be
    ///    started, the next newest is tried.
    /// 3. The roblox-player: URI is used ONLY when no such exe exists at all. If exes exist but
    ///    none can be started, a Win32Exception is thrown instead of falling back, because the
    ///    URI would start RobloxPlayerLauncher.exe and its "Error installing Roblox" file lock.
    /// 4. v2.2: Waits for a running TryUpdateClientAsync to finish before the client starts, and calls
    ///    InputCoordinator.NotifyClientLaunching(10) right before the client starts.
    /// 5. v2.3: The ticket request goes through the web gate, fails fast for a quarantined cookie
    ///    and is refused during the global cooldown, so a rejoin or batch launch never bursts Roblox.
    /// 6. v2.5: browserTrackerId is the account's persistent SavedAccount.BrowserTrackerId and is
    ///    passed as -b, so each account always launches as the same browser. Only when it is 0 or
    ///    negative is a random 10-digit id used for this one launch.
    /// </summary>
    private static async Task LaunchClientAsync(string cookie, string ticketReferer, string placeLauncherUrl,
        long browserTrackerId = 0)
    {
        LiveClientGuard.ThrowIfLaunchBlocked(); // v1.8: before any ticket request

        // v3.0 Launch History: one attempt per launch (account alias and place, never the cookie).
        LaunchContextInfo? context = CurrentLaunch;
        LaunchMonitor.Begin(context?.Alias ?? "Cookie launch", context?.PlaceId ?? PlaceIdOf(placeLauncherUrl), _method, "Account launch");
        try
        {
            await LaunchClientCoreAsync(cookie, ticketReferer, placeLauncherUrl, browserTrackerId);
        }
        catch (Exception ex)
        {
            LaunchMonitor.Fail(ex);
            throw;
        }
    }

    /// <summary>v3.0: the place id in a PlaceLauncher URL (placeId=…), or 0.</summary>
    private static long PlaceIdOf(string placeLauncherUrl)
    {
        int i = placeLauncherUrl.IndexOf("placeId=", StringComparison.OrdinalIgnoreCase);
        if (i < 0) return 0;
        string rest = placeLauncherUrl[(i + 8)..];
        int end = 0;
        while (end < rest.Length && char.IsDigit(rest[end])) end++;
        return long.TryParse(rest[..end], NumberStyles.None, CultureInfo.InvariantCulture, out long id) ? id : 0;
    }

    private static async Task LaunchClientCoreAsync(string cookie, string ticketReferer, string placeLauncherUrl, long browserTrackerId)
    {

        // v1.9: build / refresh the isolated YTZStrap client off the UI thread (once per Roblox
        // version), so the pre-launch hooks and StartClient find it ready.
        // v2.8: not for the RobloxPlayerBeta / Standard Roblox Launch, which start Roblox's own client.
        if (!StandardLaunch) await Task.Run(() => IsolatedClientManager.EnsureSynced()).ConfigureAwait(true);

        string ticket = await GetTicketAsync(cookie.Trim(), ticketReferer);

        // Holding UpdateLock while the client starts means a launch never overlaps an update
        // check: either the update check's process snapshot already contains this client (so its
        // cleanup leaves it alone), or this launch waits until the update has finished.
        await UpdateLock.WaitAsync();
        try
        {
            StartClient(ticket, placeLauncherUrl, browserTrackerId);
        }
        finally
        {
            UpdateLock.Release();
        }
    }

    /// <summary>
    /// Starts the client with an already fetched ticket (steps 2, 3 and 6 above). Called only by
    /// LaunchClientAsync, while it holds UpdateLock. v2.6.1: first calls EnsureWindowedBoot.
    /// </summary>
    private static void StartClient(string ticket, string placeLauncherUrl, long savedBrowserTrackerId)
    {
        LiveClientGuard.ThrowIfLaunchBlocked(); // v1.8: --no-background-tune never starts a client
        DataAccessLog.Note("roblox-install"); // v3.0 Data Access Viewer: Roblox's install folder is read to start the client
        // v2.6.1: Fullscreen = false right before the client reads GlobalBasicSettings_13.xml,
        // even if Roblox rewrote the file since the graphics profile was switched. Never throws.
        // v3.0: not for the RobloxPlayerBeta Launch (both modes): Roblox's settings file stays as the user left it.
        LastWindowedBootNote = LaunchMethods.IsPlayerBeta(_method)
            ? "Skipped: RobloxPlayerBeta Launch leaves " + GlobalSettingsFileName + " untouched."
            : EnsureWindowedBoot();

        // v2.9 Standard Roblox Launch: the same ticket and place as a roblox-player: link, handed to
        // Roblox's own launcher. While another Roblox client runs, Roblox's launcher can stop on its
        // own update / file lock ("Error installing Roblox"), so that launch starts the stock
        // RobloxPlayerBeta.exe directly instead (Multi-Alt keeps working; noted in LastLaunchMethod).
        string method = _method;
        bool clientRunning = LaunchMethods.IsStandard(method) && IsAnyRobloxClientRunning();
        if (LaunchMethods.IsStandard(method) && !clientRunning)
        {
            string trackerId = savedBrowserTrackerId > 0 ? savedBrowserTrackerId.ToString(CultureInfo.InvariantCulture) : NewBrowserTrackerId();
            string uri = BuildPlayUri(ticket, placeLauncherUrl, trackerId);
            InputCoordinator.NotifyClientLaunching(10);
            if (BootstrapLauncher.OpenWithRobloxLauncher(uri, out string note))
            {
                LastLaunchMethod = "Standard Roblox Launch: " + note;
                NoteLaunch(LaunchMethods.Standard, null);
                return;
            }

            throw new System.ComponentModel.Win32Exception("Roblox's launcher could not be started: " + note);
        }

        // v1.9: the isolated YTZStrap client first (the one the pre-launch hooks modded). Only when
        // it cannot be built or started does the untouched stock client start (unmodded).
        // v2.8: the RobloxPlayerBeta Launch (v2.8 "Standard") starts only Roblox's own (stock) client.
        var candidates = new List<string>();
        string? isolated = StandardLaunch ? null : FindRobloxPlayerBetaPath();
        if (isolated != null) candidates.Add(isolated);
        candidates.AddRange(FindVanillaPlayerBetaCandidates());

        if (candidates.Count == 0)
        {
            // No usable RobloxPlayerBeta.exe anywhere: the URI is the only way left.
            LastLaunchMethod = "roblox-player: URI (RobloxPlayerBeta.exe not found)";

            long launchTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string encodedLauncherUrl = Uri.EscapeDataString(placeLauncherUrl);

            InputCoordinator.NotifyClientLaunching(10);

            Process.Start(new ProcessStartInfo
            {
                FileName = $"roblox-player:1+launchmode:play+gameinfo:{ticket}+launchtime:{launchTime}" +
                           $"+placelauncherurl:{encodedLauncherUrl}",
                UseShellExecute = true
            });

            LaunchMonitor.Started(_method, null); // v3.0: handed to the registered roblox-player: handler
            return;
        }

        // v2.5: the account's persistent tracker id, or a random one only when it has none.
        string browserTrackerId = savedBrowserTrackerId > 0
            ? savedBrowserTrackerId.ToString(CultureInfo.InvariantCulture)
            : NewBrowserTrackerId();
        System.ComponentModel.Win32Exception? lastError = null;

        foreach (string betaExePath in candidates)
        {
            try
            {
                InputCoordinator.NotifyClientLaunching(10);

                Process? started = Process.Start(new ProcessStartInfo
                {
                    FileName = betaExePath,
                    Arguments = $"--app -t {ticket} -j \"{placeLauncherUrl}\" -b {browserTrackerId}",
                    WorkingDirectory = Path.GetDirectoryName(betaExePath) ?? string.Empty,
                    UseShellExecute = false
                });

                // v1.9: a Solo Strap launch is always the protected Main client.
                if (started != null && SoloMainLaunches) ProcessTuner.ProtectMainPid(started.Id, "Solo Strap");
                bool isolatedStart = IsolatedClientManager.IsIsolatedPath(betaExePath);
                string startedBy = isolatedStart ? LaunchMethods.Enhanced : LaunchMethods.IsStandard(method) ? LaunchMethods.Standard : LaunchMethods.PlayerBeta;
                int? startedPid = started?.Id;
                started?.Dispose();

                LastLaunchMethod = "RobloxPlayerBeta.exe (" + betaExePath + ")" +
                                   (isolatedStart ? " [YTZStrap client]"
                                       : clientRunning ? " [stock, Standard Roblox Launch: direct start while another client runs]"
                                       : StandardLaunch ? " [stock, RobloxPlayerBeta Launch]" : " [stock, unmodded]");
                NoteLaunch(startedBy, startedPid);
                return;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                // This copy could not be started; try the next newest one.
                lastError = ex;
            }
        }

        throw new System.ComponentModel.Win32Exception(
            "RobloxPlayerBeta.exe was found but could not be started: " + lastError?.Message);
    }

    /// <summary>v2.9: the roblox-player: link a roblox.com Play click produces, for Roblox's own launcher.</summary>
    public static string BuildPlayUri(string ticket, string placeLauncherUrl, string browserTrackerId)
    {
        long launchTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return "roblox-player:1+launchmode:play+gameinfo:" + ticket +
               "+launchtime:" + launchTime.ToString(CultureInfo.InvariantCulture) +
               "+placelauncherurl:" + Uri.EscapeDataString(placeLauncherUrl) +
               "+browsertrackerid:" + browserTrackerId +
               "+robloxLocale:en_us+gameLocale:en_us";
    }

    /// <summary>v2.9: whether any Roblox game client (any identity RobloxProcessIdentity knows) is running. Never throws.</summary>
    private static bool IsAnyRobloxClientRunning()
    {
        foreach (string name in RobloxProcessIdentity.GameProcessNames)
        {
            Process[] processes;
            try
            {
                processes = Process.GetProcessesByName(name);
            }
            catch
            {
                continue;
            }

            bool any = processes.Length > 0;
            foreach (Process p in processes) p.Dispose();
            if (any) return true;
        }

        return false;
    }

    // ---------- Launching (all routed through LaunchClientAsync) ----------

    /// <summary>
    /// Decrypts the account's cookie and launches a public game (linkCode null) or a private
    /// server (linkCode set). Used for Main, Alt and Single launches.
    /// Throws on any failure; callers decide how to report it (see DescribeLaunchError).
    /// </summary>
    public static Task LaunchAsync(SavedAccount account, long placeId, string? linkCode)
    {
        string token = StorageManager.DecryptToken(account.EncryptedCookie);

        return WithLaunchContext(account, placeId, () => LaunchClientAsync(
            token, "https://www.roblox.com/games/" + placeId, BuildPlaceLauncherUrl(placeId, linkCode),
            account.BrowserTrackerId));
    }

    // ---------- Phase 9: who is being launched (per-group / per-place flag packs) ----------

    /// <summary>Phase 9: the account and place of the launch in progress (null for cookie-only launches).</summary>
    public sealed record LaunchContextInfo(string Alias, string GroupTag, bool IsMain, long PlaceId);

    private static readonly AsyncLocal<LaunchContextInfo?> CurrentLaunchContext = new();

    /// <summary>
    /// Phase 9: the launch whose ClientLaunching handlers are running right now. Set for the
    /// async flow of one SavedAccount launch only, so concurrent launches never see each
    /// other's context; null for the default client or a cookie-only launch.
    /// </summary>
    public static LaunchContextInfo? CurrentLaunch => CurrentLaunchContext.Value;

    private static async Task WithLaunchContext(SavedAccount account, long placeId, Func<Task> launch)
    {
        CurrentLaunchContext.Value = new LaunchContextInfo(account.Alias ?? string.Empty, account.GroupTag ?? string.Empty,
            account.IsMain, placeId);
        await launch().ConfigureAwait(false);
    }

    /// <summary>
    /// Joins one specific server instance of a place by its JobId, using an already decrypted
    /// cookie. Throws ArgumentException for a bad placeId or jobId, and the usual
    /// InvalidCookieException, HttpRequestException or TaskCanceledException otherwise.
    /// v2.5: browserTrackerId is passed as -b (0 or less means a random id for this launch).
    /// </summary>
    public static Task LaunchJobIdAsync(string cookie, string placeId, string jobId, long browserTrackerId = 0)
    {
        if (string.IsNullOrWhiteSpace(cookie))
        {
            throw new InvalidCookieException("No cookie was provided.");
        }

        if (!TryParsePlaceId(placeId, out long place, out string placeError))
        {
            throw new ArgumentException(placeError, nameof(placeId));
        }

        if (!TryParseJobId(jobId, out string job, out string jobError))
        {
            throw new ArgumentException(jobError, nameof(jobId));
        }

        return LaunchClientAsync(
            cookie, "https://www.roblox.com/games/" + place, BuildJobIdPlaceLauncherUrl(place, job),
            browserTrackerId);
    }

    /// <summary>
    /// Same as LaunchJobIdAsync, but decrypts the saved account's cookie first.
    /// </summary>
    public static Task LaunchJobIdAsync(SavedAccount account, string placeId, string jobId)
    {
        string cookie = StorageManager.DecryptToken(account.EncryptedCookie);
        long.TryParse(placeId?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long place);
        return WithLaunchContext(account, place, () => LaunchJobIdAsync(cookie, placeId ?? string.Empty, jobId, account.BrowserTrackerId));
    }

    /// <summary>
    /// Joins the game a user is currently playing (they must allow it, for example by being a
    /// friend), using an already decrypted cookie. Throws ArgumentException for a bad userId,
    /// and the usual InvalidCookieException, HttpRequestException or TaskCanceledException otherwise.
    /// v2.5: browserTrackerId is passed as -b (0 or less means a random id for this launch).
    /// </summary>
    public static Task LaunchFollowUserAsync(string cookie, string userId, long browserTrackerId = 0)
    {
        if (string.IsNullOrWhiteSpace(cookie))
        {
            throw new InvalidCookieException("No cookie was provided.");
        }

        if (!TryParseUserId(userId, out long user, out string userError))
        {
            throw new ArgumentException(userError, nameof(userId));
        }

        return LaunchClientAsync(
            cookie, "https://www.roblox.com/users/" + user + "/profile", BuildFollowUserPlaceLauncherUrl(user),
            browserTrackerId);
    }

    /// <summary>
    /// Same as LaunchFollowUserAsync, but decrypts the saved account's cookie first.
    /// </summary>
    public static Task LaunchFollowUserAsync(SavedAccount account, string userId)
    {
        string cookie = StorageManager.DecryptToken(account.EncryptedCookie);
        return WithLaunchContext(account, 0, () => LaunchFollowUserAsync(cookie, userId, account.BrowserTrackerId));
    }

    /// <summary>
    /// Launches an account (public or private server) and registers a pending launch with the
    /// ProcessHelper, so its monitor can attach the newly spawned RobloxPlayerBeta process (and
    /// PID) to this account.
    /// </summary>
    public static async Task LaunchAndTrackAsync(ProcessHelper processes, SavedAccount account,
        long placeId, string? linkCode, bool isRejoin = false, int previousStreak = 0)
    {
        HashSet<int> baseline = ProcessHelper.SnapshotRobloxPids();

        await LaunchAsync(account, placeId, linkCode);

        processes.AddPendingLaunch(account.Alias, placeId, linkCode, baseline, isRejoin, previousStreak);
    }

    /// <summary>
    /// Launches an account into a specific server (JobId) and registers a pending launch so the
    /// green status dot works. The tracker stores only the place, so an Auto-Rejoin after a
    /// crash returns to a public server of that place, not to the same JobId.
    /// </summary>
    public static async Task LaunchJobIdAndTrackAsync(ProcessHelper processes, SavedAccount account,
        string placeId, string jobId)
    {
        if (!TryParsePlaceId(placeId, out long place, out string placeError))
        {
            throw new ArgumentException(placeError, nameof(placeId));
        }

        HashSet<int> baseline = ProcessHelper.SnapshotRobloxPids();

        await LaunchJobIdAsync(account, placeId, jobId);

        processes.AddPendingLaunch(account.Alias, place, null, baseline, false, 0);
    }

    // ---------- Error reporting ----------

    /// <summary>
    /// Turns a launch exception into a window title and a readable message.
    /// </summary>
    public static string DescribeLaunchError(Exception ex, out string title)
    {
        switch (ex)
        {
            case CookieQuarantinedException:
                title = "Cookie Quarantined";
                return ex.Message;

            case InvalidCookieException:
                title = "Invalid Cookie";
                return ex.Message;

            case RobloxRateLimitedException limited:
                title = "Rate Limited";
                return ex.Message +
                       (limited.Remaining > TimeSpan.Zero
                           ? $"\n\nRequests resume in {FormatRemaining(limited.Remaining)}."
                           : string.Empty);

            case ArgumentException:
                title = "Invalid Input";
                return ex.Message;

            case CryptographicException:
            case FormatException:
                title = "Decryption Error";
                return "Could not decrypt the stored token. It may have been saved by a different " +
                       $"Windows user or machine.\n\n{ex.Message}";

            case HttpRequestException:
                title = "Network Error";
                return $"HTTP request failed:\n{ex.Message}";

            case TaskCanceledException:
                title = "Timeout";
                return "The request timed out. Check your connection and try again.";

            case System.ComponentModel.Win32Exception:
                title = "Launch Error";
                return "Could not start the Roblox client. Is Roblox installed?\n\n" +
                       ex.Message;

            default:
                title = "Error";
                return $"Unexpected error:\n{ex.Message}";
        }
    }

    /// <summary>
    /// True for errors where retrying cannot help (bad cookie, undecryptable token, bad input).
    /// v2.3: a quarantined cookie is fatal (it derives from InvalidCookieException); the global
    /// cooldown (RobloxRateLimitedException) is not, because it ends by itself.
    /// </summary>
    public static bool IsFatalLaunchError(Exception ex)
    {
        return ex is InvalidCookieException ||
               ex is ArgumentException ||
               ex is CryptographicException ||
               ex is FormatException;
    }
}
// === PART 3 OF 3: END ===