// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Drawing.Text;
using System.Text;

namespace RobloxAccountManager;

/// <summary>
/// v1.6: Custom In-Game Font Swapper. Replaces Roblox's UI font files in
/// content\fonts\ of the active version (BuilderSans*, Gotham*, SourceSans*), never anything named
/// BuilderIcons* (the icon font the Gold TopBar tint relies on), with a Windows font or an imported
/// .ttf/.otf. Each weight keeps its weight: BuilderSans-Bold.otf gets the preset's bold file,
/// SourceSansPro-Light.ttf its light file, and so on (falling back to regular).
///
/// The choice lives in StrapData\Fonts\selected.txt; an imported font is copied to
/// StrapData\Fonts\custom_font.(ttf|otf). Backups go to StrapData\ModsBackup\fonts\ (see
/// DiskSwapManager). Windows fonts are only copied on this PC; .ytzpack files carry the preset
/// name, never a Windows font file.
/// </summary>
public sealed class FontModManager : DiskSwapManager
{
    public const string VanillaPreset = "Default Roblox";
    public const string SegoePreset = "Segoe UI Clean";
    public const string ConsolasPreset = "Consolas / Monospace";
    public const string CalibriPreset = "Calibri Modern";
    public const string ArialRoundedPreset = "Arial Rounded";
    public const string CustomPreset = "Custom Font";
    public const string BackupSub = "fonts";
    public const string FolderName = "Fonts";
    private const string SelectionFileName = "selected.txt";
    private const long MaxImportBytes = 30L * 1024 * 1024;

    public static readonly IReadOnlyList<string> Presets = new[]
    {
        VanillaPreset, SegoePreset, ConsolasPreset, CalibriPreset, ArialRoundedPreset, CustomPreset
    };

    /// <summary>Windows font files per preset: regular, semibold/medium, bold, light, italic.</summary>
    private static readonly Dictionary<string, (string Family, string Regular, string? Semi, string? Bold, string? Light, string? Italic)> Families = new()
    {
        [SegoePreset] = ("Segoe UI", "segoeui.ttf", "seguisb.ttf", "segoeuib.ttf", "segoeuil.ttf", "segoeuii.ttf"),
        [ConsolasPreset] = ("Consolas", "consola.ttf", null, "consolab.ttf", null, "consolai.ttf"),
        [CalibriPreset] = ("Calibri", "calibri.ttf", null, "calibrib.ttf", "calibril.ttf", "calibrii.ttf"),
        [ArialRoundedPreset] = ("Arial Rounded MT Bold", "ARLRDBD.TTF", null, null, null, null)
    };

    private static readonly string[] TargetPrefixes = { "BuilderSans", "Gotham", "SourceSans" };

    public FontModManager(string dataFolder) : base(dataFolder, BackupSub, "Fonts")
    {
    }

    public string Folder => Path.Combine(DataFolder, FolderName);

    /// <summary>The imported font (custom_font.ttf or .otf), or null.</summary>
    public string? CustomFontPath =>
        new[] { "custom_font.ttf", "custom_font.otf" }.Select(n => Path.Combine(Folder, n)).FirstOrDefault(File.Exists);

