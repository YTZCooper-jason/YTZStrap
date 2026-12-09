namespace RobloxAccountManager;

/// <summary>
/// Phase 9: one switch that keeps this app's hands off every running Roblox client.
///
/// Set by the <c>--no-background-tune</c> command-line flag (for automated UI / screenshot checks).
/// While it is on, every place that would change a live RobloxPlayerBeta process returns without
/// doing anything: the process tuner (priority, affinity, power throttling, trims), Auto
/// Eco-Purge and RAM trims, alt window shrinking and arranging, Auto-Mute, Anti-AFK and macro
/// input (MacroEngine and MacroBroadcaster), the client watchdog and stale-log closes, rolling
/// restarts, the Scheduled Auto-Cycle, and the close / kill-switch actions. v1.8: it also blocks
/// every Roblox launch (account launches, the default client, protocol forwarding and the
/// client updater), because a new client can make Roblox close one that is already running.
/// Reading process
/// information (RAM, CPU, uptime, logs) still works, so the UI shows real data.
/// </summary>
public static class LiveClientGuard
{
    private static int _suspended;

    /// <summary>True when the app must not change any running Roblox client.</summary>
    public static bool BackgroundTuneDisabled
    {
        get => Volatile.Read(ref _suspended) == 1;
        set => Volatile.Write(ref _suspended, value ? 1 : 0);
    }

    /// <summary>Shown in the status bar / notes when an action was skipped because of the flag.</summary>
    public const string SkippedNote = "skipped: started with --no-background-tune (live Roblox clients are never touched)";

    /// <summary>v1.8: why a launch was refused.</summary>
    public const string LaunchBlockedNote = "Launching Roblox is disabled: this copy was started with --no-background-tune (automated checks never start a client).";

    /// <summary>v1.8: throws InvalidOperationException (LaunchBlockedNote) while launches are blocked.</summary>
    public static void ThrowIfLaunchBlocked()
    {
        if (BackgroundTuneDisabled) throw new InvalidOperationException(LaunchBlockedNote);
    }
}
