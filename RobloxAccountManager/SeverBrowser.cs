// === PART 1 OF 1: START ===
using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>
/// One public server of a place, as returned by Roblox's server list.
/// Ping and Fps are null when Roblox does not report them.
/// </summary>
public sealed record PublicServerInfo(string JobId, int Playing, int MaxPlayers, int? Ping, double? Fps);

/// <summary>
/// Reads the public server list of a place and picks servers from it. Needs no login.
/// Methods throw HttpRequestException (or TaskCanceledException on a timeout) when Roblox
/// cannot be reached or rate-limits the request, and ArgumentException for a bad place id.
/// v2.3 (Anti-Flag Safety): sends the same Windows Chrome headers as RobloxLauncher, and every
/// games.roblox.com request waits for RobloxLauncher.WaitForWebSlotAsync, so server list and
/// Auto-Hop calls share the app-wide 2.5 to 4.5 s rate limiter with launches and rejoins. While
/// RobloxLauncher's global cooldown is active no request is sent: the call stops with a
/// RobloxRateLimitedException (an HttpRequestException) that says how long the pause lasts.
/// v2.7 (Spread Across Servers): GetDistinctHealthyServersAsync hands out different healthy
/// public servers to batch-launched alts from ONE cached server list request per place.
/// </summary>
public static class ServerBrowser
{
    private const string ServersUrlFormat =
        "https://games.roblox.com/v1/games/{0}/servers/Public?sortOrder=Asc&limit=50";

    private static readonly HttpClient Http = CreateClient();

