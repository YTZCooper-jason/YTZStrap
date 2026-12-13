// === PART 1 OF 1: START ===
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>
/// Posts alerts to a Discord webhook as an embed. Alerts are best effort: an empty or invalid
/// URL, an offline network or a Discord error is swallowed and never throws, so a failed
/// alert can never break the app.
/// </summary>
public static class WebhookNotifier
{
    private const int MaxTitleLength = 256;
    private const int MaxMessageLength = 4000;
    private const int MaxColor = 0xFFFFFF;
    private const int MaxFieldValueLength = 1024;

    private static readonly HttpClient Http = new(NetworkActivityHandler.Wrap(new HttpClientHandler(), TrustCatalog.FeatureWebhooks)) { Timeout = TimeSpan.FromSeconds(10) }; // v3.0: Network Activity

    /// <summary>
    /// Useful embed colors.
    /// </summary>
    public const int ColorInfo = 0x3498DB;
    public const int ColorSuccess = 0x2ECC71;
    public const int ColorWarning = 0xF1C40F;
    public const int ColorError = 0xE74C3C;

    // v2.4: Heartbeat colors: green when every cookie is healthy, orange when any is quarantined.
    public const int ColorHeartbeatHealthy = 3066993;
    public const int ColorHeartbeatQuarantine = 15105570;

