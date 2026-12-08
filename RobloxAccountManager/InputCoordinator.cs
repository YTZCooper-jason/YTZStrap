// === PART 1 OF 1: START ===
using System;
using System.Threading;
using System.Threading.Tasks;

namespace RobloxAccountManager;

/// <summary>
/// v2.2: One shared gate for anything that steals window focus or calls SendInput.
/// Anti-AFK (ProcessHelper) and scheduled or manual macros (MacroBroadcaster) both take
/// InputLock before they touch focus, so they never interleave key presses or fight over
/// the foreground window. While a new Roblox client is launching, background input is
/// paused so the new window can take focus without being pulled away.
/// </summary>
public static class InputCoordinator
{
    /// <summary>
    /// Only one input sender at a time. Take it with TryAcquireInputAsync and always give it
    /// back with ReleaseInput in a finally block.
    /// </summary>
    public static readonly SemaphoreSlim InputLock = new SemaphoreSlim(1, 1);

    // Pause end time as UTC ticks. Kept as a long so it can be read and updated atomically
    // with Interlocked; DateTime.MinValue.Ticks (0) means "not paused".
    private static long _globalInputPauseUntilUtcTicks = DateTime.MinValue.Ticks;

    // Upper bound for a single pause request, so a bad value cannot freeze input for hours.
    private const int MaxPauseSeconds = 300;

    /// <summary>
    /// The current pause end time (UTC). DateTime.MinValue when no pause was ever set.
    /// </summary>
    private static DateTime _globalInputPauseUntilUtc
    {
        get => new DateTime(Interlocked.Read(ref _globalInputPauseUntilUtcTicks), DateTimeKind.Utc);
    }

    /// <summary>
    /// True while background input (Anti-AFK, scheduled macros) must not run.
    /// </summary>
    public static bool IsInputPaused => DateTime.UtcNow < _globalInputPauseUntilUtc;

    /// <summary>
    /// Phase 1 (Strap Launcher): raised by NotifyClientLaunching right after the input pause is
    /// set and immediately before RobloxLauncher starts a client (also before a client update
    /// check). FlagWatchdogEngine uses it to sync ClientAppSettings.json just in time. Handlers
    /// run synchronously on the launching thread, one by one; an exception in a handler is
    /// swallowed so a launch can never fail because of a subscriber.
    /// </summary>
    public static event Action? ClientLaunching;

    /// <summary>
    /// Call right before launching a Roblox client. Pauses background input for
    /// pauseSeconds from now. This only ever extends the pause: if a longer pause is
    /// already running (for example from an earlier launch), it is kept as it is.
    /// Phase 1: then raises ClientLaunching.
    /// </summary>
    public static void NotifyClientLaunching(int pauseSeconds = 10)
    {
        ExtendInputPause(pauseSeconds);
        RaiseClientLaunching();
    }

    /// <summary>
    /// Phase 1: calls every ClientLaunching handler, each in its own try/catch.
    /// </summary>
    private static void RaiseClientLaunching()
    {
        Action? handlers = ClientLaunching;
        if (handlers == null)
        {
            return;
        }

        foreach (Delegate handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action)handler).Invoke();
            }
            catch
            {
                // A subscriber must never break a launch.
            }
        }
    }

    /// <summary>
    /// The pause logic of NotifyClientLaunching (unchanged from v2.2): extends the global input
    /// pause to pauseSeconds from now, never shortening a longer pause.
    /// </summary>
    private static void ExtendInputPause(int pauseSeconds)
    {
        if (pauseSeconds <= 0)
        {
            return;
        }

        if (pauseSeconds > MaxPauseSeconds)
        {
            pauseSeconds = MaxPauseSeconds;
        }

        long proposed = DateTime.UtcNow.AddSeconds(pauseSeconds).Ticks;

        while (true)
        {
            long current = Interlocked.Read(ref _globalInputPauseUntilUtcTicks);
            if (proposed <= current)
            {
                // An equal or later pause is already set. Never shorten it.
                return;
            }

            if (Interlocked.CompareExchange(ref _globalInputPauseUntilUtcTicks, proposed, current) == current)
            {
                return;
            }

            // Another thread changed the value between the read and the swap. Try again.
        }
    }

    /// <summary>
    /// Tries to take InputLock. Returns false at once while input is paused, false if the
    /// lock is not free within timeoutMs, and false if ct is cancelled. Returns true only
    /// when the caller now holds the lock and must call ReleaseInput afterwards.
    /// </summary>
    public static async Task<bool> TryAcquireInputAsync(int timeoutMs = 1500, CancellationToken ct = default)
    {
        if (IsInputPaused)
        {
            return false;
        }

        if (timeoutMs < 0)
        {
            timeoutMs = Timeout.Infinite;
        }

        bool acquired;
        try
        {
            acquired = await InputLock.WaitAsync(timeoutMs, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        if (!acquired)
        {
            return false;
        }

        // A client may have started launching while we waited. If so, give the lock back
        // instead of stealing focus from the new window.
        if (IsInputPaused)
        {
            ReleaseInput();
            return false;
        }

        return true;
    }

    /// <summary>
    /// Gives InputLock back. Safe to call more than once: if the lock is already free it
    /// does nothing, so an extra release can never let two senders in at the same time.
    /// Only call it after TryAcquireInputAsync returned true.
    /// </summary>
    public static void ReleaseInput()
    {
        if (InputLock.CurrentCount != 0)
        {
            // Already released (or never taken). Nothing to do.
            return;
        }

        try
        {
            InputLock.Release();
        }
        catch (SemaphoreFullException)
        {
            // Another thread released it between the check and this call. Ignore.
        }
    }
}
// === PART 1 OF 1: END ===