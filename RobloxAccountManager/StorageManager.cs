// === PART 1 OF 3: START ===
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>
/// The on-disk layout of a password-encrypted accounts.json. IsPasswordEncrypted is the first
/// property, so it is the first thing in the file. An unprotected accounts.json is a plain JSON
/// array of accounts instead.
/// </summary>
public sealed class EncryptedAccountsFile
{
    public bool IsPasswordEncrypted { get; set; } = true;
    public int Version { get; set; } = 1;

    // PBKDF2 (HMAC-SHA256) iteration count used to derive the AES key.
    public int Iterations { get; set; }

    // All Base64.
    public string Salt { get; set; } = string.Empty;
    public string Nonce { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
    public string Data { get; set; } = string.Empty;
}

/// <summary>
/// The on-disk layout of an exported backup file. Same cryptography as the encrypted
/// accounts.json, but a different flag and different authenticated data, so a backup file can
/// never be dropped in as an accounts.json (or the other way round).
/// </summary>
public sealed class EncryptedBackupFile
{
    public bool IsEncryptedBackup { get; set; } = true;
    public int Version { get; set; } = 1;
    public int Iterations { get; set; }

    // All Base64.
    public string Salt { get; set; } = string.Empty;
    public string Nonce { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
    public string Data { get; set; } = string.Empty;
}

/// <summary>
/// DPAPI cookie encryption, password-based encryption of accounts.json, encrypted backups, and
/// JSON load/save for accounts.json, games.json and settings.json. The data models live in
/// Models.cs. This class never shows UI. Load/save methods report problems through an error
/// string; the password load and the backup methods throw, so the caller decides what to show.
/// </summary>
public static class StorageManager
{
    public const int MinLaunchDelaySeconds = 2;
    public const int MaxLaunchDelaySeconds = 15;
    public const int DefaultLaunchDelaySeconds = 5;

    public const int MinAntiAfkMinutes = 1;
    public const int MaxAntiAfkMinutes = 15;
    public const int DefaultAntiAfkMinutes = 15;

    public const string DefaultKillSwitchKey = "F6";

    public const int MinPasswordLength = 4;

    // v2.4: Discord heartbeat interval range in hours. 0 disables it.
    public const int MinDiscordHeartbeatHours = 0;
    public const int MaxDiscordHeartbeatHours = 24;

    // v2.4: Daily backup rotation.
    public const int DailyBackupsToKeep = 5;
    public const string DailyBackupFolderName = "Backups";
    private const string DailyBackupFilePrefix = "backup_";
    private const string DailyBackupFileExtension = ".enc";
    private const string DailyBackupDateFormat = "yyyy-MM-dd";
    private const string DailyBackupKeyFileName = "autobackup.key";

    // v2.5: Browser tracker IDs are random 10-digit numbers in [MinTrackerId, MaxTrackerIdExclusive).
    public const long MinTrackerId = 1_000_000_000L;
    public const long MaxTrackerIdExclusive = 10_000_000_000L;

    /// <summary>
    /// The hotkeys the kill switch accepts.
    /// </summary>
    public static readonly string[] KillSwitchKeys =
    {
        "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12",
        "Pause", "End", "Delete"
    };

    // Password encryption parameters (accounts.json and backups).
    private const int FileVersion = 1;
    private const int BackupVersion = 1;
    private const int Pbkdf2Iterations = 600_000;
    private const int MinAcceptedIterations = 100_000;
    private const int MaxAcceptedIterations = 10_000_000;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32; // 256-bit AES

    private static readonly string AccountsFilePath =
        Path.Combine(AppContext.BaseDirectory, "accounts.json");

    private static readonly string GamesFilePath =
        Path.Combine(AppContext.BaseDirectory, "games.json");

    private static readonly string SettingsFilePath =
        Path.Combine(AppContext.BaseDirectory, "settings.json");

    private static readonly byte[] DpapiEntropy =
        Encoding.UTF8.GetBytes("RobloxAccountManager.v1");

    // v2.4: Separate DPAPI entropy for the daily backup key, so the key file is never
    // interchangeable with a protected cookie.
    private static readonly byte[] DailyBackupKeyEntropy =
        Encoding.UTF8.GetBytes("RobloxAccountManager.dailybackup.v1");

    // v2.4: Serializes RunDailyBackupRotation calls (startup and a midnight timer could overlap).
    private static readonly object DailyBackupLock = new();

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    // One account inside a backup. The cookie is PLAIN TEXT here because the DPAPI layer is tied
    // to this Windows user and cannot be read on another PC; the whole payload is AES-encrypted
    // with the backup password instead.
    private sealed class BackupAccount
    {
        public string Alias { get; set; } = string.Empty;
        public string Cookie { get; set; } = string.Empty;
        public string GroupTag { get; set; } = string.Empty;
        public bool IsMain { get; set; } = false;

        // v2.5: Kept so a restored account keeps its browser tracker ID. Backups made before
        // v2.5 have no value and load as 0, which gets a new ID on the next save.
        public long BrowserTrackerId { get; set; } = 0;
    }

    // ---------- DPAPI ----------

