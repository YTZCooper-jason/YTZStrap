// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>v1.9: what one game (PlaceId) switches to at launch. Empty values keep the normal choice.</summary>
public sealed class GameProfile
{
    public long PlaceId { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>A Flag Pack (StrapData\FlagPacks\), layered through a per-place Flag Pack binding.</summary>
    public string FlagPack { get; set; } = string.Empty;

    /// <summary>A skybox preset (SkyboxManager.ListPresets).</summary>
    public string Skybox { get; set; } = string.Empty;

    /// <summary>A color design for the Roblox UI tint ("#RRGGBB").</summary>
    public string Theme { get; set; } = string.Empty;

    public Color? ThemeColor => CrosshairDesigner.TryParseColor(Theme, out Color c) ? c : null;

    public string Describe()
    {
        var parts = new List<string>();
        if (FlagPack.Length > 0) parts.Add("pack " + FlagPack);
        if (Skybox.Length > 0) parts.Add("sky " + Skybox);
        if (ThemeColor is Color color) parts.Add("theme " + (StrapPalette.FindTheme(color)?.Name ?? Theme));
        string what = parts.Count == 0 ? "defaults" : string.Join(", ", parts);
        return (Name.Length > 0 ? Name : "Place " + PlaceId) + "  (" + PlaceId.ToString(CultureInfo.InvariantCulture) + ")  ·  " + what;
    }
}

/// <summary>
/// v1.9: Automatic Per-Game Profile Switcher (StrapData\game_profiles.json). A Flag Pack, a
/// Skybox preset and a Color Theme can be bound to a PlaceId; launching that game (an account
/// launch, Solo Home, a pinned experience, a server hop or a roblox-player: link) applies them to the
/// isolated YTZStrap client in %LocalAppData%\YTZStrap\Client\version-xxxx\ right before the client
/// starts. Any other game gets the normal choices back. The Flag Pack goes through the engine's
/// existing per-place binding (flag_profiles.json), so it is merged exactly like a manual binding.
/// </summary>
public sealed class GameProfileManager
{
    public const string FileName = "game_profiles.json";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _lock = new();
    private readonly string _path;
    private List<GameProfile> _profiles = new();

    public GameProfileManager(string dataFolder)
    {
        _path = Path.Combine(dataFolder, FileName);
        Load();
    }

    public IReadOnlyList<GameProfile> Profiles
    {
        get { lock (_lock) return _profiles.Select(Clone).ToList(); }
    }

    /// <summary>The profile for placeId, or null (also for placeId 0).</summary>
    public GameProfile? Find(long placeId)
    {
        if (placeId <= 0) return null;
        lock (_lock)
        {
            GameProfile? found = _profiles.FirstOrDefault(p => p.PlaceId == placeId);
            return found == null ? null : Clone(found);
        }
    }

    /// <summary>For the browser-link process (no manager instance): the saved profile of placeId.</summary>
    public static GameProfile? FindSaved(string dataFolder, long placeId) =>
        placeId <= 0 ? null : new GameProfileManager(dataFolder).Find(placeId);

    public void Upsert(GameProfile profile)
    {
        GameProfile clean = Normalize(profile);
        lock (_lock)
        {
            _profiles.RemoveAll(p => p.PlaceId == clean.PlaceId);
            _profiles.Add(clean);
            _profiles = _profiles.OrderBy(p => p.Name.Length > 0 ? p.Name : p.PlaceId.ToString(CultureInfo.InvariantCulture), StringComparer.OrdinalIgnoreCase).ToList();
            Save();
        }
    }

    public bool Remove(long placeId)
    {
        lock (_lock)
        {
            bool removed = _profiles.RemoveAll(p => p.PlaceId == placeId) > 0;
            if (removed) Save();
            return removed;
        }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                List<GameProfile>? loaded = JsonSerializer.Deserialize<List<GameProfile>>(File.ReadAllText(_path));
                _profiles = (loaded ?? new List<GameProfile>()).Where(p => p.PlaceId > 0).Select(Normalize)
                    .GroupBy(p => p.PlaceId).Select(g => g.Last()).ToList();
            }
        }
        catch
        {
            _profiles = new List<GameProfile>();
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(_profiles, JsonOptions), new UTF8Encoding(false));
            File.Move(_path + ".tmp", _path, overwrite: true);
        }
        catch
        {
            // Kept in memory for this session.
        }
    }

    private static GameProfile Normalize(GameProfile p) => new()
    {
        PlaceId = p.PlaceId,
        Name = (p.Name ?? string.Empty).Trim(),
        FlagPack = (p.FlagPack ?? string.Empty).Trim(),
        Skybox = (p.Skybox ?? string.Empty).Trim(),
        Theme = CrosshairDesigner.TryParseColor(p.Theme, out Color c) ? CrosshairDesigner.ToHex(c) : string.Empty
    };

    private static GameProfile Clone(GameProfile p) => Normalize(p);
}

