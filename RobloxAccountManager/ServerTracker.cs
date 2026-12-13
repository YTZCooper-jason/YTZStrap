// === PART 1 OF 2: START ===
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RobloxAccountManager;

/// <summary>Phase 3: one running client the tracker should follow.</summary>
public sealed record TrackedProcessRef(int Pid, string? Alias, bool IsMain, DateTime SessionStartUtc);

/// <summary>Phase 3: the live server session of one client.</summary>
public sealed class ServerSession
{
    public int Pid { get; init; }
    public string? Alias { get; init; }
    public bool IsMain { get; init; }
    public long PlaceId { get; init; }
    public long UniverseId { get; set; }
    public string JobId { get; init; } = string.Empty;
    public string ServerIp { get; init; } = string.Empty;

    /// <summary>v2.0: the UDMUX port from the log (0 = not logged).</summary>
    public int ServerPort { get; init; }

    public bool InGame { get; init; }
    public DateTime ConnectedAt { get; init; }

    /// <summary>The game title from Roblox's games API, or "Place &lt;id&gt;" until it is known.</summary>
    public string CurrentGameName { get; set; } = string.Empty;

    /// <summary>"Sydney, AU", "US-East", ... or "Locating…" / "Unknown region".</summary>
    public string ServerRegion { get; set; } = string.Empty;

    /// <summary>US-West, US-Central, US-East, Europe, Asia, Oceania, South America, Africa, ...</summary>
    public string RegionGroup { get; set; } = string.Empty;

    public string? GameIconUrl { get; set; }

    public string DisplayName => string.IsNullOrEmpty(Alias) ? "PID " + Pid : Alias;
}

/// <summary>
/// Phase 3 (Strap Launcher): Live Server Datacenter &amp; Game Tracker.
///
/// - For every running client, LogAnalyzer.TryReadServerSession reads PlaceId, JobId and the
///   UDMUX / game server IP from the client's own log.
/// - ServerRegionResolver turns the IP into a datacenter city (offline table first, then a
///   cached online lookup that is saved to StrapData\server_regions.json, so it keeps working
///   offline afterwards).
/// - GameInfoCache fetches the game title (and icon) from Roblox's public games API, cached by
///   PlaceId in StrapData\game_cache.json.
/// Refresh runs on a worker thread; Sessions may be read from any thread.
/// </summary>
public sealed class ServerTracker : IDisposable
{
    private readonly object _lock = new();
    private readonly ServerRegionResolver _regions;
    private readonly GameInfoCache _games;
    private List<ServerSession> _sessions = new();
    private int _refreshing;
    private bool _disposed;

    public ServerTracker(string dataFolder)
    {
        _regions = new ServerRegionResolver(dataFolder);
        _games = new GameInfoCache(dataFolder);
    }

    /// <summary>Allow the online region lookup (ipinfo.io) for prefixes not in the table.</summary>
    public bool OnlineRegionLookup
    {
        get => _regions.OnlineLookup;
        set => _regions.OnlineLookup = value;
    }

    public ServerRegionResolver Regions => _regions;

    /// <summary>The latest sessions, Main first.</summary>
    public IReadOnlyList<ServerSession> Sessions
    {
        get
        {
            lock (_lock) return _sessions;
        }
    }

    public DateTime? LastRefreshUtc { get; private set; }

