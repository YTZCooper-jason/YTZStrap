// === PART 1 OF 2: START ===
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RobloxAccountManager;

/// <summary>
/// Phase 1: the tuning policy ProcessTuner applies.
/// </summary>
public enum ProcessTuningMode
{
    /// <summary>One client: High priority, no power throttling, every core.</summary>
    SingleAccountMain,

    /// <summary>2+ clients: Main boosted, alts low priority, optional core reservation and RAM trim.</summary>
    MultiAltFarming,

    /// <summary>Tuner switched off: processes are left as they are.</summary>
    Off
}

/// <summary>
/// Phase 1: one row of the tuner's per-process view.
/// </summary>
public sealed record TunedClientInfo(int Pid, string? Alias, bool IsMain, long WorkingSetMb,
    string Priority, bool InBootGrace, bool OwnedByEco)
{
    /// <summary>Phase 9: when the process started (local time), or null when it cannot be read.</summary>
    public DateTime? StartTime { get; init; }

    /// <summary>Phase 9: CPU use since the previous tick, % of the whole machine (-1 on the first sample).</summary>
    public double CpuPercent { get; init; } = -1;
}

/// <summary>
/// Phase 1 (Strap Launcher): OS-level CPU priority, core affinity and RAM trimmer.
///
/// Works next to ProcessHelper, never against it:
/// - Every process keeps ProcessHelper's 25 second boot grace (ProcessHelper.BootGraceSeconds):
///   a client younger than that is not touched at all, so it is tuned on the first tick after
///   its boot grace ("right after launch" without disturbing the map load).
/// - While ProcessHelper's Eco Mode (silent 4 s Eco-Purge, 400 MB cap, EcoQoS, CPU pinning) is
///   active, alts belong to Eco Mode: the tuner does not change their priority, affinity or
///   working set, so the two never fight. The Main account is never touched by Eco Mode, so the
///   tuner always owns the Main boost.
/// - The foreground Roblox window (and the one focused in the last 5 seconds) and a client that
///   waits on a human verification check are never throttled, matching ProcessHelper's
///   Foreground Auto-Boost.
/// - Nothing here sends input or moves windows, so Anti-AFK is unaffected.
///
/// Call Tick from the UI thread (it reads ProcessHelper's tracked clients). Never throws.
/// </summary>
public sealed class ProcessTuner : IDisposable
{
    // ---------- P/Invoke ----------

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(IntPtr hProcess, int processInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE processInformation, int processInformationSize);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    private const int ProcessPowerThrottling = 4;
    private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;

    // ---------- Constants ----------

    public const int DefaultTrimIntervalSeconds = 60;
    public const int ForegroundCooldownSeconds = 5;
    private const string RobloxProcessName = ProcessHelper.RobloxProcessName;

    // ---------- Settings (UI thread) ----------

    /// <summary>Master switch. Turning it off restores every process the tuner changed.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Priority of the Main client (and of the only client in single mode).</summary>
    public ProcessPriorityClass MainPriority { get; set; } = ProcessPriorityClass.High;

    /// <summary>Turn Windows power throttling (EcoQoS) off for the Main client.</summary>
    public bool DisableMainPowerThrottling { get; set; } = true;

    /// <summary>Alt priority in multi mode: BelowNormal (default) or Idle.</summary>
    public bool UseIdlePriorityForAlts { get; set; } = false;

    /// <summary>Keep alts off the first ReservedCoreCount logical cores in multi mode.</summary>
    public bool ReserveCoresForMain { get; set; } = false;

    /// <summary>How many of the first logical cores are kept free for Windows and Main (1 to 4).</summary>
    public int ReservedCoreCount { get; set; } = 2;

    /// <summary>Trim alt working sets with EmptyWorkingSet every TrimIntervalSeconds in multi mode.</summary>
    public bool EnablePeriodicTrim { get; set; } = true;

    public int TrimIntervalSeconds { get; set; } = DefaultTrimIntervalSeconds;

