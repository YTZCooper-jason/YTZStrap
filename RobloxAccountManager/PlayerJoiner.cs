// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RobloxAccountManager;

/// <summary>v1.9: one Roblox user found by name or id.</summary>
public sealed record RobloxUserInfo(long UserId, string Name, string DisplayName);

/// <summary>v1.9: where a user is right now (Roblox Presence API).</summary>
public sealed record RobloxPresenceInfo(long UserId, int PresenceType, string LastLocation, long PlaceId, string? JobId)
{
    public bool InGame => PresenceType == 2;
}

/// <summary>v1.9: what Join Friend / Player resolved.</summary>
public sealed record PlayerJoinPlan(RobloxUserInfo User, RobloxPresenceInfo? Presence, LaunchTarget? Target, string Note);

/// <summary>
/// v1.9: 1-Click "Join Friend / Player". Looks a Roblox username (or UserId) up with Roblox's
/// official Users API, reads where that user is with the official Presence API, and joins the
/// exact server (PlaceId + JobId) when Roblox shares it with the signed-in account (their joins are
/// public / you are friends). Otherwise it falls back to Roblox's own follow-user join, which
/// applies the same privacy rules on Roblox's side. Every request goes through the app-wide web gate,
/// panic cooldown and cookie quarantine (RobloxLauncher.RunWebOperationAsync).
/// </summary>
public static class PlayerJoiner
{
    private static readonly Regex NameRegex = new("^[A-Za-z0-9_]{3,20}$", RegexOptions.CultureInvariant);

    /// <summary>
    /// "@Name", "Name", "user:Name", a numeric UserId or a roblox.com/users/&lt;id&gt;/profile link.
    /// Returns the name or id to look up, or null when text is not a player reference.
    /// </summary>
    public static string? ParsePlayerReference(string? text, bool requirePrefix)
    {
        string s = (text ?? string.Empty).Trim();
        if (s.Length == 0) return null;

        Match profile = Regex.Match(s, @"roblox\.com/users/(\d{1,19})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (profile.Success) return profile.Groups[1].Value;

        bool prefixed = false;
        if (s.StartsWith('@'))
        {
            s = s[1..];
            prefixed = true;
        }
        else if (s.StartsWith("user:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("player:", StringComparison.OrdinalIgnoreCase))
        {
            s = s[(s.IndexOf(':') + 1)..].Trim();
            prefixed = true;
        }

        if (requirePrefix && !prefixed) return null;
        if (long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out long id) && id > 0) return s;
        return NameRegex.IsMatch(s) ? s : null;
    }

    /// <summary>
    /// Resolves who and where. cookie (may be null) is the account that will join: with it Roblox
    /// shares the JobId of friends / public joins. Throws on network errors and the global cooldown.
    /// </summary>
    public static async Task<PlayerJoinPlan> ResolveAsync(string reference, string? cookie, CancellationToken ct = default)
    {
        RobloxUserInfo user = await RobloxLauncher.LookupUserAsync(reference, ct).ConfigureAwait(false)
                              ?? throw new InvalidOperationException("No Roblox user is called \"" + reference + "\".");

        RobloxPresenceInfo? presence = await RobloxLauncher.GetPresenceAsync(user.UserId, cookie, ct).ConfigureAwait(false);
        string who = string.Equals(user.DisplayName, user.Name, StringComparison.OrdinalIgnoreCase) || user.DisplayName.Length == 0
            ? "@" + user.Name
            : user.DisplayName + " (@" + user.Name + ")";

        if (presence == null || !presence.InGame)
        {
            string where = presence == null ? "unknown" : presence.PresenceType switch
            {
                1 => "online on the website",
                3 => "in Roblox Studio",
                4 => "invisible",
                _ => "offline"
            };

            return new PlayerJoinPlan(user, presence, null, who + " is not in a game right now (" + where + ").");
        }

        if (presence.PlaceId > 0 && !string.IsNullOrWhiteSpace(presence.JobId))
        {
            return new PlayerJoinPlan(user, presence, LaunchTarget.ForJob(presence.PlaceId, presence.JobId!.Trim()),
                "Joining " + who + "'s server" + (presence.LastLocation.Length > 0 ? " in " + presence.LastLocation : string.Empty) + ".");
        }

        // In a game, but Roblox did not share the server: let Roblox's follow join decide.
        return new PlayerJoinPlan(user, presence, cookie == null ? null : LaunchTarget.Follow(user.UserId),
            cookie == null
                ? who + " is in a game, but Roblox only shares the server with a signed-in account. Pick an account, or open the profile."
                : who + " is in a game; Roblox did not share the server, so Roblox's own follow join is used (it works when their joins are open to you).");
    }

    public static string ProfileUrl(long userId) =>
        "https://www.roblox.com/users/" + userId.ToString(CultureInfo.InvariantCulture) + "/profile";
}

/// <summary>v1.9: Users &amp; Presence API calls, a Solo Strap Main flag and a place context for launches made outside an account.</summary>
public static partial class RobloxLauncher
{
    private const string UsernamesUrl = "https://users.roblox.com/v1/usernames/users";
    private const string PresenceUrl = "https://presence.roblox.com/v1/presence/users";

    private static int _soloMainLaunches;

    /// <summary>
    /// v1.9: set by the app while Solo Strap is the active mode. Every client StartClient starts
    /// then is recorded in ProcessTuner's protected Main-PID set (never purged, throttled,
    /// minimized, tiled or muted).
    /// </summary>
    public static bool SoloMainLaunches
    {
        get => Volatile.Read(ref _soloMainLaunches) == 1;
        set => Volatile.Write(ref _soloMainLaunches, value ? 1 : 0);
    }

    /// <summary>
    /// v1.9: a Main launch context for one PlaceId (browser links and the default client), so the
    /// per-place Flag Pack bindings and Per-Game Profiles apply to launches made without an account.
    /// </summary>
    public static void SetPlaceContext(long placeId)
    {
        CurrentLaunchContext.Value = placeId > 0 ? new LaunchContextInfo(string.Empty, "Main", true, placeId) : null;
    }

    /// <summary>v1.9: users.roblox.com lookup by username (POST v1/usernames/users) or by id (GET v1/users/{id}). No cookie is sent.</summary>
    public static async Task<RobloxUserInfo?> LookupUserAsync(string reference, CancellationToken ct = default)
    {
        reference = (reference ?? string.Empty).Trim().TrimStart('@');
        if (reference.Length == 0) return null;

        bool byId = long.TryParse(reference, NumberStyles.None, CultureInfo.InvariantCulture, out long id) && id > 0;

        string? body = await RunWebOperationAsync<string?>(async () =>
        {
            using var request = byId
                ? new HttpRequestMessage(HttpMethod.Get, "https://users.roblox.com/v1/users/" + id.ToString(CultureInfo.InvariantCulture))
                : new HttpRequestMessage(HttpMethod.Post, UsernamesUrl)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new { usernames = new[] { reference }, excludeBannedUsers = true }),
                        Encoding.UTF8, "application/json")
                };
            ApplyBrowserHeaders(request);

            using HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            ThrowIfPanicResponse(response, string.Empty, "users.roblox.com");
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException("Roblox user lookup failed: " + (int)response.StatusCode + " " + response.ReasonPhrase);
            }

            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        if (body == null) return null;

        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement user = document.RootElement;
        if (!byId)
        {
            if (!user.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0) return null;
            user = data[0];
        }

        long userId = user.TryGetProperty("id", out JsonElement idElement) && idElement.TryGetInt64(out long value) ? value : 0;
        if (userId <= 0) return null;

        string name = user.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? string.Empty : string.Empty;
        string display = user.TryGetProperty("displayName", out JsonElement d) ? d.GetString() ?? string.Empty : string.Empty;
        return new RobloxUserInfo(userId, name, display);
    }

