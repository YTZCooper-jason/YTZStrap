// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>v1.9: the outcome of one isolated client sync.</summary>
public sealed record IsolatedSyncResult(bool Success, string? PlayerPath, string VersionHash, int Hardlinked, int Copied, int Pruned, string Note);

/// <summary>v1.9: what the one-time stock clean-up did.</summary>
public sealed record StockCleanupResult(bool Success, bool NothingToDo, int Problems, string Note);

/// <summary>
/// v1.9: the isolated YTZStrap client. Stock Roblox stays 100% vanilla.
///
/// - The newest complete vanilla version folder (%LocalAppData%\Roblox\Versions\version-xxxx\) is
///   cloned once per Roblox version into %LocalAppData%\YTZStrap\Client\version-xxxx\:
///   large immutable binaries (RobloxPlayerBeta.exe, the DLLs, shaders) are NTFS hard links
///   (CreateHardLinkW, with File.Copy as the fallback), and content\, ExtraContent\,
///   PlatformContent\ and ClientSettings\ (the folders YTZStrap modifies) are real, independent
///   copies, so nothing written there can ever reach the stock folder. Small text files are
///   copied too. The clone is built in a staging folder and moved into place in one step, then
///   older version-* folders (that no running client uses) are removed.
/// - RobloxLauncher.FindRobloxPlayerBetaPath returns the isolated RobloxPlayerBeta.exe, so every
///   mod manager (theme, skybox, loading screen, fonts, crosshair, sounds, Mods / Potato Stripper
///   and the FastFlag watchdog) and every YTZStrap launch work on this copy only. Roblox's own
///   launcher and desktop shortcut keep starting the untouched stock client.
/// - StockScope() points FindRobloxPlayerBetaPath back at the stock folder for one flow only (the
///   one-time clean-up of v1.8 leftovers and the uninstaller), so the existing SHA-256 verified
///   restore code puts the stock files back.
/// - Under --no-background-tune / --layout-audit old copies are never pruned and the stock
///   clean-up never runs (cloning only reads stock and writes YTZStrap's own folder).
/// 100% disk / Win32 file APIs: no process is ever touched.
/// </summary>
public static class IsolatedClientManager
{
    public const string ClientFolderName = "Client";
    public const string MarkerFileName = ".ytzstrap-client.json";
    public const string StateFileName = "isolated_client.json";

    /// <summary>The folders YTZStrap writes into: always real copies, never hard links.</summary>
    public static readonly IReadOnlyList<string> CopiedFolders = new[] { "content", "ExtraContent", "PlatformContent", "ClientSettings" };

