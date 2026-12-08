// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RobloxAccountManager;

/// <summary>v1.6: one saved multi-account workflow.</summary>
public sealed class SquadRoutine
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New Routine";

    /// <summary>Farm, Main, Alt, "Main + Alts", or "Tag:&lt;name&gt;" for any group tag.</summary>
    public string AccountGroup { get; set; } = SquadRoutineManager.GroupFarm;

    /// <summary>A PlaceId, a games/ link, a VIP / private server link or a share link. Empty: the Launcher's PlaceId.</summary>
    public string Target { get; set; } = string.Empty;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public WindowLayout Layout { get; set; } = WindowLayout.Grid2x2;

    public bool AutoMuteAlts { get; set; } = true;
    public bool AntiAfk { get; set; } = true;
    public bool BuiltIn { get; set; }

    public SquadRoutine Clone() => (SquadRoutine)MemberwiseClone();

    public string Describe() =>
        AccountGroup.Replace("Tag:", "tag ", StringComparison.Ordinal) + " → " + SquadRoutineManager.LayoutName(Layout) +
        (AutoMuteAlts ? " → mute alts" : string.Empty) + (AntiAfk ? " → Anti-AFK" : string.Empty) +
        (Target.Trim().Length > 0 ? "  ·  " + SquadRoutineManager.ShortTarget(Target) : "  ·  Launcher's PlaceId");
}

/// <summary>
/// v1.6: 1-Click Multi-Alt Squad Routines, saved in StrapData\squad_routines.json. A routine
/// launches an account group to a place / VIP server (the normal staggered group launch, with
/// its cooldown, RAM throttle and quarantine rules), tiles the windows, and switches on Auto-Mute
/// Background Alts and the Anti-AFK loop. Two ready-made templates are created on first use.
/// </summary>
public sealed class SquadRoutineManager
{
    public const string FileName = "squad_routines.json";
    public const string GroupFarm = "Farm";
    public const string GroupMain = "Main";
    public const string GroupAlt = "Alt";
    public const string GroupAll = "Main + Alts";
    public const int MaxRoutines = 24;

    public static readonly IReadOnlyList<string> BaseGroups = new[] { GroupFarm, GroupMain, GroupAlt, GroupAll };

    public static readonly IReadOnlyList<WindowLayout> Layouts = new[]
    {
        WindowLayout.Grid2x2, WindowLayout.Grid3x2, WindowLayout.MainSideAlts, WindowLayout.Cascade
    };

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _path;
    private readonly object _lock = new();

    public SquadRoutineManager(string dataFolder)
    {
        _path = Path.Combine(dataFolder, FileName);
    }

    public static string LayoutName(WindowLayout layout) => layout switch
    {
        WindowLayout.Grid2x2 => "2x2 Grid",
        WindowLayout.Grid3x2 => "3x2 Grid",
        WindowLayout.MainSideAlts => "Main + Side Alts",
        _ => "Cascade"
    };

    public static string ShortTarget(string target)
    {
        string t = target.Trim();
        QuickJoinInput parsed = QuickJoinParser.Parse(t);
        return parsed.Kind switch
        {
            QuickJoinKind.PrivateServer => "VIP server of " + parsed.PlaceId,
            QuickJoinKind.ShareLink => "share link",
            QuickJoinKind.JobId => "server " + parsed.JobId?[..8] + "… of " + parsed.PlaceId,
            QuickJoinKind.PublicPlace => "place " + parsed.PlaceId,
            _ => t.Length > 24 ? t[..24] + "…" : t
        };
    }

    public static IReadOnlyList<SquadRoutine> Templates() => new[]
    {
        new SquadRoutine
        {
            Id = "builtin-farm-squad",
            Name = "Farm Squad: Launch Group → 2x2 Tile → Mute Alts → Anti-AFK",
            AccountGroup = GroupFarm,
            Layout = WindowLayout.Grid2x2,
            AutoMuteAlts = true,
            AntiAfk = true,
            BuiltIn = true
        },
        new SquadRoutine
        {
            Id = "builtin-main-alts",
            Name = "Main + Alts: Main+Side Layout",
            AccountGroup = GroupAll,
            Layout = WindowLayout.MainSideAlts,
            AutoMuteAlts = true,
            AntiAfk = false,
            BuiltIn = true
        }
    };

    /// <summary>The saved routines (the templates are written the first time).</summary>
    public List<SquadRoutine> Load()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(_path))
                {
                    List<SquadRoutine>? list = JsonSerializer.Deserialize<List<SquadRoutine>>(File.ReadAllText(_path), JsonOptions);
                    if (list != null) return list.Where(r => !string.IsNullOrWhiteSpace(r.Name)).Take(MaxRoutines).ToList();
                }
            }
            catch
            {
                // A damaged file: start from the templates (the damaged copy is kept).
                try
                {
                    File.Copy(_path, _path + ".damaged", overwrite: true);
                }
                catch
                {
                    // Ignore.
                }
            }

            List<SquadRoutine> fresh = Templates().Select(t => t.Clone()).ToList();
            SaveCore(fresh);
            return fresh;
        }
    }

    public void Save(IEnumerable<SquadRoutine> routines)
    {
        lock (_lock) SaveCore(routines.Take(MaxRoutines).ToList());
    }

    private void SaveCore(List<SquadRoutine> routines)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(routines, JsonOptions), new UTF8Encoding(false));
            File.Move(temp, _path, overwrite: true);
        }
        catch
        {
            // Not saved; the routines stay in memory for this session.
        }
    }

    /// <summary>The accounts a routine's group means, in saved order.</summary>
    public static List<SavedAccount> ResolveGroup(string group, IEnumerable<SavedAccount> accounts, out string description)
    {
        List<SavedAccount> all = accounts.ToList();
        string g = (group ?? string.Empty).Trim();

        if (g.StartsWith("Tag:", StringComparison.OrdinalIgnoreCase))
        {
            string tag = g[4..].Trim();
            description = "tag '" + tag + "'";
            return all.Where(a => string.Equals(a.GroupTag?.Trim(), tag, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        switch (g)
        {
            case GroupMain:
                description = "the Main account";
                return all.Where(a => a.IsMain).ToList();
            case GroupAlt:
                description = "all alts";
                return all.Where(a => !a.IsMain).ToList();
            case GroupAll:
                description = "Main + alts";
                return all.OrderByDescending(a => a.IsMain).ToList();
            default:
                // Farm: accounts tagged Farm (also "Farm A", "Farm 2" ...).
                description = "the Farm group";
                return all.Where(a => (a.GroupTag ?? string.Empty).Trim().StartsWith("Farm", StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }
}