    /// <summary>
    /// v1.9: presence.roblox.com (POST v1/presence/users). With a cookie, Roblox includes the
    /// PlaceId and JobId (gameId) when that account may see them; the x-csrf-token handshake is
    /// done inside the same web operation. Null when Roblox returns nothing for the user.
    /// </summary>
    public static async Task<RobloxPresenceInfo?> GetPresenceAsync(long userId, string? cookie, CancellationToken ct = default)
    {
        cookie = string.IsNullOrWhiteSpace(cookie) ? null : cookie.Trim();
        if (cookie != null && IsCookieQuarantined(cookie)) cookie = null;

        string? body = await RunWebOperationAsync<string?>(async () =>
        {
            string? csrf = cookie == null ? null : TryGetCachedCsrfToken(cookie);

            for (int attempt = 0; attempt < 2; attempt++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, PresenceUrl)
                {
                    Content = new StringContent("{\"userIds\":[" + userId.ToString(CultureInfo.InvariantCulture) + "]}", Encoding.UTF8, "application/json")
                };
                ApplyBrowserHeaders(request);
                if (cookie != null) request.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
                if (csrf != null) request.Headers.TryAddWithoutValidation("x-csrf-token", csrf);

                using HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false);
                ThrowIfPanicResponse(response, cookie ?? string.Empty, "presence.roblox.com");

                if (response.StatusCode == HttpStatusCode.Forbidden && IsCsrfChallenge(response, out string? fresh) && attempt == 0)
                {
                    csrf = fresh;
                    if (cookie != null) CacheCsrfToken(cookie, fresh);
                    continue;
                }

                if (response.StatusCode == HttpStatusCode.Unauthorized && cookie != null)
                {
                    QuarantineCookie(cookie, "401 Unauthorized from presence.roblox.com");
                    return null;
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new HttpRequestException("Roblox presence lookup failed: " + (int)response.StatusCode + " " + response.ReasonPhrase);
                }

                return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }

            return null;
        }, ct).ConfigureAwait(false);

        if (body == null) return null;

        using JsonDocument document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("userPresences", out JsonElement list) || list.ValueKind != JsonValueKind.Array) return null;

        foreach (JsonElement p in list.EnumerateArray())
        {
            long id = p.TryGetProperty("userId", out JsonElement u) && u.TryGetInt64(out long uid) ? uid : 0;
            if (id != userId) continue;

            int type = p.TryGetProperty("userPresenceType", out JsonElement t) && t.TryGetInt32(out int pt) ? pt : 0;
            string location = p.TryGetProperty("lastLocation", out JsonElement l) && l.ValueKind == JsonValueKind.String ? l.GetString() ?? string.Empty : string.Empty;
            long place = p.TryGetProperty("placeId", out JsonElement pl) && pl.ValueKind == JsonValueKind.Number && pl.TryGetInt64(out long pid) ? pid : 0;
            if (place <= 0 && p.TryGetProperty("rootPlaceId", out JsonElement rp) && rp.ValueKind == JsonValueKind.Number && rp.TryGetInt64(out long root)) place = root;
            string? job = p.TryGetProperty("gameId", out JsonElement g) && g.ValueKind == JsonValueKind.String ? g.GetString() : null;
            return new RobloxPresenceInfo(id, type, location, place, job);
        }

        return null;
    }
}
