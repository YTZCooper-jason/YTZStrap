// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

public sealed record LoadingApplyResult(bool Success, bool NothingToDo, string Preset, int Written, int Locked, string Note);

public sealed record LoadingStatus(string? VersionHash, string Selected, string AppliedOnDisk, bool Intact, int TargetCount, string Note);

/// <summary>
/// v1.4: In-game Roblox Loading Screen Customizer. 100% disk based, like the skybox.
///
/// - Targets: the loading-screen background textures of the active Roblox version,
///   content\textures\loading\loadingTexture.png and darkLoadingTexture.png (512 x 512 tiles on
///   the client this was written against; the size is always read from disk).
/// - Presets: Vanilla, Obsidian Gold, Midnight Nebula, Cyber Grid, Minimal Black (drawn with
///   System.Drawing, seamless so they tile), or Custom Image (any PNG/JPG, cropped to fill).
/// - Before a texture is replaced for the first time its vanilla copy goes to
///   StrapData\ModsBackup\loading_screen\&lt;version-hash&gt;\ with a SHA-256 record (written before
///   anything is overwritten). When the Roblox UI tint already changed the file, the tint's own
///   verified original is used as the vanilla copy. Restore checks the SHA-256 first.
/// - The choice lives in StrapData\LoadingScreen\selected.txt, so the browser bootstrapper and the
///   Roblox UI tint (which leaves these two files alone while a custom screen is chosen) see it.
/// - Re-applied right before every launch when a Roblox update replaced it; vanilla in Safe Mode.
/// Thread-safe; nothing here throws to the caller.
/// </summary>
public sealed class LoadingScreenManager : IDisposable
{
    public const string VanillaPreset = "Vanilla Default";
    public const string CustomPreset = "Custom Image";
    public const string BackupSubFolder = "loading_screen";
    public const string FolderName = "LoadingScreen";
    public const string CustomImageFileName = "custom_background.png";
    public const string SplashBannerFileName = "splash_banner.png";
    public const string SelectionFileName = "selected.txt";
    private const string ManifestFileName = "manifest.json";
    private const int PreLaunchLockTimeoutMs = 3000;
    private const long MaxImportBytes = 24L * 1024 * 1024;

    public static readonly IReadOnlyList<string> BuiltInPresets = new[]
    {
        VanillaPreset, "Obsidian Gold", "Midnight Nebula", "Cyber Grid", "Minimal Black"
    };

    /// <summary>Relative to the version folder (the same form the Roblox UI tint uses).</summary>
    public static readonly IReadOnlyList<string> TargetFiles = new[]
    {
        Path.Combine("content", "textures", "loading", "loadingTexture.png"),
        Path.Combine("content", "textures", "loading", "darkLoadingTexture.png")
    };

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _lock = new();
    private readonly string _dataFolder;
    private bool _hooked;
    private bool _disposed;

    public LoadingScreenManager(string dataFolder)
    {
        _dataFolder = dataFolder;
    }

    public Func<bool>? SafeModeCheck { get; set; }

    public string Folder => Path.Combine(_dataFolder, FolderName);
    public string CustomImagePath => Path.Combine(Folder, CustomImageFileName);
    public string SplashBannerPath => Path.Combine(Folder, SplashBannerFileName);
    public string BackupRoot => Path.Combine(_dataFolder, AssetModManager.BackupFolderName, BackupSubFolder);
    public string LastNote { get; private set; } = "Loading screen not applied yet.";

