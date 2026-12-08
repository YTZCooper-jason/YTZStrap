// === FarmAutomationManager.cs | PART 1 OF 5: START ===
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace RobloxAccountManager;

/// <summary>
/// v2.2: Runs the farm automation loops outside ProcessHelper:
/// a) Rolling Auto-Restart: one account at a time, the oldest running client past
///    AppSettings.RollingRestartHours is closed and relaunched, to undo slow memory leaks.
/// b) Scheduled macro: broadcasts AppSettings.LastMacroText every MacroIntervalSeconds.
/// c) Smart Rejoin backoff: CanAttemptRejoin / RecordRejoinResult for the Auto-Rejoin loop.
///
/// Threading: create it and call Start() on the UI thread. Both loops then continue on the UI
/// thread after every await, because ProcessHelper is not thread-safe and MacroBroadcaster must
/// switch focus from the UI thread. The per-account backoff state is guarded by a lock, so
/// CanAttemptRejoin, RecordRejoinResult and ApplyStateTo can be called from any thread.
///
/// AccountLiveStatus objects are rebuilt by ProcessHelper.GetAllAccountLiveStatuses on every
/// refresh, so this class keeps the real state per alias and copies it onto each fresh list
/// through ApplyStateTo.
///
/// v2.3 (Anti-Flag Safety): Rolling restarts no longer make a users.roblox.com cookie check
/// before closing a healthy client. Instead, accounts whose cookie RobloxLauncher has
/// quarantined are skipped locally, nothing rotates or rejoins while RobloxLauncher's global
/// cooldown is active, and a rotated account is relaunched after at least 6 seconds plus 1 to 4
/// seconds of random jitter. Quarantined accounts show "Cookie Quarantined (Re-login required)"
/// on the dashboard.
///
/// v2.4: d) Live telemetry (NextRollingRestartSummary, NextMacroSummary). e) Scheduled macros
/// use each account's SavedAccount.CustomMacroText when it is set. f) A periodic Discord farm
/// status heartbeat (AppSettings.DiscordHeartbeatHours). g) Follow-Main sync: when
/// AppSettings.EnableFollowMainSync is on and the IsMain account moves to a new game or server,
/// the running alts are closed and relaunched one at a time through followMainCallback, with
/// the same cooldown, quarantine and 6 s + jitter guards as rolling restarts. Rolling restarts
/// and Follow-Main passes share the one-account-at-a-time guard, so they never overlap.
///
/// v2.5 (10-Account Stealth Essentials): the first disconnect of an account waits a random 10 to
/// 45 seconds before Auto-Rejoin may relaunch it, and later failures keep the exponential backoff
/// plus another random 10 to 45 seconds, so several dropped windows never hit roblox.com at the
/// same moment. Rolling Auto-Restart and Follow-Main relaunches wait a random 15 to 30 seconds
/// (Random.Shared.Next(15000, 30001) ms) before the replacement client is launched.
///
/// v2.6 (Step 3): h) Randomized daily active hours (AppSettings.EnableSessionSchedule). Each
/// account draws its own random 0 to 35 minute offsets once per local calendar day, one after
/// ScheduleStartHour and one after ScheduleStopHour, so accounts ramp up and wind down gradually
/// instead of on the same minute. Outside an account's window CanAttemptRejoin returns false,
/// Rolling Auto-Restart and Follow-Main leave it alone, and a running client is closed
/// gracefully, one at a time, with the note "Scheduled Sleep". The Main account is exempt while
/// ExcludeMainFromRestart is on. Once its window opens again, an account this class put to sleep
/// is relaunched with the normal 15 to 30 second pacing. i) Random coffee breaks
/// (AppSettings.EnableRandomCoffeeBreaks): at most one non-Main alt at a time, after 3.5 to 6
/// hours of continuous uptime, is closed for 15 to 30 minutes ("Coffee Break (Xm left)") and
/// then relaunched. Both use the same one-account-at-a-time guard as rolling restarts and
/// Follow-Main, and the same cooldown, quarantine and launch-jitter guards.
///
/// v2.7 (Step 4): j) System RAM Safety Guard (AppSettings.AutoThrottleHighRam). While system
/// memory use is above 92%, IsRamThrottled is true: CanAttemptRejoin returns false and Rolling
/// Auto-Restart, Follow-Main and schedule relaunches hold until it is back at or below 92%.
/// k) IsAccountPausedForWatchdog tells ProcessHelper's frozen / disconnect watchdog which
/// accounts are on a Coffee Break or outside their Daily Session Schedule window. l) Lifetime
/// stats per account (AccountLifetimeStats in stats.json): farmed time, sessions, disconnects
/// and the last error, with GetLifetimeStatsSnapshot and ResetLifetimeStats.
///
/// v2.8: Auto-Rejoin never gives up on a valid account. A kick (error 267) waits a random 90 to
/// 180 seconds (Random.Shared.Next(90, 181)) before the next rejoin, any other disconnect (277,
/// "Unknown error", crashes, frozen clients) a random 15 to 45 seconds; failures in a row double
/// that wait, capped at 5 minutes (300 s), and Auto-Rejoin keeps trying indefinitely. Rejoin is
/// only held while AppSettings.EnableAutoRejoin is off, the cookie is quarantined (401 / invalid
/// cookie, plus the existing 30-minute pause after error 268 / "Unexpected client behavior"),
/// RobloxLauncher's global cooldown is active, IsRamThrottled is true, or the account is on a
/// Coffee Break or outside its Daily Session Schedule. CanAttemptRejoin also clears the tracked
/// client's RejoinStreak, UnclaimedRejoins and LaunchFailures counters before it allows a
/// rejoin (a failed or unclaimed launch counts as one more failure in a row instead), so
/// ProcessHelper.ShouldGiveUpRejoin and Form1's three-failed-launches limit never abandon an alt
/// over a long overnight run. A fatal launch error (for example an invalid cookie) still stops.
/// </summary>
public sealed class FarmAutomationManager : IDisposable
{
    // ---------- Timing ----------
    private static readonly TimeSpan RotationCheckInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MacroTickInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BootGrace = TimeSpan.FromSeconds(ProcessHelper.BootGraceSeconds);

    // How long a closed client gets to exit after its window is asked to close.
    private static readonly TimeSpan GracefulCloseTimeout = TimeSpan.FromSeconds(5);

    // How long the relaunched client gets to appear and reach 25 s of uptime.
    private static readonly TimeSpan NewClientHealthyTimeout = TimeSpan.FromSeconds(150);

    // An account whose saved cookie cannot be decrypted is not tried again for this long.
    private static readonly TimeSpan CookieFailureCooldown = TimeSpan.FromHours(1);

    // An account whose relaunch failed is not rotated again for this long.
    private static readonly TimeSpan RotationFailureCooldown = TimeSpan.FromMinutes(30);

    private const double MaxCpuPercentForRotation = 75.0;

    // v2.5: Randomized launch spacing for Rolling Auto-Restart and Follow-Main relaunches:
    // 15 to 30 seconds (Random.Shared.Next(15000, 30001) ms).
    private const int MinRotationLaunchJitterMs = 15000;
    private const int MaxRotationLaunchJitterMs = 30000;

    // v2.3: Shown in the dashboard's reason column for a quarantined account.
    public const string QuarantinedReasonText = "Cookie Quarantined (Re-login required)";

    // Scheduled macros never run more often than this, whatever the setting says.
    private const int MinMacroIntervalSeconds = 5;

    // v2.4: How often telemetry, the heartbeat and Follow-Main detection are checked.
    private static readonly TimeSpan MonitorInterval = TimeSpan.FromSeconds(5);

    // v2.7: System RAM Safety Guard threshold (percent of physical memory in use).
    private const double RamCriticalThresholdPercent = 92.0;

    // v2.7: Lifetime stats are saved at most this often while they change.
    private static readonly TimeSpan LifetimeStatsSaveInterval = TimeSpan.FromSeconds(60);

    // v2.7: The most farmed time one monitor tick may add (sleep or a stalled loop is skipped).
    private const double MaxStatsTickGapSeconds = 30.0;

    // ---------- Rejoin backoff ----------
    private static readonly TimeSpan SecurityBlockPause = TimeSpan.FromMinutes(30);

    // v2.8: The first wait after a kick (error 267): a random 90 to 180 seconds
    // (Random.Shared.Next(90, 181)).
    private const int MinKickRejoinSeconds = 90;
    private const int MaxKickRejoinSeconds = 180;

    // v2.8: The first wait after any other disconnect (277, "Unknown error", crash, frozen client,
    // failed or unclaimed launch): a random 15 to 45 seconds (Random.Shared.Next(15, 46)).
    private const int MinDisconnectRejoinSeconds = 15;
    private const int MaxDisconnectRejoinSeconds = 45;

    // v2.8: Failures in a row double the wait, which never exceeds 5 minutes. There is no retry
    // limit: Auto-Rejoin keeps trying as long as the cookie is valid.
    private const int MaxRejoinBackoffSeconds = 300;

    // v2.8: The error code LogAnalyzer gives a kick by the game server.
    private const string KickErrorCode = "267";

    // ---------- v2.6: Session schedule and coffee breaks ----------
    private static readonly TimeSpan ScheduleCheckInterval = TimeSpan.FromSeconds(15);

    // Each account's daily random offset after ScheduleStartHour / ScheduleStopHour: 0 to 35 min.
    private const int MaxScheduleOffsetMinutes = 35;

    // Continuous uptime before an alt may take a coffee break: 3.5 to 6 hours (210 to 360 min).
    private const int MinCoffeeBreakUptimeMinutes = 210;
    private const int MaxCoffeeBreakUptimeMinutes = 360;

    // Length of a coffee break: 15 to 30 minutes (Random.Shared.Next(15, 31)).
    private const int MinCoffeeBreakMinutes = 15;
    private const int MaxCoffeeBreakMinutes = 30;

    // A scheduled relaunch or close that could not run is tried again after 2 to 5 minutes.
    private const int MinScheduleRetrySeconds = 120;
    private const int MaxScheduleRetrySeconds = 300;

    // Shown in the dashboard's status and reason columns while an account sleeps on schedule.
    public const string ScheduledSleepText = "Scheduled Sleep";

    // Shown in the dashboard's status column during a coffee break (the reason column shows
    // "Coffee Break (Xm left)").
    public const string CoffeeBreakText = "Coffee Break";

    // ---------- Dependencies ----------
    private readonly ProcessHelper _processes;
    private readonly Func<AppSettings> _settingsProvider;
    private readonly Func<IReadOnlyList<SavedAccount>> _accountsProvider;
    private readonly Func<SavedAccount, Task<bool>> _launchCallback;
    private readonly Action<string>? _log;

    // v2.4: (alt, main) => launches the alt into the Main account's current game. Null turns
    // Follow-Main sync off.
    private readonly Func<SavedAccount, SavedAccount, Task<bool>>? _followMainCallback;

    // The check handed to MacroBroadcaster.IsPidRotating, kept so Dispose only removes its own.
    private readonly Func<int, bool> _rotatingPidCheck;

    // v2.4: The lookup handed to MacroBroadcaster.ResolveAliasForPid (only when none was set).
    private readonly Func<int, string?> _aliasForPid;

    // v2.7: The check handed to ProcessHelper.IsAccountPausedForWatchdog (only when none was set).
    private readonly Func<string, bool> _watchdogPauseCheck;

    // ---------- State ----------
    private readonly object _stateLock = new();
    private readonly Dictionary<string, AccountAutomationState> _states =
        new(StringComparer.OrdinalIgnoreCase);

    // 1 while a rotation is running (strict one-account-at-a-time guard).
    private int _isRotatingActive;

    private CancellationTokenSource? _cts;
    private Task? _rotationLoop;
    private Task? _macroLoop;
    private Task? _monitorLoop;
    private Task? _scheduleLoop;
    private bool _disposed;

    // v2.6: When each alt's coffee break ends (UTC), keyed by alias. Guarded by _stateLock.
    private readonly Dictionary<string, DateTime> _coffeeBreakUntilUtc =
        new(StringComparer.OrdinalIgnoreCase);

    // v2.6: No scheduled close, relaunch or coffee break starts before this time (UTC), so they
    // stay 15 to 30 seconds apart. Only touched on the UI thread.
    private DateTime _nextScheduleActionUtc = DateTime.MinValue;

    // v2.4: The account a rolling restart is rotating right now (null when none).
    private string? _currentRotationAlias;

    // v2.4: Discord heartbeat timing.
    private DateTime _lastHeartbeatUtc = DateTime.UtcNow;

    // v2.4: Follow-Main sync state. Only touched on the UI thread.
    private string? _lastObservedMainAlias;
    private string? _lastObservedMainGame;
    private string? _pendingFollowGame;
    private Task? _followTask;
    private bool _followPassActive;
    private bool _followCallbackWarningShown;

    // Last CPU sample for GetSystemCpuPercent.
    private ulong _lastIdle;
    private ulong _lastTotal;

    // v2.7: 1 while the System RAM Safety Guard holds automatic launches (see IsRamThrottled).
    private int _isRamThrottled;

    // v2.7: Lifetime stats per alias (case-insensitive), loaded from stats.json. Guarded by
    // _statsLock, together with the fields below it.
    private readonly object _statsLock = new();
    private readonly Dictionary<string, AccountLifetimeStats> _lifetimeStats =
        new(StringComparer.OrdinalIgnoreCase);

    // v2.7: The last process id counted as a session for each alias.
    private readonly Dictionary<string, int> _lastSeenPidByAlias =
        new(StringComparer.OrdinalIgnoreCase);

