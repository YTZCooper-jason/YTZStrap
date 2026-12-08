using System.Net;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>Phase 5: a resolved Roblox "share" server link.</summary>
public sealed record ResolvedShareLink(long PlaceId, string LinkCode);

/// <summary>
/// Phase 5 (YTZStrap): resolves the newer roblox.com/share?code=...&amp;type=Server links (which
/// hide the private server link code) into a PlaceId and privateServerLinkCode, using the
/// account's own cookie, exactly like the Roblox website does when such a link is opened.
/// Runs through the same web gate, global cooldown and per-cookie CSRF cache as every other
/// Roblox web request here. Failures never quarantine the cookie (this is not the login
/// endpoint); a 429 or challenge still starts the global cooldown.
/// </summary>
public static partial class RobloxLauncher
{
    private const string ShareLinkResolveUrl = "https://apis.roblox.com/sharelinks/v1/resolve-link";

    /// <summary>
    /// Resolves a share code (from share?code=...) of type Server. Throws InvalidCookieException,
    /// HttpRequestException (with a readable message) or TaskCanceledException.
    /// </summary>
    public static Task<ResolvedShareLink> ResolveShareLinkAsync(string cookie, string shareCode, CancellationToken ct = default)
    {
        string token = (cookie ?? string.Empty).Trim();
        if (token.Length == 0) throw new InvalidCookieException("No cookie was provided.");

        ThrowIfQuarantined(token);
        string code = (shareCode ?? string.Empty).Trim();

        return RunWebOperationAsync(() => ResolveShareLinkCoreAsync(token, code, ct), ct);
    }

    private static HttpRequestMessage BuildShareLinkRequest(string cookie, string code, string? csrf)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, ShareLinkResolveUrl);
        request.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
        ApplyBrowserHeaders(request, "https://www.roblox.com/share?code=" + Uri.EscapeDataString(code) + "&type=Server");

        if (!string.IsNullOrEmpty(csrf))
        {
            request.Headers.TryAddWithoutValidation("x-csrf-token", csrf);
        }

        string body = JsonSerializer.Serialize(new { linkId = code, linkType = "Server" });
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return request;
    }

    private static async Task<ResolvedShareLink> ResolveShareLinkCoreAsync(string cookie, string code, CancellationToken ct)
    {
        string? csrf = TryGetCachedCsrfToken(cookie);

        for (int attempt = 0; attempt < 2; attempt++)
        {
            using HttpRequestMessage request = BuildShareLinkRequest(cookie, code, csrf);
            using HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false);

            ThrowIfPanicResponse(response, cookie, "apis.roblox.com/sharelinks");

            if (response.StatusCode == HttpStatusCode.Forbidden && IsCsrfChallenge(response, out string? fresh) &&
                !string.IsNullOrEmpty(fresh) && attempt == 0)
            {
                RemoveCachedCsrfToken(cookie);
                CacheCsrfToken(cookie, fresh);
                csrf = fresh;
                continue;
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                throw new InvalidCookieException("Roblox did not accept this account's cookie for the share link (401).");
            }

            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"Roblox could not resolve the share link ({(int)response.StatusCode} {response.ReasonPhrase}).");
            }

            return ParseShareLinkResponse(text);
        }

        throw new HttpRequestException("Roblox kept refusing the share link request (CSRF).");
    }

    /// <summary>
    /// Reads privateServerInviteData { status, placeId, linkCode } from the resolve-link
    /// response. Throws HttpRequestException with Roblox's status when the link is not usable.
    /// </summary>
    internal static ResolvedShareLink ParseShareLinkResponse(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);

            if (!document.RootElement.TryGetProperty("privateServerInviteData", out JsonElement invite) ||
                invite.ValueKind != JsonValueKind.Object)
            {
                throw new HttpRequestException("That share link is not a private server link.");
            }

            string status = invite.TryGetProperty("status", out JsonElement s) && s.ValueKind == JsonValueKind.String
                ? s.GetString() ?? string.Empty
                : string.Empty;

            if (status.Length > 0 && !status.Equals("Valid", StringComparison.OrdinalIgnoreCase))
            {
                throw new HttpRequestException("Roblox says this private server link is " + status +
                                               " (expired, revoked or not allowed for this account).");
            }

            long placeId = invite.TryGetProperty("placeId", out JsonElement p) && p.TryGetInt64(out long place) ? place : 0;
            string linkCode = invite.TryGetProperty("linkCode", out JsonElement l) && l.ValueKind == JsonValueKind.String
                ? l.GetString() ?? string.Empty
                : string.Empty;

            if (placeId <= 0 || linkCode.Length == 0)
            {
                throw new HttpRequestException("Roblox did not return a place and link code for this share link.");
            }

            return new ResolvedShareLink(placeId, linkCode);
        }
        catch (JsonException)
        {
            throw new HttpRequestException("Roblox returned an unreadable answer for the share link.");
        }
    }
}
