// === Models.cs | PART 1 OF 1: START ===
using System;
using System.Text.Json.Serialization;

namespace RobloxAccountManager;

/// <summary>
/// One saved Roblox account.
/// The JSON name of EncryptedCookie is still "EncryptedToken", so an existing accounts.json
/// (plain or inside a password-encrypted file) loads unchanged.
/// </summary>
public sealed class SavedAccount
{
    public string Alias { get; set; } = string.Empty;

    // Base64 of the DPAPI-protected .ROBLOSECURITY cookie.
    [JsonPropertyName("EncryptedToken")]
    public string EncryptedCookie { get; set; } = string.Empty;

    // Optional group label (for example "Farm A"). Empty means ungrouped.
    public string GroupTag { get; set; } = string.Empty;

    // Older files have no IsMain property; it simply defaults to false.
    public bool IsMain { get; set; } = false;

    // Optional per-account launch overrides. Blank means "use the Launcher tab's values".
    // CustomPlaceId is a numeric place id as text; CustomPrivateLink is a private server share
    // link or a raw link code. Older files have neither and load as blank.
    public string CustomPlaceId { get; set; } = string.Empty;
    public string CustomPrivateLink { get; set; } = string.Empty;

    // v2.4: Optional per-account macro text. Blank means "use the global LastMacroText".
    // Older files have no value and load as blank.
    public string CustomMacroText { get; set; } = string.Empty;

    // v2.5: A stable 10-digit browser tracker ID, so each account keeps looking like the same
    // browser across sessions. 0 means "not assigned yet"; StorageManager assigns a unique one
    // when accounts are loaded or saved. Older files have no value and load as 0.
    public long BrowserTrackerId { get; set; } = 0;

    /// <summary>
    /// Old name for EncryptedCookie, so code written before the rename still compiles.
    /// Not written to JSON.
    /// </summary>
    [JsonIgnore]
    public string EncryptedToken
    {
        get => EncryptedCookie;
        set => EncryptedCookie = value;
    }

    public SavedAccount Clone()
    {
        return new SavedAccount
        {
            Alias = Alias,
            EncryptedCookie = EncryptedCookie,
            GroupTag = GroupTag,
            IsMain = IsMain,
            CustomPlaceId = CustomPlaceId,
            CustomPrivateLink = CustomPrivateLink,
            CustomMacroText = CustomMacroText,
            BrowserTrackerId = BrowserTrackerId
        };
    }
}

/// <summary>
/// One saved game. The JSON name of PrivateLink is still "PrivateServer", so an existing
/// games.json loads unchanged.
/// </summary>
public sealed class SavedGame
{
    public string Name { get; set; } = string.Empty;
    public long PlaceId { get; set; }

    // Optional: a private server share link or a raw link code, stored as entered.
    [JsonPropertyName("PrivateServer")]
    public string PrivateLink { get; set; } = string.Empty;

    // Optional: a specific server instance (JobId, a GUID) to join. Empty means any server.
    public string JobId { get; set; } = string.Empty;

    /// <summary>
    /// Old name for PrivateLink, so code written before the rename still compiles.
    /// Not written to JSON.
    /// </summary>
    [JsonIgnore]
    public string PrivateServer
    {
        get => PrivateLink;
        set => PrivateLink = value;
    }

    public SavedGame Clone()
    {
        return new SavedGame
        {
            Name = Name,
            PlaceId = PlaceId,
            PrivateLink = PrivateLink,
            JobId = JobId
        };
    }
}

/// <summary>
/// A saved player to follow (Follow User ID launches). Saved in players.json, a plain JSON
/// array of these, separate from games.json so the existing games.json format is untouched.
/// </summary>
public sealed class SavedPlayer
{
    // A label for the list, for example the player's Roblox username.
    public string PlayerName { get; set; } = string.Empty;

    // The numeric Roblox user id used by Follow User ID launches.
    public long UserId { get; set; }

    public SavedPlayer Clone()
    {
        return new SavedPlayer
        {
            PlayerName = PlayerName,
            UserId = UserId
        };
    }
}

/// <summary>
/// App preferences stored in settings.json. Missing properties get their defaults,
/// so older or hand-edited files still load.
/// </summary>
public sealed class AppSettings
{
    public bool DarkMode { get; set; } = false;
    public bool MinimizeToTray { get; set; } = false;

