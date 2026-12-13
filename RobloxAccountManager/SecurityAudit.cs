// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace RobloxAccountManager;

/// <summary>v3.0: where a Security Audit finding's fix is (the page buttons navigate there).</summary>
public enum AuditFix
{
    None,
    DataAccess,
    ChangeLedger,
    NetworkActivity,
    PasswordLock,
    Updates,
    Appearance
}

/// <summary>v3.0: one Security Audit check (Pass = Good, Warning, Failure = Critical; NotApplicable = shown, not scored).</summary>
public sealed record AuditCheck(string Name, HealthLevel Level, string Result, string Detail, string Remediation, int Weight, AuditFix Fix = AuditFix.None)
{
    public string LevelText => Level switch
    {
        HealthLevel.Good => "Pass",
        HealthLevel.Warning => "Warning",
        HealthLevel.Critical => "Failure",
        _ => "Info"
    };
}

/// <summary>v3.0: what the audit reads (gathered by Form1; the audit itself reads only files, ACLs and the registry).</summary>
public sealed record AuditInputs(
    string DataFolder,
    string ProgramFolder,
    IReadOnlyList<SavedAccount> Accounts,
    AppSettings Settings,
    StrapSettings Strap,
    IReadOnlyList<LaunchRecord> Launches,
    IReadOnlyList<string> HostsSeen,
    HealthSnapshotStore Snapshots,
    UpdateCheckResult? LatestRelease,
    string ExePath);

/// <summary>v3.0: one Transparency Score item.</summary>
public sealed record TransparencyItem(string Name, HealthLevel Level, string Detail, int Weight);

/// <summary>v3.0: the audit result with its Security Score and the Transparency Score.</summary>
public sealed record SecurityAuditReport(DateTime TakenUtc, IReadOnlyList<AuditCheck> Checks, int Score, IReadOnlyList<TransparencyItem> Transparency, int TransparencyScore, string ExeSha256)
{
    public static readonly SecurityAuditReport Empty = new(DateTime.MinValue, Array.Empty<AuditCheck>(), 0, Array.Empty<TransparencyItem>(), 0, string.Empty);

    public int Passed => Checks.Count(c => c.Level == HealthLevel.Good);
    public int Warnings => Checks.Count(c => c.Level == HealthLevel.Warning);
    public int Failures => Checks.Count(c => c.Level == HealthLevel.Critical);

    public string Summary => TakenUtc == DateTime.MinValue ? "Not run yet"
        : Failures > 0 ? Failures + " failure" + (Failures == 1 ? "" : "s") + ", " + Warnings + " warning" + (Warnings == 1 ? "" : "s")
        : Warnings > 0 ? "No failures, " + Warnings + " warning" + (Warnings == 1 ? "" : "s")
        : "Every check passed";

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("SECURITY AUDIT  ·  " + TakenUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "  ·  Security Score " + Score + " / 100 (" + HealthScore.BandName(HealthScore.BandOf(Score)) + ")");
        sb.AppendLine("  " + Summary + ". The audit only reads; it changes nothing.");
        foreach (AuditCheck c in Checks)
        {
            sb.AppendLine("  [" + c.LevelText.ToUpperInvariant() + "] " + c.Name + ": " + c.Result);
            if (c.Detail.Length > 0) sb.AppendLine("      " + c.Detail);
            if (c.Level is HealthLevel.Warning or HealthLevel.Critical && c.Remediation.Length > 0) sb.AppendLine("      Fix: " + c.Remediation);
        }

        sb.AppendLine("TRANSPARENCY SCORE: " + TransparencyScore + " / 100");
        foreach (TransparencyItem t in Transparency) sb.AppendLine("  " + (t.Level == HealthLevel.Good ? "[x] " : t.Level == HealthLevel.Warning ? "[~] " : "[ ] ") + t.Name + ": " + t.Detail);
        if (ExeSha256.Length > 0) sb.AppendLine("Running " + AppBrand.ExeName + " SHA-256: " + ExeSha256);
        return sb.ToString();
    }
}

