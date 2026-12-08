using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RobloxAccountManager;

/// <summary>
/// Phase 4 (Strap Launcher): Saved Flag Packs in StrapData\FlagPacks\.
///
/// A pack is a plain FastFlag JSON object ({ "FlagName": value, ... }), the same shape as
/// ClientAppSettings.json, so a pack can also be dropped in by hand. Every pack is validated with
/// FlagWatchdogEngine.ValidateFlagsJson before it is loaded or saved. Three built-in packs are
/// created when missing (they use allowlisted flags only) and cannot be deleted or overwritten
/// from the app; any other pack is a custom pack. Disk only; nothing here throws to the caller.
/// </summary>
public sealed class FlagPackManager
{
    public const string FolderName = "FlagPacks";
    public const string Extension = ".json";
    public const int MaxNameLength = 60;

    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    /// <summary>The built-in packs, in display order.</summary>
    public static readonly IReadOnlyList<string> BuiltInNames = new[]
    {
        "Competitive Clean",
        "Multi-Alt Potato",
        "Ultra Visuals"
    };

    private readonly string _folder;

    public FlagPackManager(string dataFolder)
    {
        _folder = Path.Combine(dataFolder, FolderName);
    }

    public string Folder => _folder;

    public static bool IsBuiltIn(string name) =>
        BuiltInNames.Any(b => string.Equals(b, name, StringComparison.OrdinalIgnoreCase));

    private string PathFor(string name) => Path.Combine(_folder, name + Extension);

    /// <summary>Creates the folder and any missing built-in pack.</summary>
    public void EnsureBuiltIns()
    {
        try
        {
            Directory.CreateDirectory(_folder);

            foreach (string name in BuiltInNames)
            {
                string path = PathFor(name);
                if (File.Exists(path)) continue;

                WriteAtomic(path, CreateBuiltIn(name).ToJsonString(IndentedJson));
            }
        }
        catch
        {
            // The page shows an empty list; nothing else depends on it.
        }
    }

    private static JsonObject CreateBuiltIn(string name)
    {
        switch (name)
        {
            case "Competitive Clean":
                // Clear, fast picture: no grass, no MSAA, D3D11, texture quality left to Roblox.
                return new JsonObject
                {
                    ["FFlagDebugGraphicsPreferD3D11"] = true,
                    ["FIntDebugForceMSAASamples"] = 1,
                    ["FIntFRMMaxGrassDistance"] = 0,
                    ["FIntFRMMinGrassDistance"] = 0,
                    ["FIntGrassMovementReducedMotionFactor"] = 0,
                    ["DFFlagTextureQualityOverrideEnabled"] = false
                };

            case "Multi-Alt Potato":
                // The allowlisted part of the MultiAltPotato default profile.
                return new JsonObject
                {
                    ["DFFlagTextureQualityOverrideEnabled"] = true,
                    ["DFIntTextureQualityOverride"] = 0,
                    ["FIntDebugForceMSAASamples"] = 1,
                    ["DFFlagDebugPauseVoxelizer"] = true,
                    ["DFIntDebugFRMQualityLevelOverride"] = 1,
                    ["FIntFRMMaxGrassDistance"] = 0,
                    ["FIntFRMMinGrassDistance"] = 0,
                    ["FFlagDebugSkyGray"] = true,
                    ["DFFlagDisableDPIScale"] = true,
                    ["FFlagDebugGraphicsPreferD3D11"] = true,
                    ["FIntGrassMovementReducedMotionFactor"] = 0
                };

            default: // "Ultra Visuals"
                // Highest fixed texture quality and 4x MSAA.
                return new JsonObject
                {
                    ["DFFlagTextureQualityOverrideEnabled"] = true,
                    ["DFIntTextureQualityOverride"] = 3,
                    ["FIntDebugForceMSAASamples"] = 4,
                    ["FFlagDebugGraphicsPreferD3D11"] = true
                };
        }
    }

    /// <summary>Pack names: built-ins first, then custom packs A to Z.</summary>
    public IReadOnlyList<string> List()
    {
        var custom = new List<string>();
        var builtIn = new List<string>();

        try
        {
            if (Directory.Exists(_folder))
            {
                foreach (string file in Directory.EnumerateFiles(_folder, "*" + Extension))
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (name.Length == 0 || name.StartsWith('.')) continue;

                    if (IsBuiltIn(name)) builtIn.Add(name);
                    else custom.Add(name);
                }
            }
        }
        catch
        {
            // Unreadable folder: empty list.
        }

