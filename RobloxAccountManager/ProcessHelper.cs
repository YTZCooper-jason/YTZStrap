// === ProcessHelper.cs | PART 1 OF 8: START ===
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RobloxAccountManager;

public enum MutexStatus
{
    Acquired,
    AlreadyExisted,
    Failed
}

/// <summary>
/// How an account was launched. Auto-Rejoin uses this to put a disconnected account back
/// exactly where it was.
/// </summary>
public enum LaunchMode
{
    Public,
    Private,
    JobId,
    FollowUser
}

/// <summary>
/// Everything needed to repeat a launch: the mode plus its target.
/// Public: PlaceId. Private: PlaceId and LinkCode. JobId: PlaceId and JobId.
/// FollowUser: UserId (PlaceId is 0 because the place is wherever the user is).
/// </summary>
public sealed record LaunchTarget(LaunchMode Mode, long PlaceId, string? LinkCode, string? JobId, long UserId)
{
    public static LaunchTarget Public(long placeId) =>
        new(LaunchMode.Public, placeId, null, null, 0);

    public static LaunchTarget Private(long placeId, string linkCode) =>
        new(LaunchMode.Private, placeId, linkCode, null, 0);

    public static LaunchTarget ForJob(long placeId, string jobId) =>
        new(LaunchMode.JobId, placeId, null, jobId, 0);

    public static LaunchTarget Follow(long userId) =>
        new(LaunchMode.FollowUser, 0, null, null, userId);

    /// <summary>
    /// Short text for status messages, for example "private server for place 123".
    /// </summary>
    public string Describe()
    {
        return Mode switch
        {
            LaunchMode.Private => $"private server for place {PlaceId}",
            LaunchMode.JobId => $"server {JobId} of place {PlaceId}",
            LaunchMode.FollowUser => $"user {UserId}'s game",
            _ => $"place {PlaceId}"
        };
    }

    /// <summary>
    /// Default dashboard name when no saved game name is known, for example "Place 123".
    /// </summary>
    public string DefaultGameName()
    {
        return Mode switch
        {
            LaunchMode.Private => $"Place {PlaceId} (private)",
            LaunchMode.JobId => $"Place {PlaceId} (server)",
            LaunchMode.FollowUser => $"Following user {UserId}",
            _ => $"Place {PlaceId}"
        };
    }
}

/// <summary>
/// A Roblox client that was launched by this manager and matched to an account.
/// </summary>
public sealed class TrackedClient
{
    public string Alias { get; set; } = string.Empty;
    public Process Process { get; set; } = null!;
    public int Pid { get; set; }

    // The exact launch this client came from (used by Auto-Rejoin).
    public LaunchTarget Target { get; set; } = LaunchTarget.Public(0);

    // Convenience copies of the target, kept so older code keeps working.
    public LaunchMode Mode { get; set; } = LaunchMode.Public;
    public long PlaceId { get; set; }
    public string? PrivateLinkCode { get; set; }
    public string? JobId { get; set; }
    public long FollowUserId { get; set; }

    // Remembered so a rejoin behaves like the original launch.
    public bool IsMain { get; set; } = false;
    public bool AutoMinimize { get; set; } = false;

    // When this client's process started (UTC), used for the exact uptime on the dashboard.
    public DateTime LaunchTime { get; set; } = DateTime.UtcNow;

    // What the dashboard shows as the game, for example "Place 123" or a saved game's name.
    public string CurrentGameName { get; set; } = string.Empty;

    public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
    public bool Exited { get; set; } = false;
    public bool ClosedByUser { get; set; } = false;
    public int RejoinStreak { get; set; } = 0;
    public int UnclaimedRejoins { get; set; } = 0;
    public int LaunchFailures { get; set; } = 0;

    // Webhook alert bookkeeping, so each event is reported once.
    public bool DisconnectAlertSent { get; set; } = false;
    public bool GiveUpAlertSent { get; set; } = false;

    // v2.2: Why this client exited, read from its Roblox log by LogAnalyzer when it exited
    // without being closed on purpose. Null while it is running or when it was closed on purpose.
    public DisconnectInfo? LastDisconnect { get; set; } = null;

    // v2.2: Short text of LastDisconnect (for example "Error 277 (Lost Connection)"), kept so the
    // reason survives a rejoin that replaces this client. Empty when unknown.
    public string LastDisconnectReason { get; set; } = string.Empty;

    // v2.5: When this client is next due for Anti-AFK (UTC). Each client gets its own random
    // 4 to 14 minute schedule (v2.6: 4 minutes to ProcessHelper.MaxAntiAfkMinutes; see
    // ProcessHelper.RunAntiAfkPulseAsync), set when it is registered.
    public DateTime NextAntiAfkUtc { get; set; } = ProcessHelper.NextAntiAfkDueUtc();

    // v2.6: Persistent Anti-AFK habit profile. Relative weights (not percentages) for a jump, a
    // tiny W/A/S/D step and a camera nudge, seeded deterministically from Alias when the client
    // is registered (see ProcessHelper.CreateAntiAfkHabit), so each account keeps favoring the
    // same kind of input across launches and rejoins.
    public int JumpWeight { get; set; } = 1;
    public int WasdWeight { get; set; } = 1;
    public int CameraWeight { get; set; } = 1;

    // v2.7: The same moment as LaunchTime (UTC), under the name the watchdog uses for
    // LogAnalyzer.TryDetectLiveDisconnect.
    public DateTime LaunchTimeUtc => LaunchTime;

    // v2.7: Set by the frozen / disconnected popup watchdog just before it closes this client.
    // When the client then exits, Refresh reports this reason (ClientDisconnected,
    // LastDisconnect, LastDisconnectReason) instead of re-reading the log. Null otherwise.
    public DisconnectInfo? WatchdogDisconnect { get; set; } = null;

    // v2.8: True while LogAnalyzer.TryDetectHumanChallenge sees an in-client human verification
    // (captcha / "hold the button") challenge in this client's log. While it is true the window
    // stays full size and at full speed: the Frozen Watchdog, auto-shrinking, Auto-Minimize and
    // Anti-AFK leave it alone, and Eco throttling is kept off. Cleared by Refresh as soon as the
    // challenge is no longer detected.
    public bool NeedsHumanVerification { get; set; } = false;
}

/// <summary>
/// A launch whose RobloxPlayerBeta process has not appeared yet.
/// </summary>
public sealed class PendingLaunch
{
    public string Alias { get; set; } = string.Empty;
    public LaunchTarget Target { get; set; } = LaunchTarget.Public(0);
    public DateTime LaunchedAtUtc { get; set; } = DateTime.UtcNow;
    public HashSet<int> BaselinePids { get; set; } = new();
    public bool IsRejoin { get; set; } = false;
    public int PreviousStreak { get; set; } = 0;
    public bool IsMain { get; set; } = false;
    public bool AutoMinimize { get; set; } = false;

    // Optional dashboard name for this launch (null means use the default).
    public string? GameName { get; set; } = null;

    // Older code reads these two directly.
    public long PlaceId => Target.PlaceId;
    public string? PrivateLinkCode => Target.LinkCode;
}

/// <summary>
/// Result of a refresh: all running RobloxPlayerBeta processes, and how many of them are
/// tracked clients.
/// </summary>
public sealed record ProcessSnapshot(int TotalRunning, int TrackedRunning);

/// <summary>
/// Result of an Anti-AFK pulse. WindowCount is the number of windows that were pulsed (the
/// ones that were not skipped), so Succeeded can never exceed it. Skipped is the number of
/// Roblox windows left alone because you were using them.
/// v2.2: SkippedBusy is true when the whole tick was skipped because input is paused (a client
/// is launching) or InputCoordinator.InputLock was busy (a macro was running).
/// v2.5: NotYetDue is the number of tracked clients the scheduled RunAntiAfkPulseAsync left alone
/// because they were not due yet or were still in their boot grace period. SkippedBusy is also
/// true there when at least one due client had to wait for the input lock.
/// </summary>
public sealed record AntiAfkResult(int WindowCount, int Succeeded, bool Aborted, int Skipped = 0,
    bool SkippedBusy = false, int NotYetDue = 0);

/// <summary>
/// Result of Eco Mode. PriorityChanged and EfficiencyApplied count alt processes that accepted
/// the lower priority and Windows Efficiency Mode, Purged counts Roblox processes whose working
/// set was emptied, and Shrunk counts alt windows that were resized and minimized.
/// WindowsSkipped counts alt windows left untouched (already minimized, already handled, still
/// in their boot grace period, or the window you are using). HardCapped counts alt processes
/// that accepted the hard working set cap. AffinityApplied counts alt processes that are pinned
/// to the Eco CPU cores. Processes younger than the boot grace period are not counted anywhere.
/// </summary>
public sealed record EcoResult(int PriorityChanged, int EfficiencyApplied, int Purged, int Shrunk,
    int WindowsSkipped = 0, int HardCapped = 0, int AffinityApplied = 0);

/// <summary>
/// Result of killing Roblox processes.
/// </summary>
public sealed class KillResult
{
    public int Found { get; set; }
    public int Closed { get; set; }
    public List<string> Failures { get; } = new();
}

/// <summary>
/// Tracks spawned RobloxPlayerBeta processes (for the green status dots, the live dashboard and
/// Auto-Rejoin, including each account's launch mode), sends Discord alerts for disconnects,
/// sends Smart and Stealth Anti-AFK input, keeps the PC awake, trims and purges Roblox memory,
/// runs Eco Mode (low priority, Windows Efficiency Mode, hard working set cap, CPU core pinning,
/// micro windows), shrinks alt windows, auto-minimizes alt windows, arranges and minimizes
/// Roblox windows, and kills Roblox processes (all of them, or only the alts). Eco Mode and
/// Auto-Minimize leave every new process alone for BootGraceSeconds (25 s) so it can finish
/// loading. The ROBLOX_singletonMutex is NOT created here: Program.cs creates and holds it for
/// the lifetime of the app. This class never shows UI. Create one instance per form (on the UI
/// thread) and call it from the UI thread.
/// v2.2: Anti-AFK takes InputCoordinator.InputLock (1-second timeout) and skips the tick when it
/// is busy or input is paused. Unexpected exits are analyzed with LogAnalyzer (ClientDisconnected
/// event, TrackedClient.LastDisconnect). CloseAccountClientGracefullyAsync closes one account's
/// client on purpose (Rolling Auto-Restart) without triggering Auto-Rejoin.
/// v2.5: RunAntiAfkPulseAsync is a scheduled per-account Anti-AFK: every tracked client has its
/// own NextAntiAfkUtc (4 to 14 minutes apart) and gets one varied action (jump, W/A/S/D step or
/// camera nudge) under the input lock when it is due. SendSilentAntiAfk is unchanged.
/// v2.6: alt windows are shrunk to a stable per-account compact 4:3 size (160x120 up to
/// 224x168) instead of one identical size; each tracked client has a persistent habit profile
/// (JumpWeight, WasdWeight, CameraWeight seeded from its alias); about 20% of pulses send a
/// subtle double action; and about 15% of schedules are a natural 16 to 18 minute idle stretch.
/// v2.6: MaxAntiAfkMinutes (5 to 15, default 14) is the upper bound of the standard Anti-AFK
/// window, so each client is due again a random 4 minutes to MaxAntiAfkMinutes after its pulse.
/// v2.6.1: Foreground Auto-Boost. While Eco Mode is on, the alt window you are using gets
/// EcoQoS off, Normal priority and no working set cap (UpdateForegroundBoost, from Refresh and
/// RestoreAndBringToFront), so DWM and Direct3D 11 never stall it or freeze the mouse. Eco
/// passes skip the foreground process and any process focused in the last 5 seconds, and
/// throttle it again on the first pass after that.
/// v2.7: Frozen / Disconnected Popup Watchdog. Every Refresh, after a client's 25 s boot grace
/// period, it is closed (and killed if needed) when it gained less than 50 ms of CPU time in 90
/// continuous seconds while its window is open, or when LogAnalyzer.TryDetectLiveDisconnect
/// finds a disconnect line in its own log while it is still running. Its exit is then reported
/// through the normal disconnect / Auto-Rejoin path with the watchdog's reason. Clients closed on
/// purpose (Coffee Break, Scheduled Sleep, Rolling Restart, Close All) are never touched.
/// v2.8.1: The disconnect log check runs every 5 seconds, and a client on a "Disconnected" or
/// "Kicked" popup is killed at once (with its child processes), not as a close on purpose. From
/// that moment the dashboard shows it as "Disconnected" (not In-Game), and the next Refresh
/// reports its exit to Auto-Rejoin. Clients waiting on a human verification are left alone.
/// v2.8.2: The same 5-second check also kills a client (at least 60 seconds old) whose log has
/// not been written to for 75 seconds (LogAnalyzer.IsLogStaleSince), because a client sitting on
/// a "Disconnected" popup stops writing to its log. Logs are now found by creation time when
/// their name does not hold the PID, so modern hex-named logs are no longer missed.
/// v2.7: SendAltsToSecondaryMonitor puts the shrunk alt windows and the tiled alt windows on
/// the first non-primary monitor when more than one monitor is connected.
/// v2.8: TileAllRobloxWindows lays the windows out as an edge-to-edge N x M grid (cols =
/// ceil(sqrt(N)), rows = ceil(N / cols)) over the target monitor's working area, compensating
/// for the invisible Windows 10/11 resize borders so the visible frames never overlap or leave
/// gaps. Human Verification Auto-Popup: every Refresh, at most every 5 seconds per client,
/// LogAnalyzer.TryDetectHumanChallenge reads the client's log; when a captcha / "hold the
/// button" challenge appears, TrackedClient.NeedsHumanVerification is set, the window is brought
/// to the primary monitor at 1024 x 768 with Eco throttling lifted (RestoreAndBringToFront), and
/// HumanChallengeDetected is raised. While the flag is set the Frozen Watchdog, auto-shrinking,
/// Auto-Minimize and Anti-AFK leave that window alone.
/// </summary>
public sealed class ProcessHelper : IDisposable
{
    public const string RobloxProcessName = "RobloxPlayerBeta";

    // Name of the singleton mutex that Program.cs owns (kept for reference only).
    public const string MutexName = "ROBLOX_singletonMutex";

    // Auto-Rejoin limits.
    public const int MaxRejoinStreak = 5;
    public const int MaxUnclaimedRejoins = 3;
    public const int MaxRejoinFailures = 3;

    // A new Roblox process is left completely alone by Eco Mode (priority, Efficiency Mode, CPU
    // pinning, RAM cap, memory purge, window shrinking) and by Auto-Minimize until it is this
    // many seconds old, so the cap and throttling cannot slow its initial load.
    public const int BootGraceSeconds = 25;

    // v2.6.1: A Roblox process whose window was in the foreground less than this many seconds
    // ago is never throttled, capped or purged, so its Direct3D 11 swap chain buffers stay
    // resident while you click back and forth.
    public const int ForegroundBoostCooldownSeconds = 5;

    // Auto-Minimize waits at least this long after a launch is detected before minimizing a
    // fresh alt, and never minimizes before the boot grace period is over.
    public const int AutoMinimizeDelayMilliseconds = 10000;

    // Auto memory trim runs this often while AutoTrimMemory is on (4 seconds).
    public const int AutoTrimIntervalMilliseconds = 4000;

    // Size of the micro viewport for alt windows (Shrink Alts button). v2.6: no longer used for
    // resizing (see CompactViewportSizes); kept so existing references still compile.
    public const int MicroWindowWidth = 220;
    public const int MicroWindowHeight = 160;

    // Size of the Eco Mode micro window. Windows or Roblox may enforce a larger minimum, in
    // which case the window ends up at that minimum instead. v2.6: the smallest compact size;
    // Eco Mode now uses each account's own CompactViewportSizes entry.
    public const int EcoWindowWidth = 160;
    public const int EcoWindowHeight = 120;

    // Eco Mode hard working set cap for every non-Main process, in megabytes. The maximum is a
    // HARD limit: Windows refuses to keep more than this in physical RAM and pages the rest
    // out. 400 MB keeps alts responsive enough for Anti-AFK input in most games; lower values
    // cause heavy paging, stutter or crashes.
    public const int EcoHardCapMaxMb = 400;
    public const int EcoHardCapMinMb = 100;

    // v2.2: how long an Anti-AFK tick waits for InputCoordinator.InputLock before it is skipped.
    public const int AntiAfkInputLockTimeoutMs = 1000;

    // v2.3: Stealth Anti-AFK holds Space for a random 45 to 110 ms (inclusive) instead of a
    // fixed time, so key timings never repeat exactly.
    public const int AntiAfkMinHoldMs = 45;
    public const int AntiAfkMaxHoldMs = 110;

    // v2.3: Anti-AFK interval jitter. The configured interval is varied by up to 15% either way,
    // and a jittered interval is never longer than 18 minutes, so a pulse always lands well
    // before Roblox's 20-minute idle kick.
    public const int AntiAfkMaxIntervalMinutes = 18;
    public const double AntiAfkIntervalJitterFraction = 0.15;

    // v2.5: Each tracked client is due for Anti-AFK again a random 240 to 840 seconds (4 to 14
    // minutes, inclusive) after its last pulse or its registration. v2.6: the upper bound is now
    // MaxAntiAfkMinutes * 60; AntiAfkMaxGapSeconds is its default (14 minutes) and is kept so
    // existing references still compile.
    public const int AntiAfkMinGapSeconds = 240;
    public const int AntiAfkMaxGapSeconds = 840;

    // v2.6: Allowed range of MaxAntiAfkMinutes (inclusive).
    public const int MaxAntiAfkMinutesLowerBound = 5;
    public const int MaxAntiAfkMinutesUpperBound = 15;

    // v2.7: Frozen / disconnected popup watchdog. A client past its boot grace period that gains
    // less than WatchdogMinCpuGainMs of CPU time in WatchdogFrozenSeconds continuous seconds,
    // while its main window is open, counts as frozen. Each client's own log is checked for a
    // live disconnect at most every WatchdogLogCheckSeconds. A frozen client is asked to close
    // and killed (with its child processes) if it is still running WatchdogCloseWaitMs later.
    // v2.8.1: the log is checked every 5 seconds (was 10), and a client on a "Disconnected" or
    // "Kicked" popup is killed (with its child processes) at once, without asking first.
    public const int WatchdogFrozenSeconds = 90;
    public const int WatchdogMinCpuGainMs = 50;
    public const int WatchdogLogCheckSeconds = 5;
    public const int WatchdogCloseWaitMs = 3000;

    // v2.8.2: Stale log watchdog. A client open at least WatchdogStaleMinUptimeSeconds whose log
    // has not been written to for WatchdogStaleLogSeconds is treated as stuck on a
    // "Disconnected" popup and killed at once. Set EnableStaleLogWatchdog to false to turn only
    // this check off (the disconnect line check keeps running).
    public const int WatchdogStaleLogSeconds = 75;
    public const int WatchdogStaleMinUptimeSeconds = 60;
    public static bool EnableStaleLogWatchdog { get; set; } = true;

    // v2.7: The reason recorded for a client the watchdog closed because it froze.
    public const string FrozenClientSummary = "Frozen / Unresponsive Client (0% CPU)";

    // v2.8: Human Verification Auto-Popup. Each client's log is checked at most this often, and
    // a challenge window is brought up at this size on the primary monitor.
    public const int HumanChallengeCheckSeconds = 5;
    public const int HumanChallengeWindowWidth = 1024;
    public const int HumanChallengeWindowHeight = 768;

    // v2.8: Process ids that are waiting for the user to finish a human verification challenge.
    // Static and locked, because MinimizeAfterDelayAsync is static and runs after an await.
    private static readonly HashSet<int> HumanVerificationPids = new();
    private static readonly object HumanVerificationLock = new();

    private static volatile bool _sendAltsToSecondaryMonitor = false;

