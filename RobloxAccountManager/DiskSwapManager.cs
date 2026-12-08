// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

public sealed record DiskSwapResult(bool Success, bool NothingToDo, string Selection, int Written, int Locked, string Note);

/// <summary>
/// v1.6: the shared engine behind the font swapper and the crosshair designer. 100% disk based:
/// it only ever replaces files inside the active Roblox version folder, never a running process.
///
/// - Targets are paths relative to the version folder (content\fonts\BuilderSans-Bold.otf ...).
///   Only files that exist are touched; nothing new is added to Roblox's folder.
/// - Before a target is first replaced its vanilla copy goes to
///   StrapData\ModsBackup\&lt;sub&gt;\&lt;version-hash&gt;\files\&lt;rel&gt; with a SHA-256 record in
///   manifest.json, written and verified before anything is overwritten. When the Roblox UI tint
///   already changed the file, the tint's own verified original is the vanilla copy.
/// - Restore checks the backup's SHA-256, copies it back, checks the target again, and only then
///   deletes the backup. It works without the subclass (the uninstaller uses RestoreFolder).
/// - Re-applied right before every launch when a Roblox update replaced the files; vanilla in
///   Safe Mode. Thread-safe; nothing here throws to the caller.
/// </summary>
public abstract class DiskSwapManager : IDisposable
{
    public const string FilesFolderName = "files";
    private const int PreLaunchLockTimeoutMs = 3000;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _lock = new();
    private bool _hooked;
    private bool _disposed;

    protected DiskSwapManager(string dataFolder, string backupSubFolder, string displayName)
    {
        DataFolder = dataFolder;
        BackupSubFolder = backupSubFolder;
        DisplayName = displayName;
    }

    protected string DataFolder { get; }
    public string BackupSubFolder { get; }
    public string DisplayName { get; }
    public string BackupRoot => BackupRootFor(DataFolder, BackupSubFolder);
    public string LastNote { get; protected set; } = string.Empty;
    public Func<bool>? SafeModeCheck { get; set; }

    /// <summary>A short, stable description of the current choice ("Segoe UI Clean", "Dot 18px #D4AF37" ...).</summary>
    public abstract string SelectionKey { get; }

    /// <summary>True when the current choice is vanilla Roblox (apply = restore).</summary>
    public abstract bool SelectionIsVanilla { get; }

    /// <summary>The files to replace for the current choice (relative to the version folder; may not exist).</summary>
    protected abstract IEnumerable<string> TargetsFor(string versionFolder);

    /// <summary>Writes the replacement for rel into output. vanilla is the verified original.</summary>
    protected abstract void Render(string rel, string vanilla, string output);

    public static string BackupRootFor(string dataFolder, string sub) =>
        Path.Combine(dataFolder, AssetModManager.BackupFolderName, sub);

    // =====================================================================
    // Hook
    // =====================================================================

    public void AttachPreLaunchHook()
    {
        if (_hooked || _disposed) return;
        InputCoordinator.ClientLaunching += OnClientLaunching;
        _hooked = true;
    }

