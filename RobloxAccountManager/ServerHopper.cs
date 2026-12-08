// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>v1.4: a server picked by the hopper, with why it was picked.</summary>
public sealed record HopPick(PublicServerInfo Server, string Why, string? Region = null);

/// <summary>v1.4: a region the sniper can look for.</summary>
public sealed record SnipeRegion(string Name, Func<RegionInfo, bool> Matches);

/// <summary>
/// v1.6: Smart Server Sniper filters (Solo Home and the Server Browser): a player-count range,
/// a preferred region ("Any" = no address probing) and whether servers visited in the last 24 hours
/// are skipped. Saved in strap_settings.json.
/// </summary>
public sealed record SniperFilters(int MinPlayers, int MaxPlayers, string Region, bool ExcludeVisited)
{
    public const string AnyRegion = "Any";

    /// <summary>The prompt's region names, mapped to the sniper's region tests.</summary>
    public static readonly IReadOnlyList<(string Name, string SnipeName)> RegionChoices = new[]
    {
        (AnyRegion, string.Empty),
        ("Oceania / AU (Sydney)", "Oceania (AU / Sydney)"),
        ("Asia", "Asia (SG / Tokyo / HK)"),
        ("US", "US (any)"),
        ("EU", "Europe (EU)"),
        ("South America", "South America")
    };

    public static SniperFilters Default => new(0, 0, AnyRegion, true);

    /// <summary>The region test, or null for Any.</summary>
    public SnipeRegion? SnipeRegion =>
        RegionChoices.FirstOrDefault(r => string.Equals(r.Name, Region, StringComparison.OrdinalIgnoreCase)) is var c && c.SnipeName is { Length: > 0 } name
            ? ServerHopper.FindRegion(name)
            : null;

    public bool Allows(PublicServerInfo s) =>
        (MinPlayers <= 0 || s.Playing >= MinPlayers) && (MaxPlayers <= 0 || s.Playing <= MaxPlayers);

    public string Describe() =>
        (MinPlayers <= 0 && MaxPlayers <= 0 ? "any size" :
         MaxPlayers <= 0 ? MinPlayers + "+ players" :
         Math.Max(0, MinPlayers) + "–" + MaxPlayers + " players") +
        ", " + (string.Equals(Region, AnyRegion, StringComparison.OrdinalIgnoreCase) ? "any region" : Region) +
        (ExcludeVisited ? ", new servers only (24h)" : string.Empty);
}

/// <summary>
/// v1.4: Smart Server Hopper &amp; Region Sniper. Picks a public server of a place:
///
/// - Hop to New Server: a server with room that you were not in recently. "Recently" is the
///   JobIds in StrapData\session_history.json from the last 24 hours plus every server the tracker
///   saw this run (so a teleport inside one session counts too). Among the candidates a
///   well-populated one is preferred (a random pick from the fuller half), so a hop lands in a live
///   game rather than an empty one.
/// - Join Smallest / Low-Pop Server: the fewest players among the servers with room (not the
///   server you are in).
/// - Snipe Best Region: Roblox's server list does not say where a server is, so the sniper asks
///   gamejoin.roblox.com for a join ticket to a few candidate servers with your account's cookie
///   (the same request the Roblox client makes before it connects; nothing is joined), reads each
///   server's address from the answer and looks the address up like the Live Session tracker does
///   (offline table first). It probes at most MaxProbes servers, lowest reported ping first, one
///   per web-gate slot (2.5-4.5 s apart), so a snipe takes up to about 40 s.
/// The server lists come from ServerBrowser (games.roblox.com, through the shared web gate).
/// </summary>
public static class ServerHopper
{
    public const int MaxProbes = 10;
    public static readonly TimeSpan RecentWindow = TimeSpan.FromHours(24);

    private static readonly object SeenLock = new();
    private static readonly HashSet<string> SeenThisRun = new(StringComparer.OrdinalIgnoreCase);

