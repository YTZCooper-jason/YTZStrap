// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RobloxAccountManager;

/// <summary>v1.6: manifest.json of a .ytzpack.</summary>
public sealed class YtzPackManifest
{
    public string Format { get; set; } = YtzPackManager.FormatId;
    public int FormatVersion { get; set; } = 1;
    public string CreatedWith { get; set; } = YtzPackManager.Stamp;
    public string AppVersion { get; set; } = AppBrand.Version;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string Name { get; set; } = "My YTZStrap Setup";

    /// <summary>"#RRGGBB" accent, and its theme name.</summary>
    public string? AccentColor { get; set; }
    public string? AccentTheme { get; set; }

    /// <summary>A built-in sky preset, or the name of the custom sky whose six faces are in skybox/.</summary>
    public string? Skybox { get; set; }
    public bool SkyboxIsCustom { get; set; }

    /// <summary>A built-in loading screen preset, or "Custom Image" (loading/custom_background.png).</summary>
    public string? LoadingScreen { get; set; }

    public CrosshairDesign? Crosshair { get; set; }

    /// <summary>A font preset name; "Custom Font" ships font/custom_font.(ttf|otf).</summary>
    public string? Font { get; set; }

    /// <summary>The safe flag pack in flags/pack.json (allowlisted flags only).</summary>
    public string? FlagPack { get; set; }
    public int FlagCount { get; set; }

    public List<string> Contents { get; set; } = new();
}

/// <summary>What the exporter takes from the current setup (all optional).</summary>
public sealed record YtzPackSources(
    string Name,
    Color? Accent,
    string? SkyPreset,
    string? SkyFolder,
    string? LoadingPreset,
    string? LoadingImage,
    CrosshairDesign? Crosshair,
    string? FontPreset,
    string? FontFile,
    string? FlagPackName,
    JsonObject? FlagPack);

/// <summary>A validated, extracted .ytzpack ready to apply.</summary>
public sealed record YtzPackContents(YtzPackManifest Manifest, string Folder)
{
    public string? SkyFolder => Manifest.SkyboxIsCustom && Directory.Exists(Path.Combine(Folder, "skybox")) ? Path.Combine(Folder, "skybox") : null;
    public string? LoadingImage => File.Exists(Path.Combine(Folder, "loading", "custom_background.png")) ? Path.Combine(Folder, "loading", "custom_background.png") : null;
    public string? FontFile => new[] { "custom_font.ttf", "custom_font.otf" }.Select(n => Path.Combine(Folder, "font", n)).FirstOrDefault(File.Exists);
    public string? FlagFile => File.Exists(Path.Combine(Folder, "flags", "pack.json")) ? Path.Combine(Folder, "flags", "pack.json") : null;
}

/// <summary>
/// v1.6: shareable .ytzpack theme &amp; mod bundles. A .ytzpack is a ZIP archive with:
///   manifest.json                     stamped "Created with YTZStrap — Built by YTZ / Cooper_jason"
///   skybox/bk|dn|ft|lf|rt|up.(png|jpg|dds)   a custom sky (built-in skies are just named)
///   loading/custom_background.png      a custom loading screen
///   font/custom_font.(ttf|otf)         an imported font (Windows fonts are only named, never copied)
///   flags/pack.json                    the safe flag pack: allowlisted FastFlags only
/// It never contains accounts, cookies, webhooks, session history or file paths: the exporter
/// only writes the files listed above, and the manifest is checked for the Windows user name
/// and profile path before anything is written. Import accepts exactly these entries (size-limited,
/// no folders outside the pack), and every image / font / flag goes through the same validation as
/// a manual import.
/// </summary>
public static class YtzPackManager
{
    public const string FormatId = "ytzpack";
    public const string FileExtension = ".ytzpack";
    public const string Stamp = "Created with YTZStrap — Built by YTZ / Cooper_jason";
    private const long MaxPackBytes = 96L * 1024 * 1024;
    private const long MaxEntryBytes = 32L * 1024 * 1024;
    private const int MaxEntries = 16;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static readonly HashSet<string> AllowedEntries = BuildAllowedEntries();