    /// <summary>
    /// Re-reads every client's log and resolves region and game title. Skipped when a refresh
    /// is still running. Never throws.
    /// </summary>
    public async Task RefreshAsync(IReadOnlyList<TrackedProcessRef> clients, CancellationToken ct = default)
    {
        if (_disposed || Interlocked.Exchange(ref _refreshing, 1) == 1) return;

        try
        {
            var result = new List<ServerSession>();

            foreach (TrackedProcessRef client in clients)
            {
                if (ct.IsCancellationRequested) break;

                if (!LogAnalyzer.TryReadServerSession(client.Pid, client.SessionStartUtc, out LogServerSession log))
                {
                    continue;
                }

                var session = new ServerSession
                {
                    Pid = client.Pid,
                    Alias = client.Alias,
                    IsMain = client.IsMain,
                    PlaceId = log.PlaceId,
                    JobId = log.JobId,
                    ServerIp = log.ServerIp,
                    ServerPort = log.UdmuxPort,
                    InGame = log.InGame,
                    ConnectedAt = DateTime.SpecifyKind(log.ConnectedAtUtc, DateTimeKind.Utc).ToLocalTime()
                };

                GameInfo game = await _games.GetAsync(log.PlaceId, ct).ConfigureAwait(false);
                session.CurrentGameName = game.Name;
                session.UniverseId = game.UniverseId;
                session.GameIconUrl = game.IconUrl;

                RegionInfo region = await _regions.ResolveAsync(log.ServerIp, ct).ConfigureAwait(false);
                session.ServerRegion = region.Label;
                session.RegionGroup = region.Group;

                result.Add(session);
            }

            List<ServerSession> ordered = result
                .OrderByDescending(s => s.IsMain)
                .ThenBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            lock (_lock) _sessions = ordered;
            LastRefreshUtc = DateTime.UtcNow;
        }
        catch
        {
            // Tracking is informational only.
        }
        finally
        {
            Volatile.Write(ref _refreshing, 0);
        }
    }

    public ServerSession? FindByAlias(string alias)
    {
        return Sessions.FirstOrDefault(s => string.Equals(s.Alias, alias, StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        _disposed = true;
    }

    // ---------- Shared HTTP ----------

    /// <summary>Unauthenticated, cookie-less client for the public lookups (never the account web gate).</summary>
    internal static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient(NetworkActivityHandler.Wrap(new HttpClientHandler // v3.0: Network Activity
        {
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }, TrustCatalog.FeatureServers))
        {
            Timeout = TimeSpan.FromSeconds(6)
        };

        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("StrapLauncher", "3.0"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return http;
    }

    internal static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    internal static void SaveJsonAtomic<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, JsonOptions), new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            // Cache only.
        }
    }
}
// === PART 1 OF 2: END ===
// === PART 2 OF 2: START ===

/// <summary>Phase 3: a resolved server location.</summary>
public sealed record RegionInfo(string Label, string Group, string Source)
{
    public static readonly RegionInfo Unknown = new("Unknown region", string.Empty, "none");
    public static readonly RegionInfo Pending = new("Locating…", string.Empty, "pending");
}

