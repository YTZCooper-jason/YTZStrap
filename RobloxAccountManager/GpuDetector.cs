// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace RobloxAccountManager;

/// <summary>v2.7: the GPU makers YTZStrap recognizes.</summary>
public enum GpuVendor
{
    Unknown,
    Nvidia,
    Amd,
    Intel
}

/// <summary>v2.7: the Windows per-app graphics preference for Roblox (Settings > Display > Graphics).</summary>
public enum GraphicsPreference
{
    NotSet,
    PowerSaving,
    HighPerformance
}

/// <summary>v2.7: one graphics adapter. Never holds a path, serial number or user name.</summary>
public sealed record GpuAdapterInfo(
    string Model,
    GpuVendor Vendor,
    long DedicatedVideoBytes,
    long SharedSystemBytes,
    string DriverVersion,
    string VendorDriverVersion,
    DateTime? DriverDate,
    bool Integrated,
    string Luid = "")
{
    public string VendorName => GpuDetector.VendorName(Vendor);

    /// <summary>"NVIDIA GeForce GTX 1650 Ti", not "NVIDIA NVIDIA GeForce…": the vendor only when the model lacks it.</summary>
    public string DisplayName => Model.Contains(VendorName, StringComparison.OrdinalIgnoreCase) || Vendor == GpuVendor.Unknown ? Model : VendorName + " " + Model;

    /// <summary>Whole days since the driver was released (null when Windows does not report a date).</summary>
    public int? DriverAgeDays(DateTime nowUtc) => DriverDate is DateTime d ? Math.Max(0, (int)(nowUtc.Date - d.Date).TotalDays) : null;
}

/// <summary>v2.7: what GpuDetector found (cached; read-only).</summary>
public sealed record GpuReport(
    IReadOnlyList<GpuAdapterInfo> Adapters,
    GraphicsPreference RobloxPreference,
    DateTime TakenUtc,
    string Source)
{
    public static readonly GpuReport Empty = new(Array.Empty<GpuAdapterInfo>(), GraphicsPreference.NotSet, DateTime.MinValue, "not read");

    /// <summary>The adapter games use by default: the one with the most dedicated memory.</summary>
    public GpuAdapterInfo? Primary => Adapters.OrderByDescending(a => a.Integrated ? 0 : 1).ThenByDescending(a => a.DedicatedVideoBytes).FirstOrDefault();

    /// <summary>A laptop-style PC with an integrated and a dedicated GPU, where the graphics preference matters.</summary>
    public bool Hybrid => Adapters.Any(a => a.Integrated) && Adapters.Any(a => !a.Integrated);
}

/// <summary>
/// v2.7 GPU Detection (Gaming Performance). Reads, never writes:
/// <list type="bullet">
/// <item>DXGI (dxgi.dll, the API every Windows game uses to find GPUs) for the model, vendor and
/// dedicated / shared video memory;</item>
/// <item>the display adapter class in the registry for the driver version and date;</item>
/// <item>HKCU\...\DirectX\UserGpuPreferences for Roblox's graphics preference (the path in the
/// value name is never shown or stored).</item>
/// </list>
/// No WMI, no extra package, no Roblox process access. Cached for 10 minutes. Never throws.
/// </summary>
public static class GpuDetector
{
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(10);

    private const string DisplayClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
    private const uint DxgiAdapterFlagSoftware = 2;
    private const int DxgiErrorNotFound = unchecked((int)0x887A0002);

    private static readonly object Gate = new();
    private static GpuReport _cached = GpuReport.Empty;

    public static string VendorName(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia => "NVIDIA",
        GpuVendor.Amd => "AMD",
        GpuVendor.Intel => "Intel",
        _ => "Unknown"
    };

