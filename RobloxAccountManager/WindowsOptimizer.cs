// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RobloxAccountManager;

/// <summary>
/// v2.1: the six Windows optimizations (Windows only: Roblox's files, memory and packets are never touched).
/// v2.7: three GPU / graphics settings appended (Gaming Performance profiles). The backup file stores
/// these as numbers, so values are only ever appended: a backup made by any version keeps its meaning.
/// </summary>
public enum WinTweak
{
    NetworkThrottling,
    Nagle,
    Mmcss,
    ForegroundBoost,
    GameDvr,
    PowerPlan,

    // v2.7 (GPU & graphics; never reorder: stored as numbers in windows_system_backup.json)
    GameMode,
    Hags,
    WindowedOptimizations,

    // v2.8 (GPU; appended, never reorder). Shares the DirectX global settings value with
    // WindowedOptimizations, which is backed up once under that tweak, so a v2.7 build can still
    // restore a v2.8 backup.
    VariableRefreshRate
}

/// <summary>
/// v2.8: Roblox's per-app graphics preference as it was before YTZStrap changed it. PathToken is the
/// exe path with %LOCALAPPDATA% / %USERPROFILE% in place of the profile folder, so the backup never
/// holds a user name; it is expanded again on restore.
/// </summary>
public sealed class GraphicsPreferenceBackupEntry
{
    public string PathToken { get; set; } = string.Empty;
    public bool ValueExisted { get; set; }
    public string Value { get; set; } = string.Empty;
}

/// <summary>v2.7: what the backup file says about restore capability (checked before every apply and restore).</summary>
public sealed record WinBackupValidation(
    bool Exists,
    bool Readable,
    int Version,
    int Entries,
    int RestorableEntries,
    int UnknownEntries,
    int GpuEntries,
    bool HasPowerPlan,
    bool Applied,
    DateTime? LastAppliedUtc,
    string Problem,
    int GraphicsEntries = 0)
{
    /// <summary>True when there is nothing to restore, or every entry can be put back.</summary>
    public bool Healthy => !Exists || (Readable && UnknownEntries == 0 && Problem.Length == 0);
}

public sealed record WinTweakInfo(WinTweak Id, string Title, string Change, string What);

/// <summary>A tweak's live state: Optimized, Partly (some values), or the Windows default; Now = the current values in short.</summary>
public sealed record WinTweakStatus(WinTweak Id, bool Optimized, bool Partly, bool Available, string Now);

/// <summary>The outcome of one elevated apply / restore run.</summary>
public sealed record WinOptRunResult(bool Ran, bool Cancelled, int Ok, int Failed, string Message);

/// <summary>One registry value as it was before YTZStrap changed it (StrapData\windows_system_backup.json).</summary>
public sealed class WinRegistryBackupEntry
{
    public WinTweak Tweak { get; set; }
    public string Hive { get; set; } = "LocalMachine"; // LocalMachine, or CurrentUser (the signed-in user's own hive)
    public string SubKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool KeyExisted { get; set; }
    public bool ValueExisted { get; set; }
    public string Kind { get; set; } = "DWord";       // DWord, QWord, String or ExpandString
    public string Value { get; set; } = string.Empty; // DWORD / QWORD as an unsigned decimal
}

public sealed class WindowsSystemBackup
{
    /// <summary>v2.7: 2. v2.8: 3. Version 1 and 2 files (v2.1-v2.7) load unchanged: the format only gained optional fields.</summary>
    public int Version { get; set; } = WindowsOptimizer.BackupFormatVersion;
    public DateTime CreatedUtc { get; set; }
    public string UserSid { get; set; } = string.Empty;
    public string? OriginalPowerScheme { get; set; }
    public string? OriginalPowerSchemeName { get; set; }
    public string? CreatedPowerScheme { get; set; }
    public bool Applied { get; set; }

    /// <summary>v2.3: when the last successful Apply ran (Client Health's "Last Optimization Time").</summary>
    public DateTime? LastAppliedUtc { get; set; }

    public List<WinRegistryBackupEntry> Values { get; set; } = new();

    /// <summary>v2.8: Roblox's graphics preference originals (absent in older files).</summary>
    public List<GraphicsPreferenceBackupEntry> GraphicsPreferences { get; set; } = new();
}

/// <summary>
/// v2.1 Windows Optimization. Six standard, documented Windows settings (network throttling,
/// Nagle, the MMCSS "Games" task, the foreground scheduler quantum, background Game DVR capture
/// and the power plan), applied only after the consent dialog and Windows' own UAC prompt.
/// <list type="bullet">
/// <item>Before anything changes, every original value (and whether its key and value existed)
/// and the active power plan are saved to StrapData\windows_system_backup.json. A later apply
/// never overwrites an original that is already saved.</item>
/// <item>v2.2: Apply and Restore each start YTZStrap.exe itself elevated (runas, Windows' UAC
/// prompt) with --win-opt-apply / --win-opt-restore and the backup path. That non-UI mode writes
/// the registry with Microsoft.Win32.Registry and runs powercfg.exe directly: no PowerShell and
/// no script file. Cancelling UAC (Win32Exception 1223) changes nothing.</item>
/// <item>Restore puts every saved value back exactly (or deletes values that did not exist),
/// re-activates the original power plan and deletes a power plan that Apply had to create.</item>
/// </list>
/// Reading the status is read-only and needs no administrator rights.
/// </summary>
public static class WindowsOptimizer
{
    public const string BackupFileName = "windows_system_backup.json";
    private const string ResultFileName = "windows_optimizer_result.txt";

    private const string SystemProfileKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string GamesTaskKey = SystemProfileKey + @"\Tasks\Games";
    private const string InterfacesKey = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
    private const string PriorityControlKey = @"SYSTEM\CurrentControlSet\Control\PriorityControl";
    private const string GameConfigStoreKey = @"System\GameConfigStore";
    private const string GameDvrKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\GameDVR";

    // v2.7: GPU & graphics settings (Windows' own documented switches).
    public const string GameBarKey = @"Software\Microsoft\GameBar";
    public const string GraphicsDriversKey = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    public const string UserGpuPreferencesKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    public const string DirectXGlobalSettingsName = "DirectXUserGlobalSettings";
    private const string SwapEffectSetting = "SwapEffectUpgradeEnable";
    private const string VrrSetting = "VRROptimizeEnable"; // v2.8: Settings > Display > Graphics > Variable refresh rate
    public const string GpuPreferenceSetting = "GpuPreference";

    /// <summary>v2.7: the backup file format this version writes (1: v2.1-v2.6, 2: v2.7, 3: v2.8 graphics preferences).</summary>
    public const int BackupFormatVersion = 3;

    public const string HighPerformanceScheme = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    public const string UltimatePerformanceTemplate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
    public const string BalancedScheme = "381b4222-f694-41f0-9685-ff5bb260df2e";

    private const int ErrorCancelled = 1223; // ERROR_CANCELLED: the UAC prompt was declined.

    public static readonly IReadOnlyList<WinTweakInfo> Tweaks = new[]
    {
        new WinTweakInfo(WinTweak.NetworkThrottling, "Windows Network Throttling Disabled",
            "NetworkThrottlingIndex = 0xffffffff · SystemResponsiveness = 10",
            "Removes Windows' limit of about 10 network packets per millisecond while games or media play, and lets games and audio use up to 90% of the CPU's priority time (Windows default: 80%)."),
        new WinTweakInfo(WinTweak.Nagle, "TCP Nagle Packet Batching Disabled",
            "TcpNoDelay = 1 · TcpAckFrequency = 1 on active IPv4 adapters",
            "Sends small TCP packets and acknowledgements at once instead of batching them for up to 200 ms: snappier server joins and web / API replies. In-game traffic is UDP."),
        new WinTweakInfo(WinTweak.Mmcss, "MMCSS High GPU & CPU Game Priority",
            "Games task: GPU Priority 8, Priority 6, Scheduling & SFIO High",
            "Windows' multimedia scheduler gives game threads registered with it high CPU, GPU and disk I/O priority, so rendering and loading are not held up by background work."),
        new WinTweakInfo(WinTweak.ForegroundBoost, "Foreground Input & Frame Quantum Boost",
            "Win32PrioritySeparation = 38 (0x26)",
            "Short, variable CPU time slices with the biggest boost for the window you are using: crisper mouse and keyboard response while the game is in front."),
        new WinTweakInfo(WinTweak.GameDvr, "Background Game DVR Capture Disabled",
            "GameDVR_Enabled = 0 · AppCaptureEnabled = 0 (your account)",
            "Stops Windows (Xbox Game Bar) from silently recording gameplay clips in the background, which costs GPU encoding time and can cause micro-stutter."),
        new WinTweakInfo(WinTweak.PowerPlan, "High / Ultimate Performance Power Plan",
            "powercfg: Ultimate Performance, else High Performance",
            "Keeps CPU cores boosted instead of dropping clock speed to save power, so frame times do not stutter when the CPU ramps up. Uses more power on a laptop.")
    };

    /// <summary>v2.7: the GPU &amp; graphics settings used by the Gaming Performance profiles.</summary>
    public static readonly IReadOnlyList<WinTweakInfo> GpuTweaks = new[]
    {
        new WinTweakInfo(WinTweak.GameMode, "Windows Game Mode On",
            "AutoGameModeEnabled = 1 (your account)",
            "Windows gives the game in front CPU and GPU priority and holds back Windows Update installs and driver installs while you play."),
        new WinTweakInfo(WinTweak.Hags, "Hardware-Accelerated GPU Scheduling",
            "HwSchMode = 2 (restart needed)",
            "The GPU schedules its own work instead of the CPU doing it, which lowers frame latency on supported GPUs and drivers. Takes effect after a restart."),
        new WinTweakInfo(WinTweak.WindowedOptimizations, "Optimizations for Windowed Games",
            "SwapEffectUpgradeEnable = 1 (your account)",
            "Windowed and borderless games use the flip presentation model: lower latency, and variable refresh rate works without exclusive full screen."),
        new WinTweakInfo(WinTweak.VariableRefreshRate, "Variable Refresh Rate for Games",
            "VRROptimizeEnable = 1 (your account)",
            "Windows' own Variable refresh rate switch: on a G-SYNC / FreeSync display, games without native VRR support still get tear-free, lower-latency frames.")
    };