    private DateTime _lastStatsTickUtc = DateTime.MinValue;
    private double _statsCarrySeconds;
    private bool _statsDirty;
    private DateTime _lastStatsSaveUtc = DateTime.UtcNow;

    /// <summary>
    /// Raised (on the thread that called RecordRejoinResult) when an account hits error 268 or
    /// "Unexpected client behavior" and its Auto-Rejoin is paused for 30 minutes.
    /// </summary>
    public event Action<string, DisconnectInfo>? SecurityBlockDetected;

    /// <summary>
    /// Options for the scheduled macro (the manual macro keeps using the Form1 controls).
    /// </summary>
    public bool ScheduledMacroPressEnter { get; set; } = false;
    public int ScheduledMacroKeyDelayMs { get; set; } = 50;

    // True leaves the Main account's window out of scheduled macros, so a timer never types
    // into the window you are playing in.
    public bool ScheduledMacroExcludeMain { get; set; } = true;

    /// <summary>
    /// What the automation did last, for the status bar.
    /// </summary>
    public string LastStatus { get; private set; } = string.Empty;

    /// <summary>
    /// True while a rolling restart or a Follow-Main pass is closing or relaunching an account.
    /// </summary>
    public bool IsRotationActive => Volatile.Read(ref _isRotatingActive) == 1;

    /// <summary>
    /// v2.4: When the next rolling restart happens: "Off" (RollingRestartHours is 0),
    /// "Rotating {alias}..." while one runs, "Paused (Global Cooldown)" while Roblox web requests
    /// are paused, "Ready" when an account is due, "in Xh Ym ({alias})" for the oldest eligible
    /// account, or "Idle (no eligible clients)". Updated every 5 seconds on the UI thread.
    /// </summary>
    public string NextRollingRestartSummary { get; private set; } = "Off";

    /// <summary>
    /// v2.4: When the next scheduled macro is sent: "Off", "Off (no macro text)" when neither
    /// LastMacroText nor any account's CustomMacroText is set, or "in {seconds}s". Updated every
    /// second on the UI thread.
    /// </summary>
    public string NextMacroSummary { get; private set; } = "Off";

    /// <summary>
    /// v2.4: True while a Follow-Main pass is moving alts to the Main account's game.
    /// </summary>
    public bool IsFollowSyncActive => _followPassActive;

    /// <param name="processes">The app's ProcessHelper (its Refresh must keep running, for
    /// example from the Form1 timer, so relaunched clients get claimed).</param>
    /// <param name="settingsProvider">Returns the current settings; read on every loop pass so
    /// changes apply without a restart.</param>
    /// <param name="accountsProvider">Returns the saved accounts.</param>
    /// <param name="launchCallback">Launches one account the normal way (for example through
    /// RobloxLauncher.LaunchAndTrackAsync with the account's usual target) and returns true when
    /// the launch was started.</param>
    /// <param name="log">Optional status line sink.</param>
    /// <param name="followMainCallback">v2.4: (alt, main) => launches the alt into the Main
    /// account's current game (for example with ProcessHelper.TryGetAccountCurrentTarget on the
    /// main alias) and returns true when the launch was started. The alt's old client is already
    /// closed when it is called. Null leaves Follow-Main sync off.</param>
    public FarmAutomationManager(
        ProcessHelper processes,
        Func<AppSettings> settingsProvider,
        Func<IReadOnlyList<SavedAccount>> accountsProvider,
        Func<SavedAccount, Task<bool>> launchCallback,
        Action<string>? log = null,
        Func<SavedAccount, SavedAccount, Task<bool>>? followMainCallback = null)
    {
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _settingsProvider = settingsProvider ?? throw new ArgumentNullException(nameof(settingsProvider));
        _accountsProvider = accountsProvider ?? throw new ArgumentNullException(nameof(accountsProvider));
        _launchCallback = launchCallback ?? throw new ArgumentNullException(nameof(launchCallback));
        _log = log;
        _followMainCallback = followMainCallback;

        _rotatingPidCheck = IsPidOfRotatingAccount;
        MacroBroadcaster.IsPidRotating = _rotatingPidCheck;

        // v2.4: per-account scheduled macros need to know which window belongs to which account.
        _aliasForPid = _processes.GetAliasForPid;
        MacroBroadcaster.ResolveAliasForPid ??= _aliasForPid;

        // v2.7: the watchdog leaves accounts on a coffee break or in Scheduled Sleep alone.
        _watchdogPauseCheck = IsAccountPausedForWatchdog;
        _processes.IsAccountPausedForWatchdog ??= _watchdogPauseCheck;

        // v2.7: lifetime stats from stats.json.
        LoadLifetimeStats();
    }

    // =====================================================================
    // Start / stop
    // =====================================================================

