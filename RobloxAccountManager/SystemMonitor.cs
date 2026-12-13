// === SystemMonitor.cs | PART 1 OF 1: START ===
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace RobloxAccountManager;

/// <summary>
/// A snapshot of memory use. Roblox figures are the combined working set of every running
/// RobloxPlayerBeta process; system figures are for the whole machine.
/// </summary>
public sealed record ResourceSummary(
    int RobloxProcessCount,
    long RobloxBytes,
    long TotalPhysicalBytes,
    long AvailablePhysicalBytes,
    int SystemMemoryPercent)
{
    /// <summary>
    /// Status bar text, for example: "Roblox RAM: 2.41 GB (3 clients) | System RAM: 67%".
    /// </summary>
    public override string ToString()
    {
        string clients = RobloxProcessCount == 1 ? "1 client" : $"{RobloxProcessCount} clients";
        string roblox = $"Roblox RAM: {SystemMonitor.FormatBytes(RobloxBytes)} ({clients})";

        string system = SystemMemoryPercent >= 0
            ? $"System RAM: {SystemMemoryPercent}%"
            : "System RAM: n/a";

        return roblox + " | " + system;
    }
}

/// <summary>
/// Reads memory use of the Roblox clients and of Windows as a whole. Never shows UI and never
/// throws: anything unreadable is skipped, so it is safe to call from a timer.
/// v2.7: CurrentRamUsagePercent holds the last sampled system memory load, and
/// IsSystemRamCritical tells when it is above a threshold (92% by default).
/// </summary>
public static class SystemMonitor
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    private static double _currentRamUsagePercent = 0;

    // v2.7 (Gaming Performance: background load): whole-machine CPU load from GetSystemTimes,
    // measured between two calls (no timer of its own: the existing health samples drive it).
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

    private static readonly object CpuGate = new();
    private static (long Idle, long Total, DateTime AtUtc)? _lastCpu;
    private static int? _lastCpuPercent;

    /// <summary>
    /// v2.7: the system CPU load in percent since the previous call (at least 1 s apart; a closer call
    /// returns the last value). Null until two readings exist or when Windows does not report it.
    /// Never throws.
    /// </summary>
    public static int? SampleCpuLoadPercent()
    {
        try
        {
            if (!GetSystemTimes(out long idle, out long kernel, out long user)) return null;
            long total = kernel + user; // kernel time includes idle time
            DateTime now = DateTime.UtcNow;
            lock (CpuGate)
            {
                if (_lastCpu is { } last && now - last.AtUtc < TimeSpan.FromSeconds(1)) return _lastCpuPercent;
                int? percent = null;
                if (_lastCpu is { } prev && total > prev.Total)
                {
                    double busy = 1.0 - (double)(idle - prev.Idle) / (total - prev.Total);
                    percent = (int)Math.Round(Math.Clamp(busy, 0, 1) * 100);
                }

                _lastCpu = (idle, total, now);
                if (percent != null) _lastCpuPercent = percent;
                return percent ?? _lastCpuPercent;
            }
        }
        catch
        {
            return null;
        }
    }

    // =====================================================================
    // v2.8 Performance Intelligence: GPU load and the busiest CPU core (Windows' own performance
    // counters through pdh.dll, the source Task Manager uses). Like the CPU load above there is no
    // timer: each call collects since the previous one. Nothing reads or touches Roblox.
    // =====================================================================

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhAddEnglishCounter(IntPtr query, string counterPath, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern int PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr itemBuffer);

    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhFmtNoCap100 = 0x00008000;
    private const int PdhMoreData = unchecked((int)0x800007D2);

    private static readonly object PdhGate = new();
    private static IntPtr _pdhQuery;
    private static IntPtr _gpuCounter;
    private static IntPtr _coreCounter;
    private static bool _pdhFailed;
    private static DateTime _pdhLastUtc = DateTime.MinValue;
    private static (int? Gpu, int? Core) _pdhLast;

    /// <summary>
    /// v2.8: the 3D engine load of the busiest GPU and the load of the busiest CPU core, in percent,
    /// since the previous call (at least 1 s apart; a closer call returns the last values). Null
    /// values until two collections exist or when Windows does not offer the counter (GPU engine
    /// counters need Windows 10 1709 or later). Never throws.
    /// </summary>
    public static (int? GpuPercent, int? BusiestCorePercent) SamplePerformanceCounters()
    {
        DataAccessLog.Note("gpu-counters"); // v3.0 Data Access Viewer
        lock (PdhGate)
        {
            try
            {
                if (_pdhFailed) return (null, null);
                if (_pdhQuery == IntPtr.Zero)
                {
                    if (PdhOpenQuery(null, IntPtr.Zero, out _pdhQuery) != 0)
                    {
                        _pdhFailed = true;
                        return (null, null);
                    }

                    if (PdhAddEnglishCounter(_pdhQuery, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _gpuCounter) != 0) _gpuCounter = IntPtr.Zero;
                    if (PdhAddEnglishCounter(_pdhQuery, @"\Processor(*)\% Processor Time", IntPtr.Zero, out _coreCounter) != 0) _coreCounter = IntPtr.Zero;
                    PdhCollectQueryData(_pdhQuery);
                    _pdhLastUtc = DateTime.UtcNow;
                    return (null, null);
                }

                if (DateTime.UtcNow - _pdhLastUtc < TimeSpan.FromSeconds(1)) return _pdhLast;
                if (PdhCollectQueryData(_pdhQuery) != 0) return _pdhLast;
                _pdhLastUtc = DateTime.UtcNow;

                int? gpu = null, core = null;
                List<(string Name, double Value)> gpuItems = ReadCounterArray(_gpuCounter);
                if (gpuItems.Count > 0)
                {
                    // Instances are "pid_N_luid_0x..._0x..._phys_0_eng_N_engtype_3D": sum per adapter, take the busiest adapter.
                    gpu = (int)Math.Round(Math.Clamp(gpuItems
                        .GroupBy(i => AdapterOf(i.Name))
                        .Select(g => g.Sum(x => x.Value))
                        .DefaultIfEmpty(0).Max(), 0, 100));

                    // v2.9: the same instances say which adapter each process renders on (Graphics
                    // assignment validation): per pid, the adapter with the most 3D work.
                    var byPid = new Dictionary<int, (string Luid, double Percent)>();
                    foreach (IGrouping<(int Pid, string Luid), (string Name, double Value)> g in gpuItems.GroupBy(i => (PidOf(i.Name), AdapterOf(i.Name))))
                    {
                        if (g.Key.Pid <= 0) continue;
                        double sum = g.Sum(x => x.Value);
                        if (!byPid.TryGetValue(g.Key.Pid, out var best) || sum > best.Percent) byPid[g.Key.Pid] = (g.Key.Luid, sum);
                    }

                    _renderingAdapters = byPid;
                }
                else if (_gpuCounter != IntPtr.Zero)
                {
                    gpu = 0; // the counter exists, no process is rendering
                }

                List<(string Name, double Value)> cores = ReadCounterArray(_coreCounter).Where(i => i.Name != "_Total").ToList();
                if (cores.Count > 0) core = (int)Math.Round(Math.Clamp(cores.Max(c => c.Value), 0, 100));

                _pdhLast = (gpu, core);
                return _pdhLast;
            }
            catch
            {
                _pdhFailed = true;
                return (null, null);
            }
        }
    }

    private static IReadOnlyDictionary<int, (string Luid, double Percent)> _renderingAdapters = new Dictionary<int, (string, double)>();

    /// <summary>
    /// v2.9: from the last GPU counter collection (SamplePerformanceCounters), the adapter LUID each
    /// process rendered on and its 3D load. Empty until the counters have run. Read-only.
    /// </summary>
    public static IReadOnlyDictionary<int, (string Luid, double Percent)> RenderingAdapters
    {
        get
        {
            lock (PdhGate) return _renderingAdapters;
        }
    }

    private static int PidOf(string instance)
    {
        // "pid_1234_luid_...": the number after "pid_".
        if (!instance.StartsWith("pid_", StringComparison.OrdinalIgnoreCase)) return 0;
        int end = instance.IndexOf('_', 4);
        return end > 4 && int.TryParse(instance.AsSpan(4, end - 4), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int pid) ? pid : 0;
    }

    private static string AdapterOf(string instance)
    {
        int luid = instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
        int phys = instance.IndexOf("_phys", StringComparison.OrdinalIgnoreCase);
        return luid >= 0 && phys > luid ? instance[luid..phys] : instance;
    }

    private static List<(string Name, double Value)> ReadCounterArray(IntPtr counter)
    {
        var list = new List<(string, double)>();
        if (counter == IntPtr.Zero) return list;

        uint size = 0;
        int status = PdhGetFormattedCounterArray(counter, PdhFmtDouble | PdhFmtNoCap100, ref size, out uint count, IntPtr.Zero);
        if (status != PdhMoreData || size == 0) return list;

        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, PdhFmtDouble | PdhFmtNoCap100, ref size, out count, buffer) != 0) return list;

            // PDH_FMT_COUNTERVALUE_ITEM_W: szName (pointer), then PDH_FMT_COUNTERVALUE { CStatus, padding, double }.
            int itemSize = IntPtr.Size + 16;
            for (int i = 0; i < count; i++)
            {
                IntPtr item = buffer + i * itemSize;
                string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? string.Empty;
                uint cstatus = (uint)Marshal.ReadInt32(item + IntPtr.Size);
                if (cstatus is not (0 or 1)) continue; // PDH_CSTATUS_VALID_DATA / NEW_DATA
                double value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item + IntPtr.Size + 8));
                if (!double.IsNaN(value) && !double.IsInfinity(value)) list.Add((name, value));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return list;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DEVMODE devMode);

    private const int EnumCurrentSettings = -1;

    /// <summary>v2.8: the primary display's resolution and refresh rate (Windows' current mode), or null. Never throws.</summary>
    public static DisplayModeInfo? ReadDisplayMode()
    {
        try
        {
            var mode = new DEVMODE { dmDeviceName = string.Empty, dmFormName = string.Empty };
            mode.dmSize = (short)Marshal.SizeOf<DEVMODE>();
            if (!EnumDisplaySettings(null, EnumCurrentSettings, ref mode) || mode.dmPelsWidth <= 0) return null;
            int hz = mode.dmDisplayFrequency is > 1 and < 1000 ? mode.dmDisplayFrequency : 0;
            return new DisplayModeInfo(mode.dmPelsWidth, mode.dmPelsHeight, hz);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// v2.7: The system memory load in percent (0 to 100, with decimals) from the last sample
    /// taken by GetSummary, GetResourceSummary or IsSystemRamCritical. 0 until the first
    /// successful sample; a failed sample keeps the previous value. Thread-safe.
    /// </summary>
    public static double CurrentRamUsagePercent
    {
        get => Volatile.Read(ref _currentRamUsagePercent);
        private set => Volatile.Write(ref _currentRamUsagePercent, value);
    }

    /// <summary>
    /// v2.7: Takes a fresh memory sample (which also updates CurrentRamUsagePercent) and returns
    /// true when the system memory load is above thresholdPercent (clamped to 1 to 100, 92 by
    /// default). Returns false when memory figures cannot be read. Never throws.
    /// </summary>
    public static bool IsSystemRamCritical(double thresholdPercent = 92.0)
    {
        if (double.IsNaN(thresholdPercent))
        {
            thresholdPercent = 92.0;
        }

        double threshold = Math.Clamp(thresholdPercent, 1.0, 100.0);

        if (!TryReadMemoryStatus(out _, out _, out _))
        {
            return false;
        }

        return CurrentRamUsagePercent > threshold;
    }

    /// <summary>
    /// v2.7: Reads the system memory figures and updates CurrentRamUsagePercent, computed from
    /// the used share of physical memory (or Windows' own memory load when the total is
    /// unknown). False when they cannot be read. Never throws.
    /// </summary>
    private static bool TryReadMemoryStatus(out long totalBytes, out long availableBytes, out int loadPercent)
    {
        totalBytes = 0;
        availableBytes = 0;
        loadPercent = -1;

        try
        {
            var status = new MEMORYSTATUSEX
            {
                dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>()
            };

            if (!GlobalMemoryStatusEx(ref status))
            {
                return false;
            }

            totalBytes = (long)status.ullTotalPhys;
            availableBytes = (long)status.ullAvailPhys;
            loadPercent = (int)status.dwMemoryLoad;

            double percent = totalBytes > 0
                ? (totalBytes - Math.Min(availableBytes, totalBytes)) * 100.0 / totalBytes
                : loadPercent;

            CurrentRamUsagePercent = Math.Clamp(percent, 0.0, 100.0);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Collects the current memory figures. v2.7: also updates CurrentRamUsagePercent.
    /// </summary>
    public static ResourceSummary GetSummary()
    {
        int count = 0;
        long robloxBytes = 0;

        Process[] processes = Array.Empty<Process>();
        try
        {
            processes = RobloxProcessIdentity.GetGameProcesses();

            foreach (var process in processes)
            {
                try
                {
                    process.Refresh();
                    robloxBytes += process.WorkingSet64;
                    count++;
                }
                catch
                {
                    // Exited between listing and reading, or access denied; skip it.
                }
            }
        }
        catch
        {
            // Could not list processes; report zero Roblox use.
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        // v2.7: also updates CurrentRamUsagePercent. On failure the system figures stay
        // "not available".
        if (!TryReadMemoryStatus(out long total, out long available, out int percent))
        {
            total = 0;
            available = 0;
            percent = -1;
        }

        return new ResourceSummary(count, robloxBytes, total, available, percent);
    }

    /// <summary>
    /// One line for the status bar, for example "Roblox RAM: 2.41 GB (3 clients) | System RAM: 67%".
    /// </summary>
    public static string GetResourceSummary()
    {
        return GetSummary().ToString();
    }

    /// <summary>
    /// Formats a byte count as MB (below 1 GB) or GB, for example "812 MB" or "2.41 GB".
    /// </summary>
    public static string FormatBytes(long bytes)
    {
        const double MB = 1024.0 * 1024.0;
        const double GB = MB * 1024.0;

        if (bytes < 0) bytes = 0;

        return bytes >= GB
            ? (bytes / GB).ToString("0.00", CultureInfo.InvariantCulture) + " GB"
            : (bytes / MB).ToString("0", CultureInfo.InvariantCulture) + " MB";
    }
}
// === SystemMonitor.cs | PART 1 OF 1: END ===
