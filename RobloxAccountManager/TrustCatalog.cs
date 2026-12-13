// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Text;
using System.Text.RegularExpressions;

namespace RobloxAccountManager;

/// <summary>v3.0: a host YTZStrap may contact, what for, what is sent and what turns it off.</summary>
public sealed record DocumentedHost(
    string Pattern,
    string Owner,
    string Feature,
    string Purpose,
    string Sent,
    string TurnOff,
    bool OffInPrivacyMode)
{
    public bool IsRoblox => Owner == TrustCatalog.OwnerRoblox;
}

/// <summary>v3.0: a file or folder YTZStrap keeps, where, why and how it is protected.</summary>
public sealed record DocumentedFile(
    string Pattern,
    string Location,
    string Kind,
    string Purpose,
    string Protection,
    bool Sensitive)
{
    public const string StrapData = "StrapData";
    public const string ProgramFolder = "Program folder";
}

/// <summary>v3.0: something YTZStrap reads on this PC (never uploaded).</summary>
public sealed record DocumentedRead(string Key, string Category, string What, string Why, string Feature, string When);

/// <summary>v3.0: a setting that changes what leaves this PC or what is changed on it.</summary>
public sealed record DocumentedSetting(string Name, string Where, string Effect, string Default, bool Network);

/// <summary>v3.0: a documentation gap found by TrustCatalog.Validate (the Security Audit fails on one).</summary>
public sealed record CatalogGap(string Kind, string Name, string Detail);

/// <summary>
/// v3.0 Code-Driven Transparency (idea #14). The single, living list of every host YTZStrap may
/// contact, every file it stores, everything it reads and every setting that changes what leaves
/// the PC. The Privacy &amp; Security and Transparency pages, the Network Activity Viewer ("unexpected
/// host"), the Data Access Viewer, the Security Audit and the Transparency Report are all built from
/// these lists, so the documentation cannot drift from the behavior: a host or file that is not
/// listed here is flagged as undocumented and the Security Audit fails.
/// </summary>
public static class TrustCatalog
{
    public const string OwnerRoblox = "Roblox";
    public const string OwnerGitHub = "GitHub";
    public const string OwnerIpInfo = "ipinfo.io";
    public const string OwnerDiscord = "Discord";

    // Feature names (the Network Activity Viewer groups by these).
    public const string FeatureLaunch = "Launch";
    public const string FeatureAccounts = "Accounts";
    public const string FeatureServers = "Servers & Sessions";
    public const string FeatureRegion = "Server Region";
    public const string FeatureUpdates = "Updates";
    public const string FeatureWebhooks = "Discord Webhooks";
    public const string FeatureDns = "DNS Benchmark";
    public const string OwnerDns = "DNS resolver";