    public static GpuVendor VendorOf(uint pciVendorId, string name) => pciVendorId switch
    {
        0x10DE => GpuVendor.Nvidia,
        0x1002 or 0x1022 => GpuVendor.Amd,
        0x8086 => GpuVendor.Intel,
        _ => name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("GeForce", StringComparison.OrdinalIgnoreCase) ? GpuVendor.Nvidia
            : name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ? GpuVendor.Amd
            : name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? GpuVendor.Intel
            : GpuVendor.Unknown
    };

    public static string PreferenceName(GraphicsPreference preference) => preference switch
    {
        GraphicsPreference.HighPerformance => "High performance",
        GraphicsPreference.PowerSaving => "Power saving",
        _ => "Let Windows decide"
    };

    /// <summary>The cached report, refreshed when older than CacheLifetime (or when forced).</summary>
    public static GpuReport Read(bool force = false)
    {
        DataAccessLog.Note("gpu-info"); // v3.0 Data Access Viewer
        lock (Gate)
        {
            if (!force && _cached.TakenUtc != DateTime.MinValue && DateTime.UtcNow - _cached.TakenUtc < CacheLifetime) return _cached;
        }

        GpuReport fresh;
        try
        {
            fresh = ReadNow();
        }
        catch
        {
            fresh = GpuReport.Empty with { TakenUtc = DateTime.UtcNow, Source = "unreadable" };
        }

        lock (Gate) _cached = fresh;
        return fresh;
    }

    private static GpuReport ReadNow()
    {
        List<(string Desc, string Version, DateTime? Date, long Memory)> drivers = ReadDrivers();
        var adapters = new List<GpuAdapterInfo>();
        string source = "DXGI";

        foreach (DxgiAdapter dx in EnumerateDxgi())
        {
            (string Desc, string Version, DateTime? Date, long Memory) driver = drivers.FirstOrDefault(d => string.Equals(d.Desc, dx.Description, StringComparison.OrdinalIgnoreCase));
            adapters.Add(Make(dx.Description, VendorOf(dx.VendorId, dx.Description), dx.Dedicated, dx.Shared, driver.Version, driver.Date) with { Luid = dx.Luid });
        }

        if (adapters.Count == 0)
        {
            // DXGI unavailable: the registry alone (no shared-memory figure there).
            source = "registry";
            foreach ((string desc, string version, DateTime? date, long memory) in drivers)
            {
                if (desc.Contains("Basic Render", StringComparison.OrdinalIgnoreCase) || desc.Contains("Basic Display", StringComparison.OrdinalIgnoreCase)) continue;
                adapters.Add(Make(desc, VendorOf(0, desc), memory, 0, version, date));
            }
        }

        return new GpuReport(adapters, ReadRobloxPreference(), DateTime.UtcNow, source);
    }

    private static GpuAdapterInfo Make(string model, GpuVendor vendor, long dedicated, long shared, string? version, DateTime? date)
    {
        string driver = string.IsNullOrEmpty(version) ? "Unknown" : version;
        return new GpuAdapterInfo(model.Trim(), vendor, dedicated, shared, driver, VendorVersion(vendor, driver), date, IsIntegrated(model, vendor, dedicated));
    }