    private void OnClientLaunching()
    {
        if (_disposed) return;
        try
        {
            if (SafeModeCheck?.Invoke() == true || SelectionIsVanilla)
            {
                if (HasBackup()) RestoreCore("pre-launch", PreLaunchLockTimeoutMs);
                return;
            }

            ApplyCore("pre-launch", PreLaunchLockTimeoutMs, force: false);
        }
        catch
        {
            // A launch never fails because of a cosmetic mod.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hooked)
        {
            InputCoordinator.ClientLaunching -= OnClientLaunching;
            _hooked = false;
        }

        GC.SuppressFinalize(this);
    }

    // =====================================================================
    // Apply / restore
    // =====================================================================

    /// <summary>Puts the current choice on disk now (vanilla choice = restore).</summary>
    public DiskSwapResult Apply(string reason = "manual") =>
        SelectionIsVanilla ? RestoreCore(reason, Timeout.Infinite) : ApplyCore(reason, Timeout.Infinite, force: true);

    public DiskSwapResult Restore(string reason = "restore vanilla") => RestoreCore(reason, Timeout.Infinite);

    /// <summary>True when this manager holds verified originals for the active Roblox version.</summary>
    public bool HasBackup() =>
        TryLocateVersion(out string hash, out _) && File.Exists(ManifestPath(BackupRoot, hash));

    /// <summary>Whether rel (relative to the version folder) is currently owned by this manager.</summary>
    public static bool OwnsTarget(string dataFolder, string sub, string rel)
    {
        try
        {
            if (!TryLocateVersion(out string hash, out _)) return false;
            string manifestPath = ManifestPath(BackupRootFor(dataFolder, sub), hash);
            if (!File.Exists(manifestPath)) return false;
            ModManifest manifest = LoadManifest(manifestPath, hash);
            return manifest.Entries.ContainsKey(rel) &&
                   File.Exists(Path.Combine(BackupRootFor(dataFolder, sub), hash, FilesFolderName, rel));
        }
        catch
        {
            return false;
        }
    }

    private DiskSwapResult ApplyCore(string reason, int lockTimeoutMs, bool force)
    {
        string selection = SelectionKey;
        if (!Monitor.TryEnter(_lock, lockTimeoutMs))
        {
            return new DiskSwapResult(false, true, selection, 0, 0, DisplayName + " skipped: another operation is running.");
        }

        try
        {
            if (!TryLocateVersion(out string versionHash, out string versionFolder))
            {
                return Finish(new DiskSwapResult(false, false, selection, 0, 0, DisplayName + ": Roblox is not installed."));
            }

            List<string> targets = TargetsFor(versionFolder)
                .Where(rel => File.Exists(Path.Combine(versionFolder, rel)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (targets.Count == 0)
            {
                return Finish(new DiskSwapResult(false, false, selection, 0, 0, DisplayName + ": none of its Roblox files were found in " + versionHash + "."));
            }

            string backupFolder = Path.Combine(BackupRoot, versionHash);
            string manifestPath = ManifestPath(BackupRoot, versionHash);
            ModManifest manifest = LoadManifest(manifestPath, versionHash);

            if (!force && string.Equals(manifest.AppliedProfile, selection, StringComparison.Ordinal) &&
                targets.All(rel => MatchesApplied(manifest, rel, Path.Combine(versionFolder, rel))))
            {
                return new DiskSwapResult(true, true, selection, 0, 0, DisplayName + ": " + selection + " in place (" + versionHash + ").");
            }

            // 1. Verified vanilla copies first, recorded before anything is written.
            bool backedUp = false;
            foreach (string rel in targets)
            {
                if (manifest.Entries.ContainsKey(rel)) continue;
                if (!TryBackup(rel, Path.Combine(versionFolder, rel), versionHash, backupFolder, out ModManifestEntry? entry, out string? error))
                {
                    return Finish(new DiskSwapResult(false, false, selection, 0, 0, DisplayName + " not applied: " + error));
                }

                manifest.Entries[rel] = entry!;
                backedUp = true;
            }

            if (backedUp) SaveManifest(manifestPath, manifest);

            // 2. Files this choice no longer covers go back to vanilla (a smaller target set).
            foreach (string rel in manifest.Entries.Keys.Where(k => !targets.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList())
            {
                if (RestoreEntry(manifest, rel, versionFolder, backupFolder, out _) is RestoreOutcome.Restored or RestoreOutcome.AlreadyVanilla)
                {
                    manifest.Entries.Remove(rel);
                }
            }

            // 3. Write the replacements.
            int written = 0, locked = 0;
            string? firstError = null;
            foreach (string rel in targets)
            {
                string target = Path.Combine(versionFolder, rel);
                string temp = Path.Combine(backupFolder, Path.GetFileName(rel) + ".new");
                try
                {
                    Render(rel, Path.Combine(backupFolder, FilesFolderName, rel), temp);
                    string hash = AssetModManager.HashFile(temp);
                    if (!string.Equals(AssetModManager.HashFile(target), hash, StringComparison.Ordinal))
                    {
                        File.Copy(temp, target, overwrite: true);
                        written++;
                    }

                    manifest.Entries[rel].AppliedSha256 = hash;
                }
                catch (IOException ex) when (IsSharingViolation(ex))
                {
                    locked++;
                }
                catch (Exception ex)
                {
                    firstError ??= Path.GetFileName(rel) + ": " + ex.Message;
                }
                finally
                {
                    TryDeleteFile(temp);
                }
            }

            manifest.AppliedProfile = selection;
            manifest.UpdatedUtc = DateTime.UtcNow;
            SaveManifest(manifestPath, manifest);
            PruneStaleBackups(BackupRoot, versionHash);

            bool ok = firstError == null && locked == 0;
            string note = DisplayName + (ok ? ": applied " : ": partly applied ") + selection + " (" + written + " file(s) written" +
                          (locked > 0 ? ", " + locked + " in use by a running client (retried next launch)" : string.Empty) +
                          (firstError != null ? ", failed: " + firstError : string.Empty) + ") [" + reason + "]";
            return Finish(new DiskSwapResult(ok, false, selection, written, locked, note));
        }
        catch (Exception ex)
        {
            return Finish(new DiskSwapResult(false, false, selection, 0, 0, DisplayName + " not applied (" + reason + "): " + ex.Message));
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    private DiskSwapResult RestoreCore(string reason, int lockTimeoutMs)
    {
        if (!Monitor.TryEnter(_lock, lockTimeoutMs))
        {
            return new DiskSwapResult(false, true, "Vanilla", 0, 0, DisplayName + " skipped: another operation is running.");
        }

        try
        {
            return Finish(RestoreFolder(DataFolder, BackupSubFolder, DisplayName, reason));
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    /// <summary>
    /// Restores every file recorded for the active Roblox version (SHA-256 checked before and
    /// after). Used by Restore and by the uninstaller, which has no manager instance.
    /// </summary>
    public static DiskSwapResult RestoreFolder(string dataFolder, string sub, string displayName, string reason)
    {
        try
        {
            if (!TryLocateVersion(out string versionHash, out string versionFolder))
            {
                return new DiskSwapResult(true, true, "Vanilla", 0, 0, displayName + ": Roblox is not installed, nothing to restore.");
            }

            string root = BackupRootFor(dataFolder, sub);
            string backupFolder = Path.Combine(root, versionHash);
            string manifestPath = ManifestPath(root, versionHash);
            if (!File.Exists(manifestPath))
            {
                return new DiskSwapResult(true, true, "Vanilla", 0, 0, displayName + ": already vanilla (" + versionHash + ").");
            }

            ModManifest manifest = LoadManifest(manifestPath, versionHash);
            int restored = 0, locked = 0;
            string? firstError = null;
            foreach (string rel in manifest.Entries.Keys.ToList())
            {
                switch (RestoreEntry(manifest, rel, versionFolder, backupFolder, out string? error))
                {
                    case RestoreOutcome.Restored:
                        restored++;
                        manifest.Entries.Remove(rel);
                        break;
                    case RestoreOutcome.AlreadyVanilla:
                        manifest.Entries.Remove(rel);
                        break;
                    case RestoreOutcome.Locked:
                        locked++;
                        break;
                    default:
                        firstError ??= error;
                        break;
                }
            }

            if (manifest.Entries.Count == 0)
            {
                TryDeleteFile(manifestPath);
                try
                {
                    if (Directory.Exists(backupFolder)) Directory.Delete(backupFolder, recursive: true);
                }
                catch
                {
                    // Empty leftovers only.
                }
            }
            else
            {
                manifest.AppliedProfile = "Partly vanilla";
                SaveManifest(manifestPath, manifest);
            }

            bool ok = firstError == null && locked == 0;
            string note = displayName + (ok ? ": vanilla restored" : ": partly restored") + " (" + restored + " file(s) written" +
                          (locked > 0 ? ", " + locked + " in use (retried next launch)" : string.Empty) +
                          (firstError != null ? ", failed: " + firstError : string.Empty) + ") [" + reason + "]";
            return new DiskSwapResult(ok, false, "Vanilla", restored, locked, note);
        }
        catch (Exception ex)
        {
            return new DiskSwapResult(false, false, "Vanilla", 0, 0, displayName + " not restored (" + reason + "): " + ex.Message);
        }
    }

    private enum RestoreOutcome { Restored, AlreadyVanilla, Locked, Failed }

    private static RestoreOutcome RestoreEntry(ModManifest manifest, string rel, string versionFolder, string backupFolder, out string? error)
    {
        error = null;
        ModManifestEntry entry = manifest.Entries[rel];
        string backup = Path.Combine(backupFolder, FilesFolderName, rel);
        string target = Path.Combine(versionFolder, rel);
        try
        {
            if (!File.Exists(backup) || !string.Equals(AssetModManager.HashFile(backup), entry.OriginalSha256, StringComparison.Ordinal))
            {
                error = "the backup of " + Path.GetFileName(rel) + " is missing or failed its SHA-256 check (reinstall Roblox to repair it)";
                return RestoreOutcome.Failed;
            }

            bool same = File.Exists(target) && string.Equals(AssetModManager.HashFile(target), entry.OriginalSha256, StringComparison.Ordinal);
            if (!same)
            {
                File.Copy(backup, target, overwrite: true);
                if (!string.Equals(AssetModManager.HashFile(target), entry.OriginalSha256, StringComparison.Ordinal))
                {
                    error = Path.GetFileName(rel) + " did not verify after the restore";
                    return RestoreOutcome.Failed;
                }
            }

            TryDeleteFile(backup);
            return same ? RestoreOutcome.AlreadyVanilla : RestoreOutcome.Restored;
        }
        catch (IOException ex) when (IsSharingViolation(ex))
        {
            return RestoreOutcome.Locked;
        }
        catch (Exception ex)
        {
            error = Path.GetFileName(rel) + ": " + ex.Message;
            return RestoreOutcome.Failed;
        }
    }

    /// <summary>"Applied", "Vanilla" or a short reason it is not in place, for the UI.</summary>
    public string DescribeStatus()
    {
        try
        {
            if (!TryLocateVersion(out string hash, out string versionFolder)) return "Roblox not found.";
            string manifestPath = ManifestPath(BackupRoot, hash);
            if (!File.Exists(manifestPath)) return SelectionIsVanilla ? "Vanilla." : "Not applied to " + hash + " yet.";
            ModManifest manifest = LoadManifest(manifestPath, hash);
            bool intact = manifest.Entries.All(e => MatchesApplied(manifest, e.Key, Path.Combine(versionFolder, e.Key)));
            if (!intact) return "Changed on disk (a Roblox update?): Apply puts it back.";
            return string.Equals(manifest.AppliedProfile, SelectionKey, StringComparison.Ordinal)
                ? manifest.AppliedProfile + " verified (SHA-256, " + manifest.Entries.Count + " file(s))."
                : "On disk: " + manifest.AppliedProfile + " (Apply to change).";
        }
        catch (Exception ex)
        {
            return "Status unavailable: " + ex.Message;
        }
    }

    // =====================================================================
    // Disk helpers
    // =====================================================================

    protected static bool TryLocateVersion(out string versionHash, out string versionFolder)
    {
        versionHash = string.Empty;
        versionFolder = string.Empty;
        string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
        string? folder = exe == null ? null : Path.GetDirectoryName(exe);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return false;
        versionFolder = folder;
        versionHash = Path.GetFileName(folder);
        return true;
    }

    private static string ManifestPath(string root, string versionHash) => Path.Combine(root, versionHash, AssetModManager.ManifestFileName);

    private static bool MatchesApplied(ModManifest manifest, string rel, string target) =>
        manifest.Entries.TryGetValue(rel, out ModManifestEntry? entry) &&
        !string.IsNullOrEmpty(entry.AppliedSha256) && File.Exists(target) &&
        string.Equals(AssetModManager.HashFile(target), entry.AppliedSha256, StringComparison.Ordinal);

    private bool TryBackup(string rel, string target, string versionHash, string backupFolder, out ModManifestEntry? entry, out string? error)
    {
        entry = null;
        error = null;
        try
        {
            string source = target;

            // The Roblox UI tint may already have recoloured a texture: its verified original is vanilla.
            string themeRoot = Path.Combine(DataFolder, AssetModManager.BackupFolderName, ClientThemeSyncManager.BackupSubFolder, versionHash);
            string themeCopy = Path.Combine(themeRoot, ClientThemeSyncManager.FilesFolderName, rel);
            string themeManifest = Path.Combine(themeRoot, AssetModManager.ManifestFileName);
            if (File.Exists(themeCopy) && File.Exists(themeManifest))
            {
                ModManifest theme = JsonSerializer.Deserialize<ModManifest>(File.ReadAllText(themeManifest), JsonOptions) ?? new ModManifest();
                ModManifestEntry? known = theme.Entries.FirstOrDefault(e => string.Equals(e.Key, rel, StringComparison.OrdinalIgnoreCase)).Value;
                if (known != null && string.Equals(AssetModManager.HashFile(themeCopy), known.OriginalSha256, StringComparison.Ordinal)) source = themeCopy;
            }

            string backup = Path.Combine(backupFolder, FilesFolderName, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            string originalHash = AssetModManager.HashFile(source);
            string temp = backup + ".tmp";
            File.Copy(source, temp, overwrite: true);
            if (!string.Equals(AssetModManager.HashFile(temp), originalHash, StringComparison.Ordinal))
            {
                TryDeleteFile(temp);
                error = "the backup of " + Path.GetFileName(rel) + " did not verify (SHA-256 mismatch)";
                return false;
            }

            File.Move(temp, backup, overwrite: true);
            entry = new ModManifestEntry
            {
                OriginalExisted = true,
                OriginalSha256 = originalHash,
                OriginalLength = new FileInfo(source).Length,
                BackedUpUtc = DateTime.UtcNow
            };
            return true;
        }
        catch (Exception ex)
        {
            error = "could not back up " + Path.GetFileName(rel) + ": " + ex.Message;
            return false;
        }
    }

    private static ModManifest LoadManifest(string path, string versionHash)
    {
        try
        {
            if (File.Exists(path))
            {
                ModManifest? manifest = JsonSerializer.Deserialize<ModManifest>(File.ReadAllText(path), JsonOptions);
                if (manifest != null)
                {
                    manifest.Entries = new Dictionary<string, ModManifestEntry>(manifest.Entries, StringComparer.OrdinalIgnoreCase);
                    return manifest;
                }
            }
        }
        catch
        {
            // A damaged manifest is replaced; the backups stay where they are.
        }

        return new ModManifest { VersionHash = versionHash, AppliedProfile = "Vanilla" };
    }

    private static void SaveManifest(string path, ModManifest manifest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(manifest, JsonOptions), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    private static void PruneStaleBackups(string root, string currentHash)
    {
        try
        {
            string versions = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions");
            foreach (string folder in Directory.GetDirectories(root))
            {
                string hash = Path.GetFileName(folder);
                if (string.Equals(hash, currentHash, StringComparison.OrdinalIgnoreCase)) continue;
                if (Directory.Exists(Path.Combine(versions, hash))) continue;
                Directory.Delete(folder, recursive: true);
            }
        }
        catch
        {
            // Best effort.
        }
    }

    private DiskSwapResult Finish(DiskSwapResult result)
    {
        LastNote = result.Note;
        return result;
    }

    protected static bool IsSharingViolation(IOException ex) => (ex.HResult & 0xFFFF) is 32 or 33;

    protected static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Ignore.
        }
    }
}