    public static readonly IReadOnlyList<DocumentedHost> Hosts = new DocumentedHost[]
    {
        new("auth.roblox.com", OwnerRoblox, FeatureLaunch, "One-time login ticket for each launch you start", "Your account cookie (to roblox.com only)", "Always on: needed to launch", false),
        new("www.roblox.com", OwnerRoblox, FeatureLaunch, "Place launcher, sign-in check and security token", "Your account cookie (to roblox.com only)", "Always on: needed to launch", false),
        new("gamejoin.roblox.com", OwnerRoblox, FeatureServers, "Server join details (JobId joins, server address)", "Your account cookie, the place and server id", "Used only when you join a server", false),
        new("users.roblox.com", OwnerRoblox, FeatureAccounts, "Account name and id, player lookups", "Your account cookie, or a user name you typed", "Used when an account is added or checked", false),
        new("presence.roblox.com", OwnerRoblox, FeatureAccounts, "Whether a friend is in a game (Join Player)", "Your account cookie and the friend's user id", "Used only by Join Player", false),
        new("economy.roblox.com", OwnerRoblox, FeatureAccounts, "Robux balance on the account card", "Your account cookie", "Used when account details refresh", false),
        new("premiumfeatures.roblox.com", OwnerRoblox, FeatureAccounts, "Premium membership on the account card", "Your account cookie", "Used when account details refresh", false),
        new("thumbnails.roblox.com", OwnerRoblox, FeatureAccounts, "Avatar and game pictures", "User or place ids", "Used when pictures are shown", false),
        new("*.rbxcdn.com", OwnerRoblox, FeatureAccounts, "Roblox's picture CDN (avatars, game icons)", "Nothing but the picture address", "Used when pictures are shown", false),
        new("games.roblox.com", OwnerRoblox, FeatureServers, "Game names and the Server Browser list", "Place ids", "Used by Servers and the session list", false),
        new("apis.roblox.com", OwnerRoblox, FeatureServers, "Share links and universe ids", "The share link code or place id", "Used when you paste a share link", false),
        new("api.github.com", OwnerGitHub, FeatureUpdates, "Is there a newer YTZStrap release?", "Nothing personal (a standard web request)", "About > Updates: Check on startup", true),
        new("github.com", OwnerGitHub, FeatureUpdates, "Release download (only after Update Now)", "Nothing personal", "Only when you press Update Now", false),
        new("*.githubusercontent.com", OwnerGitHub, FeatureUpdates, "GitHub's download server for the release file", "Nothing personal", "Only when you press Update Now", false),
        new("ipinfo.io", OwnerIpInfo, FeatureRegion, "City and country of an unknown game server", "The game server's IP address (your own IP is seen as with any request)", "Sessions & Discord: Online region lookup", true),
        new("discord.com", OwnerDiscord, FeatureWebhooks, "Webhook alerts to your own Discord channel", "The alert text (scrubbed of cookies and tokens)", "Sessions & Discord: Webhook alerts", true),
        new("discordapp.com", OwnerDiscord, FeatureWebhooks, "Older Discord webhook address", "The alert text (scrubbed of cookies and tokens)", "Sessions & Discord: Webhook alerts", true),
        new("your current dns", OwnerDns, FeatureDns, "DNS Benchmark: the resolver Windows already uses", "A standard lookup of www / apis / gamejoin.roblox.com", "Only when you press DNS Benchmark", false),
        new("cloudflare dns", OwnerDns, FeatureDns, "DNS Benchmark: Cloudflare 1.1.1.1", "A standard lookup of www / apis / gamejoin.roblox.com", "Only when you press DNS Benchmark (skipped in Privacy Mode)", true),
        new("google dns", OwnerDns, FeatureDns, "DNS Benchmark: Google 8.8.8.8", "A standard lookup of www / apis / gamejoin.roblox.com", "Only when you press DNS Benchmark (skipped in Privacy Mode)", true),
        new("quad9 dns", OwnerDns, FeatureDns, "DNS Benchmark: Quad9 9.9.9.9", "A standard lookup of www / apis / gamejoin.roblox.com", "Only when you press DNS Benchmark (skipped in Privacy Mode)", true)
    };