    /// <summary>
    /// v2.9 integrated / dedicated detection by vendor and model (v2.8 used the memory size and
    /// "Intel without Arc" alone, which called an AMD APU with a 512 MB carve-out dedicated and an
    /// Intel Core Ultra "Arc Graphics" iGPU dedicated):
    /// NVIDIA: always dedicated. Intel: dedicated only for an Arc A / B / Pro card with 2 GB or more.
    /// AMD: integrated for Radeon "Graphics" / Vega / 600M-800M names or up to 2 GB of carve-out;
    /// dedicated for RX / Pro / FirePro / Instinct. Unknown: integrated below 512 MB.
    /// </summary>
    public static bool IsIntegrated(string model, GpuVendor vendor, long dedicatedBytes)
    {
        const long Mb = 1024L * 1024;
        string m = model.Trim();
        switch (vendor)
        {
            case GpuVendor.Nvidia:
                return false;
            case GpuVendor.Intel:
                bool arcCard = System.Text.RegularExpressions.Regex.IsMatch(m, @"\bArc(\(TM\))?\s+(A|B)\d{3}|\bArc(\(TM\))?\s+Pro\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                return !(arcCard && dedicatedBytes >= 2048 * Mb);
            case GpuVendor.Amd:
                bool discrete = System.Text.RegularExpressions.Regex.IsMatch(m, @"\b(RX|Pro|FirePro|Instinct)\b|\bR[579]\s",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                bool apuName = System.Text.RegularExpressions.Regex.IsMatch(m, @"Radeon(\(TM\))?\s+(Graphics|Vega)|Vega\s+\d+\s+Graphics|Radeon\s+\d{3}M\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                if (discrete && !apuName) return dedicatedBytes > 0 && dedicatedBytes < 512 * Mb;
                return apuName || dedicatedBytes <= 2048 * Mb;
            default:
                return dedicatedBytes < 512 * Mb;
        }
    }

    /// <summary>v2.9: the adapter whose LUID ("luid_0x00000000_0x0000d1a5") Windows' GPU counters name, or null.</summary>
    public static GpuAdapterInfo? AdapterByLuid(GpuReport report, string luid) =>
        string.IsNullOrEmpty(luid) ? null : report.Adapters.FirstOrDefault(a => a.Luid.Length > 0 && string.Equals(a.Luid, luid, StringComparison.OrdinalIgnoreCase));

    /// <summary>NVIDIA's own numbering from the Windows driver version (31.0.15.5222 -> 552.22); others as Windows shows them.</summary>
    public static string VendorVersion(GpuVendor vendor, string windowsVersion)
    {
        if (vendor != GpuVendor.Nvidia) return windowsVersion;
        string digits = new(windowsVersion.Where(char.IsDigit).ToArray());
        if (digits.Length < 5) return windowsVersion;
        string last = digits[^5..];
        return last[..3].TrimStart('0') + "." + last[3..];
    }

    // =====================================================================
    // Registry: driver version and date
    // =====================================================================

    private static List<(string Desc, string Version, DateTime? Date, long Memory)> ReadDrivers()
    {
        var list = new List<(string, string, DateTime?, long)>();
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using RegistryKey? classKey = baseKey.OpenSubKey(DisplayClassKey);
            if (classKey == null) return list;

            foreach (string name in classKey.GetSubKeyNames())
            {
                if (name.Length != 4 || !name.All(char.IsDigit)) continue;
                try
                {
                    using RegistryKey? key = classKey.OpenSubKey(name);
                    if (key?.GetValue("DriverDesc") is not string desc || desc.Length == 0) continue;
                    string version = key.GetValue("DriverVersion") as string ?? string.Empty;
                    DateTime? date = ParseDriverDate(key.GetValue("DriverDate") as string);
                    long memory = key.GetValue("HardwareInformation.qwMemorySize") switch
                    {
                        long q => q,
                        byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
                        byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0),
                        int i => unchecked((uint)i),
                        _ => key.GetValue("HardwareInformation.MemorySize") switch
                        {
                            byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0),
                            int i => unchecked((uint)i),
                            _ => 0L
                        }
                    };
                    list.Add((desc, version, date, memory));
                }
                catch
                {
                    // A protected subkey: skipped.
                }
            }
        }
        catch
        {
            // No driver details.
        }

        return list;
    }