        builtIn.Sort((a, b) => IndexOfBuiltIn(a).CompareTo(IndexOfBuiltIn(b)));
        custom.Sort(StringComparer.OrdinalIgnoreCase);
        return builtIn.Concat(custom).ToList();
    }

    private static int IndexOfBuiltIn(string name)
    {
        for (int i = 0; i < BuiltInNames.Count; i++)
        {
            if (string.Equals(BuiltInNames[i], name, StringComparison.OrdinalIgnoreCase)) return i;
        }

        return int.MaxValue;
    }

    public bool Exists(string name) => NormalizeName(name, out _) is string clean && File.Exists(PathFor(clean));

    /// <summary>Reads and validates a pack.</summary>
    public bool TryLoad(string name, out JsonObject? flags, out string error)
    {
        flags = null;
        error = string.Empty;

        string? clean = NormalizeName(name, out error);
        if (clean == null) return false;

        string path = PathFor(clean);
        if (!File.Exists(path))
        {
            error = "Flag pack '" + clean + "' does not exist.";
            return false;
        }

        string json;
        try
        {
            json = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            error = "Could not read '" + clean + "': " + ex.Message;
            return false;
        }

        if (!FlagWatchdogEngine.ValidateFlagsJson(json, out JsonObject? valid, out List<string> errors, out _) || valid == null)
        {
            error = "Pack '" + clean + "' is not valid FastFlag JSON: " + string.Join("  ", errors.Take(2));
            return false;
        }

        flags = valid;
        return true;
    }

    /// <summary>
    /// Validates json and saves it as a custom pack. Built-in names are refused; an existing
    /// custom pack is replaced only when overwrite is true.
    /// </summary>
    public bool TrySave(string name, string json, bool overwrite, out string savedName, out string error)
    {
        savedName = string.Empty;

        string? clean = NormalizeName(name, out error);
        if (clean == null) return false;

        if (IsBuiltIn(clean))
        {
            error = "'" + clean + "' is a built-in pack. Choose another name.";
            return false;
        }

        if (!FlagWatchdogEngine.ValidateFlagsJson(json, out JsonObject? valid, out List<string> errors, out _) || valid == null)
        {
            error = "Not saved: " + string.Join("  ", errors.Take(2));
            return false;
        }

        string path = PathFor(clean);
        if (File.Exists(path) && !overwrite)
        {
            error = "A pack named '" + clean + "' already exists.";
            return false;
        }

        try
        {
            Directory.CreateDirectory(_folder);
            WriteAtomic(path, valid.ToJsonString(IndentedJson));
            savedName = clean;
            return true;
        }
        catch (Exception ex)
        {
            error = "Could not save '" + clean + "': " + ex.Message;
            return false;
        }
    }

    /// <summary>Deletes a custom pack (built-ins are refused).</summary>
    public bool TryDelete(string name, out string error)
    {
        string? clean = NormalizeName(name, out error);
        if (clean == null) return false;

        if (IsBuiltIn(clean))
        {
            error = "Built-in packs cannot be deleted.";
            return false;
        }

        try
        {
            string path = PathFor(clean);
            if (File.Exists(path)) File.Delete(path);
            return true;
        }
        catch (Exception ex)
        {
            error = "Could not delete '" + clean + "': " + ex.Message;
            return false;
        }
    }

    /// <summary>
    /// A safe file name for a pack: trimmed, no path or reserved characters, at most
    /// MaxNameLength characters, not a Windows device name. Null (with error) when unusable.
    /// </summary>
    public static string? NormalizeName(string? raw, out string error)
    {
        error = string.Empty;
        string name = (raw ?? string.Empty).Trim();

        if (name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^Extension.Length].TrimEnd();
        }

        if (name.Length == 0)
        {
            error = "Enter a pack name.";
            return null;
        }

        if (name.Length > MaxNameLength)
        {
            error = "Pack names are at most " + MaxNameLength + " characters.";
            return null;
        }

        char[] invalid = Path.GetInvalidFileNameChars();
        if (name.IndexOfAny(invalid) >= 0 || name.StartsWith('.') || name.EndsWith('.'))
        {
            error = "A pack name cannot contain \\ / : * ? \" < > | or start or end with a dot.";
            return null;
        }

        string stem = name.Split('.')[0].ToUpperInvariant();
        string[] reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7",
            "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
        if (reserved.Contains(stem))
        {
            error = "'" + name + "' is a reserved Windows name.";
            return null;
        }

        return name;
    }

    /// <summary>baseFlags with every flag of pack added or replaced (the pack wins).</summary>
    public static JsonObject Merge(JsonObject baseFlags, JsonObject pack)
    {
        var merged = (JsonObject)baseFlags.DeepClone();

        foreach (KeyValuePair<string, JsonNode?> pair in pack)
        {
            merged[pair.Key] = pair.Value?.DeepClone();
        }

        return merged;
    }

    private static void WriteAtomic(string path, string text)
    {
        string temp = path + ".tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }
}