    /// <summary>The chosen preset (StrapData\LoadingScreen\selected.txt).</summary>
    public string SelectedPreset
    {
        get => ReadSelection(_dataFolder);
        set
        {
            string preset = string.IsNullOrWhiteSpace(value) ? VanillaPreset : value.Trim();
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(Path.Combine(Folder, SelectionFileName), preset, new UTF8Encoding(false));
            }
            catch
            {
                // The choice is not remembered; the apply still runs.
            }
        }
    }

    public IReadOnlyList<string> ListPresets() =>
        File.Exists(CustomImagePath) ? BuiltInPresets.Append(CustomPreset).ToList() : BuiltInPresets;

    public static string ReadSelection(string dataFolder)
    {
        try
        {
            string path = Path.Combine(dataFolder, FolderName, SelectionFileName);
            if (File.Exists(path))
            {
                string text = File.ReadAllText(path).Trim();
                if (text.Length > 0) return text;
            }
        }
        catch
        {
            // Vanilla.
        }

        return VanillaPreset;
    }

    /// <summary>
    /// For the Roblox UI tint: true when rel (relative to the version folder) is a loading-screen
    /// texture and a custom loading screen is chosen, so the tint leaves that file alone.
    /// </summary>
    public static bool OwnsTarget(string dataFolder, string rel)
    {
        if (!TargetFiles.Any(t => string.Equals(t, rel, StringComparison.OrdinalIgnoreCase))) return false;
        if (string.Equals(ReadSelection(dataFolder), VanillaPreset, StringComparison.OrdinalIgnoreCase)) return false;

        // Only once this manager holds its own verified vanilla copy for the active version, so
        // the tint never lets go of its backup before the loading screen has one.
        try
        {
            string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
            if (exe == null) return false;
            string hash = Path.GetFileName(Path.GetDirectoryName(exe)!);
            string folder = Path.Combine(dataFolder, AssetModManager.BackupFolderName, BackupSubFolder, hash);
            return File.Exists(Path.Combine(folder, ManifestFileName)) && File.Exists(Path.Combine(folder, Path.GetFileName(rel)));
        }
        catch
        {
            return false;
        }
    }

    // =====================================================================
    // Hook
    // =====================================================================

    /// <summary>Subscribe after the skybox and before the Roblox UI tint.</summary>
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
            if (SafeModeCheck?.Invoke() == true)
            {
                RestoreCore("Safe Mode pre-launch", PreLaunchLockTimeoutMs);
                return;
            }

            EnsureCore(SelectedPreset, "pre-launch", PreLaunchLockTimeoutMs);
        }
        catch
        {
            // A launch never fails because of the loading screen.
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
    }

    // =====================================================================
    // Custom image / splash banner
    // =====================================================================

    /// <summary>Copies a PNG/JPG/BMP into StrapData\LoadingScreen\ (re-encoded as PNG, at most 2048 px).</summary>
    public bool TryImportImage(string source, bool asSplashBanner, out string error)
    {
        error = string.Empty;

        try
        {
            var info = new FileInfo(source);
            if (!info.Exists || info.Length == 0 || info.Length > MaxImportBytes)
            {
                error = "Pick an image file of at most " + MaxImportBytes / (1024 * 1024) + " MB.";
                return false;
            }

            using var stream = new MemoryStream(File.ReadAllBytes(source));
            using Image image = Image.FromStream(stream, false, true);
            if (image.Width < 16 || image.Height < 16)
            {
                error = "The image is too small (at least 16 x 16).";
                return false;
            }

            float scale = Math.Min(1f, 2048f / Math.Max(image.Width, image.Height));
            using var copy = new Bitmap(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)), PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(copy))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(image, new Rectangle(0, 0, copy.Width, copy.Height));
            }

            Directory.CreateDirectory(Folder);
            string target = asSplashBanner ? SplashBannerPath : CustomImagePath;
            string temp = target + ".tmp";
            copy.Save(temp, ImageFormat.Png);
            File.Move(temp, target, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            error = "That image could not be used: " + ex.Message;
            return false;
        }
    }

    public bool RemoveSplashBanner()
    {
        try
        {
            if (File.Exists(SplashBannerPath)) File.Delete(SplashBannerPath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    // =====================================================================
    // Apply / restore
    // =====================================================================

    public LoadingApplyResult Apply(string preset, string reason = "manual")
    {
        SelectedPreset = preset;
        return string.Equals(preset, VanillaPreset, StringComparison.OrdinalIgnoreCase)
            ? RestoreCore(reason, Timeout.Infinite)
            : ApplyCore(preset, reason, Timeout.Infinite, force: true);
    }

    public LoadingApplyResult RestoreVanilla(string reason = "restore vanilla loading screen")
    {
        SelectedPreset = VanillaPreset;
        return RestoreCore(reason, Timeout.Infinite);
    }

    public LoadingApplyResult EnsureSelectedApplied(string reason = "verify") =>
        EnsureCore(SelectedPreset, reason, Timeout.Infinite);

    private LoadingApplyResult EnsureCore(string preset, string reason, int lockTimeoutMs)
    {
        if (string.Equals(preset, VanillaPreset, StringComparison.OrdinalIgnoreCase))
        {
            if (!TryLocate(out string hash, out _) || !File.Exists(ManifestPath(hash)))
            {
                return new LoadingApplyResult(true, true, VanillaPreset, 0, 0, "Loading screen: vanilla.");
            }

            return RestoreCore(reason, lockTimeoutMs);
        }

        if (string.Equals(preset, CustomPreset, StringComparison.OrdinalIgnoreCase) && !File.Exists(CustomImagePath))
        {
            return Finish(new LoadingApplyResult(false, true, preset, 0, 0, "Loading screen: the custom image is gone; pick it again."));
        }

        return ApplyCore(preset, reason, lockTimeoutMs, force: false);
    }

    private LoadingApplyResult ApplyCore(string preset, string reason, int lockTimeoutMs, bool force)
    {
        if (!Monitor.TryEnter(_lock, lockTimeoutMs))
        {
            return new LoadingApplyResult(false, true, preset, 0, 0, "Loading screen skipped: another operation is running.");
        }

        try
        {
            if (!TryLocate(out string versionHash, out Dictionary<string, string> targets) || targets.Count == 0)
            {
                return Finish(new LoadingApplyResult(false, false, preset, 0, 0,
                    "Loading screen: no Roblox loading textures (content\\textures\\loading) were found."));
            }

            string backupFolder = Path.Combine(BackupRoot, versionHash);
            string manifestPath = ManifestPath(versionHash);
            ModManifest manifest = LoadManifest(manifestPath, versionHash);

            if (!force && string.Equals(manifest.AppliedProfile, preset, StringComparison.OrdinalIgnoreCase) &&
                AllMatchApplied(manifest, targets))
            {
                return new LoadingApplyResult(true, true, preset, 0, 0, "Loading screen: " + preset + " in place (" + versionHash + ").");
            }

            // 1. Vanilla copies first (verified), recorded before anything is written.
            bool backedUp = false;
            foreach ((string rel, string target) in targets)
            {
                string key = Path.GetFileName(target);
                if (manifest.Entries.ContainsKey(key)) continue;

                if (!TryBackup(rel, target, versionHash, backupFolder, out ModManifestEntry? entry, out string? error))
                {
                    return Finish(new LoadingApplyResult(false, false, preset, 0, 0, "Loading screen not applied: " + error));
                }

                manifest.Entries[key] = entry!;
                backedUp = true;
            }

            if (backedUp) SaveManifest(manifestPath, manifest);

            // 2. Write each texture at its vanilla size.
            int written = 0, locked = 0;
            string? firstError = null;

            foreach ((string rel, string target) in targets)
            {
                string key = Path.GetFileName(target);
                string temp = Path.Combine(backupFolder, key + ".new");

                try
                {
                    Size size = ReadImageSize(Path.Combine(backupFolder, key));
                    bool dark = key.StartsWith("dark", StringComparison.OrdinalIgnoreCase);
                    using (Bitmap image = RenderPreset(preset, size.Width, size.Height, dark, CustomImagePath))
                    {
                        image.Save(temp, ImageFormat.Png);
                    }

                    string hash = AssetModManager.HashFile(temp);
                    if (!File.Exists(target) || !string.Equals(AssetModManager.HashFile(target), hash, StringComparison.Ordinal))
                    {
                        File.Copy(temp, target, overwrite: true);
                        written++;
                    }

                    manifest.Entries[key].AppliedSha256 = hash;
                }
                catch (IOException ex) when (IsSharingViolation(ex))
                {
                    locked++;
                }
                catch (Exception ex)
                {
                    firstError ??= key + ": " + ex.Message;
                }
                finally
                {
                    TryDeleteFile(temp);
                }
            }

            manifest.AppliedProfile = preset;
            manifest.UpdatedUtc = DateTime.UtcNow;
            SaveManifest(manifestPath, manifest);
            PruneStaleBackups(versionHash);

            bool ok = firstError == null && locked == 0;
            string note = (ok ? "Loading screen: applied " : "Loading screen: partly applied ") + preset + " (" + written + " texture(s) written" +
                          (locked > 0 ? ", " + locked + " in use by a running client (retried next launch)" : string.Empty) +
                          (firstError != null ? ", failed: " + firstError : string.Empty) + ") to " + versionHash + " [" + reason + "]";
            return Finish(new LoadingApplyResult(ok, false, preset, written, locked, note));
        }
        catch (Exception ex)
        {
            return Finish(new LoadingApplyResult(false, false, preset, 0, 0, "Loading screen not applied (" + reason + "): " + ex.Message));
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    private LoadingApplyResult RestoreCore(string reason, int lockTimeoutMs)
    {
        if (!Monitor.TryEnter(_lock, lockTimeoutMs))
        {
            return new LoadingApplyResult(false, true, VanillaPreset, 0, 0, "Loading screen skipped: another operation is running.");
        }

        try
        {
            if (!TryLocate(out string versionHash, out Dictionary<string, string> targets))
            {
                return Finish(new LoadingApplyResult(false, false, VanillaPreset, 0, 0, "Loading screen: no Roblox loading textures were found."));
            }

            string backupFolder = Path.Combine(BackupRoot, versionHash);
            string manifestPath = ManifestPath(versionHash);
            if (!File.Exists(manifestPath))
            {
                return Finish(new LoadingApplyResult(true, true, VanillaPreset, 0, 0, "Loading screen: already vanilla (" + versionHash + ")."));
            }

            ModManifest manifest = LoadManifest(manifestPath, versionHash);
            int restored = 0, locked = 0;
            string? firstError = null;

            foreach (string key in manifest.Entries.Keys.ToList())
            {
                ModManifestEntry entry = manifest.Entries[key];
                string backup = Path.Combine(backupFolder, key);
                string target = targets.Values.FirstOrDefault(t => string.Equals(Path.GetFileName(t), key, StringComparison.OrdinalIgnoreCase))
                                ?? Path.Combine(LoadingFolder(versionHash), key);

                try
                {
                    if (!File.Exists(backup) || !string.Equals(AssetModManager.HashFile(backup), entry.OriginalSha256, StringComparison.Ordinal))
                    {
                        firstError ??= "the backup of " + key + " is missing or failed its SHA-256 check (reinstall Roblox to repair it)";
                        continue;
                    }

                    if (!File.Exists(target) || !string.Equals(AssetModManager.HashFile(target), entry.OriginalSha256, StringComparison.Ordinal))
                    {
                        File.Copy(backup, target, overwrite: true);
                        if (!string.Equals(AssetModManager.HashFile(target), entry.OriginalSha256, StringComparison.Ordinal))
                        {
                            firstError ??= key + " did not verify after the restore";
                            continue;
                        }

                        restored++;
                    }

                    TryDeleteFile(backup);
                    manifest.Entries.Remove(key);
                }
                catch (IOException ex) when (IsSharingViolation(ex))
                {
                    locked++;
                }
                catch (Exception ex)
                {
                    firstError ??= key + ": " + ex.Message;
                }
            }

            if (manifest.Entries.Count == 0)
            {
                TryDeleteFile(manifestPath);
                TryDeleteEmptyFolder(backupFolder);
            }
            else
            {
                manifest.AppliedProfile = "Partly vanilla";
                SaveManifest(manifestPath, manifest);
            }

            bool ok = firstError == null && locked == 0;
            string note = (ok ? "Loading screen: vanilla restored" : "Loading screen: partly restored") + " (" + restored + " texture(s) written" +
                          (locked > 0 ? ", " + locked + " in use (retried next launch)" : string.Empty) +
                          (firstError != null ? ", failed: " + firstError : string.Empty) + ") on " + versionHash + " [" + reason + "]";
            return Finish(new LoadingApplyResult(ok, false, VanillaPreset, restored, locked, note));
        }
        catch (Exception ex)
        {
            return Finish(new LoadingApplyResult(false, false, VanillaPreset, 0, 0, "Loading screen not restored (" + reason + "): " + ex.Message));
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    public LoadingStatus GetStatus()
    {
        string selected = SelectedPreset;

        try
        {
            if (!TryLocate(out string versionHash, out Dictionary<string, string> targets))
            {
                return new LoadingStatus(null, selected, "--", false, 0, "No Roblox loading textures found.");
            }

            bool selectedVanilla = string.Equals(selected, VanillaPreset, StringComparison.OrdinalIgnoreCase);
            string manifestPath = ManifestPath(versionHash);

            if (!File.Exists(manifestPath))
            {
                return new LoadingStatus(versionHash, selected, VanillaPreset, selectedVanilla, targets.Count,
                    selectedVanilla ? "Vanilla loading screen." : "Not applied to " + versionHash + " yet: Apply (or the next launch) puts it in place.");
            }

            ModManifest manifest = LoadManifest(manifestPath, versionHash);
            bool match = AllMatchApplied(manifest, targets);
            bool same = string.Equals(manifest.AppliedProfile, selected, StringComparison.OrdinalIgnoreCase);
            bool ok = match && same;

            return new LoadingStatus(versionHash, selected, manifest.AppliedProfile, ok, targets.Count,
                ok ? manifest.AppliedProfile + " verified (SHA-256)."
                   : !match ? "The textures changed on disk (a Roblox update?): Apply puts them back."
                            : "Selected " + selected + ", on disk " + manifest.AppliedProfile + ".");
        }
        catch (Exception ex)
        {
            return new LoadingStatus(null, selected, "--", false, 0, "Status unavailable: " + ex.Message);
        }
    }

    // =====================================================================
    // Disk helpers
    // =====================================================================

    private static string LoadingFolder(string versionHash)
    {
        string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
        string version = exe == null ? versionHash : Path.GetDirectoryName(exe)!;
        return Path.Combine(version, "content", "textures", "loading");
    }

    /// <summary>The active version's loading textures (rel -> full path), only those that exist.</summary>
    private static bool TryLocate(out string versionHash, out Dictionary<string, string> targets)
    {
        versionHash = string.Empty;
        targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
        string? versionFolder = exe == null ? null : Path.GetDirectoryName(exe);
        if (string.IsNullOrEmpty(versionFolder)) return false;

        versionHash = Path.GetFileName(versionFolder);
        foreach (string rel in TargetFiles)
        {
            string path = Path.Combine(versionFolder, rel);
            if (File.Exists(path)) targets[rel] = path;
        }

        return true;
    }

    private string ManifestPath(string versionHash) => Path.Combine(BackupRoot, versionHash, ManifestFileName);

    private static bool AllMatchApplied(ModManifest manifest, Dictionary<string, string> targets)
    {
        foreach (string target in targets.Values)
        {
            if (!manifest.Entries.TryGetValue(Path.GetFileName(target), out ModManifestEntry? entry) ||
                string.IsNullOrEmpty(entry.AppliedSha256) || !File.Exists(target) ||
                !string.Equals(AssetModManager.HashFile(target), entry.AppliedSha256, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Backs up the vanilla texture. If the Roblox UI tint changed the file, its verified original
    /// (ModsBackup\client_theme\&lt;hash&gt;\files\&lt;rel&gt;) is the vanilla copy instead.
    /// </summary>
    private bool TryBackup(string rel, string target, string versionHash, string backupFolder,
        out ModManifestEntry? entry, out string? error)
    {
        entry = null;
        error = null;

        try
        {
            string source = target;
            string themeRoot = Path.Combine(_dataFolder, AssetModManager.BackupFolderName, ClientThemeSyncManager.BackupSubFolder, versionHash);
            string themeCopy = Path.Combine(themeRoot, ClientThemeSyncManager.FilesFolderName, rel);
            string themeManifest = Path.Combine(themeRoot, AssetModManager.ManifestFileName);

            if (File.Exists(themeCopy) && File.Exists(themeManifest))
            {
                ModManifest theme = JsonSerializer.Deserialize<ModManifest>(File.ReadAllText(themeManifest), JsonOptions) ?? new ModManifest();
                ModManifestEntry? known = theme.Entries.FirstOrDefault(e => string.Equals(e.Key, rel, StringComparison.OrdinalIgnoreCase)).Value;
                if (known != null && string.Equals(AssetModManager.HashFile(themeCopy), known.OriginalSha256, StringComparison.Ordinal))
                {
                    source = themeCopy;
                }
            }

            Directory.CreateDirectory(backupFolder);
            string backup = Path.Combine(backupFolder, Path.GetFileName(target));
            string originalHash = AssetModManager.HashFile(source);
            string temp = backup + ".tmp";

            File.Copy(source, temp, overwrite: true);
            if (!string.Equals(AssetModManager.HashFile(temp), originalHash, StringComparison.Ordinal))
            {
                TryDeleteFile(temp);
                error = "the backup of " + Path.GetFileName(target) + " did not verify (SHA-256 mismatch)";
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
            error = "could not back up " + Path.GetFileName(target) + ": " + ex.Message;
            return false;
        }
    }

    private static Size ReadImageSize(string path)
    {
        try
        {
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            using Image image = Image.FromStream(stream, false, false);
            return new Size(Math.Clamp(image.Width, 16, 4096), Math.Clamp(image.Height, 16, 4096));
        }
        catch
        {
            return new Size(512, 512);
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
            // A damaged manifest is replaced; vanilla files stay where they are.
        }

        return new ModManifest { VersionHash = versionHash, AppliedProfile = VanillaPreset };
    }

    private static void SaveManifest(string path, ModManifest manifest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(manifest, JsonOptions), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    private void PruneStaleBackups(string currentHash)
    {
        try
        {
            string versions = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions");
            foreach (string folder in Directory.GetDirectories(BackupRoot))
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

    private LoadingApplyResult Finish(LoadingApplyResult result)
    {
        LastNote = result.Note;
        return result;
    }

    private static bool IsSharingViolation(IOException ex) => (ex.HResult & 0xFFFF) is 32 or 33;

    private static void TryDeleteFile(string path)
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

    private static void TryDeleteEmptyFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch
        {
            // Ignore.
        }
    }

    // =====================================================================
    // Presets (System.Drawing, deterministic, seamless so they tile)
    // =====================================================================

    /// <summary>One loading background at width x height. dark = darkLoadingTexture.png (a little deeper).</summary>
    public static Bitmap RenderPreset(string preset, int width, int height, bool dark, string? customImagePath = null)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        var full = new Rectangle(0, 0, width, height);

        switch (preset)
        {
            case "Obsidian Gold":
                DrawObsidianGold(g, bitmap, width, height, dark);
                break;
            case "Midnight Nebula":
                DrawNebula(g, bitmap, width, height, dark);
                break;
            case "Cyber Grid":
                DrawCyberGrid(g, width, height, dark);
                break;
            case "Minimal Black":
                DrawMinimal(g, width, height, dark);
                break;
            case CustomPreset when customImagePath != null && File.Exists(customImagePath):
                using (var stream = new MemoryStream(File.ReadAllBytes(customImagePath)))
                using (Image image = Image.FromStream(stream))
                {
                    // Cover: fill the texture, cropping the longer side around the center.
                    float scale = Math.Max((float)width / image.Width, (float)height / image.Height);
                    float w = image.Width * scale, h = image.Height * scale;
                    g.DrawImage(image, (width - w) / 2f, (height - h) / 2f, w, h);
                    if (dark)
                    {
                        using var shade = new SolidBrush(Color.FromArgb(70, 0, 0, 0));
                        g.FillRectangle(shade, full);
                    }
                }
                break;
            default:
                // Vanilla / unknown: a neutral preview (the real vanilla file is never drawn here).
                using (var brush = new SolidBrush(Color.FromArgb(dark ? 40 : 46, dark ? 42 : 200, dark ? 46 : 190)))
                {
                    g.FillRectangle(brush, full);
                }
                break;
        }

        return bitmap;
    }

    /// <summary>
    /// A radial glow blended pixel by pixel. Distances wrap around the tile, so the texture stays
    /// seamless when Roblox repeats it.
    /// </summary>
    private static void Glow(Graphics g, Bitmap bitmap, float cx, float cy, float rx, float ry, Color color)
    {
        g.Flush(FlushIntention.Sync);
        int w = bitmap.Width, h = bitmap.Height;
        BitmapData data = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            byte[] row = new byte[w * 4];
            float strength = color.A / 255f;

            for (int y = 0; y < h; y++)
            {
                float dy = Wrap(y - cy, h) / ry;
                if (dy * dy >= 1f) continue;

                IntPtr line = data.Scan0 + y * data.Stride;
                System.Runtime.InteropServices.Marshal.Copy(line, row, 0, row.Length);

                for (int x = 0; x < w; x++)
                {
                    float dx = Wrap(x - cx, w) / rx;
                    float d2 = dx * dx + dy * dy;
                    if (d2 >= 1f) continue;

                    float a = strength * (1f - MathF.Sqrt(d2));
                    int i = x * 4;
                    row[i] = (byte)(row[i] + (color.B - row[i]) * a);
                    row[i + 1] = (byte)(row[i + 1] + (color.G - row[i + 1]) * a);
                    row[i + 2] = (byte)(row[i + 2] + (color.R - row[i + 2]) * a);
                }

                System.Runtime.InteropServices.Marshal.Copy(row, 0, line, row.Length);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    /// <summary>d folded into (-size/2, size/2], the shortest distance on a repeating tile.</summary>
    private static float Wrap(float d, int size)
    {
        d %= size;
        if (d > size / 2f) d -= size;
        else if (d < -size / 2f) d += size;
        return d;
    }

    private static void DrawObsidianGold(Graphics g, Bitmap bitmap, int w, int h, bool dark)
    {
        g.Clear(dark ? Color.FromArgb(7, 7, 9) : Color.FromArgb(12, 12, 15));

        // Diagonal gold pinstripes with a period that divides the tile, so it repeats seamlessly.
        int period = Math.Max(8, w / 8);
        using var thin = new Pen(Color.FromArgb(dark ? 36 : 52, 245, 158, 11), Math.Max(1f, w / 256f));
        using var bright = new Pen(Color.FromArgb(dark ? 70 : 96, 252, 211, 77), Math.Max(1f, w / 200f));
        for (int x = -h; x < w + h; x += period)
        {
            g.DrawLine(thin, x, 0, x + h, h);
        }

        for (int x = -h; x < w + h; x += period * 4)
        {
            g.DrawLine(bright, x, 0, x + h, h);
        }

        // A soft gold glow in the middle (wraps at the edges, so the tile stays seamless).
        Glow(g, bitmap, w / 2f, h / 2f, w * 0.35f, h * 0.35f, Color.FromArgb(dark ? 22 : 32, 245, 158, 11));
    }

    private static void DrawNebula(Graphics g, Bitmap bitmap, int w, int h, bool dark)
    {
        g.Clear(dark ? Color.FromArgb(6, 6, 18) : Color.FromArgb(11, 10, 30));
        var random = new Random(9071);
        Color[] colors =
        {
            Color.FromArgb(70, 124, 58, 237), Color.FromArgb(60, 59, 130, 246), Color.FromArgb(50, 236, 72, 153),
            Color.FromArgb(40, 245, 158, 11)
        };

        for (int i = 0; i < 14; i++)
        {
            float cx = (float)random.NextDouble() * w, cy = (float)random.NextDouble() * h;
            float rx = w * (0.18f + (float)random.NextDouble() * 0.3f), ry = h * (0.12f + (float)random.NextDouble() * 0.25f);
            Color color = colors[i % colors.Length];
            if (dark) color = Color.FromArgb(color.A * 2 / 3, color);

            Glow(g, bitmap, cx, cy, rx, ry, color);
        }

        for (int i = 0; i < w * h / 900; i++)
        {
            float x = (float)random.NextDouble() * w, y = (float)random.NextDouble() * h;
            int a = 90 + random.Next(150);
            float s = random.NextDouble() < 0.08 ? 2.2f : 1.2f;
            using var star = new SolidBrush(Color.FromArgb(dark ? a * 3 / 4 : a, 255, 255, 255));
            g.FillEllipse(star, x, y, s, s);
        }
    }

    private static void DrawCyberGrid(Graphics g, int w, int h, bool dark)
    {
        g.Clear(dark ? Color.FromArgb(5, 6, 12) : Color.FromArgb(8, 10, 20));
        int cell = Math.Max(8, w / 8);

        using var minor = new Pen(Color.FromArgb(dark ? 28 : 40, 34, 211, 238), 1f);
        for (int i = 0; i <= w; i += cell / 4) g.DrawLine(minor, i, 0, i, h);
        for (int i = 0; i <= h; i += cell / 4) g.DrawLine(minor, 0, i, w, i);

        foreach (Color color in new[] { Color.FromArgb(dark ? 80 : 120, 34, 211, 238), Color.FromArgb(dark ? 50 : 80, 217, 70, 239) })
        {
            using var glow = new Pen(Color.FromArgb(color.A / 3, color), Math.Max(3f, w / 96f));
            using var line = new Pen(color, Math.Max(1f, w / 300f));
            int shift = color.R == 34 ? 0 : cell / 2;
            for (int i = shift; i <= w; i += cell)
            {
                g.DrawLine(glow, i, 0, i, h);
                g.DrawLine(line, i, 0, i, h);
            }

            for (int i = shift; i <= h; i += cell)
            {
                g.DrawLine(glow, 0, i, w, i);
                g.DrawLine(line, 0, i, w, i);
            }
        }

        using var node = new SolidBrush(Color.FromArgb(dark ? 140 : 200, 245, 158, 11));
        float d = Math.Max(2f, w / 128f);
        for (int x = 0; x <= w; x += cell)
        {
            for (int y = 0; y <= h; y += cell)
            {
                if ((x / cell + y / cell) % 3 == 0) g.FillEllipse(node, x - d / 2, y - d / 2, d, d);
            }
        }
    }

    private static void DrawMinimal(Graphics g, int w, int h, bool dark)
    {
        g.Clear(dark ? Color.FromArgb(4, 4, 5) : Color.FromArgb(10, 10, 12));
        var random = new Random(31337);
        for (int i = 0; i < w * h / 160; i++)
        {
            int a = random.Next(4, 12);
            using var speck = new SolidBrush(Color.FromArgb(a, 255, 255, 255));
            g.FillRectangle(speck, random.Next(w), random.Next(h), 1, 1);
        }
    }
}