/// <summary>v1.9: the Per-Game Profiles editor (Render &amp; Profiles &gt; Game Profiles…).</summary>
public sealed class GameProfilesDialog : StrapDialogBase
{
    private const string Keep = "(keep normal choice)";

    private readonly GameProfileManager _manager;
    private readonly Action<GameProfile?, long> _changed;
    private readonly ListBox _list;
    private readonly TextBox _place;
    private readonly TextBox _name;
    private readonly ComboBox _pack;
    private readonly ComboBox _sky;
    private readonly ComboBox _theme;
    private readonly Label _note;

    /// <param name="changed">Called after a save (profile) or a removal (null, placeId), so the caller can update the Flag Pack binding.</param>
    public GameProfilesDialog(GameProfileManager manager, IEnumerable<string> packs, IEnumerable<string> skyboxes,
        IEnumerable<(string Name, long PlaceId)> savedGames, Action<GameProfile?, long> changed)
        : base("Per-Game Profiles", new Size(620, 470))
    {
        _manager = manager;
        _changed = changed;

        AddLabel("Bind a Flag Pack, a Skybox and a Color Theme to a game. They apply automatically when that game launches.",
            20, 14, 580, 36, muted: true, font: StrapFonts.Small);

        _list = new ListBox
        {
            Location = new Point(20, 56),
            Size = new Size(580, 130),
            Font = StrapFonts.Body,
            BorderStyle = BorderStyle.FixedSingle,
            IntegralHeight = false,
            BackColor = StrapPalette.Input,
            ForeColor = StrapPalette.Text
        };
        _list.SelectedIndexChanged += (_, _) => LoadSelected();
        Controls.Add(_list);

        AddLabel("PlaceId", 20, 202, 110);
        _place = new TextBox { Location = new Point(140, 198), Width = 160, Font = StrapFonts.Body, MaxLength = 19 };
        StyleInput(_place);
        Controls.Add(_place);

        var games = new ComboBox
        {
            Location = new Point(312, 198),
            Width = 288,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = StrapFonts.Body,
            BackColor = StrapPalette.Input,
            ForeColor = StrapPalette.Text,
            FlatStyle = FlatStyle.Flat
        };
        List<(string Name, long PlaceId)> saved = savedGames.Where(g => g.PlaceId > 0).ToList();
        games.Items.Add("Pick a saved game…");
        foreach ((string gameName, long id) in saved) games.Items.Add((gameName.Length > 0 ? gameName : "Place " + id) + "  (" + id + ")");
        games.SelectedIndex = 0;
        games.SelectedIndexChanged += (_, _) =>
        {
            if (games.SelectedIndex <= 0) return;
            (string gameName, long id) = saved[games.SelectedIndex - 1];
            _place.Text = id.ToString(CultureInfo.InvariantCulture);
            if (_name is { } nameBox && nameBox.Text.Trim().Length == 0) nameBox.Text = gameName;
        };
        Controls.Add(games);

        AddLabel("Name", 20, 238, 110);
        _name = new TextBox { Location = new Point(140, 234), Width = 460, Font = StrapFonts.Body, MaxLength = 60 };
        StyleInput(_name);
        Controls.Add(_name);

        AddLabel("Flag Pack", 20, 274, 110);
        _pack = AddCombo(140, 270, new[] { Keep }.Concat(packs));
        AddLabel("Skybox", 20, 310, 110);
        _sky = AddCombo(140, 306, new[] { Keep }.Concat(skyboxes));
        AddLabel("Color Theme", 20, 346, 110);
        _theme = AddCombo(140, 342, new[] { Keep }.Concat(StrapPalette.AccentThemes.Select(t => t.Name)));

        _note = AddLabel(string.Empty, 20, 380, 580, 34, font: StrapFonts.Small);
        _note.ForeColor = StrapPalette.Muted;

        StrapButton save = AddButton("Save Profile", 20, 420, 150);
        StrapButton remove = AddButton("Remove", 180, 420, 110, StrapButton.ButtonKind.Danger);
        StrapButton close = AddButton("Close", 490, 420, 110, StrapButton.ButtonKind.Secondary);
        save.Click += (_, _) => SaveCurrent();
        remove.Click += (_, _) => RemoveCurrent();
        close.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };

        RefreshList(0);
    }

    private ComboBox AddCombo(int x, int y, IEnumerable<string> items)
    {
        var combo = new ComboBox
        {
            Location = new Point(x, y),
            Width = 460,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = StrapFonts.Body,
            BackColor = StrapPalette.Input,
            ForeColor = StrapPalette.Text,
            FlatStyle = FlatStyle.Flat
        };
        foreach (string item in items.Distinct(StringComparer.OrdinalIgnoreCase)) combo.Items.Add(item);
        combo.SelectedIndex = 0;
        Controls.Add(combo);
        return combo;
    }

    private void RefreshList(long select)
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        IReadOnlyList<GameProfile> profiles = _manager.Profiles;
        foreach (GameProfile p in profiles) _list.Items.Add(p.Describe());
        _list.EndUpdate();
        _list.Tag = profiles;

        int index = profiles.ToList().FindIndex(p => p.PlaceId == select);
        if (index >= 0) _list.SelectedIndex = index;
        _note.Text = profiles.Count == 0 ? "No game profiles yet: enter a PlaceId (or pick a saved game), choose what it switches to, then Save Profile." : profiles.Count + " game profile(s).";
    }

    private void LoadSelected()
    {
        if (_list.Tag is not IReadOnlyList<GameProfile> profiles || _list.SelectedIndex < 0 || _list.SelectedIndex >= profiles.Count) return;
        GameProfile p = profiles[_list.SelectedIndex];
        _place.Text = p.PlaceId.ToString(CultureInfo.InvariantCulture);
        _name.Text = p.Name;
        Select(_pack, p.FlagPack);
        Select(_sky, p.Skybox);
        Select(_theme, p.ThemeColor is Color c ? StrapPalette.FindTheme(c)?.Name ?? string.Empty : string.Empty);
    }

    private static void Select(ComboBox combo, string value)
    {
        int index = value.Length == 0 ? 0 : combo.Items.Cast<object>().ToList().FindIndex(o => string.Equals(o.ToString(), value, StringComparison.OrdinalIgnoreCase));
        combo.SelectedIndex = index < 0 ? 0 : index;
    }

    private static string Chosen(ComboBox combo) =>
        combo.SelectedIndex <= 0 ? string.Empty : combo.SelectedItem?.ToString() ?? string.Empty;

    private bool TryReadPlace(out long placeId)
    {
        string text = _place.Text.Trim();
        QuickJoinInput parsed = QuickJoinParser.Parse(text, 0);
        placeId = parsed.PlaceId > 0 ? parsed.PlaceId
            : long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long id) ? id : 0;

        if (placeId > 0) return true;
        _note.Text = "Enter a numeric PlaceId (or a roblox.com game link).";
        _note.ForeColor = StrapPalette.Coral;
        _place.Focus();
        return false;
    }

    private void SaveCurrent()
    {
        if (!TryReadPlace(out long placeId)) return;

        string themeName = Chosen(_theme);
        AccentTheme? theme = StrapPalette.AccentThemes.Cast<AccentTheme?>().FirstOrDefault(t => t!.Value.Name == themeName);
        var profile = new GameProfile
        {
            PlaceId = placeId,
            Name = _name.Text.Trim(),
            FlagPack = Chosen(_pack),
            Skybox = Chosen(_sky),
            Theme = theme.HasValue ? CrosshairDesigner.ToHex(theme.Value.Primary) : string.Empty
        };

        _manager.Upsert(profile);
        _changed(profile, placeId);
        RefreshList(placeId);
        _note.Text = "Saved: " + profile.Describe();
        _note.ForeColor = StrapPalette.Emerald;
    }

    private void RemoveCurrent()
    {
        if (!TryReadPlace(out long placeId)) return;

        if (_manager.Remove(placeId))
        {
            _changed(null, placeId);
            _note.Text = "Removed the profile for place " + placeId + ".";
            _note.ForeColor = StrapPalette.Muted;
        }
        else
        {
            _note.Text = "No profile for place " + placeId + ".";
            _note.ForeColor = StrapPalette.Amber;
        }

        RefreshList(0);
    }
}
