// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace RobloxAccountManager;

/// <summary>
/// v2.3 Client Health Dashboard: samples the health of Windows, the Roblox clients, the network
/// and YTZStrap's own services into one ClientHealthSnapshot with a 0-100 score.
/// <list type="bullet">
/// <item>Read-only: registry reads, GlobalMemoryStatusEx (SystemMonitor), NtQueryTimerResolution,
/// PROCESS_QUERY_LIMITED_INFORMATION reads (SoloBoostEngine), powercfg status (WindowsOptimizer).
/// Nothing is written and no Roblox process is changed; under --no-background-tune /
/// --layout-audit no Roblox process is even opened.</item>
/// <item>Reuses the existing services instead of repeating their logic: SystemMonitor (RAM and
/// client count), WindowsOptimizer (power plan, the six tweaks, the backup), SoloBoostEngine
/// (boost state, priority / EcoQoS read), LatencyOptimizer (adapter, DNS), ClientThemeSyncManager
/// (tint status) and IsolatedClientManager (isolated client state).</item>
/// <item>Lightweight: fast checks every sample (the caller polls every few seconds, only while
/// the dashboard is visible); slow checks (powercfg, the theme manifest, the isolated client)
/// are cached for a minute. Samples never overlap.</item>
/// <item>Keeps a ring buffer of recent scores for future Historical Tracking / Performance Graphs.</item>
/// </list>
/// </summary>
public sealed class ClientHealthMonitor
{
    public const int HistoryCapacity = 240;

    /// <summary>v2.5: at most one history point per 15 s, so the 240-point ring buffer covers the last hour.</summary>
    public static readonly TimeSpan HistorySpacing = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan SlowCheckLifetime = TimeSpan.FromSeconds(60);

    /// <summary>v2.6: slow-check lifetime for background (heartbeat) samples.</summary>
    public static readonly TimeSpan BackgroundSlowCheckLifetime = TimeSpan.FromMinutes(5);

    private readonly object _gate = new();
    private readonly Queue<(DateTime AtUtc, int Score)> _history = new();
    private DateTime _lastHistoryUtc = DateTime.MinValue;
    private int _sampling;

    private List<WinTweakStatus>? _winStatus;
    private WindowsSystemBackup? _winBackup;
    private DateTime _winAtUtc = DateTime.MinValue;

    private ClientThemeStatus? _theme;
    private DateTime _themeAtUtc = DateTime.MinValue;

    private (IsolatedClientManager.IsolationState State, string Text, DateTime? SyncedUtc)? _isolation;
    private DateTime _isolationAtUtc = DateTime.MinValue;

    private ClientHealthSnapshot _latest = ClientHealthSnapshot.Empty;

    /// <summary>The newest snapshot (Empty before the first sample).</summary>
    public ClientHealthSnapshot Latest
    {
        get { lock (_gate) return _latest; }
    }

    /// <summary>Recent scores, oldest first: one point per 15 s, the last hour (Diagnostics history and graphs).</summary>
    public IReadOnlyList<(DateTime AtUtc, int Score)> History
    {
        get { lock (_gate) return _history.ToList(); }
    }

    /// <summary>Raised on the sampling thread after every new snapshot.</summary>
    public event Action<ClientHealthSnapshot>? Sampled;

    /// <summary>Forget the cached slow checks (after Windows Optimization, a theme change...).</summary>
    public void InvalidateSlowChecks()
    {
        lock (_gate)
        {
            _winAtUtc = _themeAtUtc = _isolationAtUtc = DateTime.MinValue;
        }
    }

    /// <summary>Samples on a worker thread. Null when a sample is already running.</summary>
    public Task<ClientHealthSnapshot?> SampleAsync(ClientHealthInputs inputs) =>
        Task.Run(() => Interlocked.Exchange(ref _sampling, 1) == 1 ? null : SampleGuarded(inputs));