    // v2.3: The same Windows Chrome identity RobloxLauncher uses.
    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
        "Chrome/131.0.0.0 Safari/537.36";

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(NetworkActivityHandler.Wrap(new HttpClientHandler(), TrustCatalog.FeatureServers)) { Timeout = TimeSpan.FromSeconds(20) }; // v3.0: Network Activity
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Origin", "https://www.roblox.com");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://www.roblox.com/");
        return client;
    }

    /// <summary>
    /// v2.3: Stops cleanly, before anything is sent, while RobloxLauncher's global cooldown is
    /// active. Throws RobloxRateLimitedException, which callers already handle as an
    /// HttpRequestException and show as "Could not get the server list".
    /// </summary>
    private static void ThrowIfGlobalCooldown()
    {
        if (!RobloxLauncher.IsGlobalCooldownActive)
        {
            return;
        }

        TimeSpan left = RobloxLauncher.GlobalCooldownRemaining;
        int minutes = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));

        throw new RobloxRateLimitedException(
            $"Roblox web requests are paused for safety after a rate limit or captcha. " +
            $"The server list was not requested. Try again in about {minutes} minute(s).",
            left);
    }

    private static string NormalizePlaceId(string placeId)
    {
        string text = (placeId ?? string.Empty).Trim();

        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long id) || id <= 0)
        {
            throw new ArgumentException("Enter a valid numeric PlaceId.", nameof(placeId));
        }

        return id.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Gets public servers of a place, 50 per page, starting with the smallest servers.
    /// maxPages (1 to 5) follows Roblox's next-page cursor for more results.
    /// v2.3: Each page waits for the shared web slot (so pages are 2.5 to 4.5 s apart) and is
    /// not requested at all during the global cooldown.
    /// </summary>
    public static async Task<List<PublicServerInfo>> GetPublicServersAsync(
        string placeId, int maxPages = 1, CancellationToken cancellationToken = default)
    {
        string id = NormalizePlaceId(placeId);
        maxPages = Math.Clamp(maxPages, 1, 5);

        var servers = new List<PublicServerInfo>();
        string baseUrl = string.Format(CultureInfo.InvariantCulture, ServersUrlFormat, id);
        string? cursor = null;

        for (int page = 0; page < maxPages; page++)
        {
            string url = cursor == null
                ? baseUrl
                : baseUrl + "&cursor=" + Uri.EscapeDataString(cursor);

            // v2.3: Never send during the global cooldown, and share the app-wide web gate.
            // WaitForWebSlotAsync re-checks the cooldown after its wait and throws
            // RobloxRateLimitedException if one started meanwhile.
            ThrowIfGlobalCooldown();
            await RobloxLauncher.WaitForWebSlotAsync(cancellationToken);

            using HttpResponseMessage response = await Http.GetAsync(url, cancellationToken);

            if ((int)response.StatusCode == 429)
            {
                throw new HttpRequestException("Roblox is rate-limiting server list requests. Try again in a minute.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"Server list request failed: {(int)response.StatusCode} {response.ReasonPhrase}");
            }

            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            cursor = ParsePage(body, servers);

            if (string.IsNullOrEmpty(cursor))
            {
                break;
            }
        }

        ServerAgeTracker.Observe(servers); // v2.0: first-seen times for the server age estimate
        return servers;
    }

    /// <summary>
    /// Adds the servers of one response page to the list and returns the next page cursor
    /// (or null when there is none).
    /// </summary>
    private static string? ParsePage(string json, List<PublicServerInfo> servers)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new HttpRequestException("Roblox returned an unexpected server list response.");
            }

            if (root.TryGetProperty("data", out JsonElement data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in data.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object ||
                        !item.TryGetProperty("id", out JsonElement idElement) ||
                        idElement.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    string? jobId = idElement.GetString();
                    if (string.IsNullOrWhiteSpace(jobId))
                    {
                        continue;
                    }

                    servers.Add(new PublicServerInfo(
                        jobId,
                        ReadInt(item, "playing") ?? 0,
                        ReadInt(item, "maxPlayers") ?? 0,
                        ReadInt(item, "ping"),
                        ReadDouble(item, "fps")));
                }
            }

            if (root.TryGetProperty("nextPageCursor", out JsonElement next) &&
                next.ValueKind == JsonValueKind.String)
            {
                return next.GetString();
            }

            return null;
        }
        catch (JsonException ex)
        {
            throw new HttpRequestException("Roblox returned a server list that could not be read.", ex);
        }
    }

    private static int? ReadInt(JsonElement element, string name)
    {
        if (element.TryGetProperty(name, out JsonElement value) &&
            value.ValueKind == JsonValueKind.Number &&
            value.TryGetDouble(out double number))
        {
            return (int)Math.Round(number);
        }

        return null;
    }

    private static double? ReadDouble(JsonElement element, string name)
    {
        if (element.TryGetProperty(name, out JsonElement value) &&
            value.ValueKind == JsonValueKind.Number &&
            value.TryGetDouble(out double number))
        {
            return number;
        }

        return null;
    }

    /// <summary>
    /// Finds the best quiet server: not full, at most maxPlayersAllowed players, ordered by the
    /// fewest players and then the lowest ping (servers with no ping reported come last).
    /// Returns the server's JobId, or null when no server qualifies.
    /// v2.3: Auto-Hop stops before any request during the global cooldown, and its request goes
    /// through the shared web gate.
    /// </summary>
    public static async Task<string?> GetBestLowPopServerAsync(
        string placeId, int maxPlayersAllowed, CancellationToken cancellationToken = default)
    {
        ThrowIfGlobalCooldown();

        List<PublicServerInfo> servers = await GetPublicServersAsync(placeId, 1, cancellationToken);

        return servers
            .Where(s => s.Playing <= maxPlayersAllowed && (s.MaxPlayers <= 0 || s.Playing < s.MaxPlayers))
            .OrderBy(s => s.Playing)
            .ThenBy(s => s.Ping ?? int.MaxValue)
            .Select(s => s.JobId)
            .FirstOrDefault();
    }

    // =====================================================================
    // v2.7: Spread Across Different Servers
    // =====================================================================

    // One page of up to 100 servers, fullest first, already-full servers left out by Roblox.
    private const string SpreadServersUrlFormat =
        "https://games.roblox.com/v1/games/{0}/servers/Public?sortOrder=Desc&excludeFullGames=true&limit=100";

    // How long one fetched list is reused for the same place.
    private static readonly TimeSpan SpreadCacheLifetime = TimeSpan.FromSeconds(90);

    // One spread fetch at a time, so ten alts asking together cause a single request.
    private static readonly SemaphoreSlim SpreadFetchLock = new(1, 1);

    private sealed class SpreadCacheEntry
    {
        public DateTime FetchedUtc { get; init; }
        public List<PublicServerInfo> Servers { get; init; } = new();

        // JobIds already handed out from this list, so later calls prefer other servers.
        public HashSet<string> HandedOut { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly Dictionary<long, SpreadCacheEntry> SpreadCache = new();
    private static readonly object SpreadCacheLock = new();

    /// <summary>
    /// v2.7: Up to count different public server JobIds for placeId, for "Spread Across
    /// Servers" batch launches. The server list comes from a SINGLE request (one page of up to 100
    /// servers) that is cached for 90 seconds and shared by every caller, so launching ten alts
    /// never sends more than one server list request. That request goes through
    /// RobloxLauncher.WaitForWebSlotAsync with the shared Windows Chrome headers and is not sent
    /// during the global cooldown (RobloxRateLimitedException).
    /// Only healthy servers are used: playing &gt;= 2 (no empty or 1-player honeypots) and
    /// playing &lt;= Math.Max(3, maxPlayers - 2) (no nearly full, laggy servers). They are
    /// shuffled, and servers not yet handed out from the cached list come first, so repeated
    /// calls (for example one per alt) also land on different servers while the list lasts.
    /// Returns fewer than count JobIds (possibly none) when there are not enough healthy servers;
    /// the caller should launch the rest into a normal public server.
    /// Throws ArgumentException for a placeId of 0 or less, HttpRequestException or
    /// TaskCanceledException when the list cannot be fetched, OperationCanceledException when ct
    /// is cancelled.
    /// </summary>
    public static async Task<List<string>> GetDistinctHealthyServersAsync(long placeId, int count,
        CancellationToken ct = default)
    {
        if (placeId <= 0)
        {
            throw new ArgumentException("Enter a valid numeric PlaceId.", nameof(placeId));
        }

        if (count <= 0)
        {
            return new List<string>();
        }

        SpreadCacheEntry entry = await GetSpreadServerListAsync(placeId, ct);

        lock (SpreadCacheLock)
        {
            List<PublicServerInfo> healthy = entry.Servers
                .Where(IsHealthyServer)
                .GroupBy(s => s.JobId, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();

            Shuffle(healthy);

            List<string> picked = healthy
                .OrderBy(s => entry.HandedOut.Contains(s.JobId) ? 1 : 0)
                .Take(count)
                .Select(s => s.JobId)
                .ToList();

            foreach (string jobId in picked)
            {
                entry.HandedOut.Add(jobId);
            }

            return picked;
        }
    }

    /// <summary>
    /// v2.7: Forgets the cached spread server lists (for example before a new batch launch).
    /// </summary>
    public static void ClearSpreadServerCache()
    {
        lock (SpreadCacheLock)
        {
            SpreadCache.Clear();
        }
    }

    private static bool IsHealthyServer(PublicServerInfo server)
    {
        if (string.IsNullOrWhiteSpace(server.JobId) || server.Playing < 2)
        {
            return false;
        }

        // A server without a reported size is treated as small (cap of 3 players).
        return server.Playing <= Math.Max(3, server.MaxPlayers - 2);
    }

    /// <summary>
    /// The cached list for placeId, or one fresh request when there is none or it is older
    /// than 90 seconds. Concurrent callers wait for the same fetch and then share its result.
    /// </summary>
    private static async Task<SpreadCacheEntry> GetSpreadServerListAsync(long placeId, CancellationToken ct)
    {
        SpreadCacheEntry? cached = TryGetFreshSpreadEntry(placeId);
        if (cached != null)
        {
            return cached;
        }

        await SpreadFetchLock.WaitAsync(ct);
        try
        {
            // Another caller may have fetched it while this one waited.
            cached = TryGetFreshSpreadEntry(placeId);
            if (cached != null)
            {
                return cached;
            }

            ThrowIfGlobalCooldown();
            await RobloxLauncher.WaitForWebSlotAsync(ct);

            string url = string.Format(CultureInfo.InvariantCulture, SpreadServersUrlFormat, placeId);
            using HttpResponseMessage response = await Http.GetAsync(url, ct);

            if ((int)response.StatusCode == 429)
            {
                throw new HttpRequestException("Roblox is rate-limiting server list requests. Try again in a minute.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"Server list request failed: {(int)response.StatusCode} {response.ReasonPhrase}");
            }

            string body = await response.Content.ReadAsStringAsync(ct);

            var servers = new List<PublicServerInfo>();
            ParsePage(body, servers);

            var entry = new SpreadCacheEntry
            {
                FetchedUtc = DateTime.UtcNow,
                Servers = servers
            };

            lock (SpreadCacheLock)
            {
                SpreadCache[placeId] = entry;
            }

            return entry;
        }
        finally
        {
            SpreadFetchLock.Release();
        }
    }

    private static SpreadCacheEntry? TryGetFreshSpreadEntry(long placeId)
    {
        lock (SpreadCacheLock)
        {
            if (SpreadCache.TryGetValue(placeId, out SpreadCacheEntry? entry) &&
                DateTime.UtcNow - entry.FetchedUtc < SpreadCacheLifetime)
            {
                return entry;
            }

            return null;
        }
    }

    private static void Shuffle<T>(IList<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
// === PART 1 OF 1: END ===