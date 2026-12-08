using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RobloxAccountManager;

/// <summary>Phase 4: the outcome of a config export or import.</summary>
public sealed record StrapBackupResult(bool Success, int Files, long Bytes, int Excluded, string Note, string? SafetyBackup = null);

/// <summary>
/// Phase 4 (Strap Launcher): Config Backup export/import (.zip).
///
/// Only StrapData\ is ever read or written: settings, FastFlag profiles, Flag Packs, the server
/// region table, Mods\ and Mods-Potato\. Account data lives next to the executable
/// (accounts.json, cookies, daily backups), outside StrapData, so it is never included; as a
/// second guard, any file that looks like a credential (.dat, .key, .pfx, names containing
/// cookie, token, password, secret, credential, auth...) is excluded on export AND refused on
/// import. Caches, logs, temp files and the vanilla ModsBackup\ (large and tied to one Roblox
/// version) are left out too, except ModsBackup\client_theme\ (Phase 10: the Roblox UI theme
/// manifests and verified originals), which is kept but never replaces one already on disk.
///
/// Import checks the manifest, every entry name (no rooted paths, no "..", must resolve inside
/// StrapData), entry count and sizes before anything is written, saves the current config to
/// StrapData\ConfigBackups\pre-import-*.zip first, then extracts with temp-file + replace.
/// Files not in the zip are kept.
/// </summary>
public static class StrapConfigBackup
{
    public const string ManifestName = "strap-backup.json";
    public const string FormatName = "StrapConfigBackup";
    public const string RootName = FlagWatchdogEngine.StrapDataFolderName;
    public const string SafetyFolderName = "ConfigBackups";
    public const int FormatVersion = 1;

    private const int MaxEntries = 20000;
    private const long MaxEntryBytes = 256L * 1024 * 1024;
    private const long MaxTotalBytes = 2L * 1024 * 1024 * 1024;

