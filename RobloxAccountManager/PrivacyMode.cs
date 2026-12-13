// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>
/// v3.0 Privacy Mode: the settings it turned off, as they were, so turning it off restores each one
/// exactly (saved in strap_settings.json while Privacy Mode is on).
/// </summary>
public sealed class PrivacyModeRestorePoint
{
    public DateTime EnabledUtc { get; set; } = DateTime.UtcNow;
    public bool StreamerPrivacy { get; set; }
    public bool OnlineRegionLookup { get; set; }
    public bool RichPresence { get; set; }
    public bool WebhookAlerts { get; set; }
    public bool CheckUpdatesOnStartup { get; set; }
}

/// <summary>
/// v3.0 Privacy Mode (idea #12): one switch that turns off everything that leaves the PC except
/// Roblox itself (ipinfo.io, Discord Rich Presence and webhooks, the automatic update check, the
/// public DNS resolvers of the DNS Benchmark) and hides aliases, usernames and place names on
/// screen. Form1 applies and restores the settings; this class is the network gate the
/// NetworkActivityHandler asks before every request, so the Network Activity Viewer proves that
/// nothing but Roblox (and a manual update check you start yourself) is contacted.
/// </summary>
public static class PrivacyMode
{
    private static readonly AsyncLocal<bool> ManualUpdate = new();

    /// <summary>Set by Form1 from StrapSettings.PrivacyModeOn (read by every request).</summary>
    public static bool Active { get; set; }

    /// <summary>
    /// Whether Privacy Mode refuses a request. Roblox is always allowed. The GitHub update check is
    /// refused unless the user pressed Check for Updates (AllowManualUpdateCheck); a release
    /// download only ever follows Update Now. ipinfo.io, Discord and any undocumented host are refused.
    /// </summary>
    public static bool Blocks(DocumentedHost? host, string clientFeature)
    {
        if (!Active) return false;
        if (host == null) return true;
        if (host.IsRoblox) return false;
        if (host.Owner == TrustCatalog.OwnerGitHub) return host.OffInPrivacyMode && !ManualUpdate.Value;
        return host.OffInPrivacyMode;
    }

    /// <summary>A manual update check (the user pressed the button): allowed in Privacy Mode for this async flow.</summary>
    public static IDisposable AllowManualUpdateCheck()
    {
        bool before = ManualUpdate.Value;
        ManualUpdate.Value = true;
        return new Scope(() => ManualUpdate.Value = before);
    }

    private sealed class Scope : IDisposable
    {
        private Action? _end;

        public Scope(Action end) => _end = end;

        public void Dispose()
        {
            _end?.Invoke();
            _end = null;
        }
    }

    /// <summary>Hides an alias, user name or place name while Privacy Mode is on ("YTZ***" style, like Streamer Privacy).</summary>
    public static string Mask(string? text)
    {
        if (string.IsNullOrEmpty(text) || !Active) return text ?? string.Empty;
        string t = text.Trim();
        return t.Length <= 3 ? t[..1] + "***" : t[..3] + "***";
    }

    /// <summary>What Privacy Mode turns off and hides (the confirmation, the page and the report).</summary>
    public static readonly IReadOnlyList<string> Effects = new[]
    {
        "Off: Discord Rich Presence",
        "Off: Discord webhook alerts",
        "Off: ipinfo.io server region lookups (the offline table still works)",
        "Off: the automatic update check (Check for Updates still works when you press it)",
        "Off: public DNS resolvers in the DNS Benchmark",
        "Hidden: account aliases, usernames, place names, JobIds and server IPs on screen",
        "Proved: Network Activity blocks and lists any other contact"
    };
}