/// <summary>Phase 3: one entry of StrapData\server_regions.json.</summary>
public sealed class RegionTableEntry
{
    public string Label { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public string Source { get; set; } = "user";
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Phase 3: game server IP to datacenter location.
///
/// 1. Offline table, longest prefix first: StrapData\server_regions.json maps CIDR prefixes
///    ("128.116.50.0/24") to a label and group. You can edit it; every online answer is saved
///    in it per /24, so a datacenter seen once resolves offline from then on.
/// 2. Built-in ASN fallback: 128.116.0.0/17 is Roblox's own network (AS22697), reported as
///    "Roblox datacenter" when the city is not known yet; private ranges are "Internal (RCC)".
/// 3. Online fallback (OnlineLookup): ipinfo.io/&lt;ip&gt;/json, asked at most once per /24 per run;
///    failures are retried after 10 minutes.
/// Only the game server's IP is sent to the lookup service, never anything about the accounts.
/// </summary>
public sealed class ServerRegionResolver
{
    public const string TableFileName = "server_regions.json";

    private static readonly (uint Network, int Bits, RegionTableEntry Entry)[] BuiltIn =
    {
        (Ip("10.0.0.0"), 8, new RegionTableEntry { Label = "Internal (RCC)", Source = "built-in" }),
        (Ip("172.16.0.0"), 12, new RegionTableEntry { Label = "Internal (RCC)", Source = "built-in" }),
        (Ip("192.168.0.0"), 16, new RegionTableEntry { Label = "Internal (RCC)", Source = "built-in" }),
        (Ip("128.116.0.0"), 17, new RegionTableEntry { Label = "Roblox datacenter", Group = "Roblox AS22697", Source = "built-in" })
    };

    private static readonly HashSet<string> EuropeCountries = new(StringComparer.OrdinalIgnoreCase)
    {
        "GB", "IE", "FR", "DE", "NL", "BE", "LU", "ES", "PT", "IT", "CH", "AT", "PL", "CZ", "SK", "HU", "DK",
        "SE", "NO", "FI", "IS", "EE", "LV", "LT", "RO", "BG", "GR", "HR", "SI", "RS", "UA", "MT", "CY"
    };

    private static readonly HashSet<string> AsiaCountries = new(StringComparer.OrdinalIgnoreCase)
    {
        "JP", "SG", "HK", "KR", "TW", "IN", "CN", "MY", "TH", "ID", "PH", "VN", "AE", "SA", "IL", "TR"
    };

    private static readonly HashSet<string> SouthAmericaCountries = new(StringComparer.OrdinalIgnoreCase)
    {
        "BR", "AR", "CL", "CO", "PE", "UY", "PY", "BO", "EC", "VE"
    };

    private readonly object _lock = new();
    private readonly string _tablePath;
    private readonly Dictionary<string, RegionTableEntry> _table = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task<RegionInfo>> _inFlight = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _failedUntilUtc = new(StringComparer.Ordinal);
    private int _onlineLookup = 1;

    public ServerRegionResolver(string dataFolder)
    {
        _tablePath = Path.Combine(dataFolder, TableFileName);
        LoadTable();
    }

    public bool OnlineLookup
    {
        get => Volatile.Read(ref _onlineLookup) == 1;
        set => Volatile.Write(ref _onlineLookup, value ? 1 : 0);
    }

    public string TablePath => _tablePath;

    public int LearnedCount
    {
        get
        {
            lock (_lock) return _table.Count;
        }
    }

    public async Task<RegionInfo> ResolveAsync(string ip, CancellationToken ct = default)
    {
        if (!TryParseIp(ip, out uint address)) return RegionInfo.Unknown;

        RegionInfo? offline = LookupTable(address, out bool genericOnly);
        if (offline != null && !genericOnly) return offline;

        // Private (RCC) addresses never go online.
        if (offline != null && offline.Group.Length == 0) return offline;

        if (!OnlineLookup) return offline ?? RegionInfo.Unknown;

        string prefix = Prefix24(address);
        Task<RegionInfo> lookup;

        lock (_lock)
        {
            if (_failedUntilUtc.TryGetValue(prefix, out DateTime until) && DateTime.UtcNow < until)
            {
                return offline ?? RegionInfo.Unknown;
            }

            if (!_inFlight.TryGetValue(prefix, out lookup!))
            {
                lookup = LookupOnlineAsync(ip, prefix, CancellationToken.None);
                _inFlight[prefix] = lookup;
            }
        }

        try
        {
            RegionInfo online = await lookup.ConfigureAwait(false);
            return online.Source == "none" ? offline ?? RegionInfo.Unknown : online;
        }
        finally
        {
            lock (_lock) _inFlight.Remove(prefix);
        }
    }

    private RegionInfo? LookupTable(uint address, out bool genericOnly)
    {
        genericOnly = false;

        lock (_lock)
        {
            RegionTableEntry? best = null;
            int bestBits = -1;

            foreach ((string cidr, RegionTableEntry entry) in _table)
            {
                if (TryParseCidr(cidr, out uint network, out int bits) && bits > bestBits && Matches(address, network, bits))
                {
                    best = entry;
                    bestBits = bits;
                }
            }

            if (best != null) return new RegionInfo(best.Label, best.Group, best.Source);
        }

        foreach ((uint network, int bits, RegionTableEntry entry) in BuiltIn.OrderByDescending(b => b.Bits))
        {
            if (!Matches(address, network, bits)) continue;

            genericOnly = entry.Group.Length > 0; // The Roblox ASN entry: try for the city.
            return new RegionInfo(entry.Label, entry.Group, entry.Source);
        }

        return null;
    }

    private async Task<RegionInfo> LookupOnlineAsync(string ip, string prefix, CancellationToken ct)
    {
        try
        {
            using HttpResponseMessage response = await ServerTracker.Http
                .GetAsync("https://ipinfo.io/" + ip + "/json", ct).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode) throw new HttpRequestException("HTTP " + (int)response.StatusCode);

            JsonNode? json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            string city = json?["city"]?.GetValue<string>() ?? string.Empty;
            string country = json?["country"]?.GetValue<string>() ?? string.Empty;
            string loc = json?["loc"]?.GetValue<string>() ?? string.Empty;

            if (city.Length == 0 && country.Length == 0) throw new InvalidDataException("no location");

            string group = GroupFor(country, loc);
            string label = city.Length > 0 && country.Length > 0 ? city + ", " + country : (city + country);
            var entry = new RegionTableEntry { Label = label, Group = group, Source = "ipinfo.io", UpdatedUtc = DateTime.UtcNow };

            lock (_lock)
            {
                _table[prefix + ".0/24"] = entry;
            }

            ServerTracker.SaveJsonAtomic(_tablePath, SnapshotTable());
            return new RegionInfo(entry.Label, entry.Group, entry.Source);
        }
        catch
        {
            lock (_lock) _failedUntilUtc[prefix] = DateTime.UtcNow.AddMinutes(10);
            return RegionInfo.Unknown;
        }
    }

    /// <summary>US-West / US-Central / US-East by longitude, otherwise a continent.</summary>
    public static string GroupFor(string country, string loc)
    {
        if (country.Equals("US", StringComparison.OrdinalIgnoreCase) || country.Equals("CA", StringComparison.OrdinalIgnoreCase))
        {
            string[] parts = loc.Split(',');
            if (parts.Length == 2 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
            {
                string prefix = country.Equals("CA", StringComparison.OrdinalIgnoreCase) ? "Canada-" : "US-";
                return lon < -104 ? prefix + "West" : lon < -90 ? prefix + "Central" : prefix + "East";
            }

            return country.ToUpperInvariant();
        }

        if (EuropeCountries.Contains(country)) return "Europe";
        if (AsiaCountries.Contains(country)) return "Asia";
        if (SouthAmericaCountries.Contains(country)) return "South America";
        if (country is "AU" or "NZ") return "Oceania";
        if (country is "ZA" or "NG" or "EG" or "KE") return "Africa";
        if (country is "MX") return "North America";
        return country.ToUpperInvariant();
    }

    private Dictionary<string, RegionTableEntry> SnapshotTable()
    {
        lock (_lock) return new Dictionary<string, RegionTableEntry>(_table, StringComparer.OrdinalIgnoreCase);
    }

    private void LoadTable()
    {
        try
        {
            if (!File.Exists(_tablePath)) return;

            var loaded = JsonSerializer.Deserialize<Dictionary<string, RegionTableEntry>>(
                File.ReadAllText(_tablePath, Encoding.UTF8), ServerTracker.JsonOptions);
            if (loaded == null) return;

            foreach ((string cidr, RegionTableEntry entry) in loaded)
            {
                if (TryParseCidr(cidr, out _, out _) && !string.IsNullOrWhiteSpace(entry.Label))
                {
                    _table[cidr] = entry;
                }
            }
        }
        catch
        {
            // A broken table is ignored (and rewritten by the next online answer).
        }
    }

    // ---------- IPv4 helpers ----------

    private static uint Ip(string text) => TryParseIp(text, out uint value) ? value : 0;

    public static bool TryParseIp(string? text, out uint value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text) || !IPAddress.TryParse(text, out IPAddress? address) ||
            address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return false;
        }

        byte[] bytes = address.GetAddressBytes();
        value = (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
        return true;
    }

    private static bool TryParseCidr(string cidr, out uint network, out int bits)
    {
        network = 0;
        bits = 32;

        string[] parts = cidr.Split('/');
        if (!TryParseIp(parts[0], out network)) return false;
        if (parts.Length == 2 && (!int.TryParse(parts[1], out bits) || bits < 0 || bits > 32)) return false;
        return parts.Length <= 2;
    }

    private static bool Matches(uint address, uint network, int bits)
    {
        if (bits == 0) return true;
        uint mask = uint.MaxValue << (32 - bits);
        return (address & mask) == (network & mask);
    }

    private static string Prefix24(uint address)
    {
        return (address >> 24) + "." + ((address >> 16) & 255) + "." + ((address >> 8) & 255);
    }
}

/// <summary>Phase 3: a game title and icon.</summary>
public sealed class GameInfo
{
    public long PlaceId { get; set; }
    public long UniverseId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? IconUrl { get; set; }
    public DateTime FetchedUtc { get; set; }
}

/// <summary>
/// Phase 3: game titles by PlaceId from Roblox's public APIs (apis.roblox.com place-to-universe,
/// games.roblox.com/v1/games, thumbnails.roblox.com icons). No cookie is ever sent. Names are
/// kept in StrapData\game_cache.json and refreshed after a day; failures retry after 5 minutes.
/// </summary>
public sealed class GameInfoCache
{
    public const string CacheFileName = "game_cache.json";

    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);