/// <summary>
/// v3.0 Security Audit (idea #11): a read-only self-check that proves the claims on the Privacy
/// page instead of only stating them, scored like the Health Score (Good counts fully, Warning
/// half, Failure nothing; HealthScore.Factor / BandOf). Plus the Transparency Score (idea list,
/// v3.0 feature 13). Runs on a worker; never throws; changes nothing.
/// </summary>
public static class SecurityAudit
{
    public static readonly IReadOnlyList<string> CheckNames = new[]
    {
        "Cookie Encryption", "Password Lock", "Backup Integrity", "Restore Integrity", "Folder Permissions",
        "Release Integrity", "Handler Integrity", "Documented Host Compliance"
    };

    // The marker every .ROBLOSECURITY cookie starts with: never allowed in clear text in a file.
    private const string CookieMarker = "_|WARNING:-DO-NOT-SHARE-THIS";

    // Every DPAPI blob starts with version 1 and the DPAPI provider GUID {df9d8cd0-1501-11d1-8c7a-00c04fc297eb}.
    private static readonly byte[] DpapiHeader = { 0x01, 0x00, 0x00, 0x00, 0xD0, 0x8C, 0x9D, 0xDF, 0x01, 0x15, 0xD1, 0x11, 0x8C, 0x7A, 0x00, 0xC0, 0x4F, 0xC2, 0x97, 0xEB };

    public static SecurityAuditReport Run(AuditInputs inputs)
    {
        var checks = new List<AuditCheck>();
        void Safe(Func<AuditCheck> check, string name)
        {
            try
            {
                checks.Add(check());
            }
            catch (Exception ex)
            {
                checks.Add(new AuditCheck(name, HealthLevel.Warning, "Could not be checked", DiagnosticReport.Sanitize(ex.Message), "Run the audit again; report it if it stays.", 5));
            }
        }

        string sha = string.Empty;
        Safe(() => CookieEncryption(inputs), CheckNames[0]);
        Safe(() => PasswordLock(inputs), CheckNames[1]);
        Safe(() => BackupIntegrity(inputs), CheckNames[2]);
        Safe(() => RestoreIntegrity(inputs), CheckNames[3]);
        Safe(() => FolderPermissions(inputs), CheckNames[4]);
        Safe(() => ReleaseIntegrity(inputs, out sha), CheckNames[5]);
        Safe(HandlerIntegrity, CheckNames[6]);
        Safe(() => HostCompliance(inputs), CheckNames[7]);
        Safe(() => StaleAccounts(inputs), "Unused Accounts");
        Safe(() => Webhook(inputs), "Webhook URL");

        int score = ScoreOf(checks.Select(c => (c.Level, c.Weight)));
        IReadOnlyList<TransparencyItem> transparency = TransparencyItems(inputs, checks);
        int tScore = ScoreOf(transparency.Select(t => (t.Level, t.Weight)));
        return new SecurityAuditReport(DateTime.UtcNow, checks, score, transparency, tScore, sha);
    }

    /// <summary>The Health Score formula: round(100 x sum(weight x factor) / sum(weight)) over scored items.</summary>
    private static int ScoreOf(IEnumerable<(HealthLevel Level, int Weight)> items)
    {
        double total = 0, earned = 0;
        foreach ((HealthLevel level, int weight) in items)
        {
            if (level == HealthLevel.NotApplicable || weight <= 0) continue;
            total += weight;
            earned += weight * HealthScore.Factor(level);
        }

        return total <= 0 ? 100 : (int)Math.Round(100.0 * earned / total, MidpointRounding.AwayFromZero);
    }

    // =====================================================================
    // Checks
    // =====================================================================