    /// <summary>
    /// v2.7: When true and more than one monitor is connected, ShrinkAltWindows (Shrink Alts and
    /// Eco Mode) and TileAllRobloxWindows put the alt windows inside the working area of the
    /// first non-primary monitor. With only one monitor the windows stay on the primary monitor
    /// exactly as before. Set it from AppSettings.SendAltsToSecondaryMonitor. Thread-safe.
    /// </summary>
    public static bool SendAltsToSecondaryMonitor
    {
        get => _sendAltsToSecondaryMonitor;
        set => _sendAltsToSecondaryMonitor = value;
    }

    private static int _maxAntiAfkMinutes = 14;

    /// <summary>
    /// v2.6: The upper bound, in minutes, of the standard randomized Anti-AFK window: each
    /// client is next due a random 240 seconds to MaxAntiAfkMinutes * 60 seconds after its
    /// pulse (inclusive). Set it from the Settings tab's Anti-AFK box. Values are clamped to
    /// 5 to 15, so the standard window never exceeds 15 minutes. The ~15% natural 16 to 18
    /// minute idle stretch is separate and always stays below Roblox's 20-minute idle kick.
    /// Thread-safe.
    /// </summary>
    public static int MaxAntiAfkMinutes
    {
        get => Volatile.Read(ref _maxAntiAfkMinutes);
        set => Volatile.Write(
            ref _maxAntiAfkMinutes,
            Math.Clamp(value, MaxAntiAfkMinutesLowerBound, MaxAntiAfkMinutesUpperBound));
    }

    // v2.6: Natural long-idle stretch. About 15% of schedules wait a random 960 to 1080 seconds
    // (16 to 18 minutes, inclusive) instead, still safely below Roblox's 20-minute idle kick.
    public const double AntiAfkLongIdleChance = 0.15;
    public const int AntiAfkLongIdleMinSeconds = 960;
    public const int AntiAfkLongIdleMaxSeconds = 1080;

    // v2.6: About 20% of pulses send a subtle double action: a first action, then 250 to 550 ms
    // later (inclusive) a jump or a tiny W/A/S/D step, inside the same focus lock.
    public const double AntiAfkDoubleActionChance = 0.20;
    public const int AntiAfkDoubleActionMinGapMs = 250;
    public const int AntiAfkDoubleActionMaxGapMs = 550;

    // v2.6: Compact 4:3 viewports for alt windows. Each account always gets the same one (stable
    // hash of its alias, or of the PID for a window this manager did not launch), so the alts do
    // not all report identical viewport dimensions while staying tiny on screen.
    public static readonly (int Width, int Height)[] CompactViewportSizes =
    {
        (160, 120),
        (176, 132),
        (192, 144),
        (208, 156),
        (224, 168)
    };

    // v2.6: The largest size a window can have and still count as shrunk (micro or compact):
    // the larger of the 220 x 160 micro size and the 224 x 168 largest compact size.
    private const int ShrunkWindowMaxWidth = 224;
    private const int ShrunkWindowMaxHeight = 168;

    // v2.6: Anti-AFK action codes used by the habit profile.
    private const int AntiAfkActionJump = 0;
    private const int AntiAfkActionWasd = 1;
    private const int AntiAfkActionCamera = 2;

    private static readonly TimeSpan PendingLaunchTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan StableRunTime = TimeSpan.FromMinutes(5);

    // ---------- P/Invoke: kernel32 ----------
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

    // Sets working set limits with flags, so the maximum can be a hard limit.
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSizeEx(
        IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize, uint Flags);

    // Returns the previous execution state, or 0 on failure.
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetThreadExecutionState(uint esFlags);

    // Windows 10 1709 and later (Efficiency Mode needs Windows 11 to be shown in Task Manager).
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(
        IntPtr hProcess, int processInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE processInformation, int processInformationSize);

