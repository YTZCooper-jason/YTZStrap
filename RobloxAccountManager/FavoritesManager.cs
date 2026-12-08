using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>Phase 9: one pinned experience (a public place or a VIP / share link).</summary>
public sealed class FavoriteExperience
{
    public string Name { get; set; } = string.Empty;
    public long PlaceId { get; set; }

    /// <summary>A private server or share link; empty for the public servers of PlaceId.</summary>
    public string VipLink { get; set; } = string.Empty;

    public DateTime AddedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>What the Quick-Join box gets: the VIP link, else the game's page link.</summary>
    public string JoinText => !string.IsNullOrWhiteSpace(VipLink)
        ? VipLink.Trim()
        : "https://www.roblox.com/games/" + PlaceId.ToString(CultureInfo.InvariantCulture);

    public bool IsVip => !string.IsNullOrWhiteSpace(VipLink);
}

/// <summary>
/// Phase 9 (YTZStrap v9.0): Pinned Favorite Games &amp; VIP Links in StrapData\favorites.json
/// (names, PlaceIds and links only: never cookies). Written atomically; at most 24 pins.
/// Thread-safe.
/// </summary>
public sealed class FavoritesManager
{
    public const string FileName = "favorites.json";
    public const int MaxFavorites = 24;
    public const int MaxNameLength = 40;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _lock = new();
    private readonly string _path;
    private List<FavoriteExperience> _items = new();

    public FavoritesManager(string dataFolder)
    {
        _path = Path.Combine(dataFolder, FileName);
        Load();
    }

    /// <summary>Goes up by one on every change (for the UI's "did anything change?").</summary>
    public int Version { get; private set; }

    public IReadOnlyList<FavoriteExperience> List()
    {
        lock (_lock) return _items.ToList();
    }

    /// <summary>Validates and pins an experience. linkOrPlace may be a PlaceId, a game link or a VIP / share link.</summary>
    public bool TryAdd(string name, string linkOrPlace, out string error)
    {
        error = string.Empty;
        name = (name ?? string.Empty).Trim();
        string input = (linkOrPlace ?? string.Empty).Trim();

        if (name.Length == 0)
        {
            error = "Give the pin a name.";
            return false;
        }

        if (name.Length > MaxNameLength) name = name[..MaxNameLength];

        QuickJoinInput parsed = QuickJoinParser.Parse(input, 0);
        long placeId = parsed.PlaceId;
        string vip = string.Empty;

        switch (parsed.Kind)
        {
            case QuickJoinKind.PublicPlace when placeId > 0:
                break;
            case QuickJoinKind.PrivateServer:
            case QuickJoinKind.ShareLink:
                vip = input;
                break;
            default:
                if (long.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out long bare) && bare > 0)
                {
                    placeId = bare;
                    break;
                }

                error = "Paste a PlaceId, a game link, or a private server / share link." +
                        (parsed.Kind == QuickJoinKind.JobId ? " (A JobId server cannot be pinned: it closes when empty.)" : string.Empty);
                return false;
        }

        if (input.Length > 600)
        {
            error = "That link is too long.";
            return false;
        }

        lock (_lock)
        {
            if (_items.Count >= MaxFavorites)
            {
                error = "You can pin up to " + MaxFavorites + " experiences. Remove one first.";
                return false;
            }

            if (_items.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                error = "A pin named '" + name + "' already exists.";
                return false;
            }

            _items.Add(new FavoriteExperience { Name = name, PlaceId = placeId, VipLink = vip, AddedUtc = DateTime.UtcNow });
            Version++;
            SaveLocked();
        }

        return true;
    }

    public void Remove(string name)
    {
        lock (_lock)
        {
            if (_items.RemoveAll(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) == 0) return;
            Version++;
            SaveLocked();
        }
    }

    /// <summary>Re-reads the file (after a config import).</summary>
    public void Reload()
    {
        lock (_lock)
        {
            Load();
            Version++;
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                _items = new List<FavoriteExperience>();
                return;
            }

            List<FavoriteExperience>? loaded = JsonSerializer.Deserialize<List<FavoriteExperience>>(File.ReadAllText(_path, Encoding.UTF8), JsonOptions);
            _items = (loaded ?? new List<FavoriteExperience>())
                .Where(f => f != null && !string.IsNullOrWhiteSpace(f.Name) && (f.PlaceId > 0 || !string.IsNullOrWhiteSpace(f.VipLink)))
                .Take(MaxFavorites)
                .ToList();
        }
        catch
        {
            try
            {
                File.Copy(_path, _path + ".bad", overwrite: true);
            }
            catch
            {
                // Best effort.
            }

            _items = new List<FavoriteExperience>();
        }
    }

    private void SaveLocked()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_items, JsonOptions), new UTF8Encoding(false));
            File.Move(temp, _path, overwrite: true);
        }
        catch
        {
            // The next change tries again.
        }
    }
}