    private static AuditCheck CookieEncryption(AuditInputs inputs)
    {
        bool fileLocked = StorageManager.IsAccountsFilePasswordEncrypted();
        int plain = fileLocked ? 0 : inputs.Accounts.Count(a => !LooksLikeDpapi(a.EncryptedCookie));
        List<string> leaks = ScanForCookies(inputs.DataFolder, inputs.ProgramFolder);
        string encryptedText = fileLocked
            ? inputs.Accounts.Count + " account" + (inputs.Accounts.Count == 1 ? "" : "s") + " in a password-encrypted file (AES-256-GCM), each cookie DPAPI-encrypted"
            : (inputs.Accounts.Count - plain) + " of " + inputs.Accounts.Count + " cookies DPAPI-encrypted for your Windows account";

        if (leaks.Count > 0)
        {
            return new AuditCheck(CheckNames[0], HealthLevel.Critical, "A cookie was found in clear text in " + leaks.Count + " file" + (leaks.Count == 1 ? "" : "s"),
                string.Join(", ", leaks.Take(4)), "Delete or move these files: a clear-text cookie lets anyone sign in as you. Then sign out of Roblox on the web to end the session.", 25, AuditFix.DataAccess);
        }

        if (plain > 0)
        {
            return new AuditCheck(CheckNames[0], HealthLevel.Critical, plain + " cookie" + (plain == 1 ? " is" : "s are") + " not DPAPI-encrypted", encryptedText,
                "Re-add those accounts (Accounts > Add): " + AppBrand.Name + " encrypts every cookie when it is saved.", 25);
        }

        return new AuditCheck(CheckNames[0], HealthLevel.Good, inputs.Accounts.Count == 0 ? "No accounts saved" : "Encrypted",
            encryptedText + "; no clear-text cookie in any StrapData, log or settings file.", string.Empty, 25);
    }