    public static readonly IReadOnlyList<DocumentedFile> Files = new DocumentedFile[]
    {
        // Program folder.
        new("accounts.json", DocumentedFile.ProgramFolder, "Accounts", "Saved accounts: alias, group and the encrypted cookie", "DPAPI per cookie (optional AES-256-GCM password lock)", true),
        new("settings.json", DocumentedFile.ProgramFolder, "Settings", "Main settings (launch delay, tray, webhook URL)", "Plain JSON (no cookies)", false),
        new("games.json", DocumentedFile.ProgramFolder, "Settings", "Saved games and private server links", "Plain JSON", false),
        new("players.json", DocumentedFile.ProgramFolder, "Settings", "Saved players for Join Player", "Plain JSON (user names and ids)", false),
        new("stats.json", DocumentedFile.ProgramFolder, "History", "Lifetime farmed time per account", "Plain JSON (aliases and totals)", false),
        new("Backups", DocumentedFile.ProgramFolder, "Backups", "Daily encrypted account backups (the newest 5)", "AES-256-GCM, key protected with DPAPI", true),
        new(InstallManager.PortableMarkerFileName, DocumentedFile.ProgramFolder, "Settings", "Marks a portable copy", "Empty marker file", false),

        // StrapData: settings.
        new(StrapSettings.FileName, DocumentedFile.StrapData, "Settings", "YTZStrap settings (launch method, modes, privacy)", "Plain JSON (no cookies)", false),
        new(FlagWatchdogEngine.ProfilesFileName, DocumentedFile.StrapData, "Settings", "FastFlag profiles", "Plain JSON", false),
        new(GameProfileManager.FileName, DocumentedFile.StrapData, "Settings", "Per-Game Profiles", "Plain JSON", false),
        new(SquadRoutineManager.FileName, DocumentedFile.StrapData, "Settings", "Squad Routines", "Plain JSON", false),
        new(FavoritesManager.FileName, DocumentedFile.StrapData, "Settings", "Favorite servers", "Plain JSON", false),
        new(ServerRegionResolver.TableFileName, DocumentedFile.StrapData, "Cache", "Datacenter region table (/24 prefix to city)", "Plain JSON (server prefixes, never your IP)", false),
        new(GameInfoCache.CacheFileName, DocumentedFile.StrapData, "Cache", "Game names and icons cache", "Plain JSON", false),
        new(ServerAgeTracker.FileName, DocumentedFile.StrapData, "Cache", "When servers were first seen (server age)", "Plain JSON", false),
        new(IsolatedClientManager.StateFileName, DocumentedFile.StrapData, "Settings", "State of YTZStrap's own client copy", "Plain JSON (version only)", false),
        new("main_pids.json", DocumentedFile.StrapData, "Session", "Protected Main client ids (Solo Strap)", "Plain JSON (process ids only)", false),
        new(AccountStatusManager.FileName, DocumentedFile.StrapData, "Accounts", "Account status snapshot (name, Premium, Robux)", "Plain JSON (no cookies)", false),

        // StrapData: history.
        new(SessionHistoryManager.FileName, DocumentedFile.StrapData, "History", "Session starts, disconnects and rejoins", "Plain JSON (aliases and game names)", false),
        new(LaunchHistoryStore.FileName, DocumentedFile.StrapData, "History", "Launch History: method, result and timings", "Plain JSON lines (aliases and places, no cookies)", false),
        new(NetworkActivityLog.FilePattern, DocumentedFile.StrapData, "History", "Network Activity: host, method, status, size (no contents)", "Plain JSON lines (never headers, cookies or bodies)", false),
        new(DataAccessLog.FileName, DocumentedFile.StrapData, "History", "When each kind of data was last read", "Plain JSON (categories and times)", false),
        new(RepairHistoryManager.FileName, DocumentedFile.StrapData, "History", "Repairs that were run", "Plain JSON", false),
        new(HealthSnapshotStore.FolderName, DocumentedFile.StrapData, "History", "Health and performance snapshots", "Plain JSON (no names, paths or addresses)", false),

        // StrapData: changes and backups.
        new(WindowsOptimizer.BackupFileName, DocumentedFile.StrapData, "Backups", "Original value of every Windows setting changed", "Plain JSON (paths as %LOCALAPPDATA% tokens)", false),
        new("windows_system_backup.v*.json", DocumentedFile.StrapData, "Backups", "An older Windows backup kept after migration", "Plain JSON", false),
        new("windows_system_stock.json", DocumentedFile.StrapData, "Backups", "Windows' stock values (Restore Windows Defaults)", "Plain JSON", false),
        new("windows_optimizer_result.txt", DocumentedFile.StrapData, "Logs", "Result of the last elevated apply / restore", "Plain text", false),
        new(StrapConfigBackup.SafetyFolderName, DocumentedFile.StrapData, "Backups", "Config backup made before an import", "Zip of settings (no cookies)", false),
        new(AssetModManager.BackupFolderName, DocumentedFile.StrapData, "Backups", "Vanilla copies of every Roblox file a mod replaced", "Plain files (SHA-256 verified)", false),
        new(UpdateManagerStagingName, DocumentedFile.ProgramFolder, "Updates", "A downloaded update waiting to install", "SHA-256 checked before use", false),

        // StrapData: content.
        new(AssetModManager.ModsFolderName, DocumentedFile.StrapData, "Mods", "Your content mods", "Plain files", false),
        new(AssetModManager.PotatoFolderName, DocumentedFile.StrapData, "Mods", "Potato Mode texture replacements", "Plain files", false),
        new(AssetModManager.SlotsFolderName, DocumentedFile.StrapData, "Mods", "Cursor and sound slots", "Plain files", false),
        new(FlagPackManager.FolderName, DocumentedFile.StrapData, "Mods", "FastFlag packs", "Plain JSON", false),
        new(LoadingScreenManager.FolderName, DocumentedFile.StrapData, "Mods", "Custom loading screen and splash", "Plain files", false),
        new(SkyboxManager.PacksFolderName, DocumentedFile.StrapData, "Mods", "Imported skybox packs", "Plain files", false),
        new(FontModManager.FolderName, DocumentedFile.StrapData, "Mods", "Font mods", "Plain files", false),
        new(CrosshairDesigner.FolderName, DocumentedFile.StrapData, "Mods", "Crosshair design", "Plain JSON", false),
        new(IsolatedClientManager.ClientFolderName, DocumentedFile.ProgramFolder, "Client", "YTZStrap's own copy of the Roblox client (%LOCALAPPDATA%\\YTZStrap)", "Stock Roblox files plus your mods", false),
        new(FlagWatchdogEngine.ClientSettingsFolderName, DocumentedFile.StrapData, "Mods", "FastFlag settings written to the client", "Plain JSON", false),
        new("Reports", DocumentedFile.StrapData, "Reports", "Scheduled Maintenance and Transparency reports", "Plain text, Markdown and HTML (scrubbed)", false),

        // StrapData: logs.
        new("bootstrap.log", DocumentedFile.StrapData, "Logs", "Browser launch log of the bootstrapper", "Plain text (no tickets)", false),
        new("crash.log", DocumentedFile.StrapData, "Logs", "Errors, if any (scrubbed of names and paths)", "Plain text", false),
        new("logs", DocumentedFile.StrapData, "Logs", "Logs folder", "Plain text", false),
        new("cache", DocumentedFile.StrapData, "Cache", "Cache folder", "Rebuilt when needed", false)
    };