    /// <summary>
    /// True when the text looks like a Discord webhook address (https, discord.com or
    /// discordapp.com, /api/webhooks/...). Other addresses are refused so a mistyped or
    /// malicious URL can never receive your alerts.
    /// </summary>
    public static bool IsValidWebhookUrl(string? webhookUrl)
    {
        if (string.IsNullOrWhiteSpace(webhookUrl) ||
            !Uri.TryCreate(webhookUrl.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        string host = uri.Host.ToLowerInvariant();
        bool discordHost =
            host == "discord.com" || host.EndsWith(".discord.com", StringComparison.Ordinal) ||
            host == "discordapp.com" || host.EndsWith(".discordapp.com", StringComparison.Ordinal);

        return uri.Scheme == Uri.UriSchemeHttps &&
               discordHost &&
               uri.AbsolutePath.StartsWith("/api/webhooks/", StringComparison.OrdinalIgnoreCase);
    }

    private static string Truncate(string? text, int max)
    {
        string value = text ?? string.Empty;
        return value.Length <= max ? value : value.Substring(0, max - 3) + "...";
    }

    /// <summary>
    /// Sends an embed with a title, a message and a color (a decimal number such as 3066993,
    /// 0 to 16777215). Mentions are disabled, so a message can never ping @everyone. Never
    /// throws; failures are ignored.
    /// </summary>
    public static async Task SendDiscordAlertAsync(
        string webhookUrl, string title, string message, int colorDecimal)
    {
        try
        {
            if (!IsValidWebhookUrl(webhookUrl))
            {
                return;
            }

            var payload = new
            {
                username = AppBrand.Name,
                allowed_mentions = new { parse = Array.Empty<string>() },
                embeds = new[]
                {
                    new
                    {
                        title = Truncate(title, MaxTitleLength),
                        description = Truncate(message, MaxMessageLength),
                        color = Math.Clamp(colorDecimal, 0, MaxColor),
                        timestamp = DateTime.UtcNow.ToString("o")
                    }
                }
            };

            string json = JsonSerializer.Serialize(payload);

            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await Http.PostAsync(webhookUrl.Trim(), content);

            // A rejected or rate-limited alert is ignored on purpose.
        }
        catch
        {
            // Offline, timed out or any other problem: alerts are best effort.
        }
    }

    /// <summary>
    /// v2.4: Posts the periodic "📊 Farm Status Heartbeat" embed: online accounts, combined RAM,
    /// the longest-running session, quarantined cookies and the next rolling restart. Green
    /// (3066993) when no cookie is quarantined, orange (15105570) otherwise. Returns at once for
    /// a blank or non-Discord URL. Mentions are disabled. Never throws; failures are ignored.
    /// </summary>
    public static async Task SendFarmHeartbeatAsync(
        string webhookUrl,
        int onlineCount,
        int totalCount,
        long totalRamMb,
        string longestUptimeAlias,
        string longestUptimeFormatted,
        int quarantinedCount,
        string nextRestartSummary)
    {
        if (string.IsNullOrWhiteSpace(webhookUrl))
        {
            return;
        }

        try
        {
            if (!IsValidWebhookUrl(webhookUrl))
            {
                return;
            }

            int online = Math.Max(0, onlineCount);
            int total = Math.Max(online, Math.Max(0, totalCount));
            long ramMb = Math.Max(0L, totalRamMb);
            int quarantined = Math.Max(0, quarantinedCount);

            string uptime = string.IsNullOrWhiteSpace(longestUptimeFormatted)
                ? "00:00:00"
                : longestUptimeFormatted.Trim();

            string longestSession = string.IsNullOrWhiteSpace(longestUptimeAlias)
                ? "None"
                : $"{longestUptimeAlias.Trim()} ({uptime})";

            string nextRestart = string.IsNullOrWhiteSpace(nextRestartSummary)
                ? "Disabled"
                : nextRestartSummary.Trim();

            var payload = new
            {
                username = AppBrand.Name,
                allowed_mentions = new { parse = Array.Empty<string>() },
                embeds = new[]
                {
                    new
                    {
                        title = "📊 Farm Status Heartbeat",
                        color = quarantined == 0 ? ColorHeartbeatHealthy : ColorHeartbeatQuarantine,
                        timestamp = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                        fields = new[]
                        {
                            HeartbeatField("Online Accounts",
                                $"{online.ToString(CultureInfo.InvariantCulture)} / {total.ToString(CultureInfo.InvariantCulture)}"),
                            HeartbeatField("Combined RAM",
                                $"{ramMb.ToString("N0", CultureInfo.InvariantCulture)} MB"),
                            HeartbeatField("Longest Session", longestSession),
                            HeartbeatField("Quarantined Cookies",
                                quarantined.ToString(CultureInfo.InvariantCulture)),
                            HeartbeatField("Next Rolling Restart", nextRestart)
                        }
                    }
                }
            };

            string json = JsonSerializer.Serialize(payload);

            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await Http.PostAsync(webhookUrl.Trim(), content);

            // A rejected or rate-limited heartbeat is ignored on purpose; the next one follows.
        }
        catch
        {
            // Offline, timed out or any other problem: heartbeats are best effort.
        }
    }

    // =====================================================================
    // Phase 8: rich alerts (disconnect / freeze, Auto-Rejoin recovery, group launch)
    // =====================================================================

    public const int ColorFrozen = 0x5DADE2;
    public const int ColorRecovered = 0x10B981; // StrapPalette.Emerald

    private static readonly System.Text.RegularExpressions.Regex RobloxCookieRegex = new(
        @"_\|WARNING:-DO-NOT-SHARE-THIS[^\s""']*",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly System.Text.RegularExpressions.Regex CookieAssignmentRegex = new(
        @"(\.ROBLOSECURITY|ROBLOSECURITY|x-csrf-token|authorization|auth[_-]?ticket|ticket)\s*[=:]\s*[^\s;,""']+",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Long unbroken base64 / hex runs (cookies, tickets, DPAPI blobs). JobIds (GUIDs) are shorter.
    private static readonly System.Text.RegularExpressions.Regex LongTokenRegex = new(
        @"[A-Za-z0-9+/=_\-]{64,}",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Removes anything that looks like a Roblox cookie, auth ticket, CSRF token or other long
    /// secret from text that is about to leave the machine. Applied to every rich alert field.
    /// </summary>
    public static string ScrubSecrets(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        string value = RobloxCookieRegex.Replace(text, "[redacted]");
        value = CookieAssignmentRegex.Replace(value, m => m.Groups[1].Value + "=[redacted]");
        value = LongTokenRegex.Replace(value, "[redacted]");
        return value;
    }

    /// <summary>
    /// Phase 8: posts an embed with a title, a description, inline fields and a footer (the
    /// app credit). v1.1: the title carries the YTZStrap brand. Every string passes
    /// ScrubSecrets first; mentions are disabled. Returns null on success or a short reason on
    /// failure (for the Test Webhook button). Never throws.
    /// </summary>
    public static async Task<string?> SendRichAlertAsync(
        string webhookUrl, string title, string description, int color,
        IReadOnlyList<(string Name, string Value, bool Inline)> fields, string? footer = null)
    {
        try
        {
            if (!IsValidWebhookUrl(webhookUrl))
            {
                return "That is not a Discord webhook URL (https://discord.com/api/webhooks/...).";
            }

            var payload = new RichPayload(
                AppBrand.Name,
                new RichMentions(Array.Empty<string>()),
                new[]
                {
                    new RichEmbed(
                        Truncate(ScrubSecrets(title.Contains(AppBrand.Name, StringComparison.Ordinal)
                            ? title
                            : AppBrand.Name + "  ·  " + title), MaxTitleLength),
                        Truncate(ScrubSecrets(description), MaxMessageLength),
                        Math.Clamp(color, 0, MaxColor),
                        DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                        fields.Take(25)
                            .Select(f => HeartbeatField(Truncate(ScrubSecrets(f.Name), MaxTitleLength), ScrubSecrets(f.Value)) with { Inline = f.Inline })
                            .ToArray(),
                        new RichFooter(Truncate(ScrubSecrets(footer ?? AppBrand.Name + " " + AppBrand.DisplayVersion + "  ·  " + AppBrand.Credit), 2048)))
                });

            string json = JsonSerializer.Serialize(payload);

            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await Http.PostAsync(webhookUrl.Trim(), content);

            if (response.IsSuccessStatusCode) return null;

            return (int)response.StatusCode == 429
                ? "Discord rate-limited the webhook; try again in a minute."
                : "Discord answered " + (int)response.StatusCode + " " + response.ReasonPhrase + ".";
        }
        catch (Exception ex)
        {
            return "Could not reach Discord: " + ex.Message;
        }
    }

    private sealed record RichPayload(
        [property: System.Text.Json.Serialization.JsonPropertyName("username")] string Username,
        [property: System.Text.Json.Serialization.JsonPropertyName("allowed_mentions")] RichMentions AllowedMentions,
        [property: System.Text.Json.Serialization.JsonPropertyName("embeds")] RichEmbed[] Embeds);

    private sealed record RichMentions(
        [property: System.Text.Json.Serialization.JsonPropertyName("parse")] string[] Parse);

    private sealed record RichEmbed(
        [property: System.Text.Json.Serialization.JsonPropertyName("title")] string Title,
        [property: System.Text.Json.Serialization.JsonPropertyName("description")] string Description,
        [property: System.Text.Json.Serialization.JsonPropertyName("color")] int Color,
        [property: System.Text.Json.Serialization.JsonPropertyName("timestamp")] string Timestamp,
        [property: System.Text.Json.Serialization.JsonPropertyName("fields")] HeartbeatEmbedField[] Fields,
        [property: System.Text.Json.Serialization.JsonPropertyName("footer")] RichFooter Footer);

    private sealed record RichFooter(
        [property: System.Text.Json.Serialization.JsonPropertyName("text")] string Text);

    /// <summary>
    /// One embed field. Discord rejects an empty value, so blank text becomes "-".
    /// </summary>
    private static HeartbeatEmbedField HeartbeatField(string name, string value)
    {
        string text = string.IsNullOrWhiteSpace(value) ? "-" : value;
        return new HeartbeatEmbedField(name, Truncate(text, MaxFieldValueLength), false);
    }

    // Serialized as { "name": ..., "value": ..., "inline": ... }.
    private sealed record HeartbeatEmbedField(
        [property: System.Text.Json.Serialization.JsonPropertyName("name")] string Name,
        [property: System.Text.Json.Serialization.JsonPropertyName("value")] string Value,
        [property: System.Text.Json.Serialization.JsonPropertyName("inline")] bool Inline);
}
// === PART 1 OF 1: END ===