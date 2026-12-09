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

/// <summary>v2.1: the six Windows optimizations (Windows only: Roblox's files, memory and packets are never touched).</summary>
public enum WinTweak
{
    NetworkThrottling,
    Nagle,
    Mmcss,
    ForegroundBoost,
    GameDvr,
    PowerPlan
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
    public int Version { get; set; } = 1;
    public DateTime CreatedUtc { get; set; }
    public string UserSid { get; set; } = string.Empty;
    public string? OriginalPowerScheme { get; set; }
    public string? OriginalPowerSchemeName { get; set; }
    public string? CreatedPowerScheme { get; set; }
    public bool Applied { get; set; }
    public List<WinRegistryBackupEntry> Values { get; set; } = new();
}

/// <summary>
/// v2.1 Windows Optimization. Six standard, documented Windows settings (network throttling,
/// Nagle, the MMCSS "Games" task, the foreground scheduler quantum, background Game DVR capture
/// and the power plan), applied only after the consent dialog and Windows' own UAC prompt.
/// <list type="bullet">
/// <item>Before anything changes, every original value (and whether its key and value existed)
/// and the active power plan are saved to StrapData\windows_system_backup.json. A later apply
/// never overwrites an original that is already saved.</item>
/// <item>Apply and Restore each run one elevated Windows PowerShell (runas) whose script is
/// built here and passed with -EncodedCommand, so no script file on disk can be swapped while
/// Windows waits for the UAC answer. Cancelling UAC (Win32Exception 1223) changes nothing.</item>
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
        ["GameDVR_Enabled"] = "1"
    };

    // =====================================================================
    // Targets
    // =====================================================================

    private sealed record RegTarget(WinTweak Tweak, string Hive, string SubKey, string Name, string Kind, string Value);

    private static List<RegTarget> BuildTargets()
    {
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

        foreach (string adapter in ActiveIpv4AdapterIds())
        {
            string key = InterfacesKey + @"\" + adapter;
            list.Add(new(WinTweak.Nagle, "LocalMachine", key, "TcpNoDelay", "DWord", "1"));
            list.Add(new(WinTweak.Nagle, "LocalMachine", key, "TcpAckFrequency", "DWord", "1"));
        }

        return list;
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
    public static List<WinTweakStatus> ReadStatus(string dataFolder)
    {
        List<RegTarget> targets = BuildTargets();
        var result = new List<WinTweakStatus>();

        foreach (WinTweakInfo info in Tweaks)
        {
            if (info.Id == WinTweak.PowerPlan)
            {
                result.Add(PowerStatus(LoadBackup(dataFolder)));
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

    private static string RunPowerCfg(string arguments)
    {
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

    /// <summary>The scheme Apply activates: an existing Ultimate Performance plan, else High Performance; null = create Ultimate Performance.</summary>
    private static string? PickPowerTarget()
    {
        List<(string Guid, string Name)> schemes = PowerSchemes();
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
            return File.Exists(path) ? JsonSerializer.Deserialize<WindowsSystemBackup>(File.ReadAllText(path)) : null;
        }
        catch
        {
            return null;
        }
    }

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
    // The elevated script (built in memory, passed with -EncodedCommand)
    // =====================================================================

    /// <summary>A PowerShell single-quoted literal (the typographic single quotes are quotes too).</summary>
    private static string Quote(string text)
    {
        var sb = new StringBuilder("'");
        foreach (char c in text)
        {
            if (c is '\'' or '‘' or '’' or '‚' or '‛') sb.Append(c);
            sb.Append(c);
        }

        return sb.Append('\'').ToString();
    }

    private static string PsValue(string kind, string value) => kind switch
    {
        "DWord" => "([int]" + unchecked((int)uint.Parse(value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture) + ")",
        "QWord" => "([long]" + unchecked((long)ulong.Parse(value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture) + ")",
        _ => Quote(value)
    };

    private static string PsBase(string hive) => hive == "CurrentUser" ? "$US" : "$LM";

    /// <summary>The sub-key as the elevated script opens it: CurrentUser values go through HKEY_USERS\&lt;SID&gt;,
    /// so they land in the signed-in user's hive even when another administrator approves UAC.</summary>
    private static string PsSubKey(string hive, string subKey, string sid) => hive == "CurrentUser" ? sid + @"\" + subKey : subKey;

    private static StringBuilder ScriptHeader(string resultPath)
    {
        var s = new StringBuilder();
        s.AppendLine("$r=" + Quote(resultPath));
        s.AppendLine("Set-Content -LiteralPath $r -Value 'START' -Encoding UTF8");
        s.AppendLine("function Log($t){ Add-Content -LiteralPath $r -Value $t -Encoding UTF8 }");
        s.AppendLine("$LM=[Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine','Registry64')");
        s.AppendLine("$US=[Microsoft.Win32.RegistryKey]::OpenBaseKey('Users','Registry64')");
        s.AppendLine("function SetV($b,$s,$n,$v,$t){ $k=$b.CreateSubKey($s); try { $k.SetValue($n,$v,[Microsoft.Win32.RegistryValueKind]$t) } finally { $k.Close() } }");
        s.AppendLine("function DelV($b,$s,$n,$drop){ $k=$b.OpenSubKey($s,$true); if($k){ $e=$false; try { $k.DeleteValue($n,$false); $e=($k.ValueCount -eq 0 -and $k.SubKeyCount -eq 0) } finally { $k.Close() }; if($drop -and $e){ $b.DeleteSubKey($s,$false) } } }");
        return s;
    }

    private static string? ValidGuid(string? text) => Guid.TryParse(text, out Guid g) ? g.ToString("D") : null;

    private static string BuildApplyScript(string resultPath, List<RegTarget> targets, WindowsSystemBackup backup, string? powerTarget)
    {
        StringBuilder s = ScriptHeader(resultPath);
        string sid = backup.UserSid;

        foreach (IGrouping<WinTweak, RegTarget> group in targets.GroupBy(t => t.Tweak))
        {
            s.Append("try { ");
            foreach (RegTarget t in group)
            {
                if (t.Hive == "CurrentUser" && sid.Length == 0) continue;
                s.Append("SetV ").Append(PsBase(t.Hive)).Append(' ').Append(Quote(PsSubKey(t.Hive, t.SubKey, sid))).Append(' ')
                 .Append(Quote(t.Name)).Append(' ').Append(PsValue(t.Kind, t.Value)).Append(' ').Append(Quote(t.Kind)).Append("; ");
            }

            s.Append("Log 'OK ").Append(group.Key).Append("' } catch { Log ('FAIL ").Append(group.Key).AppendLine(" ' + $_.Exception.Message) }");
        }

        // Power plan: an existing Ultimate / High Performance plan, else a new Ultimate Performance
        // plan (its GUID is reported, so Restore can delete it), else High Performance.
        s.Append("try { $g=").Append(Quote(ValidGuid(powerTarget) ?? string.Empty)).Append("; ");
        s.Append("if(-not $g){ $o=(powercfg /duplicatescheme ").Append(UltimatePerformanceTemplate).Append(") -join ' '; ");
        s.Append("if($o -match '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}'){ $g=$Matches[0]; Log ('CREATED ' + $g) } else { $g='").Append(HighPerformanceScheme).Append("' } }; ");
        s.Append("powercfg /setactive $g | Out-Null; if($LASTEXITCODE -ne 0){ throw ('powercfg /setactive ' + $g + ' failed (' + $LASTEXITCODE + ')') }; ");
        s.AppendLine("Log 'OK PowerPlan' } catch { Log ('FAIL PowerPlan ' + $_.Exception.Message) }");
        s.AppendLine("Log 'DONE'");
        return s.ToString();
    }

    private static string BuildRestoreScript(string resultPath, WindowsSystemBackup backup)
    {
        StringBuilder s = ScriptHeader(resultPath);
        string sid = backup.UserSid;

        foreach (IGrouping<WinTweak, WinRegistryBackupEntry> group in backup.Values.Where(IsSupported).GroupBy(v => v.Tweak))
        {
            s.Append("try { ");
            foreach (WinRegistryBackupEntry e in group)
            {
                if (e.Hive == "CurrentUser" && sid.Length == 0) continue;
                string baseKey = PsBase(e.Hive), subKey = Quote(PsSubKey(e.Hive, e.SubKey, sid)), name = Quote(e.Name);
                if (e.ValueExisted)
                {
                    s.Append("SetV ").Append(baseKey).Append(' ').Append(subKey).Append(' ').Append(name).Append(' ')
                     .Append(PsValue(e.Kind, e.Value)).Append(' ').Append(Quote(e.Kind)).Append("; ");
                }
                else
                {
                    s.Append("DelV ").Append(baseKey).Append(' ').Append(subKey).Append(' ').Append(name).Append(e.KeyExisted ? " $false" : " $true").Append("; ");
                }
            }

            s.Append("Log 'OK ").Append(group.Key).Append("' } catch { Log ('FAIL ").Append(group.Key).AppendLine(" ' + $_.Exception.Message) }");
        }

        string? original = ValidGuid(backup.OriginalPowerScheme);
        if (original != null)
        {
            s.Append("try { powercfg /setactive ").Append(original).Append(" | Out-Null; if($LASTEXITCODE -ne 0){ throw ('powercfg /setactive failed (' + $LASTEXITCODE + ')') }; ");
            string? created = ValidGuid(backup.CreatedPowerScheme);
            if (created != null && created != original) s.Append("powercfg /delete ").Append(created).Append(" | Out-Null; ");
            s.AppendLine("Log 'OK PowerPlan' } catch { Log ('FAIL PowerPlan ' + $_.Exception.Message) }");
        }

        s.AppendLine("Log 'DONE'");
        return s.ToString();
    }

    // =====================================================================
    // Running elevated
    // =====================================================================

    private sealed record ElevatedOutcome(bool Ran, bool Cancelled, List<string> Lines, string Error);

    private static ElevatedOutcome RunElevated(string dataFolder, string script)
    {
        string resultPath = Path.Combine(dataFolder, ResultFileName);
        try
        {
            if (File.Exists(resultPath)) File.Delete(resultPath);
        }
        catch
        {
            // Overwritten by the script's first line.
        }

        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        if (encoded.Length > 30000) return new ElevatedOutcome(false, false, new List<string>(), "The optimization script is too long for one elevated command.");

        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " + encoded)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };

        try
        {
            using Process? process = Process.Start(start);
            if (process == null) return new ElevatedOutcome(false, false, new List<string>(), "Windows PowerShell did not start.");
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
                string title = Enum.TryParse(id, out WinTweak tweak) ? Tweaks.First(t => t.Id == tweak).Title : id;
                return title + (space < 0 ? "" : " (" + rest[(space + 1)..].Trim() + ")");
            })) + ".";
        }

        return text;
    }

    // =====================================================================
    // Apply / Restore (call off the UI thread: they wait for the UAC answer)
    // =====================================================================

    /// <summary>Backs up the originals, then applies all six tweaks in one elevated run.</summary>
    public static WinOptRunResult Apply(string dataFolder)
    {
        List<RegTarget> targets = BuildTargets();
        WindowsSystemBackup backup;
        try
        {
            backup = SnapshotOriginals(dataFolder, targets);
        }
        catch (Exception ex)
        {
            return new WinOptRunResult(false, false, 0, 0, "The backup could not be saved, so nothing was changed: " + ex.Message);
        }

        // Never change a value whose original could not be backed up exactly.
        targets = targets.Where(t => backup.Values.First(v => v.Hive == t.Hive &&
                                                              string.Equals(v.SubKey, t.SubKey, StringComparison.OrdinalIgnoreCase) &&
                                                              string.Equals(v.Name, t.Name, StringComparison.OrdinalIgnoreCase)) is { } e && IsSupported(e)).ToList();

        string? powerTarget = PickPowerTarget();
        ElevatedOutcome run = RunElevated(dataFolder, BuildApplyScript(Path.Combine(dataFolder, ResultFileName), targets, backup, powerTarget));
        if (!run.Ran)
        {
            if (!backup.Applied) TryDeleteBackup(dataFolder); // nothing changed: no stale backup
            return new WinOptRunResult(false, run.Cancelled, 0, 0, run.Error);
        }

        string? created = run.Lines.Where(l => l.StartsWith("CREATED ", StringComparison.Ordinal)).Select(l => ValidGuid(l[8..].Trim())).LastOrDefault();
        if (created != null) backup.CreatedPowerScheme = created;
        backup.Applied = true;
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
        string message = run.Error.Length > 0 && ok == 0 ? run.Error : Explain(run.Lines, "optimized");
        return new WinOptRunResult(true, false, ok, failed, message);
    }

    /// <summary>Puts every backed-up original back (Windows' stock values when no backup exists) in one elevated run.</summary>
    public static WinOptRunResult Restore(string dataFolder)
    {
        WindowsSystemBackup? saved = LoadBackup(dataFolder);
        if (saved == null && HasBackup(dataFolder))
        {
            return new WinOptRunResult(false, false, 0, 0, "The backup file could not be read, so nothing was changed. It is kept in StrapData.");
        }

        WindowsSystemBackup backup = saved ?? StockDefaults();
        if (string.IsNullOrEmpty(backup.UserSid)) backup.UserSid = CurrentUserSid();

        ElevatedOutcome run = RunElevated(dataFolder, BuildRestoreScript(Path.Combine(dataFolder, ResultFileName), backup));
        if (!run.Ran) return new WinOptRunResult(false, run.Cancelled, 0, 0, run.Error);

        int ok = run.Lines.Count(l => l.StartsWith("OK ", StringComparison.Ordinal));
        int failed = run.Lines.Count(l => l.StartsWith("FAIL ", StringComparison.Ordinal));
        bool done = run.Lines.Contains("DONE");

        // The backup goes only once everything is back; otherwise it stays for another try.
        if (failed == 0 && done && saved != null) TryDeleteBackup(dataFolder);

        string message = run.Error.Length > 0 && ok == 0 ? run.Error : Explain(run.Lines, "restored" + (saved == null ? " to Windows' stock values" : " to your originals"));
        return new WinOptRunResult(true, false, ok, failed, message);
    }

    private static void TryDeleteBackup(string dataFolder)
    {
        try
        {
            File.Delete(BackupPath(dataFolder));
        }
        catch
        {
            // Kept: Restore stays available.
        }
    }
}
