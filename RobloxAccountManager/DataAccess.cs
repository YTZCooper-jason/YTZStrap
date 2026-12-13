// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>
/// v3.0 Data Access Viewer (idea #8): when each kind of data in TrustCatalog.Reads was last read.
/// StrapData\data_access.json holds only category keys and times. Notes are cheap (memory first;
/// the file is written at most once a minute). Thread-safe; never throws.
/// </summary>
public static class DataAccessLog
{
    public const string FileName = "data_access.json";

    private static readonly object Gate = new();
    private static readonly Dictionary<string, DateTime> Last = new(StringComparer.OrdinalIgnoreCase);
    private static string? _folder;
    private static DateTime _savedUtc = DateTime.MinValue;
    private static bool _dirty;

    /// <summary>StrapData. Null (the layout audit): memory only.</summary>
    public static string? Folder
    {
        get => _folder;
        set
        {
            lock (Gate)
            {
                _folder = value;
                LoadLocked();
            }
        }
    }

    /// <summary>Records that the data with this TrustCatalog.Reads key was read now.</summary>
    public static void Note(string key)
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            lock (Gate)
            {
                if (Last.TryGetValue(key, out DateTime last) && now - last < TimeSpan.FromSeconds(30)) return;
                Last[key] = now;
                _dirty = true;
                if (now - _savedUtc > TimeSpan.FromMinutes(1)) SaveLocked();
            }
        }
        catch
        {
            // Never breaks the read it records.
        }
    }

    public static DateTime? LastRead(string key)
    {
        lock (Gate) return Last.TryGetValue(key, out DateTime t) ? t : null;
    }

    /// <summary>Writes pending notes (on close).</summary>
    public static void Flush()
    {
        lock (Gate)
        {
            if (_dirty) SaveLocked();
        }
    }

    private static void LoadLocked()
    {
        try
        {
            if (_folder == null) return;
            string path = Path.Combine(_folder, FileName);
            if (!File.Exists(path)) return;
            Dictionary<string, DateTime>? loaded = JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(path));
            if (loaded == null) return;
            foreach (KeyValuePair<string, DateTime> pair in loaded)
            {
                if (!Last.TryGetValue(pair.Key, out DateTime mine) || pair.Value > mine) Last[pair.Key] = pair.Value;
            }
        }
        catch
        {
            // A damaged file starts the log again.
        }
    }

    private static void SaveLocked()
    {
        _savedUtc = DateTime.UtcNow;
        _dirty = false;
        if (_folder == null) return;
        try
        {
            Directory.CreateDirectory(_folder);
            string path = Path.Combine(_folder, FileName);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(Last, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch
        {
            // The next note tries again.
        }
    }
}

/// <summary>v3.0: one file or folder YTZStrap stores (Data Access Viewer > Files Stored).</summary>
public sealed record StoredItem(string Name, string Location, string Type, long Bytes, int Files, string Purpose, string Protection, DateTime? LastModifiedUtc, bool Documented, bool Sensitive);

/// <summary>v3.0: one row of Data Access Viewer > Data Read.</summary>
public sealed record ReadItem(DocumentedRead Read, DateTime? LastUtc);

/// <summary>v3.0: what the Data Access Viewer shows (read on a worker; no file contents are read).</summary>
public sealed record DataInventory(IReadOnlyList<StoredItem> Stored, IReadOnlyList<ReadItem> Read, DateTime TakenUtc)
{
    public long TotalBytes => Stored.Sum(s => s.Bytes);
    public int Undocumented => Stored.Count(s => !s.Documented);

    public static DataInventory Take(string strapData, string programFolder)
    {
        var stored = new List<StoredItem>();
        stored.AddRange(Scan(strapData, DocumentedFile.StrapData, all: true));
        stored.AddRange(Scan(programFolder, DocumentedFile.ProgramFolder, all: false));
        var reads = TrustCatalog.Reads.Select(r => new ReadItem(r, DataAccessLog.LastRead(r.Key))).ToList();
        return new DataInventory(stored.OrderBy(s => s.Location == DocumentedFile.StrapData ? 1 : 0).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(), reads, DateTime.UtcNow);
    }

    private static IEnumerable<StoredItem> Scan(string folder, string location, bool all)
    {
        var list = new List<StoredItem>();
        try
        {
            if (!Directory.Exists(folder)) return list;
            foreach (string dir in Directory.GetDirectories(folder))
            {
                string name = Path.GetFileName(dir);
                DocumentedFile? doc = TrustCatalog.FindFile(name, location);
                if (!all && doc == null) continue; // the program folder: data only (not the runtime)
                (long bytes, int files, DateTime? last) = Measure(dir);
                list.Add(new StoredItem(name, location, "Folder", bytes, files, doc?.Purpose ?? "Not documented", doc?.Protection ?? "Unknown", last, doc != null, doc?.Sensitive == true));
            }

            foreach (string file in Directory.GetFiles(folder))
            {
                string name = Path.GetFileName(file);
                DocumentedFile? doc = TrustCatalog.FindFile(name, location);
                if (!all && doc == null) continue;
                var info = new FileInfo(file);
                list.Add(new StoredItem(name, location, TypeOf(name), info.Length, 1, doc?.Purpose ?? "Not documented", doc?.Protection ?? "Unknown", info.LastWriteTimeUtc, doc != null, doc?.Sensitive == true));
            }
        }
        catch
        {
            // Unreadable folder: what was found stands.
        }

        return list;
    }

    private static string TypeOf(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".json" => "JSON",
        ".jsonl" => "JSON lines",
        ".txt" => "Text",
        ".log" => "Log",
        ".enc" => "Encrypted",
        ".key" => "Key",
        ".zip" => "Zip",
        "" => "Marker",
        string e => e.TrimStart('.').ToUpperInvariant()
    };

    /// <summary>Size, file count and newest write of a folder (at most 50,000 files are counted).</summary>
    private static (long, int, DateTime?) Measure(string dir)
    {
        long bytes = 0;
        int files = 0;
        DateTime? last = null;
        try
        {
            foreach (string f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                if (++files > 50000) break;
                try
                {
                    var info = new FileInfo(f);
                    bytes += info.Length;
                    if (last == null || info.LastWriteTimeUtc > last) last = info.LastWriteTimeUtc;
                }
                catch
                {
                    // Gone meanwhile.
                }
            }
        }
        catch
        {
            // Partial.
        }

        return (bytes, files, last);
    }

    /// <summary>The export (Data Access Viewer > Export): plain text, scrubbed, no file contents.</summary>
    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine(AppBrand.Name + " Data Access Inventory  ·  " + TakenUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        sb.AppendLine("Nothing here is uploaded. File contents were not read: only names, sizes and dates.");
        sb.AppendLine();
        sb.AppendLine("FILES STORED (" + Stored.Count + ", " + NetworkActivityLog.FormatBytes(TotalBytes) + ")");
        foreach (StoredItem s in Stored)
        {
            sb.AppendLine("  " + (s.Location == DocumentedFile.StrapData ? "StrapData\\" : "") + s.Name + "  ·  " + s.Type + "  ·  " + NetworkActivityLog.FormatBytes(s.Bytes) +
                          (s.Type == "Folder" ? " in " + s.Files + " files" : string.Empty) + "  ·  " + s.Purpose + "  ·  " + s.Protection +
                          "  ·  modified " + (s.LastModifiedUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "--") + (s.Documented ? "" : "  ·  NOT DOCUMENTED"));
        }

        sb.AppendLine();
        sb.AppendLine("DATA READ (what, why, when)");
        foreach (ReadItem r in Read)
        {
            sb.AppendLine("  [" + r.Read.Category + "] " + r.Read.What + "  ·  why: " + r.Read.Why + "  ·  " + r.Read.When +
                          "  ·  last read: " + (r.LastUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "not this install"));
        }

        return DiagnosticReport.Sanitize(sb.ToString());
    }
}

/// <summary>v3.0 System Change Ledger: how one change can be undone.</summary>
public enum ChangeRestore
{
    None,
    WindowsOptimization,
    GraphicsPreference,
    ProtocolHandler,
    IsolatedClient,
    Uninstall
}

/// <summary>v3.0: one change YTZStrap made on this PC (System Change Ledger, idea #9).</summary>
public sealed record SystemChange(
    string Area,
    string Changed,
    DateTime? WhenUtc,
    string Why,
    bool RestoreAvailable,
    string RestoreNote,
    ChangeRestore Restore,
    HealthLevel Level);

/// <summary>
/// v3.0 System Change Ledger (idea #9): every supported change YTZStrap has made, built from the
/// systems that already record them (the Windows Optimization backup, the graphics preference
/// backup, the protocol handler, the isolated client, Install), with how each one is undone, and
/// Preview Uninstall: what the uninstaller will put back. Read-only.
/// </summary>
public static class SystemChangeLedger
{
    public static IReadOnlyList<SystemChange> Build(string dataFolder, StrapSettings settings, ClientThemeStatus? theme)
    {
        var list = new List<SystemChange>();
        WindowsSystemBackup? backup = null;
        WinBackupValidation validation;
        try
        {
            backup = WindowsOptimizer.LoadBackup(dataFolder);
            validation = WindowsOptimizer.ValidateBackup(dataFolder);
        }
        catch
        {
            validation = new WinBackupValidation(false, false, 0, 0, 0, 0, 0, false, false, null, string.Empty);
        }

        // Windows optimisations (one backup: every original value).
        if (backup != null)
        {
            foreach (IGrouping<WinTweak, WinRegistryBackupEntry> g in backup.Values.GroupBy(v => v.Tweak))
            {
                string title;
                try
                {
                    title = WindowsOptimizer.Info(g.Key).Title;
                }
                catch
                {
                    title = g.Key.ToString();
                }

                bool gpu = g.Key is WinTweak.GameMode or WinTweak.Hags or WinTweak.WindowedOptimizations or WinTweak.VariableRefreshRate;
                list.Add(new SystemChange(gpu ? "Graphics (Windows)" : "Windows optimisation", title + " (" + g.Count() + " value" + (g.Count() == 1 ? "" : "s") + ")",
                    backup.LastAppliedUtc ?? backup.CreatedUtc, ReasonFor(g.Key, settings),
                    validation.Healthy, validation.Healthy ? "Originals saved: restores every Windows value (one UAC prompt)" : "Backup needs attention: " + validation.Problem,
                    ChangeRestore.WindowsOptimization, validation.Healthy ? HealthLevel.Good : HealthLevel.Critical));
            }

            if (!string.IsNullOrEmpty(backup.OriginalPowerScheme))
            {
                list.Add(new SystemChange("Windows optimisation", "Power plan (was " + (backup.OriginalPowerSchemeName ?? "the previous plan") + ")",
                    backup.LastAppliedUtc ?? backup.CreatedUtc, "High-performance power plan for games", validation.Healthy,
                    "The original plan is re-activated" + (string.IsNullOrEmpty(backup.CreatedPowerScheme) ? string.Empty : " and the created plan deleted"),
                    ChangeRestore.WindowsOptimization, validation.Healthy ? HealthLevel.Good : HealthLevel.Critical));
            }

            if (backup.GraphicsPreferences.Count > 0)
            {
                list.Add(new SystemChange("Graphics preference", "Roblox's GPU preference (" + backup.GraphicsPreferences.Count + " exe" + (backup.GraphicsPreferences.Count == 1 ? "" : "s") + ")",
                    backup.LastAppliedUtc ?? backup.CreatedUtc, "Run Roblox on the dedicated GPU (Windows & Gaming > Graphics)", true,
                    "The previous preference is put back (or removed if there was none)", ChangeRestore.GraphicsPreference, HealthLevel.Good));
            }
        }

        // Launch handler.
        bool registered = false;
        try
        {
            registered = BootstrapLauncher.IsProtocolRegistered();
        }
        catch
        {
            // Not readable.
        }

        if (registered)
        {
            list.Add(new SystemChange("Launch handler", "roblox-player: links open " + AppBrand.Name, null,
                "Browser links go through the bootstrapper (mods, FastFlags, launch method)", true,
                "Gives the link back to Roblox's own handler (saved when it was registered)", ChangeRestore.ProtocolHandler, HealthLevel.Good));
        }

        // Mods, themes and FastFlags live only in YTZStrap's own client copy.
        bool client = false;
        DateTime? clientTime = null;
        try
        {
            client = Directory.Exists(IsolatedClientManager.ClientRoot);
            if (client) clientTime = Directory.GetLastWriteTimeUtc(IsolatedClientManager.ClientRoot);
        }
        catch
        {
            // Not readable.
        }

        if (client)
        {
            list.Add(new SystemChange("Mods & FastFlags", "YTZStrap's own Roblox client copy" + (settings.ModsEnabled ? " (mods on)" : ""), clientTime,
                "Mods, FastFlags, sky and fonts are applied here; stock Roblox stays untouched", true,
                "Removes the copy; stock Roblox is unchanged (the copy is rebuilt on the next Enhanced launch)", ChangeRestore.IsolatedClient, HealthLevel.Good));
        }

        if (theme != null && settings.ClientThemeSync)
        {
            list.Add(new SystemChange("Themes", "Roblox UI tint (" + StrapPalette.AccentThemeName(Color.FromArgb(settings.AccentArgb)) + ")", null,
                "Your accent color in Roblox's interface, in YTZStrap's client copy", true,
                theme.Note.Length > 0 ? theme.Note : "Verified originals are kept; Restore Vanilla puts them back", ChangeRestore.IsolatedClient, HealthLevel.Good));
        }

        if (!string.Equals(settings.GamingProfile, nameof(GamingProfileId.Balanced), StringComparison.OrdinalIgnoreCase))
        {
            list.Add(new SystemChange("Profiles", "Gaming Profile: " + settings.GamingProfile, settings.GamingVerificationHistory.FirstOrDefault(r => r.Kind == GamingVerificationRecord.KindProfile)?.AtUtc,
                "The Windows values this profile set are in the Windows backup above", validation.Healthy || backup == null,
                "Restore Originals (GPU & Profiles) puts the profile's values back", backup == null ? ChangeRestore.None : ChangeRestore.WindowsOptimization, HealthLevel.Good));
        }

        // Install: shortcuts and the Apps & features entry.
        bool desktop = false, start = false, apps = false;
        try
        {
            desktop = File.Exists(InstallManager.DesktopShortcutPath);
            start = File.Exists(InstallManager.StartMenuShortcutPath);
            apps = InstallManager.HasAppsEntry();
        }
        catch
        {
            // Not readable.
        }

        if (desktop || start || apps)
        {
            var parts = new List<string>();
            if (desktop) parts.Add("desktop shortcut");
            if (start) parts.Add("Start menu shortcut");
            if (apps) parts.Add("Apps & features entry");
            list.Add(new SystemChange("Install", string.Join(", ", parts), null, "Installed to %LOCALAPPDATA%\\" + AppBrand.Name, true,
                "Removed by Uninstall (About > Updates & Install)", ChangeRestore.Uninstall, HealthLevel.Good));
        }

        return list;
    }

    private static string ReasonFor(WinTweak tweak, StrapSettings settings) =>
        WindowsOptimizer.AllTweaks.FirstOrDefault(t => t.Id == tweak)?.What is { Length: > 0 } what ? what : "Applied by Windows Optimization or a Gaming Profile (" + settings.GamingProfile + ")";

    /// <summary>What Uninstall will put back, in order (from InstallManager.RunUninstall).</summary>
    public static IReadOnlyList<string> PreviewUninstall(IReadOnlyList<SystemChange> changes)
    {
        var steps = new List<string>
        {
            "Close " + AppBrand.Name + " and (if you agree) Roblox, so locked files can be restored",
            "Put any vanilla Roblox file back from its SHA-256 verified backup",
            changes.Any(c => c.Restore == ChangeRestore.IsolatedClient) ? "Delete YTZStrap's own client copy (mods, FastFlags, theme)" : "No client copy to remove"
        };
        steps.Add(changes.Any(c => c.Restore == ChangeRestore.WindowsOptimization) ? "Restore every Windows value and the power plan from the backup (one UAC prompt)" : "No Windows setting to restore");
        if (changes.Any(c => c.Restore == ChangeRestore.GraphicsPreference)) steps.Add("Restore Roblox's GPU preference");
        steps.Add(changes.Any(c => c.Restore == ChangeRestore.ProtocolHandler) ? "Give roblox-player: links back to Roblox" : "roblox-player: already belongs to Roblox");
        steps.Add(changes.Any(c => c.Restore == ChangeRestore.Uninstall) ? "Remove the shortcuts and the Apps & features entry" : "No shortcuts or Apps & features entry");
        steps.Add("Delete " + AppBrand.ExeName + "; your accounts and backups are kept unless you choose to delete them");
        return steps;
    }

    public static string ToText(IReadOnlyList<SystemChange> changes)
    {
        var sb = new StringBuilder("SYSTEM CHANGE LEDGER (" + changes.Count + " change" + (changes.Count == 1 ? "" : "s") + ")").AppendLine();
        if (changes.Count == 0) sb.AppendLine("  " + AppBrand.Name + " has not changed anything on this PC outside its own folders.");
        foreach (SystemChange c in changes)
        {
            sb.AppendLine("  [" + HealthScore.LevelTag(c.Level) + "] " + c.Area + ": " + c.Changed + "  ·  when: " + (c.WhenUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "--") +
                          "  ·  why: " + c.Why + "  ·  restore: " + (c.RestoreAvailable ? "available, " : "not available, ") + c.RestoreNote);
        }

        sb.AppendLine("PREVIEW UNINSTALL");
        int i = 1;
        foreach (string step in PreviewUninstall(changes)) sb.AppendLine("  " + i++ + ". " + step);
        return sb.ToString();
    }
}
