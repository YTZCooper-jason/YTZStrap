// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace RobloxAccountManager;

/// <summary>v2.0: what Solo Game Boost is doing right now (for Solo Home, the HUD and the Presets page).</summary>
public sealed record SoloBoostStatus(bool Enabled, bool Active, int BoostedClients, bool TimerHeld, int Trimmed, string Note)
{
    public static readonly SoloBoostStatus Off = new(false, false, 0, false, 0, "Solo Game Boost is off.");
}

/// <summary>
/// v2.0: Solo Game Boost &amp; Input Latency Reducer. For every live Solo MAIN client (the PIDs in
/// ProcessTuner's protected Main set: Solo Home, pins, the hopper/sniper, Solo browser links):
///  1. HIGH_PRIORITY_CLASS, and Windows power throttling switched off for the process
///     (SetProcessInformation ProcessPowerThrottling: EXECUTION_SPEED and IGNORE_TIMER_RESOLUTION
///     in ControlMask, StateMask 0), so EcoQoS never parks the game on efficiency cores and
///     Windows 11 keeps honouring the game's own 1 ms timer requests while its window is covered.
///  2. timeBeginPeriod(1) while at least one Solo client runs; timeEndPeriod(1) as soon as none
///     does, when the boost is turned off and when YTZStrap exits (Dispose).
///  3. One gentle working-set trim 25 s after the client started (once the first map assets are
///     in), never again for that client, and never for a client that was already running for more
///     than 2 minutes when YTZStrap first saw it (no trim in the middle of a match).
/// Win32 process APIs only (OpenProcess / SetPriorityClass / SetProcessInformation /
/// SetProcessWorkingSetSize): no memory is read or written. Under --no-background-tune /
/// --layout-audit no process is opened at all (LiveClientGuard).
/// Tick runs on a worker thread; it never blocks the UI.
/// </summary>
public sealed class SoloBoostEngine : IDisposable
{
    public static readonly TimeSpan PostLoadTrimDelay = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan TrimWindow = TimeSpan.FromMinutes(2);

    private const uint PROCESS_SET_INFORMATION = 0x0200;
    private const uint PROCESS_SET_QUOTA = 0x0100;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint HIGH_PRIORITY_CLASS = 0x80;
    private const uint NORMAL_PRIORITY_CLASS = 0x20;
    private const int ProcessPowerThrottling = 4;
    private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;
    private const uint PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetPriorityClass(IntPtr process, uint priorityClass);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetPriorityClass(IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PROCESS_POWER_THROTTLING_STATE info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessInformation(IntPtr process, int infoClass, ref PROCESS_POWER_THROTTLING_STATE info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint period);

    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint period);

    private sealed class BoostedClient
    {
        public DateTime StartUtc;
        public DateTime FirstSeenUtc;
        public bool Trimmed;
        public bool TrimSkipped;
    }

    private readonly object _gate = new();
    private readonly Dictionary<int, BoostedClient> _clients = new();
    private bool _timerHeld;
    private int _trimmedTotal;
    private bool _disposed;
    private volatile bool _enabled = true;
    private volatile SoloBoostStatus _status = SoloBoostStatus.Off;