    /// <summary>
    /// Set by the UI from the FlagWatchdogEngine's active profile. With one running client a
    /// MultiAltPotato hint selects Multi-Alt tuning; 2+ clients are always Multi-Alt. Null means
    /// "decide from the running client count".
    /// </summary>
    public FlagProfileKind? ProfileHint { get; set; }

    // ---------- Live metrics ----------

    public int ActiveClientCount { get; private set; }
    public long TotalRobloxRamMB { get; private set; }
    public long TotalRamSavedMB { get; private set; }
    public long LastTrimSavedMB { get; private set; }
    public DateTime? LastTrimTime { get; private set; }
    public ProcessTuningMode CurrentTuningMode { get; private set; } = ProcessTuningMode.Off;
    public string LastNote { get; private set; } = "Tuner idle.";
    public IReadOnlyList<TunedClientInfo> Clients { get; private set; } = Array.Empty<TunedClientInfo>();

    // ---------- State ----------

    private readonly ProcessHelper _processes;
    private readonly HashSet<int> _priorityTouched = new();
    private readonly HashSet<int> _affinityTouched = new();
    private readonly HashSet<int> _throttleTouched = new();
    private readonly Dictionary<int, DateTime> _lastForegroundUtc = new();
    private DateTime _nextTrimUtc = DateTime.UtcNow.AddSeconds(DefaultTrimIntervalSeconds);
    private bool _disposed;

    public ProcessTuner(ProcessHelper processes)
    {
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
    }

    // ---------- Main entry ----------