    private const long HardLinkMinBytes = 1024 * 1024;
    private const int SyncMutexTimeoutMs = 180_000;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(3);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase) { ".xml", ".json", ".txt", ".ini", ".cfg" };

    private static readonly AsyncLocal<bool> StockScopeActive = new();
    private static readonly object CacheLock = new();
    private static readonly object LocalSyncLock = new();
    private static (string? Vanilla, string? Isolated, DateTime CheckedUtc) _cache;

    /// <summary>The last sync result (for Client Health and the About page).</summary>
    public static IsolatedSyncResult? LastSync { get; private set; }

    /// <summary>Raised (on the syncing thread) after a new version folder was cloned.</summary>
    public static event Action<IsolatedSyncResult>? Synced;

    public static string ClientRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppBrand.Name, ClientFolderName);

    private static string StagingRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppBrand.Name, "ClientStaging");

    public static string StockVersionsRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions");

    /// <summary>True inside StockScope(): FindRobloxPlayerBetaPath returns the stock client.</summary>
    public static bool InStockScope => StockScopeActive.Value;

    /// <summary>
    /// Points FindRobloxPlayerBetaPath at the stock Roblox folder for the current async flow
    /// only (dispose to end it). Used by the clean-up and the uninstaller, never by a launch.
    /// </summary>
    public static IDisposable StockScope()
    {
        bool previous = StockScopeActive.Value;
        StockScopeActive.Value = true;
        InvalidateCache();
        return new ScopeExit(() =>
        {
            StockScopeActive.Value = previous;
            InvalidateCache();
        });
    }

    private sealed class ScopeExit(Action exit) : IDisposable
    {
        private Action? _exit = exit;

        public void Dispose()
        {
            Interlocked.Exchange(ref _exit, null)?.Invoke();
        }
    }

    /// <summary>True when a Roblox version folder named hash exists (stock, Program Files or isolated).</summary>
    public static bool VersionFolderExists(string hash)
    {
        if (string.IsNullOrWhiteSpace(hash)) return false;

        string[] roots =
        {
            StockVersionsRoot,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Roblox", "Versions"),
            ClientRoot
        };

        return roots.Any(root => Directory.Exists(Path.Combine(root, hash)));
    }

    /// <summary>True when path is inside YTZStrap's isolated client folder.</summary>
    public static bool IsIsolatedPath(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        try
        {
            string full = Path.GetFullPath(path);
            string root = Path.GetFullPath(ClientRoot).TrimEnd('\\') + "\\";
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static void InvalidateCache()
    {
        lock (CacheLock) _cache = default;
    }

    // =====================================================================
    // Resolve
    // =====================================================================

    /// <summary>
    /// The RobloxPlayerBeta.exe YTZStrap works on: the isolated copy of the newest stock version
    /// (cloned now if needed), the stock one inside StockScope(), or null when Roblox is not
    /// installed or the copy cannot be made. Never the stock exe outside StockScope().
    /// </summary>
    public static string? ResolvePlayerPath()
    {
        if (InStockScope) return RobloxLauncher.FindVanillaRobloxPlayerBetaPath();

        lock (CacheLock)
        {
            if (DateTime.UtcNow - _cache.CheckedUtc < CacheLifetime && _cache.Isolated != null && File.Exists(_cache.Isolated))
            {
                return _cache.Isolated;
            }
        }

        string? vanilla = RobloxLauncher.FindVanillaRobloxPlayerBetaPath();
        if (vanilla == null) return null;

        string? isolated = TryGetCurrent(vanilla);
        if (isolated == null)
        {
            // Cloning takes seconds: never on the UI thread (the cursor would freeze). The UI
            // gets null for now and the copy is made in the background; launches always sync
            // on a worker first (LaunchClientAsync / the browser-link splash).
            if (Application.MessageLoop)
            {
                QueueBackgroundSync();
                return null;
            }

            isolated = EnsureSynced(vanilla).PlayerPath;
        }

        lock (CacheLock) _cache = (vanilla, isolated, DateTime.UtcNow);
        return isolated;
    }

    private static int _backgroundSyncQueued;

    /// <summary>One background EnsureSynced at a time; not under --no-background-tune / --layout-audit.</summary>
    private static void QueueBackgroundSync()
    {
        if (LiveClientGuard.BackgroundTuneDisabled || Interlocked.Exchange(ref _backgroundSyncQueued, 1) == 1) return;

        Task.Run(() =>
        {
            try
            {
                EnsureSynced();
            }
            catch
            {
                // Retried by the next launch.
            }
            finally
            {
                Interlocked.Exchange(ref _backgroundSyncQueued, 0);
            }
        });
    }

    /// <summary>The isolated exe for the newest stock version if it is already complete (never clones).</summary>
    public static string? GetCurrentIsolatedPath()
    {
        string? vanilla = RobloxLauncher.FindVanillaRobloxPlayerBetaPath();
        return vanilla == null ? null : TryGetCurrent(vanilla);
    }

    private static string? TryGetCurrent(string vanillaExe)
    {
        try
        {
            string vanillaFolder = Path.GetDirectoryName(vanillaExe)!;
            string target = Path.Combine(ClientRoot, Path.GetFileName(vanillaFolder));
            string exe = Path.Combine(target, Path.GetFileName(vanillaExe));
            if (!File.Exists(exe)) return null;

            ClientMarker? marker = ReadMarker(target);
            return marker != null && marker.Matches(vanillaExe) ? exe : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Clones the newest stock version now if the isolated copy is missing or stale.</summary>
    public static IsolatedSyncResult EnsureSynced()
    {
        string? vanilla = RobloxLauncher.FindVanillaRobloxPlayerBetaPath();
        if (vanilla == null)
        {
            return Remember(new IsolatedSyncResult(false, null, string.Empty, 0, 0, 0, "Roblox is not installed (no stock version folder)."));
        }

        return EnsureSynced(vanilla);
    }

    private static IsolatedSyncResult EnsureSynced(string vanillaExe)
    {
        string vanillaFolder = Path.GetDirectoryName(vanillaExe)!;
        string hash = Path.GetFileName(vanillaFolder);
        string target = Path.Combine(ClientRoot, hash);
        string targetExe = Path.Combine(target, Path.GetFileName(vanillaExe));

        string? current = TryGetCurrent(vanillaExe);
        if (current != null)
        {
            return new IsolatedSyncResult(true, current, hash, 0, 0, 0, "YTZStrap client " + hash + " is up to date.");
        }

        // Cloning only reads the stock folder and writes YTZStrap's own folder, so it also runs
        // under --no-background-tune; pruning (which could meet a running client) does not.
        lock (LocalSyncLock)
        {
            using var mutex = new Mutex(false, @"Local\YTZStrap.IsolatedClientSync");
            bool owned = false;
            try
            {
                try
                {
                    owned = mutex.WaitOne(SyncMutexTimeoutMs);
                }
                catch (AbandonedMutexException)
                {
                    owned = true;
                }

                if (!owned)
                {
                    return Remember(new IsolatedSyncResult(false, null, hash, 0, 0, 0, "YTZStrap client sync is busy in another YTZStrap window; try again."));
                }

                // Another process may have finished it while this one waited.
                current = TryGetCurrent(vanillaExe);
                if (current != null)
                {
                    InvalidateCache();
                    return new IsolatedSyncResult(true, current, hash, 0, 0, 0, "YTZStrap client " + hash + " is up to date.");
                }

                IsolatedSyncResult result = CloneAndSwap(vanillaFolder, target, targetExe, hash);
                InvalidateCache();
                Remember(result);

                if (result.Success)
                {
                    try
                    {
                        Synced?.Invoke(result);
                    }
                    catch
                    {
                        // A subscriber never breaks a sync.
                    }
                }

                return result;
            }
            finally
            {
                if (owned)
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }
    }

    private static IsolatedSyncResult Remember(IsolatedSyncResult result)
    {
        LastSync = result;
        return result;
    }

    // =====================================================================
    // Clone
    // =====================================================================

    private static IsolatedSyncResult CloneAndSwap(string vanillaFolder, string target, string targetExe, string hash)
    {
        string staging = Path.Combine(StagingRoot, hash + "-" + Guid.NewGuid().ToString("N")[..8]);
        int linked = 0, copied = 0;

        try
        {
            Directory.CreateDirectory(ClientRoot);
            Directory.CreateDirectory(staging);
            bool sameVolume = string.Equals(Path.GetPathRoot(Path.GetFullPath(vanillaFolder)), Path.GetPathRoot(Path.GetFullPath(staging)), StringComparison.OrdinalIgnoreCase);

            foreach (string source in Directory.EnumerateFiles(vanillaFolder, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(vanillaFolder, source);
                if (string.Equals(rel, MarkerFileName, StringComparison.OrdinalIgnoreCase)) continue;

                string destination = Path.Combine(staging, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

                if (sameVolume && ShouldHardLink(rel, source) && CreateHardLinkW(destination, source, IntPtr.Zero))
                {
                    linked++;
                    continue;
                }

                File.Copy(source, destination, overwrite: true);
                copied++;
            }

            // Empty folders Roblox expects (ClientSettings may not exist yet).
            foreach (string folder in Directory.EnumerateDirectories(vanillaFolder, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(Path.Combine(staging, Path.GetRelativePath(vanillaFolder, folder)));
            }

            string vanillaExe = Path.Combine(vanillaFolder, Path.GetFileName(targetExe));
            WriteMarker(staging, ClientMarker.For(vanillaExe, linked, copied));

            // Swap into place. An incomplete or stale folder of the same version is replaced
            // unless a running client uses it (then that copy is kept and used as it is).
            if (Directory.Exists(target))
            {
                if (IsFolderInUse(target))
                {
                    TryDeleteDirectory(staging);
                    bool usable = File.Exists(targetExe);
                    return new IsolatedSyncResult(usable, usable ? targetExe : null, hash, 0, 0, 0,
                        "YTZStrap client " + hash + " is in use by a running client; the existing copy is kept until it closes.");
                }

                Directory.Delete(target, recursive: true);
            }

            Directory.Move(staging, target);
            int pruned = PruneOldVersions(hash);

            return new IsolatedSyncResult(true, targetExe, hash, linked, copied, pruned,
                "YTZStrap client " + hash + " synced: " + linked + " file(s) hard-linked, " + copied + " copied" +
                (pruned > 0 ? ", " + pruned + " old version(s) removed" : string.Empty) + ". Stock Roblox was not changed.");
        }
        catch (Exception ex)
        {
            TryDeleteDirectory(staging);
            return new IsolatedSyncResult(false, null, hash, linked, copied, 0, "YTZStrap client sync failed: " + ex.Message);
        }
        finally
        {
            TryDeleteDirectory(StagingRoot, onlyIfEmpty: true);
        }
    }

    /// <summary>Large binaries outside the folders YTZStrap modifies are hard links; everything else is copied.</summary>
    private static bool ShouldHardLink(string rel, string source)
    {
        string top = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        if (rel.Contains(Path.DirectorySeparatorChar) && CopiedFolders.Contains(top, StringComparer.OrdinalIgnoreCase)) return false;
        if (TextExtensions.Contains(Path.GetExtension(rel))) return false;

        try
        {
            return new FileInfo(source).Length >= HardLinkMinBytes;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Removes isolated version-* folders other than keepHash that no running client uses.</summary>
    private static int PruneOldVersions(string keepHash)
    {
        if (LiveClientGuard.BackgroundTuneDisabled) return 0;

        int removed = 0;
        try
        {
            foreach (string folder in Directory.GetDirectories(ClientRoot))
            {
                string name = Path.GetFileName(folder);
                if (string.Equals(name, keepHash, StringComparison.OrdinalIgnoreCase)) continue;
                if (!name.StartsWith("version-", StringComparison.OrdinalIgnoreCase)) continue;
                if (IsFolderInUse(folder)) continue;

                if (TryDeleteDirectory(folder)) removed++;
            }
        }
        catch
        {
            // Best effort; retried after the next sync.
        }

        return removed;
    }

    /// <summary>Deletes the isolated copy of one version (it is rebuilt from stock on the next use).</summary>
    public static bool RebuildVersion(string hash, out string note)
    {
        string folder = Path.Combine(ClientRoot, hash);
        InvalidateCache();

        if (!Directory.Exists(folder))
        {
            note = "No YTZStrap client copy of " + hash + " yet.";
            return true;
        }

        if (IsFolderInUse(folder))
        {
            note = "A Roblox client is running from the YTZStrap copy of " + hash + "; close it, then try again.";
            return false;
        }

        bool ok = TryDeleteDirectory(folder);
        note = ok ? "The YTZStrap client copy of " + hash + " will be rebuilt from stock." : "Could not remove the YTZStrap client copy of " + hash + ".";
        return ok;
    }

    /// <summary>The uninstaller: removes %LocalAppData%\YTZStrap\Client\ (folders in use are left).</summary>
    public static string RemoveAllClients()
    {
        InvalidateCache();
        if (!Directory.Exists(ClientRoot)) return "YTZStrap client folder: nothing to remove.";

        int removed = 0, kept = 0;
        foreach (string folder in Directory.GetDirectories(ClientRoot))
        {
            if (IsFolderInUse(folder) || !TryDeleteDirectory(folder)) kept++;
            else removed++;
        }

        TryDeleteDirectory(ClientRoot, onlyIfEmpty: true);
        TryDeleteDirectory(StagingRoot);
        return "YTZStrap client folder: " + removed + " version(s) removed" + (kept > 0 ? ", " + kept + " in use (delete " + ClientRoot + " later)" : string.Empty) + ".";
    }

    // =====================================================================
    // Marker
    // =====================================================================

    private sealed class ClientMarker
    {
        public string SourceFolder { get; set; } = string.Empty;
        public long SourceExeLength { get; set; }
        public DateTime SourceExeWriteUtc { get; set; }
        public DateTime SyncedUtc { get; set; }
        public int Hardlinked { get; set; }
        public int Copied { get; set; }

        public static ClientMarker For(string vanillaExe, int linked, int copied)
        {
            var info = new FileInfo(vanillaExe);
            return new ClientMarker
            {
                SourceFolder = Path.GetFileName(Path.GetDirectoryName(vanillaExe)) ?? string.Empty,
                SourceExeLength = info.Length,
                SourceExeWriteUtc = info.LastWriteTimeUtc,
                SyncedUtc = DateTime.UtcNow,
                Hardlinked = linked,
                Copied = copied
            };
        }

        public bool Matches(string vanillaExe)
        {
            var info = new FileInfo(vanillaExe);
            return info.Exists && info.Length == SourceExeLength &&
                   Math.Abs((info.LastWriteTimeUtc - SourceExeWriteUtc).TotalSeconds) < 2 &&
                   string.Equals(SourceFolder, Path.GetFileName(Path.GetDirectoryName(vanillaExe)), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static ClientMarker? ReadMarker(string folder)
    {
        try
        {
            string path = Path.Combine(folder, MarkerFileName);
            return File.Exists(path) ? JsonSerializer.Deserialize<ClientMarker>(File.ReadAllText(path)) : null;
        }
        catch
        {
            return null;
        }
    }

    private static void WriteMarker(string folder, ClientMarker marker)
    {
        File.WriteAllText(Path.Combine(folder, MarkerFileName), JsonSerializer.Serialize(marker, JsonOptions), new UTF8Encoding(false));
    }

    /// <summary>"version-xxxx · synced 12:30 (… linked, … copied)" for Client Health, or why there is none.</summary>
    public static string DescribeStatus() => GetHealth().Text;

    /// <summary>v2.3: the isolated client's state, for the Client Health dashboard.</summary>
    public enum IsolationState
    {
        Synced,
        NotBuilt,
        RobloxMissing,
        Unknown
    }

    /// <summary>v2.3: DescribeStatus as a state plus its text (read-only; no path is in the text).</summary>
    public static (IsolationState State, string Text, DateTime? SyncedUtc) GetHealth()
    {
        try
        {
            string? vanilla = RobloxLauncher.FindVanillaRobloxPlayerBetaPath();
            if (vanilla == null) return (IsolationState.RobloxMissing, "Roblox is not installed.", null);

            string hash = Path.GetFileName(Path.GetDirectoryName(vanilla)) ?? "?";
            string target = Path.Combine(ClientRoot, hash);
            ClientMarker? marker = ReadMarker(target);
            if (marker == null || !marker.Matches(vanilla))
            {
                return (IsolationState.NotBuilt, "isolated copy not built yet (made on the next launch)", null);
            }

            return (IsolationState.Synced, "isolated copy synced " + marker.SyncedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + ", stock untouched", marker.SyncedUtc);
        }
        catch (Exception ex)
        {
            return (IsolationState.Unknown, "status unavailable (" + ex.Message + ")", null);
        }
    }

    // =====================================================================
    // One-time clean-up of v1.8 stock leftovers
    // =====================================================================

    private sealed class CleanupState
    {
        public string StockCleanup { get; set; } = "Pending";
        public string StockHash { get; set; } = string.Empty;
        public string Note { get; set; } = string.Empty;
        public DateTime? WhenUtc { get; set; }
    }

    private static CleanupState LoadState(string dataFolder)
    {
        try
        {
            string path = Path.Combine(dataFolder, StateFileName);
            if (File.Exists(path)) return JsonSerializer.Deserialize<CleanupState>(File.ReadAllText(path)) ?? new CleanupState();
        }
        catch
        {
            // Start over.
        }

        return new CleanupState();
    }

    private static void SaveState(string dataFolder, CleanupState state)
    {
        try
        {
            Directory.CreateDirectory(dataFolder);
            string path = Path.Combine(dataFolder, StateFileName);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(state, JsonOptions), new UTF8Encoding(false));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch
        {
            // Asked again next start.
        }
    }

    /// <summary>True until the one-time stock check was answered (cleaned, declined or nothing to do).</summary>
    public static bool StockCleanupPending(string dataFolder) =>
        string.Equals(LoadState(dataFolder).StockCleanup, "Pending", StringComparison.OrdinalIgnoreCase);

    public static void MarkStockCleanup(string dataFolder, string outcome, string note)
    {
        CleanupState state = LoadState(dataFolder);
        state.StockCleanup = outcome;
        state.Note = note;
        state.WhenUtc = DateTime.UtcNow;
        state.StockHash = Path.GetFileName(Path.GetDirectoryName(RobloxLauncher.FindVanillaRobloxPlayerBetaPath() ?? string.Empty) ?? string.Empty) ?? string.Empty;
        SaveState(dataFolder, state);
    }

    /// <summary>
    /// What v1.8 (which modded the stock folder) may have left in stock Roblox: verified backups
    /// for the stock version (ModsBackup\...\version-xxxx\manifest.json) and the FastFlags file.
    /// Read only. Returns an empty list when the stock folder is clean.
    /// </summary>
    public static List<string> DetectStockLeftovers(string dataFolder)
    {
        var found = new List<string>();

        try
        {
            string? vanilla = RobloxLauncher.FindVanillaRobloxPlayerBetaPath();
            if (vanilla == null) return found;

            string stockFolder = Path.GetDirectoryName(vanilla)!;
            string hash = Path.GetFileName(stockFolder);

            if (File.Exists(Path.Combine(stockFolder, FlagWatchdogEngine.ClientSettingsFolderName, FlagWatchdogEngine.ClientSettingsFileName)))
            {
                found.Add("FastFlags (ClientSettings\\ClientAppSettings.json)");
            }

            string backups = Path.Combine(dataFolder, AssetModManager.BackupFolderName);
            if (Directory.Exists(backups))
            {
                if (File.Exists(Path.Combine(backups, hash, AssetModManager.ManifestFileName))) found.Add("Mods");
                foreach (string sub in Directory.GetDirectories(backups))
                {
                    if (File.Exists(Path.Combine(sub, hash, AssetModManager.ManifestFileName)))
                    {
                        found.Add(Path.GetFileName(sub) switch
                        {
                            ClientThemeSyncManager.BackupSubFolder => "Roblox UI tint",
                            SkyboxManager.BackupSubFolder => "Skybox",
                            LoadingScreenManager.BackupSubFolder => "Loading screen",
                            FontModManager.BackupSub => "Fonts",
                            CrosshairDesigner.BackupSub => "Crosshair",
                            string other => other
                        });
                    }
                }
            }
        }
        catch
        {
            // Treated as clean.
        }

        return found;
    }

    /// <summary>True while a RobloxPlayerBeta.exe from the stock folder is running (its files are locked).</summary>
    public static bool StockClientRunning()
    {
        string? vanilla = RobloxLauncher.FindVanillaRobloxPlayerBetaPath();
        string? folder = vanilla == null ? null : Path.GetDirectoryName(vanilla);
        return folder != null && IsFolderInUse(folder);
    }

    /// <summary>
    /// Restores the stock version folder to pure vanilla with the existing SHA-256 verified
    /// restore code (inside StockScope), then has the isolated copy rebuilt from the clean stock
    /// files. Never runs while a stock client is open or under --no-background-tune.
    /// </summary>
    public static StockCleanupResult RestoreStockToVanilla(string dataFolder)
    {
        if (LiveClientGuard.BackgroundTuneDisabled)
        {
            return new StockCleanupResult(false, true, 0, "Stock clean-up " + LiveClientGuard.SkippedNote + ".");
        }

        string? vanilla = RobloxLauncher.FindVanillaRobloxPlayerBetaPath();
        if (vanilla == null)
        {
            MarkStockCleanup(dataFolder, "Done", "Roblox not installed.");
            return new StockCleanupResult(true, true, 0, "Roblox is not installed: nothing to clean.");
        }

        if (StockClientRunning())
        {
            return new StockCleanupResult(false, false, 1, "Stock Roblox is running and its files are locked. Close Roblox, then use Client Health > Clean Stock Roblox.");
        }

        List<string> leftovers = DetectStockLeftovers(dataFolder);
        if (leftovers.Count == 0)
        {
            MarkStockCleanup(dataFolder, "Done", "Stock Roblox was already vanilla.");
            return new StockCleanupResult(true, true, 0, "Stock Roblox is already 100% vanilla.");
        }

        string hash = Path.GetFileName(Path.GetDirectoryName(vanilla)!);
        InstallManager.RestoreReport report;
        using (StockScope())
        {
            report = InstallManager.RestoreVanillaRoblox(dataFolder);
        }

        // The isolated copy may have been cloned from the modded stock files: rebuild it.
        RebuildVersion(hash, out string rebuildNote);

        bool ok = report.Problems == 0;
        string note = (ok ? "Stock Roblox restored to vanilla (" : "Stock Roblox partly restored (") + string.Join(", ", leftovers) + ").  " + rebuildNote;
        if (ok) MarkStockCleanup(dataFolder, "Done", note);
        return new StockCleanupResult(ok, false, report.Problems, note + (ok ? string.Empty : "\n\n" + report.Text));
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    /// <summary>True when a running RobloxPlayerBeta.exe lives in folder (read-only query).</summary>
    public static bool IsFolderInUse(string folder)
    {
        string prefix;
        try
        {
            prefix = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        }
        catch
        {
            return true;
        }

        Process[] processes = Array.Empty<Process>();
        try
        {
            processes = Process.GetProcessesByName(ProcessHelper.RobloxProcessName);
            foreach (Process process in processes)
            {
                string? image = TryGetImagePath(process.Id);
                if (image == null || image.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch
        {
            return true;
        }
        finally
        {
            foreach (Process process in processes) process.Dispose();
        }

        return false;
    }

    /// <summary>The full exe path of a process (PROCESS_QUERY_LIMITED_INFORMATION only), or null.</summary>
    public static string? TryGetImagePath(int pid)
    {
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return null;

        try
        {
            var buffer = new StringBuilder(1024);
            int size = buffer.Capacity;
            return QueryFullProcessImageNameW(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static bool TryDeleteDirectory(string folder, bool onlyIfEmpty = false)
    {
        try
        {
            if (!Directory.Exists(folder)) return true;
            if (onlyIfEmpty && Directory.EnumerateFileSystemEntries(folder).Any()) return false;
            Directory.Delete(folder, recursive: !onlyIfEmpty);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string newFileName, string existingFileName, IntPtr securityAttributes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder exeName, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