    private ClientHealthSnapshot? SampleGuarded(ClientHealthInputs inputs)
    {
        try
        {
            return Sample(inputs);
        }
        catch
        {
            return null;
        }
        finally
        {
            Interlocked.Exchange(ref _sampling, 0);
        }
    }

    /// <summary>One full sample (blocking; call off the UI thread). Never throws for a single failed check.</summary>
    public ClientHealthSnapshot Sample(ClientHealthInputs inputs)
    {
        DataAccessLog.Note("counters"); // v3.0 Data Access Viewer
        var items = new List<HealthItem>();
        ResourceSummary resources = SystemMonitor.GetSummary();
        RefreshSlowChecks(inputs);

        int mainPid = LiveMainPid(inputs.MainPids);

        AddSafely(items, () => PowerPlanItem());
        AddSafely(items, GameModeItem);
        AddSafely(items, () => TimerItem(mainPid > 0, inputs.Boost));
        AddSafely(items, () => AvailableRamItem(resources));
        AddSafely(items, () => TotalRamItem(resources));
        AddSafely(items, UptimeItem);

        AddSafely(items, () => RobloxProcessItem(resources));
        AddSafely(items, () => MainClientItem(mainPid));
        ReadMainProcess(mainPid, out System.Diagnostics.ProcessPriorityClass? priority, out bool? throttlingOff, out bool readable);
        AddSafely(items, () => PriorityItem(mainPid, readable, priority, inputs.Boost));
        AddSafely(items, () => EcoQosItem(mainPid, readable, throttlingOff, inputs.Boost));
        AddSafely(items, () => SoloBoostItem(inputs.Boost));

        // v2.6: one adapter scan per sample (was three: availability, DNS and connection each scanned).
        NetworkInterface? adapter = ReadActiveAdapter();
        AddSafely(items, () => DnsItem(adapter));
        AddSafely(items, () => PingItem(inputs));
        AddSafely(items, () => NetworkItem(adapter));

        AddSafely(items, () => ProfileItem(inputs));
        AddSafely(items, () => ThemeItem(inputs));
        AddSafely(items, IsolationItem);
        AddSafely(items, OptimizationItem);
        items.Add(new HealthItem(HealthCheckId.AppVersion, HealthSectionId.YtzStrap, "Current Version", AppBrand.DisplayVersion,
            HealthLevel.Good, 0, AppBrand.Name + " " + AppBrand.DisplayVersion + "  ·  " + AppBrand.Credit));

        int score = HealthScore.Calculate(items);
        var snapshot = new ClientHealthSnapshot(DateTime.UtcNow, items, score, HealthScore.BandOf(score));

        lock (_gate)
        {
            _latest = snapshot;
            // v2.5: thinned to one point per HistorySpacing (Latest still updates every sample).
            if (_history.Count == 0 || snapshot.TakenUtc - _lastHistoryUtc >= HistorySpacing - TimeSpan.FromMilliseconds(500))
            {
                _history.Enqueue((snapshot.TakenUtc, score));
                _lastHistoryUtc = snapshot.TakenUtc;
                while (_history.Count > HistoryCapacity) _history.Dequeue();
            }
        }

        try
        {
            Sampled?.Invoke(snapshot);
        }
        catch
        {
            // A listener's problem, not the sample's.
        }

        return snapshot;
    }

    private static void AddSafely(List<HealthItem> items, Func<HealthItem> check)
    {
        try
        {
            items.Add(check());
        }
        catch
        {
            // One unreadable check never breaks the dashboard; it is simply left out.
        }
    }