    // Temp, damaged or rotated copies of documented files (never undocumented on their own).
    private static readonly string[] SideFileSuffixes = { ".tmp", ".bad", ".damaged", ".bak", ".old", ".lock" };

    // UpdateManager keeps its staging folder name private; the same literal is used there.
    private const string UpdateManagerStagingName = "Updates";

    public static readonly IReadOnlyList<DocumentedRead> Reads = new DocumentedRead[]
    {
        new("roblox-install", "Roblox", "Roblox's install folder (version, RobloxPlayerBeta.exe)", "Find and start the client; build YTZStrap's client copy", "Launch", "Each launch"),
        new("roblox-logs", "Roblox", "Roblox's log files (server, ping, disconnects)", "Live session, server region, Auto-Rejoin and watchdogs", "Sessions", "While a client runs"),
        new("processes", "Roblox", "Running process names (RobloxPlayerBeta and other identities)", "Detect clients for tuning, health and sessions; never memory", "Process Tuner", "Every few seconds"),
        new("reg-handler", "Registry", "roblox-player: protocol handler (HKCU / HKLM)", "Browser links, handler integrity check", "Bootstrapper", "On start and on audit"),
        new("reg-windows", "Registry", "Windows settings YTZStrap can tune (Game Mode, power, network)", "Show state, back up, apply on request", "Windows & Gaming", "When the page opens"),
        new("reg-graphics", "Registry", "Graphics preference for Roblox (DirectX user GPU preferences)", "Graphics Assignment and its validation", "Graphics", "When the page opens"),
        new("gpu-info", "GPU information", "GPU names, driver version and dedicated memory (Windows)", "GPU detection and hardware recommendations", "Insights", "When the page opens"),
        new("gpu-counters", "GPU information", "GPU engine counters (Windows performance counters)", "Which GPU Roblox renders on; GPU limiter", "Intelligence", "While a page samples"),
        new("counters", "Diagnostics", "CPU, memory, disk and network counters (Windows)", "Health Score, limiter detection, FPS diagnostics", "Health", "While a page samples"),
        new("ping", "Diagnostics", "Ping to the game server (ICMP / TCP connect)", "Latency and connection quality", "Latency", "While a client runs"),
        new("own-logs", "Logs", "YTZStrap's own logs (bootstrap.log, crash.log)", "Troubleshooting; scrubbed before any export", "Diagnostics", "On export"),
        new("tools", "Logs", "Third-party tool process names (FPS counters, overlays)", "Launch compatibility advice; nothing is opened", "Compatibility", "When the page opens")
    };

    public static readonly IReadOnlyList<DocumentedSetting> Settings = new DocumentedSetting[]
    {
        new("Online region lookup", "Sessions & Discord", "Sends a game server's IP to ipinfo.io", "On", true),
        new("Discord Rich Presence", "Sessions & Discord", "Shows your game in Discord (local Discord app only)", "Off", false),
        new("Discord webhook alerts", "Sessions & Discord", "Posts alerts to your own webhook URL", "Off", true),
        new("Check for updates on startup", "About > Updates & Install", "Asks api.github.com for the latest release", "On", true),
        new("Browser links (roblox-player:)", "Appearance", "Registers YTZStrap as the Roblox link handler (restorable)", "Off", false),
        new("Windows Optimization", "Windows & Gaming", "Changes documented Windows settings (backed up first)", "Off", false),
        new("Graphics preference", "Windows & Gaming > Graphics", "Sets Roblox's GPU preference (backed up first)", "Not set", false),
        new("Privacy Mode", "Security & Transparency", "Turns off every optional contact and hides names on screen", "Off", false)
    };