    private static bool LooksLikeDpapi(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) return true; // no cookie stored
        try
        {
            byte[] bytes = Convert.FromBase64String(base64.Trim());
            return bytes.Length > DpapiHeader.Length && bytes.AsSpan(0, DpapiHeader.Length).SequenceEqual(DpapiHeader);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Text files (JSON, logs, reports) that contain a clear-text .ROBLOSECURITY cookie. Names only.</summary>
    private static List<string> ScanForCookies(string dataFolder, string programFolder)
    {
        var found = new List<string>();
        string[] extensions = { ".json", ".jsonl", ".txt", ".log", ".md", ".html", ".xml", ".csv" };
        string[] skipFolders = { AssetModManager.BackupFolderName, AssetModManager.ModsFolderName, AssetModManager.PotatoFolderName, AssetModManager.SlotsFolderName, SkyboxManager.PacksFolderName, FontModManager.FolderName, LoadingScreenManager.FolderName };

        void ScanFile(string file, string shown)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length == 0 || info.Length > 8 * 1024 * 1024) return;
                if (!extensions.Contains(info.Extension.ToLowerInvariant())) return;
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                if (reader.ReadToEnd().Contains(CookieMarker, StringComparison.Ordinal)) found.Add(shown);
            }
            catch
            {
                // Locked or gone.
            }
        }

        try
        {
            if (Directory.Exists(dataFolder))
            {
                foreach (string file in Directory.EnumerateFiles(dataFolder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                {
                    string rel = Path.GetRelativePath(dataFolder, file);
                    string top = rel.Split(Path.DirectorySeparatorChar)[0];
                    if (skipFolders.Contains(top, StringComparer.OrdinalIgnoreCase)) continue;
                    ScanFile(file, "StrapData\\" + rel);
                }
            }

            if (Directory.Exists(programFolder))
            {
                foreach (string file in Directory.GetFiles(programFolder))
                {
                    string name = Path.GetFileName(file);
                    if (string.Equals(name, "accounts.json", StringComparison.OrdinalIgnoreCase)) continue; // checked per account above
                    ScanFile(file, name);
                }
            }
        }
        catch
        {
            // What was scanned stands.
        }

        return found;
    }

    private static AuditCheck PasswordLock(AuditInputs inputs)
    {
        bool fileLocked = StorageManager.IsAccountsFilePasswordEncrypted();
        bool startup = StorageManager.HasStartupPassword(inputs.Settings);
        int iterations = fileLocked ? ReadIterations() : 0;

        if (fileLocked)
        {
            return iterations >= 600_000
                ? new AuditCheck(CheckNames[1], HealthLevel.Good, "On · AES-256-GCM, PBKDF2-SHA256 " + iterations.ToString("N0", CultureInfo.InvariantCulture) + " rounds",
                    "accounts.json cannot be opened without your password, even by someone signed in as you.", string.Empty, 10, AuditFix.PasswordLock)
                : new AuditCheck(CheckNames[1], HealthLevel.Warning, "On · PBKDF2 " + iterations.ToString("N0", CultureInfo.InvariantCulture) + " rounds (older, weaker)",
                    "The file was locked by an older version with fewer key-derivation rounds.", "Set the password again (Settings > Password): it is re-encrypted with 600,000 rounds.", 10, AuditFix.PasswordLock);
        }

        return startup
            ? new AuditCheck(CheckNames[1], HealthLevel.Warning, "Startup password only (salted SHA-256)",
                "The startup password stops casual use, but it does not encrypt accounts.json and a single SHA-256 is fast to guess offline.",
                "Use the accounts password lock instead (AES-256-GCM, PBKDF2 600,000 rounds).", 10, AuditFix.PasswordLock)
            : new AuditCheck(CheckNames[1], HealthLevel.Warning, "Off (optional)",
                "Cookies are still DPAPI-encrypted: unreadable for other Windows accounts and on other PCs. A password also protects them from someone using your Windows account.",
                "Turn on the password lock if other people use this Windows account.", 5, AuditFix.PasswordLock);
    }

    private static int ReadIterations()
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "accounts.json");
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.TryGetProperty("Iterations", out JsonElement it) && it.TryGetInt32(out int n) ? n : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static AuditCheck BackupIntegrity(AuditInputs inputs)
    {
        string folder = Path.Combine(inputs.ProgramFolder, StorageManager.DailyBackupFolderName);
        string[] files = Directory.Exists(folder) ? Directory.GetFiles(folder, "backup_*.enc") : Array.Empty<string>();
        bool key = File.Exists(Path.Combine(folder, "autobackup.key"));
        if (!inputs.Settings.AutoDailyBackup && files.Length == 0)
        {
            return new AuditCheck(CheckNames[2], HealthLevel.Warning, "Daily backups are off", "No encrypted account backup exists.",
                "Turn on the daily backup (Settings): the newest " + StorageManager.DailyBackupsToKeep + " are kept, encrypted.", 10);
        }

        if (files.Length == 0) return new AuditCheck(CheckNames[2], inputs.Accounts.Count == 0 ? HealthLevel.Good : HealthLevel.Warning, "No backup yet", "The first daily backup is made after an account is saved.", "Keep " + AppBrand.Name + " open for a minute after adding accounts.", 10);
        if (!key) return new AuditCheck(CheckNames[2], HealthLevel.Critical, "Backup key missing", files.Length + " backup file(s) without autobackup.key cannot be decrypted.", "Export an encrypted backup with your own password (Settings > Export).", 10);

        int readable = files.Count(IsReadableBackup);
        DateTime newest = files.Max(File.GetLastWriteTimeUtc);
        double ageDays = (DateTime.UtcNow - newest).TotalDays;
        if (readable < files.Length)
        {
            return new AuditCheck(CheckNames[2], HealthLevel.Warning, readable + " of " + files.Length + " backups readable", "Damaged backups are skipped by restore.", "Let the next daily backup run; it replaces the oldest.", 10);
        }

        return ageDays > 3 && inputs.Accounts.Count > 0
            ? new AuditCheck(CheckNames[2], HealthLevel.Warning, files.Length + " encrypted backups, newest " + (int)ageDays + " days old", "AES-256-GCM with a DPAPI-protected key.", "Open " + AppBrand.Name + " once a day, or export a backup now.", 10)
            : new AuditCheck(CheckNames[2], HealthLevel.Good, files.Length + " encrypted backup" + (files.Length == 1 ? "" : "s") + ", all readable", "AES-256-GCM with a DPAPI-protected key; newest " + newest.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture) + ".", string.Empty, 10);
    }

    private static bool IsReadableBackup(string file)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
            JsonElement root = doc.RootElement;
            return root.TryGetProperty("Data", out JsonElement data) && data.GetString()?.Length > 0 &&
                   root.TryGetProperty("Nonce", out _) && root.TryGetProperty("Tag", out _);
        }
        catch
        {
            return false;
        }
    }

    private static AuditCheck RestoreIntegrity(AuditInputs inputs)
    {
        RestoreHealthReport report = RestoreHealthChecker.Check(inputs.DataFolder, inputs.Snapshots);
        HealthLevel worst = report.Rows.Select(r => r.Level).DefaultIfEmpty(HealthLevel.Good).Max();
        RestoreHealthRow? problem = report.Rows.FirstOrDefault(r => r.Level == worst && worst != HealthLevel.Good);
        return new AuditCheck(CheckNames[3], worst == HealthLevel.NotApplicable ? HealthLevel.Good : worst, report.Summary,
            problem != null ? problem.Name + ": " + problem.Status + ". " + problem.Detail : string.Join(" · ", report.Rows.Select(r => r.Name + " " + r.Status)),
            "Open the Change Ledger: each change shows whether it can be restored.", 15, AuditFix.ChangeLedger);
    }

    private static AuditCheck FolderPermissions(AuditInputs inputs)
    {
        var others = new List<string>();
        foreach (string folder in new[] { inputs.ProgramFolder, inputs.DataFolder }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(folder)) continue;
            foreach (string who in OthersWithWrite(folder)) if (!others.Contains(who)) others.Add(who);
        }

        return others.Count == 0
            ? new AuditCheck(CheckNames[4], HealthLevel.Good, "Only you, SYSTEM and Administrators can change them",
                "The program folder and StrapData give write access to no other account.", string.Empty, 10)
            : new AuditCheck(CheckNames[4], HealthLevel.Warning, "Others can change files: " + string.Join(", ", others.Take(3)),
                "Another account could replace settings or mods. Cookies stay DPAPI-encrypted for your account.",
                "Install to %LOCALAPPDATA% (About > Updates & Install > Install), or remove write access for these accounts in the folder's Security tab.", 10, AuditFix.Updates);
    }

    private static IEnumerable<string> OthersWithWrite(string folder)
    {
        var names = new List<string>();
        try
        {
            SecurityIdentifier? me = WindowsIdentity.GetCurrent().User;
            var trusted = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "S-1-5-18",     // SYSTEM
                "S-1-5-32-544", // Administrators
                "S-1-3-0",      // CREATOR OWNER (applies to the creator only)
                "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464" // TrustedInstaller
            };
            if (me != null) trusted.Add(me.Value);

            const FileSystemRights write = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete |
                                           FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | FileSystemRights.WriteAttributes;
            DirectorySecurity acl = new DirectoryInfo(folder).GetAccessControl();
            foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType != AccessControlType.Allow || (rule.FileSystemRights & write) == 0) continue;
                string sid = rule.IdentityReference.Value;
                if (trusted.Contains(sid)) continue;
                string name;
                try
                {
                    name = rule.IdentityReference.Translate(typeof(NTAccount)).Value;
                    int slash = name.IndexOf('\\');
                    if (slash >= 0) name = name[(slash + 1)..];
                }
                catch
                {
                    name = sid;
                }

                if (!names.Contains(name)) names.Add(name);
            }
        }
        catch
        {
            // Not readable: nothing reported.
        }

        return names;
    }

    private static AuditCheck ReleaseIntegrity(AuditInputs inputs, out string sha)
    {
        sha = string.Empty;
        try
        {
            using var stream = new FileStream(inputs.ExePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            sha = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
        catch
        {
            // Not readable.
        }

        if (sha.Length == 0) return new AuditCheck(CheckNames[5], HealthLevel.Warning, "The running exe could not be hashed", string.Empty, "Run the audit again.", 10);

        UpdateCheckResult? r = inputs.LatestRelease;
        bool sameVersion = r is { Success: true } && string.Equals(r.LatestVersion?.TrimStart('v', 'V'), AppBrand.Version, StringComparison.OrdinalIgnoreCase);
        if (sameVersion && !string.IsNullOrEmpty(r!.AssetSha256))
        {
            return string.Equals(r.AssetSha256, sha, StringComparison.OrdinalIgnoreCase)
                ? new AuditCheck(CheckNames[5], HealthLevel.Good, "Matches the published v" + AppBrand.Version + " release",
                    "SHA-256 " + sha[..16] + "… equals GitHub's digest for " + r.AssetName + ".", string.Empty, 15, AuditFix.Updates)
                : new AuditCheck(CheckNames[5], HealthLevel.Critical, "Does not match the published v" + AppBrand.Version + " release",
                    "This exe's SHA-256 " + sha[..16] + "… differs from GitHub's digest " + r.AssetSha256![..16] + "….",
                    "Download " + AppBrand.Name + " again from the GitHub Releases page and compare the SHA-256 shown there.", 15, AuditFix.Updates);
        }

        string why = r == null ? "No release information yet (press Run Audit while online, outside Privacy Mode)."
            : !r.Success ? "GitHub could not be reached."
            : "The latest published release is v" + r.LatestVersion + "; this is v" + AppBrand.Version + " (a development or newer build).";
        return new AuditCheck(CheckNames[5], HealthLevel.NotApplicable, "Not compared · SHA-256 " + sha[..16] + "…", why,
            "Compare the full SHA-256 below with the one on the GitHub Releases page.", 15, AuditFix.Updates);
    }

    private static AuditCheck HandlerIntegrity()
    {
        string? command = ReadHandler(Registry.CurrentUser, BootstrapLauncher.ProtocolKeyPath) ?? ReadHandler(Registry.ClassesRoot, BootstrapLauncher.ProtocolScheme);
        if (command == null)
        {
            return new AuditCheck(CheckNames[6], HealthLevel.Warning, "No roblox-player: handler", "Browser Play buttons do nothing until Roblox (or " + AppBrand.Name + ") registers one.",
                "Install Roblox from roblox.com, or turn on browser links (Appearance).", 10, AuditFix.Appearance);
        }

        string exe = ExeOf(command);
        string name = Path.GetFileName(exe);
        bool exists = exe.Length > 0 && File.Exists(exe);
        if (command.Contains(BootstrapLauncher.ProtocolArgument, StringComparison.OrdinalIgnoreCase))
        {
            bool own = string.Equals(Path.GetFullPath(exe), Path.GetFullPath(BootstrapLauncher.ExecutablePath), StringComparison.OrdinalIgnoreCase);
            return own
                ? new AuditCheck(CheckNames[6], HealthLevel.Good, "Points to this " + AppBrand.Name, "Browser links open " + AppBrand.ExeName + " (you turned this on).", string.Empty, 10)
                : new AuditCheck(CheckNames[6], exists ? HealthLevel.Warning : HealthLevel.Critical, exists ? "Points to another " + AppBrand.Name + " copy" : "Points to a missing " + AppBrand.Name + " copy",
                    "Browser links open a different copy than the one running.", "Appearance > browser links: register this copy again, or turn them off to give links back to Roblox.", 10, AuditFix.Appearance);
        }

        bool roblox = exists && (name.StartsWith("Roblox", StringComparison.OrdinalIgnoreCase) || exe.Contains("ROBLOXCORPORATION", StringComparison.OrdinalIgnoreCase)) &&
                      (exe.Contains("\\Roblox\\", StringComparison.OrdinalIgnoreCase) || exe.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase));
        return roblox
            ? new AuditCheck(CheckNames[6], HealthLevel.Good, "Points to Roblox (" + name + ")", "Roblox's own handler: browser links use Roblox's launcher.", string.Empty, 10)
            : new AuditCheck(CheckNames[6], HealthLevel.Critical, "Points to another program (" + (name.Length > 0 ? name : "unknown") + ")",
                "Something other than Roblox or " + AppBrand.Name + " receives your browser launch links (and their login tickets).",
                "Reinstall Roblox from roblox.com to take the handler back, and check that program.", 10, AuditFix.Appearance);
    }

    private static string? ReadHandler(RegistryKey hive, string keyPath)
    {
        try
        {
            using RegistryKey? key = hive.OpenSubKey(keyPath + @"\shell\open\command");
            return key?.GetValue(null) as string;
        }
        catch
        {
            return null;
        }
    }

    private static string ExeOf(string command)
    {
        string c = command.Trim();
        if (c.StartsWith('"'))
        {
            int end = c.IndexOf('"', 1);
            return end > 1 ? c[1..end] : string.Empty;
        }

        int space = c.IndexOf(' ');
        return space > 0 ? c[..space] : c;
    }

    private static AuditCheck HostCompliance(AuditInputs inputs)
    {
        IReadOnlyList<CatalogGap> gaps = TrustCatalog.Validate(inputs.HostsSeen, inputs.DataFolder, inputs.ProgramFolder);
        List<CatalogGap> hosts = gaps.Where(g => g.Kind == "Host").ToList();
        List<CatalogGap> files = gaps.Where(g => g.Kind != "Host").ToList();
        if (gaps.Count == 0)
        {
            return new AuditCheck(CheckNames[7], HealthLevel.Good, "Every host and file is documented",
                inputs.HostsSeen.Count + " host" + (inputs.HostsSeen.Count == 1 ? "" : "s") + " contacted in 30 days, all on the documented list of " + TrustCatalog.Hosts.Count + "; every stored file is documented.",
                string.Empty, 15, AuditFix.NetworkActivity);
        }

        return new AuditCheck(CheckNames[7], HealthLevel.Critical,
            (hosts.Count > 0 ? hosts.Count + " undocumented host" + (hosts.Count == 1 ? "" : "s") : "") + (hosts.Count > 0 && files.Count > 0 ? ", " : "") +
            (files.Count > 0 ? files.Count + " undocumented file" + (files.Count == 1 ? "" : "s") : ""),
            string.Join(", ", gaps.Take(4).Select(g => g.Name)),
            hosts.Count > 0 ? "Check Network Activity for who made the request; report it on GitHub if it is " + AppBrand.Name + "." : "Check Data Access: a file " + AppBrand.Name + " does not document may come from another program or an older version.",
            15, hosts.Count > 0 ? AuditFix.NetworkActivity : AuditFix.DataAccess);
    }

    private static AuditCheck StaleAccounts(AuditInputs inputs)
    {
        DateTime cutoff = DateTime.UtcNow.AddDays(-90);
        bool history = inputs.Launches.Count > 0 && inputs.Launches.Min(l => l.StartedUtc) < cutoff;
        var lastUse = inputs.Launches.GroupBy(l => l.Account, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Max(l => l.StartedUtc), StringComparer.OrdinalIgnoreCase);
        List<string> stale = history ? inputs.Accounts.Where(a => !lastUse.TryGetValue(a.Alias, out DateTime t) || t < cutoff).Select(a => a.Alias).ToList() : new List<string>();
        return stale.Count == 0
            ? new AuditCheck("Unused Accounts", HealthLevel.NotApplicable, history ? "Every account was used in the last 90 days" : "Launch History is younger than 90 days", "Accounts you no longer use are cookies you no longer need.", string.Empty, 0)
            : new AuditCheck("Unused Accounts", HealthLevel.Warning, stale.Count + " account" + (stale.Count == 1 ? "" : "s") + " unused for 90+ days", string.Join(", ", stale.Take(5).Select(PrivacyMode.Mask)),
                "Remove accounts you no longer use (Accounts): fewer stored cookies, less to protect.", 5);
    }

    private static AuditCheck Webhook(AuditInputs inputs) =>
        string.IsNullOrWhiteSpace(inputs.Settings.DiscordWebhookUrl)
            ? new AuditCheck("Webhook URL", HealthLevel.NotApplicable, "None stored", "No Discord webhook is configured.", string.Empty, 0)
            : new AuditCheck("Webhook URL", HealthLevel.NotApplicable, "Stored in settings.json" + (inputs.Settings.EnableWebhookAlerts ? " (alerts on)" : " (alerts off)"),
                "Anyone with this URL can post to your channel; it is sent only to discord.com and only for the alerts you chose.",
                "Delete the webhook in Discord if this PC is shared, and create a new one.", 0);

    // =====================================================================
    // Transparency Score
    // =====================================================================

    private static IReadOnlyList<TransparencyItem> TransparencyItems(AuditInputs inputs, IReadOnlyList<AuditCheck> checks)
    {
        IReadOnlyList<CatalogGap> gaps = TrustCatalog.Validate(inputs.HostsSeen, inputs.DataFolder, inputs.ProgramFolder);
        int hostGaps = gaps.Count(g => g.Kind == "Host");
        int fileGaps = gaps.Count - hostGaps;
        AuditCheck? cookies = checks.FirstOrDefault(c => c.Name == CheckNames[0]);
        AuditCheck? release = checks.FirstOrDefault(c => c.Name == CheckNames[5]);
        IReadOnlyList<SystemChange> changes = SystemChangeLedger.Build(inputs.DataFolder, inputs.Strap, null);
        int restorable = changes.Count(c => c.RestoreAvailable);

        const string sample = @"C:\Users\Someone\AppData\Local\YTZStrap 192.168.1.20 2001:db8::1";
        string scrubbed = DiagnosticReport.Sanitize(sample);
        bool scrubOk = !scrubbed.Contains("Someone", StringComparison.Ordinal) && !scrubbed.Contains("192.168.1.20", StringComparison.Ordinal) && !scrubbed.Contains(@"C:\", StringComparison.Ordinal);

        return new[]
        {
            new TransparencyItem("Documented Hosts", hostGaps == 0 ? HealthLevel.Good : HealthLevel.Critical, hostGaps == 0 ? "Every contacted host is on the list of " + TrustCatalog.Hosts.Count : hostGaps + " undocumented", 20),
            new TransparencyItem("Documented Storage", fileGaps == 0 ? HealthLevel.Good : HealthLevel.Warning, fileGaps == 0 ? "Every stored file and folder is documented" : fileGaps + " undocumented item(s)", 15),
            new TransparencyItem("Encrypted Cookies", cookies?.Level ?? HealthLevel.Warning, cookies?.Result ?? "Not checked", 20),
            new TransparencyItem("Scrubbed Exports", scrubOk ? HealthLevel.Good : HealthLevel.Critical, scrubOk ? "Self-test: names, paths and addresses are removed" : "Self-test failed: the scrubber missed something", 15),
            new TransparencyItem("Verified Changes", restorable == changes.Count ? HealthLevel.Good : HealthLevel.Warning, changes.Count == 0 ? "Nothing changed outside " + AppBrand.Name + "'s folders" : restorable + " of " + changes.Count + " changes restorable", 15),
            new TransparencyItem("Network Activity Recorded", NetworkActivityLog.Folder != null ? HealthLevel.Good : HealthLevel.Warning, NetworkActivityLog.Folder != null ? "Every request is listed (no contents)" : "Recording in memory only", 10),
            new TransparencyItem("Verified Release", release?.Level == HealthLevel.Good ? HealthLevel.Good : release?.Level == HealthLevel.Critical ? HealthLevel.Critical : HealthLevel.Warning,
                release?.Level == HealthLevel.Good ? "Matches GitHub's published SHA-256" : release?.Level == HealthLevel.Critical ? "Does not match the published release" : "Not compared (unsigned build: see the SHA-256)", 5)
        };
    }
}