    /// <summary>
    /// Starts the loops (rolling restart, scheduled macro and, v2.4, the telemetry / heartbeat /
    /// Follow-Main monitor). Call on the UI thread. Calling it again while running does nothing.
    /// </summary>
    public void Start()
    {
        ThrowIfDisposed();

        if (_cts != null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _lastHeartbeatUtc = DateTime.UtcNow;
        _rotationLoop = RotationLoopAsync(_cts.Token);
        _macroLoop = MacroLoopAsync(_cts.Token);
        _monitorLoop = MonitorLoopAsync(_cts.Token);
        _scheduleLoop = ScheduleLoopAsync(_cts.Token);
    }

    /// <summary>
    /// Stops all loops. A rotation or Follow-Main pass that already closed a client stops too,
    /// so that account may be left offline; the normal Auto-Rejoin can bring it back.
    /// </summary>
    public void Stop()
    {
        CancellationTokenSource? cts = _cts;
        _cts = null;

        if (cts == null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already stopped.
        }

        cts.Dispose();

        // v2.7: keep the farmed time counted so far.
        SaveLifetimeStatsNow();

        _rotationLoop = null;
        _macroLoop = null;
        _monitorLoop = null;
        _scheduleLoop = null;
        _followTask = null;
        NextRollingRestartSummary = "Off";
        NextMacroSummary = "Off";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();

        if (ReferenceEquals(MacroBroadcaster.IsPidRotating, _rotatingPidCheck))
        {
            MacroBroadcaster.IsPidRotating = null;
        }

        if (ReferenceEquals(MacroBroadcaster.ResolveAliasForPid, _aliasForPid))
        {
            MacroBroadcaster.ResolveAliasForPid = null;
        }

        if (ReferenceEquals(_processes.IsAccountPausedForWatchdog, _watchdogPauseCheck))
        {
            _processes.IsAccountPausedForWatchdog = null;
        }

        // v2.7: Stop already saved when the loops were running; save once more in case they
        // were never started.
        SaveLifetimeStatsNow();
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(FarmAutomationManager));
        }
    }

    // =====================================================================
    // Per-account state
    // =====================================================================

    private sealed class AccountAutomationState
    {
        public int ConsecutiveFailures;
        public DateTime NextAllowedRejoinUtc = DateTime.MinValue;
        public string LastDisconnectReason = string.Empty;
        public bool IsRotating;

        // Rotation is not tried again for this account before this time.
        public DateTime RotationBlockedUntilUtc = DateTime.MinValue;

        // True once the security warning for the current 30-minute block was sent.
        public bool SecurityWarningSent;

        // v2.6: This account's random schedule offsets (0 to 35 minutes) and the local calendar
        // day they were drawn for; drawn again on the first check of every new day.
        public DateTime ScheduleOffsetDate = DateTime.MinValue;
        public int ScheduleStartOffsetMinutes;
        public int ScheduleStopOffsetMinutes;

        // v2.6: True when the session schedule closed this account; it is relaunched once its
        // active window opens again.
        public bool SleptBySchedule;

        // v2.6: True from the start of a coffee break until the account is relaunched.
        public bool AwaitingBreakReturn;

        // v2.6: A scheduled relaunch or close is not tried again before this time.
        public DateTime NextScheduleAttemptUtc = DateTime.MinValue;

        // v2.6: The client (PID) the coffee break uptime threshold was drawn for, and the
        // threshold itself (3.5 to 6 hours of continuous uptime).
        public int CoffeeBreakPid;
        public TimeSpan CoffeeBreakAfter;
    }

    // Call only while holding _stateLock.
    private AccountAutomationState GetState(string alias)
    {
        string key = alias ?? string.Empty;

        if (!_states.TryGetValue(key, out AccountAutomationState? state))
        {
            state = new AccountAutomationState();
            _states[key] = state;
        }

        return state;
    }

    // Call only while holding _stateLock (or with a state no other thread can see).
    // v2.3: isQuarantined comes from IsAccountQuarantined, worked out BEFORE taking the lock.
    // v2.6: pauseNote ("Scheduled Sleep" or "Coffee Break (Xm left)", null when the account is
    // not paused) and resumeUtc come from GetPauseNoteNoLock. For an account that is not
    // running, the note replaces the reason and resumeUtc moves NextAllowedRejoinUtc later.
    private static void CopyTo(AccountAutomationState state, AccountLiveStatus status, bool isQuarantined,
        string? pauseNote = null, DateTime resumeUtc = default)
    {
        status.ConsecutiveFailures = state.ConsecutiveFailures;
        status.NextAllowedRejoinUtc = state.NextAllowedRejoinUtc;

        // Never wipe a reason ProcessHelper already filled in from the client's log.
        if (!string.IsNullOrEmpty(state.LastDisconnectReason))
        {
            status.LastDisconnectReason = state.LastDisconnectReason;
        }

        if (pauseNote != null && !status.IsInGame)
        {
            status.LastDisconnectReason = pauseNote;

            if (resumeUtc > status.NextAllowedRejoinUtc)
            {
                status.NextAllowedRejoinUtc = resumeUtc;
            }
        }

        status.IsRotating = state.IsRotating;

        ApplyQuarantineFlag(status, isQuarantined);
    }

    // === FarmAutomationManager.cs | PART 1 OF 5: END ===
    // === FarmAutomationManager.cs | PART 2 OF 5: START ===
    /// <summary>
    /// v2.3: Marks a quarantined account on the dashboard. The quarantine reason wins over any
    /// disconnect reason, because the account cannot log in again until it is re-logged.
    /// </summary>
    private static void ApplyQuarantineFlag(AccountLiveStatus status, bool isQuarantined)
    {
        status.IsCookieQuarantined = isQuarantined;

        if (isQuarantined)
        {
            status.LastDisconnectReason = QuarantinedReasonText;
        }
    }

    /// <summary>
    /// Copies the kept state (failures, backoff time, last reason, IsRotating) onto a fresh list
    /// from ProcessHelper.GetAllAccountLiveStatuses. While an account is rotating its StatusText
    /// becomes "Rotating...".
    /// v2.3: Also sets IsCookieQuarantined, and the reason "Cookie Quarantined (Re-login
    /// required)", for every account whose cookie RobloxLauncher has quarantined, including
    /// accounts this class has no other state for.
    /// v2.6: An account that is not running while it is outside its scheduled active window
    /// shows "Scheduled Sleep" (status and reason); one on a coffee break shows "Coffee Break"
    /// and the reason "Coffee Break (Xm left)". The quarantine reason still wins.
    /// </summary>
    public void ApplyStateTo(IEnumerable<AccountLiveStatus> statuses)
    {
        if (statuses == null)
        {
            return;
        }

        List<AccountLiveStatus> list = statuses.Where(s => s != null).ToList();

        // Worked out outside the lock: it may decrypt cookies.
        HashSet<string> quarantined = GetQuarantinedAliases();

        AppSettings? settings = TryGetSettings();
        Dictionary<string, SavedAccount> accounts = GetAccountMap();
        DateTime now = DateTime.UtcNow;

        lock (_stateLock)
        {
            foreach (AccountLiveStatus status in list)
            {
                string alias = status.Alias ?? string.Empty;
                bool isQuarantined = quarantined.Contains(alias);

                bool mayBePaused = settings != null &&
                                   (settings.EnableSessionSchedule || _coffeeBreakUntilUtc.ContainsKey(alias));

                if (!_states.TryGetValue(alias, out AccountAutomationState? state))
                {
                    if (!mayBePaused)
                    {
                        ApplyQuarantineFlag(status, isQuarantined);
                        continue;
                    }

                    state = GetState(alias);
                }

                string? pauseNote = null;
                DateTime resumeUtc = DateTime.MinValue;

                if (mayBePaused && settings != null)
                {
                    accounts.TryGetValue(alias, out SavedAccount? account);
                    pauseNote = GetPauseNoteNoLock(alias, state, settings,
                        IsScheduleExempt(settings, account), now, out resumeUtc);
                }

                CopyTo(state, status, isQuarantined, pauseNote, resumeUtc);

                if (state.IsRotating)
                {
                    status.StatusText = "Rotating...";
                }
                else if (pauseNote != null && !status.IsInGame && !isQuarantined)
                {
                    status.StatusText = pauseNote == ScheduledSleepText ? ScheduledSleepText : CoffeeBreakText;
                }
            }
        }
    }

    // =====================================================================
    // v2.3: Quarantine and cooldown guards (local only, never contact Roblox)
    // =====================================================================

    /// <summary>
    /// True when the saved account's cookie is in RobloxLauncher's quarantine. Returns false at
    /// once (without decrypting anything) when nothing is quarantined, which is the usual case.
    /// A cookie that cannot be decrypted is not reported as quarantined: launching it fails on
    /// its own with a decryption error.
    /// </summary>
    private static bool IsCookieQuarantined(SavedAccount? account)
    {
        if (account == null || RobloxLauncher.QuarantinedCookieCount == 0 ||
            string.IsNullOrEmpty(account.EncryptedCookie))
        {
            return false;
        }

        try
        {
            string cookie = StorageManager.DecryptToken(account.EncryptedCookie);
            return RobloxLauncher.IsCookieQuarantined(cookie);
        }
        catch
        {
            return false;
        }
    }

    private SavedAccount? FindAccount(string alias)
    {
        IReadOnlyList<SavedAccount> accounts;
        try
        {
            accounts = _accountsProvider() ?? Array.Empty<SavedAccount>();
        }
        catch
        {
            return null;
        }

        return accounts.FirstOrDefault(a =>
            a != null && string.Equals(a.Alias, alias, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// True when the account with this alias has a quarantined cookie.
    /// </summary>
    public bool IsAccountQuarantined(string alias)
    {
        if (RobloxLauncher.QuarantinedCookieCount == 0)
        {
            return false;
        }

        return IsCookieQuarantined(FindAccount(alias ?? string.Empty));
    }

    /// <summary>
    /// Aliases of every saved account whose cookie is quarantined (empty without decrypting
    /// anything when nothing is quarantined).
    /// </summary>
    private HashSet<string> GetQuarantinedAliases()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (RobloxLauncher.QuarantinedCookieCount == 0)
        {
            return result;
        }

        IReadOnlyList<SavedAccount> accounts;
        try
        {
            accounts = _accountsProvider() ?? Array.Empty<SavedAccount>();
        }
        catch
        {
            return result;
        }

        foreach (SavedAccount account in accounts)
        {
            if (account != null && IsCookieQuarantined(account))
            {
                result.Add(account.Alias ?? string.Empty);
            }
        }

        return result;
    }

    /// <summary>
    /// Why a rotated account must not be launched right now, or null when it may be. Checks the
    /// global cooldown first, then the account's quarantine.
    /// v2.7: then the System RAM Safety Guard (IsRamThrottled), so Rolling Auto-Restart,
    /// Follow-Main and schedule relaunches hold while system RAM is above 92%.
    /// </summary>
    private string? GetLaunchBlockReason(SavedAccount account)
    {
        if (RobloxLauncher.IsGlobalCooldownActive)
        {
            TimeSpan left = RobloxLauncher.GlobalCooldownRemaining;
            return $"Roblox web requests are paused for {Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} more minute(s) " +
                   "(rate limit or captcha)";
        }

        if (IsCookieQuarantined(account))
        {
            return "its cookie is quarantined (re-login required)";
        }

        if (IsRamThrottled)
        {
            return "system RAM is above 92% (Auto-Throttle High RAM)";
        }

        return null;
    }

    /// <summary>
    /// v2.5: Spacing before a Rolling Auto-Restart or Follow-Main replacement client is
    /// launched: a random 15 to 30 seconds (Random.Shared.Next(15000, 30001) ms), so relaunches
    /// never run on an exact beat. A LaunchDelaySeconds setting longer than the drawn value is
    /// still honored as the minimum.
    /// </summary>
    private static TimeSpan GetRotationLaunchDelay(AppSettings settings)
    {
        int jitterMs = Random.Shared.Next(MinRotationLaunchJitterMs, MaxRotationLaunchJitterMs + 1);
        long configuredMs = Math.Max(0, settings.LaunchDelaySeconds) * 1000L;

        return TimeSpan.FromMilliseconds(Math.Max(jitterMs, configuredMs));
    }

    /// <summary>
    /// True when the account is being rotated right now.
    /// </summary>
    public bool IsAccountRotating(string alias)
    {
        lock (_stateLock)
        {
            return _states.TryGetValue(alias ?? string.Empty, out AccountAutomationState? state) &&
                   state.IsRotating;
        }
    }

    /// <summary>
    /// Keeps the state attached to an account after it is renamed.
    /// </summary>
    public void RenameAccount(string oldAlias, string newAlias)
    {
        if (string.Equals(oldAlias, newAlias, StringComparison.Ordinal))
        {
            return;
        }

        lock (_stateLock)
        {
            if (_states.TryGetValue(oldAlias ?? string.Empty, out AccountAutomationState? state))
            {
                _states.Remove(oldAlias ?? string.Empty);
                _states[newAlias ?? string.Empty] = state;
            }

            // v2.6: a coffee break in progress follows the rename.
            if (_coffeeBreakUntilUtc.TryGetValue(oldAlias ?? string.Empty, out DateTime breakUntil))
            {
                _coffeeBreakUntilUtc.Remove(oldAlias ?? string.Empty);
                _coffeeBreakUntilUtc[newAlias ?? string.Empty] = breakUntil;
            }
        }

        // v2.7: lifetime stats follow the rename (merged if the new alias already had some).
        bool statsMoved = false;

        lock (_statsLock)
        {
            string oldKey = (oldAlias ?? string.Empty).Trim();
            string newKey = (newAlias ?? string.Empty).Trim();

            if (newKey.Length > 0 && _lifetimeStats.TryGetValue(oldKey, out AccountLifetimeStats? stats))
            {
                _lifetimeStats.Remove(oldKey);

                if (_lifetimeStats.TryGetValue(newKey, out AccountLifetimeStats? existing))
                {
                    existing.TotalFarmedSeconds += stats.TotalFarmedSeconds;
                    existing.TotalSessions += stats.TotalSessions;
                    existing.TotalDisconnects += stats.TotalDisconnects;

                    if (string.IsNullOrWhiteSpace(existing.LastErrorSummary))
                    {
                        existing.LastErrorSummary = stats.LastErrorSummary;
                    }
                }
                else
                {
                    stats.Alias = newKey;
                    _lifetimeStats[newKey] = stats;
                }

                statsMoved = true;
                _statsDirty = true;
            }

            if (_lastSeenPidByAlias.TryGetValue(oldKey, out int seenPid))
            {
                _lastSeenPidByAlias.Remove(oldKey);

                if (newKey.Length > 0)
                {
                    _lastSeenPidByAlias[newKey] = seenPid;
                }
            }
        }

        if (statsMoved)
        {
            SaveLifetimeStatsNow();
        }
    }

    /// <summary>
    /// Forgets all backoff and rotation state for an account (for example when it is deleted,
    /// or when you want it to rejoin right away).
    /// v2.6: Also ends a coffee break and forgets the scheduled-sleep mark and the schedule
    /// offsets (new ones are drawn on the next check).
    /// </summary>
    public void ResetAccount(string alias)
    {
        lock (_stateLock)
        {
            _states.Remove(alias ?? string.Empty);
            _coffeeBreakUntilUtc.Remove(alias ?? string.Empty);
        }
    }

    // Used by MacroBroadcaster on the UI thread.
    private bool IsPidOfRotatingAccount(int pid)
    {
        HashSet<string> rotating;

        lock (_stateLock)
        {
            if (!_states.Values.Any(s => s.IsRotating))
            {
                return false;
            }

            rotating = new HashSet<string>(
                _states.Where(kv => kv.Value.IsRotating).Select(kv => kv.Key),
                StringComparer.OrdinalIgnoreCase);
        }

        return _processes.GetTrackedClients().Any(t => t.Pid == pid && rotating.Contains(t.Alias));
    }

    // =====================================================================
    // c) Smart Rejoin backoff
    // =====================================================================

    /// <summary>
    /// True when Auto-Rejoin may relaunch this account now: its backoff (or 30-minute security
    /// pause) has run out and it is not being rotated. Also copies the kept state onto status.
    /// v2.3: Always false while RobloxLauncher's global cooldown is active or while the account's
    /// cookie is quarantined. Both checks are local; no request is sent to Roblox.
    /// v2.6: Also false while the account is outside its scheduled active window (reason
    /// "Scheduled Sleep") or on a coffee break (reason "Coffee Break (Xm left)"); status then
    /// gets the time the pause ends as NextAllowedRejoinUtc.
    /// v2.7: Also false while IsRamThrottled (system RAM above 92% with AutoThrottleHighRam on).
    /// v2.8: Also false while AppSettings.EnableAutoRejoin is off. Kicks (267), 277 and
    /// "Unknown error" never block it for good: only the backoff (at most 5 minutes) delays them.
    /// A tracked client whose last relaunch failed (LaunchFailures) or never appeared
    /// (UnclaimedRejoins) counts as one more failure in a row: the backoff grows and false is
    /// returned. When true is returned, the client's RejoinStreak, UnclaimedRejoins and
    /// LaunchFailures are cleared, so ProcessHelper.ShouldGiveUpRejoin and the three-failed-launches
    /// limit in Form1's rejoin loop never give up on a valid account. Call from the UI thread
    /// when a tracked client may be changed (the Auto-Rejoin loop does).
    /// </summary>
    public bool CanAttemptRejoin(AccountLiveStatus status)
    {
        if (status == null)
        {
            return false;
        }

        // Worked out outside the lock: it may decrypt the cookie.
        bool isQuarantined = IsAccountQuarantined(status.Alias);

        AppSettings? settings = TryGetSettings();
        bool exempt = settings != null && IsScheduleExempt(settings, FindAccount(status.Alias ?? string.Empty));
        DateTime now = DateTime.UtcNow;

        // v2.8: the exited client Auto-Rejoin would relaunch, read outside the lock.
        TrackedClient? client = TryGetExitedClient(status.Alias);
        int failedLaunches = client == null ? 0 : Math.Max(0, client.LaunchFailures) + Math.Max(0, client.UnclaimedRejoins);
        bool allowed;

        lock (_stateLock)
        {
            AccountAutomationState state = GetState(status.Alias ?? string.Empty);

            string? pauseNote = null;
            DateTime resumeUtc = DateTime.MinValue;

            if (settings != null)
            {
                pauseNote = GetPauseNoteNoLock(status.Alias ?? string.Empty, state, settings, exempt, now,
                    out resumeUtc);
            }

            // v2.8: a relaunch that failed or never appeared is one more failure in a row, so
            // the backoff grows (5 minutes at most) instead of Form1 giving up on the account.
            if (failedLaunches > 0)
            {
                for (int i = 0; i < failedLaunches; i++)
                {
                    state.ConsecutiveFailures++;
                    ExtendRejoinBackoffNoLock(state, now, isKick: false);
                }
            }

            CopyTo(state, status, isQuarantined, pauseNote, resumeUtc);

            // v2.8: (a) Auto-Rejoin switched off.
            if (settings != null && !settings.EnableAutoRejoin)
            {
                allowed = false;
            }
            // (b) quarantined cookie, (c) global cooldown.
            else if (RobloxLauncher.IsGlobalCooldownActive || isQuarantined)
            {
                allowed = false;
            }
            // (d) v2.7: System RAM Safety Guard.
            else if (IsRamThrottled)
            {
                allowed = false;
            }
            else if (state.IsRotating)
            {
                allowed = false;
            }
            // (e) v2.6: Scheduled Sleep or a coffee break.
            else if (pauseNote != null)
            {
                allowed = false;
            }
            else
            {
                // The short kick / disconnect backoff (or the 268 security pause).
                allowed = now >= state.NextAllowedRejoinUtc;
            }
        }

        if (client != null)
        {
            // v2.8: the failures were counted above; clear them so they are counted only once.
            if (failedLaunches > 0)
            {
                client.LaunchFailures = 0;
                client.UnclaimedRejoins = 0;
            }

            // v2.8: no crash-streak limit: the backoff alone paces a valid account.
            if (allowed)
            {
                client.RejoinStreak = 0;
                client.UnclaimedRejoins = 0;
                client.LaunchFailures = 0;
            }
        }

        return allowed;
    }

    /// <summary>
    /// v2.8: The exited, not-closed-on-purpose tracked client of this account (the one Auto-Rejoin
    /// would relaunch), or null. Never throws.
    /// </summary>
    private TrackedClient? TryGetExitedClient(string? alias)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(alias) ||
                !_processes.TryGetTrackedClient(alias.Trim(), out TrackedClient? client) ||
                client == null)
            {
                return null;
            }

            return client.Exited && !client.ClosedByUser ? client : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// v2.8: True for a kick by the game server (error 267).
    /// </summary>
    private static bool IsKickDisconnect(DisconnectInfo? info)
    {
        if (info == null)
        {
            return false;
        }

        if (string.Equals(info.ErrorCode?.Trim(), KickErrorCode, StringComparison.Ordinal))
        {
            return true;
        }

        string summary = info.Summary ?? string.Empty;
        return summary.Contains("(267)", StringComparison.Ordinal) ||
               summary.StartsWith("Kicked", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// v2.8: The wait before the next rejoin after state.ConsecutiveFailures failures in a row
    /// (already counted): a random 90 to 180 seconds for a kick or 15 to 45 seconds otherwise,
    /// doubled for each earlier failure in a row and capped at 300 seconds.
    /// </summary>
    private static TimeSpan GetRejoinBackoff(int consecutiveFailures, bool isKick)
    {
        int baseSeconds = isKick
            ? Random.Shared.Next(MinKickRejoinSeconds, MaxKickRejoinSeconds + 1)
            : Random.Shared.Next(MinDisconnectRejoinSeconds, MaxDisconnectRejoinSeconds + 1);

        // 1st failure x1, 2nd x2, 3rd x4, ... (the shift is capped so it can never overflow).
        int doublings = Math.Clamp(consecutiveFailures - 1, 0, 8);
        long seconds = (long)baseSeconds << doublings;

        return TimeSpan.FromSeconds(Math.Min(seconds, MaxRejoinBackoffSeconds));
    }

    // Call only while holding _stateLock. Moves NextAllowedRejoinUtc to the new backoff unless a
    // later time (for example the 268 security pause) is already set.
    private static void ExtendRejoinBackoffNoLock(AccountAutomationState state, DateTime now, bool isKick)
    {
        DateTime until = now + GetRejoinBackoff(state.ConsecutiveFailures, isKick);

        if (until > state.NextAllowedRejoinUtc)
        {
            state.NextAllowedRejoinUtc = until;
        }
    }

    /// <summary>
    /// Records how a rejoin (or a disconnect) went and sets the next allowed rejoin time.
    /// success: ConsecutiveFailures goes back to 0 and the backoff is cleared.
    /// Error 268 / "Unexpected client behavior" (IsTaintOrSecurityBlock): rejoin is paused for
    /// 30 minutes, SecurityBlockDetected is raised and a Discord warning is sent (once per block,
    /// if alerts are on).
    /// v2.8: Any other failure is never permanent. A kick (error 267) waits a random 90 to 180
    /// seconds (Random.Shared.Next(90, 181)); every other disconnect (277, "Unknown error",
    /// crashes, frozen clients) waits a random 15 to 45 seconds (Random.Shared.Next(15, 46)).
    /// Each earlier failure in a row doubles the wait, capped at 5 minutes (300 s), and there is
    /// no retry limit, so Auto-Rejoin keeps trying for as long as the cookie is valid. The random
    /// waits keep several disconnected windows from hitting roblox.com at the same moment
    /// (HTTP 429). A version mismatch also calls RobloxLauncher.ReportVersionMismatch.
    /// The new values are written onto status as well.
    /// v2.7: a disconnect (success false with disconnectInfo) also adds 1 to the account's
    /// TotalDisconnects and sets its LastErrorSummary in the lifetime stats.
    /// </summary>
    public void RecordRejoinResult(AccountLiveStatus status, bool success, DisconnectInfo? disconnectInfo)
    {
        if (status == null)
        {
            return;
        }

        bool sendSecurityWarning = false;
        DateTime now = DateTime.UtcNow;

        // Worked out outside the lock: it may decrypt the cookie.
        bool isQuarantined = IsAccountQuarantined(status.Alias);

        lock (_stateLock)
        {
            AccountAutomationState state = GetState(status.Alias);

            if (disconnectInfo != null &&
                !string.Equals(disconnectInfo.Summary, new DisconnectInfo().Summary, StringComparison.Ordinal))
            {
                state.LastDisconnectReason = disconnectInfo.Summary;
            }

            if (success)
            {
                state.ConsecutiveFailures = 0;
                state.NextAllowedRejoinUtc = DateTime.MinValue;
                state.SecurityWarningSent = false;
            }
            else if (disconnectInfo?.IsTaintOrSecurityBlock == true)
            {
                state.ConsecutiveFailures++;

                DateTime until = now + SecurityBlockPause;
                if (until > state.NextAllowedRejoinUtc)
                {
                    state.NextAllowedRejoinUtc = until;
                }

                if (!state.SecurityWarningSent)
                {
                    state.SecurityWarningSent = true;
                    sendSecurityWarning = true;
                }
            }
            else
            {
                state.ConsecutiveFailures++;

                // v2.8: 90 to 180 s after a kick, 15 to 45 s otherwise, doubled per failure in a
                // row and capped at 5 minutes. Never a permanent stop.
                ExtendRejoinBackoffNoLock(state, now, IsKickDisconnect(disconnectInfo));
            }

            CopyTo(state, status, isQuarantined);
        }

        // v2.7: lifetime stats count every logged disconnect.
        if (!success && disconnectInfo != null)
        {
            RecordLifetimeDisconnect(status.Alias, disconnectInfo);
        }

        if (disconnectInfo?.IsVersionMismatch == true)
        {
            RobloxLauncher.ReportVersionMismatch();
        }

        if (sendSecurityWarning && disconnectInfo != null)
        {
            SetStatus($"{status.Alias}: {disconnectInfo.Summary}. Auto-Rejoin paused for 30 minutes.");

            SendAlert(
                "Auto-Rejoin paused (security block)",
                $"**{status.Alias}** disconnected with {disconnectInfo.Summary}. " +
                "Auto-Rejoin for this account is paused for 30 minutes so it does not keep " +
                "rejoining into the same block.",
                WebhookNotifier.ColorError);

            try
            {
                SecurityBlockDetected?.Invoke(status.Alias, disconnectInfo);
            }
            catch
            {
                // A faulty handler must not break the rejoin loop.
            }
        }
    }
    // =====================================================================
    // v2.7: System RAM safety guard, watchdog pause hook, lifetime stats
    // =====================================================================

    /// <summary>
    /// v2.7: True while AppSettings.AutoThrottleHighRam is on and system memory use is above
    /// 92% (SystemMonitor.IsSystemRamCritical(92.0)). Updated on every 5 second monitor tick.
    /// While it is true, CanAttemptRejoin returns false and Rolling Auto-Restart, Follow-Main
    /// and the session schedule hold their launches; they continue once memory use is back at
    /// or below 92%. Closing clients (Scheduled Sleep, coffee breaks) is never held. Thread-safe.
    /// </summary>
    public bool IsRamThrottled
    {
        get => Volatile.Read(ref _isRamThrottled) == 1;
        private set => Volatile.Write(ref _isRamThrottled, value ? 1 : 0);
    }

    // === FarmAutomationManager.cs | PART 2 OF 5: END ===
    // === FarmAutomationManager.cs | PART 3 OF 5: START ===
    /// <summary>
    /// v2.7: Re-checks the System RAM Safety Guard and updates IsRamThrottled. The status line
    /// says when the guard starts and when it lifts. Never throws.
    /// </summary>
    private void UpdateRamThrottle(AppSettings? settings)
    {
        bool throttled;

        try
        {
            throttled = settings != null &&
                        settings.AutoThrottleHighRam &&
                        SystemMonitor.IsSystemRamCritical(RamCriticalThresholdPercent);
        }
        catch
        {
            throttled = false;
        }

        bool was = IsRamThrottled;
        IsRamThrottled = throttled;

        if (throttled && !was)
        {
            SetStatus($"System RAM at {SystemMonitor.CurrentRamUsagePercent:0}%: Auto-Rejoin, rolling restarts " +
                      "and Follow-Main launches are on hold until it drops below 92%.");
        }
        else if (!throttled && was)
        {
            SetStatus("System RAM is back below 92%: automatic launches resumed.");
        }
    }

    /// <summary>
    /// v2.7: True when the account is on a Coffee Break right now, or outside its Daily Session
    /// Schedule window (while AppSettings.EnableSessionSchedule is on and the account is not
    /// exempt as Main). Bind it with processHelper.IsAccountPausedForWatchdog =
    /// farmManager.IsAccountPausedForWatchdog (the constructor already does this when nothing
    /// else is bound). Never throws; returns false when unsure.
    /// </summary>
    public bool IsAccountPausedForWatchdog(string alias)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(alias))
            {
                return false;
            }

            string key = alias.Trim();
            DateTime now = DateTime.UtcNow;
            AppSettings? settings = TryGetSettings();
            SavedAccount? account = FindAccount(key);

            TrackedClient? client = null;
            if (_processes.TryGetTrackedClient(key, out TrackedClient? tracked))
            {
                client = tracked;
            }

            bool exempt = settings != null && IsScheduleExempt(settings, account, client);

            lock (_stateLock)
            {
                if (_coffeeBreakUntilUtc.TryGetValue(key, out DateTime breakUntil) && now < breakUntil)
                {
                    return true;
                }

                if (settings == null || !settings.EnableSessionSchedule || exempt)
                {
                    return false;
                }

                return GetPauseNoteNoLock(key, GetState(key), settings, exempt, now, out _) != null;
            }
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// v2.7: A copy of every account's lifetime stats, ordered by alias.
    /// </summary>
    public List<AccountLifetimeStats> GetLifetimeStatsSnapshot()
    {
        lock (_statsLock)
        {
            return _lifetimeStats.Values
                .Select(s => s.Clone())
                .OrderBy(s => s.Alias, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    /// <summary>
    /// v2.7: A copy of one account's lifetime stats, or null when nothing is recorded for it.
    /// </summary>
    public AccountLifetimeStats? GetLifetimeStats(string alias)
    {
        lock (_statsLock)
        {
            return _lifetimeStats.TryGetValue((alias ?? string.Empty).Trim(), out AccountLifetimeStats? stats)
                ? stats.Clone()
                : null;
        }
    }

    /// <summary>
    /// v2.7: Clears the lifetime stats of one account (alias) or of every account (alias null or
    /// blank), then saves stats.json atomically through StorageManager.SaveLifetimeStats.
    /// A session that is running right now is not counted again. Returns false when the file
    /// could not be written (StorageManager.LastLifetimeStatsError says why).
    /// </summary>
    public bool ResetLifetimeStats(string? alias = null)
    {
        lock (_statsLock)
        {
            if (string.IsNullOrWhiteSpace(alias))
            {
                _lifetimeStats.Clear();
            }
            else
            {
                _lifetimeStats.Remove(alias.Trim());
            }

            _statsDirty = true;
        }

        return SaveLifetimeStatsNow();
    }

    /// <summary>
    /// v2.7: Saves the lifetime stats now (atomically, through StorageManager.SaveLifetimeStats).
    /// They are also saved every minute while they change, on Stop and on Dispose. Returns false
    /// when the file could not be written. Never throws.
    /// </summary>
    public bool SaveLifetimeStatsNow()
    {
        List<AccountLifetimeStats> snapshot;

        lock (_statsLock)
        {
            snapshot = _lifetimeStats.Values.Select(s => s.Clone()).ToList();
            _statsDirty = false;
        }

        bool saved;
        try
        {
            saved = StorageManager.SaveLifetimeStats(snapshot);
        }
        catch
        {
            saved = false;
        }

        _lastStatsSaveUtc = DateTime.UtcNow;

        if (!saved)
        {
            lock (_statsLock)
            {
                // Try again on the next save.
                _statsDirty = true;
            }
        }

        return saved;
    }

    /// <summary>
    /// v2.7: Called on every monitor tick. Adds the time since the last tick (at most 30
    /// seconds, so sleep or a stalled loop is not counted) to TotalFarmedSeconds of every
    /// account that is running, and counts a new session (TotalSessions) the first time an
    /// account is seen running with a new process (a launch, rejoin, rolling restart or
    /// Follow-Main move). Saves at most once a minute while anything changed. Never throws.
    /// </summary>
    private void TrackLifetimeStatsTick()
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            var running = new List<(string Alias, int Pid)>();

            foreach (TrackedClient client in _processes.GetTrackedClients())
            {
                if (client != null && !client.Exited && !string.IsNullOrWhiteSpace(client.Alias) &&
                    _processes.IsAccountRunning(client.Alias))
                {
                    running.Add((client.Alias.Trim(), client.Pid));
                }
            }

            bool dirty;

            lock (_statsLock)
            {
                double elapsed = _lastStatsTickUtc == DateTime.MinValue
                    ? 0
                    : (now - _lastStatsTickUtc).TotalSeconds;

                _lastStatsTickUtc = now;
                _statsCarrySeconds += Math.Clamp(elapsed, 0, MaxStatsTickGapSeconds);

                long wholeSeconds = (long)Math.Floor(_statsCarrySeconds);
                _statsCarrySeconds -= wholeSeconds;

                foreach ((string alias, int pid) in running)
                {
                    AccountLifetimeStats stats = GetLifetimeStatsNoLock(alias);

                    if (wholeSeconds > 0)
                    {
                        stats.TotalFarmedSeconds += wholeSeconds;
                        _statsDirty = true;
                    }

                    if (!_lastSeenPidByAlias.TryGetValue(alias, out int seenPid) || seenPid != pid)
                    {
                        _lastSeenPidByAlias[alias] = pid;
                        stats.TotalSessions++;
                        _statsDirty = true;
                    }
                }

                dirty = _statsDirty;
            }

            if (dirty && now - _lastStatsSaveUtc >= LifetimeStatsSaveInterval)
            {
                SaveLifetimeStatsNow();
            }
        }
        catch
        {
            // Stats are informational only.
        }
    }

    /// <summary>
    /// v2.7: Counts a disconnect (TotalDisconnects) and remembers its summary as
    /// LastErrorSummary (unless it is the default "Clean Exit / Unknown"). Never throws.
    /// </summary>
    private void RecordLifetimeDisconnect(string alias, DisconnectInfo info)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(alias) || info == null)
            {
                return;
            }

            string unknown = new DisconnectInfo().Summary;

            lock (_statsLock)
            {
                AccountLifetimeStats stats = GetLifetimeStatsNoLock(alias.Trim());
                stats.TotalDisconnects++;

                if (!string.IsNullOrWhiteSpace(info.Summary) &&
                    !string.Equals(info.Summary, unknown, StringComparison.Ordinal))
                {
                    stats.LastErrorSummary = info.Summary;
                }

                _statsDirty = true;
            }
        }
        catch
        {
            // Stats are informational only.
        }
    }

    // Call only while holding _statsLock.
    private AccountLifetimeStats GetLifetimeStatsNoLock(string alias)
    {
        if (!_lifetimeStats.TryGetValue(alias, out AccountLifetimeStats? stats))
        {
            stats = new AccountLifetimeStats { Alias = alias };
            _lifetimeStats[alias] = stats;
        }

        return stats;
    }

    /// <summary>
    /// v2.7: Reads stats.json into the dictionary, keyed by Alias (case-insensitive). A missing
    /// or corrupt file starts empty. Never throws.
    /// </summary>
    private void LoadLifetimeStats()
    {
        List<AccountLifetimeStats> loaded;

        try
        {
            loaded = StorageManager.LoadLifetimeStats() ?? new List<AccountLifetimeStats>();
        }
        catch
        {
            loaded = new List<AccountLifetimeStats>();
        }

        lock (_statsLock)
        {
            _lifetimeStats.Clear();

            foreach (AccountLifetimeStats stats in loaded)
            {
                if (stats == null || string.IsNullOrWhiteSpace(stats.Alias))
                {
                    continue;
                }

                AccountLifetimeStats copy = stats.Clone();
                copy.Alias = copy.Alias.Trim();
                _lifetimeStats[copy.Alias] = copy;
            }

            _statsDirty = false;
        }
    }

    // =====================================================================
    // a) Rolling Auto-Restart
    // =====================================================================

    private async Task RotationLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(RotationCheckInterval, ct);
                await TryRotateOneAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // One bad pass must never end the loop.
                SetStatus("Rolling restart error: " + ex.Message);
            }
        }
    }

    /// <summary>
    /// One rotation check. Returns without doing anything when rolling restarts are off, a
    /// rotation or a launch is already running, no account is due, or the CPU is busy.
    /// v2.3: No cookie web check before the kill. Nothing rotates during RobloxLauncher's global
    /// cooldown, accounts with a quarantined cookie are skipped locally, and the launch guards
    /// are checked again right before every relaunch.
    /// </summary>
    private async Task TryRotateOneAsync(CancellationToken ct)
    {
        AppSettings settings = _settingsProvider();

        if (settings.RollingRestartHours <= 0)
        {
            return;
        }

        // Strict one-at-a-time: never start while another rotation is running.
        if (Interlocked.CompareExchange(ref _isRotatingActive, 1, 0) != 0)
        {
            return;
        }

        string? rotatingAlias = null;

        try
        {
            // v2.3: Never close a healthy client while Roblox web requests are paused: its
            // relaunch could not get a ticket.
            if (RobloxLauncher.IsGlobalCooldownActive)
            {
                return;
            }

            IReadOnlyList<SavedAccount> accounts = _accountsProvider() ?? Array.Empty<SavedAccount>();
            List<TrackedClient> clients = _processes.GetTrackedClients();

            // Never rotate while any client is still booting or any launch is still pending.
            if (AnyClientBooting(clients, accounts) || RobloxLauncher.IsUpdatingClient)
            {
                return;
            }

            (TrackedClient client, SavedAccount account)? due = FindOldestDue(settings, clients, accounts);
            if (due == null)
            {
                return;
            }

            TrackedClient oldClient = due.Value.client;
            SavedAccount account = due.Value.account;

            double cpu = await GetSystemCpuPercentAsync(ct);
            if (cpu > MaxCpuPercentForRotation)
            {
                SetStatus($"Rolling restart of {account.Alias} postponed: CPU at {cpu:0}%.");
                return;
            }

            // v2.3: Local checks only, so a cleanly running client never causes an extra
            // users.roblox.com request. FindOldestDue already skipped quarantined accounts; this
            // catches a quarantine or cooldown that started during the CPU sample.
            if (!CanDecryptCookie(account))
            {
                BlockRotation(account.Alias, CookieFailureCooldown);
                SetStatus($"Rolling restart of {account.Alias} skipped: its saved cookie could not be decrypted.");
                return;
            }

            string? blockReason = GetLaunchBlockReason(account);
            if (blockReason != null)
            {
                SetStatus($"Rolling restart of {account.Alias} skipped: {blockReason}. The running session was left open.");
                return;
            }

            if (ct.IsCancellationRequested)
            {
                return;
            }

            rotatingAlias = account.Alias;
            SetRotating(account.Alias, true);

            // v2.4: telemetry.
            _currentRotationAlias = account.Alias;
            NextRollingRestartSummary = $"Rotating {account.Alias}...";

            TimeSpan uptime = DateTime.UtcNow - oldClient.LaunchTime;
            SetStatus($"Rolling restart: closing {account.Alias} after {ProcessHelper.FormatUptime(uptime)}.");

            // ProcessHelper marks the client as closed on purpose first (so Auto-Rejoin, the
            // disconnect alert and log analysis ignore it), asks its window to close, force-kills
            // it after 5 seconds, and undoes the mark itself if the client could not be closed.
            int oldPid = oldClient.Pid;

            bool closed = await _processes.CloseAccountClientGracefullyAsync(account.Alias);
            ct.ThrowIfCancellationRequested();

            if (!closed)
            {
                BlockRotation(account.Alias, RotationFailureCooldown);
                SetStatus($"Rolling restart of {account.Alias} stopped: its client could not be closed.");
                return;
            }

            // v2.5: a random 15 to 30 seconds before every replacement launch.
            await Task.Delay(GetRotationLaunchDelay(settings), ct);

            // v2.6: the account's wind-down time passed while it was being rotated: leave it
            // closed as Scheduled Sleep; the schedule relaunches it when its window opens.
            if (IsPausedBySchedule(_settingsProvider(), account, oldClient))
            {
                MarkScheduledSleep(account.Alias);
                SetStatus($"Rolling restart of {account.Alias} ended in {ScheduledSleepText}: its active window closed.");
                return;
            }

            bool launched = await GuardedLaunchAsync(account);
            if (!launched && !RobloxLauncher.IsGlobalCooldownActive && !IsCookieQuarantined(account) &&
                !IsRamThrottled)
            {
                // One more try after a fresh delay before handing over to Auto-Rejoin.
                await Task.Delay(GetRotationLaunchDelay(settings), ct);
                launched = await GuardedLaunchAsync(account);
            }

            if (!launched && (RobloxLauncher.IsGlobalCooldownActive || IsCookieQuarantined(account) ||
                              IsRamThrottled))
            {
                // Not a launch failure: Auto-Rejoin takes over once the cooldown ends (it waits
                // for it through CanAttemptRejoin); a quarantined account stays offline until it
                // is re-logged. v2.7: the same when the System RAM Safety Guard holds launches.
                HandOverToAutoRejoin(account.Alias, oldPid);
                BlockRotation(account.Alias, RotationFailureCooldown);
                SetStatus($"Rolling restart of {account.Alias} stopped before relaunch: " +
                          $"{GetLaunchBlockReason(account) ?? "Roblox web requests are paused"}. " +
                          "Auto-Rejoin will bring it back when allowed.");

                SendAlert(
                    "Rolling restart paused (safety)",
                    $"**{account.Alias}** was closed for a rolling restart, but it was not relaunched " +
                    "because Roblox web requests are paused, its cookie is quarantined or system " +
                    "RAM is above 92%.",
                    WebhookNotifier.ColorWarning);
                return;
            }

            if (!launched)
            {
                HandOverToAutoRejoin(account.Alias, oldPid);
                BlockRotation(account.Alias, RotationFailureCooldown);
                SetStatus($"Rolling restart of {account.Alias} failed: it could not be relaunched.");

                SendAlert(
                    "Rolling restart failed",
                    $"**{account.Alias}** was closed for a rolling restart but could not be relaunched.",
                    WebhookNotifier.ColorError);
                return;
            }

            bool healthy = await WaitForHealthyClientAsync(account.Alias, oldPid, ct);
            if (!healthy)
            {
                HandOverToAutoRejoin(account.Alias, oldPid);
                BlockRotation(account.Alias, RotationFailureCooldown);
                SetStatus($"Rolling restart of {account.Alias}: the new client did not stay up for " +
                          $"{ProcessHelper.BootGraceSeconds} seconds.");

                SendAlert(
                    "Rolling restart failed",
                    $"**{account.Alias}** was relaunched for a rolling restart, but the new client " +
                    $"did not reach {ProcessHelper.BootGraceSeconds} seconds of uptime.",
                    WebhookNotifier.ColorError);
                return;
            }

            lock (_stateLock)
            {
                AccountAutomationState state = GetState(account.Alias);
                state.ConsecutiveFailures = 0;
                state.NextAllowedRejoinUtc = DateTime.MinValue;
            }

            SetStatus($"Rolling restart of {account.Alias} done.");
        }
        finally
        {
            if (rotatingAlias != null)
            {
                SetRotating(rotatingAlias, false);
                _currentRotationAlias = null;
                UpdateRollingRestartSummary(settings);
            }

            Volatile.Write(ref _isRotatingActive, 0);
        }
    }

    private bool AnyClientBooting(List<TrackedClient> clients, IReadOnlyList<SavedAccount> accounts)
    {
        DateTime now = DateTime.UtcNow;

        foreach (TrackedClient client in clients)
        {
            if (!client.Exited && _processes.IsAccountRunning(client.Alias) &&
                now - client.LaunchTime < BootGrace)
            {
                return true;
            }
        }

        foreach (SavedAccount account in accounts)
        {
            if (account != null && _processes.HasPendingLaunch(account.Alias))
            {
                return true;
            }
        }

        return false;
    }

    private (TrackedClient client, SavedAccount account)? FindOldestDue(
        AppSettings settings, List<TrackedClient> clients, IReadOnlyList<SavedAccount> accounts)
    {
        TimeSpan maxUptime = TimeSpan.FromHours(settings.RollingRestartHours);
        DateTime now = DateTime.UtcNow;

        (TrackedClient client, SavedAccount account)? best = null;
        TimeSpan bestUptime = TimeSpan.Zero;

        foreach (TrackedClient client in clients)
        {
            if (client.Exited || !_processes.IsAccountRunning(client.Alias))
            {
                continue;
            }

            TimeSpan uptime = now - client.LaunchTime;
            if (uptime <= maxUptime || uptime <= bestUptime)
            {
                continue;
            }

            if (!IsRotationCandidate(settings, client, accounts, now, out SavedAccount? account) || account == null)
            {
                continue;
            }

            best = (client, account);
            bestUptime = uptime;
        }

        return best;
    }

    /// <summary>
    /// True when a running client may be rotated at all: it belongs to a saved account, it is not
    /// the excluded Main account, its rotation is not blocked and (v2.3) its cookie is not
    /// quarantined. Shared by FindOldestDue and the v2.4 telemetry.
    /// </summary>
    private bool IsRotationCandidate(AppSettings settings, TrackedClient client,
        IReadOnlyList<SavedAccount> accounts, DateTime now, out SavedAccount? account)
    {
        account = null;

        if (client.Exited || !_processes.IsAccountRunning(client.Alias))
        {
            return false;
        }

        account = accounts.FirstOrDefault(a =>
            a != null && string.Equals(a.Alias, client.Alias, StringComparison.OrdinalIgnoreCase));

        if (account == null)
        {
            return false;
        }

        if (settings.ExcludeMainFromRestart && (account.IsMain || client.IsMain))
        {
            return false;
        }

        // v2.6: Rolling Auto-Restart pauses for an account outside its scheduled active window
        // or on a coffee break (the schedule winds it down instead).
        if (IsPausedBySchedule(settings, account, client))
        {
            return false;
        }

        lock (_stateLock)
        {
            if (_states.TryGetValue(account.Alias, out AccountAutomationState? state) &&
                now < state.RotationBlockedUntilUtc)
            {
                return false;
            }
        }

        // v2.3: A quarantined account is skipped locally; its running session stays open.
        return !IsCookieQuarantined(account);
    }

    private void SetRotating(string alias, bool rotating)
    {
        lock (_stateLock)
        {
            GetState(alias).IsRotating = rotating;
        }
    }

    private void BlockRotation(string alias, TimeSpan duration)
    {
        lock (_stateLock)
        {
            GetState(alias).RotationBlockedUntilUtc = DateTime.UtcNow + duration;
        }
    }

    /// <summary>
    /// The rotation could not finish: let the normal Auto-Rejoin (if it is on) bring the account
    /// back, by marking its last client as not closed on purpose.
    /// </summary>
    private void HandOverToAutoRejoin(string alias, int oldPid)
    {
        if (_processes.TryGetTrackedClient(alias, out TrackedClient? client) && client != null &&
            client.Pid == oldPid)
        {
            client.ClosedByUser = false;
        }
    }

    /// <summary>
    /// v2.3: Checks the global cooldown and the account's quarantine right before the launch,
    /// so a rotation never sends a ticket request that is sure to be refused.
    /// </summary>
    private async Task<bool> GuardedLaunchAsync(SavedAccount account)
    {
        if (GetLaunchBlockReason(account) != null)
        {
            return false;
        }

        return await LaunchSafelyAsync(account);
    }

    private async Task<bool> LaunchSafelyAsync(SavedAccount account)
    {
        try
        {
            return await _launchCallback(account);
        }
        catch (Exception ex)
        {
            SetStatus($"Rolling restart launch of {account.Alias} failed: {ex.Message}");
            return false;
        }
    }

    // === FarmAutomationManager.cs | PART 3 OF 5: END ===
    // === FarmAutomationManager.cs | PART 4 OF 5: START ===
    /// <summary>
    /// Waits until the account has a new tracked client (a different PID from the closed one)
    /// that is running and at least BootGraceSeconds (25 s) old.
    /// </summary>
    private async Task<bool> WaitForHealthyClientAsync(string alias, int oldPid, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow + NewClientHealthyTimeout;

        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), ct);

            if (_processes.TryGetTrackedClient(alias, out TrackedClient? client) && client != null &&
                client.Pid != oldPid && !client.Exited && _processes.IsAccountRunning(alias) &&
                DateTime.UtcNow - client.LaunchTime >= BootGrace)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// v2.3: Replaces the old pre-kill web cookie check. Only makes sure the saved cookie can be
    /// decrypted on this PC; nothing is sent to Roblox.
    /// </summary>
    private static bool CanDecryptCookie(SavedAccount account)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(StorageManager.DecryptToken(account.EncryptedCookie));
        }
        catch
        {
            return false;
        }
    }

    // ---------- CPU ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;

        public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    private bool TrySampleCpu(out ulong idle, out ulong total)
    {
        idle = 0;
        total = 0;

        try
        {
            if (!GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime))
            {
                return false;
            }

            idle = idleTime.ToUInt64();

            // Kernel time already includes idle time.
            total = kernelTime.ToUInt64() + userTime.ToUInt64();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Total system CPU use in percent over a 1-second sample, or -1 if it cannot be read
    /// (which never blocks a rotation).
    /// </summary>
    private async Task<double> GetSystemCpuPercentAsync(CancellationToken ct)
    {
        if (!TrySampleCpu(out _lastIdle, out _lastTotal))
        {
            return -1;
        }

        await Task.Delay(TimeSpan.FromSeconds(1), ct);

        if (!TrySampleCpu(out ulong idle, out ulong total))
        {
            return -1;
        }

        ulong totalDelta = total - _lastTotal;
        ulong idleDelta = idle - _lastIdle;

        if (totalDelta == 0 || idleDelta > totalDelta)
        {
            return -1;
        }

        return 100.0 * (totalDelta - idleDelta) / totalDelta;
    }

    // =====================================================================
    // b) Scheduled macro
    // =====================================================================

    private async Task MacroLoopAsync(CancellationToken ct)
    {
        DateTime nextRunUtc = DateTime.MinValue;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(MacroTickInterval, ct);

                AppSettings settings = _settingsProvider();

                bool scheduled = settings.EnableScheduledMacro && settings.MacroIntervalSeconds > 0;
                bool hasDefault = !string.IsNullOrWhiteSpace(settings.LastMacroText);

                // v2.4: per-account CustomMacroText overrides, keyed by alias.
                Dictionary<string, string> overrides = scheduled
                    ? BuildMacroOverrides()
                    : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                bool enabled = scheduled && (hasDefault || overrides.Count > 0);

                if (!enabled)
                {
                    nextRunUtc = DateTime.MinValue;
                    NextMacroSummary = scheduled ? "Off (no macro text)" : "Off";
                    continue;
                }

                int interval = Math.Max(MinMacroIntervalSeconds, settings.MacroIntervalSeconds);
                DateTime now = DateTime.UtcNow;

                if (nextRunUtc == DateTime.MinValue)
                {
                    // First pass after enabling: wait one full interval before the first send.
                    nextRunUtc = now.AddSeconds(interval);
                    UpdateMacroSummary(nextRunUtc);
                    continue;
                }

                if (now < nextRunUtc)
                {
                    UpdateMacroSummary(nextRunUtc);
                    continue;
                }

                nextRunUtc = now.AddSeconds(interval);
                UpdateMacroSummary(nextRunUtc);

                ISet<int>? exclude = null;
                if (ScheduledMacroExcludeMain)
                {
                    exclude = new HashSet<int>(_processes.GetTrackedClients()
                        .Where(t => t.IsMain && !t.Exited)
                        .Select(t => t.Pid));
                }

                MacroResult result;

                if (overrides.Count == 0)
                {
                    result = await MacroBroadcaster.BroadcastKeySequenceAsync(
                        settings.LastMacroText,
                        ScheduledMacroPressEnter,
                        ScheduledMacroKeyDelayMs,
                        exclude,
                        () => ct.IsCancellationRequested,
                        skipBootingClients: true,
                        ct: ct);
                }
                else
                {
                    if (!hasDefault)
                    {
                        // No global macro: only windows of accounts with their own macro get
                        // anything (not even the Enter key).
                        exclude = ExcludeWindowsWithoutOverride(overrides, exclude);
                    }

                    result = await MacroBroadcaster.BroadcastKeySequenceAsync(
                        settings.LastMacroText ?? string.Empty,
                        ScheduledMacroPressEnter,
                        ScheduledMacroKeyDelayMs,
                        exclude,
                        () => ct.IsCancellationRequested,
                        overrides,
                        _aliasForPid,
                        skipBootingClients: true,
                        ct: ct);
                }

                if (result.SkippedBusy)
                {
                    // Anti-AFK or a launch had the input; try again on the next tick instead of
                    // waiting a whole interval.
                    nextRunUtc = DateTime.UtcNow.AddSeconds(Math.Min(interval, 5));
                    UpdateMacroSummary(nextRunUtc);
                }
                else if (result.WindowCount > 0)
                {
                    SetStatus($"Scheduled macro sent to {result.Succeeded} of {result.WindowCount} window(s).");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (ArgumentException ex)
            {
                // Bad macro text: report it and wait a full minute before trying again.
                SetStatus("Scheduled macro not sent: " + ex.Message);
                nextRunUtc = DateTime.UtcNow.AddMinutes(1);
                UpdateMacroSummary(nextRunUtc);
            }
            catch (Exception ex)
            {
                SetStatus("Scheduled macro error: " + ex.Message);
            }
        }
    }

    private void UpdateMacroSummary(DateTime nextRunUtc)
    {
        int seconds = Math.Max(0, (int)Math.Ceiling((nextRunUtc - DateTime.UtcNow).TotalSeconds));
        NextMacroSummary = $"in {seconds}s";
    }

    /// <summary>
    /// v2.4: alias -> CustomMacroText for every saved account with a non-blank custom macro.
    /// The Main account is left out while ScheduledMacroExcludeMain is on.
    /// </summary>
    private Dictionary<string, string> BuildMacroOverrides()
    {
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        IReadOnlyList<SavedAccount> accounts;
        try
        {
            accounts = _accountsProvider() ?? Array.Empty<SavedAccount>();
        }
        catch
        {
            return overrides;
        }

        foreach (SavedAccount account in accounts)
        {
            if (account == null ||
                string.IsNullOrWhiteSpace(account.Alias) ||
                string.IsNullOrWhiteSpace(account.CustomMacroText))
            {
                continue;
            }

            if (ScheduledMacroExcludeMain && account.IsMain)
            {
                continue;
            }

            overrides[account.Alias.Trim()] = account.CustomMacroText;
        }

        return overrides;
    }

    /// <summary>
    /// v2.4: Adds every running Roblox process that does not belong to an account in overrides
    /// (including clients this manager did not launch) to the exclusion set.
    /// </summary>
    private ISet<int> ExcludeWindowsWithoutOverride(Dictionary<string, string> overrides, ISet<int>? exclude)
    {
        var result = new HashSet<int>(exclude ?? new HashSet<int>());

        var allowed = new HashSet<int>(_processes.GetTrackedClients()
            .Where(t => !t.Exited && overrides.ContainsKey(t.Alias ?? string.Empty))
            .Select(t => t.Pid));

        foreach (int pid in ProcessHelper.SnapshotRobloxPids())
        {
            if (!allowed.Contains(pid))
            {
                result.Add(pid);
            }
        }

        return result;
    }

    // =====================================================================
    // v2.4: Monitor loop (telemetry, heartbeat, Follow-Main detection)
    // =====================================================================

    private async Task MonitorLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(MonitorInterval, ct);

                AppSettings settings = _settingsProvider();

                // v2.7: System RAM Safety Guard and lifetime stats.
                UpdateRamThrottle(settings);
                TrackLifetimeStatsTick();

                UpdateRollingRestartSummary(settings);
                await TrySendHeartbeatAsync(settings, ct);
                CheckFollowMain(settings, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // One bad pass must never end the loop.
                SetStatus("Automation monitor error: " + ex.Message);
            }
        }
    }

    /// <summary>
    /// v2.4: Works out NextRollingRestartSummary from the tracked clients. Never throws.
    /// </summary>
    private void UpdateRollingRestartSummary(AppSettings settings)
    {
        try
        {
            if (settings.RollingRestartHours <= 0)
            {
                NextRollingRestartSummary = "Off";
                return;
            }

            string? rotating = _currentRotationAlias;
            if (rotating != null)
            {
                NextRollingRestartSummary = $"Rotating {rotating}...";
                return;
            }

            if (RobloxLauncher.IsGlobalCooldownActive)
            {
                NextRollingRestartSummary = "Paused (Global Cooldown)";
                return;
            }

            IReadOnlyList<SavedAccount> accounts = _accountsProvider() ?? Array.Empty<SavedAccount>();
            TimeSpan maxUptime = TimeSpan.FromHours(settings.RollingRestartHours);
            DateTime now = DateTime.UtcNow;

            string? oldestAlias = null;
            TimeSpan oldestUptime = TimeSpan.MinValue;

            foreach (TrackedClient client in _processes.GetTrackedClients())
            {
                if (!IsRotationCandidate(settings, client, accounts, now, out SavedAccount? account) || account == null)
                {
                    continue;
                }

                TimeSpan uptime = now - client.LaunchTime;
                if (uptime > oldestUptime)
                {
                    oldestUptime = uptime;
                    oldestAlias = account.Alias;
                }
            }

            if (oldestAlias == null)
            {
                NextRollingRestartSummary = "Idle (no eligible clients)";
                return;
            }

            TimeSpan remaining = maxUptime - oldestUptime;
            if (remaining <= TimeSpan.Zero)
            {
                NextRollingRestartSummary = "Ready";
                return;
            }

            int hours = (int)remaining.TotalHours;
            int minutes = remaining.Minutes;

            NextRollingRestartSummary = hours == 0 && minutes == 0
                ? $"in <1m ({oldestAlias})"
                : $"in {hours}h {minutes}m ({oldestAlias})";
        }
        catch
        {
            // Telemetry is informational only.
        }
    }

    /// <summary>
    /// v2.4: Posts the Discord farm status heartbeat every DiscordHeartbeatHours while webhook
    /// alerts are on. WebhookNotifier never throws.
    /// </summary>
    private async Task TrySendHeartbeatAsync(AppSettings settings, CancellationToken ct)
    {
        if (!settings.EnableWebhookAlerts ||
            settings.DiscordHeartbeatHours <= 0 ||
            string.IsNullOrWhiteSpace(settings.DiscordWebhookUrl))
        {
            return;
        }

        if (DateTime.UtcNow - _lastHeartbeatUtc < TimeSpan.FromHours(settings.DiscordHeartbeatHours))
        {
            return;
        }

        // Set first, so a slow or failed post is not repeated every 5 seconds.
        _lastHeartbeatUtc = DateTime.UtcNow;

        List<SavedAccount> accounts = (_accountsProvider() ?? Array.Empty<SavedAccount>())
            .Where(a => a != null)
            .ToList();

        List<AccountLiveStatus> statuses = _processes.GetAllAccountLiveStatuses(accounts);

        int onlineCount = statuses.Count(s => s.IsInGame);
        int totalCount = accounts.Count;
        long totalRamMb = statuses.Sum(s => s.RamMb);

        string longestAlias = string.Empty;
        TimeSpan longestUptime = TimeSpan.Zero;
        DateTime now = DateTime.UtcNow;

        foreach (TrackedClient client in _processes.GetTrackedClients())
        {
            if (client.Exited || !_processes.IsAccountRunning(client.Alias))
            {
                continue;
            }

            TimeSpan uptime = now - client.LaunchTime;
            if (uptime > longestUptime)
            {
                longestUptime = uptime;
                longestAlias = client.Alias;
            }
        }

        int quarantinedCount = GetQuarantinedAliases().Count;

        UpdateRollingRestartSummary(settings);
        ct.ThrowIfCancellationRequested();

        await WebhookNotifier.SendFarmHeartbeatAsync(
            settings.DiscordWebhookUrl,
            onlineCount,
            totalCount,
            totalRamMb,
            longestAlias,
            ProcessHelper.FormatUptime(longestUptime),
            quarantinedCount,
            NextRollingRestartSummary);
    }

    // =====================================================================
    // v2.4: Follow-Main sync
    // =====================================================================

    /// <summary>
    /// Watches the IsMain account's game target. When it changes (and Main is past its 25 s boot
    /// grace period), a Follow-Main pass is queued; it starts as soon as no rotation is running,
    /// no client update is running and the global cooldown is over.
    /// </summary>
    private void CheckFollowMain(AppSettings settings, CancellationToken ct)
    {
        if (!settings.EnableFollowMainSync)
        {
            ResetFollowMain();
            _followCallbackWarningShown = false;
            return;
        }

        if (_followMainCallback == null)
        {
            if (!_followCallbackWarningShown)
            {
                _followCallbackWarningShown = true;
                SetStatus("Follow Main is on, but this build has no follow launcher wired up.");
            }

            return;
        }

        IReadOnlyList<SavedAccount> accounts = _accountsProvider() ?? Array.Empty<SavedAccount>();
        SavedAccount? main = accounts.FirstOrDefault(a => a != null && a.IsMain);

        if (main == null)
        {
            ResetFollowMain();
            return;
        }

        if (!string.Equals(main.Alias, _lastObservedMainAlias, StringComparison.OrdinalIgnoreCase))
        {
            ResetFollowMain();
            _lastObservedMainAlias = main.Alias;
        }

        if (!_processes.TryGetAccountCurrentGame(main.Alias, out string currentMainGame) ||
            string.IsNullOrEmpty(currentMainGame))
        {
            return;
        }

        if (!_processes.TryGetTrackedClient(main.Alias, out TrackedClient? mainClient) || mainClient == null ||
            DateTime.UtcNow - mainClient.LaunchTime < BootGrace)
        {
            // Main is still loading: decide once it is past the boot grace period.
            return;
        }

        if (!string.Equals(currentMainGame, _lastObservedMainGame, StringComparison.Ordinal))
        {
            _lastObservedMainGame = currentMainGame;
            _pendingFollowGame = currentMainGame;
            SetStatus($"Follow Main: {main.Alias} is in {mainClient.Target.Describe()}. " +
                      "Running alts will follow one at a time.");
        }

        string? pendingGame = _pendingFollowGame;
        if (pendingGame == null || _followPassActive ||
            RobloxLauncher.IsGlobalCooldownActive || RobloxLauncher.IsUpdatingClient)
        {
            return;
        }

        // Shares the strict one-at-a-time guard with rolling restarts; retried next tick if busy.
        if (Interlocked.CompareExchange(ref _isRotatingActive, 1, 0) != 0)
        {
            return;
        }

        _followPassActive = true;
        _followTask = RunFollowMainPassAsync(main, pendingGame, ct);
    }

    private void ResetFollowMain()
    {
        _lastObservedMainAlias = null;
        _lastObservedMainGame = null;
        _pendingFollowGame = null;
    }

    /// <summary>
    /// Moves every running non-Main alt that is not already in Main's game, one at a time:
    /// local launch guards (global cooldown, quarantine, cookie decryption) are checked, the alt
    /// is closed on purpose, a random 15 to 30 seconds pass (v2.5), the follow
    /// callback launches it, and the pass waits for the new client to be past its boot grace
    /// period before the next alt. The pass stops early when Main moves again, Follow Main is
    /// turned off or the global cooldown starts (the pass is then retried later and skips alts
    /// that already follow). Holds _isRotatingActive for its whole run. Never throws.
    /// </summary>
    private async Task RunFollowMainPassAsync(SavedAccount main, string game, CancellationToken ct)
    {
        int moved = 0;
        int failed = 0;
        bool interrupted = false;

        try
        {
            List<SavedAccount> alts = (_accountsProvider() ?? Array.Empty<SavedAccount>())
                .Where(a => a != null && !a.IsMain &&
                            !string.Equals(a.Alias, main.Alias, StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (SavedAccount alt in alts)
            {
                if (ct.IsCancellationRequested)
                {
                    interrupted = true;
                    break;
                }

                AppSettings settings = _settingsProvider();

                if (!settings.EnableFollowMainSync ||
                    !_processes.TryGetAccountCurrentGame(main.Alias, out string mainGameNow) ||
                    !string.Equals(mainGameNow, game, StringComparison.Ordinal))
                {
                    // Turned off, or Main moved again (the next check queues a new pass).
                    interrupted = true;
                    break;
                }

                if (RobloxLauncher.IsGlobalCooldownActive)
                {
                    interrupted = true;
                    break;
                }

                if (!_processes.IsAccountRunning(alt.Alias) || IsAccountRotating(alt.Alias))
                {
                    continue;
                }

                // v2.6: Follow-Main pauses for an alt outside its scheduled active window or on a
                // coffee break.
                if (IsPausedBySchedule(settings, alt, null))
                {
                    continue;
                }

                if (_processes.TryGetAccountCurrentGame(alt.Alias, out string altGame) &&
                    string.Equals(altGame, game, StringComparison.Ordinal))
                {
                    // Already in Main's game.
                    continue;
                }

                if (!CanDecryptCookie(alt) || GetLaunchBlockReason(alt) != null)
                {
                    // Quarantined or unreadable cookie: leave its running session alone.
                    continue;
                }

                if (!_processes.TryGetTrackedClient(alt.Alias, out TrackedClient? oldClient) || oldClient == null)
                {
                    continue;
                }

                int oldPid = oldClient.Pid;
                SetRotating(alt.Alias, true);

                try
                {
                    SetStatus($"Follow Main: moving {alt.Alias} to {main.Alias}'s game.");

                    bool closed = await _processes.CloseAccountClientGracefullyAsync(alt.Alias);
                    ct.ThrowIfCancellationRequested();

                    if (!closed)
                    {
                        failed++;
                        continue;
                    }

                    // v2.5 spacing: a random 15 to 30 seconds before the replacement launch.
                    await Task.Delay(GetRotationLaunchDelay(settings), ct);

                    // v2.6: its wind-down time passed during the move: leave it as Scheduled Sleep.
                    if (IsPausedBySchedule(_settingsProvider(), alt, null))
                    {
                        MarkScheduledSleep(alt.Alias);
                        continue;
                    }

                    if (GetLaunchBlockReason(alt) != null)
                    {
                        HandOverToAutoRejoin(alt.Alias, oldPid);
                        failed++;

                        if (RobloxLauncher.IsGlobalCooldownActive)
                        {
                            interrupted = true;
                            break;
                        }

                        continue;
                    }

                    bool launched = await FollowLaunchSafelyAsync(alt, main);
                    if (!launched)
                    {
                        HandOverToAutoRejoin(alt.Alias, oldPid);
                        failed++;
                        continue;
                    }

                    if (!await WaitForHealthyClientAsync(alt.Alias, oldPid, ct))
                    {
                        HandOverToAutoRejoin(alt.Alias, oldPid);
                        failed++;
                        continue;
                    }

                    moved++;
                }
                finally
                {
                    SetRotating(alt.Alias, false);
                }
            }

            if (!interrupted && string.Equals(_pendingFollowGame, game, StringComparison.Ordinal))
            {
                _pendingFollowGame = null;
            }

            if (moved > 0 || failed > 0)
            {
                SetStatus(failed == 0
                    ? $"Follow Main: {moved} alt(s) moved to {main.Alias}'s game."
                    : $"Follow Main: {moved} alt(s) moved, {failed} could not be moved (Auto-Rejoin can bring them back).");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stopping.
        }
        catch (Exception ex)
        {
            SetStatus("Follow Main error: " + ex.Message);
        }
        finally
        {
            _followPassActive = false;
            Volatile.Write(ref _isRotatingActive, 0);
        }
    }

    // === FarmAutomationManager.cs | PART 4 OF 5: END ===
    // === FarmAutomationManager.cs | PART 5 OF 5: START ===
    private async Task<bool> FollowLaunchSafelyAsync(SavedAccount alt, SavedAccount main)
    {
        Func<SavedAccount, SavedAccount, Task<bool>>? callback = _followMainCallback;
        if (callback == null)
        {
            return false;
        }

        try
        {
            return await callback(alt, main);
        }
        catch (Exception ex)
        {
            SetStatus($"Follow Main launch of {alt.Alias} failed: {ex.Message}");
            return false;
        }
    }

    // =====================================================================
    // v2.6: Session schedule (staggered daily active hours) and coffee breaks
    // =====================================================================

    /// <summary>
    /// True when the account follows no schedule: the Main account while ExcludeMainFromRestart
    /// is on stays open around the clock. With ExcludeMainFromRestart off, Main follows the
    /// schedule like every alt. (Coffee breaks never apply to Main.)
    /// </summary>
    private static bool IsScheduleExempt(AppSettings settings, SavedAccount? account, TrackedClient? client = null)
    {
        return settings.ExcludeMainFromRestart && (account?.IsMain == true || client?.IsMain == true);
    }

    /// <summary>
    /// Draws the account's random 0 to 35 minute start and stop offsets once per local calendar
    /// day. Call only while holding _stateLock.
    /// </summary>
    private static void EnsureDailyOffsetsNoLock(AccountAutomationState state, DateTime todayLocal)
    {
        if (state.ScheduleOffsetDate == todayLocal)
        {
            return;
        }

        state.ScheduleOffsetDate = todayLocal;
        state.ScheduleStartOffsetMinutes = Random.Shared.Next(0, MaxScheduleOffsetMinutes + 1);
        state.ScheduleStopOffsetMinutes = Random.Shared.Next(0, MaxScheduleOffsetMinutes + 1);
    }

    /// <summary>
    /// True when nowLocal is inside the account's active window for today: from ScheduleStartHour
    /// plus its start offset until ScheduleStopHour plus its stop offset (local time). A start
    /// hour later than the stop hour is an overnight window (for example 20 to 4). Equal hours
    /// mean no window, so the account is always active. Call only while holding _stateLock.
    /// </summary>
    private static bool IsInsideActiveWindowNoLock(AccountAutomationState state, AppSettings settings,
        DateTime nowLocal)
    {
        EnsureDailyOffsetsNoLock(state, nowLocal.Date);

        int startHour = Math.Clamp(settings.ScheduleStartHour, 0, 23);
        int stopHour = Math.Clamp(settings.ScheduleStopHour, 0, 23);

        if (startHour == stopHour)
        {
            return true;
        }

        DateTime start = nowLocal.Date.AddHours(startHour).AddMinutes(state.ScheduleStartOffsetMinutes);
        DateTime stop = nowLocal.Date.AddHours(stopHour).AddMinutes(state.ScheduleStopOffsetMinutes);

        return startHour < stopHour
            ? nowLocal >= start && nowLocal < stop
            : nowLocal >= start || nowLocal < stop;
    }

    /// <summary>
    /// The next time (UTC) the account's active window opens, using today's start offset (a
    /// window that opens tomorrow draws a new offset then, so this is an estimate). Call only
    /// while holding _stateLock.
    /// </summary>
    private static DateTime GetNextWindowStartUtcNoLock(AccountAutomationState state, AppSettings settings,
        DateTime nowLocal)
    {
        EnsureDailyOffsetsNoLock(state, nowLocal.Date);

        int startHour = Math.Clamp(settings.ScheduleStartHour, 0, 23);
        DateTime start = nowLocal.Date.AddHours(startHour).AddMinutes(state.ScheduleStartOffsetMinutes);

        if (start <= nowLocal)
        {
            start = start.AddDays(1);
        }

        return start.ToUniversalTime();
    }

    /// <summary>
    /// Why the account is paused right now, or null when it is not: "Coffee Break (Xm left)"
    /// while its coffee break runs, otherwise "Scheduled Sleep" while EnableSessionSchedule is on
    /// and the account (unless exempt) is outside its active window. resumeUtc is when the pause
    /// is expected to end. Call only while holding _stateLock.
    /// </summary>
    private string? GetPauseNoteNoLock(string alias, AccountAutomationState state, AppSettings settings,
        bool scheduleExempt, DateTime nowUtc, out DateTime resumeUtc)
    {
        resumeUtc = DateTime.MinValue;

        if (_coffeeBreakUntilUtc.TryGetValue(alias ?? string.Empty, out DateTime breakUntil) &&
            nowUtc < breakUntil)
        {
            resumeUtc = breakUntil;
            int minutesLeft = Math.Max(1, (int)Math.Ceiling((breakUntil - nowUtc).TotalMinutes));
            return $"{CoffeeBreakText} ({minutesLeft}m left)";
        }

        if (settings.EnableSessionSchedule && !scheduleExempt)
        {
            DateTime nowLocal = nowUtc.ToLocalTime();

            if (!IsInsideActiveWindowNoLock(state, settings, nowLocal))
            {
                resumeUtc = GetNextWindowStartUtcNoLock(state, settings, nowLocal);
                return ScheduledSleepText;
            }
        }

        return null;
    }

    /// <summary>
    /// True while the account is outside its scheduled active window or on a coffee break.
    /// </summary>
    private bool IsPausedBySchedule(AppSettings settings, SavedAccount account, TrackedClient? client)
    {
        if (settings == null || account == null)
        {
            return false;
        }

        string alias = account.Alias ?? string.Empty;
        bool exempt = IsScheduleExempt(settings, account, client);

        lock (_stateLock)
        {
            if (!settings.EnableSessionSchedule && !_coffeeBreakUntilUtc.ContainsKey(alias))
            {
                return false;
            }

            return GetPauseNoteNoLock(alias, GetState(alias), settings, exempt, DateTime.UtcNow, out _) != null;
        }
    }

    /// <summary>
    /// Marks an account closed by the schedule, so it is relaunched once its window opens.
    /// </summary>
    private void MarkScheduledSleep(string alias)
    {
        lock (_stateLock)
        {
            AccountAutomationState state = GetState(alias);
            state.SleptBySchedule = true;
            state.NextScheduleAttemptUtc = DateTime.MinValue;
        }
    }

    // Clears the scheduled-sleep and coffee break marks once the account is back (or gone).
    private void ClearScheduleMarks(string alias)
    {
        lock (_stateLock)
        {
            if (_states.TryGetValue(alias ?? string.Empty, out AccountAutomationState? state))
            {
                state.SleptBySchedule = false;
                state.AwaitingBreakReturn = false;
                state.NextScheduleAttemptUtc = DateTime.MinValue;
            }

            _coffeeBreakUntilUtc.Remove(alias ?? string.Empty);
        }
    }

    private void DeferScheduleAttempt(string alias)
    {
        lock (_stateLock)
        {
            GetState(alias).NextScheduleAttemptUtc =
                DateTime.UtcNow.AddSeconds(Random.Shared.Next(MinScheduleRetrySeconds, MaxScheduleRetrySeconds + 1));
        }
    }

    // A random 15 to 30 seconds before the next scheduled close, relaunch or coffee break.
    private void SpaceNextScheduleAction(AppSettings settings)
    {
        _nextScheduleActionUtc = DateTime.UtcNow + GetRotationLaunchDelay(settings);
    }

    private bool HasPendingScheduleReturns()
    {
        lock (_stateLock)
        {
            return _states.Values.Any(s => s.SleptBySchedule || s.AwaitingBreakReturn);
        }
    }

    // True while an alt is on a coffee break or has not been relaunched after one yet.
    private bool IsAnyCoffeeBreakActive(DateTime nowUtc)
    {
        lock (_stateLock)
        {
            return _coffeeBreakUntilUtc.Values.Any(until => nowUtc < until) ||
                   _states.Values.Any(s => s.AwaitingBreakReturn);
        }
    }

    private async Task ScheduleLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(ScheduleCheckInterval, ct);
                await TryRunScheduleStepAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // One bad pass must never end the loop.
                SetStatus("Session schedule error: " + ex.Message);
            }
        }
    }

    /// <summary>
    /// One schedule pass, at most one action: first a wind-down close, otherwise a relaunch of an
    /// account whose sleep or coffee break is over, otherwise the start of a coffee break. Holds
    /// the one-account-at-a-time guard shared with Rolling Auto-Restart and Follow-Main, waits
    /// while any client is booting or a launch is pending, and keeps actions 15 to 30 seconds
    /// apart. Accounts put to sleep are still relaunched after the schedule is turned off.
    /// </summary>
    private async Task TryRunScheduleStepAsync(CancellationToken ct)
    {
        AppSettings settings = _settingsProvider();

        if (!settings.EnableSessionSchedule && !settings.EnableRandomCoffeeBreaks && !HasPendingScheduleReturns())
        {
            return;
        }

        if (DateTime.UtcNow < _nextScheduleActionUtc || RobloxLauncher.IsUpdatingClient)
        {
            return;
        }

        IReadOnlyList<SavedAccount> accounts = _accountsProvider() ?? Array.Empty<SavedAccount>();
        List<TrackedClient> clients = _processes.GetTrackedClients();

        if (AnyClientBooting(clients, accounts))
        {
            return;
        }

        // Shares the strict one-at-a-time guard with rolling restarts and Follow-Main.
        if (Interlocked.CompareExchange(ref _isRotatingActive, 1, 0) != 0)
        {
            return;
        }

        try
        {
            if (await TryScheduledWindDownAsync(settings, clients, accounts, ct))
            {
                return;
            }

            if (await TryScheduledReturnAsync(settings, accounts, ct))
            {
                return;
            }

            await TryStartCoffeeBreakAsync(settings, clients, accounts, ct);
        }
        finally
        {
            Volatile.Write(ref _isRotatingActive, 0);
        }
    }

    /// <summary>
    /// Closes one running account that is past its staggered wind-down time (gracefully, through
    /// ProcessHelper.CloseAccountClientGracefullyAsync) and marks it "Scheduled Sleep". Exempt
    /// Main accounts, clients of unsaved accounts and quarantined accounts (which could not come
    /// back without a re-login) are left running. Closing sends nothing to Roblox, so it also
    /// runs during the global cooldown. Returns true when it acted.
    /// </summary>
    private async Task<bool> TryScheduledWindDownAsync(AppSettings settings, List<TrackedClient> clients,
        IReadOnlyList<SavedAccount> accounts, CancellationToken ct)
    {
        if (!settings.EnableSessionSchedule)
        {
            return false;
        }

        DateTime now = DateTime.UtcNow;

        foreach (TrackedClient client in clients)
        {
            if (client.Exited || !_processes.IsAccountRunning(client.Alias) ||
                _processes.HasPendingLaunch(client.Alias))
            {
                continue;
            }

            SavedAccount? account = accounts.FirstOrDefault(a =>
                a != null && string.Equals(a.Alias, client.Alias, StringComparison.OrdinalIgnoreCase));

            if (account == null || IsScheduleExempt(settings, account, client) || IsCookieQuarantined(account))
            {
                continue;
            }

            bool windDown;
            lock (_stateLock)
            {
                AccountAutomationState state = GetState(account.Alias);

                windDown = !state.IsRotating && now >= state.NextScheduleAttemptUtc &&
                           !IsInsideActiveWindowNoLock(state, settings, now.ToLocalTime());
            }

            if (!windDown)
            {
                continue;
            }

            SetStatus($"Session schedule: {account.Alias} is past its wind-down time; closing it.");

            bool closed = await _processes.CloseAccountClientGracefullyAsync(account.Alias);
            ct.ThrowIfCancellationRequested();

            if (!closed)
            {
                DeferScheduleAttempt(account.Alias);
                SetStatus($"Session schedule: {account.Alias} could not be closed; trying again in a few minutes.");
            }
            else
            {
                MarkScheduledSleep(account.Alias);
                SetStatus($"Session schedule: {account.Alias} is now in {ScheduledSleepText}.");
            }

            SpaceNextScheduleAction(settings);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Relaunches one account that this class put to sleep or on a coffee break, once it is
    /// inside its active window, its break is over, its cookie is not quarantined and the global
    /// cooldown is not active. A random 15 to 30 seconds pass first (v2.5 pacing), the launch
    /// guards are checked again, and the pass waits for the new client to pass its 25 s boot grace
    /// period. A relaunch that cannot run is tried again after 2 to 5 minutes. Returns true when
    /// it acted.
    /// </summary>
    private async Task<bool> TryScheduledReturnAsync(AppSettings settings, IReadOnlyList<SavedAccount> accounts,
        CancellationToken ct)
    {
        if (RobloxLauncher.IsGlobalCooldownActive)
        {
            return false;
        }

        DateTime now = DateTime.UtcNow;

        foreach (SavedAccount account in accounts)
        {
            if (account == null)
            {
                continue;
            }

            string alias = account.Alias ?? string.Empty;
            bool fromBreak;

            lock (_stateLock)
            {
                if (!_states.TryGetValue(alias, out AccountAutomationState? state) ||
                    !(state.SleptBySchedule || state.AwaitingBreakReturn) ||
                    state.IsRotating || now < state.NextScheduleAttemptUtc)
                {
                    continue;
                }

                fromBreak = state.AwaitingBreakReturn;
            }

            if (IsPausedBySchedule(settings, account, null))
            {
                // Still asleep or still on its break.
                continue;
            }

            if (_processes.IsAccountRunning(alias))
            {
                // Already back (for example launched by hand).
                ClearScheduleMarks(alias);
                continue;
            }

            if (_processes.HasPendingLaunch(alias))
            {
                continue;
            }

            if (!_processes.TryGetTrackedClient(alias, out TrackedClient? oldClient) || oldClient == null)
            {
                // Nothing to relaunch from (for example the tracking was cleared).
                ClearScheduleMarks(alias);
                continue;
            }

            if (!CanDecryptCookie(account) || GetLaunchBlockReason(account) != null)
            {
                // Quarantined or unreadable cookie: it stays offline; checked again later.
                DeferScheduleAttempt(alias);
                continue;
            }

            int oldPid = oldClient.Pid;

            SetStatus(fromBreak
                ? $"Coffee break over: relaunching {alias} after a short random delay."
                : $"Session schedule: {alias}'s active window opened; relaunching it after a short random delay.");

            // v2.5 pacing: a random 15 to 30 seconds before the launch.
            await Task.Delay(GetRotationLaunchDelay(settings), ct);

            if (IsPausedBySchedule(_settingsProvider(), account, null) || _processes.IsAccountRunning(alias))
            {
                SpaceNextScheduleAction(settings);
                return true;
            }

            bool launched = await GuardedLaunchAsync(account);

            if (!launched)
            {
                DeferScheduleAttempt(alias);
                SetStatus($"{alias} could not be relaunched yet; trying again in a few minutes.");
                SpaceNextScheduleAction(settings);
                return true;
            }

            bool healthy = await WaitForHealthyClientAsync(alias, oldPid, ct);

            // The new client is ours now: if it drops, it is a normal disconnect for Auto-Rejoin.
            ClearScheduleMarks(alias);

            if (healthy)
            {
                lock (_stateLock)
                {
                    AccountAutomationState state = GetState(alias);
                    state.ConsecutiveFailures = 0;
                    state.NextAllowedRejoinUtc = DateTime.MinValue;
                }

                SetStatus(fromBreak ? $"{alias} is back from its coffee break." : $"{alias} is back online on schedule.");
            }
            else
            {
                SetStatus($"{alias} was relaunched, but the new client did not stay up for " +
                          $"{ProcessHelper.BootGraceSeconds} seconds.");
            }

            SpaceNextScheduleAction(settings);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Starts a coffee break for one non-Main alt when no other alt is on one: a running alt
    /// whose continuous uptime passed its own random 3.5 to 6 hour threshold (drawn once per
    /// client) is closed gracefully and stays offline for a random 15 to 30 minutes. Quarantined
    /// alts, and alts outside their active window, are left alone, and no break starts during the
    /// global cooldown (the alt could not come back). Returns true when it acted.
    /// </summary>
    private async Task<bool> TryStartCoffeeBreakAsync(AppSettings settings, List<TrackedClient> clients,
        IReadOnlyList<SavedAccount> accounts, CancellationToken ct)
    {
        DateTime now = DateTime.UtcNow;

        if (!settings.EnableRandomCoffeeBreaks || RobloxLauncher.IsGlobalCooldownActive ||
            IsAnyCoffeeBreakActive(now))
        {
            return false;
        }

        var candidates = new List<(TrackedClient Client, SavedAccount Account)>();

        foreach (TrackedClient client in clients)
        {
            if (client.Exited || client.IsMain || !_processes.IsAccountRunning(client.Alias) ||
                _processes.HasPendingLaunch(client.Alias))
            {
                continue;
            }

            SavedAccount? account = accounts.FirstOrDefault(a =>
                a != null && string.Equals(a.Alias, client.Alias, StringComparison.OrdinalIgnoreCase));

            if (account == null || account.IsMain || IsCookieQuarantined(account) || !CanDecryptCookie(account))
            {
                continue;
            }

            if (IsPausedBySchedule(settings, account, client))
            {
                // Outside its window: the wind-down closes it instead.
                continue;
            }

            TimeSpan uptime = now - client.LaunchTime;
            bool due;

            lock (_stateLock)
            {
                AccountAutomationState state = GetState(account.Alias);

                if (state.CoffeeBreakPid != client.Pid)
                {
                    // A new client: draw its own uptime threshold.
                    state.CoffeeBreakPid = client.Pid;
                    state.CoffeeBreakAfter = TimeSpan.FromMinutes(
                        Random.Shared.Next(MinCoffeeBreakUptimeMinutes, MaxCoffeeBreakUptimeMinutes + 1));
                }

                due = !state.IsRotating && now >= state.NextScheduleAttemptUtc && uptime >= state.CoffeeBreakAfter;
            }

            if (due)
            {
                candidates.Add((client, account));
            }
        }

        if (candidates.Count == 0)
        {
            return false;
        }

        // A random due alt, so the same account is not always first.
        (TrackedClient breakClient, SavedAccount breakAccount) = candidates[Random.Shared.Next(candidates.Count)];
        string alias = breakAccount.Alias ?? string.Empty;
        TimeSpan sessionUptime = DateTime.UtcNow - breakClient.LaunchTime;

        bool closed = await _processes.CloseAccountClientGracefullyAsync(alias);
        ct.ThrowIfCancellationRequested();

        if (!closed)
        {
            DeferScheduleAttempt(alias);
            SetStatus($"Coffee break for {alias} skipped: its client could not be closed.");
            SpaceNextScheduleAction(settings);
            return true;
        }

        int minutes;
        lock (_stateLock)
        {
            DateTime until = DateTime.UtcNow.AddMinutes(Random.Shared.Next(MinCoffeeBreakMinutes, MaxCoffeeBreakMinutes + 1));
            _coffeeBreakUntilUtc[alias] = until;

            AccountAutomationState state = GetState(alias);
            state.AwaitingBreakReturn = true;
            state.NextScheduleAttemptUtc = DateTime.MinValue;

            minutes = Math.Max(1, (int)Math.Ceiling((until - DateTime.UtcNow).TotalMinutes));
        }

        SetStatus($"{alias} is taking a {minutes}-minute coffee break after " +
                  $"{ProcessHelper.FormatUptime(sessionUptime)} online.");

        SpaceNextScheduleAction(settings);
        return true;
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private AppSettings? TryGetSettings()
    {
        try
        {
            return _settingsProvider();
        }
        catch
        {
            return null;
        }
    }

    // Saved accounts by alias (case-insensitive); empty if the provider fails.
    private Dictionary<string, SavedAccount> GetAccountMap()
    {
        var map = new Dictionary<string, SavedAccount>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (SavedAccount account in _accountsProvider() ?? Array.Empty<SavedAccount>())
            {
                if (account != null)
                {
                    map.TryAdd(account.Alias ?? string.Empty, account);
                }
            }
        }
        catch
        {
            // Leave the map empty.
        }

        return map;
    }

    private void SetStatus(string text)
    {
        LastStatus = text;

        try
        {
            _log?.Invoke(text);
        }
        catch
        {
            // Logging must never break the loops.
        }
    }

    /// <summary>
    /// Sends a Discord alert without waiting, only when alerts are on and the URL is valid.
    /// WebhookNotifier never throws.
    /// </summary>
    private void SendAlert(string title, string message, int color)
    {
        AppSettings settings;
        try
        {
            settings = _settingsProvider();
        }
        catch
        {
            return;
        }

        if (!settings.EnableWebhookAlerts || !WebhookNotifier.IsValidWebhookUrl(settings.DiscordWebhookUrl))
        {
            return;
        }

        _ = WebhookNotifier.SendDiscordAlertAsync(settings.DiscordWebhookUrl, title, message, color);
    }
}
// === FarmAutomationManager.cs | PART 5 OF 5: END ===