    /// <summary>v2.7: every setting YTZStrap can change (the six classic tweaks first).</summary>
    public static readonly IReadOnlyList<WinTweakInfo> AllTweaks = Tweaks.Concat(GpuTweaks).ToList();

    /// <summary>v2.7: the classic six (what "Optimize Windows for Gaming" applies).</summary>
    public static readonly IReadOnlyList<WinTweak> ClassicTweaks = Tweaks.Select(t => t.Id).ToList();

    public static WinTweakInfo Info(WinTweak tweak) => AllTweaks.First(t => t.Id == tweak);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Windows' stock values (no value set means the same for the Nagle and capture values).</summary>
    private static readonly Dictionary<string, string> StockValues = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NetworkThrottlingIndex"] = "10",
        ["SystemResponsiveness"] = "20",
        ["GPU Priority"] = "8",
        ["Priority"] = "2",
        ["Scheduling Category"] = "Medium",
        ["SFIO Priority"] = "Normal",
        ["Win32PrioritySeparation"] = "2",
        ["GameDVR_Enabled"] = "1",
        ["AutoGameModeEnabled"] = "1"
    };

    // =====================================================================
    // Targets
    // =====================================================================

    private sealed record RegTarget(WinTweak Tweak, string Hive, string SubKey, string Name, string Kind, string Value);

    /// <summary>
    /// The registry values to write. tweaks: which settings (null = the classic six). sid: in the
    /// elevated helper, the signed-in user's SID, so a CurrentUser value that is merged (the
    /// DirectX global settings string) is read from that user's hive, not the approving admin's.
    /// </summary>
    /// <remarks>
    /// v2.8: windowed optimizations and variable refresh rate are two settings inside the same
    /// DirectX value, so they become one target (backed up as WindowedOptimizations, which every
    /// v2.7+ build can restore). directXBase: the string to merge into instead of the current value
    /// (a profile apply merges into the saved original, so a setting outside the profile goes back).
    /// </remarks>
    private static List<RegTarget> BuildTargets(IEnumerable<WinTweak>? tweaks = null, string? sid = null, string? directXBase = null, bool useDirectXBase = false)
    {
        var wanted = new HashSet<WinTweak>(tweaks ?? ClassicTweaks);
        var list = new List<RegTarget>
        {
            new(WinTweak.NetworkThrottling, "LocalMachine", SystemProfileKey, "NetworkThrottlingIndex", "DWord", uint.MaxValue.ToString(CultureInfo.InvariantCulture)),
            new(WinTweak.NetworkThrottling, "LocalMachine", SystemProfileKey, "SystemResponsiveness", "DWord", "10"),
            new(WinTweak.Mmcss, "LocalMachine", GamesTaskKey, "GPU Priority", "DWord", "8"),
            new(WinTweak.Mmcss, "LocalMachine", GamesTaskKey, "Priority", "DWord", "6"),
            new(WinTweak.Mmcss, "LocalMachine", GamesTaskKey, "Scheduling Category", "String", "High"),
            new(WinTweak.Mmcss, "LocalMachine", GamesTaskKey, "SFIO Priority", "String", "High"),
            new(WinTweak.ForegroundBoost, "LocalMachine", PriorityControlKey, "Win32PrioritySeparation", "DWord", "38"),
            new(WinTweak.GameDvr, "CurrentUser", GameConfigStoreKey, "GameDVR_Enabled", "DWord", "0"),
            new(WinTweak.GameDvr, "CurrentUser", GameDvrKey, "AppCaptureEnabled", "DWord", "0")
        };

        if (wanted.Contains(WinTweak.Nagle))
        {
            foreach (string adapter in ActiveIpv4AdapterIds())
            {
                string key = InterfacesKey + @"\" + adapter;
                list.Add(new(WinTweak.Nagle, "LocalMachine", key, "TcpNoDelay", "DWord", "1"));
                list.Add(new(WinTweak.Nagle, "LocalMachine", key, "TcpAckFrequency", "DWord", "1"));
            }
        }

        // v2.7: GPU & graphics.
        if (wanted.Contains(WinTweak.GameMode))
        {
            list.Add(new(WinTweak.GameMode, "CurrentUser", GameBarKey, "AutoGameModeEnabled", "DWord", "1"));
        }

        if (wanted.Contains(WinTweak.Hags) && HagsAvailable())
        {
            list.Add(new(WinTweak.Hags, "LocalMachine", GraphicsDriversKey, "HwSchMode", "DWord", "2"));
        }

        bool windowed = wanted.Contains(WinTweak.WindowedOptimizations);
        bool vrr = wanted.Contains(WinTweak.VariableRefreshRate) && VrrAvailable();
        if (windowed || vrr)
        {
            string? current = useDirectXBase ? directXBase
                : sid != null
                    ? ReadUserValue(sid, UserGpuPreferencesKey, DirectXGlobalSettingsName)
                    : Read("CurrentUser", UserGpuPreferencesKey, DirectXGlobalSettingsName);
            string merged = current ?? string.Empty;
            if (windowed) merged = MergeDirectXSetting(merged, SwapEffectSetting, "1");
            if (vrr) merged = MergeDirectXSetting(merged, VrrSetting, "1");
            list.Add(new(WinTweak.WindowedOptimizations, "CurrentUser", UserGpuPreferencesKey, DirectXGlobalSettingsName, "String", merged));
        }

        return list.Where(t => wanted.Contains(t.Tweak) || (t.Tweak == WinTweak.WindowedOptimizations && (windowed || vrr))).ToList();
    }

    /// <summary>v2.7: HAGS can be switched on Windows 10 2004 (build 19041) and later, where the GraphicsDrivers key exists.</summary>
    public static bool HagsAvailable()
    {
        if (Environment.OSVersion.Version.Build < 19041) return false;
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using RegistryKey? key = baseKey.OpenSubKey(GraphicsDriversKey);
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>v2.8: Windows' Variable refresh rate switch exists on Windows 10 1903 (build 18362) and later.</summary>
    public static bool VrrAvailable() => Environment.OSVersion.Version.Build >= 18362;

    /// <summary>
    /// v2.7: "A=1;B=0;" with name set to value; every other setting in the string is kept in its
    /// order, so turning one option on never resets the user's other DirectX choices.
    /// </summary>
    public static string MergeDirectXSetting(string? current, string name, string value)
    {
        var parts = new List<string>();
        bool found = false;
        foreach (string raw in (current ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = raw.IndexOf('=');
            string key = eq < 0 ? raw : raw[..eq];
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                if (!found) parts.Add(name + "=" + value);
                found = true;
            }
            else
            {
                parts.Add(raw);
            }
        }

        if (!found) parts.Add(name + "=" + value);
        return string.Join(";", parts) + ";";
    }

    /// <summary>v2.7: one setting from a DirectX settings string ("SwapEffectUpgradeEnable=1;..."), or null.</summary>
    public static string? DirectXSetting(string? settings, string name)
    {
        foreach (string raw in (settings ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = raw.IndexOf('=');
            if (eq > 0 && string.Equals(raw[..eq], name, StringComparison.OrdinalIgnoreCase)) return raw[(eq + 1)..];
        }

        return null;
    }

    /// <summary>v2.7: a value from HKEY_USERS\&lt;sid&gt; (the elevated helper reading the signed-in user's hive).</summary>
    private static string? ReadUserValue(string sid, string subKey, string name)
    {
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64);
            using RegistryKey? key = baseKey.OpenSubKey(sid + @"\" + subKey);
            return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The {GUID}s of the network adapters that are up with an IPv4 address (with a gateway when any has one).</summary>
    public static List<string> ActiveIpv4AdapterIds()
    {
        var withGateway = new List<string>();
        var all = new List<string>();

        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel ||
                    !nic.Supports(NetworkInterfaceComponent.IPv4) ||
                    !Guid.TryParse(nic.Id, out Guid id))
                {
                    continue;
                }

                IPInterfaceProperties props = nic.GetIPProperties();
                if (!props.UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork)) continue;

                string key = id.ToString("B");
                if (!InterfaceKeyExists(key)) continue;

                all.Add(key);
                if (props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any)))
                {
                    withGateway.Add(key);
                }
            }
        }
        catch
        {
            // No adapter information: the Nagle tweak is skipped.
        }

        return withGateway.Count > 0 ? withGateway : all;
    }

    private static bool InterfaceKeyExists(string adapterKey)
    {
        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using RegistryKey? key = baseKey.OpenSubKey(InterfacesKey + @"\" + adapterKey);
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    // =====================================================================
    // Reading (no administrator rights)
    // =====================================================================

    private static RegistryKey OpenBase(string hive) =>
        hive == "CurrentUser"
            ? RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64)
            : RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    /// <summary>The value as text (DWORD / QWORD unsigned decimal), or null when it is not set.</summary>
    private static string? ReadValue(string hive, string subKey, string name, out string kind, out bool keyExisted)
    {
        kind = "DWord";
        keyExisted = false;
        try
        {
            using RegistryKey baseKey = OpenBase(hive);
            using RegistryKey? key = baseKey.OpenSubKey(subKey);
            if (key == null) return null;
            keyExisted = true;

            object? value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (value == null) return null;

            RegistryValueKind valueKind = key.GetValueKind(name);
            kind = valueKind.ToString();
            return valueKind switch
            {
                RegistryValueKind.DWord => unchecked((uint)(int)value).ToString(CultureInfo.InvariantCulture),
                RegistryValueKind.QWord => unchecked((ulong)(long)value).ToString(CultureInfo.InvariantCulture),
                RegistryValueKind.String or RegistryValueKind.ExpandString => (string)value,
                _ => "\0unsupported"
            };
        }
        catch
        {
            return null;
        }
    }

    private static string? Read(string hive, string subKey, string name) => ReadValue(hive, subKey, name, out _, out _);

    private static bool Matches(RegTarget t) => string.Equals(Read(t.Hive, t.SubKey, t.Name), t.Value, StringComparison.OrdinalIgnoreCase);

    /// <summary>The live state of all six tweaks (registry reads and "powercfg /getactivescheme").</summary>
    public static List<WinTweakStatus> ReadStatus(string dataFolder) => ReadStatus(dataFolder, ClassicTweaks);

    /// <summary>v2.7: the live state of these settings (registry reads; powercfg only when PowerPlan is asked for).</summary>
    public static List<WinTweakStatus> ReadStatus(string dataFolder, IEnumerable<WinTweak> tweaks)
    {
        DataAccessLog.Note("reg-windows"); // v3.0 Data Access Viewer
        var wanted = new HashSet<WinTweak>(tweaks);
        List<RegTarget> targets = BuildTargets(wanted);
        var result = new List<WinTweakStatus>();

        foreach (WinTweakInfo info in AllTweaks.Where(t => wanted.Contains(t.Id)))
        {
            if (info.Id == WinTweak.PowerPlan)
            {
                result.Add(PowerStatus(LoadBackup(dataFolder)));
                continue;
            }

            if (info.Id == WinTweak.GameMode)
            {
                // On unless AutoGameModeEnabled is 0 (the Windows default is on).
                string? mode = Read("CurrentUser", GameBarKey, "AutoGameModeEnabled");
                result.Add(new WinTweakStatus(info.Id, mode != "0", false, true, "Now: Game Mode " + (mode == "0" ? "off" : mode == null ? "on (Windows default)" : "on")));
                continue;
            }

            if (info.Id == WinTweak.Hags)
            {
                if (!HagsAvailable())
                {
                    result.Add(new WinTweakStatus(info.Id, false, false, false, "Not available on this Windows version"));
                    continue;
                }

                string? hags = Read("LocalMachine", GraphicsDriversKey, "HwSchMode");
                string text = hags == "2" ? "on" : hags == "1" ? "off" : "Windows default (not set)";
                result.Add(new WinTweakStatus(info.Id, hags == "2", false, true, "Now: GPU scheduling " + text));
                continue;
            }

            if (info.Id == WinTweak.WindowedOptimizations)
            {
                string? swap = DirectXSetting(Read("CurrentUser", UserGpuPreferencesKey, DirectXGlobalSettingsName), SwapEffectSetting);
                result.Add(new WinTweakStatus(info.Id, swap == "1", false, true,
                    "Now: windowed optimizations " + (swap == "1" ? "on" : swap == "0" ? "off" : "Windows default (not set)")));
                continue;
            }

            if (info.Id == WinTweak.VariableRefreshRate)
            {
                if (!VrrAvailable())
                {
                    result.Add(new WinTweakStatus(info.Id, false, false, false, "Not available on this Windows version"));
                    continue;
                }

                string? on = DirectXSetting(Read("CurrentUser", UserGpuPreferencesKey, DirectXGlobalSettingsName), VrrSetting);
                result.Add(new WinTweakStatus(info.Id, on == "1", false, true,
                    "Now: variable refresh rate " + (on == "1" ? "on" : on == "0" ? "off" : "Windows default (not set)")));
                continue;
            }

            List<RegTarget> mine = targets.Where(t => t.Tweak == info.Id).ToList();
            if (mine.Count == 0)
            {
                result.Add(new WinTweakStatus(info.Id, false, false, false, "No active IPv4 network adapter"));
                continue;
            }

            // Partly: some values are optimized, not counting a target that is also Windows' stock
            // value (GPU Priority 8 is both, so a stock PC is not "partly optimized").
            int matched = mine.Count(Matches);
            int changed = mine.Count(t => Matches(t) && !(StockValues.TryGetValue(t.Name, out string? stock) && stock == t.Value));
            bool optimized = matched == mine.Count;
            result.Add(new WinTweakStatus(info.Id, optimized, !optimized && changed > 0, true, DescribeNow(info.Id, mine)));
        }

        return result;
    }

    private static string Show(string? value, string unset = "not set") => value ?? unset;

    private static string DescribeNow(WinTweak tweak, List<RegTarget> targets)
    {
        switch (tweak)
        {
            case WinTweak.NetworkThrottling:
            {
                string? index = Read("LocalMachine", SystemProfileKey, "NetworkThrottlingIndex");
                string? resp = Read("LocalMachine", SystemProfileKey, "SystemResponsiveness");
                string indexText = index == uint.MaxValue.ToString(CultureInfo.InvariantCulture) ? "off (0xffffffff)" : Show(index, "10 (default)");
                return "Now: throttling index " + indexText + ", responsiveness " + Show(resp, "20 (default)");
            }

            case WinTweak.Nagle:
            {
                int adapters = targets.Count / 2;
                int set = targets.Where(t => t.Name == "TcpNoDelay").Count(t =>
                    Matches(t) && Matches(targets.First(o => o.SubKey == t.SubKey && o.Name == "TcpAckFrequency")));
                return "Now: " + set + " of " + adapters + " active adapter" + (adapters == 1 ? "" : "s") + " without batching";
            }

            case WinTweak.Mmcss:
                return "Now: GPU " + Show(Read("LocalMachine", GamesTaskKey, "GPU Priority"), "-") +
                       ", Priority " + Show(Read("LocalMachine", GamesTaskKey, "Priority"), "-") +
                       ", " + Show(Read("LocalMachine", GamesTaskKey, "Scheduling Category"), "-") +
                       " / " + Show(Read("LocalMachine", GamesTaskKey, "SFIO Priority"), "-");

            case WinTweak.ForegroundBoost:
            {
                string? sep = Read("LocalMachine", PriorityControlKey, "Win32PrioritySeparation");
                return "Now: Win32PrioritySeparation " + Show(sep, "2 (default)") + (sep == "2" ? " (default)" : "");
            }

            case WinTweak.GameDvr:
            {
                string? dvr = Read("CurrentUser", GameConfigStoreKey, "GameDVR_Enabled");
                string? capture = Read("CurrentUser", GameDvrKey, "AppCaptureEnabled");
                return "Now: Game DVR " + (dvr == "0" ? "off" : "on") + ", background capture " + (capture == "0" ? "off" : "on");
            }

            default:
                return string.Empty;
        }
    }

    // =====================================================================
    // Power plans (powercfg; reading needs no administrator rights)
    // =====================================================================

    private static readonly Regex GuidPattern = new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.Compiled);

    private static string PowerCfgPath => Path.Combine(Environment.SystemDirectory, "powercfg.exe");

    private static string RunPowerCfg(string arguments) => RunPowerCfg(arguments, out _);

    /// <summary>Runs powercfg.exe directly (no shell) and returns its output; exitCode is -1 when it did not run or finish.</summary>
    private static string RunPowerCfg(string arguments, out int exitCode)
    {
        exitCode = -1;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(PowerCfgPath, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8
            });
            if (process == null) return string.Empty;

            Task<string> output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(5000))
            {
                try { process.Kill(); } catch { /* gone */ }
                return string.Empty;
            }

            exitCode = process.ExitCode;
            return output.Result;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>The active power scheme: its GUID (lower case) and name, from "powercfg /getactivescheme".</summary>
    public static (string? Guid, string Name) ActivePowerScheme()
    {
        string text = RunPowerCfg("/getactivescheme");
        Match guid = GuidPattern.Match(text);
        Match name = Regex.Match(text, @"\(([^)]*)\)");
        return (guid.Success ? guid.Value.ToLowerInvariant() : null, name.Success ? name.Groups[1].Value.Trim() : "unknown");
    }

    /// <summary>Every power scheme on this PC (powercfg /list).</summary>
    public static List<(string Guid, string Name)> PowerSchemes()
    {
        var list = new List<(string, string)>();
        foreach (string line in RunPowerCfg("/list").Split('\n'))
        {
            Match guid = GuidPattern.Match(line);
            if (!guid.Success) continue;
            Match name = Regex.Match(line, @"\(([^)]*)\)");
            list.Add((guid.Value.ToLowerInvariant(), name.Success ? name.Groups[1].Value.Trim() : string.Empty));
        }

        return list;
    }

    private static bool IsPerformanceScheme(string? guid, string name, WindowsSystemBackup? backup) =>
        guid != null &&
        (guid == HighPerformanceScheme || guid == UltimatePerformanceTemplate ||
         string.Equals(guid, backup?.CreatedPowerScheme, StringComparison.OrdinalIgnoreCase) ||
         name.Contains("Ultimate Performance", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("High performance", StringComparison.OrdinalIgnoreCase));

    private static WinTweakStatus PowerStatus(WindowsSystemBackup? backup)
    {
        (string? guid, string name) = ActivePowerScheme();
        if (guid == null) return new WinTweakStatus(WinTweak.PowerPlan, false, false, false, "Now: power plan unknown (powercfg did not answer)");
        return new WinTweakStatus(WinTweak.PowerPlan, IsPerformanceScheme(guid, name, backup), false, true, "Now: " + name);
    }

    /// <summary>
    /// The scheme Apply activates: the plan an earlier Apply created, else any existing Ultimate
    /// Performance plan, else High Performance; null = create Ultimate Performance. Reusing an
    /// existing plan means repeated Applies never create duplicates.
    /// </summary>
    private static string? PickPowerTarget(WindowsSystemBackup? backup)
    {
        List<(string Guid, string Name)> schemes = PowerSchemes();
        string? created = ValidGuid(backup?.CreatedPowerScheme);
        if (created != null && schemes.Any(s => string.Equals(s.Guid, created, StringComparison.OrdinalIgnoreCase))) return created;

        (string Guid, string Name) ultimate = schemes.FirstOrDefault(s =>
            s.Guid == UltimatePerformanceTemplate || s.Name.Contains("Ultimate Performance", StringComparison.OrdinalIgnoreCase));
        if (ultimate.Guid != null) return ultimate.Guid;
        return schemes.Any(s => s.Guid == HighPerformanceScheme) ? HighPerformanceScheme : null;
    }

    // =====================================================================
    // Backup
    // =====================================================================

    public static string BackupPath(string dataFolder) => Path.Combine(dataFolder, BackupFileName);

    public static bool HasBackup(string dataFolder) => File.Exists(BackupPath(dataFolder));

    public static WindowsSystemBackup? LoadBackup(string dataFolder)
    {
        try
        {
            string path = BackupPath(dataFolder);
            return File.Exists(path) ? Migrate(JsonSerializer.Deserialize<WindowsSystemBackup>(File.ReadAllText(path))) : null;
        }
        catch
        {
            return null;
        }
    }

    // =====================================================================
    // v2.7: backup migration, validation and a standalone restore file
    // =====================================================================

    /// <summary>
    /// v2.7: brings a backup from any earlier version up to the current format in memory. Version 1
    /// (v2.1-v2.6) only lacks optional fields, so nothing is reinterpreted: every saved original keeps
    /// its exact meaning. Null and empty entries a hand-edited file can hold are dropped.
    /// </summary>
    public static WindowsSystemBackup? Migrate(WindowsSystemBackup? backup)
    {
        if (backup == null) return null;
        backup.Values = (backup.Values ?? new List<WinRegistryBackupEntry>())
            .Where(v => v != null && !string.IsNullOrEmpty(v.SubKey) && !string.IsNullOrEmpty(v.Name))
            .ToList();
        foreach (WinRegistryBackupEntry v in backup.Values)
        {
            v.Hive ??= "LocalMachine";
            v.Kind ??= "DWord";
            v.Value ??= string.Empty;
        }

        backup.UserSid ??= string.Empty;
        backup.GraphicsPreferences = (backup.GraphicsPreferences ?? new List<GraphicsPreferenceBackupEntry>())
            .Where(g => g != null && !string.IsNullOrWhiteSpace(g.PathToken))
            .ToList();
        foreach (GraphicsPreferenceBackupEntry g in backup.GraphicsPreferences) g.Value ??= string.Empty;
        if (backup.Version < BackupFormatVersion) backup.Version = BackupFormatVersion;
        return backup;
    }

    /// <summary>
    /// v2.7: writes an older backup forward to the current format, once. The original file is kept
    /// first as windows_system_backup.v&lt;N&gt;.json, so an update never loses a restore point. Never throws.
    /// </summary>
    public static bool MigrateBackupFile(string dataFolder)
    {
        try
        {
            string path = BackupPath(dataFolder);
            if (!File.Exists(path)) return false;
            WindowsSystemBackup? raw = JsonSerializer.Deserialize<WindowsSystemBackup>(File.ReadAllText(path));
            if (raw == null || raw.Version >= BackupFormatVersion) return false;

            string keep = Path.Combine(dataFolder, "windows_system_backup.v" + raw.Version.ToString(CultureInfo.InvariantCulture) + ".json");
            if (!File.Exists(keep)) File.Copy(path, keep);
            SaveBackup(dataFolder, Migrate(raw)!);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>v2.7: checks the backup file without changing anything (Backup &amp; Restore Health, and before every apply and restore).</summary>
    public static WinBackupValidation ValidateBackup(string dataFolder)
    {
        string path = BackupPath(dataFolder);
        if (!File.Exists(path)) return new WinBackupValidation(false, false, 0, 0, 0, 0, 0, false, false, null, string.Empty);

        WindowsSystemBackup? backup;
        int version;
        try
        {
            WindowsSystemBackup? raw = JsonSerializer.Deserialize<WindowsSystemBackup>(File.ReadAllText(path));
            version = raw?.Version ?? 0;
            backup = Migrate(raw);
        }
        catch
        {
            backup = null;
            version = 0;
        }

        if (backup == null) return new WinBackupValidation(true, false, 0, 0, 0, 0, 0, false, false, null, "the file cannot be read");

        int restorable = backup.Values.Count(v => Enum.IsDefined(v.Tweak) && IsSupported(v) && IsKnownTarget(v));
        int unknown = backup.Values.Count - restorable;
        int gpu = backup.Values.Count(v => v.Tweak is WinTweak.GameMode or WinTweak.Hags or WinTweak.WindowedOptimizations or WinTweak.VariableRefreshRate);
        bool power = ValidGuid(backup.OriginalPowerScheme) != null;
        int graphics = backup.GraphicsPreferences.Count;
        int badGraphics = backup.GraphicsPreferences.Count(g => ExpandPathToken(g.PathToken) == null);
        string problem = unknown > 0
            ? unknown + " saved value" + (unknown == 1 ? " is" : "s are") + " not a setting " + AppBrand.Name + " can restore"
            : backup.Values.Any(v => v.Hive == "CurrentUser") && backup.UserSid.Length > 0 && ValidSid(backup.UserSid) == null
                ? "the saved account id is damaged"
                : badGraphics > 0
                    ? badGraphics + " saved graphics preference" + (badGraphics == 1 ? " is" : "s are") + " damaged"
                    : string.Empty;

        return new WinBackupValidation(true, true, version, backup.Values.Count, restorable, unknown, gpu, power, backup.Applied,
            backup.Applied ? backup.LastAppliedUtc ?? backup.CreatedUtc : null, problem, graphics);
    }

    /// <summary>v2.7: null when an apply may run; otherwise why not (nothing is changed).</summary>
    private static string? PreApplyCheck(string dataFolder, List<RegTarget> targets)
    {
        WinBackupValidation validation = ValidateBackup(dataFolder);
        if (!validation.Exists || !validation.Readable) return "The backup could not be saved, so nothing was changed.";
        if (!validation.Healthy) return "The backup failed validation (" + validation.Problem + "), so nothing was changed.";

        WindowsSystemBackup? backup = LoadBackup(dataFolder);
        RegTarget? missing = targets.FirstOrDefault(t => FindEntry(backup!, t.Hive, t.SubKey, t.Name) is not { } e || !IsSupported(e));
        if (missing != null) return "The original of " + Info(missing.Tweak).Title + " could not be saved exactly, so nothing was changed.";

        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return "The restore helper (" + AppBrand.ExeName + ") was not found, so nothing was changed.";
        return null;
    }

    /// <summary>
    /// v2.7: a Windows .reg file that puts every saved original back without YTZStrap (any version, or
    /// none: double-click it, or "reg import"). Values that did not exist are deleted. The power plan
    /// cannot be set from a .reg file; the powercfg command for it is written as a comment.
    /// Only the settings YTZStrap changes are included, and no user or machine name.
    /// </summary>
    public static string BuildRegRestoreFile(WindowsSystemBackup backup)
    {
        var sb = new StringBuilder();
        sb.Append("Windows Registry Editor Version 5.00\r\n\r\n");
        sb.Append("; ").Append(AppBrand.Name).Append(" restore file (").Append(AppBrand.DisplayVersion).Append(", backup format ")
          .Append(backup.Version.ToString(CultureInfo.InvariantCulture)).Append(").\r\n");
        sb.Append("; Puts the Windows settings ").Append(AppBrand.Name).Append(" changed back to the values saved before the first change.\r\n");
        sb.Append("; Settings under HKEY_CURRENT_USER apply to the account that imports this file.\r\n");

        foreach (IGrouping<string, WinRegistryBackupEntry> key in backup.Values
                     .Where(v => Enum.IsDefined(v.Tweak) && IsSupported(v) && IsKnownTarget(v))
                     .GroupBy(v => (v.Hive == "CurrentUser" ? "HKEY_CURRENT_USER\\" : "HKEY_LOCAL_MACHINE\\") + v.SubKey, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append("\r\n; ").Append(string.Join(", ", key.Select(v => Info(v.Tweak).Title).Distinct())).Append("\r\n");
            sb.Append('[').Append(key.Key).Append("]\r\n");
            foreach (WinRegistryBackupEntry v in key)
            {
                sb.Append('"').Append(RegEscape(v.Name)).Append("\"=");
                if (!v.ValueExisted)
                {
                    sb.Append("-\r\n");
                    continue;
                }

                switch (v.Kind)
                {
                    case "DWord":
                        sb.Append("dword:").Append(uint.Parse(v.Value, CultureInfo.InvariantCulture).ToString("x8", CultureInfo.InvariantCulture));
                        break;
                    case "QWord":
                        sb.Append("hex(b):").Append(string.Join(",", BitConverter.GetBytes(ulong.Parse(v.Value, CultureInfo.InvariantCulture)).Select(b => b.ToString("x2", CultureInfo.InvariantCulture))));
                        break;
                    case "ExpandString":
                        sb.Append("hex(2):").Append(string.Join(",", Encoding.Unicode.GetBytes(v.Value + "\0").Select(b => b.ToString("x2", CultureInfo.InvariantCulture))));
                        break;
                    default:
                        sb.Append('"').Append(RegEscape(v.Value)).Append('"');
                        break;
                }

                sb.Append("\r\n");
            }
        }

        string? scheme = ValidGuid(backup.OriginalPowerScheme);
        if (scheme != null)
        {
            sb.Append("\r\n; Power plan: run this in a Command Prompt to switch back to your original plan")
              .Append(string.IsNullOrEmpty(backup.OriginalPowerSchemeName) ? "" : " (" + backup.OriginalPowerSchemeName + ")").Append(":\r\n");
            sb.Append(";   powercfg /setactive ").Append(scheme).Append("\r\n");
        }

        if (backup.GraphicsPreferences.Count > 0)
        {
            // v2.8: the value names are exe paths inside the user profile, so they are not written here.
            sb.Append("\r\n; Roblox graphics preference: open Settings > System > Display > Graphics, select Roblox and choose\r\n")
              .Append(";   ").Append(string.Join(" / ", backup.GraphicsPreferences.Select(g => g.ValueExisted ? GpuDetector.PreferenceName(GpuDetector.ParsePreference(g.Value)) : "Let Windows decide").Distinct()))
              .Append(" (the original choice), or remove Roblox from that list.\r\n");
        }

        sb.Append("\r\n; A restart finishes restoring the scheduler, GPU and network values.\r\n");
        return sb.ToString();
    }

    private static string RegEscape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static void SaveBackup(string dataFolder, WindowsSystemBackup backup)
    {
        Directory.CreateDirectory(dataFolder);
        string path = BackupPath(dataFolder);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(backup, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    private static string CurrentUserSid() => WindowsIdentity.GetCurrent().User?.Value ?? string.Empty;

    /// <summary>
    /// Adds the originals of these targets to the backup (an original that is already saved is
    /// kept: a second Apply must not save YTZStrap's own values as the "original").
    /// </summary>
    private static WindowsSystemBackup SnapshotOriginals(string dataFolder, List<RegTarget> targets)
    {
        WindowsSystemBackup backup = LoadBackup(dataFolder) ?? new WindowsSystemBackup
        {
            CreatedUtc = DateTime.UtcNow,
            UserSid = CurrentUserSid()
        };

        foreach (RegTarget t in targets)
        {
            if (backup.Values.Any(v => v.Hive == t.Hive && string.Equals(v.SubKey, t.SubKey, StringComparison.OrdinalIgnoreCase) &&
                                       string.Equals(v.Name, t.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            string? value = ReadValue(t.Hive, t.SubKey, t.Name, out string kind, out bool keyExisted);
            backup.Values.Add(new WinRegistryBackupEntry
            {
                Tweak = t.Tweak,
                Hive = t.Hive,
                SubKey = t.SubKey,
                Name = t.Name,
                KeyExisted = keyExisted,
                ValueExisted = value != null,
                Kind = value == null ? t.Kind : kind,
                Value = value ?? string.Empty
            });
        }

        if (string.IsNullOrEmpty(backup.OriginalPowerScheme))
        {
            (string? guid, string name) = ActivePowerScheme();
            backup.OriginalPowerScheme = guid;
            backup.OriginalPowerSchemeName = name;
        }

        if (string.IsNullOrEmpty(backup.UserSid)) backup.UserSid = CurrentUserSid();
        SaveBackup(dataFolder, backup);
        return backup;
    }

    private static bool IsSupported(WinRegistryBackupEntry e) =>
        !e.ValueExisted || (e.Kind is "DWord" or "QWord" or "String" or "ExpandString" && !e.Value.StartsWith('\0'));

    /// <summary>Windows' stock values, for Restore when no backup exists (optimizations made by hand or by another tool).</summary>
    private static WindowsSystemBackup StockDefaults()
    {
        var backup = new WindowsSystemBackup { CreatedUtc = DateTime.UtcNow, UserSid = CurrentUserSid(), OriginalPowerScheme = BalancedScheme, OriginalPowerSchemeName = "Balanced" };

        void Add(WinTweak tweak, string hive, string subKey, string name, string kind, string? value) => backup.Values.Add(new WinRegistryBackupEntry
        {
            Tweak = tweak, Hive = hive, SubKey = subKey, Name = name, KeyExisted = true, ValueExisted = value != null, Kind = kind, Value = value ?? string.Empty
        });

        Add(WinTweak.NetworkThrottling, "LocalMachine", SystemProfileKey, "NetworkThrottlingIndex", "DWord", "10");
        Add(WinTweak.NetworkThrottling, "LocalMachine", SystemProfileKey, "SystemResponsiveness", "DWord", "20");
        Add(WinTweak.Mmcss, "LocalMachine", GamesTaskKey, "GPU Priority", "DWord", "8");
        Add(WinTweak.Mmcss, "LocalMachine", GamesTaskKey, "Priority", "DWord", "2");
        Add(WinTweak.Mmcss, "LocalMachine", GamesTaskKey, "Scheduling Category", "String", "Medium");
        Add(WinTweak.Mmcss, "LocalMachine", GamesTaskKey, "SFIO Priority", "String", "Normal");
        Add(WinTweak.ForegroundBoost, "LocalMachine", PriorityControlKey, "Win32PrioritySeparation", "DWord", "2");
        Add(WinTweak.GameDvr, "CurrentUser", GameConfigStoreKey, "GameDVR_Enabled", "DWord", "1");
        Add(WinTweak.GameDvr, "CurrentUser", GameDvrKey, "AppCaptureEnabled", "DWord", null);
        foreach (string adapter in ActiveIpv4AdapterIds())
        {
            Add(WinTweak.Nagle, "LocalMachine", InterfacesKey + @"\" + adapter, "TcpNoDelay", "DWord", null);
            Add(WinTweak.Nagle, "LocalMachine", InterfacesKey + @"\" + adapter, "TcpAckFrequency", "DWord", null);
        }

        return backup;
    }


    // =====================================================================
    // v2.2: the elevated helper is YTZStrap.exe itself (native C#, no PowerShell)
    // =====================================================================

    /// <summary>"YTZStrap.exe --win-opt-apply &lt;backup.json&gt;": applies the six tweaks (run elevated).</summary>
    public const string ApplyArgument = "--win-opt-apply";

    /// <summary>"YTZStrap.exe --win-opt-restore &lt;backup.json&gt;": restores the saved originals (run elevated).</summary>
    public const string RestoreArgument = "--win-opt-restore";

    /// <summary>Windows' stock values for a Restore without a backup (deleted after the run).</summary>
    private const string StockFileName = "windows_system_stock.json";

    private static readonly Regex SidPattern = new(@"^S-1-\d+(-\d+)+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static string? ValidGuid(string? text) => Guid.TryParse(text, out Guid g) ? g.ToString("D") : null;

    private static string? ValidSid(string? sid) => sid != null && SidPattern.IsMatch(sid) ? sid : null;

    /// <summary>
    /// Program.Main: the non-UI elevated modes. Returns true (with the exit code) when args[0] is
    /// --win-opt-apply or --win-opt-restore. Only a file named windows_system_backup.json (or the
    /// stock-defaults file) is accepted, and only the known Windows values of the six tweaks are
    /// ever written, whatever the file holds. Every step is caught; the outcome goes to
    /// windows_optimizer_result.txt next to the backup (OK / FAIL / CREATED lines, then DONE).
    /// </summary>
    public static bool TryRunElevatedCommand(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length == 0) return false;

        string mode = args[0].Trim();
        bool apply = string.Equals(mode, ApplyArgument, StringComparison.OrdinalIgnoreCase);
        bool restore = string.Equals(mode, RestoreArgument, StringComparison.OrdinalIgnoreCase);
        if (!apply && !restore) return false;

        string? backupPath = null;
        try
        {
            if (args.Length >= 2) backupPath = Path.GetFullPath(args[1].Trim().Trim('"'));
        }
        catch
        {
            backupPath = null;
        }

        string? fileName = backupPath == null ? null : Path.GetFileName(backupPath);
        if (backupPath == null ||
            !(string.Equals(fileName, BackupFileName, StringComparison.OrdinalIgnoreCase) ||
              (restore && string.Equals(fileName, StockFileName, StringComparison.OrdinalIgnoreCase))))
        {
            exitCode = 2;
            return true;
        }

        string resultPath = Path.Combine(Path.GetDirectoryName(backupPath) ?? string.Empty, ResultFileName);
        var log = new List<string>();
        try
        {
            WindowsSystemBackup? backup = File.Exists(backupPath)
                ? JsonSerializer.Deserialize<WindowsSystemBackup>(File.ReadAllText(backupPath))
                : null;
            if (backup == null)
            {
                log.Add("FAIL Backup the backup file could not be read");
                exitCode = 1;
            }
            else
            {
                // v2.7: "--tweaks=GameMode,Hags,..." (a Gaming Performance profile). Unknown names are ignored.
                // v2.8: "--additive" (a one-click recommendation fix): nothing outside the selection is reverted.
                IReadOnlyCollection<WinTweak>? selection = args.Length >= 3 ? ParseSelection(args[2]) : null;
                bool additive = args.Length >= 4 && string.Equals(args[3].Trim(), AdditiveArgument, StringComparison.OrdinalIgnoreCase);
                if (apply) ApplyElevated(backup, log, selection, additive);
                else RestoreElevated(backup, log);
                exitCode = log.Any(l => l.StartsWith("FAIL ", StringComparison.Ordinal)) ? 1 : 0;
            }
        }
        catch (Exception ex)
        {
            log.Add("FAIL Helper " + ex.GetType().Name + ": " + ex.Message);
            exitCode = 1;
        }

        log.Add("DONE");
        try
        {
            File.WriteAllLines(resultPath, log, new UTF8Encoding(false));
        }
        catch
        {
            exitCode = exitCode == 0 ? 3 : exitCode;
        }

        return true;
    }

    private static RegistryKey OpenWriteBase(string hive) =>
        RegistryKey.OpenBaseKey(hive == "CurrentUser" ? RegistryHive.Users : RegistryHive.LocalMachine, RegistryView.Registry64);

    /// <summary>CurrentUser values go through HKEY_USERS\&lt;SID&gt;, so they land in the signed-in
    /// user's hive even when another administrator approves UAC.</summary>
    private static string WritePath(string hive, string subKey, string sid) => hive == "CurrentUser" ? sid + @"\" + subKey : subKey;

    private static object ToRegistryData(string kind, string value) => kind switch
    {
        "DWord" => unchecked((int)uint.Parse(value, CultureInfo.InvariantCulture)),
        "QWord" => unchecked((long)ulong.Parse(value, CultureInfo.InvariantCulture)),
        _ => value
    };

    private static RegistryValueKind ToValueKind(string kind) => kind switch
    {
        "DWord" => RegistryValueKind.DWord,
        "QWord" => RegistryValueKind.QWord,
        "ExpandString" => RegistryValueKind.ExpandString,
        _ => RegistryValueKind.String
    };

    private static void SetRegistryValue(string hive, string subKey, string sid, string name, string kind, string value)
    {
        using RegistryKey baseKey = OpenWriteBase(hive);
        using RegistryKey key = baseKey.CreateSubKey(WritePath(hive, subKey, sid), writable: true)
                                ?? throw new IOException("the key could not be opened for writing");
        key.SetValue(name, ToRegistryData(kind, value), ToValueKind(kind));
    }

    private static void DeleteRegistryValue(string hive, string subKey, string sid, string name, bool dropEmptyKey)
    {
        string path = WritePath(hive, subKey, sid);
        using RegistryKey baseKey = OpenWriteBase(hive);
        bool empty;
        using (RegistryKey? key = baseKey.OpenSubKey(path, writable: true))
        {
            if (key == null) return;
            key.DeleteValue(name, throwOnMissingValue: false);
            empty = key.ValueCount == 0 && key.SubKeyCount == 0;
        }

        if (dropEmptyKey && empty) baseKey.DeleteSubKey(path, throwOnMissingSubKey: false);
    }

    /// <summary>True only for the exact keys and value names the six tweaks use.</summary>
    private static bool IsKnownTarget(WinRegistryBackupEntry e)
    {
        if (e.Hive == "CurrentUser")
        {
            return (e.Tweak == WinTweak.GameDvr && string.Equals(e.SubKey, GameConfigStoreKey, StringComparison.OrdinalIgnoreCase) && e.Name == "GameDVR_Enabled") ||
                   (e.Tweak == WinTweak.GameDvr && string.Equals(e.SubKey, GameDvrKey, StringComparison.OrdinalIgnoreCase) && e.Name == "AppCaptureEnabled") ||
                   // v2.7
                   (e.Tweak == WinTweak.GameMode && string.Equals(e.SubKey, GameBarKey, StringComparison.OrdinalIgnoreCase) && e.Name == "AutoGameModeEnabled") ||
                   (e.Tweak == WinTweak.WindowedOptimizations && string.Equals(e.SubKey, UserGpuPreferencesKey, StringComparison.OrdinalIgnoreCase) &&
                    e.Name == DirectXGlobalSettingsName && e.Kind is "String" or "ExpandString");
        }

        if (e.Hive != "LocalMachine") return false;

        if (string.Equals(e.SubKey, GraphicsDriversKey, StringComparison.OrdinalIgnoreCase))
            return e.Tweak == WinTweak.Hags && e.Name == "HwSchMode"; // v2.7

        if (string.Equals(e.SubKey, SystemProfileKey, StringComparison.OrdinalIgnoreCase))
            return e.Tweak == WinTweak.NetworkThrottling && e.Name is "NetworkThrottlingIndex" or "SystemResponsiveness";
        if (string.Equals(e.SubKey, GamesTaskKey, StringComparison.OrdinalIgnoreCase))
            return e.Tweak == WinTweak.Mmcss && e.Name is "GPU Priority" or "Priority" or "Scheduling Category" or "SFIO Priority";
        if (string.Equals(e.SubKey, PriorityControlKey, StringComparison.OrdinalIgnoreCase))
            return e.Tweak == WinTweak.ForegroundBoost && e.Name == "Win32PrioritySeparation";
        if (e.SubKey.StartsWith(InterfacesKey + @"\", StringComparison.OrdinalIgnoreCase))
        {
            string adapter = e.SubKey[(InterfacesKey.Length + 1)..];
            return e.Tweak == WinTweak.Nagle && adapter.Length == 38 && Guid.TryParseExact(adapter, "B", out _) &&
                   e.Name is "TcpNoDelay" or "TcpAckFrequency";
        }

        return false;
    }

    private static WinRegistryBackupEntry? FindEntry(WindowsSystemBackup backup, string hive, string subKey, string name) =>
        backup.Values.FirstOrDefault(v => v.Hive == hive &&
                                          string.Equals(v.SubKey, subKey, StringComparison.OrdinalIgnoreCase) &&
                                          string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>v2.7: the "--tweaks=" argument of a profile apply.</summary>
    public const string TweaksArgumentPrefix = "--tweaks=";

    /// <summary>v2.8: after --tweaks=: turn the selection on and leave every other setting as it is.</summary>
    public const string AdditiveArgument = "--additive";

    public static string SelectionArgument(IEnumerable<WinTweak> tweaks) => TweaksArgumentPrefix + string.Join(",", tweaks.Distinct());

    private static IReadOnlyCollection<WinTweak>? ParseSelection(string argument)
    {
        string text = argument.Trim().Trim('"');
        if (!text.StartsWith(TweaksArgumentPrefix, StringComparison.OrdinalIgnoreCase)) return null;

        var set = new HashSet<WinTweak>();
        foreach (string name in text[TweaksArgumentPrefix.Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(name, out _) && Enum.TryParse(name, ignoreCase: false, out WinTweak tweak) && Enum.IsDefined(tweak)) set.Add(tweak);
        }

        return set;
    }

    /// <summary>The elevated Apply: each tweak group, then the power plan, each in its own try/catch.
    /// Writing a value that already has the optimized value is harmless, so a second run is idempotent.
    /// v2.7: with a selection (a Gaming Performance profile), the selected settings are applied and
    /// any other setting YTZStrap changed earlier goes back to its saved original, so the result is
    /// exactly the profile.</summary>
    private static void ApplyElevated(WindowsSystemBackup backup, List<string> log, IReadOnlyCollection<WinTweak>? selection = null, bool additive = false)
    {
        string? sid = ValidSid(backup.UserSid);

        // v2.8: a profile (not additive) merges the DirectX settings into the saved original, so a
        // DirectX setting outside the profile goes back to it; a one-click fix merges into the current value.
        WinRegistryBackupEntry? directX = FindEntry(backup, "CurrentUser", UserGpuPreferencesKey, DirectXGlobalSettingsName);
        bool fromOriginal = selection != null && !additive && directX != null;

        // Never change a value whose original was not backed up exactly.
        List<RegTarget> targets = BuildTargets(selection, sid, directX is { ValueExisted: true } d ? d.Value : null, fromOriginal)
            .Where(t => FindEntry(backup, t.Hive, t.SubKey, t.Name) is { } e && IsSupported(e))
            .ToList();

        if (selection != null && !additive)
        {
            // v2.7: settings outside the profile that were changed before go back to their originals.
            var reverted = new WindowsSystemBackup
            {
                UserSid = backup.UserSid,
                Values = backup.Values.Where(v => !selection.Contains(v.Tweak) && IsSupported(v) && IsKnownTarget(v)).ToList()
            };
            if (reverted.Values.Count > 0) RestoreRegistryValues(reverted, log, "REVERTED ");
        }

        foreach (IGrouping<WinTweak, RegTarget> group in targets.GroupBy(t => t.Tweak))
        {
            try
            {
                foreach (RegTarget t in group)
                {
                    if (t.Hive == "CurrentUser" && sid == null) throw new InvalidOperationException("the signed-in user is unknown");
                    SetRegistryValue(t.Hive, t.SubKey, sid ?? string.Empty, t.Name, t.Kind, t.Value);
                }

                log.Add("OK " + group.Key);
            }
            catch (Exception ex)
            {
                log.Add("FAIL " + group.Key + " " + ex.Message);
            }
        }

        if (selection != null && !selection.Contains(WinTweak.PowerPlan))
        {
            // v2.7: a profile without the power plan puts the saved original plan back (if one was saved).
            // v2.8: a one-click fix (additive) leaves the active plan alone.
            string? original = additive ? null : ValidGuid(backup.OriginalPowerScheme);
            if (original != null && !string.Equals(ActivePowerScheme().Guid, original, StringComparison.OrdinalIgnoreCase))
            {
                RunPowerCfg("/setactive " + original, out int back);
                log.Add(back == 0 ? "REVERTED PowerPlan" : "FAIL PowerPlan powercfg /setactive failed (" + back + ")");
            }

            return;
        }

        try
        {
            string? target = PickPowerTarget(backup);
            if (target == null)
            {
                // No Ultimate / High Performance plan on this PC: create Ultimate Performance once.
                string output = RunPowerCfg("/duplicatescheme " + UltimatePerformanceTemplate, out _);
                Match created = GuidPattern.Match(output);
                if (created.Success)
                {
                    target = created.Value.ToLowerInvariant();
                    log.Add("CREATED " + target);
                }
                else
                {
                    target = HighPerformanceScheme;
                }
            }

            RunPowerCfg("/setactive " + target, out int exit);
            if (exit != 0) throw new InvalidOperationException("powercfg /setactive failed (" + exit + ")");
            log.Add("OK PowerPlan");
        }
        catch (Exception ex)
        {
            log.Add("FAIL PowerPlan " + ex.Message);
        }
    }

    /// <summary>Every known, supported value of the backup back (or deleted when it did not exist), one group at a time.</summary>
    private static void RestoreRegistryValues(WindowsSystemBackup backup, List<string> log, string okPrefix)
    {
        string? sid = ValidSid(backup.UserSid);

        foreach (IGrouping<WinTweak, WinRegistryBackupEntry> group in backup.Values.Where(e => IsSupported(e) && IsKnownTarget(e)).GroupBy(v => v.Tweak))
        {
            try
            {
                foreach (WinRegistryBackupEntry e in group)
                {
                    if (e.Hive == "CurrentUser" && sid == null) throw new InvalidOperationException("the signed-in user is unknown");
                    if (e.ValueExisted) SetRegistryValue(e.Hive, e.SubKey, sid ?? string.Empty, e.Name, e.Kind, e.Value);
                    else DeleteRegistryValue(e.Hive, e.SubKey, sid ?? string.Empty, e.Name, dropEmptyKey: !e.KeyExisted);
                }

                log.Add(okPrefix + group.Key);
            }
            catch (Exception ex)
            {
                log.Add("FAIL " + group.Key + " " + ex.Message);
            }
        }
    }

    /// <summary>The elevated Restore: every known value back (or deleted when it did not exist),
    /// the original power plan re-activated and a plan that Apply created deleted.</summary>
    private static void RestoreElevated(WindowsSystemBackup backup, List<string> log)
    {
        RestoreRegistryValues(backup, log, "OK ");

        string? original = ValidGuid(backup.OriginalPowerScheme);
        if (original == null) return;

        try
        {
            RunPowerCfg("/setactive " + original, out int exit);
            if (exit != 0) throw new InvalidOperationException("powercfg /setactive failed (" + exit + ")");

            string? created = ValidGuid(backup.CreatedPowerScheme);
            if (created != null && !string.Equals(created, original, StringComparison.OrdinalIgnoreCase))
            {
                RunPowerCfg("/delete " + created, out _);
            }

            log.Add("OK PowerPlan");
        }
        catch (Exception ex)
        {
            log.Add("FAIL PowerPlan " + ex.Message);
        }
    }

    // =====================================================================
    // Starting the elevated helper (the UI side)
    // =====================================================================

    private sealed record ElevatedOutcome(bool Ran, bool Cancelled, List<string> Lines, string Error);

    /// <summary>Starts this YTZStrap.exe elevated (runas: Windows' UAC prompt) with one of the CLI modes and waits for it.</summary>
    private static ElevatedOutcome RunElevated(string dataFolder, string modeArgument, string jsonPath, string? extraArgument = null)
    {
        string resultPath = Path.Combine(dataFolder, ResultFileName);
        try
        {
            if (File.Exists(resultPath)) File.Delete(resultPath);
        }
        catch
        {
            // Overwritten by the helper.
        }

        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            return new ElevatedOutcome(false, false, new List<string>(), "The " + AppBrand.ExeName + " program file was not found.");
        }

        var start = new ProcessStartInfo(exe, modeArgument + " \"" + jsonPath + "\"" + (extraArgument != null ? " " + extraArgument : string.Empty))
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty
        };

        try
        {
            using Process? process = Process.Start(start);
            if (process == null) return new ElevatedOutcome(false, false, new List<string>(), "The elevated helper did not start.");
            if (!process.WaitForExit(120_000)) return new ElevatedOutcome(true, false, ReadResult(resultPath), "The elevated helper did not finish within 2 minutes.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return new ElevatedOutcome(false, true, new List<string>(), "Administrator approval was declined: nothing was changed.");
        }
        catch (Exception ex)
        {
            return new ElevatedOutcome(false, false, new List<string>(), "Could not start the elevated helper: " + ex.Message);
        }

        List<string> lines = ReadResult(resultPath);
        try
        {
            File.Delete(resultPath);
        }
        catch
        {
            // Harmless leftover.
        }

        return new ElevatedOutcome(true, false, lines, lines.Count == 0 ? "The elevated helper reported nothing." : string.Empty);
    }

    private static List<string> ReadResult(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllLines(path).Select(l => l.Trim().TrimStart('﻿')).Where(l => l.Length > 0).ToList() : new List<string>();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static string Explain(List<string> lines, string verb)
    {
        int ok = lines.Count(l => l.StartsWith("OK ", StringComparison.Ordinal));
        List<string> failed = lines.Where(l => l.StartsWith("FAIL ", StringComparison.Ordinal)).ToList();
        string text = ok + " setting group" + (ok == 1 ? "" : "s") + " " + verb + ".";
        if (failed.Count > 0)
        {
            text += " Not changed: " + string.Join("; ", failed.Select(f =>
            {
                string rest = f[5..];
                int space = rest.IndexOf(' ');
                string id = space < 0 ? rest : rest[..space];
                string title = Enum.TryParse(id, out WinTweak tweak) && Enum.IsDefined(tweak) ? Info(tweak).Title : id;
                return title + (space < 0 ? "" : " (" + rest[(space + 1)..].Trim() + ")");
            })) + ".";
        }

        return text;
    }

    // =====================================================================
    // Apply / Restore (call off the UI thread: they wait for the UAC answer)
    // =====================================================================

    /// <summary>
    /// Backs up the originals, then applies all six tweaks in one elevated run. Safe to call again
    /// and again: saved originals are never overwritten, an existing Ultimate Performance plan is
    /// reused, and every failure comes back as a result instead of an exception.
    /// v2.7: selection = a Gaming Performance profile's settings (null: the classic six). The backup
    /// is validated before and after the originals are saved; nothing runs unless every value that
    /// will change has an exact original and the restore helper exists.
    /// </summary>
    /// <remarks>
    /// v2.8: additive = a one-click recommendation fix: only the selection is turned on and nothing
    /// else is reverted. When every value it changes is in the signed-in user's own registry hive
    /// (Game Mode, windowed optimizations, variable refresh rate, background capture), it is written
    /// by this process directly, so no Administrator prompt is needed; the backup and validation are
    /// exactly the same.
    /// </remarks>
    public static WinOptRunResult Apply(string dataFolder, IReadOnlyCollection<WinTweak>? selection, bool additive)
    {
        if (!additive || selection == null) return Apply(dataFolder, selection);
        return ApplyCore(dataFolder, selection, additive: true);
    }

    /// <summary>v2.8: true when applying these settings needs no Administrator approval (user-hive values only, no power plan).</summary>
    public static bool NeedsElevation(IReadOnlyCollection<WinTweak> selection) =>
        selection.Contains(WinTweak.PowerPlan) || BuildTargets(selection).Any(t => t.Hive != "CurrentUser") || BuildTargets(selection).Count == 0;

    public static WinOptRunResult Apply(string dataFolder, IReadOnlyCollection<WinTweak>? selection = null) => ApplyCore(dataFolder, selection, additive: false);

    private static WinOptRunResult ApplyCore(string dataFolder, IReadOnlyCollection<WinTweak>? selection, bool additive)
    {
        try
        {
            WindowsSystemBackup backup;
            List<RegTarget> targets = BuildTargets(selection);
            try
            {
                // v2.7: a backup that cannot be fully restored is never added to.
                WinBackupValidation before = ValidateBackup(dataFolder);
                if (before.Exists && !before.Healthy)
                {
                    return new WinOptRunResult(false, false, 0, 0,
                        "The existing backup failed validation (" + before.Problem + "), so nothing was changed. It is kept in StrapData.");
                }

                backup = SnapshotOriginals(dataFolder, targets);
            }
            catch (Exception ex)
            {
                return new WinOptRunResult(false, false, 0, 0, "The backup could not be saved, so nothing was changed: " + ex.Message);
            }

            // v2.7 Restore Principle: backup exists, a restore path exists, validation passes - or nothing is applied.
            string? gate = PreApplyCheck(dataFolder, targets);
            if (gate != null)
            {
                if (!backup.Applied) TryDeleteFile(BackupPath(dataFolder));
                return new WinOptRunResult(false, false, 0, 0, gate);
            }

            // v2.8: a one-click fix that only touches the user's own hive runs here (no UAC prompt).
            bool inProcess = additive && selection != null && !NeedsElevation(selection) &&
                             string.Equals(ValidSid(backup.UserSid), CurrentUserSid(), StringComparison.OrdinalIgnoreCase);
            ElevatedOutcome run = inProcess
                ? RunInProcess(backup, selection!)
                : RunElevated(dataFolder, ApplyArgument, BackupPath(dataFolder),
                    selection == null ? null : SelectionArgument(selection) + (additive ? " " + AdditiveArgument : string.Empty));
            if (!run.Ran)
            {
                if (!backup.Applied) TryDeleteFile(BackupPath(dataFolder)); // nothing changed: no stale backup
                return new WinOptRunResult(false, run.Cancelled, 0, 0, run.Error);
            }

            string? created = run.Lines.Where(l => l.StartsWith("CREATED ", StringComparison.Ordinal)).Select(l => ValidGuid(l[8..].Trim())).LastOrDefault();
            if (created != null) backup.CreatedPowerScheme = created;
            backup.Applied = true;
            backup.LastAppliedUtc = DateTime.UtcNow;
            try
            {
                SaveBackup(dataFolder, backup);
            }
            catch
            {
                // The originals were saved before the run.
            }

            int ok = run.Lines.Count(l => l.StartsWith("OK ", StringComparison.Ordinal));
            int failed = run.Lines.Count(l => l.StartsWith("FAIL ", StringComparison.Ordinal));
            int reverted = run.Lines.Count(l => l.StartsWith("REVERTED ", StringComparison.Ordinal));
            string message = run.Error.Length > 0 && ok == 0 ? run.Error : Explain(run.Lines, "optimized");
            if (reverted > 0) message += " " + reverted + " setting group" + (reverted == 1 ? "" : "s") + " outside the profile went back to your originals.";
            return new WinOptRunResult(true, false, ok, failed, message);
        }
        catch (Exception ex)
        {
            return new WinOptRunResult(false, false, 0, 0, "Windows Optimization stopped: " + ex.Message);
        }
    }

    /// <summary>v2.8: the additive apply of user-hive values in this process (the same code the elevated helper runs).</summary>
    private static ElevatedOutcome RunInProcess(WindowsSystemBackup backup, IReadOnlyCollection<WinTweak> selection)
    {
        var lines = new List<string>();
        try
        {
            ApplyElevated(backup, lines, selection, additive: true);
        }
        catch (Exception ex)
        {
            lines.Add("FAIL Helper " + ex.GetType().Name + ": " + ex.Message);
        }

        lines.Add("DONE");
        return new ElevatedOutcome(true, false, lines, string.Empty);
    }

    /// <summary>Puts every backed-up original back (Windows' stock values when no backup exists) in one elevated run. Never throws.</summary>
    public static WinOptRunResult Restore(string dataFolder)
    {
        try
        {
            WindowsSystemBackup? saved = LoadBackup(dataFolder);
            if (saved == null && HasBackup(dataFolder))
            {
                return new WinOptRunResult(false, false, 0, 0, "The backup file could not be read, so nothing was changed. It is kept in StrapData.");
            }

            // v2.7: validated before restore. Entries that are not a known setting are never written.
            WinBackupValidation validation = ValidateBackup(dataFolder);
            string skippedNote = validation.UnknownEntries > 0
                ? " " + validation.UnknownEntries + " unrecognized saved value" + (validation.UnknownEntries == 1 ? " was" : "s were") + " skipped."
                : string.Empty;

            // v2.8: a backup that only holds Roblox's graphics preference needs no Administrator approval.
            if (saved != null && saved.Values.Count == 0 && ValidGuid(saved.OriginalPowerScheme) == null)
            {
                var only = new List<string>();
                RestoreGraphicsValues(saved.GraphicsPreferences, only);
                int okOnly = only.Count(l => l.StartsWith("OK ", StringComparison.Ordinal));
                int failedOnly = only.Count(l => l.StartsWith("FAIL ", StringComparison.Ordinal));
                if (failedOnly == 0) TryDeleteFile(BackupPath(dataFolder));
                return new WinOptRunResult(true, false, okOnly, failedOnly, Explain(only, "restored to your originals") + skippedNote);
            }

            string jsonPath = BackupPath(dataFolder);
            if (saved == null)
            {
                // No backup: Windows' stock values, handed over in a separate file that goes after the run.
                WindowsSystemBackup stock = StockDefaults();
                jsonPath = Path.Combine(dataFolder, StockFileName);
                Directory.CreateDirectory(dataFolder);
                File.WriteAllText(jsonPath, JsonSerializer.Serialize(stock, JsonOptions));
            }
            else if (string.IsNullOrEmpty(saved.UserSid))
            {
                saved.UserSid = CurrentUserSid();
                SaveBackup(dataFolder, saved);
            }

            ElevatedOutcome run;
            try
            {
                run = RunElevated(dataFolder, RestoreArgument, jsonPath);
            }
            finally
            {
                if (saved == null) TryDeleteFile(jsonPath);
            }

            if (!run.Ran) return new WinOptRunResult(false, run.Cancelled, 0, 0, run.Error);

            // v2.8: Roblox's graphics preference is the user's own value: restored here, after the approval.
            if (saved != null && saved.GraphicsPreferences.Count > 0) RestoreGraphicsValues(saved.GraphicsPreferences, run.Lines);

            int ok = run.Lines.Count(l => l.StartsWith("OK ", StringComparison.Ordinal));
            int failed = run.Lines.Count(l => l.StartsWith("FAIL ", StringComparison.Ordinal));
            bool done = run.Lines.Contains("DONE");

            // The backup goes only once everything is back; otherwise it stays for another try.
            if (failed == 0 && done && saved != null) TryDeleteFile(BackupPath(dataFolder));

            string message = run.Error.Length > 0 && ok == 0 ? run.Error : Explain(run.Lines, "restored" + (saved == null ? " to Windows' stock values" : " to your originals"));
            return new WinOptRunResult(true, false, ok, failed, message + skippedNote);
        }
        catch (Exception ex)
        {
            return new WinOptRunResult(false, false, 0, 0, "Restore Windows Defaults stopped: " + ex.Message);
        }
    }

    // =====================================================================
    // v2.8: Roblox's per-app graphics preference (Settings > System > Display > Graphics)
    // =====================================================================

    /// <summary>The exe path with the profile folder replaced by %LOCALAPPDATA% or %USERPROFILE% (no user name is stored).</summary>
    public static string TokenizePath(string path)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).TrimEnd('\\');
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
        if (local.Length > 0 && path.StartsWith(local + "\\", StringComparison.OrdinalIgnoreCase)) return "%LOCALAPPDATA%" + path[local.Length..];
        if (profile.Length > 0 && path.StartsWith(profile + "\\", StringComparison.OrdinalIgnoreCase)) return "%USERPROFILE%" + path[profile.Length..];
        return path;
    }

    /// <summary>The real path of a token from TokenizePath, or null when it is not a full path.</summary>
    public static string? ExpandPathToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).TrimEnd('\\');
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
        string path = token.StartsWith("%LOCALAPPDATA%\\", StringComparison.OrdinalIgnoreCase) ? local + token["%LOCALAPPDATA%".Length..]
            : token.StartsWith("%USERPROFILE%\\", StringComparison.OrdinalIgnoreCase) ? profile + token["%USERPROFILE%".Length..]
            : token;
        try
        {
            return Path.IsPathFullyQualified(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0 ? path : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The Roblox players whose preference YTZStrap manages: the isolated YTZStrap client (Enhanced
    /// Launch) and the stock client (Standard Launch). Kind is shown; the path never is.
    /// </summary>
    public static List<(string Kind, string Path)> RobloxGraphicsTargets()
    {
        var list = new List<(string, string)>();
        try
        {
            string? isolated = IsolatedClientManager.GetCurrentIsolatedPath();
            if (isolated != null && File.Exists(isolated)) list.Add((AppBrand.Name + " client", isolated));
        }
        catch
        {
            // Not built yet.
        }

        try
        {
            string? stock = RobloxLauncher.FindVanillaRobloxPlayerBetaPath();
            if (stock != null && File.Exists(stock) && !list.Any(t => string.Equals(t.Item2, stock, StringComparison.OrdinalIgnoreCase))) list.Add(("Roblox (stock)", stock));
        }
        catch
        {
            // Not installed.
        }

        return list;
    }

    /// <summary>The preference Windows has for one exe (NotSet = "Let Windows decide" or no entry).</summary>
    public static GraphicsPreference ReadAppPreference(string exePath)
    {
        DataAccessLog.Note("reg-graphics"); // v3.0 Data Access Viewer
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(UserGpuPreferencesKey);
            return GpuDetector.ParsePreference(key?.GetValue(exePath) as string);
        }
        catch
        {
            return GraphicsPreference.NotSet;
        }
    }

    private static string? ReadAppPreferenceRaw(string exePath)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(UserGpuPreferencesKey);
        return key?.GetValue(exePath, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    /// <summary>
    /// Sets Roblox's graphics preference (HighPerformance, or NotSet = Windows' "Let Windows decide").
    /// Restore Principle: the current values are saved to the backup and the backup is validated
    /// first; nothing is written otherwise. Then every value is read back. The user's own registry
    /// only: no Administrator approval. Never throws.
    /// </summary>
    public static WinOptRunResult SetRobloxGraphicsPreference(string dataFolder, GraphicsPreference preference)
    {
        try
        {
            List<(string Kind, string Path)> targets = RobloxGraphicsTargets();
            if (targets.Count == 0) return new WinOptRunResult(false, false, 0, 0, "Roblox is not installed, so there is nothing to assign.");

            WinBackupValidation before = ValidateBackup(dataFolder);
            if (before.Exists && !before.Healthy)
            {
                return new WinOptRunResult(false, false, 0, 0, "The existing backup failed validation (" + before.Problem + "), so nothing was changed.");
            }

            bool existed = before.Exists;
            WindowsSystemBackup backup = LoadBackup(dataFolder) ?? new WindowsSystemBackup { CreatedUtc = DateTime.UtcNow, UserSid = CurrentUserSid() };
            foreach ((_, string path) in targets)
            {
                string token = TokenizePath(path);
                if (backup.GraphicsPreferences.Any(g => string.Equals(g.PathToken, token, StringComparison.OrdinalIgnoreCase))) continue;
                string? raw = ReadAppPreferenceRaw(path);
                backup.GraphicsPreferences.Add(new GraphicsPreferenceBackupEntry { PathToken = token, ValueExisted = raw != null, Value = raw ?? string.Empty });
            }

            SaveBackup(dataFolder, backup);

            // Validated before anything changes: every target has an exact original that expands back to it.
            WinBackupValidation check = ValidateBackup(dataFolder);
            WindowsSystemBackup? saved = LoadBackup(dataFolder);
            bool covered = saved != null && targets.All(t => saved.GraphicsPreferences.Any(g =>
                string.Equals(ExpandPathToken(g.PathToken), t.Path, StringComparison.OrdinalIgnoreCase)));
            if (!check.Healthy || !covered)
            {
                if (!existed) TryDeleteFile(BackupPath(dataFolder));
                return new WinOptRunResult(false, false, 0, 0, "The backup failed validation, so nothing was changed.");
            }

            string code = preference switch { GraphicsPreference.HighPerformance => "2", GraphicsPreference.PowerSaving => "1", _ => "0" };
            int ok = 0, failed = 0;
            var notes = new List<string>();
            foreach ((string kind, string path) in targets)
            {
                try
                {
                    using RegistryKey key = Registry.CurrentUser.CreateSubKey(UserGpuPreferencesKey, writable: true)
                                            ?? throw new IOException("the key could not be opened for writing");
                    key.SetValue(path, MergeDirectXSetting(ReadAppPreferenceRaw(path), GpuPreferenceSetting, code), RegistryValueKind.String);
                    if (ReadAppPreference(path) == preference) ok++;
                    else
                    {
                        failed++;
                        notes.Add(kind + " did not read back");
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    notes.Add(kind + " (" + ex.Message + ")");
                }
            }

            saved!.Applied = true;
            saved.LastAppliedUtc = DateTime.UtcNow;
            SaveBackup(dataFolder, saved);
            GpuDetector.Read(force: true);

            string message = ok + " of " + targets.Count + " Roblox client" + (targets.Count == 1 ? "" : "s") + " set to " + GpuDetector.PreferenceName(preference) + " and verified." +
                             (failed > 0 ? " Not changed: " + string.Join("; ", notes) + "." : string.Empty);
            return new WinOptRunResult(true, false, ok, failed, message);
        }
        catch (Exception ex)
        {
            return new WinOptRunResult(false, false, 0, 0, "Graphics preference not changed: " + ex.Message);
        }
    }

    /// <summary>Puts Roblox's saved graphics preference originals back (only those; the rest of the backup is kept). Never throws.</summary>
    public static WinOptRunResult RestoreRobloxGraphicsPreference(string dataFolder)
    {
        try
        {
            WindowsSystemBackup? backup = LoadBackup(dataFolder);
            if (backup == null)
            {
                return new WinOptRunResult(false, false, 0, 0, HasBackup(dataFolder)
                    ? "The backup file could not be read, so nothing was changed. It is kept in StrapData."
                    : "Nothing to restore: " + AppBrand.Name + " has not changed Roblox's graphics preference.");
            }

            if (backup.GraphicsPreferences.Count == 0)
            {
                return new WinOptRunResult(false, false, 0, 0, "Nothing to restore: " + AppBrand.Name + " has not changed Roblox's graphics preference.");
            }

            var log = new List<string>();
            RestoreGraphicsValues(backup.GraphicsPreferences, log);
            int failed = log.Count(l => l.StartsWith("FAIL ", StringComparison.Ordinal));
            if (failed == 0)
            {
                int restored = backup.GraphicsPreferences.Count;
                backup.GraphicsPreferences.Clear();
                if (backup.Values.Count == 0 && ValidGuid(backup.OriginalPowerScheme) == null) TryDeleteFile(BackupPath(dataFolder));
                else SaveBackup(dataFolder, backup);
                GpuDetector.Read(force: true);
                return new WinOptRunResult(true, false, 1, 0, "Roblox's original graphics preference is back (" + restored + " value" + (restored == 1 ? "" : "s") + ").");
            }

            return new WinOptRunResult(true, false, 0, failed, Explain(log, "restored") + " The backup is kept for another try.");
        }
        catch (Exception ex)
        {
            return new WinOptRunResult(false, false, 0, 0, "Graphics preference not restored: " + ex.Message);
        }
    }

    /// <summary>Every saved graphics preference back (deleted when it did not exist): "OK GraphicsPreference" or one FAIL line.</summary>
    private static void RestoreGraphicsValues(List<GraphicsPreferenceBackupEntry> entries, List<string> log)
    {
        var problems = new List<string>();
        foreach (GraphicsPreferenceBackupEntry entry in entries)
        {
            string? path = ExpandPathToken(entry.PathToken);
            if (path == null)
            {
                problems.Add("a saved entry is damaged");
                continue;
            }

            try
            {
                using RegistryKey key = Registry.CurrentUser.CreateSubKey(UserGpuPreferencesKey, writable: true)
                                        ?? throw new IOException("the key could not be opened for writing");
                if (entry.ValueExisted) key.SetValue(path, entry.Value, RegistryValueKind.String);
                else key.DeleteValue(path, throwOnMissingValue: false);
            }
            catch (Exception ex)
            {
                problems.Add(ex.Message);
            }
        }

        log.Add(problems.Count == 0 ? "OK GraphicsPreference" : "FAIL GraphicsPreference " + string.Join("; ", problems.Distinct()));
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Kept: harmless.
        }
    }
}