    public static readonly IReadOnlyList<SnipeRegion> Regions = new[]
    {
        new SnipeRegion("Oceania (AU / Sydney)", r => Is(r.Group, "Oceania") || Has(r.Label, ", AU") || Has(r.Label, ", NZ")),
        new SnipeRegion("Asia (SG / Tokyo / HK)", r => Is(r.Group, "Asia")),
        new SnipeRegion("US (any)", r => r.Group.StartsWith("US-", StringComparison.OrdinalIgnoreCase) || Has(r.Label, ", US")),
        new SnipeRegion("US-East", r => Is(r.Group, "US-East")),
        new SnipeRegion("US-Central", r => Is(r.Group, "US-Central")),
        new SnipeRegion("US-West", r => Is(r.Group, "US-West")),
        new SnipeRegion("Europe (EU)", r => Is(r.Group, "Europe")),
        new SnipeRegion("South America", r => Is(r.Group, "South America"))
    };

    public static SnipeRegion? FindRegion(string? name) =>
        Regions.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>v1.6: servers seen before this time do not count as visited (Clear Hop History).</summary>
    public static DateTime HistoryClearedUtc { get; set; } = DateTime.MinValue;

    /// <summary>v1.6: Clear Hop History: forgets this run's servers; history before now is ignored.</summary>
    public static void ClearHopHistory()
    {
        lock (SeenLock) SeenThisRun.Clear();
        HistoryClearedUtc = DateTime.UtcNow;
    }

    /// <summary>Remembers a server the tracker saw this run (teleports included).</summary>
    public static void NoteSeen(string? jobId)
    {
        if (string.IsNullOrWhiteSpace(jobId)) return;
        lock (SeenLock) SeenThisRun.Add(jobId.Trim());
    }

    /// <summary>The servers to avoid for placeId: session history (24 h) plus this run.</summary>
    public static HashSet<string> RecentServers(SessionHistoryManager? history, long placeId)
    {
        DateTime since = DateTime.UtcNow - RecentWindow;
        if (HistoryClearedUtc > since) since = HistoryClearedUtc;
        HashSet<string> recent = history?.RecentJobIds(placeId, since) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock (SeenLock) recent.UnionWith(SeenThisRun);
        return recent;
    }

    private static bool HasRoom(PublicServerInfo s) => s.MaxPlayers <= 0 || s.Playing < s.MaxPlayers;