    public string SelectedPreset
    {
        get
        {
            try
            {
                string path = Path.Combine(Folder, SelectionFileName);
                string text = File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
                return Presets.Contains(text) ? text : VanillaPreset;
            }
            catch
            {
                return VanillaPreset;
            }
        }
        set
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(Path.Combine(Folder, SelectionFileName), Presets.Contains(value) ? value : VanillaPreset, new UTF8Encoding(false));
            }
            catch
            {
                // Not remembered; the apply still runs.
            }
        }
    }

    public override string SelectionKey
    {
        get
        {
            string preset = SelectedPreset;
            if (preset != CustomPreset) return preset;
            string? custom = CustomFontPath;
            return custom == null ? CustomPreset : CustomPreset + " " + AssetModManager.HashFile(custom)[..8];
        }
    }

    public override bool SelectionIsVanilla => SelectedPreset == VanillaPreset || (SelectedPreset == CustomPreset && CustomFontPath == null);

    /// <summary>False for a Windows preset whose font is not installed (Arial Rounded comes with Office).</summary>
    public bool IsAvailable(string preset) =>
        preset == VanillaPreset || (preset == CustomPreset ? CustomFontPath != null : FindWindowsFont(Families[preset].Regular) != null);

    /// <summary>The family name to preview a preset with (null: Roblox's own, or the custom file).</summary>
    public static string? PreviewFamily(string preset) => Families.TryGetValue(preset, out var f) ? f.Family : null;

    /// <summary>The UI font files in content\fonts\ (BuilderIcons* is always skipped).</summary>
    public static IReadOnlyList<string> ListUiFonts(string versionFolder)
    {
        try
        {
            string fonts = Path.Combine(versionFolder, "content", "fonts");
            if (!Directory.Exists(fonts)) return Array.Empty<string>();
            return Directory.GetFiles(fonts)
                .Where(f => f.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileName)
                .Where(n => n != null && !n.StartsWith("BuilderIcons", StringComparison.OrdinalIgnoreCase) &&
                            TargetPrefixes.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                .Select(n => Path.Combine("content", "fonts", n!))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>How many UI font files the active Roblox version has, for the UI.</summary>
    public static int CountActiveUiFonts() => TryLocateVersion(out _, out string folder) ? ListUiFonts(folder).Count : 0;

    protected override IEnumerable<string> TargetsFor(string versionFolder) => ListUiFonts(versionFolder);

    protected override void Render(string rel, string vanilla, string output)
    {
        string preset = SelectedPreset;
        string source;
        if (preset == CustomPreset)
        {
            source = CustomFontPath ?? throw new FileNotFoundException("The imported font is gone; import it again.");
        }
        else
        {
            var f = Families[preset];
            string name = Path.GetFileNameWithoutExtension(rel);
            bool italic = name.EndsWith("-It", StringComparison.OrdinalIgnoreCase) || name.Contains("Italic", StringComparison.OrdinalIgnoreCase);
            string? pick =
                italic ? f.Italic :
                name.Contains("ExtraBold", StringComparison.OrdinalIgnoreCase) || name.Contains("Black", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-Bold", StringComparison.OrdinalIgnoreCase) ? f.Bold :
                name.Contains("Semibold", StringComparison.OrdinalIgnoreCase) || name.Contains("Medium", StringComparison.OrdinalIgnoreCase) ? f.Semi ?? f.Regular :
                name.Contains("Light", StringComparison.OrdinalIgnoreCase) || name.Contains("Thin", StringComparison.OrdinalIgnoreCase) ? f.Light :
                f.Regular;
            source = FindWindowsFont(pick ?? f.Regular) ?? FindWindowsFont(f.Regular)
                     ?? throw new FileNotFoundException(f.Family + " is not installed on this PC.");
        }

        File.Copy(source, output, overwrite: true);
    }

    /// <summary>Validates a .ttf/.otf (TrueType or CFF outlines, not a .ttc collection) and stores it.</summary>
    public bool TryImport(string source, out string error)
    {
        error = string.Empty;
        try
        {
            var info = new FileInfo(source);
            if (!info.Exists || info.Length < 1024 || info.Length > MaxImportBytes)
            {
                error = "Pick a .ttf or .otf font file of at most " + MaxImportBytes / (1024 * 1024) + " MB.";
                return false;
            }

            byte[] head = new byte[4];
            using (FileStream stream = File.OpenRead(source)) _ = stream.Read(head, 0, 4);
            bool trueType = head[0] == 0 && head[1] == 1 && head[2] == 0 && head[3] == 0 || Encoding.ASCII.GetString(head) == "true";
            bool cff = Encoding.ASCII.GetString(head) == "OTTO";
            if (!trueType && !cff)
            {
                error = Encoding.ASCII.GetString(head) == "ttcf"
                    ? "That is a font collection (.ttc); pick a single .ttf or .otf font."
                    : "That file is not a TrueType or OpenType font.";
                return false;
            }

            // Windows must be able to read it too (catches damaged files before Roblox sees them).
            using (var check = new PrivateFontCollection())
            {
                check.AddFontFile(source);
                if (check.Families.Length == 0)
                {
                    error = "Windows could not read that font.";
                    return false;
                }
            }

            Directory.CreateDirectory(Folder);
            foreach (string old in new[] { "custom_font.ttf", "custom_font.otf" }) TryDeleteFile(Path.Combine(Folder, old));
            string target = Path.Combine(Folder, cff ? "custom_font.otf" : "custom_font.ttf");
            File.Copy(source, target + ".tmp", overwrite: true);
            File.Move(target + ".tmp", target, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            error = "That font could not be used: " + ex.Message;
            return false;
        }
    }

    private static string? FindWindowsFont(string fileName)
    {
        foreach (string folder in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts")
                 })
        {
            try
            {
                string path = Path.Combine(folder, fileName);
                if (File.Exists(path)) return path;
            }
            catch
            {
                // Next folder.
            }
        }

        return null;
    }
}