    // Seconds to wait between accounts during "Launch All Alts" (2 to 15).
    // v2.3: default raised from 5 to 6 so batch launches stay well clear of Roblox's auth rate limits.
    public int LaunchDelaySeconds { get; set; } = 6;

    // Anti-AFK interval in minutes (1 to 15).
    public int AntiAfkMinutes { get; set; } = 15;

    // Global kill switch hotkey: F1 to F12, Pause, End or Delete.
    public string KillSwitchKey { get; set; } = "F6";

    // v2.3: Whether the kill switch hotkey is armed. On by default, so a panic close is always
    // one key press away. Older files have no value and load as true.
    // v2.7: also part of the full toggle persistence set below (kept here, declared once).
    public bool EnableKillSwitch { get; set; } = true;

    // Minimize alt accounts' windows automatically after they launch.
    public bool AutoMinimizeAlts { get; set; } = false;

    // Discord alerts (see WebhookNotifier). The URL stays blank until you set one.
    public string DiscordWebhookUrl { get; set; } = string.Empty;
    public bool EnableWebhookAlerts { get; set; } = false;

    // Global hotkey that broadcasts the saved macro to every Roblox window: F1 to F12, Pause,
    // End or Delete. It must differ from KillSwitchKey.
    public string MacroHotkey { get; set; } = "F7";

    // The last macro text you used, so it is still there next time.
    public string LastMacroText { get; set; } = string.Empty;

    // LEGACY: the old settings.json startup password hash. The password lock now lives in the
    // encryption of accounts.json. These are only kept so the existing StorageManager and
    // Form1 code still compiles; delete them together with the legacy methods later.
    public string PasswordSalt { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;

    // v2.2: Rolling restart. Every N hours each running client is closed and relaunched, one
    // at a time. 0 disables it.
    public int RollingRestartHours { get; set; } = 4;

    // v2.2: Leave the account marked IsMain out of rolling restarts.
    public bool ExcludeMainFromRestart { get; set; } = true;

    // v2.2: Scheduled macro. Broadcasts LastMacroText every N seconds while
    // EnableScheduledMacro is on. 0 disables it.
    public int MacroIntervalSeconds { get; set; } = 0;
    public bool EnableScheduledMacro { get; set; } = false;

    // v2.2: Let the Roblox client update itself when a new version is required.
    public bool AutoUpdateClient { get; set; } = true;

    // v2.4: Discord heartbeat. Every N hours a farm summary is posted to DiscordWebhookUrl.
    // 0 disables it.
    public int DiscordHeartbeatHours { get; set; } = 0;

    // v2.4: When on, alt accounts automatically follow the IsMain account when it joins or
    // switches servers.
    public bool EnableFollowMainSync { get; set; } = false;

    // v2.4: Delete Roblox .log files older than 48 hours.
    public bool AutoPruneRobloxLogs { get; set; } = true;

    // v2.4: Save one encrypted snapshot a day in Backups\ and keep the 5 most recent
    // (see StorageManager.RunDailyBackupRotation).
    public bool AutoDailyBackup { get; set; } = true;

    // v2.6: Session schedule. When on, the farm keeps a randomized daily window: alts ramp up
    // in a staggered way from ScheduleStartHour and wind down in a staggered way from
    // ScheduleStopHour, instead of running 24/7. Off by default.
    public bool EnableSessionSchedule { get; set; } = false;

    // v2.6: Local hour (0 to 23) when the farm begins its staggered ramp-up.
    public int ScheduleStartHour { get; set; } = 8;

    // v2.6: Local hour (0 to 23) when the farm begins its staggered wind-down.
    public int ScheduleStopHour { get; set; } = 23;

    // v2.6: When on, an individual alt occasionally takes a 15 to 30 minute offline break, so
    // accounts do not flatline online 24/7. Off by default.
    public bool EnableRandomCoffeeBreaks { get; set; } = false;

    // ---------- v2.7: every toggle persists across restarts ----------
    // Older settings.json files have none of these and load with the defaults below.
    // EnableKillSwitch (v2.3, above) belongs to this set too.

    // v2.7: Eco Mode (EcoQoS, BelowNormal priority, working set cap) for alt clients.
    public bool EnableEcoMode { get; set; } = true;

    // v2.7: Shrink alt windows to their compact micro-window size automatically.
    public bool EnableAutoShrink { get; set; } = true;

    // v2.7: Rejoin a client automatically after it disconnects or crashes.
    public bool EnableAutoRejoin { get; set; } = false;

    // v2.7: The scheduled per-account Anti-AFK pulse.
    public bool EnableAntiAfk { get; set; } = true;

    // v2.7: Pause new alt launches and rejoins while total system RAM use is above 92%.
    public bool AutoThrottleHighRam { get; set; } = true;

    // v2.7: Place shrunk or tiled alt micro-windows on the second monitor when one exists.
    public bool SendAltsToSecondaryMonitor { get; set; } = false;

    // v2.7: Give each alt a different public server (JobId) during batch launches.
    public bool SpreadAcrossServers { get; set; } = false;
}

/// <summary>
/// v2.7: Lifetime totals for one account, saved in stats.json (a plain JSON array of these) by
/// StorageManager.SaveLifetimeStats. Missing properties get their defaults, so older or
/// hand-edited files still load.
/// </summary>
public sealed class AccountLifetimeStats
{
    public string Alias { get; set; } = string.Empty;

