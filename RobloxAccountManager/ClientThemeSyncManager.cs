using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

public sealed record ClientThemeResult(bool Success, int Tinted, int Unchanged, int Restored, int Locked, int Failed, string Note);

public sealed record ClientThemeCategory(string Name, int Files);

public sealed record ClientThemeScan(string? VersionHash, int Total, IReadOnlyList<ClientThemeCategory> Categories, string Note);

public sealed record ClientThemeStatus(
    string? VersionHash,
    bool Applied,
    string? AppliedColor,
    int TintedFiles,
    bool MatchesCurrentDesign,
    bool InPlace,
    string Note,
    string? DesignName = null,
    bool ForeignTint = false,
    ClientThemeCounts? Counts = null);

/// <summary>v1.2: tinted (or, before the first pass, tintable) assets by kind.</summary>
public sealed record ClientThemeCounts(int Pngs, int Atlases, int Fonts, bool Tinted)
{
    public int Total => Pngs + Atlases + Fonts;
}

/// <summary>v1.2: another YTZStrap copy's client_theme backup for the active Roblox version.</summary>
public sealed record ClientThemeOrphan(string BackupFolder, string CopyFolder, int Entries, int Present, DateTime UpdatedUtc);

/// <summary>
/// Phase 10 / v1.1 (YTZStrap): Roblox Client Logo &amp; UI Color Sync. 100% disk based: it only
/// reads and writes .png files inside the active Roblox version folder; nothing touches a running
/// process.
///
/// v1.1 audit (why the Phase 10 tint did not show in game): the target list only had the legacy
/// content\textures\ui sub folders. Modern Roblox draws its TopBar ("Chrome"), in-game menu,
/// player list and most icons from the Foundation / UIBlox sprite sheets
/// (ExtraContent\LuaPackages\Packages\_Index\FoundationImages\...\SpriteSheets) and the
/// ExtraContent\textures\ui\ (LuaApp, ImageSet, InGameMenu ...) image sets, so those stayed
/// white/blue. The white test (R, G, B &gt; 210) also skipped light-gray chrome. And a pass started
/// by the client update check (which raises ClientLaunching too) could still hold the lock when
/// the real launch came, so that launch went out vanilla. All three are fixed:
///
/// - Targets: content\textures\ui\ (all of it), content\textures\loading\ (Roblox logo / Tilt),
///   content\textures\Cursors\, the Roblox UI icons at the top of content\textures\,
///   ExtraContent\textures\ (UI image sets), ExtraContent\LuaPackages\ (embedded CoreGui / TopBar /
///   Chrome sprite sheets) and PlatformContent\pc\textures\ui\. World, terrain, sky, water,
///   particle, material and avatar textures are never targets, and a file the user has in Mods\,
///   Mods-Slots\ or Mods-Potato\ is left to the mod manager.
/// - Every original is copied to StrapData\ModsBackup\client_theme\&lt;version-hash&gt;\files\ and
///   SHA-256 verified, and the manifest (the same ModManifest shape the content mods use) is on
///   disk before any vanilla file is overwritten, so Restore is lossless.
/// - The tint is a LockBits pass that keeps the image's size, pixel format (indexed images are
///   tinted through their palette) and every alpha value: whites (R, G, B &gt; 180, low
///   saturation), light-gray chrome (neutral 140..210) and Roblox blues (B &gt; R + 20) move
///   vividly to the color design; dark pixels (luminance &lt; 40) and every other color stay.
/// - Order: it runs last among the ClientLaunching handlers (after FastFlags, Mods and the
///   skybox), right before RobloxPlayerBeta.exe starts, and after BootstrapLauncher has prepared
///   the client for browser launches. It is skipped while the client update check runs (Roblox's
///   installer is still writing a new version folder) and applied to the new folder at launch.
///
/// v1.2 audit (why the TopBar buttons and the Escape menu stayed white while the cursor and the
/// Tilt logo turned gold): those icons are not pictures at all. Modern Roblox draws the TopBar
/// ("unibar": chat, voice, backpack, leaderboard, menu) and in-game menu icons as glyphs of its
/// BuilderIcons icon font (ExtraContent\LuaPackages\Packages\_Index\BuilderIcons\BuilderIcons\
/// Font\BuilderIcons-Regular.ttf / -Filled.ttf) and colors them white at run time. v1.2 recolors
/// that font on disk with a COLR/CPAL color table (ClientThemeFormats.ColorizeFont), the format
/// Roblox already renders for its emoji fonts. Also found on disk:
/// - No .dds / .tex UI atlases ship today: the 67 .dds and 12 .tex files are sky, water,
///   particles and lighting lookup tables (never targets). UI .dds / .tex files that appear in the
///   UI folders are tinted in the compressed domain (ClientThemeFormats.TintDds): header,
///   dimensions, mip levels and alpha are kept byte for byte.
/// - No UI Lua or style files are on disk: CoreScripts, UIBlox, Foundation and the TopBar code are
///   compiled into RobloxPlayerBeta.exe; the only loose .lua files are two avatar animation
///   scripts. No .lua file is ever read for theming or written.
/// - Every touched .png, .dds, .tex and .ttf is backed up and SHA-256 verified the same way, so
///   Restore Vanilla brings back 100% of them. AdoptOrphanedBackup takes over the verified
///   originals another copy left behind; ResetOrphanedTint is the explicit last resort.
/// Thread-safe; nothing here throws to the caller.
/// </summary>
public sealed class ClientThemeSyncManager : IDisposable
{
    public const string BackupSubFolder = "client_theme";
    public const string FilesFolderName = "files";
    public const string ContentRoot = "content";
    public const string ExtraContentRoot = "ExtraContent";
    public const string PlatformContentRoot = "PlatformContent";

    // v1.1: 2 = wider coverage and the stronger color mapping (re-tints from the backups).
    private const int AlgorithmVersion = 4; // v1.2: + DDS/TEX atlases and the BuilderIcons font; v1.7: self-healing (forces one full pass after the upgrade)

    // v1.1: a real launch waits for a running pass (a skipped pass meant a vanilla client).
    private const int PreLaunchLockTimeoutMs = 20000;
    private const long MaxImageBytes = 16L * 1024 * 1024;

    /// <summary>Root (relative to the version folder), sub folder, category, recursive, file pattern.</summary>
    private static readonly (string Root, string Sub, string Category, bool Recursive, string Pattern)[] Targets =
    {
        (ContentRoot, @"textures\loading", "Roblox logo & loading screen", true, "*.png"),
        (ContentRoot, @"textures\ui\LoadingScreen", "Roblox logo & loading screen", true, "*.png"),
        (ContentRoot, @"textures\ui\TopBar", "TopBar", true, "*.png"),
        (ContentRoot, @"textures\ui\Settings", "Settings menu", true, "*.png"),
        (ContentRoot, @"textures\ui\MenuBar", "Settings menu", true, "*.png"),
        (ContentRoot, @"textures\ui\InGameMenu", "Settings menu", true, "*.png"),
        (ContentRoot, @"textures\ui\Menu", "Settings menu", true, "*.png"),
        (ContentRoot, @"textures\MenuBar", "Settings menu", true, "*.png"),
        (ContentRoot, @"textures\ui\PlayerList", "Player list", true, "*.png"),
        (ContentRoot, @"textures\ui\Chat", "Chat", true, "*.png"),
        (ContentRoot, @"textures\ui\VoiceChat", "Chat", true, "*.png"),
        (ContentRoot, @"textures\ui", "CoreGui icons", true, "*.png"),
        (ContentRoot, @"textures\Cursors", "Cursors", true, "*.png"),
        (ContentRoot, @"textures", "CoreGui icons", false, "icon_ROBUX*.png"),
        (ContentRoot, @"textures", "CoreGui icons", false, "Icon_Stream_*.png"),
        (ContentRoot, @"textures", "Roblox logo & loading screen", false, "*ThemeLoadingCircle.png"),
        (ExtraContentRoot, @"LuaPackages\Packages\_Index\BuilderIcons", "TopBar & menu icon font", true, "*.ttf"),
        (ExtraContentRoot, @"LuaPackages", "Modern TopBar & menu sprite sheets", true, "*.png"),
        (ExtraContentRoot, @"textures\ui\ImageSet", "Modern TopBar & menu sprite sheets", true, "*.png"),
        (ExtraContentRoot, @"textures\ui\InGameMenu", "Settings menu", true, "*.png"),
        (ExtraContentRoot, @"textures\ui\Settings", "Settings menu", true, "*.png"),
        (ExtraContentRoot, @"textures\ui\InGameChat", "Chat", true, "*.png"),
        (ExtraContentRoot, @"textures\ui\LuaChat", "Chat", true, "*.png"),
        (ExtraContentRoot, @"textures\ui\LuaChatV2", "Chat", true, "*.png"),
        (ExtraContentRoot, @"textures", "Roblox app UI", true, "*.png"),
        (PlatformContentRoot, @"pc\textures\ui", "Platform UI icons", true, "*.png")
    };