    /// <summary>Windows stores DriverDate as "M-D-YYYY".</summary>
    public static DateTime? ParseDriverDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string[] formats = { "M-d-yyyy", "MM-dd-yyyy", "M/d/yyyy", "yyyy-MM-dd" };
        return DateTime.TryParseExact(text.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime d)
            ? DateTime.SpecifyKind(d.Date, DateTimeKind.Utc)
            : null;
    }

    // =====================================================================
    // Roblox's graphics preference (the value name, an exe path, is never returned)
    // =====================================================================

    private static GraphicsPreference ReadRobloxPreference()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(WindowsOptimizer.UserGpuPreferencesKey);
            if (key == null) return GraphicsPreference.NotSet;

            string? current = null;
            try
            {
                current = RobloxLauncher.FindRobloxPlayerBetaPath();
            }
            catch
            {
                // Not installed.
            }

            GraphicsPreference? any = null;
            foreach (string name in key.GetValueNames())
            {
                if (!name.EndsWith("\\" + ProcessHelper.RobloxProcessName + ".exe", StringComparison.OrdinalIgnoreCase)) continue;
                GraphicsPreference preference = ParsePreference(key.GetValue(name) as string);
                if (current != null && string.Equals(name, current, StringComparison.OrdinalIgnoreCase)) return preference;
                if (any == null || preference > any) any = preference;
            }

            return any ?? GraphicsPreference.NotSet;
        }
        catch
        {
            return GraphicsPreference.NotSet;
        }
    }

    public static GraphicsPreference ParsePreference(string? value) => WindowsOptimizer.DirectXSetting(value, "GpuPreference") switch
    {
        "2" => GraphicsPreference.HighPerformance,
        "1" => GraphicsPreference.PowerSaving,
        _ => GraphicsPreference.NotSet
    };

    // =====================================================================
    // DXGI (vtable calls: no COM wrapper, no extra package)
    // =====================================================================

    private readonly record struct DxgiAdapter(string Description, uint VendorId, long Dedicated, long Shared, string Luid);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DxgiAdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1Fn(IntPtr self, uint index, out IntPtr adapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1Fn(IntPtr self, out DxgiAdapterDesc1 desc);

    private const int EnumAdapters1Slot = 12; // IUnknown 3 + IDXGIObject 4 + IDXGIFactory 5
    private const int GetDesc1Slot = 10;      // IUnknown 3 + IDXGIObject 4 + IDXGIAdapter 3

    private static T Method<T>(IntPtr comObject, int slot) where T : Delegate
    {
        IntPtr vtable = Marshal.ReadIntPtr(comObject);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vtable, slot * IntPtr.Size));
    }

    private static List<DxgiAdapter> EnumerateDxgi()
    {
        var list = new List<DxgiAdapter>();
        IntPtr factory = IntPtr.Zero;
        try
        {
            Guid iid = new("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
            if (CreateDXGIFactory1(ref iid, out factory) < 0 || factory == IntPtr.Zero) return list;

            EnumAdapters1Fn enumAdapters = Method<EnumAdapters1Fn>(factory, EnumAdapters1Slot);
            for (uint i = 0; i < 16; i++)
            {
                int hr = enumAdapters(factory, i, out IntPtr adapter);
                if (hr == DxgiErrorNotFound || hr < 0 || adapter == IntPtr.Zero) break;
                try
                {
                    if (Method<GetDesc1Fn>(adapter, GetDesc1Slot)(adapter, out DxgiAdapterDesc1 desc) < 0) continue;
                    if ((desc.Flags & DxgiAdapterFlagSoftware) != 0 || desc.VendorId == 0x1414) continue; // Microsoft Basic Render Driver
                    string name = (desc.Description ?? string.Empty).Trim();
                    if (name.Length == 0 || list.Any(a => a.Description == name && a.VendorId == desc.VendorId)) continue;
                    // v2.9: the LUID as Windows' "GPU Engine" counter instances write it (luid_0xHIGH_0xLOW).
                    string luid = "luid_0x" + desc.LuidHigh.ToString("x8", CultureInfo.InvariantCulture) + "_0x" + desc.LuidLow.ToString("x8", CultureInfo.InvariantCulture);
                    list.Add(new DxgiAdapter(name, desc.VendorId, (long)desc.DedicatedVideoMemory, (long)desc.SharedSystemMemory, luid));
                }
                finally
                {
                    Marshal.Release(adapter);
                }
            }
        }
        catch
        {
            // No DXGI: the registry fallback is used.
        }
        finally
        {
            if (factory != IntPtr.Zero) Marshal.Release(factory);
        }

        return list;
    }
}