    /// <summary>
    /// One maintenance pass. Call every few seconds from the UI thread (for example a 5 s
    /// WinForms timer). Never throws.
    /// </summary>
    public void Tick()
    {
        if (_disposed) return;

        Process[] processes = Array.Empty<Process>();

        try
        {
            processes = Process.GetProcessesByName(RobloxProcessName);
            DateTime now = DateTime.UtcNow;

            Dictionary<int, TrackedClient> tracked = SnapshotTracked();
            int foregroundPid = GetForegroundRobloxPid();
            if (foregroundPid != 0) _lastForegroundUtc[foregroundPid] = now;

            var live = new List<Process>();
            long totalBytes = 0;

            foreach (Process process in processes)
            {
                try
                {
                    if (process.HasExited) continue;
                    live.Add(process);
                    totalBytes += process.WorkingSet64;
                }
                catch
                {
                    // Access denied or exited.
                }
            }

            ActiveClientCount = live.Count;
            TotalRobloxRamMB = totalBytes / (1024 * 1024);

            ForgetDeadPids(live);

            // Phase 9: --no-background-tune: read-only (the client list still updates).
            if (LiveClientGuard.BackgroundTuneDisabled)
            {
                CurrentTuningMode = ProcessTuningMode.Off;
                Clients = BuildRows(live, tracked);
                LastNote = "Tuner " + LiveClientGuard.SkippedNote + ".";
                return;
            }

            ProcessTuningMode mode = !Enabled || live.Count == 0
                ? ProcessTuningMode.Off
                : ResolveMode(live.Count);

            if (mode != CurrentTuningMode && CurrentTuningMode != ProcessTuningMode.Off)
            {
                // A mode change starts from a clean slate.
                RestoreAll(live);
            }

            CurrentTuningMode = mode;

            if (mode == ProcessTuningMode.Off)
            {
                if (!Enabled && (_priorityTouched.Count > 0 || _affinityTouched.Count > 0 || _throttleTouched.Count > 0))
                {
                    RestoreAll(live);
                }

                Clients = BuildRows(live, tracked);
                LastNote = Enabled ? "No Roblox clients running." : "Tuner off.";
                return;
            }

            bool ecoActive = _processes.EcoModeEnabled;
            bool trimDue = mode == ProcessTuningMode.MultiAltFarming && EnablePeriodicTrim && !ecoActive &&
                           now >= _nextTrimUtc;
            long trimmedBytes = 0;
            int trimmedCount = 0;

            foreach (Process process in live)
            {
                int pid;
                try
                {
                    pid = process.Id;
                }
                catch
                {
                    continue;
                }

                if (IsInBootGrace(process)) continue;

                tracked.TryGetValue(pid, out TrackedClient? client);
                bool isMain = client?.IsMain == true;
                bool protectedClient = IsForegroundOrRecent(pid, now) || client?.NeedsHumanVerification == true;

                if (mode == ProcessTuningMode.SingleAccountMain)
                {
                    // An alt that Eco Mode owns stays with Eco Mode, even when it runs alone.
                    if (ecoActive && !isMain) continue;

                    ApplyBoost(process, pid);
                    continue;
                }

                // Multi-Alt farming.
                if (isMain)
                {
                    ApplyBoost(process, pid);
                    continue;
                }

                if (ecoActive) continue; // Eco Mode owns alts (priority, affinity, purge).

                if (protectedClient)
                {
                    // Foreground or human check: full speed, like Foreground Auto-Boost.
                    SetPriority(process, pid, ProcessPriorityClass.Normal);
                    continue;
                }

                SetPriority(process, pid, UseIdlePriorityForAlts ? ProcessPriorityClass.Idle : ProcessPriorityClass.BelowNormal);

                if (ReserveCoresForMain)
                {
                    IntPtr mask = GetAltAffinityMask(ReservedCoreCount);
                    if (mask != IntPtr.Zero) SetAffinity(process, pid, mask);
                }
                else if (_affinityTouched.Contains(pid))
                {
                    RestoreAffinity(process, pid);
                }

                if (trimDue)
                {
                    long saved = TrimProcess(process);
                    if (saved >= 0)
                    {
                        trimmedBytes += saved;
                        trimmedCount++;
                    }
                }
            }

            if (trimDue)
            {
                _nextTrimUtc = now.AddSeconds(Math.Max(15, TrimIntervalSeconds));
                RecordTrim(trimmedBytes);
            }

            Clients = BuildRows(live, tracked);

            LastNote = mode == ProcessTuningMode.SingleAccountMain
                ? "Main Boost: " + MainPriority + " priority, all cores" +
                  (DisableMainPowerThrottling ? ", power throttling off." : ".")
                : "Multi-Alt: alts " + (ecoActive ? "managed by Eco Mode" :
                      (UseIdlePriorityForAlts ? "Idle" : "BelowNormal") +
                      (ReserveCoresForMain ? ", cores 0-" + (Math.Clamp(ReservedCoreCount, 1, 4) - 1) + " reserved" : string.Empty)) +
                  (trimDue ? ", trimmed " + trimmedCount + " (" + (trimmedBytes / (1024 * 1024)) + " MB)" : string.Empty) + ".";
        }
        catch (Exception ex)
        {
            LastNote = "Tuner pass failed: " + ex.Message;
        }
        finally
        {
            foreach (Process process in processes)
            {
                process.Dispose();
            }
        }
    }

    /// <summary>
    /// "Trim All Alt RAM Now": EmptyWorkingSet on every non-Main client that is past its boot
    /// grace and not in the foreground. Works with or without Eco Mode (trimming never fights
    /// the Eco-Purge). Returns how many were trimmed and the MB freed. Never throws.
    /// </summary>
    public (int Trimmed, long SavedMb) TrimAllAltsNow()
    {
        if (LiveClientGuard.BackgroundTuneDisabled)
        {
            LastNote = "Trim " + LiveClientGuard.SkippedNote + ".";
            return (0, 0);
        }

        Process[] processes = Array.Empty<Process>();
        long savedBytes = 0;
        int trimmed = 0;

        try
        {
            processes = Process.GetProcessesByName(RobloxProcessName);
            Dictionary<int, TrackedClient> tracked = SnapshotTracked();
            DateTime now = DateTime.UtcNow;
            int foregroundPid = GetForegroundRobloxPid();
            if (foregroundPid != 0) _lastForegroundUtc[foregroundPid] = now;

            foreach (Process process in processes)
            {
                try
                {
                    if (process.HasExited) continue;
                    int pid = process.Id;

                    if (tracked.TryGetValue(pid, out TrackedClient? client) && client.IsMain) continue;
                    if (IsInBootGrace(process) || IsForegroundOrRecent(pid, now)) continue;

                    long saved = TrimProcess(process);
                    if (saved >= 0)
                    {
                        savedBytes += saved;
                        trimmed++;
                    }
                }
                catch
                {
                    // Skip this one.
                }
            }
        }
        catch
        {
            // Could not list processes.
        }
        finally
        {
            foreach (Process process in processes)
            {
                process.Dispose();
            }
        }

        RecordTrim(savedBytes);
        LastNote = "Trimmed " + trimmed + " alt client(s), freed about " + (savedBytes / (1024 * 1024)) + " MB.";
        return (trimmed, savedBytes / (1024 * 1024));
    }