    // ---------- P/Invoke: psapi ----------
    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    // ---------- P/Invoke: user32 ----------
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    // === ProcessHelper.cs | PART 1 OF 8: END ===
    // === ProcessHelper.cs | PART 2 OF 8: START ===
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    // v2.5: Used to check the cursor is over a Roblox window before a camera nudge.
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int nWidth, int nHeight,
        [MarshalAs(UnmanagedType.Bool)] bool bRepaint);

    // v2.4: Moves and resizes a window in one call (RestoreAndBringToFront).
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    // v2.8: The visible frame of a window (without the invisible Windows 10/11 resize borders).
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    private const int SW_SHOWNOACTIVATE = 4;
    private const int SW_SHOW = 5;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;

    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;

    // SetProcessWorkingSetSizeEx flags.
    private const uint QUOTA_LIMITS_HARDWS_MAX_DISABLE = 0x00000004;
    private const uint QUOTA_LIMITS_HARDWS_MAX_ENABLE = 0x00000008;

    // PROCESS_INFORMATION_CLASS value for power throttling, and its structure constants.
    private const int ProcessPowerThrottling = 4;
    private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_SCANCODE = 0x0008;
    private const ushort VK_SPACE = 0x20;
    private const ushort SCAN_SPACE = 0x39;

    // v2.5: Mouse input for the Anti-AFK camera nudge.
    private const uint INPUT_MOUSE = 0;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    /// <summary>
    /// A Roblox window and the process that owns it.
    /// </summary>
    private sealed record RobloxWindow(IntPtr Handle, int Pid);

    // ---------- State ----------
    private readonly Dictionary<string, TrackedClient> _tracked =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly List<PendingLaunch> _pending = new();

    // Cancels pending auto-minimize timers when tracking is torn down.
    private CancellationTokenSource _minimizeCts = new();

    // Auto memory trim (a WinForms timer, so it ticks on the UI thread that created this object).
    private System.Windows.Forms.Timer? _trimTimer;
    private bool _autoTrimMemory = false;

    // Eco Mode: once enabled, every auto-trim also puts newly started alt processes into
    // low priority, Efficiency Mode, CPU core pinning and the hard working set cap (after their
    // boot grace period).
    private bool _ecoActive = false;
    private bool _ecoUseIdlePriority = false;

    // Alt processes that currently carry the hard working set cap. They are purged with
    // EmptyWorkingSet only, so the cap is never reset by SetProcessWorkingSetSize.
    private readonly HashSet<int> _cappedPids = new();

    // Alt processes pinned to the Eco CPU cores (restored to all cores by DisableEcoMode).
    private readonly HashSet<int> _pinnedPids = new();

    // Alt windows Eco Mode has already shrunk and minimized once. They are never touched again,
    // so repeated passes stay silent even if you restore one of them yourself.
    private readonly HashSet<IntPtr> _ecoHandledWindows = new();

    // v2.6.1 Foreground Auto-Boost: alt processes whose Eco throttling was lifted because their
    // window became the foreground window (Eco passes put them back after the cooldown), and
    // the last time each Roblox process was seen in the foreground (UTC).
    private readonly HashSet<int> _boostedPids = new();
    private readonly Dictionary<int, DateTime> _lastForegroundUtc = new();

    // v2.7: Watchdog bookkeeping per tracked process id (see RunClientWatchdog).
    private sealed class WatchdogState
    {
        public TimeSpan CpuBaseline;
        public DateTime BaselineUtc;
        public DateTime NextLogCheckUtc;
        public bool Closing;
    }

    private readonly Dictionary<int, WatchdogState> _watchdog = new();

    // v2.8: When each tracked process id is next due for a human verification check (UTC).
    private readonly Dictionary<int, DateTime> _nextChallengeCheckUtc = new();

    // Keep-awake state (SetThreadExecutionState is per thread, so it is set and cleared on the
    // same UI thread).
    private bool _keepAwake = false;

    // Discord alert settings (see ConfigureWebhook).
    private string _webhookUrl = string.Empty;
    private bool _webhookEnabled = false;

    /// <summary>
    /// Raised on the UI thread after each automatic trim, with the number of processes trimmed.
    /// </summary>
    public event Action<int>? MemoryTrimmed;

    /// <summary>
    /// v2.2: Raised on the UI thread (from Refresh) when a tracked client exits without being
    /// closed on purpose, after its Roblox log was analyzed. Pass the DisconnectInfo on to
    /// FarmAutomationManager.RecordRejoinResult. Handlers must not throw (exceptions are ignored).
    /// </summary>
    public event Action<TrackedClient, DisconnectInfo>? ClientDisconnected;

    /// <summary>
    /// v2.8: Raised on the UI thread (from Refresh) with the account alias and the reason
    /// ("Human Verification Challenge") when a client's log shows an in-client human verification
    /// challenge. The window has already been brought to the front at 1024 x 768 on the primary
    /// monitor. Raised once per challenge. Handlers must not throw (exceptions are ignored).
    /// </summary>
    public event Action<string, string>? HumanChallengeDetected;

    /// <summary>
    /// Phase 2 (Strap Launcher): raised on the UI thread (from Refresh, after the watchdog ran)
    /// when the number of running RobloxPlayerBeta processes drops from one or more to zero.
    /// Form1 uses it to let AssetModManager switch content\ back from the Multi-Alt potato set.
    /// It only observes; tracking, the 75 s stale-log check and Auto-Rejoin are unchanged.
    /// Handlers must not throw (exceptions are ignored).
    /// </summary>
    public event Action? AllClientsClosed;

    // Phase 2: running RobloxPlayerBeta count seen by the previous Refresh (-1 before the first).
    private int _lastRobloxProcessCount = -1;

    /// <summary>
    /// Phase 4: RobloxPlayerBeta processes seen by the last Refresh (0 before the first). Used by
    /// the Safe Mode launch to warn that running clients share the content folder.
    /// </summary>
    public int LastRobloxProcessCount => Math.Max(0, Volatile.Read(ref _lastRobloxProcessCount));

    // =====================================================================
    // Mutex (owned by Program.cs)
    // =====================================================================

    /// <summary>
    /// Always true: the ROBLOX_singletonMutex is created and held by Program.cs for the lifetime
    /// of the app, not by this class.
    /// </summary>
    public bool HasMutex => true;

    /// <summary>
    /// Kept so existing callers still compile. This class no longer creates the
    /// ROBLOX_singletonMutex (Program.cs does), so there is nothing to acquire and no
    /// "already exists" case to report. It always returns Acquired with win32Error 0.
    /// </summary>
    public MutexStatus AcquireMutex(out int win32Error)
    {
        win32Error = 0;
        return MutexStatus.Acquired;
    }

    /// <summary>
    /// Does nothing. Program.cs owns the mutex, so closing a form or using the kill switch
    /// never releases it from here; it ends with the process.
    /// </summary>
    public void ReleaseMutex()
    {
    }

    // =====================================================================
    // Boot grace period
    // =====================================================================

    /// <summary>
    /// True while the process is younger than BootGraceSeconds, measured as
    /// (DateTime.Now - process.StartTime).TotalSeconds. If the start time cannot be read (access
    /// denied or the process just exited) it returns false, so such a process is handled normally
    /// instead of being skipped forever.
    /// </summary>
    private static bool IsInBootGrace(Process process)
    {
        try
        {
            return (DateTime.Now - process.StartTime).TotalSeconds < BootGraceSeconds;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Same as IsInBootGrace, looked up by process id.
    /// </summary>
    private static bool IsPidInBootGrace(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return IsInBootGrace(process);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Milliseconds left of the process's boot grace period, or 0 if it is over (or the start
    /// time cannot be read).
    /// </summary>
    private static int RemainingGraceMilliseconds(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            double age = (DateTime.Now - process.StartTime).TotalSeconds;
            double left = BootGraceSeconds - age;

            return left > 0 ? (int)Math.Ceiling(left * 1000) : 0;
        }
        catch
        {
            return 0;
        }
    }

    // =====================================================================
    // Keep PC awake
    // =====================================================================

    /// <summary>
    /// True while the keep-awake request is active.
    /// </summary>
    public bool KeepAwakeEnabled => _keepAwake;

    /// <summary>
    /// Stops Windows from going to sleep (enable = true) or lets it sleep again (enable = false)
    /// using SetThreadExecutionState: ES_CONTINUOUS | ES_SYSTEM_REQUIRED when enabled, and
    /// ES_CONTINUOUS alone when disabled. The screen may still turn off; only system sleep is
    /// blocked. The setting belongs to the calling thread, so call this on the UI thread both
    /// to enable and to disable. Returns false if Windows rejected the request.
    /// </summary>
    public bool SetKeepAwake(bool enable)
    {
        uint previous = SetThreadExecutionState(
            enable ? (ES_CONTINUOUS | ES_SYSTEM_REQUIRED) : ES_CONTINUOUS);

        if (previous == 0)
        {
            return false;
        }

        _keepAwake = enable;
        return true;
    }

    // =====================================================================
    // Discord alerts
    // =====================================================================

    /// <summary>
    /// Sets the Discord webhook used for alerts. Call it when settings load and whenever the
    /// URL or the "Enable alerts" setting changes (AppSettings.DiscordWebhookUrl and
    /// AppSettings.EnableWebhookAlerts). Alerts are only sent while enabled is true and the URL
    /// is a valid Discord webhook address.
    /// </summary>
    public void ConfigureWebhook(string? webhookUrl, bool enabled)
    {
        _webhookUrl = (webhookUrl ?? string.Empty).Trim();
        _webhookEnabled = enabled;
    }

    /// <summary>
    /// Phase 8: true while the rich disconnect / freeze alert is on, so the plain "Account
    /// disconnected" embed is not sent as well. Rejoin-failed alerts are unaffected.
    /// </summary>
    public bool SuppressDisconnectAlert { get; set; }

    private bool WebhookReady =>
        _webhookEnabled && WebhookNotifier.IsValidWebhookUrl(_webhookUrl);

    /// <summary>
    /// Sends an alert without waiting for it. WebhookNotifier never throws, so a failed or
    /// offline alert can never disturb the monitor.
    /// </summary>
    private void SendAlert(string title, string message, int color)
    {
        if (!WebhookReady)
        {
            return;
        }

        _ = WebhookNotifier.SendDiscordAlertAsync(_webhookUrl, title, message, color);
    }

    private static string DescribeUptime(TrackedClient client)
    {
        TimeSpan uptime = DateTime.UtcNow - client.LaunchTime;
        return FormatUptime(uptime < TimeSpan.Zero ? TimeSpan.Zero : uptime);
    }

    /// <summary>
    /// Sends the "disconnected" alert for a client that exited without being closed on purpose.
    /// Sent once per client.
    /// </summary>
    private void AlertDisconnected(TrackedClient client)
    {
        if (client.DisconnectAlertSent)
        {
            return;
        }

        client.DisconnectAlertSent = true;

        // Phase 8: the rich "Disconnect / freeze" alert (Form1, Sessions & Discord) replaces this one.
        if (SuppressDisconnectAlert)
        {
            return;
        }

        DisconnectInfo? info = client.LastDisconnect;
        string reason = info != null && !string.IsNullOrEmpty(info.ErrorCode)
            ? $"\nReason: {info.Summary}"
            : string.Empty;

        if (info?.IsTaintOrSecurityBlock == true)
        {
            reason += "\nThis is a security block. Auto-Rejoin should pause this account instead of rejoining.";
        }

        SendAlert(
            "Account disconnected",
            $"**{client.Alias}** left the game ({client.CurrentGameName}) after {DescribeUptime(client)}.{reason}",
            info?.IsTaintOrSecurityBlock == true ? WebhookNotifier.ColorError : WebhookNotifier.ColorWarning);
    }

    /// <summary>
    /// Sends the "could not rejoin" alert for an account, with a reason such as the launch error.
    /// Call this when a rejoin launch fails for good; the Form1 Auto-Rejoin loop can pass the
    /// message it already shows. Sent once per client.
    /// </summary>
    public void NotifyRejoinFailed(TrackedClient client, string reason)
    {
        if (client.GiveUpAlertSent)
        {
            return;
        }

        client.GiveUpAlertSent = true;

        SendAlert(
            "Auto-Rejoin failed",
            $"**{client.Alias}** could not rejoin {client.CurrentGameName}.\n{reason}",
            WebhookNotifier.ColorError);
    }
    // =====================================================================
    // Safe process helpers
    // =====================================================================

    private static bool SafeHasExited(Process? process)
    {
        if (process == null) return true;

        try
        {
            return process.HasExited;
        }
        catch
        {
            // Access denied or already disposed.
            return true;
        }
    }

    private static int SafeId(Process process)
    {
        try { return process.Id; }
        catch { return -1; }
    }

    private static DateTime SafeStartTime(Process process)
    {
        try { return process.StartTime; }
        catch { return DateTime.MaxValue; }
    }

    /// <summary>
    /// The PIDs of every RobloxPlayerBeta process running right now.
    /// </summary>
    public static HashSet<int> SnapshotRobloxPids()
    {
        var pids = new HashSet<int>();
        Process[] processes = Array.Empty<Process>();

        try
        {
            processes = RobloxProcessIdentity.GetGameProcesses();
            foreach (var p in processes)
            {
                int id = SafeId(p);
                if (id >= 0) pids.Add(id);
            }
        }
        catch
        {
            // Ignore; an empty baseline is acceptable.
        }
        finally
        {
            foreach (var p in processes)
            {
                p.Dispose();
            }
        }

        return pids;
    }

    /// <summary>
    /// The process ids of the tracked Main account's running clients.
    /// </summary>
    private HashSet<int> GetMainPids()
    {
        // v1.9: an eco pass running on a worker uses the snapshot taken on the UI thread.
        EcoSnapshot? snapshot = t_ecoSnapshot;
        if (snapshot != null) return new HashSet<int>(snapshot.MainPids);

        var pids = new HashSet<int>(
            _tracked.Values.Where(t => t.IsMain && !t.Exited).Select(t => t.Pid));

        // v1.9: Solo Strap launches (and Solo browser links) are protected Main clients too.
        pids.UnionWith(ProcessTuner.GetProtectedMainPids());

        // v3.0: RobloxPlayerBeta Compatibility Mode clients are left alone like Main clients (no Eco,
        // cap, trim, foreground boost or window shrink).
        pids.UnionWith(ProcessTuner.GetUntouchedPids());
        return pids;
    }

    // =====================================================================
    // v1.9: Eco passes off the UI thread
    // =====================================================================

    /// <summary>v1.9: what an eco pass needs from the tracked clients, captured on the UI thread.</summary>
    public sealed record EcoSnapshot(HashSet<int> MainPids, HashSet<int> TrackedPids, Dictionary<int, string> AliasByPid, HashSet<int> VerificationPids);

    [ThreadStatic]
    private static EcoSnapshot? t_ecoSnapshot;

    private readonly object _ecoGate = new();

    /// <summary>v1.9: call on the UI thread, then hand the result to RunEcoPassWithSnapshot on a worker.</summary>
    public EcoSnapshot CaptureEcoSnapshot()
    {
        var tracked = _tracked.Values.Where(t => !t.Exited && t.Pid > 0).ToList();
        return new EcoSnapshot(
            GetMainPids(),
            new HashSet<int>(tracked.Select(t => t.Pid)),
            tracked.GroupBy(t => t.Pid).ToDictionary(g => g.Key, g => g.First().Alias),
            new HashSet<int>(tracked.Where(t => t.NeedsHumanVerification).Select(t => t.Pid)));
    }

    /// <summary>
    /// v1.9: EnableEcoModeAndPurgeMemory on a thread-pool worker (priority, EcoQoS, affinity,
    /// window shrinking and EmptyWorkingSet never block the WinForms message pump). Uses only the
    /// snapshot for tracked-client data. One pass at a time.
    /// </summary>
    public EcoResult RunEcoPassWithSnapshot(EcoSnapshot snapshot, bool useIdlePriority = false)
    {
        lock (_ecoGate)
        {
            t_ecoSnapshot = snapshot;
            try
            {
                return EnableEcoModeAndPurgeMemory(useIdlePriority);
            }
            finally
            {
                t_ecoSnapshot = null;
            }
        }
    }
    /// <summary>
    /// Every running RobloxPlayerBeta process that has a main window, with its process id, in
    /// a stable order (by process id) and with no duplicate windows.
    /// </summary>
    private static List<RobloxWindow> GetRobloxWindows()
    {
        var windows = new List<RobloxWindow>();
        Process[] processes = Array.Empty<Process>();

        try
        {
            processes = RobloxProcessIdentity.GetGameProcesses();

            foreach (var process in processes.OrderBy(p => SafeId(p)))
            {
                try
                {
                    process.Refresh();
                    IntPtr hWnd = process.MainWindowHandle;

                    if (hWnd != IntPtr.Zero && IsWindow(hWnd) && !windows.Any(w => w.Handle == hWnd))
                    {
                        windows.Add(new RobloxWindow(hWnd, process.Id));
                    }
                }
                catch (InvalidOperationException)
                {
                    // Process exited between enumeration and inspection; skip it.
                }
                catch (Win32Exception)
                {
                    // Window information not available for this process; skip it.
                }
            }
        }
        catch
        {
            // Ignore enumeration failures; an empty list is acceptable.
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return windows;
    }

    private static List<IntPtr> GetRobloxWindowHandles()
    {
        return GetRobloxWindows().Select(w => w.Handle).ToList();
    }

    // =====================================================================
    // Tracking (green status dots, dashboard and Auto-Rejoin)
    // =====================================================================

    /// <summary>
    /// A snapshot copy of the tracked clients, safe to loop over while tracking changes.
    /// </summary>
    public List<TrackedClient> GetTrackedClients()
    {
        return _tracked.Values.ToList();
    }

    public bool TryGetTrackedClient(string alias, out TrackedClient? client)
    {
        bool found = _tracked.TryGetValue(alias, out var c);
        client = c;
        return found;
    }

    /// <summary>
    /// True when the account has a tracked client whose process is still running.
    /// </summary>
    public bool IsAccountRunning(string alias)
    {
        return _tracked.TryGetValue(alias, out var client) &&
               !client.Exited &&
               !SafeHasExited(client.Process);
    }

    /// <summary>
    /// Changes the game name the dashboard shows for a running account (for example to a saved
    /// game's name). Returns false if the account is not tracked.
    /// </summary>
    public bool SetGameName(string alias, string gameName)
    {
        if (!_tracked.TryGetValue(alias, out var client))
        {
            return false;
        }

        client.CurrentGameName = (gameName ?? string.Empty).Trim();
        return true;
    }

    /// <summary>
    /// Registers a launch so Refresh can attach the new RobloxPlayerBeta process to the account.
    /// baselinePids are the PIDs that existed before the launch. This older overload registers a
    /// public launch (linkCode null) or a private server launch (linkCode set), without
    /// auto-minimize.
    /// </summary>
    public void AddPendingLaunch(string alias, long placeId, string? linkCode,
        HashSet<int> baselinePids, bool isRejoin, int previousStreak)
    {
        LaunchTarget target = string.IsNullOrEmpty(linkCode)
            ? LaunchTarget.Public(placeId)
            : LaunchTarget.Private(placeId, linkCode);

        AddPendingLaunch(alias, target, baselinePids, isRejoin, previousStreak, false, false, null);
    }

    /// <summary>
    /// Registers a launch of any mode (Public, Private, JobId or FollowUser). The target is
    /// remembered so Auto-Rejoin can repeat exactly this launch.
    /// If autoMinimize is true and isMain is false, the window is minimized once the process is
    /// at least BootGraceSeconds (25 s) old and AutoMinimizeDelayMilliseconds have passed since
    /// it was detected.
    /// gameName is what the dashboard shows (null uses a default such as "Place 123"; a rejoin
    /// with no name keeps the previous name).
    /// </summary>
    public void AddPendingLaunch(string alias, LaunchTarget target, HashSet<int> baselinePids,
        bool isRejoin = false, int previousStreak = 0, bool autoMinimize = false, bool isMain = false,
        string? gameName = null)
    {
        _pending.Add(new PendingLaunch
        {
            Alias = alias,
            Target = target,
            LaunchedAtUtc = DateTime.UtcNow,
            BaselinePids = baselinePids,
            IsRejoin = isRejoin,
            PreviousStreak = previousStreak,
            IsMain = isMain,
            AutoMinimize = autoMinimize,
            GameName = string.IsNullOrWhiteSpace(gameName) ? null : gameName.Trim()
        });
    }

    /// <summary>
    /// Same as the overload above, but reads the alias and the IsMain flag from the saved
    /// account, so the main account is never auto-minimized.
    /// </summary>
    public void AddPendingLaunch(SavedAccount account, LaunchTarget target, HashSet<int> baselinePids,
        bool isRejoin = false, int previousStreak = 0, bool autoMinimize = false, string? gameName = null)
    {
        AddPendingLaunch(account.Alias, target, baselinePids, isRejoin, previousStreak,
            autoMinimize, account.IsMain, gameName);
    }

    public bool HasPendingLaunch(string alias)
    {
        return _pending.Any(p => string.Equals(p.Alias, alias, StringComparison.OrdinalIgnoreCase));
    }

    public void ClearPendingLaunches()
    {
        _pending.Clear();
    }

    /// <summary>
    /// Keeps tracking attached to an account after it is renamed.
    /// </summary>
    public void RenameAccount(string oldAlias, string newAlias)
    {
        if (string.Equals(oldAlias, newAlias, StringComparison.Ordinal))
        {
            return;
        }

        if (_tracked.TryGetValue(oldAlias, out var client))
        {
            _tracked.Remove(oldAlias);
            client.Alias = newAlias;
            _tracked[newAlias] = client;
        }

        foreach (var pending in _pending.Where(p =>
                     string.Equals(p.Alias, oldAlias, StringComparison.OrdinalIgnoreCase)))
        {
            pending.Alias = newAlias;
        }
    }

    /// <summary>
    /// Stops tracking an account (for example when it is deleted). The Roblox window itself,
    /// if any, is left alone.
    /// </summary>
    public void StopTracking(string alias)
    {
        if (_tracked.TryGetValue(alias, out var client))
        {
            try { client.Process?.Dispose(); } catch { }
            _tracked.Remove(alias);
        }

        _pending.RemoveAll(p => string.Equals(p.Alias, alias, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Marks every tracked client as closed on purpose, so Auto-Rejoin does not bring it back.
    /// </summary>
    public void MarkAllClosedByUser()
    {
        foreach (var client in _tracked.Values)
        {
            client.ClosedByUser = true;
        }
    }

    // === ProcessHelper.cs | PART 2 OF 8: END ===
    // === ProcessHelper.cs | PART 3 OF 8: START ===
    /// <summary>
    /// Marks clients that already exited as closed on purpose. Used when Auto-Rejoin is turned
    /// on, so clients that were gone beforehand are not rejoined.
    /// </summary>
    public void MarkExitedClientsClosedByUser()
    {
        foreach (var client in _tracked.Values.Where(t => t.Exited))
        {
            client.ClosedByUser = true;
        }
    }

    /// <summary>
    /// A client that could not be killed is still running, so a later crash should still rejoin.
    /// </summary>
    public void MarkPidStillRunning(int pid)
    {
        foreach (var client in _tracked.Values.Where(t => t.Pid == pid))
        {
            client.ClosedByUser = false;
        }
    }

    // =====================================================================
    // v2.2: Intentional close (Rolling Auto-Restart)
    // =====================================================================

    /// <summary>
    /// Marks the tracked client with this process id as closed on purpose, so its exit is not
    /// analyzed, not alerted and not rejoined. Returns false if no tracked client has that PID.
    /// Use MarkPidStillRunning to undo it if the close then fails.
    /// </summary>
    public bool MarkProcessIntentionalClose(int pid)
    {
        bool found = false;

        foreach (var client in _tracked.Values.Where(t => t.Pid == pid))
        {
            client.ClosedByUser = true;
            found = true;
        }

        return found;
    }

    /// <summary>
    /// Closes one account's tracked client on purpose: it is marked as closed first (so
    /// Auto-Rejoin, the disconnect alert and log analysis ignore it), then its main window is
    /// asked to close, and it is force-killed (with its child processes) if it is still running
    /// after forceKillAfterMs (5 seconds by default). Pending launches of the account are left
    /// alone, so a relaunch can be registered right after. Returns true when the client is gone
    /// (or was not running). If it could not be closed, the mark is undone so a later crash is
    /// still rejoined, and false is returned. Never throws. Call from the UI thread.
    /// </summary>
    public async Task<bool> CloseAccountClientGracefullyAsync(string alias, int forceKillAfterMs = 5000)
    {
        if (LiveClientGuard.BackgroundTuneDisabled) return false; // Phase 9: --no-background-tune.

        if (!_tracked.TryGetValue(alias ?? string.Empty, out TrackedClient? client))
        {
            return true;
        }

        if (client.Exited || SafeHasExited(client.Process))
        {
            // Not running: still mark it, so a late Refresh does not report it as a crash.
            client.ClosedByUser = true;
            return true;
        }

        int pid = client.Pid;
        MarkProcessIntentionalClose(pid);

        Process process = client.Process;

        try
        {
            process.CloseMainWindow();
        }
        catch (InvalidOperationException)
        {
            // Already exited.
            return true;
        }
        catch
        {
            // Could not ask nicely; the kill below still runs.
        }

        if (await WaitForProcessExitAsync(process, Math.Max(0, forceKillAfterMs)))
        {
            return true;
        }

        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            return true;
        }
        catch
        {
            // Access denied or not supported; checked below.
        }

        if (await WaitForProcessExitAsync(process, 3000))
        {
            return true;
        }

        MarkPidStillRunning(pid);
        return false;
    }

    /// <summary>
    /// Waits up to timeoutMs for a process to exit. True when it exited. Never throws.
    /// </summary>
    private static async Task<bool> WaitForProcessExitAsync(Process process, int timeoutMs)
    {
        if (SafeHasExited(process))
        {
            return true;
        }

        if (timeoutMs <= 0)
        {
            return SafeHasExited(process);
        }

        using var cts = new CancellationTokenSource(timeoutMs);

        try
        {
            await process.WaitForExitAsync(cts.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return SafeHasExited(process);
        }
        catch
        {
            return SafeHasExited(process);
        }
    }

    // =====================================================================
    // v2.2: Disconnect log analysis
    // =====================================================================

    /// <summary>
    /// The last analyzed disconnect of an account, or null if none is known.
    /// </summary>
    public DisconnectInfo? GetLastDisconnect(string alias)
    {
        return _tracked.TryGetValue(alias ?? string.Empty, out TrackedClient? client)
            ? client.LastDisconnect
            : null;
    }

    /// <summary>
    /// Reads why a tracked client exited (LogAnalyzer reads only the last 8 KB of its log,
    /// shared read-only), stores it on the client and reports a version mismatch to
    /// RobloxLauncher so the next launch can update the client first. Never throws.
    /// </summary>
    private static DisconnectInfo AnalyzeUnexpectedExit(TrackedClient client)
    {
        DisconnectInfo info;

        try
        {
            info = LogAnalyzer.AnalyzeProcessExit(client.Pid, client.LaunchTime);
        }
        catch
        {
            info = new DisconnectInfo();
        }

        client.LastDisconnect = info;
        client.LastDisconnectReason = string.IsNullOrEmpty(info.ErrorCode) ? string.Empty : info.Summary;

        if (info.IsVersionMismatch)
        {
            RobloxLauncher.ReportVersionMismatch();
        }

        return info;
    }

    private void RaiseClientDisconnected(TrackedClient client, DisconnectInfo info)
    {
        try
        {
            ClientDisconnected?.Invoke(client, info);
        }
        catch
        {
            // A faulty handler must never break the monitor.
        }
    }

    private void ClaimProcess(PendingLaunch pending, Process process)
    {
        string? previousGameName = null;
        string previousDisconnectReason = string.Empty;

        if (_tracked.TryGetValue(pending.Alias, out var old))
        {
            previousGameName = old.CurrentGameName;
            previousDisconnectReason = old.LastDisconnectReason;
            try { old.Process?.Dispose(); } catch { }
            _tracked.Remove(pending.Alias);
        }

        LaunchTarget target = pending.Target;
        int pid = SafeId(process);

        // The exact start time of the process, so the dashboard uptime is accurate.
        DateTime started = SafeStartTime(process);
        DateTime launchTime = started == DateTime.MaxValue ? DateTime.UtcNow : started.ToUniversalTime();

        if (launchTime > DateTime.UtcNow)
        {
            launchTime = DateTime.UtcNow;
        }

        string gameName = pending.GameName
            ?? (pending.IsRejoin && !string.IsNullOrWhiteSpace(previousGameName) ? previousGameName : null)
            ?? target.DefaultGameName();

        // v2.6: the account's persistent Anti-AFK habit profile.
        (int jumpWeight, int wasdWeight, int cameraWeight) = CreateAntiAfkHabit(pending.Alias);

        _tracked[pending.Alias] = new TrackedClient
        {
            Alias = pending.Alias,
            Process = process,
            Pid = pid,
            Target = target,
            Mode = target.Mode,
            PlaceId = target.PlaceId,
            PrivateLinkCode = target.LinkCode,
            JobId = target.JobId,
            FollowUserId = target.UserId,
            IsMain = pending.IsMain,
            AutoMinimize = pending.AutoMinimize,
            LaunchTime = launchTime,
            CurrentGameName = gameName,
            StartedAtUtc = DateTime.UtcNow,
            Exited = false,
            ClosedByUser = false,
            RejoinStreak = pending.IsRejoin ? pending.PreviousStreak + 1 : 0,
            UnclaimedRejoins = 0,
            LaunchFailures = 0,
            LastDisconnectReason = previousDisconnectReason,
            NextAntiAfkUtc = NextAntiAfkDueUtc(),
            JumpWeight = jumpWeight,
            WasdWeight = wasdWeight,
            CameraWeight = cameraWeight
        };

        // Alt accounts can minimize themselves once they have finished their initial load.
        if (pending.AutoMinimize && !pending.IsMain && pid >= 0)
        {
            _ = MinimizeAfterDelayAsync(pid, AutoMinimizeDelayMilliseconds, _minimizeCts.Token);
        }
    }

    /// <summary>
    /// Waits, then minimizes the main window of a Roblox process (ShowWindow with SW_MINIMIZE).
    /// It waits for the normal delay AND for the process's boot grace period (BootGraceSeconds,
    /// measured from the process start time), whichever ends later, so a window never minimizes
    /// before it has finished its initial load. The process is looked up again by id, so it does
    /// not matter if the tracked Process object was disposed meanwhile. If the window does not
    /// exist yet it retries a few times. Never throws.
    /// </summary>
    private static async Task MinimizeAfterDelayAsync(int pid, int delayMilliseconds, CancellationToken token)
    {
        if (LiveClientGuard.BackgroundTuneDisabled) return; // Phase 9: --no-background-tune.

        try
        {
            await Task.Delay(delayMilliseconds, token);

            // Not before the boot grace period is over.
            int remainingGrace = RemainingGraceMilliseconds(pid);

            if (remainingGrace > 0)
            {
                await Task.Delay(remainingGrace, token);
            }

            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    using Process process = Process.GetProcessById(pid);

                    // The id could have been reused by another program.
                    if (process.HasExited ||
                        !RobloxProcessIdentity.IsGameProcessName(process.ProcessName))
                    {
                        return;
                    }

                    // v2.8: never minimize a window waiting on a human verification challenge.
                    // v1.9: nor a protected Main client (Solo Strap launch).
                    if (IsPidAwaitingHumanVerification(pid) || ProcessTuner.IsProtectedMain(pid) || ProcessTuner.IsUntouchedClient(pid)) // v3.0
                    {
                        return;
                    }

                    process.Refresh();
                    IntPtr hWnd = process.MainWindowHandle;

                    if (hWnd != IntPtr.Zero && IsWindow(hWnd))
                    {
                        ShowWindow(hWnd, SW_MINIMIZE);
                        return;
                    }
                }
                catch (ArgumentException)
                {
                    // The process is gone.
                    return;
                }
                catch (Exception)
                {
                    // Could not inspect it this time; try again below.
                }

                await Task.Delay(3000, token);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
        catch
        {
            // Auto-minimize is best effort and must never crash the app.
        }
    }

    /// <summary>
    /// Updates exit state of tracked clients and matches newly spawned RobloxPlayerBeta
    /// processes to pending launches (oldest first). Returns null if processes could not be
    /// enumerated. Clients started outside the manager are never claimed. When a tracked client
    /// is found to have exited without being closed on purpose, a Discord alert is sent (if
    /// alerts are enabled).
    /// </summary>
    public ProcessSnapshot? Refresh()
    {
        Process[] all;
        try
        {
            all = RobloxProcessIdentity.GetGameProcesses();
        }
        catch
        {
            return null;
        }

        var claimed = new HashSet<Process>();

        try
        {
            foreach (var client in _tracked.Values)
            {
                if (!client.Exited && SafeHasExited(client.Process))
                {
                    client.Exited = true;

                    // Closed by Close All, Close All Alts, the kill switch or a Rolling
                    // Auto-Restart is marked first, so this only reports clients that
                    // disappeared on their own.
                    if (!client.ClosedByUser)
                    {
                        // v2.7: a client the watchdog closed keeps the watchdog's reason.
                        DisconnectInfo info = client.WatchdogDisconnect != null
                            ? ApplyWatchdogDisconnect(client, client.WatchdogDisconnect)
                            : AnalyzeUnexpectedExit(client);
                        AlertDisconnected(client);
                        RaiseClientDisconnected(client, info);
                    }
                }
            }

            _pending.RemoveAll(p => DateTime.UtcNow - p.LaunchedAtUtc > PendingLaunchTimeout);

            if (_pending.Count > 0)
            {
                var trackedPids = new HashSet<int>(
                    _tracked.Values.Where(t => !t.Exited).Select(t => t.Pid));

                var candidates = all
                    .Where(p => !trackedPids.Contains(SafeId(p)))
                    .OrderBy(p => SafeStartTime(p))
                    .ToList();

                foreach (var pending in _pending.OrderBy(p => p.LaunchedAtUtc).ToList())
                {
                    var match = candidates.FirstOrDefault(p => !pending.BaselinePids.Contains(SafeId(p)));
                    if (match == null) continue;

                    candidates.Remove(match);
                    claimed.Add(match);
                    ClaimProcess(pending, match);
                    _pending.Remove(pending);
                }
            }

            int trackedRunning = _tracked.Values.Count(t => !t.Exited && !SafeHasExited(t.Process));

            // v2.8: bring up any client that is waiting for a human verification challenge.
            RunHumanChallengeCheck();

            // v2.6.1: un-throttle the alt you are clicking on before DWM can stall it.
            UpdateForegroundBoost();

            // v2.7: close frozen clients and clients stuck on a disconnected popup.
            RunClientWatchdog();

            // Phase 2: the last client closed (asset mods may switch back to the Main set).
            if (_lastRobloxProcessCount > 0 && all.Length == 0)
            {
                RaiseAllClientsClosed();
            }

            _lastRobloxProcessCount = all.Length;

            return new ProcessSnapshot(all.Length, trackedRunning);
        }
        finally
        {
            foreach (var p in all)
            {
                if (!claimed.Contains(p))
                {
                    p.Dispose();
                }
            }
        }
    }

    /// <summary>Phase 2: raises AllClientsClosed, ignoring handler exceptions.</summary>
    private void RaiseAllClientsClosed()
    {
        Action? handlers = AllClientsClosed;
        if (handlers == null) return;

        foreach (Delegate handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action)handler).Invoke();
            }
            catch
            {
                // A subscriber must never break Refresh.
            }
        }
    }

    // =====================================================================
    // v2.8: Human Verification Auto-Popup
    // =====================================================================

    /// <summary>
    /// v2.8: Called from Refresh. For every running tracked client, at most every
    /// HumanChallengeCheckSeconds (5 s), LogAnalyzer.TryDetectHumanChallenge reads that client's
    /// own log. When a challenge is found and the client was not already flagged,
    /// NeedsHumanVerification is set, the window is restored and brought to the front at
    /// 1024 x 768 on the primary monitor with Eco throttling lifted (RestoreAndBringToFront with
    /// moveToPrimaryScreen), and HumanChallengeDetected is raised. As soon as the challenge is no
    /// longer detected the flag is cleared. Clients closed on purpose are skipped. Never throws.
    /// </summary>
    private void RunHumanChallengeCheck()
    {
        DateTime now = DateTime.UtcNow;
        var livePids = new HashSet<int>();

        foreach (TrackedClient client in _tracked.Values.ToList())
        {
            try
            {
                if (client.Exited || client.ClosedByUser || client.Pid <= 0 || SafeHasExited(client.Process))
                {
                    if (client.NeedsHumanVerification)
                    {
                        SetHumanVerification(client, false);
                    }

                    continue;
                }

                int pid = client.Pid;
                livePids.Add(pid);

                if (_nextChallengeCheckUtc.TryGetValue(pid, out DateTime dueUtc) && now < dueUtc)
                {
                    continue;
                }

                _nextChallengeCheckUtc[pid] = now.AddSeconds(HumanChallengeCheckSeconds);

                bool challenged = LogAnalyzer.TryDetectHumanChallenge(pid, client.LaunchTimeUtc, out string challengeReason);

                if (challenged && !client.NeedsHumanVerification)
                {
                    SetHumanVerification(client, true);

                    // Primary monitor, windowed 1024 x 768, EcoQoS off and Normal priority, so
                    // holding the button never lags or blacks out.
                    RestoreAndBringToFront(client.Alias, HumanChallengeWindowWidth, HumanChallengeWindowHeight,
                        moveToPrimaryScreen: true);

                    RaiseHumanChallengeDetected(client.Alias,
                        string.IsNullOrWhiteSpace(challengeReason) ? LogAnalyzer.HumanChallengeReason : challengeReason);
                }
                else if (!challenged && client.NeedsHumanVerification)
                {
                    SetHumanVerification(client, false);
                }
            }
            catch
            {
                // The challenge check must never break Refresh.
            }
        }

        // Forget processes that are gone.
        foreach (int pid in _nextChallengeCheckUtc.Keys.Where(k => !livePids.Contains(k)).ToList())
        {
            _nextChallengeCheckUtc.Remove(pid);
        }

        lock (HumanVerificationLock)
        {
            HumanVerificationPids.RemoveWhere(pid => !livePids.Contains(pid));
        }
    }

    private static void SetHumanVerification(TrackedClient client, bool needed)
    {
        client.NeedsHumanVerification = needed;

        lock (HumanVerificationLock)
        {
            if (needed)
            {
                HumanVerificationPids.Add(client.Pid);
            }
            else
            {
                HumanVerificationPids.Remove(client.Pid);
            }
        }
    }

    /// <summary>
    /// v2.8: True while the process is waiting for the user to finish a human verification
    /// challenge. Thread-safe.
    /// </summary>
    private static bool IsPidAwaitingHumanVerification(int pid)
    {
        if (pid <= 0)
        {
            return false;
        }

        lock (HumanVerificationLock)
        {
            return HumanVerificationPids.Contains(pid);
        }
    }

    /// <summary>
    /// v2.8: True while this account's running client NeedsHumanVerification, for the dashboard
    /// (AccountLiveStatus lives in Models.cs, so callers copy this value onto it).
    /// </summary>
    public bool IsAwaitingHumanVerification(string alias)
    {
        return !string.IsNullOrWhiteSpace(alias) &&
               _tracked.TryGetValue(alias.Trim(), out TrackedClient? client) &&
               !client.Exited &&
               client.NeedsHumanVerification;
    }

    private void RaiseHumanChallengeDetected(string alias, string reason)
    {
        Action<string, string>? handler = HumanChallengeDetected;
        if (handler == null)
        {
            return;
        }

        try
        {
            handler(alias, reason);
        }
        catch
        {
            // A handler must never break Refresh.
        }
    }

    // =====================================================================
    // v2.7: Frozen / Disconnected Popup Watchdog
    // =====================================================================

    /// <summary>
    /// v2.7: When false, the watchdog leaves every client alone (default true).
    /// </summary>
    public bool EnableClientWatchdog { get; set; } = true;

    // === ProcessHelper.cs | PART 3 OF 8: END ===
    // === ProcessHelper.cs | PART 4 OF 8: START ===
    /// <summary>
    /// v2.7: Optional extra check. Return true for an account that is paused on purpose right
    /// now (for example on a Coffee Break or in Scheduled Sleep) and the watchdog leaves its
    /// client alone. Clients closed on purpose are already skipped without it. Must not throw
    /// (an exception counts as paused).
    /// </summary>
    public Func<string, bool>? IsAccountPausedForWatchdog { get; set; }

    /// <summary>
    /// v2.7: Called from Refresh. For every running tracked client past its 25 s boot grace
    /// period that was not closed on purpose:
    /// (a) Frozen: its TotalProcessorTime is compared across Refresh ticks. When it gained less
    /// than 50 ms in 90 continuous seconds while its main window is still open, it is closed
    /// with the reason "Frozen / Unresponsive Client (0% CPU)".
    /// (b) Disconnected popup: every 5 seconds (v2.8.1, was 10), LogAnalyzer.TryDetectLiveDisconnect
    /// reads only this client's own log (by process id) written since LaunchTimeUtc. When it
    /// finds a disconnect or kick marker while RobloxPlayerBeta.exe is still running, the client
    /// (and its child processes) is killed at once with that reason.
    /// A closed client is NOT marked as closed on purpose, so the next Refresh reports its exit
    /// through ClientDisconnected and Auto-Rejoin, with the watchdog's reason.
    /// v2.8: the frozen check (a) is skipped while the client NeedsHumanVerification.
    /// v2.8.1: the disconnect check (b) is skipped then too, as it is on a Coffee Break or in
    /// Scheduled Sleep.
    /// v2.8.2: (b) also fires, with the same immediate kill, when the client has been open at
    /// least 60 seconds and LogAnalyzer.IsLogStaleSince says its own log has not been written to
    /// for 75 seconds. The client's log is found by creation time when its name does not hold
    /// the PID. The window you are using right now is never killed for a silent log.
    /// Never throws.
    /// </summary>
    private void RunClientWatchdog()
    {
        if (!EnableClientWatchdog)
        {
            _watchdog.Clear();
            return;
        }

        DateTime now = DateTime.UtcNow;
        var livePids = new HashSet<int>();

        foreach (TrackedClient client in _tracked.Values.ToList())
        {
            try
            {
                if (client.Exited || client.ClosedByUser || client.Pid <= 0 || SafeHasExited(client.Process))
                {
                    continue;
                }

                int pid = client.Pid;
                livePids.Add(pid);

                TimeSpan? cpu = TryGetCpuTime(client.Process);

                if (!_watchdog.TryGetValue(pid, out WatchdogState? state))
                {
                    state = new WatchdogState
                    {
                        CpuBaseline = cpu ?? TimeSpan.Zero,
                        BaselineUtc = now,
                        NextLogCheckUtc = now
                    };
                    _watchdog[pid] = state;
                }

                if (state.Closing)
                {
                    continue;
                }

                // Still loading, or paused on purpose: start the 90 seconds again afterwards.
                if (now - client.LaunchTimeUtc < TimeSpan.FromSeconds(BootGraceSeconds) ||
                    IsPidInBootGrace(pid) ||
                    IsWatchdogPaused(client))
                {
                    ResetWatchdogBaseline(state, cpu, now);
                    continue;
                }

                // v2.8: a client waiting on a human verification challenge can sit still for a
                // long time while you hold the button; the frozen check starts again afterwards.
                // v2.8.1: its log is not checked for a disconnect either until it is solved.
                if (client.NeedsHumanVerification)
                {
                    ResetWatchdogBaseline(state, cpu, now);
                    continue;
                }

                // (b) A disconnect / kick line in this client's own log while it still runs
                // (v2.8.1: every 5 seconds, and the client is killed at once).
                if (now >= state.NextLogCheckUtc)
                {
                    state.NextLogCheckUtc = now.AddSeconds(WatchdogLogCheckSeconds);

                    if (LogAnalyzer.TryDetectLiveDisconnect(pid, client.LaunchTimeUtc, out DisconnectInfo liveDisconnect))
                    {
                        TriggerWatchdog(client, state, liveDisconnect, killImmediately: true);
                        continue;
                    }

                    // v2.8.2: a log that went silent means the client sits on a popup.
                    TimeSpan staleIdle = TimeSpan.FromSeconds(WatchdogStaleLogSeconds);

                    if (EnableStaleLogWatchdog &&
                        now - client.LaunchTimeUtc >= TimeSpan.FromSeconds(WatchdogStaleMinUptimeSeconds) &&
                        !IsClientWindowForeground(client) &&
                        LogAnalyzer.IsLogStaleSince(pid, client.LaunchTimeUtc, staleIdle))
                    {
                        DisconnectInfo staleDisconnect =
                            LogAnalyzer.CreateStaleLogDisconnect(pid, client.LaunchTimeUtc, staleIdle);

                        TriggerWatchdog(client, state, staleDisconnect, killImmediately: true);
                        continue;
                    }
                }

                // (a) Frozen: almost no CPU time gained for 90 continuous seconds, window open.
                if (cpu == null || !HasOpenMainWindow(client.Process) ||
                    cpu.Value - state.CpuBaseline >= TimeSpan.FromMilliseconds(WatchdogMinCpuGainMs) ||
                    cpu.Value < state.CpuBaseline)
                {
                    ResetWatchdogBaseline(state, cpu, now);
                    continue;
                }

                if (now - state.BaselineUtc >= TimeSpan.FromSeconds(WatchdogFrozenSeconds))
                {
                    var frozen = new DisconnectInfo
                    {
                        ErrorCode = string.Empty,
                        Summary = FrozenClientSummary
                    };

                    TriggerWatchdog(client, state, frozen);
                }
            }
            catch
            {
                // The watchdog must never break Refresh.
            }
        }

        // Forget processes that are gone.
        foreach (int pid in _watchdog.Keys.Where(k => !livePids.Contains(k)).ToList())
        {
            _watchdog.Remove(pid);
        }
    }

    // v2.8.2: True when the foreground window belongs to this client's process (you are using
    // it), so it is never killed only because its log went quiet.
    private static bool IsClientWindowForeground(TrackedClient client)
    {
        try
        {
            IntPtr foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero)
            {
                return false;
            }

            GetWindowThreadProcessId(foreground, out uint foregroundPid);
            return foregroundPid != 0 && foregroundPid == (uint)client.Pid;
        }
        catch
        {
            return false;
        }
    }

    private static void ResetWatchdogBaseline(WatchdogState state, TimeSpan? cpu, DateTime now)
    {
        state.CpuBaseline = cpu ?? TimeSpan.Zero;
        state.BaselineUtc = now;
    }

    private bool IsWatchdogPaused(TrackedClient client)
    {
        Func<string, bool>? check = IsAccountPausedForWatchdog;
        if (check == null)
        {
            return false;
        }

        try
        {
            return check(client.Alias);
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// The total CPU time the process has used, or null when it cannot be read.
    /// </summary>
    private static TimeSpan? TryGetCpuTime(Process process)
    {
        try
        {
            process.Refresh();
            return process.TotalProcessorTime;
        }
        catch
        {
            return null;
        }
    }

    private static bool HasOpenMainWindow(Process process)
    {
        try
        {
            IntPtr hWnd = process.MainWindowHandle;
            return hWnd != IntPtr.Zero && IsWindow(hWnd);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Records the reason on the client and starts closing it. The client is not marked as
    /// closed on purpose, so its exit goes through the normal disconnect / Auto-Rejoin path.
    /// v2.8.1: with killImmediately (a "Disconnected" / "Kicked" popup) the process and its child
    /// processes are killed right away, here on the calling thread, instead of first asking the
    /// window to close.
    /// </summary>
    private void TriggerWatchdog(TrackedClient client, WatchdogState state, DisconnectInfo info,
        bool killImmediately = false)
    {
        // Phase 9: --no-background-tune: the watchdog only watches; it never closes a client.
        if (LiveClientGuard.BackgroundTuneDisabled) return;

        state.Closing = true;
        client.WatchdogDisconnect = info;

        if (killImmediately)
        {
            try
            {
                client.Process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Exited meanwhile, access denied or not supported; CloseStuckClientAsync retries.
            }
        }

        _ = CloseStuckClientAsync(client, state, killImmediately);
    }

    /// <summary>
    /// Asks the stuck client's window to close, then kills it (with its child processes) if it
    /// is still running after WatchdogCloseWaitMs. v2.8.1: with killImmediately the polite close
    /// is skipped and the kill is made (again) at once. If it cannot be closed, the watchdog
    /// forgets the reason and starts counting again, so it is retried later. Never throws.
    /// </summary>
    private async Task CloseStuckClientAsync(TrackedClient client, WatchdogState state, bool killImmediately = false)
    {
        try
        {
            Process process = client.Process;

            if (!killImmediately)
            {
                try
                {
                    process.CloseMainWindow();
                }
                catch
                {
                    // Exited already, or could not ask nicely; the kill below still runs.
                }

                if (await WaitForProcessExitAsync(process, WatchdogCloseWaitMs))
                {
                    return;
                }
            }
            else if (await WaitForProcessExitAsync(process, 500))
            {
                return;
            }

            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Exited meanwhile, access denied or not supported; checked below.
            }

            if (await WaitForProcessExitAsync(process, 3000))
            {
                return;
            }

            // Still running: undo, and try again after another full check.
            if (!client.Exited)
            {
                client.WatchdogDisconnect = null;
            }

            state.Closing = false;
            ResetWatchdogBaseline(state, TryGetCpuTime(process), DateTime.UtcNow);
        }
        catch
        {
            // Best effort only.
        }
    }

    /// <summary>
    /// Stores the watchdog's reason as the client's last disconnect, like AnalyzeUnexpectedExit
    /// does for a log, and reports a version mismatch to RobloxLauncher. Never throws.
    /// </summary>
    private static DisconnectInfo ApplyWatchdogDisconnect(TrackedClient client, DisconnectInfo info)
    {
        client.LastDisconnect = info;
        client.LastDisconnectReason = info.Summary ?? string.Empty;

        if (info.IsVersionMismatch)
        {
            try
            {
                RobloxLauncher.ReportVersionMismatch();
            }
            catch
            {
                // Reporting is best effort.
            }
        }

        return info;
    }

    // =====================================================================
    // Live dashboard
    // =====================================================================

    /// <summary>
    /// Formats a time span as hh:mm:ss. Hours keep counting past 24 (for example 26:05:09).
    /// </summary>
    public static string FormatUptime(TimeSpan uptime)
    {
        if (uptime < TimeSpan.Zero)
        {
            uptime = TimeSpan.Zero;
        }

        return $"{(int)uptime.TotalHours:00}:{uptime.Minutes:00}:{uptime.Seconds:00}";
    }

    /// <summary>
    /// One live status per saved account, in the same order as the list you pass in, for the
    /// dashboard grid. For each account with a running tracked process it reports the exact
    /// uptime (hh:mm:ss, from the process start time) and RAM in megabytes
    /// (WorkingSet64 / 1024 / 1024). Accounts that are launching, disconnected, closed or never
    /// launched are reported with zero uptime and RAM and a matching StatusText.
    /// v2.8.1: a client the watchdog is killing for a disconnect / kick popup is reported as
    /// "Disconnected" (not In-Game) with the watchdog's reason right away. Never throws.
    /// </summary>
    public List<AccountLiveStatus> GetAllAccountLiveStatuses(List<SavedAccount> accounts)
    {
        var statuses = new List<AccountLiveStatus>();

        if (accounts == null)
        {
            return statuses;
        }

        foreach (SavedAccount account in accounts)
        {
            if (account == null)
            {
                continue;
            }

            var status = new AccountLiveStatus { Alias = account.Alias };

            try
            {
                if (_tracked.TryGetValue(account.Alias, out TrackedClient? client))
                {
                    status.LastDisconnectReason = client.LastDisconnectReason;

                    bool running = !client.Exited && !SafeHasExited(client.Process);

                    // v2.8.1: a client the watchdog is killing for a disconnect / kick popup is
                    // offline from that moment, even while its process is still shutting down.
                    DisconnectInfo? watchdogReason = client.WatchdogDisconnect;

                    if (running && watchdogReason != null && !client.ClosedByUser)
                    {
                        status.IsInGame = false;
                        status.GameName = client.CurrentGameName;
                        status.StatusText = "Disconnected";

                        if (!string.IsNullOrWhiteSpace(watchdogReason.Summary))
                        {
                            status.LastDisconnectReason = watchdogReason.Summary;
                        }
                    }
                    else if (running)
                    {
                        status.IsInGame = true;
                        status.GameName = client.CurrentGameName;
                        status.StatusText = "Running";

                        TimeSpan uptime = DateTime.UtcNow - client.LaunchTime;
                        status.UptimeFormatted = FormatUptime(uptime);

                        try
                        {
                            client.Process.Refresh();
                            status.RamMb = client.Process.WorkingSet64 / 1024 / 1024;
                        }
                        catch
                        {
                            // Exited or access denied while reading; leave RAM at 0.
                        }
                    }
                    else
                    {
                        status.GameName = client.CurrentGameName;
                        status.StatusText = HasPendingLaunch(account.Alias)
                            ? "Launching..."
                            : client.ClosedByUser ? "Closed" : "Disconnected";
                    }
                }
                else if (HasPendingLaunch(account.Alias))
                {
                    PendingLaunch pending = _pending.First(p =>
                        string.Equals(p.Alias, account.Alias, StringComparison.OrdinalIgnoreCase));

                    status.GameName = pending.GameName ?? pending.Target.DefaultGameName();
                    status.StatusText = "Launching...";
                }
            }
            catch
            {
                // A status row must never break the whole dashboard; keep what was filled in.
            }

            statuses.Add(status);
        }

        return statuses;
    }

    // ---------- Auto-Rejoin decisions ----------

    /// <summary>
    /// Clients that exited unexpectedly: not closed on purpose, and no relaunch already in flight.
    /// </summary>
    public List<TrackedClient> GetClientsDueForRejoin()
    {
        return _tracked.Values
            .Where(t => t.Exited && !t.ClosedByUser && !HasPendingLaunch(t.Alias))
            .ToList();
    }

    /// <summary>
    /// The exact launch to repeat for a disconnected client: same mode, same place, same
    /// private server link, same JobId or same followed user.
    /// </summary>
    public LaunchTarget GetRejoinTarget(TrackedClient client)
    {
        return client.Target;
    }

    /// <summary>
    /// The crash streak to use for a rejoin. A client that ran for a while resets the streak.
    /// </summary>
    public int GetRejoinStreak(TrackedClient client)
    {
        return DateTime.UtcNow - client.StartedAtUtc > StableRunTime ? 0 : client.RejoinStreak;
    }

    /// <summary>
    /// True when a client keeps disconnecting and Auto-Rejoin should stop trying for it. The
    /// first time this returns true for a client, a "could not rejoin" Discord alert is sent
    /// (if alerts are enabled).
    /// </summary>
    public bool ShouldGiveUpRejoin(TrackedClient client, int streak)
    {
        bool giveUp = streak >= MaxRejoinStreak || client.UnclaimedRejoins >= MaxUnclaimedRejoins;

        if (giveUp)
        {
            NotifyRejoinFailed(client, "It kept disconnecting, so Auto-Rejoin stopped trying.");
        }

        return giveUp;
    }

    /// <summary>
    /// Releases our handles on tracked processes and forgets them. The Roblox clients
    /// themselves keep running. Pending auto-minimize timers are cancelled.
    /// </summary>
    public void DisposeTracking()
    {
        try { _minimizeCts.Cancel(); } catch { }
        _minimizeCts.Dispose();
        _minimizeCts = new CancellationTokenSource();

        foreach (var client in _tracked.Values)
        {
            try { client.Process?.Dispose(); } catch { }
        }

        _tracked.Clear();
        _pending.Clear();
        _watchdog.Clear();
        _nextChallengeCheckUtc.Clear();

        lock (HumanVerificationLock)
        {
            HumanVerificationPids.Clear();
        }
    }
    // =====================================================================
    // Window tiling and minimizing
    // =====================================================================
    /// <summary>
    /// Arranges every running Roblox window into a non-overlapping grid that fills the primary
    /// screen's working area (the screen minus the taskbar). Minimized and maximized windows
    /// are restored first. Returns the number of windows that were arranged.
    /// v2.8: the grid is the edge-to-edge N x M grid of TileWindowsInArea, over
    /// Screen.PrimaryScreen.WorkingArea, and the windows are placed in process id order (Main
    /// first on a single monitor), so each one keeps its cell between Tile clicks.
    /// v2.7: with SendAltsToSecondaryMonitor on and a second monitor connected, the Main
    /// account's windows are tiled on the primary monitor and every other window (alts and
    /// windows this manager did not launch) on the first non-primary monitor.
    /// </summary>
    public int TileAllRobloxWindows()
    {
        List<RobloxWindow> windows = GetRobloxWindows();
        if (windows.Count == 0)
        {
            return 0;
        }

        Rectangle primaryArea = GetPrimaryWorkingArea();
        Rectangle? secondaryArea = GetSecondaryAltArea();
        HashSet<int> mainPids = GetMainPids();

        // Stable order: the Main account first, then by process id.
        windows = windows
            .OrderBy(w => mainPids.Contains(w.Pid) ? 0 : 1)
            .ThenBy(w => w.Pid)
            .ToList();

        if (secondaryArea is not Rectangle altArea)
        {
            return TileWindowsInArea(windows.Select(w => w.Handle).ToList(), primaryArea);
        }

        List<IntPtr> mainHandles = windows.Where(w => mainPids.Contains(w.Pid)).Select(w => w.Handle).ToList();
        List<IntPtr> altHandles = windows.Where(w => !mainPids.Contains(w.Pid)).Select(w => w.Handle).ToList();

        return TileWindowsInArea(mainHandles, primaryArea) + TileWindowsInArea(altHandles, altArea);
    }

    /// <summary>
    /// v2.8: Tiles the N windows into an edge-to-edge N x M grid over area:
    /// cols = ceil(sqrt(N)), rows = ceil(N / cols), cellWidth = area.Width / cols,
    /// cellHeight = area.Height / rows, and window i goes to
    /// (area.Left + (i % cols) * cellWidth, area.Top + (i / cols) * cellHeight). Minimized or
    /// maximized windows are restored first (SW_RESTORE). The invisible Windows 10/11 resize
    /// borders are added around each cell (PlaceWindowInCell), so the visible frames meet
    /// exactly, with no overlap and no gaps. Returns how many windows were arranged.
    /// </summary>
    private static int TileWindowsInArea(List<IntPtr> handles, Rectangle area)
    {
        if (handles.Count == 0 || area.Width <= 0 || area.Height <= 0)
        {
            return 0;
        }

        // Pick a grid close to square: 1 -> 1x1, 2 -> 2x1, 3-4 -> 2x2, 5-6 -> 3x2, and so on.
        int count = handles.Count;
        int columns = (int)Math.Ceiling(Math.Sqrt(count));
        int rows = (int)Math.Ceiling((double)count / columns);

        int cellWidth = area.Width / columns;
        int cellHeight = area.Height / rows;

        int arranged = 0;

        for (int i = 0; i < count; i++)
        {
            IntPtr hWnd = handles[i];
            if (!IsWindow(hWnd)) continue;

            int column = i % columns;
            int row = i / columns;

            int x = area.Left + column * cellWidth;
            int y = area.Top + row * cellHeight;

            // A minimized or maximized window ignores MoveWindow, so restore it first.
            if (IsIconic(hWnd) || IsZoomed(hWnd))
            {
                ShowWindow(hWnd, SW_RESTORE);
            }

            if (PlaceWindowInCell(hWnd, x, y, cellWidth, cellHeight))
            {
                arranged++;
            }
        }

        return arranged;
    }

    /// <summary>
    /// v2.8: Moves and resizes the window so that its VISIBLE frame is exactly the cell
    /// (x, y, width, height). On Windows 10/11 a window rectangle includes invisible resize
    /// borders (about 7 px left, right and bottom at 100% scaling), which would otherwise leave
    /// gaps between tiles; they are measured with DwmGetWindowAttribute
    /// (DWMWA_EXTENDED_FRAME_BOUNDS) and added around the cell. Without DWM (or with odd values)
    /// the plain cell is used. A window already in its cell is left alone, to avoid flicker.
    /// </summary>
    private static bool PlaceWindowInCell(IntPtr hWnd, int x, int y, int width, int height)
    {
        if (LiveClientGuard.BackgroundTuneDisabled) return false; // Phase 9: --no-background-tune.

        (int left, int top, int right, int bottom) = GetInvisibleBorders(hWnd);

        int windowX = x - left;
        int windowY = y - top;
        int windowWidth = width + left + right;
        int windowHeight = height + top + bottom;

        if (GetWindowRect(hWnd, out RECT current) &&
            current.Left == windowX && current.Top == windowY &&
            current.Right - current.Left == windowWidth &&
            current.Bottom - current.Top == windowHeight)
        {
            return true;
        }

        return MoveWindow(hWnd, windowX, windowY, windowWidth, windowHeight, true);
    }

    /// <summary>
    /// v2.8: The invisible border widths of a window (window rectangle minus its visible DWM
    /// frame). All zero when they cannot be read or look wrong (more than 32 px). Never throws.
    /// </summary>
    private static (int Left, int Top, int Right, int Bottom) GetInvisibleBorders(IntPtr hWnd)
    {
        try
        {
            if (!GetWindowRect(hWnd, out RECT window))
            {
                return (0, 0, 0, 0);
            }

            if (DwmGetWindowAttribute(hWnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT frame, Marshal.SizeOf<RECT>()) != 0)
            {
                return (0, 0, 0, 0);
            }

            int left = frame.Left - window.Left;
            int top = frame.Top - window.Top;
            int right = window.Right - frame.Right;
            int bottom = window.Bottom - frame.Bottom;

            bool sane = left >= 0 && top >= 0 && right >= 0 && bottom >= 0 &&
                        left <= 32 && top <= 32 && right <= 32 && bottom <= 32;

            return sane ? (left, top, right, bottom) : (0, 0, 0, 0);
        }
        catch
        {
            return (0, 0, 0, 0);
        }
    }

    // === ProcessHelper.cs | PART 4 OF 8: END ===
    // === ProcessHelper.cs | PART 5 OF 8: START ===
    /// <summary>
    /// v2.8: Screen.PrimaryScreen.WorkingArea (the primary monitor minus the taskbar), or
    /// SystemInformation.WorkingArea if it cannot be read. Never throws.
    /// </summary>
    private static Rectangle GetPrimaryWorkingArea()
    {
        try
        {
            Rectangle area = Screen.PrimaryScreen!.WorkingArea;
            return area.Width > 0 && area.Height > 0 ? area : SystemInformation.WorkingArea;
        }
        catch
        {
            return SystemInformation.WorkingArea;
        }
    }

    /// <summary>
    /// v2.7: The monitor alt windows should go to: the first non-primary screen when
    /// SendAltsToSecondaryMonitor is on and more than one screen is connected, otherwise the
    /// primary screen. Never throws.
    /// </summary>
    public static Screen GetAltTargetScreen()
    {
        try
        {
            Screen[] screens = Screen.AllScreens;

            if (SendAltsToSecondaryMonitor && screens.Length > 1)
            {
                return screens.FirstOrDefault(s => !s.Primary) ?? Screen.PrimaryScreen!;
            }

            return Screen.PrimaryScreen!;
        }
        catch
        {
            return Screen.PrimaryScreen!;
        }
    }

    /// <summary>
    /// v2.7: The working area of the secondary monitor when alts should go there, or null when
    /// SendAltsToSecondaryMonitor is off or only one monitor is connected (the windows then stay
    /// on the primary monitor exactly as before).
    /// </summary>
    private static Rectangle? GetSecondaryAltArea()
    {
        try
        {
            if (!SendAltsToSecondaryMonitor || Screen.AllScreens.Length <= 1)
            {
                return null;
            }

            Screen target = GetAltTargetScreen();
            if (target.Primary)
            {
                return null;
            }

            Rectangle area = target.WorkingArea;
            return area.Width > 0 && area.Height > 0 ? area : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// v2.7: Top-left corner of slot number slot in a grid of 224 x 168 cells (the largest
    /// compact size) inside area, row by row. When there are more windows than cells, the grid
    /// starts again at the first cell.
    /// </summary>
    private static (int X, int Y) GetMicroSlotPosition(Rectangle area, int slot)
    {
        int columns = Math.Max(1, area.Width / ShrunkWindowMaxWidth);
        int rows = Math.Max(1, area.Height / ShrunkWindowMaxHeight);
        int index = Math.Max(0, slot) % (columns * rows);

        int x = area.X + (index % columns) * ShrunkWindowMaxWidth;
        int y = area.Y + (index / columns) * ShrunkWindowMaxHeight;
        return (x, y);
    }

    /// <summary>
    /// Minimizes every running Roblox window. Returns the number of windows minimized.
    /// Minimizing cuts GPU load, and Anti-AFK keeps working because each pulse restores a
    /// window, presses the key, then minimizes it again.
    /// </summary>
    public int MinimizeAllRobloxWindows()
    {
        if (LiveClientGuard.BackgroundTuneDisabled) return 0; // Phase 9: --no-background-tune.

        List<IntPtr> handles = GetRobloxWindowHandles();
        int minimized = 0;

        foreach (IntPtr hWnd in handles)
        {
            if (!IsWindow(hWnd)) continue;

            ShowWindow(hWnd, SW_MINIMIZE);
            minimized++;
        }

        return minimized;
    }

    /// <summary>
    /// Shrinks every Roblox window that is not the Main account to a compact viewport, all
    /// stacked at X=0, Y=0, so Direct3D renders into a much smaller buffer. v2.6: each window
    /// gets its account's stable compact 4:3 size (160x120, 176x132, 192x144, 208x156 or 224x168,
    /// see GetCompactViewportSize) instead of one identical 220 x 160 size. A minimized or
    /// maximized window is restored first (ShowWindow SW_RESTORE), because MoveWindow is
    /// ignored on those. Windows of the tracked Main account are never touched. Windows this
    /// manager did not launch are treated as alts; pass includeUntracked = false to leave
    /// them alone. Returns the number of windows resized. This button is a manual action, so it
    /// does not apply the boot grace period.
    /// </summary>
    public int ShrinkAltWindowsToMicroSize(bool includeUntracked = true)
    {
        return ShrinkAltWindows(false, includeUntracked, true, out _);
    }

    /// <summary>
    /// Shared by the Shrink Alts button (touches minimized windows) and Eco Mode (then minimize,
    /// silent). Moves alt windows to X=0, Y=0 and optionally minimizes them straight afterwards.
    /// v2.6: the size is no longer one fixed value for every alt. Each window gets the compact
    /// 4:3 size of its account (GetCompactViewportSize: a stable hash of the tracked alias, or of
    /// the PID for an untracked window), so the same account always gets the same size.
    /// When touchMinimized is false (Eco Mode), a window is skipped completely if its process is
    /// still in the 25 second boot grace period (it is picked up on a later pass), if it is
    /// already minimized (it is never restored, so it cannot flash or take focus), if it is the
    /// window you are currently using, or if Eco Mode has already handled it once before. A
    /// window is therefore shrunk and minimized once; after that every pass leaves it alone, even
    /// if you restore it yourself. Returns the number of windows resized, and the number skipped
    /// in skipped.
    /// v2.7: with SendAltsToSecondaryMonitor on and a second monitor connected, the windows are
    /// placed in a grid of 224 x 168 slots inside that monitor's working area instead.
    /// v2.8: a window whose client NeedsHumanVerification is never shrunk (counted as skipped).
    /// </summary>
    private int ShrinkAltWindows(bool minimizeAfter, bool includeUntracked,
        bool touchMinimized, out int skipped)
    {
        skipped = 0;
        if (LiveClientGuard.BackgroundTuneDisabled) return 0; // Phase 9: --no-background-tune.

        if (!touchMinimized)
        {
            // Forget windows that no longer exist.
            _ecoHandledWindows.RemoveWhere(h => !IsWindow(h));
        }

        HashSet<int> mainPids = GetMainPids();
        EcoSnapshot? snapshot = t_ecoSnapshot; // v1.9: set when this runs on a worker

        var trackedPids = snapshot != null
            ? new HashSet<int>(snapshot.TrackedPids)
            : new HashSet<int>(_tracked.Values.Where(t => !t.Exited).Select(t => t.Pid));

        // v2.6: PID -> alias, so each tracked window gets its account's stable compact size.
        var aliasByPid = new Dictionary<int, string>();
        if (snapshot != null)
        {
            foreach (KeyValuePair<int, string> pair in snapshot.AliasByPid) aliasByPid[pair.Key] = pair.Value;
        }
        else
        {
            foreach (TrackedClient client in _tracked.Values)
            {
                if (!client.Exited && client.Pid > 0)
                {
                    aliasByPid[client.Pid] = client.Alias;
                }
            }
        }

        List<RobloxWindow> windows = GetRobloxWindows()
            .Where(w => !mainPids.Contains(w.Pid))
            .Where(w => includeUntracked || trackedPids.Contains(w.Pid))
            .ToList();

        IntPtr foreground = GetForegroundWindow();
        int resized = 0;

        // v2.7: with SendAltsToSecondaryMonitor and a second monitor, the shrunk windows are laid
        // out side by side on that monitor instead of stacked at X=0, Y=0 of the primary one.
        // Slots follow the process id order, so a window keeps its place between Eco passes.
        Rectangle? secondaryArea = GetSecondaryAltArea();
        windows = windows.OrderBy(w => w.Pid).ToList();
        int slot = -1;

        foreach (RobloxWindow window in windows)
        {
            slot++;

            IntPtr hWnd = window.Handle;
            if (!IsWindow(hWnd)) continue;

            // v2.8: a window waiting on a human verification challenge stays full size.
            if (IsPidAwaitingHumanVerification(window.Pid))
            {
                skipped++;
                continue;
            }

            if (!touchMinimized)
            {
                // Still loading the map: do not resize or minimize it yet.
                if (IsPidInBootGrace(window.Pid))
                {
                    skipped++;
                    continue;
                }

                // Already handled once: never touch it again.
                if (_ecoHandledWindows.Contains(hWnd))
                {
                    skipped++;
                    continue;
                }

                // Already minimized: leave it exactly as it is (no restore, no focus change).
                if (IsIconic(hWnd))
                {
                    skipped++;
                    continue;
                }

                // The alt you are looking at right now: minimizing it would take focus away.
                if (foreground != IntPtr.Zero && hWnd == foreground)
                {
                    skipped++;
                    continue;
                }
            }

            if (IsIconic(hWnd) || IsZoomed(hWnd))
            {
                ShowWindow(hWnd, SW_RESTORE);
            }

            // v2.6: this account's own compact viewport.
            aliasByPid.TryGetValue(window.Pid, out string? alias);
            (int width, int height) = GetCompactViewportSize(alias, window.Pid);

            int left = 0;
            int top = 0;

            if (secondaryArea is Rectangle area)
            {
                (left, top) = GetMicroSlotPosition(area, slot);
            }

            if (MoveWindow(hWnd, left, top, width, height, true))
            {
                resized++;
            }

            if (minimizeAfter && IsWindow(hWnd))
            {
                ShowWindow(hWnd, SW_MINIMIZE);
            }

            if (!touchMinimized)
            {
                _ecoHandledWindows.Add(hWnd);
            }
        }

        return resized;
    }

    /// <summary>
    /// v2.6: The stable compact 4:3 viewport for an account: one of CompactViewportSizes, picked
    /// by a deterministic hash of the alias (or of the PID when there is no alias). The same
    /// account always gets the same size, across launches and app restarts.
    /// </summary>
    public static (int Width, int Height) GetCompactViewportSize(string? alias, int pid)
    {
        uint hash = !string.IsNullOrWhiteSpace(alias)
            ? StableHash("viewport:" + alias)
            : StableHash("viewport-pid:" + pid.ToString(System.Globalization.CultureInfo.InvariantCulture));

        return CompactViewportSizes[(int)(hash % (uint)CompactViewportSizes.Length)];
    }

    /// <summary>
    /// v2.6: A deterministic 32-bit FNV-1a hash of the trimmed, lower-case text. Unlike
    /// string.GetHashCode it is the same in every run of the app.
    /// </summary>
    public static uint StableHash(string? text)
    {
        unchecked
        {
            uint hash = 2166136261;

            foreach (char c in (text ?? string.Empty).Trim().ToLowerInvariant())
            {
                hash ^= c;
                hash *= 16777619;
            }

            return hash;
        }
    }

    // =====================================================================
    // v2.4: Restore a window, current game and alias lookups
    // =====================================================================

    /// <summary>
    /// v2.4: Brings the running client of this account back for you to use. If its window is
    /// minimized, or shrunk to the Eco/micro size (v2.6: at most 224 x 168, which covers the
    /// 220 x 160 micro size and every compact size down to the 160 x 120 Eco window), it is
    /// restored (SW_RESTORE), resized to restoreWidth x restoreHeight (default
    /// 1024 x 768, capped to the screen's working area) and centered on its screen. Then it is
    /// brought to the foreground. The window is also marked as handled, so Eco Mode never
    /// shrinks it again. Returns false when the account has no running client or no window yet.
    /// Call from the UI thread.
    /// v2.8: with moveToPrimaryScreen (Human Verification Auto-Popup) the window is always
    /// restored from minimized or maximized and resized to restoreWidth x restoreHeight, centered
    /// on the primary monitor's working area, whatever its size and monitor were.
    /// </summary>
    public bool RestoreAndBringToFront(string alias, int restoreWidth = 1024, int restoreHeight = 768,
        bool moveToPrimaryScreen = false)
    {
        if (LiveClientGuard.BackgroundTuneDisabled) return false; // Phase 9: --no-background-tune.

        if (string.IsNullOrWhiteSpace(alias) ||
            !_tracked.TryGetValue(alias.Trim(), out TrackedClient? client) ||
            client.Exited ||
            SafeHasExited(client.Process))
        {
            return false;
        }

        IntPtr hWnd = GetWindowForPid(client.Pid);
        if (hWnd == IntPtr.Zero || !IsWindow(hWnd))
        {
            return false;
        }

        bool minimized = IsIconic(hWnd);
        bool shrunk = !minimized && IsMicroSized(hWnd);

        if (minimized || shrunk || moveToPrimaryScreen)
        {
            if (minimized || IsZoomed(hWnd))
            {
                ShowWindow(hWnd, SW_RESTORE);
            }

            Rectangle area;
            if (moveToPrimaryScreen)
            {
                area = GetPrimaryWorkingArea();
            }
            else
            {
                try
                {
                    area = Screen.FromHandle(hWnd).WorkingArea;
                }
                catch
                {
                    area = SystemInformation.WorkingArea;
                }
            }

            int width = Math.Clamp(restoreWidth, ShrunkWindowMaxWidth + 1, Math.Max(ShrunkWindowMaxWidth + 1, area.Width));
            int height = Math.Clamp(restoreHeight, ShrunkWindowMaxHeight + 1, Math.Max(ShrunkWindowMaxHeight + 1, area.Height));
            int x = area.X + Math.Max(0, (area.Width - width) / 2);
            int y = area.Y + Math.Max(0, (area.Height - height) / 2);

            SetWindowPos(hWnd, IntPtr.Zero, x, y, width, height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        // Eco Mode skips handled windows, so it will not shrink this one again.
        _ecoHandledWindows.Add(hWnd);

        // v2.6.1: lift EcoQoS, low priority and the working set cap before the window is
        // focused, so the first frames after the switch are never throttled.
        BoostForegroundProcess(client.Pid);

        ForceForeground(hWnd);
        UpdateForegroundBoost();
        return true;
    }

    /// <summary>
    /// v2.4: When the account has a running client, gameTarget is a stable text key for the
    /// target it was launched into: "Mode|PlaceId|LinkCode|JobId|UserId", for example
    /// "JobId|123|||" with the job id filled in. Two equal keys mean the same game and server,
    /// so FarmAutomationManager can compare it between ticks to see when Main moves. Returns
    /// false (and an empty string) when the account is not running.
    /// Note: this is the target the manager launched or last recorded, not a server Main
    /// reached by teleporting in game.
    /// </summary>
    public bool TryGetAccountCurrentGame(string alias, out string gameTarget)
    {
        gameTarget = string.Empty;

        if (!TryGetAccountCurrentTarget(alias, out LaunchTarget? target) || target == null)
        {
            return false;
        }

        gameTarget = string.Join("|",
            target.Mode.ToString(),
            target.PlaceId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            target.LinkCode ?? string.Empty,
            target.JobId ?? string.Empty,
            target.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture));

        return true;
    }

    /// <summary>
    /// v2.4: The LaunchTarget of the account's running client, ready to pass to a launch so
    /// alts can follow it. False (and null) when the account is not running.
    /// </summary>
    public bool TryGetAccountCurrentTarget(string alias, out LaunchTarget? target)
    {
        target = null;

        if (string.IsNullOrWhiteSpace(alias) ||
            !_tracked.TryGetValue(alias.Trim(), out TrackedClient? client) ||
            client.Exited ||
            SafeHasExited(client.Process))
        {
            return false;
        }

        target = client.Target;
        return target != null;
    }

    /// <summary>
    /// v2.4: The alias of the running tracked client with this process id, or null. Set
    /// MacroBroadcaster.ResolveAliasForPid = processHelper.GetAliasForPid so per-account macros
    /// can find their windows.
    /// </summary>
    public string? GetAliasForPid(int pid)
    {
        if (pid <= 0)
        {
            return null;
        }

        foreach (TrackedClient client in _tracked.Values)
        {
            if (client.Pid == pid && !client.Exited)
            {
                return client.Alias;
            }
        }

        return null;
    }

    /// <summary>
    /// The main window of a Roblox process, or IntPtr.Zero.
    /// </summary>
    private static IntPtr GetWindowForPid(int pid)
    {
        if (pid <= 0)
        {
            return IntPtr.Zero;
        }

        RobloxWindow? window = GetRobloxWindows().FirstOrDefault(w => w.Pid == pid);
        return window?.Handle ?? IntPtr.Zero;
    }

    /// <summary>
    /// True when the window is no larger than the largest shrunk size (v2.6: 224 x 168), which
    /// includes the 220 x 160 micro size and every compact Eco size down to 160 x 120.
    /// </summary>
    private static bool IsMicroSized(IntPtr hWnd)
    {
        if (!GetWindowRect(hWnd, out RECT rect))
        {
            return false;
        }

        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        return width <= ShrunkWindowMaxWidth && height <= ShrunkWindowMaxHeight;
    }

    // =====================================================================
    // Memory trimming
    // =====================================================================

    /// <summary>
    /// When true, memory is purged automatically every 4 seconds (and once right away). If Eco
    /// Mode is on, each run also throttles and pins new alt processes and re-applies the hard
    /// working set cap, once they are past the 25 second boot grace period. It never touches
    /// window state. Set it on the UI thread. Subscribe to MemoryTrimmed to show the result.
    /// </summary>
    public bool AutoTrimMemory
    {
        get => _autoTrimMemory;
        set
        {
            if (_autoTrimMemory == value) return;
            _autoTrimMemory = value;

            if (value)
            {
                _trimTimer ??= CreateTrimTimer();
                _trimTimer.Interval = AutoTrimIntervalMilliseconds;
                _trimTimer.Start();

                // Trim once straight away instead of waiting for the first interval.
                RunAutoTrim();
            }
            else
            {
                _trimTimer?.Stop();
            }
        }
    }

    private System.Windows.Forms.Timer CreateTrimTimer()
    {
        var timer = new System.Windows.Forms.Timer { Interval = AutoTrimIntervalMilliseconds };
        timer.Tick += (_, _) => RunAutoTrim();
        return timer;
    }

    private void RunAutoTrim()
    {
        try
        {
            int trimmed;

            // v2.6.1: record which window you are using right now, so this pass skips it.
            UpdateForegroundBoost();

            if (_ecoActive)
            {
                // New alts get throttled, pinned and capped once their boot grace period is over.
                ApplyEcoToAltProcesses(_ecoUseIdlePriority, out _, out _, out _);
                trimmed = ApplyHardCapAndPurge(out _);
            }
            else
            {
                trimmed = TrimAllRobloxMemory();
            }

            MemoryTrimmed?.Invoke(trimmed);
        }
        catch
        {
            // Trimming is best effort and must never crash the app.
        }
    }

    /// <summary>
    /// Empties the working set of one process. EmptyWorkingSet (psapi) is always called. When
    /// emptyOnly is false, SetProcessWorkingSetSize(handle, -1, -1) is called as well; processes
    /// carrying the hard working set cap use emptyOnly so the cap is never reset. Returns true
    /// if any call succeeded.
    /// </summary>
    private static bool PurgeWorkingSet(Process process, bool emptyOnly)
    {
        IntPtr handle = process.Handle;

        bool emptied = EmptyWorkingSet(handle);

        if (emptyOnly)
        {
            return emptied;
        }

        bool resized = SetProcessWorkingSetSize(handle, (IntPtr)(-1), (IntPtr)(-1));

        return emptied || resized;
    }

    /// <summary>
    /// Purges the working set of every running RobloxPlayerBeta process that is past its 25
    /// second boot grace period (EmptyWorkingSet plus SetProcessWorkingSetSize with -1, -1; alts
    /// that carry the hard cap only get EmptyWorkingSet). Returns how many processes were
    /// trimmed. Processes that cannot be opened (for example an elevated Roblox while this app is
    /// not elevated) are skipped. Roblox pulls pages back in as it runs, so the saving is partly
    /// temporary. This never touches any window. v2.6.1: the process that owns the foreground
    /// window, and any process focused in the last 5 seconds, is skipped.
    /// </summary>
    public int TrimAllRobloxMemory()
    {
        if (LiveClientGuard.BackgroundTuneDisabled) return 0; // Phase 9: --no-background-tune.

        int trimmed = 0;
        int foregroundPid = GetForegroundRobloxPid();
        Process[] processes = Array.Empty<Process>();

        try
        {
            processes = RobloxProcessIdentity.GetGameProcesses();

            foreach (var process in processes)
            {
                try
                {
                    if (process.HasExited) continue;

                    // Still loading the map: do not purge it yet.
                    if (IsInBootGrace(process)) continue;

                    // v2.6.1: never purge the window you are using (or used in the last 5 s),
                    // so its Direct3D 11 swap chain buffers stay resident.
                    if (IsForegroundOrRecentlyFocused(process.Id, foregroundPid)) continue;

                    if (PurgeWorkingSet(process, _cappedPids.Contains(process.Id)))
                    {
                        trimmed++;
                    }
                }
                catch (Win32Exception)
                {
                    // Access denied; skip this process.
                }
                catch (InvalidOperationException)
                {
                    // Exited while trimming; skip it.
                }
            }
        }
        catch
        {
            // Could not list processes; report what was trimmed so far.
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return trimmed;
    }
    // =====================================================================
    // Eco Mode (Ultra-Low Footprint)
    // =====================================================================

    /// <summary>
    /// True after EnableEcoModeAndPurgeMemory until DisableEcoMode is called.
    /// </summary>
    public bool EcoModeEnabled => _ecoActive;

    /// <summary>
    /// Turns Windows Efficiency Mode (power throttling, execution speed) on or off for one
    /// process. Returns false if Windows rejected it (older Windows, or access denied).
    /// </summary>
    private static bool SetEfficiencyMode(Process process, bool enable)
    {
        var state = new PROCESS_POWER_THROTTLING_STATE
        {
            Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
            ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
            StateMask = enable ? PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0
        };

        return SetProcessInformation(
            process.Handle, ProcessPowerThrottling, ref state, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
    }

    /// <summary>
    /// The CPU affinity mask for pinned alts: the first four logical cores (0x0F) when the PC
    /// has 6 or more logical processors, otherwise the first two (0x03). Returns IntPtr.Zero
    /// (no pinning) on a single-core PC.
    /// </summary>
    private static IntPtr GetEcoAffinityMask()
    {
        int cores = Environment.ProcessorCount;

        if (cores < 2)
        {
            return IntPtr.Zero;
        }

        return cores >= 6 ? (IntPtr)0x0F : (IntPtr)0x03;
    }

    /// <summary>
    /// A mask that allows every logical processor (up to 64), used to undo the pinning.
    /// </summary>
    private static IntPtr GetAllCoresMask()
    {
        int cores = Environment.ProcessorCount;

        long mask = cores >= 64 ? -1L : (1L << cores) - 1;

        return new IntPtr(mask);
    }

    // === ProcessHelper.cs | PART 5 OF 8: END ===
    // === ProcessHelper.cs | PART 6 OF 8: START ===
    /// <summary>
    /// Puts every running non-Main RobloxPlayerBeta process that is past its 25 second boot
    /// grace period into low priority (Idle or BelowNormal), Windows Efficiency Mode and the Eco
    /// CPU cores (ProcessorAffinity 0x0F with 6 or more logical processors, otherwise 0x03).
    /// A process that started less than 25 seconds ago is skipped entirely (nothing at all is
    /// changed for it). Windows this manager did not launch count as alts. This only changes
    /// process settings and never touches any window. Never throws.
    /// v2.6.1: the process that owns the foreground window, and any process focused in the last
    /// ForegroundBoostCooldownSeconds (5 s), is skipped too; it is throttled again on the first
    /// pass after the cooldown.
    /// </summary>
    private void ApplyEcoToAltProcesses(bool useIdlePriority, out int priorityChanged,
        out int efficiencyApplied, out int affinityApplied)
    {
        priorityChanged = 0;
        efficiencyApplied = 0;
        affinityApplied = 0;

        HashSet<int> mainPids = GetMainPids();
        IntPtr affinityMask = GetEcoAffinityMask();
        int foregroundPid = GetForegroundRobloxPid();
        Process[] processes = Array.Empty<Process>();

        try
        {
            processes = RobloxProcessIdentity.GetGameProcesses();

            foreach (var process in processes)
            {
                int pid;

                try
                {
                    if (process.HasExited) continue;

                    pid = process.Id;

                    if (mainPids.Contains(pid)) continue;

                    // Boot grace: still loading the map, so no priority, Efficiency Mode or
                    // CPU pinning yet. The next 4 second pass checks again.
                    if (IsInBootGrace(process)) continue;

                    // v2.6.1 Foreground Auto-Boost: the window you are using (or used in the
                    // last 5 s) keeps Normal priority and no EcoQoS. The first pass after the
                    // cooldown throttles it again.
                    if (IsForegroundOrRecentlyFocused(pid, foregroundPid)) continue;

                    _boostedPids.Remove(pid);

                    ProcessPriorityClass wanted = useIdlePriority
                        ? ProcessPriorityClass.Idle
                        : ProcessPriorityClass.BelowNormal;

                    if (process.PriorityClass != wanted)
                    {
                        process.PriorityClass = wanted;
                    }

                    priorityChanged++;
                }
                catch (Win32Exception)
                {
                    // Access denied (for example an elevated Roblox); skip the priority.
                    continue;
                }
                catch (InvalidOperationException)
                {
                    // Exited meanwhile.
                    continue;
                }

                try
                {
                    if (SetEfficiencyMode(process, true))
                    {
                        efficiencyApplied++;
                    }
                }
                catch (Win32Exception)
                {
                    // Not supported or access denied.
                }
                catch (InvalidOperationException)
                {
                    // Exited meanwhile.
                    continue;
                }

                if (affinityMask == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    // Only write when it differs, so the 4 second pass does no needless work.
                    if (process.ProcessorAffinity != affinityMask)
                    {
                        process.ProcessorAffinity = affinityMask;
                    }

                    affinityApplied++;
                    _pinnedPids.Add(pid);
                }
                catch (Win32Exception)
                {
                    // Access denied or not allowed for this process.
                }
                catch (InvalidOperationException)
                {
                    // Exited meanwhile.
                }
            }
        }
        catch
        {
            // Could not list processes; report what was applied so far.
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    /// <summary>
    /// Sets the hard working set limit of one alt process: minimum EcoHardCapMinMb, maximum
    /// EcoHardCapMaxMb, with QUOTA_LIMITS_HARDWS_MAX_ENABLE, so Windows will not let it keep more
    /// than the maximum in physical RAM. Returns false if Windows rejected it.
    /// </summary>
    private static bool ApplyHardWorkingSetCap(Process process)
    {
        IntPtr minimum = new IntPtr(EcoHardCapMinMb * 1024L * 1024L);
        IntPtr maximum = new IntPtr(EcoHardCapMaxMb * 1024L * 1024L);

        return SetProcessWorkingSetSizeEx(process.Handle, minimum, maximum, QUOTA_LIMITS_HARDWS_MAX_ENABLE);
    }

    /// <summary>
    /// Removes the hard working set limit from one process (QUOTA_LIMITS_HARDWS_MAX_DISABLE with
    /// a roomy maximum). Returns false if Windows rejected it.
    /// </summary>
    private static bool RemoveHardWorkingSetCap(Process process)
    {
        long maxBytes = IntPtr.Size == 8 ? 8L * 1024 * 1024 * 1024 : int.MaxValue;

        IntPtr minimum = new IntPtr(EcoHardCapMinMb * 1024L * 1024L);
        IntPtr maximum = new IntPtr(maxBytes);

        return SetProcessWorkingSetSizeEx(process.Handle, minimum, maximum, QUOTA_LIMITS_HARDWS_MAX_DISABLE);
    }

    /// <summary>
    /// The 4 second silent purge. Every process that started less than 25 seconds ago (Main
    /// included) is skipped completely. For every other non-Main Roblox process: apply the hard
    /// working set cap (400 MB max, 100 MB min by default), then EmptyWorkingSet. For the Main
    /// account: the normal full purge, with no cap. Never touches any window. Returns the number
    /// of processes purged, and the number of alts that accepted the cap in capped. Never throws.
    /// v2.6.1: the foreground process, and any process focused in the last 5 seconds, is never
    /// capped or purged.
    /// </summary>
    private int ApplyHardCapAndPurge(out int capped)
    {
        capped = 0;
        int purged = 0;

        HashSet<int> mainPids = GetMainPids();
        int foregroundPid = GetForegroundRobloxPid();
        var stillCapped = new HashSet<int>();
        Process[] processes = Array.Empty<Process>();

        try
        {
            processes = RobloxProcessIdentity.GetGameProcesses();

            foreach (var process in processes)
            {
                try
                {
                    if (process.HasExited) continue;

                    // Boot grace: still loading the map, so no cap and no purge yet.
                    if (IsInBootGrace(process)) continue;

                    int pid = process.Id;

                    // v2.6.1: keep the D3D11 swap chain of the window you are using (or used in
                    // the last 5 s) resident: no cap and no purge. A cap Foreground Auto-Boost
                    // could not lift stays recorded, so DisableEcoMode still removes it.
                    if (IsForegroundOrRecentlyFocused(pid, foregroundPid))
                    {
                        if (_cappedPids.Contains(pid))
                        {
                            stillCapped.Add(pid);
                        }

                        continue;
                    }

                    // v1.9: Main clients (tracked Main and Solo Strap launches) are strictly
                    // skipped: no working-set purge and no cap, so their pages stay resident
                    // and Windows input dispatch is never stalled by EmptyWorkingSet.
                    if (mainPids.Contains(pid))
                    {
                        continue;
                    }

                    bool hasCap = ApplyHardWorkingSetCap(process);

                    if (hasCap)
                    {
                        capped++;
                        stillCapped.Add(pid);
                    }

                    // Cap first, then empty the working set.
                    bool emptied = EmptyWorkingSet(process.Handle);

                    if (emptied || hasCap)
                    {
                        purged++;
                    }
                }
                catch (Win32Exception)
                {
                    // Access denied; skip this process.
                }
                catch (InvalidOperationException)
                {
                    // Exited while purging; skip it.
                }
            }
        }
        catch
        {
            // Could not list processes; report what was done so far.
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        // Only processes that are still running and accepted the cap stay in the set.
        _cappedPids.Clear();
        foreach (int pid in stillCapped)
        {
            _cappedPids.Add(pid);
        }

        return purged;
    }

    /// <summary>
    /// Ultra-Low Footprint (Eco Mode), in one call, completely silent (no window is restored,
    /// focused or flashed). Every Roblox process gets a 25 second boot grace period
    /// ((DateTime.Now - process.StartTime).TotalSeconds &lt; 25) in which NOTHING below is applied
    /// to it, so it can finish loading the map; the 4 second pass picks it up afterwards.
    /// 1. Every non-Main Roblox process gets BelowNormal priority (Idle when useIdlePriority is
    ///    true), Windows Efficiency Mode (EcoQoS) and is pinned to the first four logical CPU
    ///    cores (0x0F) when the PC has 6 or more logical processors, otherwise the first two
    ///    (0x03).
    /// 2. Every non-Main window that is past its boot grace period, NOT already minimized, NOT
    ///    the window you are using and NOT already handled is shrunk to its account's compact
    ///    4:3 size (v2.6: 160x120 up to 224x168, stable per account) at X=0, Y=0 and minimized, once.
    /// 3. Every non-Main process gets a hard working set cap (EcoHardCapMaxMb = 400 MB maximum,
    ///    EcoHardCapMinMb = 100 MB minimum) followed by EmptyWorkingSet. The Main account gets
    ///    the normal purge, no cap, no pinning and no priority change.
    /// Eco Mode then stays on: each auto-trim run also throttles, pins and caps alts that
    /// started later. Call DisableEcoMode to undo the priority, Efficiency Mode, CPU pinning and
    /// cap.
    /// </summary>
    public EcoResult EnableEcoModeAndPurgeMemory(bool useIdlePriority = false)
    {
        // Phase 9: --no-background-tune: Auto Eco-Purge never touches a live client.
        if (LiveClientGuard.BackgroundTuneDisabled) return new EcoResult(0, 0, 0, 0);

        _ecoActive = true;
        _ecoUseIdlePriority = useIdlePriority;

        // v2.6.1: the window you are using right now is left at full speed.
        UpdateForegroundBoost();

        ApplyEcoToAltProcesses(useIdlePriority, out int priorityChanged,
            out int efficiencyApplied, out int affinityApplied);

        int shrunk = ShrinkAltWindows(true, true, false, out int windowsSkipped);

        int purged = ApplyHardCapAndPurge(out int capped);

        return new EcoResult(priorityChanged, efficiencyApplied, purged, shrunk,
            windowsSkipped, capped, affinityApplied);
    }

    /// <summary>
    /// Turns Eco Mode off: non-Main Roblox processes go back to Normal priority and all CPU
    /// cores, Efficiency Mode is switched off and the hard working set cap is removed. Window
    /// sizes are not restored (use Tile Windows). Returns how many processes were restored.
    /// </summary>
    public int DisableEcoMode()
    {
        lock (_ecoGate) // v1.9: after a running worker pass
        {
            _ecoActive = false;
            if (LiveClientGuard.BackgroundTuneDisabled) return 0; // Phase 9: nothing was changed.
            return DisableEcoModeCore();
        }
    }

    private int DisableEcoModeCore()
    {

        HashSet<int> mainPids = GetMainPids();
        IntPtr allCores = GetAllCoresMask();
        int restored = 0;
        Process[] processes = Array.Empty<Process>();

        try
        {
            processes = RobloxProcessIdentity.GetGameProcesses();

            foreach (var process in processes)
            {
                try
                {
                    if (process.HasExited || mainPids.Contains(process.Id)) continue;

                    int pid = process.Id;

                    process.PriorityClass = ProcessPriorityClass.Normal;
                    SetEfficiencyMode(process, false);

                    if (_cappedPids.Contains(pid))
                    {
                        RemoveHardWorkingSetCap(process);
                    }

                    if (_pinnedPids.Contains(pid))
                    {
                        process.ProcessorAffinity = allCores;
                    }

                    restored++;
                }
                catch (Win32Exception)
                {
                    // Access denied; skip this process.
                }
                catch (InvalidOperationException)
                {
                    // Exited meanwhile.
                }
            }
        }
        catch
        {
            // Could not list processes; report what was restored so far.
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        _cappedPids.Clear();
        _pinnedPids.Clear();
        _ecoHandledWindows.Clear();
        _boostedPids.Clear();

        return restored;
    }

    // =====================================================================
    // v2.6.1: Foreground Auto-Boost (no black flash or mouse freeze on click)
    // =====================================================================

    /// <summary>
    /// v2.6.1: Checks GetForegroundWindow(). When it belongs to a non-Main RobloxPlayerBeta
    /// process and Eco Mode is on, that process immediately gets EcoQoS off
    /// (SetEfficiencyMode(proc, false)), ProcessPriorityClass.Normal and no hard working set cap
    /// (RemoveHardWorkingSetCap), so DWM and Direct3D 11 never stall its frames or freeze the
    /// mouse while you use it. The time each Roblox process was last seen in the foreground is
    /// recorded; Eco passes leave it alone until ForegroundBoostCooldownSeconds (5 s) after you
    /// click away, then throttle it again. Called from Refresh, RestoreAndBringToFront and every
    /// Eco pass. Call from the UI thread. Never throws.
    /// </summary>
    public void UpdateForegroundBoost()
    {
        // v1.9: an eco pass on a worker owns the eco bookkeeping; the UI thread never waits for
        // it (that pass runs this boost itself first).
        if (!Monitor.TryEnter(_ecoGate)) return;

        try
        {
            UpdateForegroundBoostCore();
        }
        finally
        {
            Monitor.Exit(_ecoGate);
        }
    }

    private void UpdateForegroundBoostCore()
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            int foregroundPid = GetForegroundRobloxPid();

            if (foregroundPid != 0)
            {
                _lastForegroundUtc[foregroundPid] = now;
                BoostForegroundProcess(foregroundPid);
            }

            // v2.8: a client waiting on a human verification challenge stays at full speed
            // (EcoQoS off, Normal priority, no cap) even while you click elsewhere.
            IEnumerable<int> verifying = (IEnumerable<int>?)t_ecoSnapshot?.VerificationPids ??
                                         _tracked.Values.Where(c => !c.Exited && c.NeedsHumanVerification && c.Pid > 0).Select(c => c.Pid).ToList();
            foreach (int verifyingPid in verifying)
            {
                _lastForegroundUtc[verifyingPid] = now;
                BoostForegroundProcess(verifyingPid);
            }

            // Forget processes that have not been in the foreground for a minute.
            if (_lastForegroundUtc.Count > 0)
            {
                List<int> stale = _lastForegroundUtc
                    .Where(pair => (now - pair.Value).TotalSeconds > 60)
                    .Select(pair => pair.Key)
                    .ToList();

                foreach (int pid in stale)
                {
                    _lastForegroundUtc.Remove(pid);
                }
            }
        }
        catch
        {
            // Best effort: never let the boost break the monitor tick.
        }
    }

    /// <summary>
    /// v2.6.1: Lifts Eco throttling from one alt process: EcoQoS off, Normal priority and no
    /// hard working set cap. Does nothing for the Main account, while Eco Mode is off (there is
    /// nothing to lift), or when the process was already boosted and is still in the cooldown.
    /// CPU pinning is left as it is. Never throws.
    /// </summary>
    private void BoostForegroundProcess(int pid)
    {
        if (!_ecoActive || pid <= 0 || LiveClientGuard.BackgroundTuneDisabled)
        {
            return;
        }

        _lastForegroundUtc[pid] = DateTime.UtcNow;

        if (_boostedPids.Contains(pid) || GetMainPids().Contains(pid))
        {
            return;
        }

        Process? process = null;

        try
        {
            process = Process.GetProcessById(pid);

            if (process.HasExited ||
                !RobloxProcessIdentity.IsGameProcessName(process.ProcessName))
            {
                return;
            }

            try
            {
                SetEfficiencyMode(process, false);
            }
            catch (Win32Exception)
            {
                // Not supported or access denied.
            }

            try
            {
                if (process.PriorityClass != ProcessPriorityClass.Normal)
                {
                    process.PriorityClass = ProcessPriorityClass.Normal;
                }
            }
            catch (Win32Exception)
            {
                // Access denied.
            }

            try
            {
                if (RemoveHardWorkingSetCap(process))
                {
                    _cappedPids.Remove(pid);
                }
            }
            catch (Win32Exception)
            {
                // Access denied.
            }

            _boostedPids.Add(pid);
        }
        catch (ArgumentException)
        {
            // The process has exited.
        }
        catch (InvalidOperationException)
        {
            // Exited meanwhile.
        }
        catch (Win32Exception)
        {
            // Access denied.
        }
        finally
        {
            process?.Dispose();
        }
    }

    /// <summary>
    /// v2.6.1: The id of the RobloxPlayerBeta process that owns the foreground window, or 0
    /// when the foreground window is not a Roblox client. Never throws.
    /// </summary>
    private static int GetForegroundRobloxPid()
    {
        try
        {
            IntPtr foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero)
            {
                return 0;
            }

            GetWindowThreadProcessId(foreground, out uint pid);
            if (pid == 0)
            {
                return 0;
            }

            using Process process = Process.GetProcessById((int)pid);

            return RobloxProcessIdentity.IsGameProcessName(process.ProcessName)
                ? (int)pid
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// v2.6.1: True when pid owns the foreground window now, or owned it less than
    /// ForegroundBoostCooldownSeconds (5 s) ago.
    /// </summary>
    private bool IsForegroundOrRecentlyFocused(int pid, int foregroundPid)
    {
        if (pid <= 0)
        {
            return false;
        }

        if (pid == foregroundPid)
        {
            return true;
        }

        return _lastForegroundUtc.TryGetValue(pid, out DateTime lastUtc) &&
               (DateTime.UtcNow - lastUtc).TotalSeconds < ForegroundBoostCooldownSeconds;
    }

    // =====================================================================
    // Killing Roblox
    // =====================================================================

    /// <summary>
    /// Close All: kills every RobloxPlayerBeta process and waits up to 3 seconds for each to
    /// exit, so the count is accurate. Tracked clients are marked as closed on purpose first,
    /// so Auto-Rejoin does not bring them back. The mutex is never touched.
    /// </summary>
    public async Task<KillResult> CloseAllRobloxAsync()
    {
        if (LiveClientGuard.BackgroundTuneDisabled) return new KillResult(); // Phase 9: --no-background-tune.

        MarkAllClosedByUser();
        _pending.Clear();

        var result = new KillResult();
        Process[] processes = Array.Empty<Process>();

        try
        {
            processes = RobloxProcessIdentity.GetGameProcesses();
            result.Found = processes.Length;

            foreach (var process in processes)
            {
                int pid = -1;

                try
                {
                    pid = process.Id;
                    process.Kill();

                    using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    try
                    {
                        await process.WaitForExitAsync(waitCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        // Still shutting down; Kill() already succeeded, so count it.
                    }

                    result.Closed++;
                }
                catch (InvalidOperationException)
                {
                    // Already exited on its own between enumeration and Kill(); nothing to do.
                }
                catch (Win32Exception ex)
                {
                    result.Failures.Add($"PID {pid}: {ex.Message}");
                    MarkPidStillRunning(pid);
                }
                catch (NotSupportedException ex)
                {
                    result.Failures.Add($"PID {pid}: {ex.Message}");
                    MarkPidStillRunning(pid);
                }
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return result;
    }
    /// <summary>
    /// Closes every running RobloxPlayerBeta process EXCEPT the one tracked for the account
    /// marked IsMain. Returns how many alt processes were closed. Alt clients that are tracked
    /// are marked as closed on purpose and pending alt launches are dropped, so Auto-Rejoin does
    /// not bring them back; the Main client keeps its tracking and rejoin behavior. Windows this
    /// manager did not launch count as alts. If no Main client is tracked as running, every
    /// Roblox process is closed. The mutex is never touched.
    /// </summary>
    public int CloseAllAltsOnly()
    {
        if (LiveClientGuard.BackgroundTuneDisabled) return 0; // Phase 9: --no-background-tune.

        HashSet<int> mainPids = GetMainPids();

        // v3.0: Compatibility Mode only stops automatic changes; Close All Alts (a user action) still
        // closes a RobloxPlayerBeta client that is not a Main.
        HashSet<int> untouched = ProcessTuner.GetUntouchedPids();
        untouched.ExceptWith(ProcessTuner.GetProtectedMainPids());
        untouched.ExceptWith(_tracked.Values.Where(t => t.IsMain).Select(t => t.Pid));
        mainPids.ExceptWith(untouched);

        foreach (var client in _tracked.Values.Where(t => !t.IsMain))
        {
            client.ClosedByUser = true;
        }

        _pending.RemoveAll(p => !p.IsMain);

        int closed = 0;
        Process[] processes = Array.Empty<Process>();

        try
        {
            processes = RobloxProcessIdentity.GetGameProcesses();

            foreach (var process in processes)
            {
                int pid = SafeId(process);

                if (pid >= 0 && mainPids.Contains(pid))
                {
                    continue;
                }

                try
                {
                    process.Kill();
                    closed++;
                }
                catch (InvalidOperationException)
                {
                    // Already exited; nothing to close.
                }
                catch (Win32Exception)
                {
                    // Access denied (for example an elevated Roblox); it is still running.
                    MarkPidStillRunning(pid);
                }
                catch (NotSupportedException)
                {
                    MarkPidStillRunning(pid);
                }
            }
        }
        catch
        {
            // Could not list processes; report what was closed so far.
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return closed;
    }

    // === ProcessHelper.cs | PART 6 OF 8: END ===
    // === ProcessHelper.cs | PART 7 OF 8: START ===
    /// <summary>
    /// Kill switch: kills every RobloxPlayerBeta process immediately, without waiting and
    /// without throwing. Tracked clients are marked as closed on purpose and pending launches
    /// are dropped, so nothing is rejoined.
    /// </summary>
    public KillResult KillAllRobloxImmediately()
    {
        if (LiveClientGuard.BackgroundTuneDisabled) return new KillResult(); // Phase 9: --no-background-tune.

        MarkAllClosedByUser();
        _pending.Clear();

        var result = new KillResult();
        Process[] processes = Array.Empty<Process>();

        try
        {
            processes = RobloxProcessIdentity.GetGameProcesses();
            result.Found = processes.Length;

            foreach (var process in processes)
            {
                try
                {
                    process.Kill();
                    result.Closed++;
                }
                catch (InvalidOperationException)
                {
                    // Already exited; keep going with the rest.
                }
                catch (Exception ex)
                {
                    result.Failures.Add($"PID {SafeId(process)}: {ex.Message}");
                }
            }
        }
        catch
        {
            // Ignore enumeration failures; the caller still wants to exit.
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return result;
    }
    // =====================================================================
    // Stealth Anti-AFK (focus, real SendInput, restore focus)
    // =====================================================================

    /// <summary>
    /// v2.3: Turns the configured Anti-AFK interval into a randomized interval in milliseconds,
    /// so pulses never fire on a fixed beat. configuredMinutes is clamped to 1 to 18 minutes,
    /// then varied by up to 15% either way (10 minutes gives 8.5 to 11.5 minutes). The result is
    /// also capped at 18 minutes, so even 18 minutes + 15% never reaches Roblox's 20-minute idle
    /// kick. Thread-safe (Random.Shared). Use it each time the Anti-AFK timer is (re)started.
    /// </summary>
    public static int GetJitteredAntiAfkIntervalMs(int configuredMinutes)
    {
        int minutes = Math.Clamp(configuredMinutes, 1, AntiAfkMaxIntervalMinutes);

        double baseMs = minutes * 60_000.0;
        double factor = 1.0 + ((Random.Shared.NextDouble() * 2.0) - 1.0) * AntiAfkIntervalJitterFraction;

        double jittered = baseMs * factor;
        double maxMs = AntiAfkMaxIntervalMinutes * 60_000.0;

        return (int)Math.Round(Math.Min(jittered, maxMs));
    }

    /// <summary>
    /// Stealth Focus-Restore Anti-AFK. Roblox ignores posted window messages, so this uses real
    /// SendInput key presses, but keeps the disruption as short as possible:
    /// 1. The window you are using is remembered (GetForegroundWindow).
    /// 2. Each other Roblox window is pulsed: if minimized it is restored (it comes back at the
    ///    size it had, for example 160x120 after Eco Mode), briefly focused, given 80 ms to
    ///    settle, sent a hardware Space press (scan code 0x39 down, held for a random 45 to
    ///    110 ms (v2.3), then up), and minimized
    ///    again if it was minimized before. A Roblox window that is already the one you are
    ///    using is skipped.
    /// 3. Focus goes straight back to your window and TrimAllRobloxMemory() runs so RAM stays low.
    /// WindowCount is the number of windows pulsed, Succeeded the number that received the key
    /// press, Skipped the number left alone. A window is only sent keys if it really got focus.
    /// onWindowsFound is invoked once with the number of windows to pulse; shouldAbort is
    /// checked before each window.
    /// </summary>
    public async Task<AntiAfkResult> SendSilentAntiAfk(
        Action<int>? onWindowsFound = null, Func<bool>? shouldAbort = null)
    {
        // Phase 9: --no-background-tune: Anti-AFK never sends input to a live client.
        if (LiveClientGuard.BackgroundTuneDisabled) return new AntiAfkResult(0, 0, Aborted: true);

        // v2.2: never collide with a macro or a launching client. Not ConfigureAwait(false), so
        // the pulse stays on the UI thread that focus switching needs.
        if (!await InputCoordinator.TryAcquireInputAsync(AntiAfkInputLockTimeoutMs))
        {
            return new AntiAfkResult(0, 0, false, 0, SkippedBusy: true);
        }

        try
        {
            return await SendSilentAntiAfkCoreAsync(onWindowsFound, shouldAbort);
        }
        finally
        {
            InputCoordinator.ReleaseInput();
        }
    }

    /// <summary>
    /// The Stealth Anti-AFK pulse itself. Only called while InputCoordinator.InputLock is held.
    /// </summary>
    private async Task<AntiAfkResult> SendSilentAntiAfkCoreAsync(
        Action<int>? onWindowsFound, Func<bool>? shouldAbort)
    {
        List<RobloxWindow> windows = GetRobloxWindows();

        if (windows.Count == 0)
        {
            return new AntiAfkResult(0, 0, false, 0);
        }

        // 1. Remember what the user is looking at.
        IntPtr previousWindow = GetForegroundWindow();

        var targets = new List<RobloxWindow>();
        int skipped = 0;

        foreach (RobloxWindow window in windows)
        {
            if (previousWindow != IntPtr.Zero && window.Handle == previousWindow)
            {
                // The user is already playing in this window.
                skipped++;
            }
            else
            {
                targets.Add(window);
            }
        }

        if (targets.Count == 0)
        {
            return new AntiAfkResult(0, 0, false, skipped);
        }

        onWindowsFound?.Invoke(targets.Count);

        int succeeded = 0;
        bool aborted = false;

        try
        {
            // 2. Pulse every other Roblox window.
            foreach (RobloxWindow window in targets)
            {
                if (shouldAbort != null && shouldAbort())
                {
                    aborted = true;
                    break;
                }

                // v2.2: a client started launching; leave its focus alone.
                if (InputCoordinator.IsInputPaused)
                {
                    aborted = true;
                    break;
                }

                IntPtr hWnd = window.Handle;
                if (!IsWindow(hWnd)) continue;

                bool wasMinimized = IsIconic(hWnd);

                try
                {
                    if (wasMinimized)
                    {
                        // Show it without activating, falling back to a normal restore.
                        ShowWindow(hWnd, SW_SHOWNOACTIVATE);

                        if (IsIconic(hWnd))
                        {
                            ShowWindow(hWnd, SW_RESTORE);
                        }
                    }

                    // Briefly take focus so Roblox accepts hardware input.
                    ForceForeground(hWnd);

                    await Task.Delay(80);

                    if (GetForegroundWindow() != hWnd)
                    {
                        // Focus was refused; never send keys to the wrong window.
                        continue;
                    }

                    // v2.3: humanized hold time, 45 to 110 ms inclusive.
                    int holdMs = Random.Shared.Next(AntiAfkMinHoldMs, AntiAfkMaxHoldMs + 1);

                    if (await SendSpacePressAsync(holdMs))
                    {
                        succeeded++;
                    }
                }
                finally
                {
                    if (wasMinimized && IsWindow(hWnd))
                    {
                        ShowWindow(hWnd, SW_MINIMIZE);
                    }
                }
            }
        }
        finally
        {
            // 3. Give focus straight back to the window the user was using.
            if (previousWindow != IntPtr.Zero && IsWindow(previousWindow))
            {
                ForceForeground(previousWindow);
            }
        }

        // Keep RAM low after restoring windows.
        TrimAllRobloxMemory();

        return new AntiAfkResult(targets.Count, succeeded, aborted, skipped);
    }

    /// <summary>
    /// Sends a hardware Space bar press: scan code 0x39 down, holdMs, scan code 0x39 up.
    /// v2.3: the hold time is passed in (SendSilentAntiAfk uses a random 45 to 110 ms) and is
    /// clamped to that range. The key up is always attempted, so Space is never left stuck down.
    /// </summary>
    private static async Task<bool> SendSpacePressAsync(int holdMs)
    {
        holdMs = Math.Clamp(holdMs, AntiAfkMinHoldMs, AntiAfkMaxHoldMs);

        int size = Marshal.SizeOf(typeof(INPUT));

        INPUT[] down = new INPUT[1];
        down[0].type = INPUT_KEYBOARD;
        down[0].U.ki = new KEYBDINPUT
        {
            wVk = VK_SPACE,
            wScan = SCAN_SPACE,
            dwFlags = KEYEVENTF_SCANCODE,
            time = 0,
            dwExtraInfo = UIntPtr.Zero
        };

        INPUT[] up = new INPUT[1];
        up[0].type = INPUT_KEYBOARD;
        up[0].U.ki = new KEYBDINPUT
        {
            wVk = VK_SPACE,
            wScan = SCAN_SPACE,
            dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP,
            time = 0,
            dwExtraInfo = UIntPtr.Zero
        };

        if (SendInput(1, down, size) != 1)
        {
            return false;
        }

        try
        {
            await Task.Delay(holdMs);
        }
        finally
        {
            SendInput(1, up, size);
        }

        return true;
    }
    // =====================================================================
    // v2.5: Scheduled per-account Anti-AFK (varied human-like input)
    // =====================================================================

    /// <summary>
    /// v2.5: The next time a client is due for Anti-AFK: a random 240 seconds to
    /// MaxAntiAfkMinutes * 60 seconds (v2.6; 4 to 14 minutes by default) from now, so every
    /// account keeps its own independent schedule.
    /// v2.6: about 15% of the time it is a natural long-idle stretch instead: a random 960 to
    /// 1080 seconds (16 to 18 minutes), still below Roblox's 20-minute idle kick.
    /// </summary>
    public static DateTime NextAntiAfkDueUtc()
    {
        // MaxAntiAfkMinutes is clamped to 5 to 15, so the upper bound is 300 to 900 seconds and
        // always above the 240-second minimum.
        int seconds = Random.Shared.NextDouble() < AntiAfkLongIdleChance
            ? Random.Shared.Next(AntiAfkLongIdleMinSeconds, AntiAfkLongIdleMaxSeconds + 1)
            : Random.Shared.Next(AntiAfkMinGapSeconds, (MaxAntiAfkMinutes * 60) + 1);

        return DateTime.UtcNow.AddSeconds(seconds);
    }

    /// <summary>
    /// v2.6: The persistent Anti-AFK habit profile for an account: relative weights for a jump,
    /// a W/A/S/D step and a camera nudge. Seeded deterministically from the alias (StableHash),
    /// so the same account always gets the same habits. Each weight is 10 to 60, and one
    /// favorite action gets 30 more, so accounts clearly differ instead of a uniform 33/33/33.
    /// </summary>
    public static (int JumpWeight, int WasdWeight, int CameraWeight) CreateAntiAfkHabit(string? alias)
    {
        var rng = new Random(unchecked((int)StableHash("habit:" + (alias ?? string.Empty))));

        int jump = rng.Next(10, 61);
        int wasd = rng.Next(10, 61);
        int camera = rng.Next(10, 61);

        switch (rng.Next(3))
        {
            case AntiAfkActionJump:
                jump += 30;
                break;

            case AntiAfkActionWasd:
                wasd += 30;
                break;

            default:
                camera += 30;
                break;
        }

        return (jump, wasd, camera);
    }

    /// <summary>
    /// v2.5: Scheduled per-account Anti-AFK. Instead of pulsing every Roblox window at once, each
    /// tracked client is checked on its own:
    /// - It is skipped while it has exited, while it is younger than BootGraceSeconds (25 s), and
    ///   while DateTime.UtcNow is before its NextAntiAfkUtc (unless forceAll is true, which the
    ///   manual "Test Anti-AFK" button can use; the boot grace period still applies).
    /// - The Roblox window you are using right now is skipped and stays due.
    /// - For each due client, InputCoordinator.TryAcquireInputAsync(1000) is taken for that one
    ///   client and released in a finally block. The window is restored if minimized, briefly
    ///   focused, given one subtle action picked by its habit profile, or about 20% of the time a
    ///   double action (see PerformRandomAntiAfkActionAsync), then minimized again if it was, and
    ///   focus goes straight back to your window.
    /// - The client then gets its next independent NextAntiAfkUtc, 4 minutes to MaxAntiAfkMinutes
    ///   away (v2.6; 14 by default), or about 15% of the time a natural 16 to 18 minute idle
    ///   stretch instead. If the
    ///   lock was busy, input was paused or focus was refused, it is retried after 30 to 60 seconds.
    /// Call it from the UI thread on a short timer (every 15 to 30 seconds); the per-client
    /// schedule decides who is pulsed. Clients this manager did not launch are not tracked, so
    /// they are never pulsed here. WindowCount is the number of clients that were attempted,
    /// Succeeded those that received input, Skipped those left alone because you were using them,
    /// NotYetDue those still waiting (or in their boot grace period), and SkippedBusy is true when
    /// any due client had to wait because a macro or a launch held input.
    /// onWindowsFound is invoked once with the number of due clients; shouldAbort is checked
    /// before each client.
    /// </summary>
    public async Task<AntiAfkResult> RunAntiAfkPulseAsync(
        Action<int>? onWindowsFound = null, Func<bool>? shouldAbort = null, bool forceAll = false)
    {
        // Phase 9: --no-background-tune: Anti-AFK never sends input to a live client.
        if (LiveClientGuard.BackgroundTuneDisabled) return new AntiAfkResult(0, 0, Aborted: true);

        Dictionary<int, RobloxWindow> windowsByPid = new();
        foreach (RobloxWindow window in GetRobloxWindows())
        {
            // Keep the first window of each process.
            windowsByPid.TryAdd(window.Pid, window);
        }

        DateTime now = DateTime.UtcNow;
        IntPtr userWindow = GetForegroundWindow();

        var due = new List<(TrackedClient Client, RobloxWindow Window)>();
        int skipped = 0;
        int notYetDue = 0;

        foreach (TrackedClient client in GetTrackedClients())
        {
            if (client.Exited || HasProcessExited(client.Process))
            {
                continue;
            }

            if (!windowsByPid.TryGetValue(client.Pid, out RobloxWindow? window))
            {
                // No window yet (still loading) or it cannot be found; try again later.
                continue;
            }

            bool tooYoung = (now - client.LaunchTime).TotalSeconds < BootGraceSeconds ||
                            IsInBootGrace(client.Process);

            if (tooYoung || (!forceAll && now < client.NextAntiAfkUtc))
            {
                notYetDue++;
                continue;
            }

            if (userWindow != IntPtr.Zero && window.Handle == userWindow)
            {
                // You are playing in this window; it stays due for the next check.
                skipped++;
                continue;
            }

            // v2.8: never pulse (or minimize) a window waiting on a human verification challenge.
            if (client.NeedsHumanVerification)
            {
                skipped++;
                continue;
            }

            due.Add((client, window));
        }

        if (due.Count == 0)
        {
            return new AntiAfkResult(0, 0, false, skipped, NotYetDue: notYetDue);
        }

        onWindowsFound?.Invoke(due.Count);

        int attempted = 0;
        int succeeded = 0;
        bool aborted = false;
        bool busy = false;

        for (int i = 0; i < due.Count; i++)
        {
            if (shouldAbort != null && shouldAbort())
            {
                aborted = true;
                break;
            }

            (TrackedClient client, RobloxWindow window) = due[i];

            // One client at a time: never collide with a macro or a launching client. Not
            // ConfigureAwait(false), so the pulse stays on the UI thread that focus switching needs.
            if (!await InputCoordinator.TryAcquireInputAsync(AntiAfkInputLockTimeoutMs))
            {
                busy = true;
                client.NextAntiAfkUtc = NextAntiAfkRetryUtc();
                continue;
            }

            bool ok = false;
            try
            {
                attempted++;
                ok = await PulseOneClientAsync(window.Handle, window.Pid, client);
            }
            finally
            {
                InputCoordinator.ReleaseInput();
            }

            if (ok)
            {
                succeeded++;
                client.NextAntiAfkUtc = NextAntiAfkDueUtc();
            }
            else
            {
                client.NextAntiAfkUtc = NextAntiAfkRetryUtc();
            }

            // A short, uneven gap before the next due client (rarely more than one is due).
            if (i < due.Count - 1)
            {
                await Task.Delay(Random.Shared.Next(250, 701));
            }
        }

        if (attempted > 0)
        {
            // Keep RAM low after restoring windows (the 400 MB cap on alts is left in place).
            TrimAllRobloxMemory();
        }

        return new AntiAfkResult(attempted, succeeded, aborted, skipped, busy, notYetDue);
    }

    /// <summary>
    /// v2.5: A short retry time (30 to 60 seconds) for a client whose pulse could not run.
    /// </summary>
    private static DateTime NextAntiAfkRetryUtc()
    {
        return DateTime.UtcNow.AddSeconds(Random.Shared.Next(30, 61));
    }

    private static bool HasProcessExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch
        {
            // Access denied or already disposed: let the normal tracking decide.
            return false;
        }
    }

    /// <summary>
    /// v2.5: Pulses one Roblox window. Only called while InputCoordinator.InputLock is held.
    /// The window you were using is remembered and focus goes straight back to it right after
    /// the action, and a window that was minimized is minimized again. Returns true when the
    /// window really got focus and the action was sent.
    /// v2.6: client supplies the account's habit profile (null uses equal weights).
    /// </summary>
    private async Task<bool> PulseOneClientAsync(IntPtr hWnd, int pid, TrackedClient? client = null)
    {
        if (!IsWindow(hWnd) || InputCoordinator.IsInputPaused)
        {
            return false;
        }

        IntPtr previousWindow = GetForegroundWindow();
        bool wasMinimized = IsIconic(hWnd);
        bool sent = false;

        try
        {
            if (wasMinimized)
            {
                // Show it without activating, falling back to a normal restore.
                ShowWindow(hWnd, SW_SHOWNOACTIVATE);

                if (IsIconic(hWnd))
                {
                    ShowWindow(hWnd, SW_RESTORE);
                }
            }

            // Briefly take focus so Roblox accepts hardware input.
            ForceForeground(hWnd);

            await Task.Delay(80);

            if (GetForegroundWindow() != hWnd)
            {
                // Focus was refused; never send input to the wrong window.
                return false;
            }

            sent = await PerformRandomAntiAfkActionAsync(hWnd, pid, client);
        }
        finally
        {
            if (wasMinimized && IsWindow(hWnd))
            {
                ShowWindow(hWnd, SW_MINIMIZE);
            }

            // Give focus straight back to the window you were using.
            if (previousWindow != IntPtr.Zero && previousWindow != hWnd && IsWindow(previousWindow))
            {
                ForceForeground(previousWindow);
            }
        }

        return sent;
    }

    /// <summary>
    /// v2.5: Sends a subtle action to the focused Roblox window. The possible actions are:
    /// 1. Variable-hold jump: scan code 0x39 (Space) held for 60 to 180 ms.
    /// 2. Tiny step: one of W (0x11), A (0x1E), S (0x1F) or D (0x20) held for 50 to 130 ms.
    /// 3. Camera nudge: right button down, after 30 to 60 ms a small relative move (dx -25 to
    ///    25, dy -10 to 10), after another 30 to 60 ms right button up.
    /// v2.6: the action is picked by the client's habit profile (JumpWeight, WasdWeight,
    /// CameraWeight) instead of a uniform 33/33/33 choice; null client means equal weights.
    /// About 20% of the time a double action is sent instead (PerformDoubleAntiAfkActionAsync).
    /// Every key up and right button up is sent in a finally block, so nothing can stay held.
    /// Mouse input goes to the window under the cursor, not the focused one, so the camera nudge
    /// is only used when the cursor is already over this Roblox window; otherwise its weight is
    /// left out of the pick and the cursor is never moved onto the window.
    /// Only called while InputCoordinator.InputLock is held and the window has focus.
    /// </summary>
    private static async Task<bool> PerformRandomAntiAfkActionAsync(IntPtr hWnd, int pid,
        TrackedClient? client = null)
    {
        int jumpWeight = Math.Max(1, client?.JumpWeight ?? 1);
        int wasdWeight = Math.Max(1, client?.WasdWeight ?? 1);
        int cameraWeight = Math.Max(1, client?.CameraWeight ?? 1);

        bool cursorOver = IsCursorOverWindow(hWnd, pid);

        // v2.6: about 20% of pulses are a subtle double action.
        if (Random.Shared.NextDouble() < AntiAfkDoubleActionChance)
        {
            return await PerformDoubleAntiAfkActionAsync(hWnd, cursorOver, jumpWeight, wasdWeight);
        }

        int action = PickWeightedAntiAfkAction(jumpWeight, wasdWeight, cursorOver ? cameraWeight : 0);
        return await SendAntiAfkActionAsync(action);
    }

    /// <summary>
    /// v2.6: A double action inside the same focus lock: a camera nudge when the cursor is over
    /// the window (otherwise the habit's pick of a jump or a step), then 250 to 550 ms later a
    /// jump or a tiny W/A/S/D step (a different one from the first when the first was a key).
    /// The second action is only sent if the window still has focus and input is not paused;
    /// the pulse already counts as sent after the first one. Each action sends its own key up or
    /// right button up in a finally block.
    /// </summary>
    private static async Task<bool> PerformDoubleAntiAfkActionAsync(IntPtr hWnd, bool cursorOver,
        int jumpWeight, int wasdWeight)
    {
        int first = cursorOver
            ? AntiAfkActionCamera
            : PickWeightedAntiAfkAction(jumpWeight, wasdWeight, 0);

        if (!await SendAntiAfkActionAsync(first))
        {
            return false;
        }

        await Task.Delay(Random.Shared.Next(AntiAfkDoubleActionMinGapMs, AntiAfkDoubleActionMaxGapMs + 1));

        if (GetForegroundWindow() != hWnd || InputCoordinator.IsInputPaused)
        {
            // Focus moved or input was paused during the gap: never send to the wrong window.
            return true;
        }

        int second = first switch
        {
            AntiAfkActionCamera => PickWeightedAntiAfkAction(jumpWeight, wasdWeight, 0),
            AntiAfkActionJump => AntiAfkActionWasd,
            _ => AntiAfkActionJump
        };

        await SendAntiAfkActionAsync(second);
        return true;
    }

    /// <summary>
    /// v2.6: Picks an action code with the given relative weights. A weight of 0 leaves that
    /// action out; when all weights are 0, a jump is picked.
    /// </summary>
    private static int PickWeightedAntiAfkAction(int jumpWeight, int wasdWeight, int cameraWeight)
    {
        jumpWeight = Math.Max(0, jumpWeight);
        wasdWeight = Math.Max(0, wasdWeight);
        cameraWeight = Math.Max(0, cameraWeight);

        int total = jumpWeight + wasdWeight + cameraWeight;
        if (total <= 0)
        {
            return AntiAfkActionJump;
        }

        int roll = Random.Shared.Next(total);

        if (roll < jumpWeight) return AntiAfkActionJump;
        if (roll < jumpWeight + wasdWeight) return AntiAfkActionWasd;
        return AntiAfkActionCamera;
    }

    // === ProcessHelper.cs | PART 7 OF 8: END ===
    // === ProcessHelper.cs | PART 8 OF 8: START ===
    /// <summary>
    /// v2.6: Sends one action by code (the v2.5 jump, step and camera nudge, unchanged).
    /// </summary>
    private static async Task<bool> SendAntiAfkActionAsync(int action)
    {
        switch (action)
        {
            case AntiAfkActionWasd:
                {
                    int pick = Random.Shared.Next(MovementKeys.Length);
                    (ushort scan, ushort vk) = MovementKeys[pick];
                    return await SendKeyHoldAsync(scan, vk, Random.Shared.Next(50, 131));
                }

            case AntiAfkActionCamera:
                return await SendCameraNudgeAsync();

            default:
                return await SendKeyHoldAsync(SCAN_SPACE, VK_SPACE, Random.Shared.Next(60, 181));
        }
    }

    // v2.5: W, A, S and D as (hardware scan code, virtual key).
    private static readonly (ushort Scan, ushort Vk)[] MovementKeys =
    {
        (0x11, 0x57), // W
        (0x1E, 0x41), // A
        (0x1F, 0x53), // S
        (0x20, 0x44)  // D
    };

    /// <summary>
    /// v2.5: True when the cursor is over a window that belongs to the given Roblox process.
    /// </summary>
    private static bool IsCursorOverWindow(IntPtr hWnd, int pid)
    {
        if (!GetCursorPos(out POINT point))
        {
            return false;
        }

        if (!GetWindowRect(hWnd, out RECT rect) ||
            point.X < rect.Left || point.X >= rect.Right ||
            point.Y < rect.Top || point.Y >= rect.Bottom)
        {
            return false;
        }

        IntPtr under = WindowFromPoint(point);
        if (under == IntPtr.Zero)
        {
            return false;
        }

        GetWindowThreadProcessId(under, out uint underPid);
        return underPid == (uint)pid;
    }

    /// <summary>
    /// v2.5: Holds a key (hardware scan code) for holdMs. The key up is always sent in a finally
    /// block, so the key can never stay stuck down. Returns false if the key down was refused.
    /// </summary>
    private static async Task<bool> SendKeyHoldAsync(ushort scanCode, ushort virtualKey, int holdMs)
    {
        int size = Marshal.SizeOf(typeof(INPUT));

        INPUT[] down = new INPUT[1];
        down[0].type = INPUT_KEYBOARD;
        down[0].U.ki = new KEYBDINPUT
        {
            wVk = virtualKey,
            wScan = scanCode,
            dwFlags = KEYEVENTF_SCANCODE,
            time = 0,
            dwExtraInfo = UIntPtr.Zero
        };

        INPUT[] up = new INPUT[1];
        up[0].type = INPUT_KEYBOARD;
        up[0].U.ki = new KEYBDINPUT
        {
            wVk = virtualKey,
            wScan = scanCode,
            dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP,
            time = 0,
            dwExtraInfo = UIntPtr.Zero
        };

        if (SendInput(1, down, size) != 1)
        {
            return false;
        }

        try
        {
            await Task.Delay(holdMs);
        }
        finally
        {
            SendInput(1, up, size);
        }

        return true;
    }

    /// <summary>
    /// v2.5: Right button down, a small relative mouse move after 30 to 60 ms, then right button
    /// up after another 30 to 60 ms. The right button up is always sent in a finally block, so
    /// the button can never stay held. Returns false if the right button down was refused.
    /// </summary>
    private static async Task<bool> SendCameraNudgeAsync()
    {
        int size = Marshal.SizeOf(typeof(INPUT));

        INPUT[] rightDown = new INPUT[1];
        rightDown[0].type = INPUT_MOUSE;
        rightDown[0].U.mi = new MOUSEINPUT
        {
            dx = 0,
            dy = 0,
            mouseData = 0,
            dwFlags = MOUSEEVENTF_RIGHTDOWN,
            time = 0,
            dwExtraInfo = UIntPtr.Zero
        };

        INPUT[] rightUp = new INPUT[1];
        rightUp[0].type = INPUT_MOUSE;
        rightUp[0].U.mi = new MOUSEINPUT
        {
            dx = 0,
            dy = 0,
            mouseData = 0,
            dwFlags = MOUSEEVENTF_RIGHTUP,
            time = 0,
            dwExtraInfo = UIntPtr.Zero
        };

        if (SendInput(1, rightDown, size) != 1)
        {
            return false;
        }

        try
        {
            await Task.Delay(Random.Shared.Next(30, 61));

            INPUT[] move = new INPUT[1];
            move[0].type = INPUT_MOUSE;
            move[0].U.mi = new MOUSEINPUT
            {
                dx = Random.Shared.Next(-25, 26),
                dy = Random.Shared.Next(-10, 11),
                mouseData = 0,
                dwFlags = MOUSEEVENTF_MOVE,
                time = 0,
                dwExtraInfo = UIntPtr.Zero
            };

            SendInput(1, move, size);

            await Task.Delay(Random.Shared.Next(30, 61));
        }
        finally
        {
            SendInput(1, rightUp, size);
        }

        return true;
    }

    /// <summary>
    /// Brings a window to the foreground. Windows normally blocks background apps from doing
    /// this, so we temporarily attach to the current foreground window's input thread.
    /// </summary>
    private static void ForceForeground(IntPtr hWnd)
    {
        if (IsIconic(hWnd))
        {
            ShowWindow(hWnd, SW_RESTORE);
        }
        else
        {
            ShowWindow(hWnd, SW_SHOW);
        }

        IntPtr foreground = GetForegroundWindow();
        uint foregroundThread = foreground != IntPtr.Zero
            ? GetWindowThreadProcessId(foreground, out _)
            : 0;
        uint currentThread = GetCurrentThreadId();

        bool attached = false;
        if (foregroundThread != 0 && foregroundThread != currentThread)
        {
            attached = AttachThreadInput(currentThread, foregroundThread, true);
        }

        try
        {
            BringWindowToTop(hWnd);
            SetForegroundWindow(hWnd);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }

    private static bool SendKeyPress(ushort scanCode, ushort virtualKey, int holdMilliseconds)
    {
        int size = Marshal.SizeOf(typeof(INPUT));

        INPUT[] down = new INPUT[1];
        down[0].type = INPUT_KEYBOARD;
        down[0].U.ki = new KEYBDINPUT
        {
            wVk = virtualKey,
            wScan = scanCode,
            dwFlags = KEYEVENTF_SCANCODE,
            time = 0,
            dwExtraInfo = UIntPtr.Zero
        };

        INPUT[] up = new INPUT[1];
        up[0].type = INPUT_KEYBOARD;
        up[0].U.ki = new KEYBDINPUT
        {
            wVk = virtualKey,
            wScan = scanCode,
            dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP,
            time = 0,
            dwExtraInfo = UIntPtr.Zero
        };

        if (SendInput(1, down, size) != 1)
        {
            return false;
        }

        Thread.Sleep(holdMilliseconds);

        // Always attempt the key up so the Spacebar is never left stuck down.
        return SendInput(1, up, size) == 1;
    }

    // =====================================================================
    // Cleanup
    // =====================================================================

    public void Dispose()
    {
        _autoTrimMemory = false;
        _ecoActive = false;

        if (_trimTimer != null)
        {
            _trimTimer.Stop();
            _trimTimer.Dispose();
            _trimTimer = null;
        }

        // Let Windows sleep again (runs on the thread that disposes this object, normally the UI
        // thread that enabled it).
        if (_keepAwake)
        {
            SetKeepAwake(false);
        }

        DisposeTracking();
        _minimizeCts.Dispose();
    }
}
// === ProcessHelper.cs | PART 8 OF 8: END ===