    /// <summary>The Solo Game Boost switch (StrapSettings.SoloGameBoost). Off restores Normal priority and releases the timer.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            if (!value) Task.Run(ReleaseAll);
        }
    }

    public SoloBoostStatus Status => _status;

    /// <summary>
    /// v2.3 (Client Health): reads a process's priority class and whether Windows power throttling
    /// (EcoQoS) is switched off for it, with PROCESS_QUERY_LIMITED_INFORMATION only: nothing is
    /// changed. throttlingOff is null when Windows does not report it. False when the process could
    /// not be opened. Under --no-background-tune / --layout-audit no process is opened at all.
    /// </summary>
    public static bool TryReadProcessState(int pid, out System.Diagnostics.ProcessPriorityClass? priority, out bool? throttlingOff)
    {
        priority = null;
        throttlingOff = null;
        if (pid <= 0 || LiveClientGuard.BackgroundTuneDisabled) return false;

        IntPtr handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return false;

        try
        {
            uint cls = GetPriorityClass(handle);
            if (cls != 0) priority = (System.Diagnostics.ProcessPriorityClass)(int)cls;

            var state = new PROCESS_POWER_THROTTLING_STATE { Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION };
            if (GetProcessInformation(handle, ProcessPowerThrottling, ref state, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>()))
            {
                // Off = YTZStrap (or the game) took control of EXECUTION_SPEED and cleared it.
                throttlingOff = (state.ControlMask & PROCESS_POWER_THROTTLING_EXECUTION_SPEED) != 0 &&
                                (state.StateMask & PROCESS_POWER_THROTTLING_EXECUTION_SPEED) == 0;
            }

            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>True while pid is a boosted Solo client.</summary>
    public bool IsBoosted(int pid)
    {
        lock (_gate) return _clients.ContainsKey(pid);
    }

    /// <summary>
    /// One pass (call every ~2 s from a worker): boosts new Solo Main clients, keeps the 1 ms
    /// timer while any runs, does the single post-load trim, forgets exited clients.
    /// </summary>
    public void Tick(IReadOnlyCollection<int> soloMainPids)
    {
        if (_disposed) return;

        if (LiveClientGuard.BackgroundTuneDisabled)
        {
            lock (_gate) SetTimer(false);
            _status = new SoloBoostStatus(_enabled, false, 0, false, 0, "Solo Game Boost: " + LiveClientGuard.SkippedNote + ".");
            return;
        }

        if (!_enabled)
        {
            _status = SoloBoostStatus.Off;
            return;
        }

        lock (_gate)
        {
            DateTime now = DateTime.UtcNow;
            var live = new HashSet<int>();

            foreach (int pid in soloMainPids)
            {
                if (pid <= 0 || !IsRobloxPlayer(pid)) continue;
                if (ProcessTuner.IsUntouchedClient(pid)) continue; // v3.0: RobloxPlayerBeta Compatibility Mode: no priority, EcoQoS, timer or trim
                live.Add(pid);

                if (!_clients.TryGetValue(pid, out BoostedClient? client))
                {
                    client = new BoostedClient { StartUtc = TryGetStartUtc(pid) ?? now, FirstSeenUtc = now };
                    client.TrimSkipped = now - client.StartUtc > TrimWindow; // already mid-game: never trim
                    _clients[pid] = client;
                }

                // Re-asserted each pass only when Windows (or another tool) changed it back.
                ApplyBoost(pid);

                if (!client.Trimmed && !client.TrimSkipped && now - client.StartUtc >= PostLoadTrimDelay)
                {
                    client.Trimmed = true;
                    if (TrimOnce(pid)) _trimmedTotal++;
                }
            }

            foreach (int gone in _clients.Keys.Where(p => !live.Contains(p)).ToList()) _clients.Remove(gone);

            SetTimer(_clients.Count > 0);

            _status = _clients.Count == 0
                ? new SoloBoostStatus(true, false, 0, false, _trimmedTotal, "Ready: boosts your Solo game the moment it starts.")
                : new SoloBoostStatus(true, true, _clients.Count, _timerHeld, _trimmedTotal,
                    "BOOST ON: High priority, no power throttling, 1 ms timer" +
                    (_clients.Values.Any(c => !c.Trimmed && !c.TrimSkipped) ? ", post-load trim pending." : "."));
        }
    }

    private static bool IsRobloxPlayer(int pid)
    {
        string? image = IsolatedClientManager.TryGetImagePath(pid);
        // v3.0 Unified Roblox Client Identity: any game client identity, not only RobloxPlayerBeta.exe.
        return image != null && RobloxProcessIdentity.IsGameProcessName(Path.GetFileNameWithoutExtension(image));
    }

    private static DateTime? TryGetStartUtc(int pid)
    {
        IntPtr handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            return GetProcessTimes(handle, out long created, out _, out _, out _) ? DateTime.FromFileTimeUtc(created) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static void ApplyBoost(int pid)
    {
        IntPtr handle = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return;
        try
        {
            if (GetPriorityClass(handle) != HIGH_PRIORITY_CLASS) SetPriorityClass(handle, HIGH_PRIORITY_CLASS);

            var state = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED | PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION,
                StateMask = 0 // both throttles off
            };
            if (!SetProcessInformation(handle, ProcessPowerThrottling, ref state, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>()))
            {
                // Older Windows 10 does not know IGNORE_TIMER_RESOLUTION: execution speed only.
                state.ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED;
                SetProcessInformation(handle, ProcessPowerThrottling, ref state, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
            }
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static void RestoreDefaults(int pid)
    {
        IntPtr handle = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return;
        try
        {
            if (GetPriorityClass(handle) == HIGH_PRIORITY_CLASS) SetPriorityClass(handle, NORMAL_PRIORITY_CLASS);
            var state = new PROCESS_POWER_THROTTLING_STATE { Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION, ControlMask = 0, StateMask = 0 }; // Windows decides again
            SetProcessInformation(handle, ProcessPowerThrottling, ref state, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>SetProcessWorkingSetSize(-1, -1): Windows moves unused pages to standby (they come back on demand without a disk read).</summary>
    private static bool TrimOnce(int pid)
    {
        IntPtr handle = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return false;
        try
        {
            return SetProcessWorkingSetSize(handle, new IntPtr(-1), new IntPtr(-1));
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private void SetTimer(bool hold)
    {
        if (hold == _timerHeld) return;
        if (hold)
        {
            _timerHeld = timeBeginPeriod(1) == 0;
        }
        else
        {
            timeEndPeriod(1);
            _timerHeld = false;
        }
    }

    private void ReleaseAll()
    {
        lock (_gate)
        {
            if (!LiveClientGuard.BackgroundTuneDisabled)
            {
                foreach (int pid in _clients.Keys)
                {
                    try
                    {
                        if (IsRobloxPlayer(pid)) RestoreDefaults(pid);
                    }
                    catch (Win32Exception)
                    {
                        // Gone.
                    }
                }
            }

            _clients.Clear();
            SetTimer(false);
            _status = SoloBoostStatus.Off;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Exiting YTZStrap: the timer request is released; a running game keeps High priority
        // (restoring Normal mid-match would only cost it frames), Windows resets it when it exits.
        lock (_gate) SetTimer(false);
    }
}