    /// <summary>Puts every process the tuner changed back to Normal priority, all cores and
    /// default throttling. Never throws.</summary>
    public void RestoreAllNow()
    {
        if (LiveClientGuard.BackgroundTuneDisabled) return;

        Process[] processes = Array.Empty<Process>();

        try
        {
            processes = Process.GetProcessesByName(RobloxProcessName);
            RestoreAll(processes.ToList());
        }
        catch
        {
            // Ignore.
        }
        finally
        {
            foreach (Process process in processes)
            {
                process.Dispose();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        RestoreAllNow();
        _disposed = true;
    }

    // ---------- Policy ----------

    /// <summary>
    /// 2+ live clients always means Multi-Alt (so "Force Main" FastFlags can never push ten
    /// clients to High priority). With one client, Multi-Alt is used only when the profile hint
    /// says so (for example the first client of a group launch).
    /// </summary>
    private ProcessTuningMode ResolveMode(int liveCount)
    {
        if (liveCount >= 2)
        {
            return ProcessTuningMode.MultiAltFarming;
        }

        return ProfileHint == FlagProfileKind.MultiAltPotato
            ? ProcessTuningMode.MultiAltFarming
            : ProcessTuningMode.SingleAccountMain;
    }

    private void ApplyBoost(Process process, int pid)
    {
        SetPriority(process, pid, MainPriority);

        if (DisableMainPowerThrottling)
        {
            SetPowerThrottling(process, pid, throttle: false);
        }

        if (_affinityTouched.Contains(pid))
        {
            RestoreAffinity(process, pid);
        }
    }

    private void SetPriority(Process process, int pid, ProcessPriorityClass wanted)
    {
        try
        {
            if (process.PriorityClass != wanted)
            {
                process.PriorityClass = wanted;
            }

            if (wanted == ProcessPriorityClass.Normal)
            {
                _priorityTouched.Remove(pid);
            }
            else
            {
                _priorityTouched.Add(pid);
            }
        }
        catch (Win32Exception)
        {
            // Access denied (elevated client) or High refused: leave it.
        }
        catch (InvalidOperationException)
        {
            // Exited meanwhile.
        }
    }

    /// <summary>
    /// Best-effort SetProcessInformation(ProcessPowerThrottling). throttle false explicitly
    /// opts the process out of EcoQoS execution-speed throttling. Older Windows simply returns
    /// false and nothing changes.
    /// </summary>
    private void SetPowerThrottling(Process process, int pid, bool throttle)
    {
        try
        {
            var state = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
                StateMask = throttle ? PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0
            };

            if (SetProcessInformation(process.Handle, ProcessPowerThrottling, ref state,
                    Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>()))
            {
                _throttleTouched.Add(pid);
            }
        }
        catch (Win32Exception)
        {
            // Access denied.
        }
        catch (InvalidOperationException)
        {
            // Exited.
        }
        catch (EntryPointNotFoundException)
        {
            // Windows 7: no SetProcessInformation.
        }
    }

    /// <summary>Lets Windows decide throttling again (ControlMask 0).</summary>
    private void ResetPowerThrottling(Process process, int pid)
    {
        try
        {
            var state = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                ControlMask = 0,
                StateMask = 0
            };

            SetProcessInformation(process.Handle, ProcessPowerThrottling, ref state,
                Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
        }
        catch
        {
            // Best effort.
        }

        _throttleTouched.Remove(pid);
    }

    private void SetAffinity(Process process, int pid, IntPtr mask)
    {
        try
        {
            if (process.ProcessorAffinity != mask)
            {
                process.ProcessorAffinity = mask;
            }

            _affinityTouched.Add(pid);
        }
        catch (Win32Exception)
        {
            // Not allowed.
        }
        catch (InvalidOperationException)
        {
            // Exited.
        }
    }

    private void RestoreAffinity(Process process, int pid)
    {
        try
        {
            IntPtr all = GetAllCoresMask();
            if (process.ProcessorAffinity != all)
            {
                process.ProcessorAffinity = all;
            }
        }
        catch
        {
            // Best effort.
        }

        _affinityTouched.Remove(pid);
    }

    private void RestoreAll(List<Process> live)
    {
        foreach (Process process in live)
        {
            int pid;
            try
            {
                if (process.HasExited) continue;
                pid = process.Id;
            }
            catch
            {
                continue;
            }

            // Eco Mode owns alts it has handled; leave its settings in place.
            bool ecoOwned = _processes.EcoModeEnabled && !IsTrackedMain(pid);

            if (_priorityTouched.Contains(pid) && !ecoOwned)
            {
                try
                {
                    process.PriorityClass = ProcessPriorityClass.Normal;
                }
                catch
                {
                    // Best effort.
                }
            }

            _priorityTouched.Remove(pid);

            if (_affinityTouched.Contains(pid))
            {
                if (ecoOwned) _affinityTouched.Remove(pid);
                else RestoreAffinity(process, pid);
            }

            if (_throttleTouched.Contains(pid))
            {
                if (ecoOwned) _throttleTouched.Remove(pid);
                else ResetPowerThrottling(process, pid);
            }
        }
    }

    private bool IsTrackedMain(int pid)
    {
        try
        {
            return _processes.GetTrackedClients().Any(c => c.Pid == pid && c.IsMain && !c.Exited);
        }
        catch
        {
            return false;
        }
    }

    // ---------- RAM trim ----------
    // === PART 1 OF 2: END ===
    // === PART 2 OF 2: START ===
    /// <summary>EmptyWorkingSet on one process. Returns bytes freed (0 or more), or -1 on failure.</summary>
    private static long TrimProcess(Process process)
    {
        try
        {
            process.Refresh();
            long before = process.WorkingSet64;

            if (!EmptyWorkingSet(process.Handle)) return -1;

            process.Refresh();
            long after = process.WorkingSet64;

            return Math.Max(0, before - after);
        }
        catch
        {
            return -1;
        }
    }

    private void RecordTrim(long savedBytes)
    {
        long mb = savedBytes / (1024 * 1024);
        LastTrimSavedMB = mb;
        TotalRamSavedMB += mb;
        LastTrimTime = DateTime.Now;
    }

    // ---------- Helpers ----------

    private Dictionary<int, TrackedClient> SnapshotTracked()
    {
        var map = new Dictionary<int, TrackedClient>();

        try
        {
            foreach (TrackedClient client in _processes.GetTrackedClients())
            {
                if (client.Exited || client.Pid <= 0) continue;
                map[client.Pid] = client;
            }
        }
        catch
        {
            // Empty map: every client counts as an alt this pass.
        }

        return map;
    }

    private static bool IsInBootGrace(Process process)
    {
        try
        {
            return (DateTime.Now - process.StartTime).TotalSeconds < ProcessHelper.BootGraceSeconds;
        }
        catch
        {
            // StartTime unreadable (access denied): be safe and leave it alone.
            return true;
        }
    }

    private bool IsForegroundOrRecent(int pid, DateTime nowUtc)
    {
        return _lastForegroundUtc.TryGetValue(pid, out DateTime seen) &&
               (nowUtc - seen).TotalSeconds <= ForegroundCooldownSeconds;
    }

    private void ForgetDeadPids(List<Process> live)
    {
        var alive = new HashSet<int>();

        foreach (Process process in live)
        {
            try
            {
                alive.Add(process.Id);
            }
            catch
            {
                // Ignore.
            }
        }

        _priorityTouched.RemoveWhere(pid => !alive.Contains(pid));
        _affinityTouched.RemoveWhere(pid => !alive.Contains(pid));
        _throttleTouched.RemoveWhere(pid => !alive.Contains(pid));

        foreach (int pid in _lastForegroundUtc.Keys.Where(pid => !alive.Contains(pid)).ToList())
        {
            _lastForegroundUtc.Remove(pid);
        }
    }

    private List<TunedClientInfo> BuildRows(List<Process> live, Dictionary<int, TrackedClient> tracked)
    {
        var rows = new List<TunedClientInfo>();
        bool ecoActive = _processes.EcoModeEnabled;

        foreach (Process process in live)
        {
            try
            {
                int pid = process.Id;
                tracked.TryGetValue(pid, out TrackedClient? client);

                string priority;
                try
                {
                    priority = process.PriorityClass.ToString();
                }
                catch
                {
                    priority = "?";
                }

                bool isMain = client?.IsMain == true;

                // Phase 9: read-only health figures (start time and CPU since the last tick).
                DateTime? started = null;
                double cpu = -1;
                try
                {
                    started = process.StartTime;
                    TimeSpan total = process.TotalProcessorTime;
                    DateTime now = DateTime.UtcNow;

                    if (_cpuSamples.TryGetValue(pid, out (TimeSpan Cpu, DateTime At) last) && now > last.At)
                    {
                        double wall = (now - last.At).TotalMilliseconds * Environment.ProcessorCount;
                        cpu = Math.Round(Math.Clamp((total - last.Cpu).TotalMilliseconds / wall * 100.0, 0, 100), 1);
                    }

                    _cpuSamples[pid] = (total, now);
                }
                catch
                {
                    // Access denied or exited: no health figures for this row.
                }

                rows.Add(new TunedClientInfo(pid, client?.Alias, isMain,
                    process.WorkingSet64 / (1024 * 1024), priority, IsInBootGrace(process),
                    ecoActive && !isMain) { StartTime = started, CpuPercent = cpu });
            }
            catch
            {
                // Skip.
            }
        }

        // Forget processes that are gone.
        var livePids = new HashSet<int>(rows.Select(r => r.Pid));
        foreach (int gone in _cpuSamples.Keys.Where(p => !livePids.Contains(p)).ToList())
        {
            _cpuSamples.Remove(gone);
        }

        return rows;
    }

    private readonly Dictionary<int, (TimeSpan Cpu, DateTime At)> _cpuSamples = new();

    private static int GetForegroundRobloxPid()
    {
        try
        {
            IntPtr foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero) return 0;

            GetWindowThreadProcessId(foreground, out uint pid);
            if (pid == 0) return 0;

            using Process process = Process.GetProcessById((int)pid);
            return string.Equals(process.ProcessName, RobloxProcessName, StringComparison.OrdinalIgnoreCase)
                ? (int)pid
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Every logical core except the first reservedCores (clamped 1 to 4). Returns IntPtr.Zero
    /// (no pinning) when that would leave fewer than two cores for the alts.
    /// </summary>
    public static IntPtr GetAltAffinityMask(int reservedCores)
    {
        int cores = Math.Min(Environment.ProcessorCount, 64);
        int reserved = Math.Clamp(reservedCores, 1, 4);

        if (cores - reserved < 2) return IntPtr.Zero;

        long all = cores >= 64 ? -1L : (1L << cores) - 1;
        long reservedMask = (1L << reserved) - 1;

        return new IntPtr(all & ~reservedMask);
    }

    private static IntPtr GetAllCoresMask()
    {
        int cores = Environment.ProcessorCount;
        long mask = cores >= 64 ? -1L : (1L << cores) - 1;
        return new IntPtr(mask);
    }
}
// === PART 2 OF 2: END ===