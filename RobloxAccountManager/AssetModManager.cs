// === PART 1 OF 2: START ===
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>Phase 2: one file the asset mod manager has changed inside a Roblox content folder.</summary>
public sealed class ModManifestEntry
{
    /// <summary>True when Roblox shipped this file (it is backed up); false when the mod added it.</summary>
    public bool OriginalExisted { get; set; }

    /// <summary>SHA-256 (hex) of the vanilla file, checked before every restore.</summary>
    public string? OriginalSha256 { get; set; }

    public long OriginalLength { get; set; }

    /// <summary>SHA-256 of the mod file that was last copied over it.</summary>
    public string? AppliedSha256 { get; set; }

    /// <summary>Phase 10: length of the file last written (a cheap pre-launch in-place check; 0 = unknown).</summary>
    public long AppliedLength { get; set; }

    public DateTime BackedUpUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Phase 2: ModsBackup\&lt;version-hash&gt;\manifest.json.</summary>
public sealed class ModManifest
{
    public string VersionHash { get; set; } = string.Empty;
    public string AppliedProfile { get; set; } = "Vanilla";
    public string? AppliedSignature { get; set; }
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public Dictionary<string, ModManifestEntry> Entries { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Phase 2: Mods-Potato\.potato-index.json: the files the generator wrote (user files are never listed).</summary>
public sealed class PotatoIndex
{
    public string VersionHash { get; set; } = string.Empty;
    public DateTime GeneratedUtc { get; set; } = DateTime.UtcNow;
    public Dictionary<string, string> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record ModApplyResult(
    bool Success,
    string? VersionHash,
    string Profile,
    int Copied,
    int Restored,
    int Unchanged,
    int Locked,
    int Failed,
    string Note);

public sealed record PotatoGenerateResult(bool Success, int Generated, int Kept, int Skipped, int Failed, string Note);

public sealed record ModStatus(
    string? VersionHash,
    string AppliedProfile,
    int ModFileCount,
    int PotatoFileCount,
    int BackedUpCount,
    string? PotatoVersionHash,
    string LastNote);

/// <summary>
/// Phase 2 (Strap Launcher): asset mods for the Roblox content\ folder.
///
/// - StrapData\Mods\ mirrors &lt;version&gt;\content\ (fonts, sounds, sky, textures,
///   textures\Cursors\KeyboardMouse). Every file in it replaces the same path in content\.
/// - StrapData\Mods-Potato\ is the Multi-Alt Potato Texture Stripper set: 1x1 textures in the
///   average color of each vanilla texture (so a surface keeps its overall tint), generated
///   from the vanilla files. Users may add or delete files there too.
/// - Dual profile: SingleAccountMain applies Mods\ only (vanilla textures). MultiAltPotato applies
///   Mods\ with Mods-Potato\ on top. The switch happens right before every client start
///   (InputCoordinator.ClientLaunching, after the FastFlag engine), on demand from the UI, and
///   when the last client closes.
/// - Before a vanilla file is replaced for the first time it is copied to
///   StrapData\ModsBackup\&lt;version-hash&gt;\content\ and the copy is verified with SHA-256. A
///   restore checks the backup's SHA-256 first and never writes a backup that does not match.
///
/// The content folder is shared by every client of that Roblox version, so a running client may
/// pick up the other profile's textures for assets it loads after a switch. Files that a running
/// client keeps open are skipped (counted as Locked) and retried on the next pass.
/// Thread-safe; nothing here throws to the caller.
/// </summary>
public sealed class AssetModManager : IDisposable
{
    public const string ModsFolderName = "Mods";
    public const string PotatoFolderName = "Mods-Potato";
    public const string BackupFolderName = "ModsBackup";
    public const string ContentFolderName = "content";
    public const string ManifestFileName = "manifest.json";
    public const string PotatoIndexFileName = ".potato-index.json";
    public const string ReadmeFileName = "README.txt";

    private const int PreLaunchLockTimeoutMs = 3000;
    private const int PotatoSampleSize = 8;

    /// <summary>Sub folders of content\ created in Mods\ so users see where files go.</summary>
    public static readonly string[] MirrorFolders =
    {
        "fonts",
        "sounds",
        "sky",
        "textures",
        Path.Combine("textures", "Cursors", "KeyboardMouse")
    };

    private static readonly string[] PotatoRoots = { "textures", "sky" };

    private static readonly HashSet<string> PotatoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp"
    };

    // Folders whose images are interface elements: stripping them would make menus, the
    // verification prompt or the cursor unusable, so they always stay vanilla.
    private static readonly HashSet<string> PotatoExcludedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "ui", "cursors", "chat", "loading", "studio", "developerframework", "animationeditor",
        "avatareditorimages", "gamesettings", "ingamemenu", "vr", "controlsemulator", "topbar",
        "reportabuse", "purchaseprompt", "backpack", "playerlist", "emotesmenu", "translations",
        "lockscreen", "voicechat", "icons", "accessibility", "mobile", "keyboard"
    };

    private static readonly string[] PotatoExcludedNameParts = { "icon", "button", "cursor", "logo", "arrow", "font" };

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _lock = new();
    private readonly string _dataFolder;
    private Func<FlagProfileKind>? _resolveProfile;
    private bool _hooked;
    private bool _disposed;
    private int _modsEnabled = 1;
    private int _potatoEnabled;

    public AssetModManager(string? dataFolder = null)
    {
        _dataFolder = dataFolder ?? Path.Combine(AppContext.BaseDirectory, FlagWatchdogEngine.StrapDataFolderName);
    }

    // ---------- Settings & paths ----------

    /// <summary>Apply StrapData\Mods\ (both profiles).</summary>
    public bool ModsEnabled
    {
        get => Volatile.Read(ref _modsEnabled) == 1;
        set => Volatile.Write(ref _modsEnabled, value ? 1 : 0);
    }

    /// <summary>Apply StrapData\Mods-Potato\ on top in the MultiAltPotato profile.</summary>
    public bool PotatoEnabled
    {
        get => Volatile.Read(ref _potatoEnabled) == 1;
        set => Volatile.Write(ref _potatoEnabled, value ? 1 : 0);
    }

    public string ModsFolder => Path.Combine(_dataFolder, ModsFolderName);
    public string PotatoFolder => Path.Combine(_dataFolder, PotatoFolderName);
    public string BackupRoot => Path.Combine(_dataFolder, BackupFolderName);

    public string LastNote { get; private set; } = "Mods not applied yet.";
    public string? LastVersionHash { get; private set; }

    public string BackupFolderFor(string versionHash) => Path.Combine(BackupRoot, versionHash);

    /// <summary>Creates Mods\ (with the content\ mirror folders), Mods-Potato\ and their README files.</summary>
    public void EnsureFolders()
    {
        try
        {
            foreach (string sub in MirrorFolders)
            {
                Directory.CreateDirectory(Path.Combine(ModsFolder, sub));
            }

            Directory.CreateDirectory(PotatoFolder);
            Directory.CreateDirectory(BackupRoot);

            WriteReadmeIfMissing(Path.Combine(ModsFolder, ReadmeFileName),
                AppBrand.Name + " - Mods folder\r\n" +
                "============================\r\n\r\n" +
                "This folder mirrors Roblox's content\\ folder (in %LOCALAPPDATA%\\Roblox\\Versions\\version-<hash>\\content).\r\n" +
                "A file placed here replaces the file with the same relative path in content\\ before each launch:\r\n\r\n" +
                "  fonts\\                        custom fonts (keep the original file names)\r\n" +
                "  sounds\\                       for example sounds\\ouch.ogg\r\n" +
                "  sky\\                          skybox images\r\n" +
                "  textures\\                     textures\r\n" +
                "  textures\\Cursors\\KeyboardMouse  mouse cursors (ArrowCursor.png, ArrowFarCursor.png ...)\r\n\r\n" +
                "Mods apply to every launch (Single-Account Main and Multi-Alt). Vanilla files are backed up to\r\n" +
                "StrapData\\ModsBackup\\<version-hash>\\ with a SHA-256 check and can be restored from the\r\n" +
                "Mods & Textures page. Delete a file here and it is put back to vanilla on the next launch.\r\n");

            WriteReadmeIfMissing(Path.Combine(PotatoFolder, ReadmeFileName),
                AppBrand.Name + " - Mods-Potato folder\r\n" +
                "===================================\r\n\r\n" +
                "Multi-Alt Potato Texture Stripper set. Applied on top of Mods\\ only in Multi-Alt mode (2+ clients).\r\n" +
                "'Generate / Refresh Potato Textures' fills it with 1x1 textures in the average color of each vanilla\r\n" +
                "texture under content\\textures and content\\sky (interface images are left alone).\r\n\r\n" +
                "Files you add yourself are kept on refresh. Delete a generated file to keep that texture vanilla.\r\n");
        }
        catch
        {
            // Best effort; the UI reports missing folders.
        }
    }

    private static void WriteReadmeIfMissing(string path, string text)
    {
        if (!File.Exists(path))
        {
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }
    }

    // ---------- Pre-launch hook ----------

    /// <summary>
    /// Applies the profile resolveProfile returns right before every client start. Subscribe
    /// after FlagWatchdogEngine.Start so FastFlags are written first.
    /// </summary>
    public void AttachPreLaunchHook(Func<FlagProfileKind> resolveProfile)
    {
        _resolveProfile = resolveProfile;
        if (_hooked || _disposed) return;

        InputCoordinator.ClientLaunching += OnClientLaunching;
        _hooked = true;
    }

    /// <summary>
    /// Phase 4: while set (one Safe Mode launch), the pre-launch hook restores vanilla content\
    /// instead of applying mods. Mod folders and settings are untouched; the next normal launch
    /// applies the active profile again.
    /// </summary>
    public bool SafeModeArmed
    {
        get => Volatile.Read(ref _safeModeArmed) == 1;
        set => Volatile.Write(ref _safeModeArmed, value ? 1 : 0);
    }

    private int _safeModeArmed;

    private void OnClientLaunching()
    {
        if (_disposed) return;

        try
        {
            if (SafeModeArmed)
            {
                ApplyCore(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), "Vanilla (Safe Mode)",
                    "Safe Mode pre-launch", PreLaunchLockTimeoutMs);
                return;
            }

            FlagProfileKind kind = _resolveProfile?.Invoke() ?? FlagProfileKind.SingleAccountMain;
            ApplyProfile(kind, "pre-launch", PreLaunchLockTimeoutMs);
        }
        catch
        {
            // A launch never fails because of mods.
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

    // ---------- Version folder ----------

    private static bool TryGetContentFolder(out string versionHash, out string contentFolder)
    {
        versionHash = string.Empty;
        contentFolder = string.Empty;

        string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
        if (exe == null) return false;

        string versionFolder = Path.GetDirectoryName(exe) ?? string.Empty;
        if (versionFolder.Length == 0) return false;

        versionHash = Path.GetFileName(versionFolder);
        contentFolder = Path.Combine(versionFolder, ContentFolderName);
        return Directory.Exists(contentFolder);
    }

    // ---------- Apply / restore ----------

    /// <summary>
    /// Makes content\ of the newest Roblox version match the profile: SingleAccountMain = Mods\,
    /// MultiAltPotato = Mods\ + Mods-Potato\ on top (each only when enabled). Files changed
    /// earlier that are no longer wanted are restored from the verified backup.
    /// </summary>
    public ModApplyResult ApplyProfile(FlagProfileKind kind, string reason = "manual", int lockTimeoutMs = Timeout.Infinite)
    {
        bool usePotato = kind == FlagProfileKind.MultiAltPotato && PotatoEnabled;
        return ApplyCore(BuildDesired(usePotato), usePotato ? "Multi-Alt Potato" : "Main (vanilla textures)",
            reason, lockTimeoutMs);
    }

    /// <summary>
    /// Manual test: applies Mods\ (when enabled) with Mods-Potato\ on top now, whatever the
    /// client count or the PotatoEnabled switch. Backed up and restorable like any profile. The
    /// next launch, "Apply Now" or the last client closing switches back to the active profile.
    /// </summary>
    public ModApplyResult ApplyPotatoNow(string reason = "manual potato test")
    {
        return ApplyCore(BuildDesired(usePotato: true), "Multi-Alt Potato", reason, Timeout.Infinite);
    }

    private Dictionary<string, string> BuildDesired(bool usePotato)
    {
        var desired = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (ModsEnabled) AddSourceFiles(desired, ModsFolder);
        if (usePotato) AddSourceFiles(desired, PotatoFolder);

        // Phase 9: cursor & sound slots are explicit picks, applied in every profile and on top.
        AddSourceFiles(desired, SlotsFolder);
        return desired;
    }

    // ---------- Phase 9: Cursor & Sound Mod Slots ----------

    public const string SlotsFolderName = "Mods-Slots";

    /// <summary>Phase 9: one quick mod slot: the content\ files it replaces and what may go in it.</summary>
    public sealed record ModSlot(string Id, string Name, IReadOnlyList<string> Targets, string Extension, long MaxBytes)
    {
        /// <summary>v1.4: a Sound Pack Studio slot (anything that is not a cursor picture).</summary>
        public bool IsSound => Extension != ".png";
    }

    /// <summary>
    /// The quick slots. Cursors are written to both places Roblox has shipped them
    /// (textures\Cursors\KeyboardMouse\ and the older textures\), where the vanilla file exists.
    /// </summary>
    public static readonly IReadOnlyList<ModSlot> Slots = new[]
    {
        new ModSlot("arrow", "Arrow cursor",
            new[] { Path.Combine("textures", "Cursors", "KeyboardMouse", "ArrowCursor.png"), Path.Combine("textures", "ArrowCursor.png") },
            ".png", 2L * 1024 * 1024),
        new ModSlot("arrowfar", "Far arrow cursor",
            new[] { Path.Combine("textures", "Cursors", "KeyboardMouse", "ArrowFarCursor.png"), Path.Combine("textures", "ArrowFarCursor.png") },
            ".png", 2L * 1024 * 1024),
        new ModSlot("ouch", "Damage (ouch)", new[] { Path.Combine("sounds", "ouch.ogg") }, ".ogg", 10L * 1024 * 1024),

        // v1.4: Sound Pack Studio. The classic character sounds Roblox ships in content\sounds\
        // (a slot whose vanilla file is missing in a Roblox version is shown as unavailable).
        new ModSlot("footsteps", "Footsteps", new[] { Path.Combine("sounds", "action_footsteps_plastic.mp3") }, ".mp3", 10L * 1024 * 1024),
        new ModSlot("jump", "Jump", new[] { Path.Combine("sounds", "action_jump.mp3") }, ".mp3", 10L * 1024 * 1024),
        new ModSlot("land", "Landing", new[] { Path.Combine("sounds", "action_jump_land.mp3") }, ".mp3", 10L * 1024 * 1024),
        new ModSlot("splash", "Water splash", new[] { Path.Combine("sounds", "impact_water.mp3") }, ".mp3", 10L * 1024 * 1024),
        new ModSlot("swim", "Swimming", new[] { Path.Combine("sounds", "action_swim.mp3") }, ".mp3", 10L * 1024 * 1024),
        new ModSlot("falling", "Falling", new[] { Path.Combine("sounds", "action_falling.ogg") }, ".ogg", 10L * 1024 * 1024),
        new ModSlot("uiclick", "UI click (settings slider tick)", new[] { Path.Combine("sounds", "volume_slider.ogg") }, ".ogg", 10L * 1024 * 1024)
    };

    /// <summary>
    /// v1.4: what kind of audio the bytes are, from their header: "ogg", "mp3", "wav" or null.
    /// Roblox's audio engine (FMOD) reads a sound by its content, not its file name, so any of
    /// the three works in any sound slot.
    /// </summary>
    public static string? SniffAudio(byte[] data)
    {
        if (data.Length < 12) return null;
        if (data[0] == (byte)'O' && data[1] == (byte)'g' && data[2] == (byte)'g' && data[3] == (byte)'S') return IsOggVorbis(data) ? "ogg" : null;
        if (data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F' &&
            data[8] == (byte)'W' && data[9] == (byte)'A' && data[10] == (byte)'V' && data[11] == (byte)'E') return "wav";
        if (data[0] == (byte)'I' && data[1] == (byte)'D' && data[2] == (byte)'3') return "mp3";
        if (data[0] == 0xFF && (data[1] & 0xE0) == 0xE0) return "mp3";
        return null;
    }

    /// <summary>
    /// v1.6: an Ogg file whose first packet is a Vorbis identification header ("\x01vorbis").
    /// Ogg Opus / FLAC / Speex share the container but not the codec, so they are refused.
    /// </summary>
    public static bool IsOggVorbis(byte[] data)
    {
        if (data.Length < 28 || data[0] != (byte)'O' || data[1] != (byte)'g' || data[2] != (byte)'g' || data[3] != (byte)'S') return false;
        int start = 27 + data[26];
        if (data.Length < start + 7 || data[start] != 1) return false;
        return data[start + 1] == (byte)'v' && data[start + 2] == (byte)'o' && data[start + 3] == (byte)'r' &&
               data[start + 4] == (byte)'b' && data[start + 5] == (byte)'i' && data[start + 6] == (byte)'s';
    }

    public string SlotsFolder => Path.Combine(_dataFolder, SlotsFolderName);

    public static ModSlot? FindSlot(string id) => Slots.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The slot's file in Mods-Slots\ (its first target), or null when the slot is empty.</summary>
    public string? GetSlotFile(string id)
    {
        ModSlot? slot = FindSlot(id);
        if (slot == null) return null;

        foreach (string rel in slot.Targets)
        {
            string path = Path.Combine(SlotsFolder, rel);
            if (File.Exists(path)) return path;
        }

        return null;
    }

    /// <summary>The vanilla file for a slot (the verified backup when it is modded), or null.</summary>
    public string? GetVanillaSlotFile(string id)
    {
        ModSlot? slot = FindSlot(id);
        if (slot == null || !TryGetContentFolder(out string versionHash, out string contentFolder)) return null;

        foreach (string rel in slot.Targets)
        {
            string backup = Path.Combine(BackupFolderFor(versionHash), ContentFolderName, rel);
            if (File.Exists(backup)) return backup;

            string live = Path.Combine(contentFolder, rel);
            if (File.Exists(live)) return live;
        }

        return null;
    }

    /// <summary>
    /// Validates sourceFile (PNG for cursors, Ogg Vorbis for ouch.ogg) and copies it into
    /// Mods-Slots\ for every target whose vanilla file exists. The caller applies the profile.
    /// </summary>
    public bool TrySetSlot(string id, string sourceFile, out string error)
    {
        error = string.Empty;
        ModSlot? slot = FindSlot(id);
        if (slot == null)
        {
            error = "Unknown slot.";
            return false;
        }

        try
        {
            var info = new FileInfo(sourceFile);
            if (!info.Exists)
            {
                error = "The file does not exist.";
                return false;
            }

            if (info.Length == 0 || info.Length > slot.MaxBytes)
            {
                error = slot.Name + " files must be between 1 byte and " + slot.MaxBytes / (1024 * 1024) + " MB.";
                return false;
            }

            byte[] data = File.ReadAllBytes(sourceFile);

            if (slot.Extension == ".png")
            {
                if (!DdsCodec.IsPng(data))
                {
                    error = "Pick a PNG image for the " + slot.Name.ToLowerInvariant() + ".";
                    return false;
                }

                using var stream = new MemoryStream(data);
                using Image image = Image.FromStream(stream, false, true);
                if (image.Width > 512 || image.Height > 512)
                {
                    error = "Cursor images are at most 512 x 512 (this one is " + image.Width + " x " + image.Height + ").";
                    return false;
                }
            }
            else if (SniffAudio(data) == null)
            {
                error = "Pick an Ogg Vorbis (.ogg), MP3 or WAV file. The content is checked, not the name; Ogg Opus is not supported.";
                return false;
            }

            TryGetContentFolder(out _, out string contentFolder);
            List<string> targets = slot.Targets
                .Where(rel => contentFolder.Length == 0 || File.Exists(Path.Combine(contentFolder, rel)))
                .ToList();
            if (targets.Count == 0) targets.Add(slot.Targets[0]);

            foreach (string rel in slot.Targets)
            {
                TryDeleteFile(Path.Combine(SlotsFolder, rel));
            }

            foreach (string rel in targets)
            {
                string destination = Path.Combine(SlotsFolder, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

                // v1.9: a cursor is stored at exactly the vanilla texture's pixel size as a
                // 32bppArgb PNG (Roblox's cursor loader format); sounds are copied as they are.
                byte[] output = slot.Extension == ".png"
                    ? CursorTexture.NormalizePng(data,
                        (contentFolder.Length > 0 ? CursorTexture.TryReadSize(Path.Combine(contentFolder, rel)) : null)
                        ?? new Size(CursorTexture.DefaultSize, CursorTexture.DefaultSize))
                    : data;
                File.WriteAllBytes(destination, output);
            }

            return true;
        }
        catch (Exception ex)
        {
            error = "Could not use that file: " + ex.Message;
            return false;
        }
    }

    /// <summary>Empties a slot; the next apply restores the verified vanilla file(s).</summary>
    public bool ClearSlot(string id, out string error)
    {
        error = string.Empty;
        ModSlot? slot = FindSlot(id);
        if (slot == null)
        {
            error = "Unknown slot.";
            return false;
        }

        try
        {
            foreach (string rel in slot.Targets)
            {
                string path = Path.Combine(SlotsFolder, rel);
                if (File.Exists(path)) File.Delete(path);
            }

            TryDeleteEmptySubfolders(SlotsFolder);
            return true;
        }
        catch (Exception ex)
        {
            error = "Could not clear the slot: " + ex.Message;
            return false;
        }
    }

    // ---------- Phase 9: verify & repair ----------

    /// <summary>
    /// Checks every file the manifest says was modded against the SHA-256 that was written
    /// (no writes). Drifted files were changed on disk, normally by a Roblox update.
    /// </summary>
    public (bool Intact, int Checked, int Drifted, string Note) VerifyApplied()
    {
        try
        {
            if (!TryGetContentFolder(out string versionHash, out string contentFolder))
            {
                return (false, 0, 0, "No Roblox content folder found.");
            }

            string manifestPath = Path.Combine(BackupFolderFor(versionHash), ManifestFileName);
            if (!File.Exists(manifestPath))
            {
                int wanted = BuildDesired(false).Count;
                return wanted == 0
                    ? (true, 0, 0, "Vanilla content (no mods applied).")
                    : (false, 0, wanted, "Mods not applied to " + versionHash + " yet (a Roblox update?).");
            }

            ModManifest manifest = LoadManifest(manifestPath, versionHash);
            int checkedCount = 0, drifted = 0;

            foreach ((string rel, ModManifestEntry entry) in manifest.Entries)
            {
                if (string.IsNullOrEmpty(entry.AppliedSha256)) continue;
                checkedCount++;

                string target = Path.Combine(contentFolder, rel);
                if (!File.Exists(target) || !string.Equals(HashFile(target), entry.AppliedSha256, StringComparison.Ordinal))
                {
                    drifted++;
                }
            }

            return drifted == 0
                ? (true, checkedCount, 0, manifest.AppliedProfile + ": " + checkedCount + " file(s) verified (SHA-256).")
                : (false, checkedCount, drifted, drifted + " of " + checkedCount + " mod file(s) changed on disk.");
        }
        catch (Exception ex)
        {
            return (false, 0, 0, "Mods could not be verified: " + ex.Message);
        }
    }

    private int _forceFullPass;

    /// <summary>A full apply pass (every file hashed and re-copied when it differs), skipping the quick check.</summary>
    public ModApplyResult RepairNow(FlagProfileKind kind)
    {
        Volatile.Write(ref _forceFullPass, 1);
        try
        {
            return ApplyProfile(kind, "re-verify & repair");
        }
        finally
        {
            Volatile.Write(ref _forceFullPass, 0);
        }
    }

    /// <summary>Puts every changed file back to the verified vanilla copy and removes files mods added.</summary>
    public ModApplyResult RestoreVanilla()
    {
        return ApplyCore(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), "Vanilla", "restore vanilla",
            Timeout.Infinite);
    }

    private ModApplyResult ApplyCore(Dictionary<string, string> desired, string profileName, string reason, int lockTimeoutMs)
    {
        if (!Monitor.TryEnter(_lock, lockTimeoutMs))
        {
            return new ModApplyResult(false, LastVersionHash, profileName, 0, 0, 0, 0, 0,
                "Skipped: another mod operation is still running.");
        }

        try
        {
            if (!TryGetContentFolder(out string versionHash, out string contentFolder))
            {
                return Finish(new ModApplyResult(false, null, profileName, 0, 0, 0, 0, 0,
                    "No Roblox version folder with a content\\ folder was found."));
            }

            LastVersionHash = versionHash;
            string backupFolder = BackupFolderFor(versionHash);
            string manifestPath = Path.Combine(backupFolder, ManifestFileName);
            bool hadManifest = File.Exists(manifestPath);

            // Nothing wanted and nothing ever changed: done without touching the disk.
            if (desired.Count == 0 && !hadManifest)
            {
                return Finish(new ModApplyResult(true, versionHash, profileName, 0, 0, 0, 0, 0,
                    "Vanilla: no mods to apply (" + versionHash + ")."));
            }

            ModManifest manifest = LoadManifest(manifestPath, versionHash);
            string signature = BuildSignature(desired);

            if (Volatile.Read(ref _forceFullPass) == 0 &&
                string.Equals(manifest.AppliedSignature, signature, StringComparison.Ordinal) &&
                QuickCheckApplied(desired, contentFolder))
            {
                return Finish(new ModApplyResult(true, versionHash, profileName, 0, 0, desired.Count, 0, 0,
                    "In sync: " + profileName + ", " + desired.Count + " mod file(s) on " + versionHash + " [" + reason + "]"));
            }

            int copied = 0, restored = 0, unchanged = 0, locked = 0, failed = 0;
            string? firstError = null;

            // 1. Restore files that are no longer wanted.
            foreach (string rel in manifest.Entries.Keys.Where(k => !desired.ContainsKey(k)).ToList())
            {
                switch (RestoreEntry(rel, manifest.Entries[rel], contentFolder, backupFolder, out string? error))
                {
                    case FileOutcome.Done:
                        manifest.Entries.Remove(rel);
                        restored++;
                        break;
                    case FileOutcome.Locked:
                        locked++;
                        break;
                    default:
                        failed++;
                        firstError ??= error;
                        break;
                }
            }

            // 2. Back up every vanilla file before it is replaced for the first time.
            bool backedUpAny = false;
            foreach (string rel in desired.Keys)
            {
                if (manifest.Entries.ContainsKey(rel)) continue;

                if (!TryBackup(rel, contentFolder, backupFolder, out ModManifestEntry? entry, out string? error))
                {
                    failed++;
                    firstError ??= error;
                    continue;
                }

                manifest.Entries[rel] = entry!;
                backedUpAny = true;
            }

            // The backup record is on disk before any vanilla file is overwritten.
            if (backedUpAny) SaveManifest(manifestPath, manifest);

            // 3. Copy the mod files.
            foreach ((string rel, string source) in desired)
            {
                if (!manifest.Entries.TryGetValue(rel, out ModManifestEntry? entry)) continue; // Backup failed.

                switch (CopyMod(source, Path.Combine(contentFolder, rel), entry, out bool changed, out string? error))
                {
                    case FileOutcome.Done:
                        if (changed) copied++; else unchanged++;
                        break;
                    case FileOutcome.Locked:
                        locked++;
                        break;
                    default:
                        failed++;
                        firstError ??= error;
                        break;
                }
            }

            manifest.AppliedProfile = desired.Count == 0 ? "Vanilla" : profileName;
            manifest.AppliedSignature = locked == 0 && failed == 0 ? signature : null;
            manifest.UpdatedUtc = DateTime.UtcNow;

            if (manifest.Entries.Count == 0)
            {
                // Fully vanilla: drop the manifest and the (now empty) backup folder.
                TryDeleteFile(manifestPath);
                TryDeleteEmptyTree(backupFolder);
            }
            else
            {
                SaveManifest(manifestPath, manifest);
            }

            PruneStaleBackups(versionHash);

            var note = new StringBuilder();
            note.Append(failed == 0 ? "Applied " : "Partly applied ").Append(manifest.AppliedProfile)
                .Append(": ").Append(copied).Append(" copied, ").Append(unchanged).Append(" unchanged, ")
                .Append(restored).Append(" restored");
            if (locked > 0) note.Append(", ").Append(locked).Append(" in use (retried next launch)");
            if (failed > 0) note.Append(", ").Append(failed).Append(" failed: ").Append(firstError);
            note.Append(" [").Append(reason).Append(']');

            return Finish(new ModApplyResult(failed == 0, versionHash, manifest.AppliedProfile, copied, restored, unchanged,
                locked, failed, note.ToString()));
        }
        catch (Exception ex)
        {
            return Finish(new ModApplyResult(false, LastVersionHash, profileName, 0, 0, 0, 0, 1,
                "Mods not applied (" + reason + "): " + ex.Message));
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    private ModApplyResult Finish(ModApplyResult result)
    {
        LastNote = result.Note;
        return result;
    }

    private enum FileOutcome
    {
        Done,
        Locked,
        Failed
    }

    /// <summary>Every file under root (relative path to full path), README and dot files excluded.</summary>
    private static void AddSourceFiles(Dictionary<string, string> desired, string root)
    {
        if (!Directory.Exists(root)) return;

        try
        {
            foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                if (name.StartsWith('.') || name.Equals(ReadmeFileName, StringComparison.OrdinalIgnoreCase)) continue;

                string rel = Path.GetRelativePath(root, file);
                if (rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel)) continue;

                desired[rel] = file;
            }
        }
        catch
        {
            // Unreadable folder: apply what was found.
        }
    }

    private static string BuildSignature(Dictionary<string, string> desired)
    {
        var text = new StringBuilder();

        foreach ((string rel, string source) in desired.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var info = new FileInfo(source);
                text.Append(rel.ToLowerInvariant()).Append('|').Append(info.Length).Append('|')
                    .Append(info.LastWriteTimeUtc.Ticks).Append('\n');
            }
            catch
            {
                text.Append(rel).Append("|?\n");
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>Cheap check that the last applied set is still in place (same lengths).</summary>
    private static bool QuickCheckApplied(Dictionary<string, string> desired, string contentFolder)
    {
        try
        {
            foreach ((string rel, string source) in desired)
            {
                var target = new FileInfo(Path.Combine(contentFolder, rel));
                if (!target.Exists || target.Length != new FileInfo(source).Length) return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryBackup(string rel, string contentFolder, string backupFolder,
        out ModManifestEntry? entry, out string? error)
    {
        entry = null;
        error = null;
        string target = Path.Combine(contentFolder, rel);

        try
        {
            if (!File.Exists(target))
            {
                entry = new ModManifestEntry { OriginalExisted = false };
                return true;
            }

            string backup = Path.Combine(backupFolder, ContentFolderName, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);

            string originalHash = HashFile(target);
            string temp = backup + ".tmp";
            File.Copy(target, temp, overwrite: true);

            if (!string.Equals(HashFile(temp), originalHash, StringComparison.Ordinal))
            {
                TryDeleteFile(temp);
                error = "backup of " + rel + " did not verify (SHA-256 mismatch)";
                return false;
            }

            File.Move(temp, backup, overwrite: true);
            entry = new ModManifestEntry
            {
                OriginalExisted = true,
                OriginalSha256 = originalHash,
                OriginalLength = new FileInfo(target).Length,
                BackedUpUtc = DateTime.UtcNow
            };
            return true;
        }
        catch (Exception ex)
        {
            error = "could not back up " + rel + ": " + ex.Message;
            return false;
        }
    }

    private static FileOutcome CopyMod(string source, string target, ModManifestEntry entry, out bool changed, out string? error)
    {
        changed = false;
        error = null;

        try
        {
            // v1.9: a custom cursor is written at the vanilla texture's exact pixel size as a
            // 32bppArgb PNG (Roblox's cursor loader format). The applied hash is that of the
            // bytes actually written, so verification stays exact.
            byte[]? normalized = null;
            if (CursorTexture.IsCursorRel(target) && source.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                byte[] raw = File.ReadAllBytes(source);
                byte[] fixedPng = CursorTexture.NormalizePng(raw, CursorTexture.TryReadSize(target));
                if (!ReferenceEquals(fixedPng, raw)) normalized = fixedPng;
            }

            string sourceHash = normalized != null ? Convert.ToHexString(SHA256.HashData(normalized)) : HashFile(source);

            if (File.Exists(target) && string.Equals(HashFile(target), sourceHash, StringComparison.Ordinal))
            {
                entry.AppliedSha256 = sourceHash;
                return FileOutcome.Done;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (normalized != null) File.WriteAllBytes(target, normalized);
            else File.Copy(source, target, overwrite: true);
            entry.AppliedSha256 = sourceHash;
            changed = true;
            return FileOutcome.Done;
        }
        catch (IOException ex) when (IsSharingViolation(ex))
        {
            return FileOutcome.Locked;
        }
        catch (Exception ex)
        {
            error = Path.GetFileName(target) + ": " + ex.Message;
            return FileOutcome.Failed;
        }
    }

    private static FileOutcome RestoreEntry(string rel, ModManifestEntry entry, string contentFolder, string backupFolder,
        out string? error)
    {
        error = null;
        string target = Path.Combine(contentFolder, rel);

        try
        {
            if (!entry.OriginalExisted)
            {
                TryDeleteFileOrThrow(target);
                return FileOutcome.Done;
            }

            string backup = Path.Combine(backupFolder, ContentFolderName, rel);
            if (!File.Exists(backup))
            {
                error = "backup of " + rel + " is missing (reinstall Roblox to repair it)";
                return FileOutcome.Failed;
            }

            if (!string.Equals(HashFile(backup), entry.OriginalSha256, StringComparison.Ordinal))
            {
                error = "backup of " + rel + " failed its SHA-256 check and was not used";
                return FileOutcome.Failed;
            }

            if (!File.Exists(target) || !string.Equals(HashFile(target), entry.OriginalSha256, StringComparison.Ordinal))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(backup, target, overwrite: true);

                if (!string.Equals(HashFile(target), entry.OriginalSha256, StringComparison.Ordinal))
                {
                    error = rel + " did not verify after restore";
                    return FileOutcome.Failed;
                }
            }

            TryDeleteFile(backup);
            return FileOutcome.Done;
        }
        catch (IOException ex) when (IsSharingViolation(ex))
        {
            return FileOutcome.Locked;
        }
        catch (Exception ex)
        {
            error = rel + ": " + ex.Message;
            return FileOutcome.Failed;
        }
    }
    // === PART 1 OF 2: END ===
    // === PART 2 OF 2: START ===

    // ---------- Potato texture generator ----------

    /// <summary>
    /// Fills Mods-Potato\ with 1x1 replacements for the vanilla images under content\textures and
    /// content\sky (interface folders excluded). Each pixel is the alpha-weighted average color of
    /// the vanilla image, read from the verified backup when that file is currently modded.
    /// Generated files from an earlier run that the user did not change are replaced; files the
    /// user put there are kept.
    /// </summary>
    public PotatoGenerateResult GeneratePotatoTextures(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        lock (_lock)
        {
            try
            {
                if (!TryGetContentFolder(out string versionHash, out string contentFolder))
                {
                    return new PotatoGenerateResult(false, 0, 0, 0, 0, "No Roblox version folder with a content\\ folder was found.");
                }

                Directory.CreateDirectory(PotatoFolder);

                string backupFolder = BackupFolderFor(versionHash);
                ModManifest manifest = LoadManifest(Path.Combine(backupFolder, ManifestFileName), versionHash);
                string indexPath = Path.Combine(PotatoFolder, PotatoIndexFileName);
                PotatoIndex oldIndex = LoadPotatoIndex(indexPath);
                var newIndex = new PotatoIndex { VersionHash = versionHash, GeneratedUtc = DateTime.UtcNow };

                // Remove our previous output (unless the user replaced a file since).
                foreach ((string rel, string hash) in oldIndex.Files)
                {
                    string path = Path.Combine(PotatoFolder, rel);
                    try
                    {
                        if (File.Exists(path) && string.Equals(HashFile(path), hash, StringComparison.Ordinal))
                        {
                            File.Delete(path);
                        }
                    }
                    catch
                    {
                        // Left in place.
                    }
                }

                int generated = 0, kept = 0, skipped = 0, failed = 0;
                List<string> candidates = FindPotatoCandidates(contentFolder);

                for (int i = 0; i < candidates.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    string rel = candidates[i];

                    if (i % 25 == 0) progress?.Report("Generating potato textures… " + i + " / " + candidates.Count);

                    string output = Path.Combine(PotatoFolder, rel);
                    if (File.Exists(output))
                    {
                        kept++; // A user file: it wins.
                        continue;
                    }

                    // Vanilla source: the backup when content\ currently holds a mod.
                    string source = Path.Combine(contentFolder, rel);
                    if (manifest.Entries.TryGetValue(rel, out ModManifestEntry? entry))
                    {
                        if (!entry.OriginalExisted)
                        {
                            skipped++; // Added by a mod, not a Roblox texture.
                            continue;
                        }

                        source = Path.Combine(backupFolder, ContentFolderName, rel);
                    }

                    try
                    {
                        if (!WritePotatoImage(source, output))
                        {
                            skipped++;
                            continue;
                        }

                        newIndex.Files[rel] = HashFile(output);
                        generated++;
                    }
                    catch
                    {
                        failed++;
                    }
                }

                File.WriteAllText(indexPath, JsonSerializer.Serialize(newIndex, JsonOptions), new UTF8Encoding(false));
                TryDeleteEmptySubfolders(PotatoFolder);

                string note = "Potato set for " + versionHash + ": " + generated + " texture(s) generated" +
                              (kept > 0 ? ", " + kept + " of your own kept" : string.Empty) +
                              (skipped > 0 ? ", " + skipped + " skipped" : string.Empty) +
                              (failed > 0 ? ", " + failed + " unreadable" : string.Empty) + ".";
                LastNote = note;
                return new PotatoGenerateResult(true, generated, kept, skipped, failed, note);
            }
            catch (OperationCanceledException)
            {
                return new PotatoGenerateResult(false, 0, 0, 0, 0, "Potato texture generation cancelled.");
            }
            catch (Exception ex)
            {
                LastNote = "Potato textures not generated: " + ex.Message;
                return new PotatoGenerateResult(false, 0, 0, 0, 1, LastNote);
            }
        }
    }

    /// <summary>The version hash the potato set was generated for, or null.</summary>
    public string? GetPotatoVersionHash()
    {
        PotatoIndex index = LoadPotatoIndex(Path.Combine(PotatoFolder, PotatoIndexFileName));
        return index.Files.Count == 0 ? null : index.VersionHash;
    }

    private static List<string> FindPotatoCandidates(string contentFolder)
    {
        var result = new List<string>();

        foreach (string root in PotatoRoots)
        {
            string folder = Path.Combine(contentFolder, root);
            if (!Directory.Exists(folder)) continue;

            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                if (!PotatoExtensions.Contains(Path.GetExtension(file))) continue;

                string rel = Path.GetRelativePath(contentFolder, file);
                string[] parts = rel.Split(Path.DirectorySeparatorChar);

                bool excluded = parts.Take(parts.Length - 1).Any(p => PotatoExcludedFolders.Contains(p));
                string name = Path.GetFileNameWithoutExtension(file);
                excluded |= PotatoExcludedNameParts.Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase));

                if (!excluded) result.Add(rel);
            }
        }

        return result;
    }

    /// <summary>Writes a 1x1 image in the average color of source. False when it is already tiny.</summary>
    private static bool WritePotatoImage(string source, string output)
    {
        Color average;
        ImageFormat format = Path.GetExtension(output).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => ImageFormat.Jpeg,
            ".bmp" => ImageFormat.Bmp,
            _ => ImageFormat.Png
        };

        using (var stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (Image image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false))
        {
            if (image.Width <= 4 && image.Height <= 4) return false;
            average = AverageColor(image);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);

        using var pixel = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        pixel.SetPixel(0, 0, format.Equals(ImageFormat.Png) ? average : Color.FromArgb(255, average));
        pixel.Save(output, format);
        return true;
    }

    private static Color AverageColor(Image image)
    {
        using var sample = new Bitmap(PotatoSampleSize, PotatoSampleSize, PixelFormat.Format32bppArgb);

        using (Graphics g = Graphics.FromImage(sample))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(image, new Rectangle(0, 0, PotatoSampleSize, PotatoSampleSize));
        }

        long a = 0, r = 0, gr = 0, b = 0;
        for (int y = 0; y < PotatoSampleSize; y++)
        {
            for (int x = 0; x < PotatoSampleSize; x++)
            {
                Color c = sample.GetPixel(x, y);
                a += c.A;
                r += c.R * c.A;
                gr += c.G * c.A;
                b += c.B * c.A;
            }
        }

        if (a == 0) return Color.FromArgb(0, 128, 128, 128);

        int count = PotatoSampleSize * PotatoSampleSize;
        return Color.FromArgb((int)(a / count), (int)(r / a), (int)(gr / a), (int)(b / a));
    }

    // ---------- Phase 5: potato savings estimate ----------

    private readonly object _savingsLock = new();
    private string? _savingsKey;
    private long _savingsBytesPerClient = -1;
    private bool _savingsRunning;

    /// <summary>
    /// Phase 5: an ESTIMATE of the texture memory one client saves with the potato set: for
    /// every image in Mods-Potato\ that replaces a vanilla image, the vanilla image's decoded
    /// size (width x height x 4 bytes, plus a third for mipmaps) minus the 1x1 replacement.
    /// Dimensions come from the PNG/BMP/JPEG headers of the vanilla originals (the verified
    /// backup copy when the potato set is applied, otherwise the live content\ file).
    /// Computed once per Roblox version on a background thread; returns -1 until it is ready.
    /// Never throws.
    /// </summary>
    public long GetPotatoSavingsEstimatePerClient()
    {
        string? hash = null;
        string? content = null;

        try
        {
            if (TryGetContentFolder(out string h, out string c))
            {
                hash = h;
                content = c;
            }
        }
        catch
        {
            // No estimate.
        }

        if (hash == null || content == null) return -1;

        string key = hash + "|" + CountSourceFiles(PotatoFolder);

        lock (_savingsLock)
        {
            if (_savingsKey == key) return _savingsBytesPerClient;
            if (_savingsRunning) return -1;
            _savingsRunning = true;
        }

        string potato = PotatoFolder;
        string backup = Path.Combine(BackupFolderFor(hash), ContentFolderName);

        Task.Run(() =>
        {
            long total = 0;

            try
            {
                if (Directory.Exists(potato))
                {
                    foreach (string file in Directory.EnumerateFiles(potato, "*", SearchOption.AllDirectories))
                    {
                        string ext = Path.GetExtension(file);
                        if (!ext.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
                            !ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
                            !ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) &&
                            !ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string rel = Path.GetRelativePath(potato, file);
                        string original = Path.Combine(backup, rel);
                        if (!File.Exists(original)) original = Path.Combine(content, rel);
                        if (!File.Exists(original)) continue;

                        if (!ImageHeader.TryReadSize(original, out int w, out int h)) continue;
                        if (!ImageHeader.TryReadSize(file, out int pw, out int ph)) { pw = 1; ph = 1; }

                        long vanilla = (long)w * h * 4;
                        long replacement = (long)pw * ph * 4;
                        long saved = (vanilla - replacement) * 4 / 3;
                        if (saved > 0) total += saved;
                    }
                }
            }
            catch
            {
                // Partial estimate is fine.
            }

            lock (_savingsLock)
            {
                _savingsKey = key;
                _savingsBytesPerClient = total;
                _savingsRunning = false;
            }
        });

        return -1;
    }

    // ---------- Status ----------

    public ModStatus GetStatus()
    {
        string? versionHash = null;
        string applied = "Vanilla";
        int backedUp = 0;

        try
        {
            if (TryGetContentFolder(out string hash, out _))
            {
                versionHash = hash;
                string manifestPath = Path.Combine(BackupFolderFor(hash), ManifestFileName);
                if (File.Exists(manifestPath))
                {
                    ModManifest manifest = LoadManifest(manifestPath, hash);
                    applied = manifest.AppliedProfile;
                    backedUp = manifest.Entries.Values.Count(e => e.OriginalExisted);
                }
            }
        }
        catch
        {
            // Status only.
        }

        return new ModStatus(versionHash, applied, CountSourceFiles(ModsFolder), CountSourceFiles(PotatoFolder), backedUp,
            GetPotatoVersionHash(), LastNote);
    }

    private static int CountSourceFiles(string root)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        AddSourceFiles(map, root);
        return map.Count;
    }

    // ---------- Files ----------

    private static ModManifest LoadManifest(string path, string versionHash)
    {
        try
        {
            if (File.Exists(path))
            {
                ModManifest? loaded = JsonSerializer.Deserialize<ModManifest>(File.ReadAllText(path, Encoding.UTF8), JsonOptions);
                if (loaded != null)
                {
                    // Keep lookups case-insensitive after deserialization.
                    loaded.Entries = new Dictionary<string, ModManifestEntry>(loaded.Entries, StringComparer.OrdinalIgnoreCase);
                    loaded.VersionHash = versionHash;
                    return loaded;
                }
            }
        }
        catch
        {
            // A corrupt manifest is rebuilt; existing backups are not overwritten (entries are re-added only for unmodded files).
        }

        return new ModManifest { VersionHash = versionHash };
    }

    private static void SaveManifest(string path, ModManifest manifest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(manifest, JsonOptions), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    private static PotatoIndex LoadPotatoIndex(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                PotatoIndex? loaded = JsonSerializer.Deserialize<PotatoIndex>(File.ReadAllText(path, Encoding.UTF8), JsonOptions);
                if (loaded != null)
                {
                    loaded.Files = new Dictionary<string, string>(loaded.Files, StringComparer.OrdinalIgnoreCase);
                    return loaded;
                }
            }
        }
        catch
        {
            // Treated as empty.
        }

        return new PotatoIndex();
    }