    private void RefreshSlowChecks(ClientHealthInputs inputs)
    {
        DateTime now = DateTime.UtcNow;
        TimeSpan lifetime = inputs.Background ? BackgroundSlowCheckLifetime : SlowCheckLifetime;
        bool win, theme, isolation;
        lock (_gate)
        {
            win = now - _winAtUtc > lifetime;
            theme = now - _themeAtUtc > lifetime;
            isolation = now - _isolationAtUtc > lifetime;
        }

        if (win && inputs.DataFolder.Length > 0)
        {
            List<WinTweakStatus>? states = null;
            WindowsSystemBackup? backup = null;
            try
            {
                states = WindowsOptimizer.ReadStatus(inputs.DataFolder);
                backup = WindowsOptimizer.LoadBackup(inputs.DataFolder);
            }
            catch
            {
                // Unknown until the next minute.
            }

            lock (_gate)
            {
                _winStatus = states;
                _winBackup = backup;
                _winAtUtc = now;
            }
        }

        if (theme)
        {
            ClientThemeStatus? status = null;
            try
            {
                if (inputs.ThemeSyncEnabled && inputs.Theme != null) status = inputs.Theme.GetStatus();
            }
            catch
            {
                // Unknown.
            }

            lock (_gate)
            {
                _theme = status;
                _themeAtUtc = now;
            }
        }

        if (isolation)
        {
            var health = IsolatedClientManager.GetHealth();
            lock (_gate)
            {
                _isolation = health;
                _isolationAtUtc = now;
            }
        }
    }

    // =====================================================================
    // System health
    // =====================================================================

    private HealthItem PowerPlanItem()
    {
        WinTweakStatus? power;
        lock (_gate) power = _winStatus?.FirstOrDefault(s => s.Id == WinTweak.PowerPlan);

        if (power == null || !power.Available)
        {
            return new HealthItem(HealthCheckId.PowerPlan, HealthSectionId.System, "Current Power Plan", "Unknown",
                HealthLevel.NotApplicable, 15, "powercfg did not report the active plan.");
        }

        string name = power.Now.StartsWith("Now: ", StringComparison.Ordinal) ? power.Now[5..] : power.Now;
        return power.Optimized
            ? new HealthItem(HealthCheckId.PowerPlan, HealthSectionId.System, "Current Power Plan", name, HealthLevel.Good, 15,
                "A performance power plan keeps CPU clocks up.")
            : new HealthItem(HealthCheckId.PowerPlan, HealthSectionId.System, "Current Power Plan", name, HealthLevel.Warning, 15,
                "A power-saving plan lets CPU clocks drop, which can cause frame-time stutter.",
                "Windows Optimization > Optimize Windows for Gaming switches to High / Ultimate Performance.");
    }

    private static HealthItem GameModeItem()
    {
        // Game Mode is on unless AutoGameModeEnabled is 0 (Windows 10 1703 and later).
        object? value = null;
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar");
            value = key?.GetValue("AutoGameModeEnabled");
        }
        catch
        {
            // Treated as the Windows default.
        }

        bool on = value is not int i || i != 0;
        return on
            ? new HealthItem(HealthCheckId.GameMode, HealthSectionId.System, "Game Mode Status", "On", HealthLevel.Good, 5,
                "Windows Game Mode gives the game in front priority and pauses background updates.")
            : new HealthItem(HealthCheckId.GameMode, HealthSectionId.System, "Game Mode Status", "Off", HealthLevel.Warning, 5,
                "Windows Game Mode is switched off.", "Turn it on in Windows Settings > Gaming > Game Mode.");
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryTimerResolution(out uint coarsest, out uint finest, out uint current);

    private static HealthItem TimerItem(bool gameRunning, SoloBoostStatus boost)
    {
        if (NtQueryTimerResolution(out _, out uint finest, out uint current) != 0 || current == 0)
        {
            return new HealthItem(HealthCheckId.TimerResolution, HealthSectionId.System, "Timer Resolution", "Unknown",
                HealthLevel.NotApplicable, 5, "Windows did not report the timer resolution.");
        }

        double ms = current / 10000.0;
        string value = ms.ToString(ms < 10 ? "0.0#" : "0.0", CultureInfo.InvariantCulture) + " ms" + (boost.TimerHeld ? " (1 ms held)" : string.Empty);
        string detail = "Current " + ms.ToString("0.###", CultureInfo.InvariantCulture) + " ms, finest " +
                        (finest / 10000.0).ToString("0.###", CultureInfo.InvariantCulture) + " ms.";

        if (!gameRunning)
        {
            return new HealthItem(HealthCheckId.TimerResolution, HealthSectionId.System, "Timer Resolution", value + " · idle",
                HealthLevel.NotApplicable, 5, detail + " Only matters while a game runs.");
        }

        return ms <= 1.05
            ? new HealthItem(HealthCheckId.TimerResolution, HealthSectionId.System, "Timer Resolution", value, HealthLevel.Good, 5, detail)
            : new HealthItem(HealthCheckId.TimerResolution, HealthSectionId.System, "Timer Resolution", value, HealthLevel.Warning, 5,
                detail + " A coarse timer adds input and frame pacing delay.", "Turn Solo Game Boost on: it holds a 1 ms timer while your game runs.");
    }