    // =====================================================================
    // Lookups
    // =====================================================================

    /// <summary>The documented host for a host name, or null (an unexpected host).</summary>
    public static DocumentedHost? FindHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return null;
        string h = host.Trim().TrimEnd('.').ToLowerInvariant();
        DocumentedHost? exact = Hosts.FirstOrDefault(d => d.Pattern == h);
        if (exact != null) return exact;
        return Hosts.FirstOrDefault(d => d.Pattern.StartsWith("*.", StringComparison.Ordinal) && h.EndsWith(d.Pattern[1..], StringComparison.Ordinal));
    }

    public static bool IsDocumentedHost(string? host) => FindHost(host) != null;

    /// <summary>The documented file for a top-level name in StrapData or the program folder, or null.</summary>
    public static DocumentedFile? FindFile(string name, string location)
    {
        string n = name;
        foreach (string suffix in SideFileSuffixes)
        {
            if (n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) n = n[..^suffix.Length];
        }

        return Files.FirstOrDefault(f => f.Location == location && Matches(f.Pattern, n));
    }

    private static bool Matches(string pattern, string name)
    {
        if (!pattern.Contains('*')) return string.Equals(pattern, name, StringComparison.OrdinalIgnoreCase);
        string regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$";
        return Regex.IsMatch(name, regex, RegexOptions.IgnoreCase);
    }

    // =====================================================================
    // Validation (the Security Audit's "Documented host compliance")
    // =====================================================================

    /// <summary>
    /// Every documentation gap: hosts seen in Network Activity that are not documented, and
    /// top-level files or folders in StrapData / the program folder that are not documented.
    /// Read-only. An empty list means the pages describe everything YTZStrap really does.
    /// </summary>
    public static IReadOnlyList<CatalogGap> Validate(IEnumerable<string> hostsSeen, string strapDataFolder, string programFolder)
    {
        var gaps = new List<CatalogGap>();
        foreach (string host in hostsSeen.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!IsDocumentedHost(host)) gaps.Add(new CatalogGap("Host", host, "Contacted, but not on the documented host list"));
        }

        foreach ((string name, bool folder) in TopLevelEntries(strapDataFolder))
        {
            if (FindFile(name, DocumentedFile.StrapData) == null) gaps.Add(new CatalogGap(folder ? "Folder" : "File", "StrapData\\" + name, "Stored, but not documented"));
        }

        // The program folder holds the exe and runtime files too: only data files are checked.
        foreach ((string name, bool folder) in TopLevelEntries(programFolder))
        {
            bool data = folder ? string.Equals(name, StorageManager.DailyBackupFolderName, StringComparison.OrdinalIgnoreCase)
                : name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !IsRuntimeFile(name);
            if (data && FindFile(name, DocumentedFile.ProgramFolder) == null) gaps.Add(new CatalogGap("File", name, "Stored next to the exe, but not documented"));
        }

        // Internal consistency: every catalog entry has its explanations.
        foreach (DocumentedHost h in Hosts.Where(h => h.Purpose.Length == 0 || h.Sent.Length == 0 || h.TurnOff.Length == 0))
        {
            gaps.Add(new CatalogGap("Host", h.Pattern, "Documented without purpose, data sent or how to turn it off"));
        }

        foreach (DocumentedFile f in Files.Where(f => f.Purpose.Length == 0 || f.Protection.Length == 0))
        {
            gaps.Add(new CatalogGap("File", f.Pattern, "Documented without purpose or protection"));
        }

        return gaps;
    }

    private static bool IsRuntimeFile(string name) =>
        name.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".runtimeconfig.dev.json", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<(string Name, bool Folder)> TopLevelEntries(string folder)
    {
        var list = new List<(string, bool)>();
        try
        {
            if (!Directory.Exists(folder)) return list;
            list.AddRange(Directory.GetDirectories(folder).Select(d => (Path.GetFileName(d), true)));
            list.AddRange(Directory.GetFiles(folder).Select(f => (Path.GetFileName(f), false)));
        }
        catch
        {
            // Not readable: nothing to check.
        }

        return list;
    }

    // =====================================================================
    // Generated page text (Privacy & Security, Transparency)
    // =====================================================================

    /// <summary>"11 Roblox hosts, 3 GitHub hosts, ipinfo.io (optional), Discord (optional)".</summary>
    public static string HostSummary()
    {
        IEnumerable<string> parts = Hosts.GroupBy(h => h.Owner).Select(g =>
            g.Key == OwnerRoblox || g.Key == OwnerGitHub
                ? g.Count() + " " + g.Key + " host" + (g.Count() == 1 ? "" : "s")
                : g.Key + " (optional)");
        return string.Join(", ", parts);
    }

    public static int EncryptedFileCount => Files.Count(f => f.Sensitive);

    /// <summary>The Transparency page's cards, built from the catalogs and LaunchMethods.</summary>
    public static (string Title, string Subtitle, string[] Lines)[] TransparencyCards()
    {
        string[] methods = LaunchMethods.All.Select(m => LaunchMethods.DisplayName(m) + ": " + ShortSummary(m)).Take(3).ToArray();
        return new[]
        {
            ("Launch Methods", LaunchMethods.All.Count + " ways to start Roblox; you choose (Appearance)",
                methods.Append("No method injects, patches or reads Roblox's memory").ToArray()),
            ("Hosts Contacted", Hosts.Count + " documented hosts, generated from the code's list", new[]
            {
                Hosts.Count(h => h.IsRoblox) + " Roblox hosts: launch, accounts, servers and pictures",
                Hosts.Count(h => h.Owner == OwnerGitHub) + " GitHub hosts: update check and download only",
                "ipinfo.io and Discord only when you turn them on",
                "Any other host is flagged in Network Activity"
            }),
            ("Files Stored", Files.Count + " documented files and folders", new[]
            {
                Files.Count(f => f.Location == DocumentedFile.StrapData) + " in StrapData, " + Files.Count(f => f.Location == DocumentedFile.ProgramFolder) + " next to the exe",
                EncryptedFileCount + " hold secrets: all encrypted (DPAPI / AES-GCM)",
                "Histories hold aliases and places, never cookies",
                "See each one in Security & Transparency > Data"
            }),
            ("Data Read", Reads.Count + " kinds of data, each with its reason", new[]
            {
                Reads.Count(r => r.Category == "Roblox") + " Roblox sources: install, logs, process names",
                Reads.Count(r => r.Category == "Registry") + " registry areas: handler, Windows, graphics",
                Reads.Count(r => r.Category is "GPU information" or "Diagnostics") + " Windows counters and GPU facts",
                "Read on this PC only; nothing is uploaded"
            }),
            ("Changes & Restore", "Every change is backed up and listed", new[]
            {
                "Windows values are saved before any change",
                "The Change Ledger lists each change with Restore",
                "Preview Uninstall shows what will be put back",
                "Older backups migrate forward; originals are kept"
            }),
            ("Reports & Audit", "Readable without " + AppBrand.Name, new[]
            {
                "Transparency Report: Markdown and HTML, scrubbed",
                "Security Audit: " + SecurityAudit.CheckNames.Count + " checks with fixes",
                "Diagnostic packages: no names, paths or addresses",
                "Nothing is sent: reports are saved where you choose"
            })
        };
    }

    private static string ShortSummary(string method) => LaunchMethods.Parse(method) switch
    {
        LaunchMethods.Enhanced => AppBrand.Name + "'s client copy, stock Roblox untouched",
        LaunchMethods.PlayerBeta => "the stock client, started directly",
        _ => "the same login link, given to Roblox's launcher"
    };

    /// <summary>The catalogs as text (Transparency Report and the Data Access export).</summary>
    public static string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("DOCUMENTED HOSTS");
        foreach (DocumentedHost h in Hosts) sb.AppendLine("  " + h.Pattern.PadRight(28) + h.Feature + " Â· " + h.Purpose + " Â· sent: " + h.Sent + " Â· " + h.TurnOff);
        sb.AppendLine("DOCUMENTED FILES");
        foreach (DocumentedFile f in Files) sb.AppendLine("  " + (f.Location == DocumentedFile.StrapData ? "StrapData\\" : "") + f.Pattern + " Â· " + f.Purpose + " Â· " + f.Protection);
        sb.AppendLine("DATA READ");
        foreach (DocumentedRead r in Reads) sb.AppendLine("  [" + r.Category + "] " + r.What + " Â· why: " + r.Why + " Â· when: " + r.When);
        sb.AppendLine("SETTINGS THAT CHANGE WHAT LEAVES THIS PC OR IS CHANGED ON IT");
        foreach (DocumentedSetting s in Settings) sb.AppendLine("  " + s.Name + " (" + s.Where + ", default " + s.Default + "): " + s.Effect);
        return sb.ToString();
    }
}