    /// <summary>
    /// Encrypts a cookie for the current Windows user and returns it as Base64.
    /// Throws CryptographicException if encryption fails.
    /// </summary>
    public static string EncryptToken(string token)
    {
        byte[] plain = Encoding.UTF8.GetBytes(token);
        byte[] cipher = ProtectedData.Protect(plain, DpapiEntropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(cipher);
    }

    /// <summary>
    /// Decrypts a Base64 DPAPI blob created by EncryptToken.
    /// Throws CryptographicException or FormatException if it cannot be decrypted.
    /// </summary>
    public static string DecryptToken(string base64Cipher)
    {
        byte[] cipher = Convert.FromBase64String(base64Cipher);
        byte[] plain = ProtectedData.Unprotect(cipher, DpapiEntropy, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(plain);
    }

    // ---------- Legacy startup password hash (settings.json) ----------
    // Kept only so older code (Program.cs and the current Form1.cs) still compiles. Real
    // protection lives in accounts.json; see SaveAccountsWithPassword.

    private static string ComputeHash(byte[] salt, string password)
    {
        byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
        byte[] input = new byte[salt.Length + passwordBytes.Length];
        Buffer.BlockCopy(salt, 0, input, 0, salt.Length);
        Buffer.BlockCopy(passwordBytes, 0, input, salt.Length, passwordBytes.Length);
        return Convert.ToBase64String(SHA256.HashData(input));
    }

    public static bool HasStartupPassword(AppSettings settings)
    {
        return !string.IsNullOrEmpty(settings.PasswordHash) &&
               !string.IsNullOrEmpty(settings.PasswordSalt);
    }

    public static void SetStartupPassword(AppSettings settings, string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        settings.PasswordSalt = Convert.ToBase64String(salt);
        settings.PasswordHash = ComputeHash(salt, password);
    }

    public static void ClearStartupPassword(AppSettings settings)
    {
        settings.PasswordSalt = string.Empty;
        settings.PasswordHash = string.Empty;
    }

    public static bool VerifyStartupPassword(AppSettings settings, string password)
    {
        if (!HasStartupPassword(settings))
        {
            return true;
        }

        try
        {
            byte[] salt = Convert.FromBase64String(settings.PasswordSalt);
            byte[] expected = Convert.FromBase64String(settings.PasswordHash);
            byte[] actual = Convert.FromBase64String(ComputeHash(salt, password));
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    // ---------- File helpers ----------

    /// <summary>
    /// Writes a file through a temp file, so a crash mid-write cannot leave a half-written
    /// (and for an encrypted file, unrecoverable) file behind.
    /// </summary>
    private static void WriteTextAtomic(string path, string content)
    {
        string temp = path + ".tmp";

        try
        {
            File.WriteAllText(temp, content, Encoding.UTF8);

            if (File.Exists(path))
            {
                File.Replace(temp, path, null);
            }
            else
            {
                File.Move(temp, path);
            }
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            throw;
        }
    }

    private static void EnsureSingleMain(List<SavedAccount> accounts)
    {
        // Safety: if a hand-edited file marks several accounts as main, keep only the first.
        bool foundMain = false;
        foreach (var account in accounts)
        {
            if (account.IsMain)
            {
                if (foundMain) account.IsMain = false;
                foundMain = true;
            }
        }
    }

    /// <summary>
    /// Replaces null text values (from hand-edited or older files) with empty strings, so the
    /// rest of the app never has to null-check them.
    /// </summary>
    private static void NormalizeAccounts(List<SavedAccount> accounts)
    {
        accounts.RemoveAll(a => a == null);

        foreach (var account in accounts)
        {
            account.Alias ??= string.Empty;
            account.EncryptedCookie ??= string.Empty;
            account.GroupTag ??= string.Empty;
            account.GroupTag = account.GroupTag.Trim();
            account.CustomPlaceId ??= string.Empty;
            account.CustomPrivateLink ??= string.Empty;
            account.CustomMacroText ??= string.Empty;
        }

        EnsureSingleMain(accounts);
    }

    // ---------- v2.5: Browser tracker IDs ----------

    /// <summary>
    /// Why the browser tracker IDs that the last LoadAccounts or LoadAccountsWithPassword call
    /// assigned could not be written back to accounts.json, or null when nothing went wrong. The
    /// load itself still succeeds; the IDs are kept in memory and saved with the next save.
    /// </summary>
    public static string? LastTrackerIdBackfillError { get; private set; }

    /// <summary>
    /// Returns a random 10-digit browser tracker ID in [1,000,000,000, 10,000,000,000) that no
    /// account in existingAccounts already uses. Null accounts and a null list are allowed.
    /// </summary>
    public static long GenerateUniqueTrackerId(IEnumerable<SavedAccount> existingAccounts)
    {
        var used = new HashSet<long>();

        if (existingAccounts != null)
        {
            foreach (var account in existingAccounts)
            {
                if (account != null && account.BrowserTrackerId > 0)
                {
                    used.Add(account.BrowserTrackerId);
                }
            }
        }

        long id;
        do
        {
            id = Random.Shared.NextInt64(MinTrackerId, MaxTrackerIdExclusive);
        }
        while (used.Contains(id));

        return id;
    }

    /// <summary>
    /// Gives every account whose BrowserTrackerId is 0 or negative a unique 10-digit ID. An
    /// account that shares its ID with an earlier account in the list (a hand-edited file or a
    /// merged backup) also gets a new one, so no two accounts ever share an ID. Returns true
    /// when any ID was assigned.
    /// </summary>
    private static bool EnsureTrackerIds(List<SavedAccount> accounts)
    {
        bool changed = false;
        var seen = new HashSet<long>();

        foreach (var account in accounts)
        {
            if (account == null)
            {
                continue;
            }

            if (account.BrowserTrackerId <= 0 || !seen.Add(account.BrowserTrackerId))
            {
                account.BrowserTrackerId = GenerateUniqueTrackerId(accounts);
                seen.Add(account.BrowserTrackerId);
                changed = true;
            }
        }

        return changed;
    }

    private static void NormalizeGames(List<SavedGame> games)
    {
        games.RemoveAll(g => g == null);

        foreach (var game in games)
        {
            game.Name ??= string.Empty;
            game.PrivateLink ??= string.Empty;
            game.JobId ??= string.Empty;
            game.JobId = game.JobId.Trim();
        }
    }

    private static bool JsonHasFlag(string json, string propertyName)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;

            return root.ValueKind == JsonValueKind.Object &&
                   root.TryGetProperty(propertyName, out JsonElement flag) &&
                   flag.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // ---------- Shared AES-256-GCM + PBKDF2 helpers ----------

    private static byte[] AccountsAssociatedData(int version, int iterations)
    {
        // Binds the header values to the ciphertext, so editing them makes decryption fail.
        // This exact text is what existing encrypted accounts.json files were written with.
        return Encoding.UTF8.GetBytes($"RobloxAccountManager.accounts.v{version}|{iterations}");
    }

    private static byte[] BackupAssociatedData(int version, int iterations)
    {
        return Encoding.UTF8.GetBytes($"RobloxAccountManager.backup.v{version}|{iterations}");
    }

    private static byte[] DeriveKey(string password, byte[] salt, int iterations)
    {
        return Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, KeySize);
    }

    /// <summary>
    /// Encrypts bytes with a key derived from the password. Returns Base64 salt, nonce, tag and data.
    /// </summary>
    private static (string salt, string nonce, string tag, string data) EncryptBytes(
        byte[] plaintext, string password, int iterations, byte[] associatedData)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[TagSize];

        byte[]? key = null;
        try
        {
            key = DeriveKey(password, salt, iterations);

            using (var aes = new AesGcm(key, TagSize))
            {
                aes.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);
            }
        }
        finally
        {
            if (key != null) CryptographicOperations.ZeroMemory(key);
        }

        return (
            Convert.ToBase64String(salt),
            Convert.ToBase64String(nonce),
            Convert.ToBase64String(tag),
            Convert.ToBase64String(ciphertext));
    }

    /// <summary>
    /// Decrypts bytes written by EncryptBytes. A wrong password or an edited file fails the
    /// authentication tag and throws CryptographicException. A malformed header throws
    /// InvalidDataException. The caller should zero the returned array when done.
    /// </summary>
    private static byte[] DecryptBytes(
        string saltB64, string nonceB64, string tagB64, string dataB64,
        string password, int iterations, byte[] associatedData, string fileDescription)
    {
        if (iterations < MinAcceptedIterations || iterations > MaxAcceptedIterations)
        {
            throw new InvalidDataException($"{fileDescription} has invalid encryption settings.");
        }

        byte[] salt, nonce, tag, ciphertext;
        try
        {
            salt = Convert.FromBase64String(saltB64);
            nonce = Convert.FromBase64String(nonceB64);
            tag = Convert.FromBase64String(tagB64);
            ciphertext = Convert.FromBase64String(dataB64);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException($"{fileDescription} is damaged and cannot be read.", ex);
        }

        if (salt.Length != SaltSize || nonce.Length != NonceSize || tag.Length != TagSize)
        {
            throw new InvalidDataException($"{fileDescription} is damaged and cannot be read.");
        }

        byte[]? key = null;
        byte[] plaintext = new byte[ciphertext.Length];

        try
        {
            key = DeriveKey(password, salt, iterations);

            using (var aes = new AesGcm(key, TagSize))
            {
                aes.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
            }

            return plaintext;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }
        finally
        {
            if (key != null) CryptographicOperations.ZeroMemory(key);
        }
    }

    // ---------- accounts.json (plain list, or password-encrypted) ----------

    /// <summary>
    /// True when accounts.json exists and starts with "IsPasswordEncrypted": true. This looks only
    /// at accounts.json, never at settings.json, so the lock cannot be bypassed by deleting settings.
    /// </summary>
    public static bool IsAccountsFilePasswordEncrypted()
    {
        try
        {
            if (!File.Exists(AccountsFilePath))
            {
                return false;
            }

            return JsonHasFlag(File.ReadAllText(AccountsFilePath, Encoding.UTF8), "IsPasswordEncrypted");
        }
        catch
        {
            return false;
        }
    }

    // === PART 1 OF 3: END ===
    // === PART 2 OF 3: START ===
    /// <summary>
    /// Loads an UNPROTECTED accounts.json. A missing file gives an empty list with no error. On a
    /// read or parse failure the list is empty and error holds the reason. A password-encrypted
    /// file is refused here; use LoadAccountsWithPassword for it.
    /// </summary>
    public static List<SavedAccount> LoadAccounts(out string? error)
    {
        error = null;

        try
        {
            if (!File.Exists(AccountsFilePath))
            {
                return new List<SavedAccount>();
            }

            string json = File.ReadAllText(AccountsFilePath, Encoding.UTF8);

            if (JsonHasFlag(json, "IsPasswordEncrypted"))
            {
                error = "accounts.json is password-protected. Use the startup password to open it.";
                return new List<SavedAccount>();
            }

            var accounts = JsonSerializer.Deserialize<List<SavedAccount>>(json) ?? new List<SavedAccount>();
            NormalizeAccounts(accounts);

            // v2.5: Accounts saved before v2.5 have no browser tracker ID. Assign them now and
            // write the file straight back, so each account keeps the same ID in later sessions.
            LastTrackerIdBackfillError = null;
            if (EnsureTrackerIds(accounts) && !SaveAccounts(accounts, out string? saveError))
            {
                LastTrackerIdBackfillError =
                    "The new browser tracker IDs could not be saved to accounts.json: " + saveError;
            }

            return accounts;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return new List<SavedAccount>();
        }
    }

    /// <summary>
    /// Writes accounts.json as a plain list (no password). Every SavedAccount property is saved,
    /// including EncryptedToken (the DPAPI cookie) and BrowserTrackerId. An account with no
    /// tracker ID gets a unique one first (on the caller's own SavedAccount object). Returns
    /// false and sets error if the file cannot be written.
    /// </summary>
    public static bool SaveAccounts(IEnumerable<SavedAccount> accounts, out string? error)
    {
        error = null;

        try
        {
            List<SavedAccount> list = accounts.ToList();
            EnsureTrackerIds(list);

            string json = JsonSerializer.Serialize(list, JsonOptions);
            WriteTextAtomic(AccountsFilePath, json);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Writes accounts.json encrypted with the password: PBKDF2 (HMAC-SHA256, 600,000 iterations)
    /// derives a 256-bit key, and AES-256-GCM encrypts the account list. The cookies inside are
    /// still individually protected by Windows DPAPI, so there are two layers. The file starts with
    /// "IsPasswordEncrypted": true. An account with no browser tracker ID gets a unique one
    /// first. Returns false and sets error if it cannot be written.
    /// </summary>
    public static bool SaveAccountsWithPassword(List<SavedAccount> accounts, string password, out string? error)
    {
        error = null;

        if (string.IsNullOrEmpty(password))
        {
            error = "A password is required.";
            return false;
        }

        byte[]? plaintext = null;

        try
        {
            EnsureTrackerIds(accounts);

            plaintext = JsonSerializer.SerializeToUtf8Bytes(accounts);

            var encrypted = EncryptBytes(
                plaintext, password, Pbkdf2Iterations,
                AccountsAssociatedData(FileVersion, Pbkdf2Iterations));

            var file = new EncryptedAccountsFile
            {
                IsPasswordEncrypted = true,
                Version = FileVersion,
                Iterations = Pbkdf2Iterations,
                Salt = encrypted.salt,
                Nonce = encrypted.nonce,
                Tag = encrypted.tag,
                Data = encrypted.data
            };

            WriteTextAtomic(AccountsFilePath, JsonSerializer.Serialize(file, JsonOptions));
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (plaintext != null) CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    /// <summary>
    /// Decrypts a password-encrypted accounts.json and returns the accounts.
    /// Throws CryptographicException if the password is wrong or the file was tampered with
    /// (AES-GCM authenticates the data), InvalidDataException if the file is not a valid
    /// encrypted accounts file, and IOException if it cannot be read.
    /// </summary>
    public static List<SavedAccount> LoadAccountsWithPassword(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            throw new CryptographicException("A password is required.");
        }

        string json = File.ReadAllText(AccountsFilePath, Encoding.UTF8);

        EncryptedAccountsFile? file;
        try
        {
            file = JsonSerializer.Deserialize<EncryptedAccountsFile>(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("accounts.json is damaged and cannot be read.", ex);
        }

        if (file == null || !file.IsPasswordEncrypted)
        {
            throw new InvalidDataException("accounts.json is not a password-encrypted file.");
        }

        byte[] plaintext = DecryptBytes(
            file.Salt, file.Nonce, file.Tag, file.Data, password, file.Iterations,
            AccountsAssociatedData(file.Version, file.Iterations), "accounts.json");

        try
        {
            List<SavedAccount> accounts;
            try
            {
                accounts = JsonSerializer.Deserialize<List<SavedAccount>>(plaintext) ?? new List<SavedAccount>();
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("accounts.json decrypted but its contents are damaged.", ex);
            }

            NormalizeAccounts(accounts);

            // v2.5: Same tracker ID backfill as LoadAccounts, saved back with the same password
            // so the file stays password-encrypted.
            LastTrackerIdBackfillError = null;
            if (EnsureTrackerIds(accounts) && !SaveAccountsWithPassword(accounts, password, out string? saveError))
            {
                LastTrackerIdBackfillError =
                    "The new browser tracker IDs could not be saved to accounts.json: " + saveError;
            }

            return accounts;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    // ---------- Encrypted backup export / import ----------

    /// <summary>
    /// Writes an encrypted backup of the accounts in accounts.json, readable on any PC with the
    /// backup password. Works only while accounts.json is NOT password-protected; if it is,
    /// use the overload that takes the accounts the app already has in memory.
    /// Throws InvalidOperationException, ArgumentException, CryptographicException or IOException.
    /// </summary>
    public static void ExportEncryptedBackup(string filePath, string backupPassword)
    {
        if (IsAccountsFilePasswordEncrypted())
        {
            throw new InvalidOperationException(
                "accounts.json is password-protected, so it cannot be read here. " +
                "Export from the accounts the manager already has loaded instead.");
        }

        List<SavedAccount> accounts = LoadAccounts(out string? error);
        if (error != null)
        {
            throw new IOException("Could not read accounts.json: " + error);
        }

        ExportEncryptedBackup(filePath, backupPassword, accounts);
    }

    /// <summary>
    /// Writes an encrypted backup of the given accounts. Each DPAPI cookie is decrypted (it only
    /// works for the current Windows user), then the whole list is encrypted with a key derived
    /// from the backup password (PBKDF2-SHA256, 600,000 iterations, AES-256-GCM). The backup holds
    /// only Alias, cookie, GroupTag, IsMain and BrowserTrackerId; games and settings are not included.
    /// Throws ArgumentException, CryptographicException or IOException.
    /// </summary>
    public static void ExportEncryptedBackup(string filePath, string backupPassword, IEnumerable<SavedAccount> accounts)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("A backup file path is required.", nameof(filePath));
        }

        if (string.IsNullOrEmpty(backupPassword) || backupPassword.Length < MinPasswordLength)
        {
            throw new ArgumentException(
                $"The backup password must be at least {MinPasswordLength} characters.", nameof(backupPassword));
        }

        var items = new List<BackupAccount>();

        foreach (var account in accounts)
        {
            if (account == null || string.IsNullOrWhiteSpace(account.EncryptedCookie))
            {
                continue;
            }

            string cookie;
            try
            {
                cookie = DecryptToken(account.EncryptedCookie);
            }
            catch (Exception ex) when (ex is CryptographicException || ex is FormatException)
            {
                throw new CryptographicException(
                    $"The cookie for '{account.Alias}' could not be decrypted, so the backup was not created. " +
                    "It may have been saved by a different Windows user.", ex);
            }

            items.Add(new BackupAccount
            {
                Alias = account.Alias ?? string.Empty,
                Cookie = cookie,
                GroupTag = account.GroupTag ?? string.Empty,
                IsMain = account.IsMain,
                BrowserTrackerId = account.BrowserTrackerId
            });
        }

        byte[]? plaintext = null;
        try
        {
            plaintext = JsonSerializer.SerializeToUtf8Bytes(items);

            var encrypted = EncryptBytes(
                plaintext, backupPassword, Pbkdf2Iterations,
                BackupAssociatedData(BackupVersion, Pbkdf2Iterations));

            var file = new EncryptedBackupFile
            {
                IsEncryptedBackup = true,
                Version = BackupVersion,
                Iterations = Pbkdf2Iterations,
                Salt = encrypted.salt,
                Nonce = encrypted.nonce,
                Tag = encrypted.tag,
                Data = encrypted.data
            };

            WriteTextAtomic(filePath, JsonSerializer.Serialize(file, JsonOptions));
        }
        finally
        {
            if (plaintext != null) CryptographicOperations.ZeroMemory(plaintext);
            items.Clear();
        }
    }

    /// <summary>
    /// Reads an encrypted backup and returns its accounts, with every cookie re-protected by
    /// Windows DPAPI for the CURRENT user, ready to merge into the account list. It does not
    /// change accounts.json; the caller decides how to merge and save.
    /// Throws CryptographicException for a wrong password or a modified file,
    /// InvalidDataException for a file that is not a valid backup, and IOException if it cannot be read.
    /// </summary>
    public static List<SavedAccount> ImportEncryptedBackup(string filePath, string backupPassword)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("A backup file path is required.", nameof(filePath));
        }

        if (string.IsNullOrEmpty(backupPassword))
        {
            throw new CryptographicException("A password is required.");
        }

        string json = File.ReadAllText(filePath, Encoding.UTF8);

        EncryptedBackupFile? file;
        try
        {
            file = JsonSerializer.Deserialize<EncryptedBackupFile>(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("This file is not a valid backup.", ex);
        }

        if (file == null || !file.IsEncryptedBackup)
        {
            throw new InvalidDataException("This file is not a Roblox Account Manager backup.");
        }

        byte[] plaintext = DecryptBytes(
            file.Salt, file.Nonce, file.Tag, file.Data, backupPassword, file.Iterations,
            BackupAssociatedData(file.Version, file.Iterations), "The backup file");

        try
        {
            List<BackupAccount> items;
            try
            {
                items = JsonSerializer.Deserialize<List<BackupAccount>>(plaintext) ?? new List<BackupAccount>();
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("The backup decrypted but its contents are damaged.", ex);
            }

            var accounts = new List<SavedAccount>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                if (item == null ||
                    string.IsNullOrWhiteSpace(item.Alias) ||
                    string.IsNullOrWhiteSpace(item.Cookie))
                {
                    continue;
                }

                string alias = item.Alias.Trim();

                // Keep the first of any duplicate aliases.
                if (!seen.Add(alias))
                {
                    continue;
                }

                accounts.Add(new SavedAccount
                {
                    Alias = alias,
                    EncryptedCookie = EncryptToken(item.Cookie.Trim()),
                    GroupTag = (item.GroupTag ?? string.Empty).Trim(),
                    IsMain = item.IsMain,
                    BrowserTrackerId = item.BrowserTrackerId > 0 ? item.BrowserTrackerId : 0
                });
            }

            EnsureSingleMain(accounts);
            return accounts;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    // ---------- games.json ----------

    /// <summary>
    /// Loads games.json (Name, PlaceId, PrivateLink and JobId). A missing file gives an empty
    /// list with no error. On a read or parse failure the list is empty and error holds the reason.
    /// </summary>
    public static List<SavedGame> LoadGames(out string? error)
    {
        error = null;

        try
        {
            if (!File.Exists(GamesFilePath))
            {
                return new List<SavedGame>();
            }

            string json = File.ReadAllText(GamesFilePath, Encoding.UTF8);
            var games = JsonSerializer.Deserialize<List<SavedGame>>(json) ?? new List<SavedGame>();
            NormalizeGames(games);
            return games;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return new List<SavedGame>();
        }
    }

    /// <summary>
    /// Writes games.json. Returns false and sets error if the file cannot be written.
    /// </summary>
    public static bool SaveGames(IEnumerable<SavedGame> games, out string? error)
    {
        error = null;

        try
        {
            string json = JsonSerializer.Serialize(games.ToList(), JsonOptions);
            WriteTextAtomic(GamesFilePath, json);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    // ---------- settings.json ----------

    private static string NormalizeKillKey(string? key)
    {
        if (!string.IsNullOrWhiteSpace(key))
        {
            foreach (string allowed in KillSwitchKeys)
            {
                if (string.Equals(allowed, key.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return allowed;
                }
            }
        }

        return DefaultKillSwitchKey;
    }

    /// <summary>
    /// Loads settings.json. A missing file gives the defaults with no error. On a read or parse
    /// failure the defaults are returned and error holds the reason. Launch delay, Anti-AFK
    /// minutes and the Discord heartbeat hours are clamped to their allowed ranges, and an unknown
    /// kill switch key becomes F6.
    /// </summary>
    public static AppSettings LoadSettings(out string? error)
    {
        error = null;

        try
        {
            if (!File.Exists(SettingsFilePath))
            {
                return new AppSettings();
            }

            string json = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();

            settings.LaunchDelaySeconds = Math.Clamp(
                settings.LaunchDelaySeconds, MinLaunchDelaySeconds, MaxLaunchDelaySeconds);
            settings.AntiAfkMinutes = Math.Clamp(
                settings.AntiAfkMinutes, MinAntiAfkMinutes, MaxAntiAfkMinutes);
            settings.KillSwitchKey = NormalizeKillKey(settings.KillSwitchKey);
            settings.DiscordHeartbeatHours = Math.Clamp(
                settings.DiscordHeartbeatHours, MinDiscordHeartbeatHours, MaxDiscordHeartbeatHours);

            settings.PasswordSalt ??= string.Empty;
            settings.PasswordHash ??= string.Empty;

            return settings;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return new AppSettings();
        }
    }

    // === PART 2 OF 3: END ===
    // === PART 3 OF 3: START ===
    /// <summary>
    /// Writes settings.json (every AppSettings property). Values are clamped before saving. Returns false and
    /// sets error if the file cannot be written.
    /// </summary>
    public static bool SaveSettings(AppSettings settings, out string? error)
    {
        error = null;

        try
        {
            settings.LaunchDelaySeconds = Math.Clamp(
                settings.LaunchDelaySeconds, MinLaunchDelaySeconds, MaxLaunchDelaySeconds);
            settings.AntiAfkMinutes = Math.Clamp(
                settings.AntiAfkMinutes, MinAntiAfkMinutes, MaxAntiAfkMinutes);
            settings.KillSwitchKey = NormalizeKillKey(settings.KillSwitchKey);
            settings.DiscordHeartbeatHours = Math.Clamp(
                settings.DiscordHeartbeatHours, MinDiscordHeartbeatHours, MaxDiscordHeartbeatHours);

            string json = JsonSerializer.Serialize(settings, JsonOptions);
            WriteTextAtomic(SettingsFilePath, json);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
    // ---------- players.json ----------

    private static readonly string PlayersFilePath =
        Path.Combine(AppContext.BaseDirectory, "players.json");

    private static void NormalizePlayers(List<SavedPlayer> players)
    {
        players.RemoveAll(p => p == null || p.UserId <= 0);

        foreach (var player in players)
        {
            player.PlayerName = (player.PlayerName ?? string.Empty).Trim();
        }
    }

    /// <summary>
    /// Loads players.json (PlayerName and UserId). A missing file gives an empty list with no
    /// error. On a read or parse failure the list is empty and error holds the reason.
    /// </summary>
    public static List<SavedPlayer> LoadPlayers(out string? error)
    {
        error = null;

        try
        {
            if (!File.Exists(PlayersFilePath))
            {
                return new List<SavedPlayer>();
            }

            string json = File.ReadAllText(PlayersFilePath, Encoding.UTF8);
            var players = JsonSerializer.Deserialize<List<SavedPlayer>>(json) ?? new List<SavedPlayer>();
            NormalizePlayers(players);
            return players;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return new List<SavedPlayer>();
        }
    }

    /// <summary>
    /// Writes players.json. Returns false and sets error if the file cannot be written.
    /// </summary>
    public static bool SavePlayers(IEnumerable<SavedPlayer> players, out string? error)
    {
        error = null;

        try
        {
            string json = JsonSerializer.Serialize(players.ToList(), JsonOptions);
            WriteTextAtomic(PlayersFilePath, json);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    // ---------- v2.7: stats.json (lifetime account stats) ----------

    private const string LifetimeStatsFileName = "stats.json";

    private static readonly string LifetimeStatsFilePath =
        Path.Combine(AppContext.BaseDirectory, LifetimeStatsFileName);

    // One load or save of stats.json at a time (the farm timer and the UI may both save).
    private static readonly object LifetimeStatsLock = new();

    /// <summary>
    /// v2.7: Why the last LoadLifetimeStats or SaveLifetimeStats call failed, or null when it
    /// worked (a missing stats.json is not a failure).
    /// </summary>
    public static string? LastLifetimeStatsError { get; private set; }

    /// <summary>
    /// v2.7: Drops entries without an alias, trims aliases, turns negative counters into 0 and
    /// merges entries with the same alias (case-insensitive): counters are added up and the last
    /// non-empty LastErrorSummary is kept. The order of first appearance is kept.
    /// </summary>
    private static List<AccountLifetimeStats> NormalizeLifetimeStats(IEnumerable<AccountLifetimeStats?> stats)
    {
        var merged = new List<AccountLifetimeStats>();
        var byAlias = new Dictionary<string, AccountLifetimeStats>(StringComparer.OrdinalIgnoreCase);

        foreach (AccountLifetimeStats? entry in stats)
        {
            if (entry == null)
            {
                continue;
            }

            string alias = (entry.Alias ?? string.Empty).Trim();
            if (alias.Length == 0)
            {
                continue;
            }

            long seconds = Math.Max(0, entry.TotalFarmedSeconds);
            int sessions = Math.Max(0, entry.TotalSessions);
            int disconnects = Math.Max(0, entry.TotalDisconnects);
            string lastError = (entry.LastErrorSummary ?? string.Empty).Trim();

            if (byAlias.TryGetValue(alias, out AccountLifetimeStats? existing))
            {
                existing.TotalFarmedSeconds = SaturatingAdd(existing.TotalFarmedSeconds, seconds);
                existing.TotalSessions = (int)Math.Min(int.MaxValue, (long)existing.TotalSessions + sessions);
                existing.TotalDisconnects = (int)Math.Min(int.MaxValue, (long)existing.TotalDisconnects + disconnects);

                if (lastError.Length > 0)
                {
                    existing.LastErrorSummary = lastError;
                }

                continue;
            }

            var copy = new AccountLifetimeStats
            {
                Alias = alias,
                TotalFarmedSeconds = seconds,
                TotalSessions = sessions,
                TotalDisconnects = disconnects,
                LastErrorSummary = lastError
            };

            byAlias[alias] = copy;
            merged.Add(copy);
        }

        return merged;
    }

    private static long SaturatingAdd(long a, long b)
    {
        return a > long.MaxValue - b ? long.MaxValue : a + b;
    }

    /// <summary>
    /// v2.7: Loads stats.json from the app's base directory. A missing or empty file gives an
    /// empty list with no error. A corrupt file also gives an empty list (LastLifetimeStatsError
    /// holds the reason) and is renamed to stats.json.corrupt-yyyyMMdd-HHmmss, so the next save
    /// cannot silently overwrite the only copy of the old totals. Never throws.
    /// </summary>
    public static List<AccountLifetimeStats> LoadLifetimeStats()
    {
        lock (LifetimeStatsLock)
        {
            LastLifetimeStatsError = null;

            try
            {
                if (!File.Exists(LifetimeStatsFilePath))
                {
                    return new List<AccountLifetimeStats>();
                }

                string json = File.ReadAllText(LifetimeStatsFilePath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new List<AccountLifetimeStats>();
                }

                List<AccountLifetimeStats?>? stats;

                try
                {
                    stats = JsonSerializer.Deserialize<List<AccountLifetimeStats?>>(json);
                }
                catch (JsonException ex)
                {
                    LastLifetimeStatsError = LifetimeStatsFileName + " is corrupt: " + ex.Message;
                    QuarantineCorruptLifetimeStats();
                    return new List<AccountLifetimeStats>();
                }

                return stats == null
                    ? new List<AccountLifetimeStats>()
                    : NormalizeLifetimeStats(stats);
            }
            catch (Exception ex)
            {
                LastLifetimeStatsError = ex.Message;
                return new List<AccountLifetimeStats>();
            }
        }
    }

    /// <summary>
    /// v2.7: Writes stats.json atomically (temp file, then File.Replace, see WriteTextAtomic) in
    /// the app's base directory. Entries are normalized first (see NormalizeLifetimeStats).
    /// Returns false and sets LastLifetimeStatsError when the file cannot be written. Never throws.
    /// </summary>
    public static bool SaveLifetimeStats(IEnumerable<AccountLifetimeStats> stats)
    {
        lock (LifetimeStatsLock)
        {
            LastLifetimeStatsError = null;

            try
            {
                List<AccountLifetimeStats> normalized =
                    NormalizeLifetimeStats(stats ?? Enumerable.Empty<AccountLifetimeStats>());

                string json = JsonSerializer.Serialize(normalized, JsonOptions);
                WriteTextAtomic(LifetimeStatsFilePath, json);
                return true;
            }
            catch (Exception ex)
            {
                LastLifetimeStatsError = ex.Message;
                return false;
            }
        }
    }

    /// <summary>
    /// v2.7: Moves an unreadable stats.json aside as stats.json.corrupt-yyyyMMdd-HHmmss. If that
    /// fails, the file is left where it is. Never throws.
    /// </summary>
    private static void QuarantineCorruptLifetimeStats()
    {
        try
        {
            string target = LifetimeStatsFilePath + ".corrupt-" +
                            DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

            if (!File.Exists(target))
            {
                File.Move(LifetimeStatsFilePath, target);
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            // Locked or read-only: leave it.
        }
    }

    // ---------- v2.4: Daily backup rotation ----------

    /// <summary>
    /// The full path of the Backups folder next to the executable.
    /// </summary>
    public static string DailyBackupFolderPath =>
        Path.Combine(AppContext.BaseDirectory, DailyBackupFolderName);

    /// <summary>
    /// Why the last RunDailyBackupRotation call did not write a snapshot, or null when it
    /// succeeded or had nothing to do. RunDailyBackupRotation never throws, so check this to
    /// show a problem in the UI.
    /// </summary>
    public static string? LastDailyBackupError { get; private set; }

    /// <summary>
    /// Saves one encrypted snapshot per local day as Backups\backup_yyyy-MM-dd.enc and keeps only
    /// the 5 most recent. Runs silently and never throws or prompts:
    /// - accounts.json without a startup password: the accounts are exported in the normal
    ///   encrypted backup format (AES-256-GCM, PBKDF2-SHA256), with a random key that is itself
    ///   protected by Windows DPAPI for this user (Backups\autobackup.key). Restore it with
    ///   ImportDailyBackup on this PC and Windows account.
    /// - accounts.json with a startup password: the file is already AES-encrypted with that
    ///   password, so it is copied byte for byte. Restore it by copying it back over accounts.json
    ///   and unlocking with the same password.
    /// Does nothing when disabled, when today's snapshot already exists, or when there is no
    /// accounts.json yet.
    /// </summary>
    public static void RunDailyBackupRotation(bool enabled)
    {
        if (!enabled)
        {
            return;
        }

        lock (DailyBackupLock)
        {
            LastDailyBackupError = null;

            try
            {
                string folder = DailyBackupFolderPath;
                Directory.CreateDirectory(folder);

                string todayName = DailyBackupFilePrefix +
                    DateTime.Now.ToString(DailyBackupDateFormat, CultureInfo.InvariantCulture) +
                    DailyBackupFileExtension;
                string todayPath = Path.Combine(folder, todayName);

                if (!File.Exists(todayPath) && File.Exists(AccountsFilePath))
                {
                    WriteDailySnapshot(todayPath);
                }
            }
            catch (Exception ex)
            {
                LastDailyBackupError = "Daily backup failed: " + ex.Message;
            }

            try
            {
                PruneDailyBackups(DailyBackupFolderPath, DailyBackupsToKeep);
            }
            catch (Exception ex)
            {
                LastDailyBackupError ??= "Old daily backups could not be removed: " + ex.Message;
            }
        }
    }

    /// <summary>
    /// Reads a snapshot written by RunDailyBackupRotation from an unprotected accounts.json and
    /// returns its accounts, re-protected by DPAPI for the current user. Works only on the PC and
    /// Windows account that wrote it. Throws InvalidDataException for a snapshot of a
    /// password-protected accounts.json (copy that one back over accounts.json instead) or a
    /// missing key, CryptographicException for a wrong key or a modified file, and IOException
    /// if it cannot be read.
    /// </summary>
    public static List<SavedAccount> ImportDailyBackup(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("A backup file path is required.", nameof(filePath));
        }

        string json = File.ReadAllText(filePath, Encoding.UTF8);

        if (JsonHasFlag(json, "IsPasswordEncrypted"))
        {
            throw new InvalidDataException(
                "This daily backup is a copy of a password-protected accounts.json. " +
                "Close the manager, copy it over accounts.json and unlock it with the startup password.");
        }

        string? key = ReadDailyBackupKey();
        if (key == null)
        {
            throw new InvalidDataException(
                "The daily backup key (Backups\\" + DailyBackupKeyFileName + ") is missing, " +
                "so this backup cannot be opened.");
        }

        return ImportEncryptedBackup(filePath, key);
    }

    /// <summary>
    /// Writes today's snapshot. Throws on failure; the caller records the error.
    /// </summary>
    private static void WriteDailySnapshot(string snapshotPath)
    {
        if (IsAccountsFilePasswordEncrypted())
        {
            // Already encrypted with the startup password: a byte-for-byte copy keeps that
            // protection and needs no password here.
            string encryptedJson = File.ReadAllText(AccountsFilePath, Encoding.UTF8);
            WriteTextAtomic(snapshotPath, encryptedJson);
            return;
        }

        List<SavedAccount> accounts = LoadAccounts(out string? error);
        if (error != null)
        {
            throw new IOException("Could not read accounts.json: " + error);
        }

        if (accounts.Count == 0)
        {
            // Nothing worth keeping; try again on the next run.
            return;
        }

        string key = GetOrCreateDailyBackupKey();
        ExportEncryptedBackup(snapshotPath, key, accounts);
    }

    /// <summary>
    /// Returns the daily backup key as Base64, creating it (32 random bytes, DPAPI-protected for
    /// this Windows user) the first time.
    /// </summary>
    private static string GetOrCreateDailyBackupKey()
    {
        string? existing = ReadDailyBackupKey();
        if (existing != null)
        {
            return existing;
        }

        byte[] secret = RandomNumberGenerator.GetBytes(KeySize);
        try
        {
            byte[] protectedKey = ProtectedData.Protect(secret, DailyBackupKeyEntropy, DataProtectionScope.CurrentUser);
            string keyPath = Path.Combine(DailyBackupFolderPath, DailyBackupKeyFileName);
            WriteTextAtomic(keyPath, Convert.ToBase64String(protectedKey));
            return Convert.ToBase64String(secret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    /// <summary>
    /// Reads and unprotects the daily backup key. Null when the file is missing.
    /// Throws CryptographicException when it was written by another Windows user or is damaged.
    /// </summary>
    private static string? ReadDailyBackupKey()
    {
        string keyPath = Path.Combine(DailyBackupFolderPath, DailyBackupKeyFileName);
        if (!File.Exists(keyPath))
        {
            return null;
        }

        byte[] protectedKey;
        try
        {
            protectedKey = Convert.FromBase64String(File.ReadAllText(keyPath, Encoding.UTF8).Trim());
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("The daily backup key file is damaged.", ex);
        }

        byte[] secret = ProtectedData.Unprotect(protectedKey, DailyBackupKeyEntropy, DataProtectionScope.CurrentUser);
        try
        {
            return Convert.ToBase64String(secret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    /// <summary>
    /// Deletes all but the newest keepCount backup_yyyy-MM-dd.enc files in the folder. Files are
    /// ordered by the date in their name (the modified time for a name that does not parse).
    /// Other files, including the key file, are never touched.
    /// </summary>
    private static void PruneDailyBackups(string folder, int keepCount)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        var snapshots = new List<(string Path, DateTime Date)>();

        foreach (string path in Directory.GetFiles(folder, DailyBackupFilePrefix + "*" + DailyBackupFileExtension))
        {
            if (!path.EndsWith(DailyBackupFileExtension, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string name = Path.GetFileNameWithoutExtension(path);
            string datePart = name.Length > DailyBackupFilePrefix.Length
                ? name.Substring(DailyBackupFilePrefix.Length)
                : string.Empty;

            DateTime date = DateTime.TryParseExact(
                datePart, DailyBackupDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsed)
                ? parsed
                : File.GetLastWriteTime(path);

            snapshots.Add((path, date));
        }

        foreach (var old in snapshots
                     .OrderByDescending(s => s.Date)
                     .ThenByDescending(s => s.Path, StringComparer.OrdinalIgnoreCase)
                     .Skip(Math.Max(0, keepCount)))
        {
            try
            {
                File.Delete(old.Path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Locked or read-only: try again on the next run.
            }
        }
    }
}
// === PART 3 OF 3: END ===