    private static HealthItem AvailableRamItem(ResourceSummary r)
    {
        if (r.TotalPhysicalBytes <= 0)
        {
            return new HealthItem(HealthCheckId.AvailableRam, HealthSectionId.System, "Available RAM", "Unknown", HealthLevel.NotApplicable, 15,
                "Windows did not report memory figures.");
        }

        int free = (int)Math.Round(100.0 * r.AvailablePhysicalBytes / r.TotalPhysicalBytes);
        string value = SystemMonitor.FormatBytes(r.AvailablePhysicalBytes) + " (" + free + "% free)";
        HealthLevel level = free >= 25 ? HealthLevel.Good : free >= 10 ? HealthLevel.Warning : HealthLevel.Critical;
        return new HealthItem(HealthCheckId.AvailableRam, HealthSectionId.System, "Available RAM", value, level, 15,
            "Roblox clients use " + SystemMonitor.FormatBytes(r.RobloxBytes) + ".",
            level == HealthLevel.Good ? null : "Close unused programs or alts; Potato Mode lowers each alt's memory use.");
    }

    private static HealthItem TotalRamItem(ResourceSummary r)
    {
        if (r.TotalPhysicalBytes <= 0)
        {
            return new HealthItem(HealthCheckId.TotalRam, HealthSectionId.System, "Total RAM", "Unknown", HealthLevel.NotApplicable, 0, string.Empty);
        }

        double gb = r.TotalPhysicalBytes / (1024.0 * 1024 * 1024);
        HealthLevel level = gb >= 7.5 ? HealthLevel.Good : gb >= 3.5 ? HealthLevel.Warning : HealthLevel.Critical;
        return new HealthItem(HealthCheckId.TotalRam, HealthSectionId.System, "Total RAM", gb.ToString("0.0", CultureInfo.InvariantCulture) + " GB",
            level, 0, "Installed memory (shown only: it is not part of the score).");
    }

    private static HealthItem UptimeItem()
    {
        TimeSpan up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        string value = SessionHistoryManager.FormatUptime(up);
        return up.TotalDays < 7
            ? new HealthItem(HealthCheckId.WindowsUptime, HealthSectionId.System, "Windows Uptime", value, HealthLevel.Good, 5, "Time since Windows started.")
            : new HealthItem(HealthCheckId.WindowsUptime, HealthSectionId.System, "Windows Uptime", value, HealthLevel.Warning, 5,
                "Windows has been running for a week or more.", "Restart Windows to clear leaked memory and finish pending updates.");
    }

    // =====================================================================
    // Process health
    // =====================================================================

    private static int LiveMainPid(IReadOnlyCollection<int> pids)
    {
        foreach (int pid in pids)
        {
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById(pid);
                if (!process.HasExited && RobloxProcessIdentity.IsGameProcessName(process.ProcessName)) return pid;
            }
            catch
            {
                // Gone.
            }
        }