    private readonly object _lock = new();
    private readonly string _path;
    private readonly Dictionary<long, GameInfo> _cache = new();
    private readonly Dictionary<long, Task<GameInfo>> _inFlight = new();
    private readonly Dictionary<long, DateTime> _failedUntilUtc = new();

    public GameInfoCache(string dataFolder)
    {
        _path = Path.Combine(dataFolder, CacheFileName);

        try
        {
            if (File.Exists(_path))
            {
                var loaded = JsonSerializer.Deserialize<List<GameInfo>>(File.ReadAllText(_path, Encoding.UTF8), ServerTracker.JsonOptions);
                foreach (GameInfo info in loaded ?? new List<GameInfo>())
                {
                    if (info.PlaceId > 0 && info.Name.Length > 0) _cache[info.PlaceId] = info;
                }
            }
        }
        catch
        {
            // Rebuilt on demand.
        }
    }

    public async Task<GameInfo> GetAsync(long placeId, CancellationToken ct = default)
    {
        GameInfo fallback;
        Task<GameInfo> fetch;

        lock (_lock)
        {
            _cache.TryGetValue(placeId, out GameInfo? cached);
            fallback = cached ?? new GameInfo { PlaceId = placeId, Name = "Place " + placeId };

            bool fresh = cached != null && DateTime.UtcNow - cached.FetchedUtc < MaxAge;
            bool backingOff = _failedUntilUtc.TryGetValue(placeId, out DateTime until) && DateTime.UtcNow < until;
            if (fresh || backingOff || placeId <= 0) return fallback;

            if (!_inFlight.TryGetValue(placeId, out fetch!))
            {
                fetch = FetchAsync(placeId, fallback, CancellationToken.None);
                _inFlight[placeId] = fetch;
            }
        }

        try
        {
            return await fetch.ConfigureAwait(false);
        }
        finally
        {
            lock (_lock) _inFlight.Remove(placeId);
        }
    }