    // Top-level StrapData folders never bundled (rebuilt or machine/version specific).
    private static readonly HashSet<string> ExcludedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        AssetModManager.BackupFolderName, // ModsBackup: vanilla copies for one Roblox version
        SafetyFolderName,
        "logs",
        "cache"
    };

    // Files that are caches, logs or temp files.
    private static readonly HashSet<string> ExcludedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "game_cache.json",
        "bootstrap.log",
        // Phase 6: the session log (account aliases and disconnect history, not config).
        SessionHistoryManager.FileName
    };

    private static readonly HashSet<string> ExcludedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Credentials / secrets
        ".dat", ".key", ".pfx", ".p12", ".pem", ".cookie", ".cookies", ".db", ".sqlite", ".ldb",
        // Logs and temp files
        ".log", ".tmp", ".bak", ".bad", ".strap-safemode-backup"
    };

    private static readonly string[] SensitiveNameParts =
    {
        "cookie", "token", "credential", "password", "passwd", "secret", "roblosecurity", "auth", "account", "session"
    };

    /// <summary>Phase 10: ModsBackup\client_theme\&lt;version&gt;\... (Roblox UI theme backups).</summary>
    private static bool IsClientThemeBackup(string[] parts) =>
        parts.Length > 3 &&
        string.Equals(parts[0], AssetModManager.BackupFolderName, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(parts[1], ClientThemeSyncManager.BackupSubFolder, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when a StrapData-relative path must not be exported or imported, with the reason.
    /// </summary>
    public static bool IsExcluded(string relativePath, out string reason)
    {
        reason = string.Empty;
        string rel = relativePath.Replace('/', '\\').TrimStart('\\');
        string[] parts = rel.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            reason = "empty name";
            return true;
        }

        // Phase 10: the Roblox UI theme backups (ModsBackup\client_theme\: manifests and the
        // SHA-256 verified vanilla originals) are part of a config backup; the rest of
        // ModsBackup\ is not.
        bool clientTheme = IsClientThemeBackup(parts);

        if (parts.Length > 1 && ExcludedFolders.Contains(parts[0]) && !clientTheme)
        {
            reason = parts[0] + "\\ is not part of a config backup";
            return true;
        }

        string file = parts[^1];
        string lower = file.ToLowerInvariant();

        // Mods\ hold game assets and FlagPacks\ hold user-named FastFlag packs whose names may
        // legitimately contain words like "session" or "account"; only the extension rules
        // apply there (packs must be .json and are validated as FastFlag JSON when loaded).
        bool assetFolder = clientTheme ||
                           parts.Length > 1 &&
                           (string.Equals(parts[0], AssetModManager.ModsFolderName, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(parts[0], AssetModManager.PotatoFolderName, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(parts[0], AssetModManager.SlotsFolderName, StringComparison.OrdinalIgnoreCase) || // Phase 9
                            string.Equals(parts[0], SkyboxManager.PacksFolderName, StringComparison.OrdinalIgnoreCase) ||   // Phase 9
                            string.Equals(parts[0], FlagPackManager.FolderName, StringComparison.OrdinalIgnoreCase));

        if (parts.Length > 1 && string.Equals(parts[0], FlagPackManager.FolderName, StringComparison.OrdinalIgnoreCase) &&
            !lower.EndsWith(FlagPackManager.Extension, StringComparison.Ordinal))
        {
            reason = "only .json files belong in FlagPacks\\";
            return true;
        }

        if (ExcludedFileNames.Contains(file))
        {
            reason = "cache or log file";
            return true;
        }

        foreach (string ext in ExcludedExtensions)
        {
            if (lower.EndsWith(ext, StringComparison.Ordinal))
            {
                reason = ext is ".log" or ".tmp" or ".bak" or ".bad" or ".strap-safemode-backup"
                    ? "log or temp file"
                    : "credential-type file (" + ext + ")";
                return true;
            }
        }

        if (!assetFolder)
        {
            foreach (string part in SensitiveNameParts)
            {
                if (lower.Contains(part, StringComparison.Ordinal))
                {
                    reason = "name looks like a credential (" + part + ")";
                    return true;
                }
            }
        }

        return false;
    }

    // =====================================================================
    // Export
    // =====================================================================

    /// <summary>Writes a .zip of the StrapData config to zipPath (replaced if it exists).</summary>
    public static StrapBackupResult Export(string dataFolder, string zipPath, string appVersion)
    {
        string root = Path.GetFullPath(dataFolder);
        if (!Directory.Exists(root))
        {
            return new StrapBackupResult(false, 0, 0, 0, "There is no " + RootName + " folder yet.");
        }

        string temp = zipPath + ".tmp";
        int files = 0;
        int excluded = 0;
        long bytes = 0;

        try
        {
            string? zipFolder = Path.GetDirectoryName(Path.GetFullPath(zipPath));
            if (!string.IsNullOrEmpty(zipFolder)) Directory.CreateDirectory(zipFolder);
            string zipFull = Path.GetFullPath(zipPath);

            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    string full = Path.GetFullPath(path);
                    if (string.Equals(full, zipFull, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(full, Path.GetFullPath(temp), StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string rel = Path.GetRelativePath(root, full);
                    if (rel.StartsWith("..", StringComparison.Ordinal) || IsExcluded(rel, out _))
                    {
                        excluded++;
                        continue;
                    }

                    var info = new FileInfo(full);
                    if (info.Length > MaxEntryBytes || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        excluded++;
                        continue;
                    }

                    ZipArchiveEntry entry = zip.CreateEntry(RootName + "/" + rel.Replace('\\', '/'), CompressionLevel.Optimal);
                    entry.LastWriteTime = info.LastWriteTime;

                    using (Stream input = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (Stream output = entry.Open())
                    {
                        input.CopyTo(output);
                    }

                    files++;
                    bytes += info.Length;
                }

                var manifest = new JsonObject
                {
                    ["Format"] = FormatName,
                    ["Version"] = FormatVersion,
                    ["AppVersion"] = appVersion,
                    ["CreatedUtc"] = DateTime.UtcNow.ToString("o"),
                    ["Files"] = files,
                    ["Bytes"] = bytes,
                    ["Contains"] = "StrapData settings, FastFlag profiles, Flag Packs, Mods, Mods-Potato. No accounts, cookies or tokens."
                };

                ZipArchiveEntry manifestEntry = zip.CreateEntry(ManifestName, CompressionLevel.Optimal);
                using (var writer = new StreamWriter(manifestEntry.Open(), new UTF8Encoding(false)))
                {
                    writer.Write(manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                }
            }

            File.Move(temp, zipPath, overwrite: true);
            return new StrapBackupResult(true, files, bytes, excluded,
                "Exported " + files + " file(s), " + FormatSize(bytes) + " (" + excluded + " excluded).");
        }
        catch (Exception ex)
        {
            TryDelete(temp);
            return new StrapBackupResult(false, files, bytes, excluded, "Export failed: " + ex.Message);
        }
    }

    // =====================================================================
    // Import
    // =====================================================================

    /// <summary>
    /// Restores a backup made by Export into dataFolder. The current config is saved to
    /// StrapData\ConfigBackups\ first. Nothing is written when any check fails.
    /// </summary>
    public static StrapBackupResult Import(string zipPath, string dataFolder, string appVersion)
    {
        string root = Path.GetFullPath(dataFolder);
        string rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;

        try
        {
            using var zip = ZipFile.OpenRead(zipPath);

            // ---- Manifest ----
            ZipArchiveEntry? manifestEntry = zip.GetEntry(ManifestName);
            if (manifestEntry == null)
            {
                return new StrapBackupResult(false, 0, 0, 0, "This .zip is not a Strap config backup (no " + ManifestName + ").");
            }

            JsonNode? manifest;
            using (var reader = new StreamReader(manifestEntry.Open(), Encoding.UTF8))
            {
                manifest = JsonNode.Parse(reader.ReadToEnd());
            }

            if (manifest?["Format"]?.GetValue<string>() != FormatName)
            {
                return new StrapBackupResult(false, 0, 0, 0, "This .zip is not a Strap config backup.");
            }

            int version = manifest["Version"]?.GetValue<int>() ?? 0;
            if (version < 1 || version > FormatVersion)
            {
                return new StrapBackupResult(false, 0, 0, 0, "This backup was made by a newer version (format " + version + ").");
            }

            // ---- Check every entry before writing anything ----
            if (zip.Entries.Count > MaxEntries)
            {
                return new StrapBackupResult(false, 0, 0, 0, "The backup has too many files.");
            }

            var plan = new List<(ZipArchiveEntry Entry, string Target)>();
            int excluded = 0;
            long total = 0;

            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                if (entry.FullName == ManifestName) continue;
                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue; // Folder entry.

                string name = entry.FullName.Replace('\\', '/');
                if (!name.StartsWith(RootName + "/", StringComparison.OrdinalIgnoreCase))
                {
                    excluded++;
                    continue;
                }

                string rel = name[(RootName.Length + 1)..].Replace('/', '\\');
                string[] parts = rel.Split('\\', StringSplitOptions.RemoveEmptyEntries);

                if (rel.Length == 0 || Path.IsPathRooted(rel) || rel.Contains(':') ||
                    parts.Any(p => p == ".." || p == "."))
                {
                    return new StrapBackupResult(false, 0, 0, 0, "Refused: the backup contains an unsafe path (" + entry.FullName + ").");
                }

                if (IsExcluded(rel, out _))
                {
                    excluded++;
                    continue;
                }

                // Phase 10: a Roblox UI theme backup that already exists here describes what is
                // really on this disk; it is never replaced by an imported one.
                if (IsClientThemeBackup(parts) &&
                    Directory.Exists(Path.Combine(root, parts[0], parts[1], parts[2])))
                {
                    excluded++;
                    continue;
                }

                if (entry.Length > MaxEntryBytes)
                {
                    return new StrapBackupResult(false, 0, 0, 0, "Refused: " + entry.FullName + " is too large.");
                }

                total += entry.Length;
                if (total > MaxTotalBytes)
                {
                    return new StrapBackupResult(false, 0, 0, 0, "Refused: the backup is too large.");
                }

                string target = Path.GetFullPath(Path.Combine(root, rel));
                if (!target.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
                {
                    return new StrapBackupResult(false, 0, 0, 0, "Refused: the backup contains an unsafe path (" + entry.FullName + ").");
                }

                plan.Add((entry, target));
            }

            if (plan.Count == 0)
            {
                return new StrapBackupResult(false, 0, 0, excluded, "The backup has no config files to import.");
            }

            // ---- Safety copy of the current config ----
            string? safety = null;
            if (Directory.Exists(root))
            {
                string safetyFolder = Path.Combine(root, SafetyFolderName);
                Directory.CreateDirectory(safetyFolder);
                string safetyPath = Path.Combine(safetyFolder, "pre-import-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
                StrapBackupResult saved = Export(root, safetyPath, appVersion);
                if (!saved.Success)
                {
                    return new StrapBackupResult(false, 0, 0, excluded,
                        "Import stopped: the current config could not be saved first (" + saved.Note + ").");
                }

                safety = safetyPath;
            }

            // ---- Extract ----
            int files = 0;
            long bytes = 0;

            foreach ((ZipArchiveEntry entry, string target) in plan)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target) ?? root);
                string temp = target + ".import.tmp";

                try
                {
                    using (Stream input = entry.Open())
                    using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        CopyLimited(input, output, MaxEntryBytes);
                    }

                    File.Move(temp, target, overwrite: true);
                    files++;
                    bytes += entry.Length;
                }
                finally
                {
                    TryDelete(temp);
                }
            }

            return new StrapBackupResult(true, files, bytes, excluded,
                "Imported " + files + " file(s), " + FormatSize(bytes) + (excluded > 0 ? " (" + excluded + " skipped)" : string.Empty) + ".",
                safety);
        }
        catch (InvalidDataException)
        {
            return new StrapBackupResult(false, 0, 0, 0, "The file is not a valid .zip.");
        }
        catch (Exception ex)
        {
            return new StrapBackupResult(false, 0, 0, 0, "Import failed: " + ex.Message);
        }
    }

    /// <summary>Copies at most limit bytes (a zip entry may lie about its size).</summary>
    private static void CopyLimited(Stream input, Stream output, long limit)
    {
        byte[] buffer = new byte[81920];
        long copied = 0;
        int read;

        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            copied += read;
            if (copied > limit) throw new InvalidDataException("A file in the backup is larger than allowed.");
            output.Write(buffer, 0, read);
        }
    }

    public static string FormatSize(long bytes)
    {
        if (bytes >= 1024L * 1024) return (bytes / 1024d / 1024d).ToString("0.0") + " MB";
        if (bytes >= 1024) return (bytes / 1024d).ToString("0") + " KB";
        return bytes + " B";
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Best effort.
        }
    }
}