    // Seconds this account has spent in game, over every session.
    public long TotalFarmedSeconds { get; set; } = 0;

    // Number of sessions (successful launches or rejoins) started for this account.
    public int TotalSessions { get; set; } = 0;

    // Number of disconnects, crashes or kicks seen for this account.
    public int TotalDisconnects { get; set; } = 0;

    // Short text of the most recent error (for example "Error 277 (Lost Connection)").
    public string LastErrorSummary { get; set; } = string.Empty;

    public AccountLifetimeStats Clone()
    {
        return new AccountLifetimeStats
        {
            Alias = Alias,
            TotalFarmedSeconds = TotalFarmedSeconds,
            TotalSessions = TotalSessions,
            TotalDisconnects = TotalDisconnects,
            LastErrorSummary = LastErrorSummary
        };
    }
}

/// <summary>
/// A live snapshot of one account for the dashboard grid. Built by
/// ProcessHelper.GetAllAccountLiveStatuses; never saved to disk.
/// </summary>
public sealed class AccountLiveStatus
{
    public string Alias { get; set; } = string.Empty;

    // True while the account's Roblox process is running.
    public bool IsInGame { get; set; } = false;

    // What the account was launched into, for example "Place 123" or "Following user 456".
    // Empty when the account is not running.
    public string GameName { get; set; } = string.Empty;

    // Time since launch as hh:mm:ss (hours keep counting past 24). "00:00:00" when not running.
    public string UptimeFormatted { get; set; } = "00:00:00";

    // The process's working set in whole megabytes. 0 when not running.
    public long RamMb { get; set; } = 0;

    // Short text for the grid: Running, Launching..., Disconnected, Closed or Offline.
    public string StatusText { get; set; } = "Offline";

    // v2.2: Failed launches or disconnects in a row. Reset to 0 after a stable session.
    public int ConsecutiveFailures { get; set; } = 0;

    // v2.2: Backoff. No automatic rejoin is attempted before this UTC time.
    public DateTime NextAllowedRejoinUtc { get; set; } = DateTime.MinValue;

    // v2.2: Why the account last dropped (for example "Kicked" or "Crashed"). Empty if unknown.
    public string LastDisconnectReason { get; set; } = string.Empty;

    // v2.2: True while a rolling restart is closing and relaunching this account.
    public bool IsRotating { get; set; } = false;

    // v2.3: True when RobloxLauncher has quarantined this account's cookie (401, or a 403
    // captcha/challenge). No web request is made for it until the quarantine is cleared.
    public bool IsCookieQuarantined { get; set; } = false;

    // v2.8: True while this account's running client is waiting on an in-client human
    // verification challenge (ProcessHelper.IsAwaitingHumanVerification). The dashboard shows
    // "Human Check (Action Needed)" and highlights the row until the challenge clears.
    public bool NeedsHumanVerification { get; set; } = false;
}
// === Models.cs | PART 1 OF 1: END ===