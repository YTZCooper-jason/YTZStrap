// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

public enum CookieHealth
{
    Unchecked,
    Healthy,
    ExpiringSoon,
    Invalid
}

/// <summary>v1.6: one account's cached status (StrapData\account_status.json; no cookies inside).</summary>
public sealed class AccountStatusEntry
{
    public long UserId { get; set; }
    public DateTime? CreatedUtc { get; set; }
    public bool? Premium { get; set; }
    public bool? CookieValid { get; set; }
    public DateTime CheckedUtc { get; set; }

    /// <summary>A SHA-256 fingerprint of the stored (DPAPI-encrypted) cookie, to notice a new cookie.</summary>
    public string CookieFingerprint { get; set; } = string.Empty;

    /// <summary>When YTZStrap first saw this cookie (for the Expiring Soon estimate).</summary>
    public DateTime CookieFirstSeenUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// v1.6: Account Status &amp; Cookie Health Snapshot (read-only pills on the Accounts list and Solo
/// Home). Cookie Health: Invalid when Roblox refused the cookie (or it is quarantined / marked
/// expired), Healthy when Roblox accepted it in the last 14 days, Expiring Soon when the cookie
/// has been in use for over 300 days (an estimate: Roblox does not publish when a sign-in ends),
/// else Unchecked. Account age and Premium come from the last Refresh Status; Last Played comes
/// from the local session history.
/// </summary>
public sealed class AccountStatusManager
{
    public const string FileName = "account_status.json";
    public static readonly TimeSpan HealthyWindow = TimeSpan.FromDays(14);
    public static readonly TimeSpan ExpiringAge = TimeSpan.FromDays(300);
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _path;
    private readonly object _lock = new();
    private Dictionary<string, AccountStatusEntry> _entries;

    public AccountStatusManager(string dataFolder)
    {
        _path = Path.Combine(dataFolder, FileName);
        _entries = Load();
    }

    public static string Fingerprint(string encryptedCookie)
    {
        if (string.IsNullOrEmpty(encryptedCookie)) return string.Empty;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(encryptedCookie)))[..16];
    }

    public AccountStatusEntry? Get(string alias)
    {
        lock (_lock) return _entries.TryGetValue(alias, out AccountStatusEntry? e) ? e : null;
    }

    public bool IsStale(SavedAccount account)
    {
        AccountStatusEntry? e = Get(account.Alias);
        return e == null || DateTime.UtcNow - e.CheckedUtc > StaleAfter || e.CookieFingerprint != Fingerprint(account.EncryptedCookie);
    }

    /// <summary>Stores a fresh snapshot (keeps the first-seen time while the cookie is unchanged).</summary>
    public void Record(SavedAccount account, RobloxAccountSnapshot snapshot)
    {
        lock (_lock)
        {
            AccountStatusEntry e = Touch(account);
            e.CookieValid = snapshot.CookieValid;
            if (snapshot.UserId > 0) e.UserId = snapshot.UserId;
            if (snapshot.CreatedUtc.HasValue) e.CreatedUtc = snapshot.CreatedUtc;
            if (snapshot.Premium.HasValue) e.Premium = snapshot.Premium;
            e.CheckedUtc = DateTime.UtcNow;
            SaveCore();
        }
    }

    /// <summary>The Accounts page's Check Cookie Health result (valid / invalid only).</summary>
    public void RecordCookieCheck(SavedAccount account, bool valid)
    {
        lock (_lock)
        {
            AccountStatusEntry e = Touch(account);
            e.CookieValid = valid;
            e.CheckedUtc = DateTime.UtcNow;
            SaveCore();
        }
    }

    /// <summary>Drops entries of accounts that no longer exist.</summary>
    public void Prune(IEnumerable<SavedAccount> accounts)
    {
        lock (_lock)
        {
            var keep = new HashSet<string>(accounts.Select(a => a.Alias), StringComparer.OrdinalIgnoreCase);
            int before = _entries.Count;
            foreach (string alias in _entries.Keys.Where(a => !keep.Contains(a)).ToList()) _entries.Remove(alias);
            if (_entries.Count != before) SaveCore();
        }
    }

    public CookieHealth Health(SavedAccount account, bool markedExpired, bool quarantined)
    {
        if (markedExpired || quarantined) return CookieHealth.Invalid;
        AccountStatusEntry? e = Get(account.Alias);
        if (e == null || e.CookieFingerprint != Fingerprint(account.EncryptedCookie)) return CookieHealth.Unchecked;
        if (e.CookieValid == false) return CookieHealth.Invalid;
        if (DateTime.UtcNow - e.CookieFirstSeenUtc > ExpiringAge) return CookieHealth.ExpiringSoon;
        return e.CookieValid == true && DateTime.UtcNow - e.CheckedUtc <= HealthyWindow ? CookieHealth.Healthy : CookieHealth.Unchecked;
    }

    public static (string Text, Color Color) HealthPill(CookieHealth health) => health switch
    {
        CookieHealth.Healthy => ("HEALTHY", StrapPalette.Emerald),
        CookieHealth.ExpiringSoon => ("EXPIRING SOON", StrapPalette.Amber),
        CookieHealth.Invalid => ("INVALID", StrapPalette.Coral),
        _ => ("UNCHECKED", StrapPalette.Muted)
    };

    private AccountStatusEntry Touch(SavedAccount account)
    {
        string fingerprint = Fingerprint(account.EncryptedCookie);
        if (!_entries.TryGetValue(account.Alias, out AccountStatusEntry? e) || e.CookieFingerprint != fingerprint)
        {
            var fresh = new AccountStatusEntry { CookieFingerprint = fingerprint, CookieFirstSeenUtc = DateTime.UtcNow };
            if (e != null)
            {
                // A new cookie for the same account: keep what is about the account, not the cookie.
                fresh.UserId = e.UserId;
                fresh.CreatedUtc = e.CreatedUtc;
                fresh.Premium = e.Premium;
            }

            _entries[account.Alias] = fresh;
            e = fresh;
        }

        return e;
    }

    private Dictionary<string, AccountStatusEntry> Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var loaded = JsonSerializer.Deserialize<Dictionary<string, AccountStatusEntry>>(File.ReadAllText(_path), JsonOptions);
                if (loaded != null) return new Dictionary<string, AccountStatusEntry>(loaded, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch
        {
            // Start empty.
        }

        return new Dictionary<string, AccountStatusEntry>(StringComparer.OrdinalIgnoreCase);
    }

    private void SaveCore()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_entries, JsonOptions), new UTF8Encoding(false));
            File.Move(temp, _path, overwrite: true);
        }
        catch
        {
            // Kept in memory.
        }
    }
}
