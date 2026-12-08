// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>v1.4: what the Fast Cookie Importer learned about one cookie.</summary>
public sealed record RobloxAccountProfile(long UserId, string Name, string DisplayName, long? Robux);

/// <summary>
/// v1.4 web calls for the Fast Cookie Importer and the Region Sniper. Every request goes through
/// the same app-wide web gate (one at a time, 2.5-4.5 s apart), the 429/challenge panic cooldown,
/// the cookie quarantine and the cached CSRF token as the launch calls.
/// </summary>
public static partial class RobloxLauncher
{
    private const string GameJoinInstanceUrl = "https://gamejoin.roblox.com/v1/join-game-instance";

    /// <summary>
    /// users.roblox.com (id, name, display name) and then economy.roblox.com (Robux; null when
    /// Roblox does not say). Returns null when Roblox refuses the cookie (it is then quarantined).
    /// </summary>
    public static async Task<RobloxAccountProfile?> GetAccountProfileAsync(string cookie, CancellationToken ct = default)
    {
        cookie = (cookie ?? string.Empty).Trim();
        if (cookie.Length == 0 || IsCookieQuarantined(cookie)) return null;

        string? body = await RunWebOperationAsync<string?>(async () =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, AuthenticatedUserUrl);
            request.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
            ApplyBrowserHeaders(request);

            using HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            ThrowIfPanicResponse(response, cookie, "users.roblox.com");

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized || !IsCsrfChallenge(response, out _))
                {
                    QuarantineCookie(cookie, (int)response.StatusCode + " from users.roblox.com (cookie importer)");
                }

                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException("Unexpected response from Roblox: " + (int)response.StatusCode + " " + response.ReasonPhrase);
            }

            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        if (body == null) return null;

        long userId;
        string name, display;
        using (JsonDocument document = JsonDocument.Parse(body))
        {
            JsonElement root = document.RootElement;
            userId = root.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value) ? value : 0;
            name = root.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? string.Empty : string.Empty;
            display = root.TryGetProperty("displayName", out JsonElement d) ? d.GetString() ?? name : name;
        }

        if (userId <= 0 || name.Length == 0)
        {
            throw new HttpRequestException("Roblox accepted the cookie but did not say which account it is.");
        }

        long? robux = null;
        try
        {
            robux = await RunWebOperationAsync<long?>(async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://economy.roblox.com/v1/users/" + userId + "/currency");
                request.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
                ApplyBrowserHeaders(request);

                using HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false);
                ThrowIfPanicResponse(response, cookie, "economy.roblox.com");
                if (!response.IsSuccessStatusCode) return null;

                using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                return document.RootElement.TryGetProperty("robux", out JsonElement r) && r.TryGetInt64(out long amount) ? amount : null;
            }, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            // Robux is optional.
        }
        catch (JsonException)
        {
            // Robux is optional.
        }

        return new RobloxAccountProfile(userId, name, display, robux);
    }

    /// <summary>
    /// Avatar headshot image URLs (48x48 PNG) for up to 100 users in one thumbnails.roblox.com call.
    /// Users without a ready thumbnail are left out.
    /// </summary>
    public static async Task<Dictionary<long, string>> GetAvatarHeadshotUrlsAsync(IEnumerable<long> userIds, CancellationToken ct = default)
    {
        var result = new Dictionary<long, string>();
        List<long> ids = userIds.Where(i => i > 0).Distinct().Take(100).ToList();
        if (ids.Count == 0) return result;

        string url = "https://thumbnails.roblox.com/v1/users/avatar-headshot?size=48x48&format=Png&isCircular=false&userIds=" + string.Join(",", ids);

        string? body = await RunWebOperationAsync<string?>(async () =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            ApplyBrowserHeaders(request);
            using HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            ThrowIfPanicResponse(response, string.Empty, "thumbnails.roblox.com");
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false) : null;
        }, ct).ConfigureAwait(false);

        if (body == null) return result;

        using JsonDocument document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Array) return result;

        foreach (JsonElement item in data.EnumerateArray())
        {
            if (item.TryGetProperty("targetId", out JsonElement target) && target.TryGetInt64(out long id) &&
                item.TryGetProperty("state", out JsonElement state) && state.GetString() == "Completed" &&
                item.TryGetProperty("imageUrl", out JsonElement image) && image.GetString() is { Length: > 0 } imageUrl &&
                imageUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                result[id] = imageUrl;
            }
        }

        return result;
    }

    /// <summary>Downloads a thumbnail image from Roblox's CDN (https only, at most 512 KB). Null on failure.</summary>
    public static async Task<byte[]?> DownloadThumbnailAsync(string url, CancellationToken ct = default)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps ||
                !(uri.Host.EndsWith(".rbxcdn.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".roblox.com", StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            using HttpResponseMessage response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 512 * 1024) return null;

            byte[] data = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            return data.Length is > 0 and <= 512 * 1024 ? data : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// v1.4 Region Sniper: asks gamejoin.roblox.com for a join ticket to one public server (the
    /// request the Roblox client itself makes before it connects; nothing is joined) and returns
    /// the server's game address, or null when Roblox did not hand out a ready join script (the
    /// server is full, closing, or the account cannot join it). Uses the account's cookie and its
    /// cached CSRF token; one web-gate operation per server.
    /// </summary>
    public static async Task<string?> ProbeServerAddressAsync(string cookie, long placeId, string jobId, CancellationToken ct = default)
    {
        cookie = (cookie ?? string.Empty).Trim();
        if (cookie.Length == 0 || placeId <= 0 || string.IsNullOrWhiteSpace(jobId)) return null;
        ThrowIfQuarantined(cookie);

        string payload = JsonSerializer.Serialize(new
        {
            placeId,
            gameId = jobId,
            isTeleport = false,
            gameJoinAttemptId = Guid.NewGuid().ToString()
        });

        string referer = "https://www.roblox.com/games/" + placeId + "/";

        string? body = await RunWebOperationAsync<string?>(async () =>
        {
            string? csrf = TryGetCachedCsrfToken(cookie);

            for (int attempt = 0; attempt < 2; attempt++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, GameJoinInstanceUrl)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json")
                };
                request.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
                if (!string.IsNullOrEmpty(csrf)) request.Headers.TryAddWithoutValidation("x-csrf-token", csrf);
                ApplyBrowserHeaders(request, referer);

                using HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false);
                ThrowIfPanicResponse(response, cookie, "gamejoin.roblox.com");

                if (response.StatusCode == HttpStatusCode.Forbidden && IsCsrfChallenge(response, out string? fresh) && attempt == 0)
                {
                    RemoveCachedCsrfToken(cookie);
                    csrf = fresh;
                    CacheCsrfToken(cookie, fresh);
                    continue;
                }

                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    QuarantineCookie(cookie, "401 Unauthorized from gamejoin.roblox.com");
                    throw new InvalidCookieException("Roblox rejected the account's cookie (401). It has been quarantined.");
                }

                return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false) : null;
            }

            return null;
        }, ct).ConfigureAwait(false);

        return body == null ? null : ParseJoinAddress(body);
    }

    /// <summary>joinScript.UdmuxEndpoints[0].Address, else joinScript.MachineAddress (an IPv4 address only).</summary>
    public static string? ParseJoinAddress(string body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("joinScript", out JsonElement script) || script.ValueKind != JsonValueKind.Object) return null;

            if (script.TryGetProperty("UdmuxEndpoints", out JsonElement endpoints) && endpoints.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement endpoint in endpoints.EnumerateArray())
                {
                    if (endpoint.TryGetProperty("Address", out JsonElement address) && IsIpv4(address.GetString())) return address.GetString();
                }
            }

            if (script.TryGetProperty("MachineAddress", out JsonElement machine) && IsIpv4(machine.GetString())) return machine.GetString();
        }
        catch (JsonException)
        {
            // No address.
        }

        return null;
    }

    private static bool IsIpv4(string? text) =>
        !string.IsNullOrWhiteSpace(text) && IPAddress.TryParse(text, out IPAddress? ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;
}
