// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>v1.6: what the Account Status snapshot learned about one account (read only).</summary>
public sealed record RobloxAccountSnapshot(bool? CookieValid, long UserId, string Name, DateTime? CreatedUtc, bool? Premium);

/// <summary>
/// v1.6 Account Status &amp; Cookie Health Snapshot. Read-only web calls through the same app-wide
/// web gate (one at a time, 2.5-4.5 s apart), panic cooldown and cookie quarantine as everything else:
/// - users.roblox.com/v1/users/authenticated with the account's own cookie: is the cookie accepted?
/// - users.roblox.com/v1/users/{id}: the public profile (created date). Sent without any cookie.
/// - premiumfeatures.roblox.com/v1/users/{id}/validate-membership with the account's own cookie
///   (Premium, only when Roblox answers).
/// </summary>
public static partial class RobloxLauncher
{
    public static async Task<RobloxAccountSnapshot> GetAccountSnapshotAsync(string cookie, CancellationToken ct = default)
    {
        cookie = (cookie ?? string.Empty).Trim();
        if (cookie.Length == 0 || IsCookieQuarantined(cookie)) return new RobloxAccountSnapshot(false, 0, string.Empty, null, null);

        // 1. Is the cookie accepted (and whose is it)?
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
                    QuarantineCookie(cookie, (int)response.StatusCode + " from users.roblox.com (account status)");
                }

                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException("Unexpected response from Roblox: " + (int)response.StatusCode + " " + response.ReasonPhrase);
            }

            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        if (body == null) return new RobloxAccountSnapshot(false, 0, string.Empty, null, null);

        long userId;
        string name;
        using (JsonDocument document = JsonDocument.Parse(body))
        {
            JsonElement root = document.RootElement;
            userId = root.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long value) ? value : 0;
            name = root.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? string.Empty : string.Empty;
        }

        if (userId <= 0) return new RobloxAccountSnapshot(true, 0, name, null, null);

        // 2. Public profile: created date (no cookie sent).
        DateTime? created = null;
        try
        {
            created = await RunWebOperationAsync<DateTime?>(async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://users.roblox.com/v1/users/" + userId.ToString(CultureInfo.InvariantCulture));
                ApplyBrowserHeaders(request);
                using HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false);
                ThrowIfPanicResponse(response, cookie, "users.roblox.com");
                if (!response.IsSuccessStatusCode) return null;

                using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                return document.RootElement.TryGetProperty("created", out JsonElement c) && c.ValueKind == JsonValueKind.String &&
                       DateTime.TryParse(c.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime when)
                    ? when
                    : null;
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            // Optional.
        }

        // 3. Premium (only when Roblox answers true / false).
        bool? premium = null;
        try
        {
            premium = await RunWebOperationAsync<bool?>(async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get,
                    "https://premiumfeatures.roblox.com/v1/users/" + userId.ToString(CultureInfo.InvariantCulture) + "/validate-membership");
                request.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
                ApplyBrowserHeaders(request);
                using HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false);
                ThrowIfPanicResponse(response, cookie, "premiumfeatures.roblox.com");
                if (!response.IsSuccessStatusCode) return null;

                string text = (await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).Trim();
                return bool.TryParse(text, out bool value) ? value : null;
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            // Optional.
        }

        return new RobloxAccountSnapshot(true, userId, name, created, premium);
    }
}