    /// <summary>The folders scanned (for the audit line on the Appearance page).</summary>
    public static IReadOnlyList<string> CoveredFolders { get; } = new[]
    {
        @"content\textures\ui\", @"content\textures\loading\", @"content\textures\Cursors\",
        @"content\textures\ (Roblox UI icons)", @"ExtraContent\textures\", @"ExtraContent\LuaPackages\",
        @"ExtraContent\LuaPackages\...\BuilderIcons\Font\ (TopBar icon font)", @"PlatformContent\pc\textures\ui\"
    };

    /// <summary>v1.2: what a target can be. .ttf/.otf only where a target pattern asks for fonts.</summary>
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".png", ".dds", ".tex" };

    private static readonly HashSet<string> FontExtensions = new(StringComparer.OrdinalIgnoreCase) { ".ttf", ".otf" };

    public static bool IsAtlas(string rel) => Path.GetExtension(rel) is var e && (e.Equals(".dds", StringComparison.OrdinalIgnoreCase) || e.Equals(".tex", StringComparison.OrdinalIgnoreCase));

    public static bool IsFont(string rel) => FontExtensions.Contains(Path.GetExtension(rel));

    /// <summary>Never tinted, wherever they appear (world, terrain, sky, avatar, materials).</summary>
    private static readonly HashSet<string> ExcludedSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "sky", "particles", "terrain", "materials", "water", "AvatarEditorImages", "AvatarImporter", "Avatar",
        "AvatarExperience", "Moments", "Capture", "Camera", "StudioSharedUI", "DeviceEmulator", "DevConsole"
    };

    /// <summary>File names (without extension) that are overlays or masks, never UI art.</summary>
    private static readonly HashSet<string> ExcludedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "WhiteOverlayAsset", "HurtOverlayAsset", "dropshadow", "shadowblurmask", "glow", "gradient"
    };

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _lock = new();
    private readonly string _dataFolder;
    private readonly AssetModManager? _mods;
    private bool _hooked;
    private bool _disposed;
    private int _enabled = 1;
    private int _primaryArgb = StrapPalette.DefaultAccent.ToArgb();
    private int _highlightArgb = StrapPalette.HighlightFor(StrapPalette.DefaultAccent).ToArgb();

    public ClientThemeSyncManager(string dataFolder, AssetModManager? mods = null)
    {
        _dataFolder = dataFolder;
        _mods = mods;
    }

    /// <summary>"Sync Strap Color into Roblox Client" (on by default).</summary>
    public bool Enabled
    {
        get => Volatile.Read(ref _enabled) == 1;
        set => Volatile.Write(ref _enabled, value ? 1 : 0);
    }

    /// <summary>When it returns true the pre-launch hook restores vanilla instead (Safe Mode).</summary>
    public Func<bool>? SafeModeCheck { get; set; }

    public string BackupRoot => Path.Combine(_dataFolder, AssetModManager.BackupFolderName, BackupSubFolder);
    public string LastNote { get; private set; } = "Roblox client theme not applied yet.";

    public Color Primary => Color.FromArgb(Volatile.Read(ref _primaryArgb));
    public Color Highlight => Color.FromArgb(Volatile.Read(ref _highlightArgb));

    /// <summary>The color design to tint toward (its highlight comes from StrapPalette).</summary>
    public void SetDesign(Color primary)
    {
        primary = Color.FromArgb(255, primary);
        Volatile.Write(ref _primaryArgb, primary.ToArgb());
        Volatile.Write(ref _highlightArgb, StrapPalette.HighlightFor(primary).ToArgb());
    }

    private string Signature => "v" + AlgorithmVersion + "|" + Primary.ToArgb().ToString("X8") + "|" + Highlight.ToArgb().ToString("X8");

    /// <summary>"Gold", "Emerald" ... for a manifest color like "#F59E0B" (else the hex).</summary>
    public static string DesignNameOf(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "Vanilla";
        try
        {
            Color color = ColorTranslator.FromHtml(html.Trim());
            AccentTheme? theme = StrapPalette.FindTheme(color);
            return theme.HasValue ? theme.Value.Name : "Custom " + html.Trim();
        }
        catch
        {
            return html.Trim();
        }
    }

    private static string ProfileName(Color primary) => "Tinted " + ColorTranslator.ToHtml(Color.FromArgb(255, primary));

    // =====================================================================
    // Hook
    // =====================================================================

    /// <summary>Subscribe after the mod manager and the skybox so their files are in place first.</summary>
    public void AttachPreLaunchHook()
    {
        if (_hooked || _disposed) return;
        InputCoordinator.ClientLaunching += OnClientLaunching;
        _hooked = true;
    }

    private void OnClientLaunching()
    {
        if (_disposed) return;

        // v1.1: the client update check raises ClientLaunching too, while Roblox's installer is
        // still writing the new version folder. Tinting the old folder then was wasted work that
        // could hold the lock through the real launch (which then went out vanilla). The real
        // launch that follows tints the new folder.
        if (RobloxLauncher.ClientUpdateInProgress) return;

        try
        {
            if (SafeModeCheck?.Invoke() == true)
            {
                RestoreCore("Safe Mode pre-launch", PreLaunchLockTimeoutMs);
                return;
            }

            if (Enabled) ApplyCore("pre-launch", PreLaunchLockTimeoutMs, force: false, verifyHashes: false);
            else if (HasAppliedFiles()) RestoreCore("pre-launch (sync off)", PreLaunchLockTimeoutMs);
        }
        catch
        {
            // A launch never fails because of the client theme.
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
    // Public operations
    // =====================================================================

    /// <summary>"Apply Theme to Roblox Now": a full pass in the current color design.</summary>
    public ClientThemeResult ApplyNow(string reason = "apply now") =>
        ApplyCore(reason, Timeout.Infinite, force: true, verifyHashes: true);

    /// <summary>Re-Verify &amp; Repair: re-tints anything that is not exactly what was written.</summary>
    public ClientThemeResult VerifyAndRepair(string reason = "re-verify and repair")
    {
        if (!Enabled)
        {
            return HasAppliedFiles()
                ? RestoreCore(reason + " (sync off)", Timeout.Infinite)
                : Finish(new ClientThemeResult(true, 0, 0, 0, 0, 0, "Client theme: sync is off; Roblox UI is vanilla."));
        }

        return ApplyCore(reason, Timeout.Infinite, force: false, verifyHashes: true);
    }

    /// <summary>
    /// Right before a launch (browser launches use this directly): the cheap in-place check, and a
    /// full pass only when the design changed, Roblox updated or a file was replaced.
    /// </summary>
    public ClientThemeResult EnsureForLaunch(string reason = "pre-launch")
    {
        if (Enabled) return ApplyCore(reason, Timeout.Infinite, force: false, verifyHashes: false);
        return HasAppliedFiles()
            ? RestoreCore(reason + " (sync off)", Timeout.Infinite)
            : new ClientThemeResult(true, 0, 0, 0, 0, 0, "Client theme: sync is off; Roblox UI is vanilla.");
    }

    /// <summary>"Restore Vanilla Roblox UI": every tinted file back to its verified original.</summary>
    public ClientThemeResult RestoreVanilla(string reason = "restore vanilla Roblox UI") =>
        RestoreCore(reason, Timeout.Infinite);

    // =====================================================================
    // Locate & scan
    // =====================================================================

    /// <summary>
    /// The Roblox version folder to work on. Null (the default) = the installed
    /// RobloxPlayerBeta.exe's folder; tests point it at a copy so a real install is never touched.
    /// </summary>
    public Func<string?>? VersionFolderOverride { get; set; }

    private bool TryLocate(out string versionHash, out string versionFolder)
    {
        versionHash = string.Empty;
        versionFolder = string.Empty;

        string? exe = VersionFolderOverride != null
            ? VersionFolderOverride() is { } folder ? Path.Combine(folder, "RobloxPlayerBeta.exe") : null
            : RobloxLauncher.FindRobloxPlayerBetaPath();
        if (exe == null) return false;

        versionFolder = Path.GetDirectoryName(exe) ?? string.Empty;
        if (versionFolder.Length == 0) return false;

        versionHash = Path.GetFileName(versionFolder);
        return Directory.Exists(Path.Combine(versionFolder, ContentRoot, "textures"));
    }

    /// <summary>The target .png files (relative to the version folder) and their categories.</summary>
    public static List<(string Rel, string Category)> EnumerateTargets(string versionFolder)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach ((string root, string sub, string category, bool recursive, string targetPattern) in Targets)
        {
            string folder = Path.Combine(versionFolder, root, sub);
            if (!Directory.Exists(folder)) continue;

            // v1.2: an image target also takes the same names as .dds / .tex atlases.
            bool fonts = FontExtensions.Contains(Path.GetExtension(targetPattern));
            string[] patterns = targetPattern.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                ? new[] { targetPattern, targetPattern[..^4] + ".dds", targetPattern[..^4] + ".tex" }
                : new[] { targetPattern };

            try
            {
                foreach (string file in patterns.SelectMany(pattern => Directory.EnumerateFiles(folder, pattern,
                             recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)))
                {
                    string ext = Path.GetExtension(file);
                    if (fonts ? !FontExtensions.Contains(ext) : !ImageExtensions.Contains(ext)) continue;
                    string rel = Path.GetRelativePath(versionFolder, file);
                    if (rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel)) continue;
                    if (found.ContainsKey(rel)) continue; // the first (most specific) category wins

                    string[] parts = rel.Split(Path.DirectorySeparatorChar);
                    if (parts.Take(parts.Length - 1).Any(ExcludedSegments.Contains)) continue;
                    if (ExcludedNames.Contains(Path.GetFileNameWithoutExtension(file))) continue;

                    found[rel] = category;
                }
            }
            catch
            {
                // Unreadable folder: skip it.
            }
        }

        return found.Select(p => (p.Key, p.Value)).OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Counts the logo and UI textures on disk (read only).</summary>
    public ClientThemeScan Scan()
    {
        if (!TryLocate(out string hash, out string versionFolder))
        {
            return new ClientThemeScan(null, 0, Array.Empty<ClientThemeCategory>(), "No Roblox version folder was found.");
        }

        List<(string Rel, string Category)> targets = EnumerateTargets(versionFolder);
        List<ClientThemeCategory> categories = targets.GroupBy(t => t.Category)
            .Select(g => new ClientThemeCategory(g.Key, g.Count()))
            .OrderByDescending(c => c.Files)
            .ToList();

        ClientThemeCounts counts = CountKinds(targets.Select(t => t.Rel), tinted: false);
        return new ClientThemeScan(hash, targets.Count, categories,
            targets.Count + " Roblox logo & UI assets in " + categories.Count + " categories (" + hash + "): " +
            counts.Pngs.ToString("N0") + " PNGs, " + counts.Atlases + " DDS/TEX atlases, " + counts.Fonts + " icon fonts.");
    }

    public static ClientThemeCounts CountKinds(IEnumerable<string> rels, bool tinted)
    {
        int pngs = 0, atlases = 0, fonts = 0;
        foreach (string rel in rels)
        {
            if (IsFont(rel)) fonts++;
            else if (IsAtlas(rel)) atlases++;
            else pngs++;
        }

        return new ClientThemeCounts(pngs, atlases, fonts, tinted);
    }

    private readonly object _countCacheLock = new();
    private (string Hash, ClientThemeCounts Counts)? _targetCountCache;

    /// <summary>The tintable assets of a version folder (listed once per version; read only).</summary>
    private ClientThemeCounts TargetCounts(string hash, string versionFolder)
    {
        lock (_countCacheLock)
        {
            if (_targetCountCache is { } cached && cached.Hash == hash) return cached.Counts;
        }

        ClientThemeCounts counts = CountKinds(EnumerateTargets(versionFolder).Select(t => t.Rel), tinted: false);
        lock (_countCacheLock) _targetCountCache = (hash, counts);
        return counts;
    }

    private bool IsOwnedByMods(string rel)
    {
        // v1.4: a custom loading screen owns its two textures (LoadingScreenManager).
        if (LoadingScreenManager.OwnsTarget(_dataFolder, rel)) return true;

        // v1.6: a custom crosshair owns the mouse-lock (and optionally arrow) cursor textures.
        if (CrosshairDesigner.OwnsTarget(_dataFolder, rel)) return true;

        if (_mods == null) return false;

        string prefix = ContentRoot + Path.DirectorySeparatorChar;
        if (!rel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false; // mods only cover content\
        string inContent = rel[prefix.Length..];

        try
        {
            return File.Exists(Path.Combine(_mods.ModsFolder, inContent)) ||
                   File.Exists(Path.Combine(_mods.SlotsFolder, inContent)) ||
                   File.Exists(Path.Combine(_mods.PotatoFolder, inContent));
        }
        catch
        {
            return false;
        }
    }

    // =====================================================================
    // Status
    // =====================================================================

    private string ManifestPath(string hash) => Path.Combine(BackupRoot, hash, AssetModManager.ManifestFileName);

    private bool HasAppliedFiles()
    {
        try
        {
            return TryLocate(out string hash, out _) && File.Exists(ManifestPath(hash));
        }
        catch
        {
            return false;
        }
    }

    public ClientThemeStatus GetStatus()
    {
        try
        {
            if (!TryLocate(out string hash, out string versionFolder))
            {
                return new ClientThemeStatus(null, false, null, 0, false, false, "No Roblox version folder was found.");
            }

            string manifestPath = ManifestPath(hash);
            if (!File.Exists(manifestPath))
            {
                ClientThemeCounts ready = TargetCounts(hash, versionFolder);
                if (LooksForeignTinted(versionFolder, null))
                {
                    return new ClientThemeStatus(hash, false, null, 0, false, true, ForeignTintNote, null, ForeignTint: true, Counts: ready);
                }

                return new ClientThemeStatus(hash, false, null, 0, false, true,
                    Enabled ? "Not applied yet: applied right before the next launch." : "Vanilla Roblox UI.", Counts: ready);
            }

            ModManifest manifest = LoadManifest(manifestPath, hash);
            bool matches = string.Equals(manifest.AppliedSignature, Signature, StringComparison.Ordinal);
            bool inPlace = QuickCheck(manifest, versionFolder);
            string color = manifest.AppliedProfile.StartsWith("Tinted ", StringComparison.Ordinal)
                ? manifest.AppliedProfile["Tinted ".Length..]
                : manifest.AppliedProfile;

            string design = DesignNameOf(color);
            string note = "Active on disk: " + manifest.Entries.Count + " UI & logo textures tinted (" + design + ")" +
                          (inPlace ? string.Empty : "; some were replaced (Roblox repair?): re-applied before the next launch") +
                          (matches || !Enabled ? string.Empty : "; your color changed: re-tinted before the next launch") + ".";
            return new ClientThemeStatus(hash, manifest.Entries.Count > 0, color, manifest.Entries.Count, matches, inPlace, note, design,
                Counts: CountKinds(manifest.Entries.Keys, tinted: true));
        }
        catch (Exception ex)
        {
            return new ClientThemeStatus(null, false, null, 0, false, false, "Status unavailable: " + ex.Message);
        }
    }

    /// <summary>Every tinted file still has the length that was written (cheap; no hashing).</summary>
    private static bool QuickCheck(ModManifest manifest, string versionFolder)
    {
        try
        {
            foreach ((string rel, ModManifestEntry entry) in manifest.Entries)
            {
                var info = new FileInfo(Path.Combine(versionFolder, rel));
                if (!info.Exists) return false;
                if (entry.AppliedLength > 0 && info.Length != entry.AppliedLength) return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    // =====================================================================
    // Apply
    // =====================================================================

    private ClientThemeResult ApplyCore(string reason, int lockTimeoutMs, bool force, bool verifyHashes)
    {
        if (!Monitor.TryEnter(_lock, lockTimeoutMs))
        {
            return new ClientThemeResult(false, 0, 0, 0, 0, 0, "Client theme skipped: another theme operation is running.");
        }

        try
        {
            if (!TryLocate(out string versionHash, out string versionFolder))
            {
                return Finish(new ClientThemeResult(false, 0, 0, 0, 0, 0, "Client theme: no Roblox version folder was found."));
            }

            Color primary = Primary;
            Color highlight = Highlight;
            string signature = Signature;
            string backupFolder = Path.Combine(BackupRoot, versionHash);
            string manifestPath = ManifestPath(versionHash);
            ModManifest manifest = LoadManifest(manifestPath, versionHash);

            // v1.1: Roblox's UI already tinted by another copy (its originals are in that copy's
            // StrapData): backing those files up here would record tinted pixels as "vanilla", so
            // a later Restore could never bring the real originals back. Nothing is written.
            if (LooksForeignTinted(versionFolder, manifest))
            {
                return Finish(new ClientThemeResult(false, 0, 0, 0, 0, 1, ForeignTintNote));
            }

            // Pre-launch fast path: same design, every written file still in place.
            if (!force && !verifyHashes && manifest.Entries.Count > 0 &&
                string.Equals(manifest.AppliedSignature, signature, StringComparison.Ordinal) &&
                QuickCheck(manifest, versionFolder))
            {
                return new ClientThemeResult(true, 0, manifest.Entries.Count, 0, 0, 0,
                    "Client theme in place: " + manifest.Entries.Count + " file(s), " + ColorTranslator.ToHtml(primary) + " (" + versionHash + ").");
            }

            // v1.7: a theme stuck on this version (Teal, say) is recognised once for the whole folder.
            int staleDesign = _staleDesign = DetectStaleDesign(versionFolder, backupFolder, manifest);

            var tint = new TintColors(primary, highlight);
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int failed = 0, locked = 0;
            string? firstError = null;

            // 1. Tint every target from its vanilla pixels (the verified backup once one exists).
            //    Decoding and encoding hundreds of PNGs is the slow part, so it runs in parallel
            //    (each image is its own GDI+ object); nothing is written in this step.
            List<string> rels = EnumerateTargets(versionFolder).Select(t => t.Rel).Where(r => !IsOwnedByMods(r)).ToList();
            var results = new (byte[]? Bytes, bool BadBackup, string? Error)[rels.Count];
            Parallel.For(0, rels.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) }, i =>
            {
                string rel = rels[i];
                string source = Path.Combine(versionFolder, rel);

                try
                {
                    if (manifest.Entries.TryGetValue(rel, out ModManifestEntry? known))
                    {
                        source = Path.Combine(backupFolder, FilesFolderName, rel);
                        if (!File.Exists(source) || !string.Equals(AssetModManager.HashFile(source), known.OriginalSha256, StringComparison.Ordinal))
                        {
                            results[i] = (null, true, "the backup of " + rel + " is missing or failed its SHA-256 check (reinstall Roblox to repair it)");
                            return;
                        }
                    }

                    var info = new FileInfo(source);
                    if (!info.Exists || info.Length == 0 || info.Length > MaxImageBytes) return;

                    // Null: nothing to recolor, the file stays vanilla.
                    results[i] = (TransformAsset(rel, ReadAllBytesShared(source), tint, primary, highlight, staleDesign), false, null);
                }
                catch (Exception ex)
                {
                    // Not a PNG GDI+ can read: left vanilla.
                    results[i] = (null, false, Path.GetFileName(rel) + ": " + ex.Message);
                }
            });

            var pending = new List<(string Rel, byte[] Bytes)>();
            for (int i = 0; i < rels.Count; i++)
            {
                (byte[]? bytes, bool badBackup, string? error) = results[i];
                if (badBackup)
                {
                    failed++;
                    firstError ??= error;
                    wanted.Add(rels[i]); // never restored from a bad backup
                    continue;
                }

                if (error != null) firstError ??= error;
                if (bytes == null) continue;

                pending.Add((rels[i], bytes));
                wanted.Add(rels[i]);
            }

            // 2. Back up every vanilla file first (verified) and record it before anything is written.
            bool backedUp = false;
            foreach ((string rel, _) in pending)
            {
                if (manifest.Entries.ContainsKey(rel)) continue;

                if (!TryBackup(Path.Combine(versionFolder, rel), Path.Combine(backupFolder, FilesFolderName, rel),
                        out ModManifestEntry? entry, out string? error))
                {
                    failed++;
                    firstError ??= error;
                    continue;
                }

                manifest.Entries[rel] = entry!;
                backedUp = true;
            }

            if (backedUp) SaveManifest(manifestPath, manifest);

            // 2b. v1.6: vanilla first. Every file this copy tinted before is put back to its verified
            //     original (BuilderIcons fonts included) before the new design is written, so an
            //     earlier theme can never stay behind or be tinted again on top. A file that already
            //     holds exactly the new design is left alone.
            var newHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach ((string rel, byte[] bytes) in pending) newHashes[rel] = Convert.ToHexString(SHA256.HashData(bytes));
            int resetLocked = RestoreTintedToVanilla(manifest, versionFolder, backupFolder, newHashes, ref failed, ref firstError);
            locked += resetLocked;

            // 3. Write the tinted files.
            int tintedCount = 0, unchanged = 0;
            foreach ((string rel, byte[] bytes) in pending)
            {
                if (!manifest.Entries.TryGetValue(rel, out ModManifestEntry? entry)) continue; // backup failed

                string target = Path.Combine(versionFolder, rel);
                string hash = Convert.ToHexString(SHA256.HashData(bytes));

                try
                {
                    if (File.Exists(target) && string.Equals(AssetModManager.HashFile(target), hash, StringComparison.Ordinal))
                    {
                        unchanged++;
                    }
                    else
                    {
                        File.WriteAllBytes(target, bytes);
                        tintedCount++;
                    }

                    entry.AppliedSha256 = hash;
                    entry.AppliedLength = bytes.Length;
                }
                catch (IOException ex) when (IsSharingViolation(ex))
                {
                    locked++;
                }
                catch (Exception ex)
                {
                    failed++;
                    firstError ??= Path.GetFileName(rel) + ": " + ex.Message;
                }
            }

            // 4. Files tinted earlier that are no longer targets: restored. A file a mod now owns
            //    is only forgotten (its target holds the user's mod, which must not be overwritten).
            int restored = 0;
            foreach (string rel in manifest.Entries.Keys.Where(k => !wanted.Contains(k)).ToList())
            {
                if (IsOwnedByMods(rel))
                {
                    manifest.Entries.Remove(rel);
                    TryDeleteFile(Path.Combine(backupFolder, FilesFolderName, rel));
                    continue;
                }

                switch (RestoreEntry(rel, manifest.Entries[rel], versionFolder, backupFolder, out string? error))
                {
                    case Outcome.Done:
                        manifest.Entries.Remove(rel);
                        restored++;
                        break;
                    case Outcome.Locked:
                        locked++;
                        break;
                    default:
                        failed++;
                        firstError ??= error;
                        break;
                }
            }

            manifest.AppliedProfile = ProfileName(primary);
            manifest.AppliedSignature = locked == 0 && failed == 0 ? signature : null;
            manifest.UpdatedUtc = DateTime.UtcNow;

            if (manifest.Entries.Count == 0)
            {
                TryDeleteFile(manifestPath);
                TryDeleteEmptyTree(backupFolder);
            }
            else
            {
                SaveManifest(manifestPath, manifest);
            }

            PruneStaleBackups(versionHash);

            var note = new StringBuilder();
            note.Append(failed == 0 ? "Roblox UI tinted " : "Roblox UI partly tinted ").Append(ColorTranslator.ToHtml(primary))
                .Append(": ").Append(tintedCount).Append(" written, ").Append(unchanged).Append(" already in place");
            if (restored > 0) note.Append(", ").Append(restored).Append(" restored");
            if (staleDesign >= 0) note.Append("; ").Append(LastHealNote); // v1.7
            if (locked > 0) note.Append(", ").Append(locked).Append(" in use (retried next launch)");
            if (failed > 0) note.Append(", ").Append(failed).Append(" failed: ").Append(firstError);
            note.Append(" [").Append(reason).Append(']');

            return Finish(new ClientThemeResult(failed == 0, tintedCount, unchanged, restored, locked, failed, note.ToString()));
        }
        catch (Exception ex)
        {
            return Finish(new ClientThemeResult(false, 0, 0, 0, 0, 1, "Client theme not applied (" + reason + "): " + ex.Message));
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    // =====================================================================
    // Restore
    // =====================================================================

    private ClientThemeResult RestoreCore(string reason, int lockTimeoutMs)
    {
        if (!Monitor.TryEnter(_lock, lockTimeoutMs))
        {
            return new ClientThemeResult(false, 0, 0, 0, 0, 0, "Restore skipped: another theme operation is running.");
        }

        try
        {
            if (!TryLocate(out string versionHash, out string versionFolder))
            {
                return Finish(new ClientThemeResult(false, 0, 0, 0, 0, 0, "Client theme: no Roblox version folder was found."));
            }

            string backupFolder = Path.Combine(BackupRoot, versionHash);
            string manifestPath = ManifestPath(versionHash);

            // v1.7: icon fonts this copy has no record of still lose any leftover color table
            // (stock BuilderIcons are monochrome, so stripping is always the vanilla state).
            int swept = SweepStaleIconFonts(versionFolder, File.Exists(manifestPath) ? LoadManifest(manifestPath, versionHash) : null, out int sweepLocked);

            if (!File.Exists(manifestPath))
            {
                if (sweepLocked > 0)
                {
                    return Finish(new ClientThemeResult(false, 0, 0, swept, sweepLocked, 0,
                        "Roblox UI partly restored: " + swept + " icon font(s) stripped to monochrome, " + sweepLocked + " in use (close Roblox and try again)."));
                }

                if (swept > 0 && !LooksForeignTinted(versionFolder, null))
                {
                    return Finish(new ClientThemeResult(true, 0, 0, swept, 0, 0,
                        "Vanilla Roblox UI restored: " + swept + " icon font(s) stripped back to monochrome (" + versionHash + ")."));
                }

                return LooksForeignTinted(versionFolder, null)
                    ? Finish(new ClientThemeResult(false, 0, 0, 0, 0, 1, ForeignTintNote))
                    : Finish(new ClientThemeResult(true, 0, 0, 0, 0, 0, "Roblox UI is vanilla (" + versionHash + ")."));
            }

            ModManifest manifest = LoadManifest(manifestPath, versionHash);
            _staleDesign = DetectStaleDesign(versionFolder, backupFolder, manifest); // v1.7
            int restored = swept, locked = sweepLocked, failed = 0;
            string? firstError = null;

            foreach (string rel in manifest.Entries.Keys.ToList())
            {
                switch (RestoreEntry(rel, manifest.Entries[rel], versionFolder, backupFolder, out string? error))
                {
                    case Outcome.Done:
                        manifest.Entries.Remove(rel);
                        restored++;
                        break;
                    case Outcome.Locked:
                        locked++;
                        break;
                    default:
                        failed++;
                        firstError ??= error;
                        break;
                }
            }

            manifest.AppliedSignature = null;
            manifest.UpdatedUtc = DateTime.UtcNow;

            if (manifest.Entries.Count == 0)
            {
                TryDeleteFile(manifestPath);
                TryDeleteEmptyTree(backupFolder);
            }
            else
            {
                SaveManifest(manifestPath, manifest);
            }

            string note = (failed == 0 && locked == 0 ? "Vanilla Roblox UI restored: " : "Roblox UI partly restored: ") +
                          restored + " file(s) verified (SHA-256)" +
                          (locked > 0 ? ", " + locked + " in use (close Roblox and try again)" : string.Empty) +
                          (failed > 0 ? ", " + failed + " failed: " + firstError : string.Empty) +
                          " [" + reason + "]";
            return Finish(new ClientThemeResult(failed == 0 && locked == 0, 0, 0, restored, locked, failed, note));
        }
        catch (Exception ex)
        {
            return Finish(new ClientThemeResult(false, 0, 0, 0, 0, 1, "Restore failed (" + reason + "): " + ex.Message));
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    /// <summary>
    /// v1.7: strips COLR/CPAL from every BuilderIcons font the manifest does not track (and no
    /// mod owns). Returns how many were stripped; locked counts the ones Roblox held open.
    /// </summary>
    /// <summary>v1.7: the stale design for the last full pass (ClientThemeHealing.None when there is none).</summary>
    private int _staleDesign = ClientThemeHealing.None;

    /// <summary>The note text for the last pass's stale-theme healing (empty when nothing was stale).</summary>
    public string LastHealNote => _staleDesign >= 0 ? "a stuck " + ClientThemeHealing.DesignName(_staleDesign) + " tint was neutralized first" : string.Empty;

    /// <summary>
    /// v1.7: which design (if any) is stuck on this Roblox version, judged from every UI PNG as it
    /// would be restored (the verified backup of a tracked file, the live file otherwise).
    /// </summary>
    private int DetectStaleDesign(string versionFolder, string backupFolder, ModManifest manifest)
    {
        var sources = new List<Func<byte[]?>>();
        foreach ((string rel, _) in EnumerateTargets(versionFolder))
        {
            if (!rel.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || IsOwnedByMods(rel)) continue;
            string path = manifest.Entries.ContainsKey(rel)
                ? Path.Combine(backupFolder, FilesFolderName, rel)
                : Path.Combine(versionFolder, rel);
            sources.Add(() => File.Exists(path) && new FileInfo(path).Length <= MaxImageBytes ? ReadAllBytesShared(path) : null);
        }

        return ClientThemeHealing.DetectStaleDesign(sources);
    }

    private int SweepStaleIconFonts(string versionFolder, ModManifest? manifest, out int locked)
    {
        int swept = 0;
        locked = 0;
        foreach ((string rel, _) in EnumerateTargets(versionFolder))
        {
            if (!IsFont(rel) || (manifest != null && manifest.Entries.ContainsKey(rel)) || IsOwnedByMods(rel)) continue;
            string path = Path.Combine(versionFolder, rel);
            try
            {
                byte[] bytes = ReadAllBytesShared(path);
                byte[] mono = ClientThemeFormats.StripColrCpalTables(bytes);
                if (ReferenceEquals(mono, bytes)) continue;
                File.WriteAllBytes(path, mono);
                swept++;
            }
            catch (IOException ex) when (IsSharingViolation(ex))
            {
                locked++;
            }
            catch
            {
                // Unreadable: left as it is.
            }
        }

        return swept;
    }

    private enum Outcome
    {
        Done,
        Locked,
        Failed
    }

    /// <summary>
    /// v1.6: puts each recorded file back to its SHA-256 verified original, keeping the backup.
    /// Files that already hold keep[rel] are skipped. Returns how many were locked.
    /// </summary>
    private int RestoreTintedToVanilla(ModManifest manifest, string versionFolder, string backupFolder,
        IReadOnlyDictionary<string, string> keep, ref int failed, ref string? firstError)
    {
        int locked = 0;
        foreach ((string rel, ModManifestEntry entry) in manifest.Entries.ToList())
        {
            if (IsOwnedByMods(rel)) continue;
            string target = Path.Combine(versionFolder, rel);
            string backup = Path.Combine(backupFolder, FilesFolderName, rel);

            try
            {
                if (!File.Exists(backup) || !string.Equals(AssetModManager.HashFile(backup), entry.OriginalSha256, StringComparison.Ordinal))
                {
                    failed++;
                    firstError ??= "the backup of " + rel + " is missing or failed its SHA-256 check (reinstall Roblox to repair it)";
                    continue;
                }

                // v1.7: the healed vanilla form (icon fonts stripped of COLR/CPAL, stale PNG tints neutral).
                byte[] vanilla = ClientThemeHealing.HealToVanilla(rel, File.ReadAllBytes(backup), _staleDesign);
                string vanillaHash = Convert.ToHexString(SHA256.HashData(vanilla));
                string? current = File.Exists(target) ? AssetModManager.HashFile(target) : null;
                if (current != null && (string.Equals(current, vanillaHash, StringComparison.Ordinal) ||
                                        (keep.TryGetValue(rel, out string? wanted) && string.Equals(current, wanted, StringComparison.Ordinal))))
                {
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, vanilla);
                if (!string.Equals(AssetModManager.HashFile(target), vanillaHash, StringComparison.Ordinal))
                {
                    failed++;
                    firstError ??= rel + " did not verify after the vanilla reset";
                }
            }
            catch (IOException ex) when (IsSharingViolation(ex))
            {
                locked++;
            }
            catch (Exception ex)
            {
                failed++;
                firstError ??= rel + ": " + ex.Message;
            }
        }

        return locked;
    }

    /// <summary>
    /// v1.6 "Repair / Reset Theme Cache": re-verifies every backup against its SHA-256, resets each
    /// tinted file to the verified original, forgets the cached design and file counts, then
    /// rebuilds the active color from vanilla (or leaves Roblox vanilla while sync is off).
    /// </summary>
    public ClientThemeResult RepairThemeCache()
    {
        int verified = 0, bad = 0, failed = 0, locked;
        string? firstError = null;

        if (!Monitor.TryEnter(_lock, Timeout.Infinite))
        {
            return new ClientThemeResult(false, 0, 0, 0, 0, 0, "Repair skipped: another theme operation is running.");
        }

        try
        {
            if (!TryLocate(out string versionHash, out string versionFolder))
            {
                return Finish(new ClientThemeResult(false, 0, 0, 0, 0, 0, "Repair: no Roblox version folder was found."));
            }

            string backupFolder = Path.Combine(BackupRoot, versionHash);
            string manifestPath = ManifestPath(versionHash);
            ModManifest manifest = LoadManifest(manifestPath, versionHash);

            foreach ((string rel, ModManifestEntry entry) in manifest.Entries)
            {
                string backup = Path.Combine(backupFolder, FilesFolderName, rel);
                if (File.Exists(backup) && string.Equals(AssetModManager.HashFile(backup), entry.OriginalSha256, StringComparison.Ordinal)) verified++;
                else bad++;
            }

            _staleDesign = DetectStaleDesign(versionFolder, backupFolder, manifest); // v1.7
            locked = RestoreTintedToVanilla(manifest, versionFolder, backupFolder, new Dictionary<string, string>(), ref failed, ref firstError);

            manifest.AppliedSignature = null; // forces a full rebuild
            manifest.UpdatedUtc = DateTime.UtcNow;
            if (manifest.Entries.Count > 0) SaveManifest(manifestPath, manifest);
            lock (_countCacheLock) _targetCountCache = null;
        }
        catch (Exception ex)
        {
            return Finish(new ClientThemeResult(false, 0, 0, 0, 0, 1, "Repair failed: " + ex.Message));
        }
        finally
        {
            Monitor.Exit(_lock);
        }

        string head = "Theme cache repaired: " + verified + " backup(s) SHA-256 verified" +
                      (bad > 0 ? ", " + bad + " bad (reinstall Roblox to repair them)" : string.Empty) +
                      (locked > 0 ? ", " + locked + " in use" : string.Empty) + ". ";
        if (locked > 0 || failed > 0)
        {
            return Finish(new ClientThemeResult(false, 0, 0, 0, locked, failed + bad, head + (firstError ?? "Close Roblox and try again.")));
        }

        ClientThemeResult rebuilt = Enabled
            ? ApplyCore("repair / reset theme cache", Timeout.Infinite, force: true, verifyHashes: true)
            : RestoreCore("repair / reset theme cache (sync off)", Timeout.Infinite);
        return rebuilt with { Success = rebuilt.Success && bad == 0, Failed = rebuilt.Failed + bad, Note = head + rebuilt.Note };
    }

    private Outcome RestoreEntry(string rel, ModManifestEntry entry, string versionFolder, string backupFolder, out string? error)
    {
        error = null;
        string target = Path.Combine(versionFolder, rel);
        string backup = Path.Combine(backupFolder, FilesFolderName, rel);

        try
        {
            if (!File.Exists(backup))
            {
                error = "the backup of " + rel + " is missing (reinstall Roblox to repair it)";
                return Outcome.Failed;
            }

            if (!string.Equals(AssetModManager.HashFile(backup), entry.OriginalSha256, StringComparison.Ordinal))
            {
                error = "the backup of " + rel + " failed its SHA-256 check and was not used";
                return Outcome.Failed;
            }

            // v1.7: what goes back is the healed form (no COLR/CPAL in icon fonts, no stale tint in PNGs).
            byte[] vanilla = ClientThemeHealing.HealToVanilla(rel, File.ReadAllBytes(backup), _staleDesign);
            string vanillaHash = Convert.ToHexString(SHA256.HashData(vanilla));
            if (!File.Exists(target) || !string.Equals(AssetModManager.HashFile(target), vanillaHash, StringComparison.Ordinal))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, vanilla);

                if (!string.Equals(AssetModManager.HashFile(target), vanillaHash, StringComparison.Ordinal))
                {
                    error = rel + " did not verify after restore";
                    return Outcome.Failed;
                }
            }

            TryDeleteFile(backup);
            return Outcome.Done;
        }
        catch (IOException ex) when (IsSharingViolation(ex))
        {
            return Outcome.Locked;
        }
        catch (Exception ex)
        {
            error = rel + ": " + ex.Message;
            return Outcome.Failed;
        }
    }

    private bool TryBackup(string target, string backup, out ModManifestEntry? entry, out string? error)
    {
        entry = null;
        error = null;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);

            // v1.7: the backup is the vanilla form of the file: an icon font loses any old color
            // table and a PNG carrying a stale design tint goes back to neutral, so a file captured
            // while tinted (older version, adopted backup) can never be restored as "vanilla" teal.
            byte[] live = ReadAllBytesShared(target);
            byte[] vanilla = ClientThemeHealing.HealToVanilla(target, live, _staleDesign);
            string originalHash = Convert.ToHexString(SHA256.HashData(vanilla));
            string temp = backup + ".tmp";
            File.WriteAllBytes(temp, vanilla);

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
                OriginalLength = vanilla.Length,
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

    // =====================================================================
    // Tint (LockBits; size, pixel format and alpha preserved)
    // =====================================================================

    public readonly struct TintColors
    {
        public TintColors(Color primary, Color highlight)
        {
            PrimaryR = primary.R; PrimaryG = primary.G; PrimaryB = primary.B;
            HighlightR = highlight.R; HighlightG = highlight.G; HighlightB = highlight.B;
            PrimaryLum = Math.Max(1f, Lum(primary.R, primary.G, primary.B));
            HighlightLum = Lum(highlight.R, highlight.G, highlight.B);
        }

        public readonly float PrimaryR, PrimaryG, PrimaryB, HighlightR, HighlightG, HighlightB, PrimaryLum, HighlightLum;
    }

    private static float Lum(float r, float g, float b) => r * 0.299f + g * 0.587f + b * 0.114f;

    /// <summary>
    /// v1.2: the recolored bytes of one vanilla asset, by format, or null to leave it vanilla.
    /// - .png: the LockBits pixel tint.
    /// - .dds / .tex (plain DDS; a .tex that is really a PNG is tinted as one): the block tint.
    /// - BuilderIcons .ttf / .otf: one COLR color for every icon glyph. Pure white icons become the
    ///   bright highlight (exactly what the pixel tint makes of white), the Filled face (selected
    ///   states) the rich primary, so on and off states still read apart.
    /// </summary>
    public static byte[]? TransformAsset(string rel, byte[] bytes, TintColors tint, Color primary, Color highlight,
        int staleDesign = ClientThemeHealing.None)
    {
        if (IsFont(rel))
        {
            // v1.7: ColorizeFont strips any old COLR/CPAL first, so the new color always replaces it.
            bool filled = Path.GetFileNameWithoutExtension(rel).Contains("Filled", StringComparison.OrdinalIgnoreCase);
            return ClientThemeFormats.ColorizeFont(bytes, filled ? primary : highlight);
        }

        if (DdsCodec.IsDds(bytes)) return ClientThemeFormats.TintDds(bytes, tint);
        if (DdsCodec.IsPng(bytes))
        {
            // v1.7: a stale single-design tint (e.g. Teal) goes back to neutral first.
            byte[] neutral = ClientThemeHealing.NeutralizeStaleTint(bytes, staleDesign) ?? bytes;
            byte[]? tinted = TintPng(neutral, tint) ?? (ReferenceEquals(neutral, bytes) ? null : neutral);

            // v1.9: Roblox's cursor loader expects the exact vanilla size in 32bppArgb PNG.
            if (tinted != null && CursorTexture.IsCursorRel(rel))
            {
                Size? size = CursorTexture.TryReadSize(bytes);
                tinted = CursorTexture.NormalizePng(tinted, size);
            }

            return tinted;
        }

        return null;
    }

    /// <summary>
    /// The tinted PNG, or null when the image has no bright white or Roblox-blue pixels. The
    /// result has the same width, height, pixel format and alpha channel as the source.
    /// </summary>
    public static byte[]? TintPng(byte[] png, TintColors tint)
    {
        using var input = new MemoryStream(png);
        using var bitmap = new Bitmap(input);
        PixelFormat format = bitmap.PixelFormat;
        bool changed;

        if ((format & PixelFormat.Indexed) != 0)
        {
            // Palette images: tint the palette, so the bit depth and every index stay the same.
            ColorPalette palette = bitmap.Palette;
            changed = false;
            for (int i = 0; i < palette.Entries.Length; i++)
            {
                Color c = palette.Entries[i];
                byte r = c.R, g = c.G, b = c.B;
                if (c.A > 0 && TintPixel(ref r, ref g, ref b, tint))
                {
                    palette.Entries[i] = Color.FromArgb(c.A, r, g, b);
                    changed = true;
                }
            }

            if (changed) bitmap.Palette = palette;
        }
        else if (format == PixelFormat.Format24bppRgb)
        {
            changed = TintLocked(bitmap, PixelFormat.Format24bppRgb, 3, tint);
        }
        else
        {
            changed = TintLocked(bitmap, PixelFormat.Format32bppArgb, 4, tint);
        }

        if (!changed) return null;

        using var output = new MemoryStream();
        bitmap.Save(output, ImageFormat.Png);
        return output.ToArray();
    }

    private static bool TintLocked(Bitmap bitmap, PixelFormat lockFormat, int bytesPerPixel, TintColors tint)
    {
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadWrite, lockFormat);

        try
        {
            if (data.Stride <= 0) return false; // bottom-up layouts are left alone

            int length = data.Stride * bitmap.Height;
            var buffer = new byte[length];
            Marshal.Copy(data.Scan0, buffer, 0, length);
            bool changed = false;

            for (int y = 0; y < bitmap.Height; y++)
            {
                int row = y * data.Stride;
                for (int x = 0; x < bitmap.Width; x++)
                {
                    int i = row + x * bytesPerPixel;
                    if (bytesPerPixel == 4 && buffer[i + 3] == 0) continue; // fully transparent

                    byte b = buffer[i], g = buffer[i + 1], r = buffer[i + 2];
                    if (!TintPixel(ref r, ref g, ref b, tint)) continue;

                    buffer[i] = b;
                    buffer[i + 1] = g;
                    buffer[i + 2] = r;
                    changed = true;
                }
            }

            if (changed) Marshal.Copy(buffer, 0, data.Scan0, length);
            return changed;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    /// <summary>
    /// v1.1 high-visibility mapping. Three kinds of pixel move to the color design; everything
    /// else (dark pixels with luminance &lt; 40, reds, greens, skin tones ...) stays exactly as it is,
    /// and alpha is never changed by this method:
    /// - White (R, G, B &gt; 180, low saturation): primary to highlight by brightness, so pure
    ///   white becomes the bright highlight (#FCD34D for Gold) and off-white the rich primary.
    /// - Light-gray UI chrome (neutral 140..210): a deeper shade of the primary, so outlines and
    ///   disabled states read as gold too instead of staying gray.
    /// - Roblox blue (B &gt; R + 20 and B &gt;= G): the primary at the pixel's brightness (darker
    ///   blue = deeper primary), so shading and edges stay sharp.
    /// </summary>
    public static bool TintPixel(ref byte r, ref byte g, ref byte b, in TintColors t)
    {
        float lum = Lum(r, g, b);
        if (lum < 40f) return false;

        int max = Math.Max(r, Math.Max(g, b));
        int min = Math.Min(r, Math.Min(g, b));
        int spread = max - min;

        bool white = r > 180 && g > 180 && b > 180 && spread < 40;
        bool gray = !white && spread < 26 && lum >= 140f && lum <= 210f;
        bool blue = !white && !gray && b > r + 20 && b >= g;
        if (!white && !gray && !blue) return false;

        float nr, ng, nb;
        if (white)
        {
            // 180..255 maps onto primary..highlight (pure white = the bright highlight).
            float k = 0.20f + 0.80f * Math.Clamp((lum - 180f) / 75f, 0f, 1f);
            nr = t.PrimaryR + (t.HighlightR - t.PrimaryR) * k;
            ng = t.PrimaryG + (t.HighlightG - t.PrimaryG) * k;
            nb = t.PrimaryB + (t.HighlightB - t.PrimaryB) * k;
        }
        else if (gray)
        {
            // 140..210 maps onto 62%..92% of the primary: clearly tinted, still darker than white.
            float s = 0.62f + 0.30f * Math.Clamp((lum - 140f) / 70f, 0f, 1f);
            nr = t.PrimaryR * s;
            ng = t.PrimaryG * s;
            nb = t.PrimaryB * s;
        }
        else if (lum <= t.PrimaryLum)
        {
            // Blues darker than the primary: the primary scaled to their brightness, with a floor
            // so mid blues still read as the design color rather than a muddy brown.
            float s = Math.Max(0.55f, lum / t.PrimaryLum);
            nr = t.PrimaryR * s;
            ng = t.PrimaryG * s;
            nb = t.PrimaryB * s;
        }
        else
        {
            float span = t.HighlightLum - t.PrimaryLum;
            float k = span <= 1f ? 1f : Math.Clamp((lum - t.PrimaryLum) / span, 0f, 1f);
            nr = t.PrimaryR + (t.HighlightR - t.PrimaryR) * k;
            ng = t.PrimaryG + (t.HighlightG - t.PrimaryG) * k;
            nb = t.PrimaryB + (t.HighlightB - t.PrimaryB) * k;
        }

        byte or = (byte)Math.Clamp((int)Math.Round(nr), 0, 255);
        byte og = (byte)Math.Clamp((int)Math.Round(ng), 0, 255);
        byte ob = (byte)Math.Clamp((int)Math.Round(nb), 0, 255);
        if (or == r && og == g && ob == b) return false;

        r = or;
        g = og;
        b = ob;
        return true;
    }

    // =====================================================================
    // Foreign tint (v1.1)
    // =====================================================================

    /// <summary>The sentinel: Roblox's Tilt logo is white/gray in every vanilla install.</summary>
    public const string SentinelFile = @"content\textures\loading\robloxTilt.png";

    /// <summary>Short enough for one status line; ForeignTintDetail is the tooltip.</summary>
    public const string ForeignTintNote = "Tinted by another YTZStrap copy: restore it there (or reinstall Roblox).";

    public const string ForeignTintDetail =
        "Roblox's UI is already tinted by another copy of YTZStrap (or another mod), and its originals are not in this copy's backups. " +
        "Use that copy's \"Restore Vanilla Roblox UI\" (or reinstall Roblox), then apply here. Nothing was changed.";

    /// <summary>
    /// True when the sentinel is not in this copy's manifest but is clearly colored (vanilla is
    /// white/gray): another copy, or another tool, tinted this version folder. Read only.
    /// </summary>
    private bool LooksForeignTinted(string versionFolder, ModManifest? manifest)
    {
        try
        {
            if (manifest != null && manifest.Entries.ContainsKey(SentinelFile)) return false;
            if (IsOwnedByMods(SentinelFile)) return false; // the user's own logo mod
            if (File.Exists(Path.Combine(BackupRoot, Path.GetFileName(versionFolder), OrphanResetFileName))) return false; // v1.2: the user chose Reset
            string path = Path.Combine(versionFolder, SentinelFile);
            if (!File.Exists(path)) return false;

            using var stream = new MemoryStream(ReadAllBytesShared(path));
            using var bitmap = new Bitmap(stream);
            int opaque = 0, colored = 0;
            int step = Math.Max(1, Math.Min(bitmap.Width, bitmap.Height) / 64);
            for (int y = 0; y < bitmap.Height; y += step)
            {
                for (int x = 0; x < bitmap.Width; x += step)
                {
                    Color c = bitmap.GetPixel(x, y);
                    if (c.A < 128) continue;
                    opaque++;
                    int max = Math.Max(c.R, Math.Max(c.G, c.B));
                    int min = Math.Min(c.R, Math.Min(c.G, c.B));
                    if (max - min > 60) colored++;
                }
            }

            return opaque > 20 && colored * 100 / opaque >= 30;
        }
        catch
        {
            return false;
        }
    }

    // =====================================================================
    // Orphaned backups (v1.2)
    // =====================================================================

    /// <summary>Written by ResetOrphanedTint: the user accepted the current files as the baseline.</summary>
    public const string OrphanResetFileName = "orphan_reset.json";

    /// <summary>
    /// Read only: other YTZStrap copies' client_theme backups for the active Roblox version (the
    /// originals an older copy saved before it tinted). Looks in the folders a copy usually lives
    /// in (Desktop, OneDrive Desktop, Downloads, Documents, and around this copy), a few levels
    /// deep, plus extraRoot when given. Best match first.
    /// </summary>
    public List<ClientThemeOrphan> FindOrphanedBackups(string? extraRoot = null)
    {
        var found = new List<ClientThemeOrphan>();

        try
        {
            if (!TryLocate(out string hash, out _)) return found;

            string own = Path.GetFullPath(Path.Combine(BackupRoot, hash)).TrimEnd('\\');
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string? oneDrive = Environment.GetEnvironmentVariable("OneDrive");
            string app = AppContext.BaseDirectory.TrimEnd('\\');

            var roots = new List<(string Path, int Depth)>();
            if (!string.IsNullOrWhiteSpace(extraRoot)) roots.Add((extraRoot, 4));
            roots.Add((Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), 4));
            if (!string.IsNullOrWhiteSpace(oneDrive)) roots.Add((Path.Combine(oneDrive, "Desktop"), 4));
            roots.Add((Path.Combine(profile, "Desktop"), 4));
            roots.Add((Path.Combine(profile, "Downloads"), 3));
            roots.Add((Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), 3));
            if (Path.GetDirectoryName(app) is { } parent)
            {
                roots.Add((parent, 3));
                if (Path.GetDirectoryName(parent) is { } grandParent) roots.Add((grandParent, 3));
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int budget = 30000; // directories; keeps the search to a second or two

            foreach ((string root, int depth) in roots)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;

                var queue = new Queue<(string Dir, int Depth)>();
                queue.Enqueue((Path.GetFullPath(root), 0));

                while (queue.Count > 0 && budget-- > 0)
                {
                    (string dir, int level) = queue.Dequeue();
                    if (!visited.Add(dir)) continue;

                    string name = Path.GetFileName(dir);
                    if (name.Equals("StrapData", StringComparison.OrdinalIgnoreCase))
                    {
                        string candidate = Path.Combine(dir, AssetModManager.BackupFolderName, BackupSubFolder, hash);
                        string manifestPath = Path.Combine(candidate, AssetModManager.ManifestFileName);
                        if (File.Exists(manifestPath) && !string.Equals(Path.GetFullPath(candidate).TrimEnd('\\'), own, StringComparison.OrdinalIgnoreCase) &&
                            seen.Add(candidate))
                        {
                            ModManifest manifest = LoadManifest(manifestPath, hash);
                            int present = manifest.Entries.Count(e => File.Exists(Path.Combine(candidate, FilesFolderName, e.Key)));
                            if (manifest.Entries.Count > 0)
                            {
                                found.Add(new ClientThemeOrphan(candidate, Path.GetDirectoryName(dir) ?? dir, manifest.Entries.Count, present, manifest.UpdatedUtc));
                            }
                        }

                        continue; // nothing else of interest inside StrapData
                    }

                    if (level >= depth) continue;
                    if (name.StartsWith('.') || name is "node_modules" or "obj" or "Roblox" or "Packages") continue;

                    try
                    {
                        foreach (string sub in Directory.EnumerateDirectories(dir))
                        {
                            try
                            {
                                if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                            }
                            catch
                            {
                                continue;
                            }

                            queue.Enqueue((sub, level + 1));
                        }
                    }
                    catch
                    {
                        // Unreadable folder.
                    }
                }
            }
        }
        catch
        {
            // Best effort: an empty list just means nothing was found.
        }

        return found.OrderByDescending(o => o.Present).ThenByDescending(o => o.UpdatedUtc).ToList();
    }

    /// <summary>
    /// Adopts another copy's verified originals: every backup whose SHA-256 matches its manifest
    /// is copied (and verified again) into this copy's backups, so Restore Vanilla and re-tinting
    /// work here. The other copy's files are left where they are. Files that are already vanilla
    /// on disk, or that this copy already backs up, are skipped. Never touches the Roblox folder.
    /// </summary>
    public ClientThemeResult AdoptOrphanedBackup(string orphanFolder)
    {
        if (!Monitor.TryEnter(_lock, 20000))
        {
            return new ClientThemeResult(false, 0, 0, 0, 0, 0, "Adopt skipped: another theme operation is running.");
        }

        try
        {
            if (!TryLocate(out string versionHash, out string versionFolder))
            {
                return Finish(new ClientThemeResult(false, 0, 0, 0, 0, 0, "Client theme: no Roblox version folder was found."));
            }

            string theirManifestPath = Path.Combine(orphanFolder, AssetModManager.ManifestFileName);
            if (!File.Exists(theirManifestPath))
            {
                return Finish(new ClientThemeResult(false, 0, 0, 0, 0, 1, "No client_theme backup was found in " + orphanFolder + "."));
            }

            ModManifest theirs = LoadManifest(theirManifestPath, versionHash);
            if (!string.IsNullOrEmpty(theirs.VersionHash) && !string.Equals(theirs.VersionHash, versionHash, StringComparison.OrdinalIgnoreCase))
            {
                return Finish(new ClientThemeResult(false, 0, 0, 0, 0, 1,
                    "That backup is for Roblox " + theirs.VersionHash + ", not the installed " + versionHash + "."));
            }

            string backupFolder = Path.Combine(BackupRoot, versionHash);
            string manifestPath = ManifestPath(versionHash);
            ModManifest ours = LoadManifest(manifestPath, versionHash);

            int adopted = 0, alreadyVanilla = 0, skipped = 0, bad = 0;
            string? firstError = null;

            foreach ((string rel, ModManifestEntry entry) in theirs.Entries)
            {
                if (ours.Entries.ContainsKey(rel) || string.IsNullOrEmpty(entry.OriginalSha256) || rel.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(rel))
                {
                    skipped++;
                    continue;
                }

                string source = Path.Combine(orphanFolder, FilesFolderName, rel);
                string target = Path.Combine(versionFolder, rel);

                try
                {
                    if (!File.Exists(source) || !string.Equals(AssetModManager.HashFile(source), entry.OriginalSha256, StringComparison.Ordinal))
                    {
                        bad++;
                        firstError ??= "the old backup of " + rel + " is missing or failed its SHA-256 check";
                        continue;
                    }

                    if (File.Exists(target) && string.Equals(AssetModManager.HashFile(target), entry.OriginalSha256, StringComparison.Ordinal))
                    {
                        alreadyVanilla++;
                        continue;
                    }

                    string backup = Path.Combine(backupFolder, FilesFolderName, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    string temp = backup + ".tmp";
                    File.Copy(source, temp, overwrite: true);
                    if (!string.Equals(AssetModManager.HashFile(temp), entry.OriginalSha256, StringComparison.Ordinal))
                    {
                        TryDeleteFile(temp);
                        bad++;
                        firstError ??= "the copy of " + rel + " did not verify";
                        continue;
                    }

                    File.Move(temp, backup, overwrite: true);
                    var info = new FileInfo(target);
                    ours.Entries[rel] = new ModManifestEntry
                    {
                        OriginalExisted = true,
                        OriginalSha256 = entry.OriginalSha256,
                        OriginalLength = entry.OriginalLength,
                        AppliedSha256 = info.Exists ? AssetModManager.HashFile(target) : null,
                        AppliedLength = info.Exists ? info.Length : 0,
                        BackedUpUtc = entry.BackedUpUtc
                    };
                    adopted++;
                }
                catch (Exception ex)
                {
                    bad++;
                    firstError ??= rel + ": " + ex.Message;
                }
            }

            if (adopted > 0)
            {
                ours.VersionHash = versionHash;
                if (ours.AppliedProfile == "Vanilla") ours.AppliedProfile = theirs.AppliedProfile;
                ours.AppliedSignature = null; // the next pass re-tints everything from the adopted originals
                ours.UpdatedUtc = DateTime.UtcNow;
                SaveManifest(manifestPath, ours);
                TryDeleteFile(Path.Combine(backupFolder, OrphanResetFileName));
            }

            string note = "Adopted " + adopted + " verified original(s) from " + orphanFolder +
                          (alreadyVanilla > 0 ? "; " + alreadyVanilla + " already vanilla" : string.Empty) +
                          (skipped > 0 ? "; " + skipped + " skipped" : string.Empty) +
                          (bad > 0 ? "; " + bad + " could not be verified (" + firstError + ")" : string.Empty) +
                          ". Restore Vanilla now works from this copy.";
            return Finish(new ClientThemeResult(adopted > 0 || alreadyVanilla > 0, 0, 0, 0, 0, bad, note));
        }
        catch (Exception ex)
        {
            return Finish(new ClientThemeResult(false, 0, 0, 0, 0, 1, "Adopt failed: " + ex.Message));
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    /// <summary>
    /// Last resort when no originals exist anywhere: accept Roblox's current (already tinted) files
    /// as this copy's baseline. Nothing in the Roblox folder changes now; the next tint backs the
    /// current files up as they are, so Restore Vanilla can only return to them. Reinstalling
    /// Roblox is the only way back to true vanilla afterwards (said plainly in the UI).
    /// </summary>
    public ClientThemeResult ResetOrphanedTint()
    {
        try
        {
            if (!TryLocate(out string versionHash, out string versionFolder))
            {
                return Finish(new ClientThemeResult(false, 0, 0, 0, 0, 0, "Client theme: no Roblox version folder was found."));
            }

            string folder = Path.Combine(BackupRoot, versionHash);
            Directory.CreateDirectory(folder);
            string sentinel = Path.Combine(versionFolder, SentinelFile);
            var marker = new
            {
                VersionHash = versionHash,
                AcceptedUtc = DateTime.UtcNow,
                SentinelSha256 = File.Exists(sentinel) ? AssetModManager.HashFile(sentinel) : null,
                Note = "The user accepted Roblox's already tinted files as the baseline (no originals were found). Reinstall Roblox for true vanilla."
            };
            File.WriteAllText(Path.Combine(folder, OrphanResetFileName), JsonSerializer.Serialize(marker, JsonOptions), new UTF8Encoding(false));
            return Finish(new ClientThemeResult(true, 0, 0, 0, 0, 0,
                "Reset: this copy now starts from Roblox's current files. Restore Vanilla can only return to them; reinstall Roblox for true vanilla."));
        }
        catch (Exception ex)
        {
            return Finish(new ClientThemeResult(false, 0, 0, 0, 0, 1, "Reset failed: " + ex.Message));
        }
    }

    // =====================================================================
    // Preview (read only: the vanilla images are tinted in memory)
    // =====================================================================

    /// <summary>The Roblox Tilt logo and TopBar icons shown in the Before → After preview.</summary>
    public static readonly string[] PreviewFiles =
    {
        @"content\textures\loading\robloxTilt.png",
        @"content\textures\ui\TopBar\leaderboardOff.png",
        @"content\textures\ui\TopBar\chatOff.png",
        @"content\textures\ui\TopBar\inventoryOff.png",
        @"content\textures\ui\TopBar\moreOff.png"
    };

    /// <summary>
    /// The vanilla bytes of the preview images (from the verified backup when a file is tinted,
    /// else the live file). Read only; missing files are skipped. Never throws.
    /// </summary>
    public List<(string Name, byte[] Png)> ReadPreviewSources()
    {
        var list = new List<(string, byte[])>();

        try
        {
            if (!TryLocate(out string hash, out string versionFolder)) return list;
            ModManifest manifest = LoadManifest(ManifestPath(hash), hash);
            string backupFolder = Path.Combine(BackupRoot, hash);

            foreach (string rel in PreviewFiles)
            {
                try
                {
                    string source = manifest.Entries.ContainsKey(rel)
                        ? Path.Combine(backupFolder, FilesFolderName, rel)
                        : Path.Combine(versionFolder, rel);
                    var info = new FileInfo(source);
                    if (!info.Exists || info.Length == 0 || info.Length > MaxImageBytes) continue;
                    list.Add((Path.GetFileNameWithoutExtension(rel), ReadAllBytesShared(source)));
                }
                catch
                {
                    // Skip this one.
                }
            }
        }
        catch
        {
            // No preview sources: the UI draws its own sample.
        }

        return list;
    }

    /// <summary>A copy of the image tinted in memory (the original when nothing changes).</summary>
    public static Bitmap TintPreview(byte[] png, Color primary, Color highlight)
    {
        byte[]? tinted = null;
        try
        {
            tinted = TintPng(png, new TintColors(primary, highlight));
        }
        catch
        {
            // Untintable: shown as is.
        }

        using var stream = new MemoryStream(tinted ?? png);
        using var decoded = new Bitmap(stream);
        return new Bitmap(decoded); // detached from the stream
    }

    /// <summary>Decodes a vanilla preview image (detached from its bytes).</summary>
    public static Bitmap DecodePreview(byte[] png)
    {
        using var stream = new MemoryStream(png);
        using var decoded = new Bitmap(stream);
        return new Bitmap(decoded);
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private static ModManifest LoadManifest(string path, string versionHash)
    {
        try
        {
            if (File.Exists(path))
            {
                ModManifest? manifest = JsonSerializer.Deserialize<ModManifest>(File.ReadAllText(path, Encoding.UTF8), JsonOptions);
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

        return new ModManifest { VersionHash = versionHash, AppliedProfile = "Vanilla" };
    }

    private static void SaveManifest(string path, ModManifest manifest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(manifest, JsonOptions), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Removes client_theme\&lt;hash&gt; folders whose Roblox version is gone.</summary>
    private void PruneStaleBackups(string currentHash)
    {
        try
        {
            if (!Directory.Exists(BackupRoot)) return;
            foreach (string folder in Directory.GetDirectories(BackupRoot))
            {
                string hash = Path.GetFileName(folder);
                if (string.Equals(hash, currentHash, StringComparison.OrdinalIgnoreCase)) continue;
                if (IsolatedClientManager.VersionFolderExists(hash)) continue; // v1.9: stock or isolated
                Directory.Delete(folder, recursive: true);
            }
        }
        catch
        {
            // Best effort.
        }
    }

    private ClientThemeResult Finish(ClientThemeResult result)
    {
        LastNote = result.Note;
        return result;
    }

    private static byte[] ReadAllBytesShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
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

    private static void TryDeleteEmptyTree(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (string dir in Directory.GetDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
            {
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }

            if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch
        {
            // Ignore.
        }
    }
}