        return 0;
    }

    private static void ReadMainProcess(int pid, out System.Diagnostics.ProcessPriorityClass? priority, out bool? throttlingOff, out bool readable)
    {
        priority = null;
        throttlingOff = null;
        readable = pid > 0 && SoloBoostEngine.TryReadProcessState(pid, out priority, out throttlingOff);
    }

    private static HealthItem RobloxProcessItem(ResourceSummary r) => r.RobloxProcessCount > 0
        ? new HealthItem(HealthCheckId.RobloxProcess, HealthSectionId.Process, "Roblox Process", "Detected · " + r.RobloxProcessCount + " client" + (r.RobloxProcessCount == 1 ? "" : "s"),
            HealthLevel.Good, 0, "Running RobloxPlayerBeta clients.")
        : new HealthItem(HealthCheckId.RobloxProcess, HealthSectionId.Process, "Roblox Process", "Not running", HealthLevel.NotApplicable, 0,
            "No Roblox client is running.");

    private static HealthItem MainClientItem(int mainPid) => mainPid > 0
        ? new HealthItem(HealthCheckId.MainClient, HealthSectionId.Process, "Main Protected Client", "Detected", HealthLevel.Good, 0,
            "Your Main / Solo client is protected: the tuner, Eco-Purge and auto-mute never touch it.")
        : new HealthItem(HealthCheckId.MainClient, HealthSectionId.Process, "Main Protected Client", "None running", HealthLevel.NotApplicable, 0,
            "Launch your Main account (or Solo Home) to see its process health.");

    private static string PriorityName(System.Diagnostics.ProcessPriorityClass p) => p switch
    {
        System.Diagnostics.ProcessPriorityClass.RealTime => "Realtime",
        System.Diagnostics.ProcessPriorityClass.High => "High",
        System.Diagnostics.ProcessPriorityClass.AboveNormal => "Above normal",
        System.Diagnostics.ProcessPriorityClass.Normal => "Normal",
        System.Diagnostics.ProcessPriorityClass.BelowNormal => "Below normal",
        System.Diagnostics.ProcessPriorityClass.Idle => "Idle",
        _ => p.ToString()
    };

    private static HealthItem NotReadItem(HealthCheckId id, string label, int mainPid, int weight) =>
        new(id, HealthSectionId.Process, label,
            mainPid <= 0 ? "No game running" : LiveClientGuard.BackgroundTuneDisabled ? "Not read (check mode)" : "Not readable",
            HealthLevel.NotApplicable, weight, mainPid <= 0
                ? "Shown while your Main client runs."
                : "Not read: automated checks never open a Roblox process, and an elevated client cannot be read.");

    private static HealthItem PriorityItem(int mainPid, bool readable, System.Diagnostics.ProcessPriorityClass? priority, SoloBoostStatus boost)
    {
        if (!readable || priority == null) return NotReadItem(HealthCheckId.ProcessPriority, "Current Process Priority", mainPid, 10);

        System.Diagnostics.ProcessPriorityClass p = priority.Value;
        string name = PriorityName(p);
        if (p is System.Diagnostics.ProcessPriorityClass.High or System.Diagnostics.ProcessPriorityClass.AboveNormal or System.Diagnostics.ProcessPriorityClass.RealTime)
        {
            return new HealthItem(HealthCheckId.ProcessPriority, HealthSectionId.Process, "Current Process Priority", name, HealthLevel.Good, 10,
                "Your Main client gets the CPU first.");
        }

        if (p == System.Diagnostics.ProcessPriorityClass.Normal)
        {
            return new HealthItem(HealthCheckId.ProcessPriority, HealthSectionId.Process, "Current Process Priority", name, HealthLevel.Warning, 10,
                "Your Main client shares the CPU equally with background programs.",
                boost.Enabled ? "Solo Game Boost raises it when it next sees the client." : "Turn Solo Game Boost on for High priority.");
        }

        return new HealthItem(HealthCheckId.ProcessPriority, HealthSectionId.Process, "Current Process Priority", name, HealthLevel.Critical, 10,
            "Your Main client runs below normal priority, so other programs take the CPU first.", "Turn Solo Game Boost on, or reset the priority in Task Manager.");
    }

    private static HealthItem EcoQosItem(int mainPid, bool readable, bool? throttlingOff, SoloBoostStatus boost)
    {
        if (!readable || throttlingOff == null) return NotReadItem(HealthCheckId.EcoQos, "EcoQoS Status", mainPid, 10);

        return throttlingOff.Value
            ? new HealthItem(HealthCheckId.EcoQos, HealthSectionId.Process, "EcoQoS Status", "Off · full speed", HealthLevel.Good, 10,
                "Windows power throttling (EcoQoS) is off for your Main client: it is never parked on efficiency cores.")
            : new HealthItem(HealthCheckId.EcoQos, HealthSectionId.Process, "EcoQoS Status", "Windows managed", HealthLevel.Warning, 10,
                "Windows may throttle the client (EcoQoS) when its window is covered.",
                boost.Enabled ? "Solo Game Boost switches throttling off when it next sees the client." : "Turn Solo Game Boost on to switch power throttling off.");
    }

    private static HealthItem SoloBoostItem(SoloBoostStatus boost)
    {
        if (!boost.Enabled)
        {
            return new HealthItem(HealthCheckId.SoloBoost, HealthSectionId.Process, "Solo Boost Status", "Off", HealthLevel.Warning, 5,
                "Solo Game Boost is off: Windows decides priority and timer resolution.", "Turn Solo Game Boost on (Solo Home or Low Latency & Network).");
        }

        return boost.Active
            ? new HealthItem(HealthCheckId.SoloBoost, HealthSectionId.Process, "Solo Boost Status",
                "Active · " + boost.BoostedClients + " client" + (boost.BoostedClients == 1 ? "" : "s"), HealthLevel.Good, 5, boost.Note)
            : new HealthItem(HealthCheckId.SoloBoost, HealthSectionId.Process, "Solo Boost Status", "Ready", HealthLevel.Good, 5,
                "Applied automatically when your Solo game starts.");
    }

    // =====================================================================
    // Network health
    // =====================================================================

    /// <summary>Well-known public resolvers (LatencyOptimizer's list plus their secondary addresses).</summary>
    private static readonly IReadOnlyList<(string Name, string Address)> KnownResolvers =
        LatencyOptimizer.PublicResolvers.Concat(new[]
        {
            ("Cloudflare", "1.0.0.1"),
            ("Google", "8.8.4.4"),
            ("Quad9", "149.112.112.112"),
            ("OpenDNS", "208.67.222.222"),
            ("OpenDNS", "208.67.220.220")
        }).ToList();

    private static bool IsPrivate(IPAddress address)
    {
        byte[] b = address.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127));
    }

    /// <summary>The resolver by provider name only: addresses are never shown.</summary>
    /// <summary>The connected adapter with a default gateway (null when offline or unreadable).</summary>
    private static NetworkInterface? ReadActiveAdapter()
    {
        try
        {
            return LatencyOptimizer.ActiveAdapter();
        }
        catch
        {
            return null;
        }
    }

    private static HealthItem DnsItem(NetworkInterface? adapter)
    {
        string? server = null;
        try
        {
            server = adapter?.GetIPProperties().DnsAddresses
                .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))?.ToString();
        }
        catch
        {
            // Unreadable: reported as not found.
        }

        if (server == null || !IPAddress.TryParse(server, out IPAddress? address))
        {
            return new HealthItem(HealthCheckId.DnsProfile, HealthSectionId.Network, "Active DNS Profile", "Not found", HealthLevel.NotApplicable, 0,
                "No IPv4 DNS server on the active adapter.");
        }

        (string Name, string Address) known = KnownResolvers.FirstOrDefault(r => r.Address == server);
        if (known.Name != null)
        {
            return new HealthItem(HealthCheckId.DnsProfile, HealthSectionId.Network, "Active DNS Profile", known.Name + " (public)", HealthLevel.Good, 0,
                "A fast public resolver. Compare resolvers on Low Latency & Network.");
        }

        return new HealthItem(HealthCheckId.DnsProfile, HealthSectionId.Network, "Active DNS Profile",
            IsPrivate(address) ? "Automatic (router / ISP)" : "Custom resolver", HealthLevel.NotApplicable, 0,
            "Run the DNS benchmark on Low Latency & Network to see whether a public resolver is faster.");
    }

    private static HealthItem PingItem(ClientHealthInputs inputs)
    {
        if (!inputs.InGame)
        {
            return new HealthItem(HealthCheckId.Ping, HealthSectionId.Network, "Current Ping", "No game session", HealthLevel.NotApplicable, 10,
                "Measured while you are in a game.");
        }

        if (inputs.PingMs is not int ms)
        {
            return new HealthItem(HealthCheckId.Ping, HealthSectionId.Network, "Current Ping", "Measuring…", HealthLevel.NotApplicable, 10,
                "Waiting for a live reading (the server may filter it).");
        }

        string value = ms + " ms" + (inputs.PingSource.Length > 0 ? " (" + inputs.PingSource + ")" : string.Empty);
        HealthLevel level = ms < 60 ? HealthLevel.Good : ms < 130 ? HealthLevel.Warning : HealthLevel.Critical;
        return new HealthItem(HealthCheckId.Ping, HealthSectionId.Network, "Current Ping", value, level, 10,
            "Round trip to the game server.", level == HealthLevel.Good ? null : "Use a cable, close downloads, or hop to a closer server.");
    }

    private static HealthItem NetworkItem(NetworkInterface? adapter)
    {
        if (adapter == null)
        {
            return new HealthItem(HealthCheckId.NetworkConnection, HealthSectionId.Network, "Network Connection", "Offline", HealthLevel.Critical, 10,
                "No connected adapter with a default gateway.", "Check your cable or Wi-Fi connection.");
        }

        bool wifi = adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
        string speed = adapter.Speed <= 0 ? string.Empty
            : adapter.Speed >= 1_000_000_000 ? " · " + (adapter.Speed / 1_000_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + " Gbps"
            : " · " + adapter.Speed / 1_000_000 + " Mbps";

        return wifi
            ? new HealthItem(HealthCheckId.NetworkConnection, HealthSectionId.Network, "Network Connection", "Wi-Fi" + speed, HealthLevel.Warning, 10,
                "Connected over Wi-Fi, which adds jitter.", "A network cable gives the steadiest ping.")
            : new HealthItem(HealthCheckId.NetworkConnection, HealthSectionId.Network, "Network Connection", "Wired" + speed, HealthLevel.Good, 10,
                "Connected by cable.");
    }

    // =====================================================================
    // YTZStrap status
    // =====================================================================

    private static HealthItem ProfileItem(ClientHealthInputs inputs)
    {
        string profile = inputs.ActiveProfile.Length > 0 ? inputs.ActiveProfile : "Default";
        string value = inputs.ActivePreset != null ? inputs.ActivePreset + " · " + profile : profile;
        return new HealthItem(HealthCheckId.ActiveProfile, HealthSectionId.YtzStrap, "Active Profile", value, HealthLevel.Good, 0,
            "FastFlag profile " + profile + (inputs.ActivePreset != null ? ", preset " + inputs.ActivePreset : ", no preset applied") + ".");
    }

    private HealthItem ThemeItem(ClientHealthInputs inputs)
    {
        if (!inputs.ThemeSyncEnabled)
        {
            return new HealthItem(HealthCheckId.ThemeSync, HealthSectionId.YtzStrap, "Theme Sync Status", "Off", HealthLevel.NotApplicable, 5,
                "Roblox UI color sync is switched off (Appearance).");
        }

        ClientThemeStatus? status;
        lock (_gate) status = _theme;

        if (status == null || status.VersionHash == null)
        {
            return new HealthItem(HealthCheckId.ThemeSync, HealthSectionId.YtzStrap, "Theme Sync Status", "Waiting for Roblox", HealthLevel.NotApplicable, 5,
                "Applied when Roblox is installed and launched.");
        }

        if (status.ForeignTint)
        {
            return new HealthItem(HealthCheckId.ThemeSync, HealthSectionId.YtzStrap, "Theme Sync Status", "Tinted by another copy", HealthLevel.Critical, 5,
                ClientThemeSyncManager.ForeignTintNote, "Appearance > Adopt / Reset Old Backup.");
        }

        if (!status.Applied || !status.MatchesCurrentDesign || !status.InPlace)
        {
            return new HealthItem(HealthCheckId.ThemeSync, HealthSectionId.YtzStrap, "Theme Sync Status", "Updates at next launch", HealthLevel.Warning, 5,
                "Your color is applied the next time Roblox starts.", "Launch Roblox once, or use Apply Now on the Appearance page.");
        }

        return new HealthItem(HealthCheckId.ThemeSync, HealthSectionId.YtzStrap, "Theme Sync Status", "Synced · " + (status.DesignName ?? "Custom"),
            HealthLevel.Good, 5, status.TintedFiles + " UI textures carry your color.");
    }

    private HealthItem IsolationItem()
    {
        (IsolatedClientManager.IsolationState State, string Text, DateTime? SyncedUtc)? health;
        lock (_gate) health = _isolation;

        if (health == null)
        {
            return new HealthItem(HealthCheckId.Isolation, HealthSectionId.YtzStrap, "Isolation Manager", "Checking…", HealthLevel.NotApplicable, 10, string.Empty);
        }

        return health.Value.State switch
        {
            IsolatedClientManager.IsolationState.Synced => new HealthItem(HealthCheckId.Isolation, HealthSectionId.YtzStrap, "Isolation Manager",
                "Synced " + health.Value.SyncedUtc!.Value.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture), HealthLevel.Good, 10,
                "The isolated client is up to date; stock Roblox stays vanilla."),
            IsolatedClientManager.IsolationState.NotBuilt => new HealthItem(HealthCheckId.Isolation, HealthSectionId.YtzStrap, "Isolation Manager",
                "Built at next launch", HealthLevel.Warning, 10, "The isolated client for this Roblox version is not built yet.",
                "Launch Roblox once from " + AppBrand.Name + "."),
            IsolatedClientManager.IsolationState.RobloxMissing => new HealthItem(HealthCheckId.Isolation, HealthSectionId.YtzStrap, "Isolation Manager",
                "Roblox not installed", HealthLevel.Critical, 10, "Roblox was not found on this PC.", "Install Roblox from roblox.com."),
            _ => new HealthItem(HealthCheckId.Isolation, HealthSectionId.YtzStrap, "Isolation Manager", "Unknown", HealthLevel.NotApplicable, 10,
                "The isolated client's state could not be read.")
        };
    }

    private HealthItem OptimizationItem()
    {
        List<WinTweakStatus>? states;
        WindowsSystemBackup? backup;
        lock (_gate)
        {
            states = _winStatus;
            backup = _winBackup;
        }

        if (states == null)
        {
            return new HealthItem(HealthCheckId.LastOptimization, HealthSectionId.YtzStrap, "Last Optimization", "Checking…", HealthLevel.NotApplicable, 10, string.Empty);
        }

        int optimized = states.Count(s => s.Optimized);
        DateTime? when = backup?.Applied == true ? backup.LastAppliedUtc ?? backup.CreatedUtc : null;
        string whenText = when.HasValue ? when.Value.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture) : "Never";
        string value = whenText + " · " + optimized + "/" + states.Count + " active";

        HealthLevel level = optimized == states.Count ? HealthLevel.Good : HealthLevel.Warning;
        return new HealthItem(HealthCheckId.LastOptimization, HealthSectionId.YtzStrap, "Last Optimization", value, level, 10,
            optimized + " of " + states.Count + " Windows optimizations are active.",
            level == HealthLevel.Good ? null : "Windows Optimization > Optimize Windows for Gaming (Admin).");
    }
}