    private static HashSet<string> BuildAllowedEntries()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "manifest.json", "loading/custom_background.png", "font/custom_font.ttf", "font/custom_font.otf", "flags/pack.json" };
        foreach (string face in SkyboxManager.Faces)
        {
            foreach (string ext in new[] { ".png", ".jpg", ".jpeg", ".dds" }) set.Add("skybox/" + face + ext);
        }

        return set;
    }

    /// <summary>Writes a .ytzpack. Returns what went in (for the status line) or throws with a reason.</summary>
    public static List<string> Export(YtzPackSources s, string targetFile)
    {
        var manifest = new YtzPackManifest { Name = Clean(s.Name, 60) ?? "My YTZStrap Setup" };
        var files = new List<(string Entry, string Source)>();

        if (s.Accent is Color accent)
        {
            manifest.AccentColor = CrosshairDesigner.ToHex(accent);
            manifest.AccentTheme = StrapPalette.AccentThemeName(accent);
            manifest.Contents.Add("Color Theme (" + manifest.AccentTheme + ")");
        }

        if (!string.IsNullOrWhiteSpace(s.SkyPreset) && !string.Equals(s.SkyPreset, SkyboxManager.VanillaPreset, StringComparison.OrdinalIgnoreCase))
        {
            manifest.Skybox = Clean(s.SkyPreset, 60);
            if (!SkyboxManager.IsBuiltIn(s.SkyPreset) && s.SkyFolder != null && Directory.Exists(s.SkyFolder))
            {
                foreach (string face in SkyboxManager.Faces)
                {
                    string? file = Directory.GetFiles(s.SkyFolder, face + ".*").FirstOrDefault(f => AllowedEntries.Contains("skybox/" + Path.GetFileName(f).ToLowerInvariant()));
                    if (file == null) throw new InvalidOperationException("The custom sky \"" + s.SkyPreset + "\" is missing its " + face + " face.");
                    files.Add(("skybox/" + Path.GetFileName(file).ToLowerInvariant(), file));
                }

                manifest.SkyboxIsCustom = true;
            }

            manifest.Contents.Add("Skybox (" + manifest.Skybox + ")");
        }

        if (!string.IsNullOrWhiteSpace(s.LoadingPreset) && !string.Equals(s.LoadingPreset, LoadingScreenManager.VanillaPreset, StringComparison.OrdinalIgnoreCase))
        {
            manifest.LoadingScreen = Clean(s.LoadingPreset, 60);
            if (string.Equals(s.LoadingPreset, LoadingScreenManager.CustomPreset, StringComparison.OrdinalIgnoreCase))
            {
                if (s.LoadingImage == null || !File.Exists(s.LoadingImage)) throw new InvalidOperationException("The custom loading screen image is missing.");
                files.Add(("loading/custom_background.png", s.LoadingImage));
            }

            manifest.Contents.Add("Loading Screen (" + manifest.LoadingScreen + ")");
        }

        if (s.Crosshair != null && s.Crosshair.Shape != CrosshairDesigner.Vanilla)
        {
            manifest.Crosshair = CrosshairDesigner.Normalize(s.Crosshair);
            manifest.Contents.Add("Crosshair (" + manifest.Crosshair.Shape + ")");
        }

        if (!string.IsNullOrWhiteSpace(s.FontPreset) && s.FontPreset != FontModManager.VanillaPreset)
        {
            manifest.Font = s.FontPreset;
            if (s.FontPreset == FontModManager.CustomPreset)
            {
                if (s.FontFile == null || !File.Exists(s.FontFile)) throw new InvalidOperationException("The imported font is missing.");
                files.Add(("font/custom_font" + Path.GetExtension(s.FontFile).ToLowerInvariant(), s.FontFile));
            }

            manifest.Contents.Add("Font (" + manifest.Font + ")");
        }

        byte[]? flagBytes = null;
        if (s.FlagPack != null && s.FlagPackName != null)
        {
            JsonObject safe = SafeFlags(s.FlagPack, out _);
            if (safe.Count > 0)
            {
                manifest.FlagPack = Clean(s.FlagPackName, FlagPackManager.MaxNameLength);
                manifest.FlagCount = safe.Count;
                flagBytes = Encoding.UTF8.GetBytes(safe.ToJsonString(JsonOptions));
                manifest.Contents.Add("Safe Flag Pack (" + manifest.FlagPack + ", " + safe.Count + " allowlisted flags)");
            }
        }

        if (manifest.Contents.Count == 0) throw new InvalidOperationException("Nothing to export: everything is vanilla.");

        byte[] manifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifest, JsonOptions));
        AssertNoPersonalData(Encoding.UTF8.GetString(manifestBytes));
        if (flagBytes != null) AssertNoPersonalData(Encoding.UTF8.GetString(flagBytes));

        string temp = targetFile + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            Write(zip, "manifest.json", manifestBytes);
            foreach ((string entry, string source) in files) Write(zip, entry, File.ReadAllBytes(source));
            if (flagBytes != null) Write(zip, "flags/pack.json", flagBytes);
        }

        File.Move(temp, targetFile, overwrite: true);
        return manifest.Contents;
    }

    /// <summary>Opens and validates a .ytzpack into a new empty folder under tempRoot.</summary>
    public static YtzPackContents Open(string packFile, string tempRoot)
    {
        var info = new FileInfo(packFile);
        if (!info.Exists || info.Length == 0 || info.Length > MaxPackBytes) throw new InvalidDataException("Pick a .ytzpack file of at most " + MaxPackBytes / (1024 * 1024) + " MB.");

        string folder = Path.Combine(tempRoot, "ytzpack-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(folder);

        using (ZipArchive zip = ZipFile.OpenRead(packFile))
        {
            if (zip.Entries.Count > MaxEntries * 2) throw new InvalidDataException("This file has too many entries to be a .ytzpack.");
            int kept = 0;
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string name = entry.FullName.Replace('\\', '/');
                if (name.EndsWith('/')) continue; // folder entries
                if (!AllowedEntries.Contains(name)) throw new InvalidDataException("Unexpected file in the pack: " + name + ". Only themes, skies, loading screens, crosshairs, fonts and safe flag packs are allowed.");
                if (entry.Length > MaxEntryBytes) throw new InvalidDataException(name + " is larger than 32 MB.");
                if (++kept > MaxEntries) throw new InvalidDataException("This file has too many entries to be a .ytzpack.");

                string target = Path.GetFullPath(Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Bad entry name: " + name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);

                using Stream input = entry.Open();
                using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
                CopyLimited(input, output, MaxEntryBytes);
            }
        }

        string manifestPath = Path.Combine(folder, "manifest.json");
        if (!File.Exists(manifestPath)) throw new InvalidDataException("This is not a .ytzpack (no manifest.json).");
        YtzPackManifest manifest = JsonSerializer.Deserialize<YtzPackManifest>(File.ReadAllText(manifestPath), JsonOptions)
                                   ?? throw new InvalidDataException("The manifest could not be read.");
        if (!string.Equals(manifest.Format, FormatId, StringComparison.Ordinal)) throw new InvalidDataException("This is not a .ytzpack (format \"" + manifest.Format + "\").");
        if (manifest.FormatVersion > 1) throw new InvalidDataException("This pack needs a newer " + AppBrand.Name + " (pack format " + manifest.FormatVersion + ").");

        manifest.Name = Clean(manifest.Name, 60) ?? "Shared pack";
        manifest.Skybox = Clean(manifest.Skybox, 60);
        manifest.LoadingScreen = Clean(manifest.LoadingScreen, 60);
        manifest.FlagPack = Clean(manifest.FlagPack, FlagPackManager.MaxNameLength);
        if (manifest.Font != null && !FontModManager.Presets.Contains(manifest.Font)) manifest.Font = null;
        if (manifest.Crosshair != null) manifest.Crosshair = CrosshairDesigner.Normalize(manifest.Crosshair);
        return new YtzPackContents(manifest, folder);
    }

    /// <summary>Only allowlisted FastFlags (the ones Roblox honours); the rest are dropped.</summary>
    public static JsonObject SafeFlags(JsonObject flags, out int dropped)
    {
        FlagAllowlistReport report = FlagWatchdogEngine.AnalyzeAllowlist(flags.Select(p => p.Key));
        var keep = new HashSet<string>(report.Active.Select(a => a.Name), StringComparer.Ordinal);
        var safe = new JsonObject();
        dropped = 0;
        foreach (KeyValuePair<string, JsonNode?> pair in flags)
        {
            if (keep.Contains(pair.Key) && pair.Value is JsonValue) safe[pair.Key] = pair.Value.DeepClone();
            else dropped++;
        }

        return safe;
    }

    private static void Write(ZipArchive zip, string entry, byte[] data)
    {
        ZipArchiveEntry e = zip.CreateEntry(entry, CompressionLevel.Optimal);
        e.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero); // no local time stamp
        using Stream s = e.Open();
        s.Write(data, 0, data.Length);
    }

    private static void CopyLimited(Stream input, Stream output, long limit)
    {
        byte[] buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > limit) throw new InvalidDataException("An entry is larger than it claims.");
            output.Write(buffer, 0, read);
        }
    }

    /// <summary>Names only: no paths, no control characters.</summary>
    private static string? Clean(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string t = new string(text.Where(c => !char.IsControl(c) && c != '\\' && c != '/' && c != ':').ToArray()).Trim();
        if (t.Length == 0) return null;
        return t.Length > max ? t[..max] : t;
    }

    /// <summary>Refuses to write a pack whose text holds the Windows user name or profile path.</summary>
    private static void AssertNoPersonalData(string text)
    {
        string user = Environment.UserName;
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if ((user.Length >= 3 && text.Contains(user, StringComparison.OrdinalIgnoreCase)) ||
            (profile.Length > 3 && text.Contains(profile, StringComparison.OrdinalIgnoreCase)) ||
            text.Contains(profile.Replace("\\", "\\\\"), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The pack would contain your Windows user name or a personal folder path; rename the sky / flag pack / pack name and try again.");
        }
    }
}