    /// <summary>Hop to New Server. Null when every listed server is full or was visited recently.</summary>
    public static async Task<HopPick?> FindNewServerAsync(long placeId, ISet<string> avoid, string? currentJobId, CancellationToken ct,
        SniperFilters? filters = null)
    {
        List<PublicServerInfo> servers = (await ServerBrowser.GetPublicServersAsync(placeId.ToString(), 2, ct).ConfigureAwait(false))
            .Where(s => filters == null || filters.Allows(s)).ToList();
        if (filters is { ExcludeVisited: false }) avoid = new HashSet<string>();
        List<PublicServerInfo> fresh = servers
            .Where(s => HasRoom(s) && !avoid.Contains(s.JobId) && !string.Equals(s.JobId, currentJobId, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.Playing)
            .ToList();

        if (fresh.Count == 0)
        {
            // v1.6: with "Exclude Visited" on, a visited server is never picked.
            if (filters is { ExcludeVisited: true }) return null;

            // Everything was visited: fall back to any other server with room.
            fresh = servers.Where(s => HasRoom(s) && !string.Equals(s.JobId, currentJobId, StringComparison.OrdinalIgnoreCase))
                           .OrderByDescending(s => s.Playing).ToList();
            if (fresh.Count == 0) return null;

            PublicServerInfo any = fresh[Random.Shared.Next(Math.Max(1, (fresh.Count + 1) / 2))];
            return new HopPick(any, "every listed server was visited in the last 24 h, so a different one with room was picked");
        }

        PublicServerInfo pick = fresh[Random.Shared.Next(Math.Max(1, (fresh.Count + 1) / 2))];
        int skipped = servers.Count(s => avoid.Contains(s.JobId));
        return new HopPick(pick, "new server (" + skipped + " recently visited skipped)");
    }

    /// <summary>Join Smallest / Low-Pop Server. Null when no listed server has room.</summary>
    public static async Task<HopPick?> FindSmallestAsync(long placeId, string? currentJobId, CancellationToken ct,
        SniperFilters? filters = null, ISet<string>? avoid = null)
    {
        List<PublicServerInfo> servers = await ServerBrowser.GetPublicServersAsync(placeId.ToString(), 2, ct).ConfigureAwait(false);
        PublicServerInfo? pick = servers
            .Where(s => HasRoom(s) && !string.Equals(s.JobId, currentJobId, StringComparison.OrdinalIgnoreCase))
            .Where(s => filters == null || filters.Allows(s))
            .Where(s => filters is not { ExcludeVisited: true } || avoid == null || !avoid.Contains(s.JobId))
            .OrderBy(s => s.Playing)
            .ThenBy(s => s.Ping ?? int.MaxValue)
            .FirstOrDefault();

        return pick == null ? null : new HopPick(pick, "smallest server with room (" + pick.Playing + "/" + pick.MaxPlayers + ")");
    }

    /// <summary>
    /// Snipe Best Region. progress gets "Checking server 3 of 10…" lines. Returns the first server
    /// in the region (fullest of the matches seen), or null with the regions that were found.
    /// </summary>
    public static async Task<(HopPick? Pick, string Note)> SnipeRegionAsync(string cookie, long placeId, SnipeRegion region,
        ServerRegionResolver resolver, string? currentJobId, IProgress<string>? progress, CancellationToken ct,
        SniperFilters? filters = null, ISet<string>? avoid = null)
    {
        List<PublicServerInfo> servers = await ServerBrowser.GetPublicServersAsync(placeId.ToString(), 2, ct).ConfigureAwait(false);

        // Lowest reported ping first (the list's ping is what players in that server see, so a
        // low number hints at a nearby datacenter for players like you), then fuller servers.
        List<PublicServerInfo> candidates = servers
            .Where(s => s.MaxPlayers <= 0 || s.Playing < s.MaxPlayers)
            .Where(s => !string.Equals(s.JobId, currentJobId, StringComparison.OrdinalIgnoreCase))
            .Where(s => filters == null || filters.Allows(s))
            .Where(s => filters is not { ExcludeVisited: true } || avoid == null || !avoid.Contains(s.JobId))
            .OrderBy(s => s.Ping ?? int.MaxValue)
            .ThenByDescending(s => s.Playing)
            .Take(MaxProbes)
            .ToList();

        if (candidates.Count == 0)
        {
            return (null, filters == null ? "No public server with room was found." : "No public server matches the filters (" + filters.Describe() + ").");
        }

        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var matches = new List<(PublicServerInfo Server, RegionInfo Region)>();

        for (int i = 0; i < candidates.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            PublicServerInfo server = candidates[i];
            progress?.Report("Checking server " + (i + 1) + " of " + candidates.Count + " for " + region.Name + "…");

            string? ip = await RobloxLauncher.ProbeServerAddressAsync(cookie, placeId, server.JobId, ct).ConfigureAwait(false);
            if (ip == null) continue;

            RegionInfo info = await resolver.ResolveAsync(ip, ct).ConfigureAwait(false);
            string label = string.IsNullOrEmpty(info.Label) ? "Unknown" : info.Label;
            seen[label] = seen.TryGetValue(label, out int n) ? n + 1 : 1;

            if (region.Matches(info))
            {
                matches.Add((server, info));

                // Two matches are enough to pick the fuller one; stop early to save requests.
                if (matches.Count >= 2) break;
            }
        }

        string found = seen.Count == 0 ? "no server answered" : string.Join(", ", seen.Select(kv => kv.Key + (kv.Value > 1 ? " ×" + kv.Value : string.Empty)));

        if (matches.Count == 0)
        {
            return (null, "No " + region.Name + " server among the " + candidates.Count + " checked (found: " + found + ").");
        }

        (PublicServerInfo best, RegionInfo where) = matches.OrderByDescending(m => m.Server.Playing).First();
        return (new HopPick(best, where.Label + " (" + best.Playing + "/" + best.MaxPlayers + ")", where.Label), "Found " + where.Label + ".");
    }

    private static bool Is(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool Has(string? text, string part) => text != null && text.Contains(part, StringComparison.OrdinalIgnoreCase);
}
