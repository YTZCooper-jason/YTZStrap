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
            processes = Process.GetProcessesByName(ProcessHelper.RobloxProcessName);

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