    /// <summary>Removes ModsBackup\&lt;hash&gt; folders whose Roblox version folder no longer exists.</summary>
    private void PruneStaleBackups(string currentHash)
    {
        try
        {
            if (!Directory.Exists(BackupRoot)) return;

            foreach (string folder in Directory.GetDirectories(BackupRoot))
            {
                string hash = Path.GetFileName(folder);
                if (string.Equals(hash, currentHash, StringComparison.OrdinalIgnoreCase)) continue;

                // Phase 9: ModsBackup\sky\ belongs to the SkyboxManager (it prunes its own versions).
                if (string.Equals(hash, SkyboxManager.BackupSubFolder, StringComparison.OrdinalIgnoreCase)) continue;
                // Phase 10: ModsBackup\client_theme\ belongs to the ClientThemeSyncManager.
                if (string.Equals(hash, ClientThemeSyncManager.BackupSubFolder, StringComparison.OrdinalIgnoreCase)) continue;
                if (IsolatedClientManager.VersionFolderExists(hash)) continue; // v1.9: stock or isolated

                Directory.Delete(folder, recursive: true);
            }
        }
        catch
        {
            // Best effort.
        }
    }

    public static string HashFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static bool IsSharingViolation(IOException ex)
    {
        int code = ex.HResult & 0xFFFF;
        return code is 32 or 33; // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
    }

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

    private static void TryDeleteFileOrThrow(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    private static void TryDeleteEmptyTree(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            TryDeleteEmptySubfolders(folder);
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch
        {
            // Ignore.
        }
    }

    private static void TryDeleteEmptySubfolders(string root)
    {
        try
        {
            foreach (string dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories)
                         .OrderByDescending(d => d.Length))
            {
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
        }
        catch
        {
            // Ignore.
        }
    }
}
// === PART 2 OF 2: END ===