    private async Task<GameInfo> FetchAsync(long placeId, GameInfo fallback, CancellationToken ct)
    {
        try
        {
            JsonNode? universe = await GetJsonAsync("https://apis.roblox.com/universes/v1/places/" + placeId + "/universe", ct)
                .ConfigureAwait(false);
            long universeId = universe?["universeId"]?.GetValue<long>() ?? 0;
            if (universeId <= 0) throw new InvalidDataException("no universe");

            JsonNode? games = await GetJsonAsync("https://games.roblox.com/v1/games?universeIds=" + universeId, ct)
                .ConfigureAwait(false);
            string name = games?["data"]?[0]?["name"]?.GetValue<string>() ?? string.Empty;
            if (name.Length == 0) throw new InvalidDataException("no name");

            string? icon = null;
            try
            {
                JsonNode? icons = await GetJsonAsync(
                    "https://thumbnails.roblox.com/v1/games/icons?universeIds=" + universeId +
                    "&returnPolicy=PlaceHolder&size=512x512&format=Png&isCircular=false", ct).ConfigureAwait(false);
                icon = icons?["data"]?[0]?["imageUrl"]?.GetValue<string>();
            }
            catch
            {
                // The icon is optional.
            }

            var info = new GameInfo { PlaceId = placeId, UniverseId = universeId, Name = name, IconUrl = icon, FetchedUtc = DateTime.UtcNow };
            List<GameInfo> snapshot;

            lock (_lock)
            {
                _cache[placeId] = info;
                snapshot = _cache.Values.ToList();
            }

            ServerTracker.SaveJsonAtomic(_path, snapshot);
            return info;
        }
        catch
        {
            lock (_lock) _failedUntilUtc[placeId] = DateTime.UtcNow.Add(RetryAfter);
            return fallback;
        }
    }

    private static async Task<JsonNode?> GetJsonAsync(string url, CancellationToken ct)
    {
        using HttpResponseMessage response = await ServerTracker.Http.GetAsync(url, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("HTTP " + (int)response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }
}
// === PART 2 OF 2: END ===
