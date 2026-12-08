using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

public sealed record SkyApplyResult(bool Success, bool NothingToDo, string Preset, int Written, int Locked, string Note);

/// <summary>Phase 9: the skybox state of the active Roblox version (Re-Verify &amp; health banner).</summary>
public sealed record SkyStatus(
    string? VersionHash,
    string? SkyFolder,
    string Selected,
    string AppliedOnDisk,
    bool Intact,
    int FaceCount,
    string Format,
    string Note);

/// <summary>
/// Phase 9 (YTZStrap v9.0): Custom Skybox Manager. 100% disk based.
///
/// - Roblox keeps the sky in &lt;version&gt;\PlatformContent\pc\textures\sky\sky512_{bk,dn,ft,lf,rt,up}.tex
///   (plain DDS files; DXT1, 1024x1024, 11 mips on the client this was written against). The exact
///   file names, extensions and format are read from disk every time; nothing is assumed.
/// - Before a face is replaced for the first time the vanilla file is copied to
///   StrapData\ModsBackup\sky\&lt;version-hash&gt;\ and the copy is verified with SHA-256; the record
///   (the same ModManifest / ModManifestEntry shape the content mods use) is on disk before any
///   vanilla file is overwritten. Restore checks the backup's SHA-256 first, writes it back and
///   verifies the result.
/// - Presets are drawn with System.Drawing at the vanilla size and written in the vanilla format
///   (DXT1 DDS with the same mip count, or PNG if a client ever ships PNG faces), so they work
///   offline. Imported packs (a folder or a .zip with bk/back, dn/down/bottom, ft/front, lf/left,
///   rt/right, up/top images in .png, .jpg, .dds or .tex) live in StrapData\Skyboxes\&lt;name&gt;\.
/// - The chosen skybox is re-applied right before every launch (InputCoordinator.ClientLaunching)
///   when a Roblox update replaced the folder or the files, and restored to vanilla for a Safe
///   Mode launch.
/// Thread-safe; nothing here throws to the caller.
/// </summary>
public sealed class SkyboxManager : IDisposable
{
    public const string VanillaPreset = "Vanilla Default";
    public const string PacksFolderName = "Skyboxes";
    public const string BackupSubFolder = "sky";
    private const string ManifestFileName = "manifest.json";
    private const long MaxFaceBytes = 32L * 1024 * 1024;
    private const int PreLaunchLockTimeoutMs = 3000;

    /// <summary>The built-in presets (Vanilla first). Everything else in ListPresets is an imported pack.</summary>
    public static readonly IReadOnlyList<string> BuiltInPresets = new[]
    {
        VanillaPreset, "Midnight Nebula", "Cyber Sunset", "Pure Void Black", "Crisp Daylight Blue"
    };

    /// <summary>Roblox's face suffixes, in the order the preview strip shows them.</summary>
    public static readonly IReadOnlyList<string> Faces = new[] { "bk", "dn", "ft", "lf", "rt", "up" };

    private static readonly Dictionary<string, string[]> FaceAliases = new()
    {
        ["bk"] = new[] { "bk", "back" },
        ["dn"] = new[] { "dn", "down", "bottom" },
        ["ft"] = new[] { "ft", "front" },
        ["lf"] = new[] { "lf", "left" },
        ["rt"] = new[] { "rt", "right" },
        ["up"] = new[] { "up", "top" }
    };

    private static readonly HashSet<string> ImportExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".dds", ".tex"
    };

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _lock = new();
    private readonly string _dataFolder;
    private bool _hooked;
    private bool _disposed;
    private string _selected = VanillaPreset;

    public SkyboxManager(string dataFolder)
    {
        _dataFolder = dataFolder;
    }

    /// <summary>The skybox the user picked (persisted by the caller in strap_settings.json).</summary>
    public string SelectedPreset
    {
        get => Volatile.Read(ref _selected);
        set => Volatile.Write(ref _selected, string.IsNullOrWhiteSpace(value) ? VanillaPreset : value.Trim());
    }

    /// <summary>When it returns true the pre-launch hook restores vanilla instead (Safe Mode).</summary>
    public Func<bool>? SafeModeCheck { get; set; }

    public string PacksFolder => Path.Combine(_dataFolder, PacksFolderName);
    public string BackupRoot => Path.Combine(_dataFolder, AssetModManager.BackupFolderName, BackupSubFolder);
    public string LastNote { get; private set; } = "Skybox not applied yet.";

    public static bool IsBuiltIn(string name) => BuiltInPresets.Any(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase));

    // =====================================================================
    // Hook
    // =====================================================================

    public void AttachPreLaunchHook()
    {
        if (_hooked || _disposed) return;
        InputCoordinator.ClientLaunching += OnClientLaunching;
        _hooked = true;
    }

    private void OnClientLaunching()
    {
        if (_disposed) return;

        try
        {
            if (SafeModeCheck?.Invoke() == true)
            {
                RestoreCore("Safe Mode pre-launch", PreLaunchLockTimeoutMs);
                return;
            }

            EnsureCore(SelectedPreset, "pre-launch", PreLaunchLockTimeoutMs);
        }
        catch
        {
            // A launch never fails because of the skybox.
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
    // Presets & packs
    // =====================================================================

    /// <summary>Built-in presets, then imported packs A to Z.</summary>
    public IReadOnlyList<string> ListPresets()
    {
        var packs = new List<string>();
        try
        {
            if (Directory.Exists(PacksFolder))
            {
                foreach (string dir in Directory.GetDirectories(PacksFolder))
                {
                    string name = Path.GetFileName(dir);
                    if (!IsBuiltIn(name) && FindPackFaces(dir).Count == Faces.Count) packs.Add(name);
                }
            }
        }
        catch
        {
            // Unreadable folder: built-ins only.
        }

        packs.Sort(StringComparer.OrdinalIgnoreCase);
        return BuiltInPresets.Concat(packs).ToList();
    }

    public bool Exists(string preset) => ListPresets().Any(p => string.Equals(p, preset, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Imports a folder or .zip with six face images into StrapData\Skyboxes\&lt;name&gt;\. Only the
    /// six face files are read (each at most 32 MB); every image is checked before it is kept.
    /// </summary>
    public bool TryImport(string path, out string packName, out string error)
    {
        packName = string.Empty;
        error = string.Empty;

        try
        {
            var faces = new Dictionary<string, (string Ext, byte[] Data)>();

            if (Directory.Exists(path))
            {
                var files = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                    .Where(f => ImportExtensions.Contains(Path.GetExtension(f)))
                    .Take(200)
                    .ToList();

                foreach (string file in files)
                {
                    string? face = MatchFace(Path.GetFileNameWithoutExtension(file));
                    if (face == null || faces.ContainsKey(face)) continue;

                    var info = new FileInfo(file);
                    if (info.Length > MaxFaceBytes) { error = Path.GetFileName(file) + " is larger than 32 MB."; return false; }
                    faces[face] = (Path.GetExtension(file).ToLowerInvariant(), File.ReadAllBytes(file));
                }
            }
            else if (File.Exists(path) && string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
            {
                using ZipArchive zip = ZipFile.OpenRead(path);
                foreach (ZipArchiveEntry entry in zip.Entries.Take(500))
                {
                    if (entry.Length <= 0 || string.IsNullOrEmpty(entry.Name)) continue; // folders
                    string ext = Path.GetExtension(entry.Name);
                    if (!ImportExtensions.Contains(ext)) continue;

                    string? face = MatchFace(Path.GetFileNameWithoutExtension(entry.Name));
                    if (face == null || faces.ContainsKey(face)) continue;

                    if (entry.Length > MaxFaceBytes) { error = entry.Name + " is larger than 32 MB."; return false; }

                    using Stream stream = entry.Open();
                    using var buffer = new MemoryStream();
                    stream.CopyTo(buffer);
                    faces[face] = (ext.ToLowerInvariant(), buffer.ToArray());
                }
            }
            else
            {
                error = "Pick a folder or a .zip file.";
                return false;
            }

            List<string> missing = Faces.Where(f => !faces.ContainsKey(f)).ToList();
            if (missing.Count > 0)
            {
                error = "Missing face(s): " + string.Join(", ", missing) +
                        ". Name the six images bk/back, dn/down/bottom, ft/front, lf/left, rt/right and up/top.";
                return false;
            }

            foreach ((string face, (string ext, byte[] data)) in faces)
            {
                if (!CanReadImage(ext, data))
                {
                    error = "The " + face + " image (" + ext + ") could not be read. Use PNG, JPG or DDS (DXT1/DXT3/DXT5).";
                    return false;
                }
            }

            string baseName = Directory.Exists(path)
                ? Path.GetFileName(Path.TrimEndingDirectorySeparator(path))
                : Path.GetFileNameWithoutExtension(path);
            string? clean = FlagPackManager.NormalizeName(baseName, out _) ?? "Sky Pack";
            if (IsBuiltIn(clean)) clean += " (pack)";

            string name = clean;
            for (int i = 2; Directory.Exists(Path.Combine(PacksFolder, name)); i++) name = clean + " (" + i + ")";

            string folder = Path.Combine(PacksFolder, name);
            Directory.CreateDirectory(folder);
            foreach ((string face, (string ext, byte[] data)) in faces)
            {
                File.WriteAllBytes(Path.Combine(folder, face + ext), data);
            }

            packName = name;
            return true;
        }
        catch (Exception ex)
        {
            error = "Import failed: " + ex.Message;
            return false;
        }
    }

    public bool TryDeletePack(string name, out string error)
    {
        error = string.Empty;
        if (IsBuiltIn(name))
        {
            error = "Built-in presets cannot be deleted.";
            return false;
        }

        try
        {
            string folder = Path.Combine(PacksFolder, name);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception ex)
        {
            error = "Could not delete '" + name + "': " + ex.Message;
            return false;
        }
    }

    /// <summary>The face a file name stands for (token match first, then a 2-letter ending).</summary>
    private static string? MatchFace(string fileNameWithoutExtension)
    {
        string lower = fileNameWithoutExtension.ToLowerInvariant();
        string[] tokens = lower.Split(new[] { '_', '-', ' ', '.', '(', ')', '[', ']' }, StringSplitOptions.RemoveEmptyEntries);

        foreach ((string face, string[] aliases) in FaceAliases)
        {
            if (tokens.Any(t => aliases.Contains(t))) return face;
        }

        // "SkyboxBk", "sky512bk": a 2-letter suffix right after letters/digits.
        foreach ((string face, string[] aliases) in FaceAliases)
        {
            if (lower.Length > 2 && lower.EndsWith(aliases[0], StringComparison.Ordinal)) return face;
        }

        return null;
    }

    private static Dictionary<string, string> FindPackFaces(string folder)
    {
        var faces = new Dictionary<string, string>();
        try
        {
            foreach (string file in Directory.EnumerateFiles(folder))
            {
                string face = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                if (Faces.Contains(face) && ImportExtensions.Contains(Path.GetExtension(file))) faces[face] = file;
            }
        }
        catch
        {
            // Incomplete pack.
        }

        return faces;
    }

    private static bool CanReadImage(string ext, byte[] data)
    {
        if (ext is ".dds" or ".tex")
        {
            return DdsCodec.TryReadInfo(data, out _);
        }

        try
        {
            using var stream = new MemoryStream(data);
            using Image image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
            return image.Width > 0 && image.Height > 0 && image.Width <= 8192 && image.Height <= 8192;
        }
        catch
        {
            return false;
        }
    }

    // =====================================================================
    // Previews
    // =====================================================================

    /// <summary>size x size previews in Faces order (null where a face cannot be shown).</summary>
    public Bitmap?[] RenderThumbnails(string preset, int size)
    {
        var result = new Bitmap?[Faces.Count];

        for (int i = 0; i < Faces.Count; i++)
        {
            try
            {
                using Bitmap? full = LoadFaceImage(preset, Faces[i], Math.Max(64, size), forPreview: true);
                if (full != null) result[i] = Scale(full, size);
            }
            catch
            {
                result[i] = null;
            }
        }

        return result;
    }

    private static Bitmap Scale(Image image, int size)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bitmap);
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(image, new Rectangle(0, 0, size, size));
        return bitmap;
    }

    /// <summary>
    /// A face as an image: a generated preset at size, a pack's file, or (Vanilla) the verified
    /// backup / the untouched file on disk.
    /// </summary>
    private Bitmap? LoadFaceImage(string preset, string face, int size, bool forPreview)
    {
        if (string.Equals(preset, VanillaPreset, StringComparison.OrdinalIgnoreCase))
        {
            if (!forPreview) return null;
            string? file = FindVanillaFaceFile(face);
            return file == null ? null : ReadImageFile(file);
        }

        if (IsBuiltIn(preset)) return RenderPreset(preset, face, size);

        Dictionary<string, string> faces = FindPackFaces(Path.Combine(PacksFolder, preset));
        return faces.TryGetValue(face, out string? path) ? ReadImageFile(path) : null;
    }

    private static Bitmap? ReadImageFile(string path)
    {
        byte[] data = ReadAllBytesShared(path);
        if (DdsCodec.IsDds(data)) return DdsCodec.TryDecode(data);

        using var stream = new MemoryStream(data);
        using Image image = Image.FromStream(stream);
        return new Bitmap(image);
    }

    /// <summary>The vanilla face for previews: the verified backup when modded, else the live file.</summary>
    private string? FindVanillaFaceFile(string face)
    {
        if (!TryLocate(out string versionHash, out _, out Dictionary<string, string> targets) ||
            !targets.TryGetValue(face, out string? target))
        {
            return null;
        }

        string backup = Path.Combine(BackupRoot, versionHash, Path.GetFileName(target));
        return File.Exists(backup) ? backup : target;
    }

    // =====================================================================
    // Apply / restore / verify
    // =====================================================================

    /// <summary>Applies preset now (Vanilla Default = restore) and makes it the selected skybox.</summary>
    public SkyApplyResult Apply(string preset, string reason = "manual")
    {
        SelectedPreset = preset;
        return string.Equals(preset, VanillaPreset, StringComparison.OrdinalIgnoreCase)
            ? RestoreCore(reason, Timeout.Infinite)
            : ApplyCore(preset, reason, Timeout.Infinite, force: true);
    }

    /// <summary>Puts every sky face back to its verified vanilla copy (the selection becomes Vanilla).</summary>
    public SkyApplyResult RestoreVanilla(string reason = "restore vanilla sky")
    {
        SelectedPreset = VanillaPreset;
        return RestoreCore(reason, Timeout.Infinite);
    }

    /// <summary>Re-Verify &amp; Repair / pre-launch: does nothing when the selected skybox is in place.</summary>
    public SkyApplyResult EnsureSelectedApplied(string reason = "verify")
    {
        return EnsureCore(SelectedPreset, reason, Timeout.Infinite);
    }

    private SkyApplyResult EnsureCore(string preset, string reason, int lockTimeoutMs)
    {
        if (string.Equals(preset, VanillaPreset, StringComparison.OrdinalIgnoreCase))
        {
            if (!TryLocate(out string hash, out _, out _) || !File.Exists(ManifestPath(hash)))
            {
                return new SkyApplyResult(true, true, VanillaPreset, 0, 0, "Sky: vanilla.");
            }

            return RestoreCore(reason, lockTimeoutMs);
        }

        if (!Exists(preset))
        {
            return Finish(new SkyApplyResult(false, true, preset, 0, 0, "Sky: '" + preset + "' no longer exists; pick another skybox."));
        }

        return ApplyCore(preset, reason, lockTimeoutMs, force: false);
    }

    private SkyApplyResult ApplyCore(string preset, string reason, int lockTimeoutMs, bool force)
    {
        if (!Monitor.TryEnter(_lock, lockTimeoutMs))
        {
            return new SkyApplyResult(false, true, preset, 0, 0, "Sky skipped: another sky operation is running.");
        }

        try
        {
            if (!TryLocate(out string versionHash, out string skyFolder, out Dictionary<string, string> targets))
            {
                return Finish(new SkyApplyResult(false, false, preset, 0, 0, "Sky: no Roblox sky folder (PlatformContent\\pc\\textures\\sky) was found."));
            }

            if (targets.Count < Faces.Count)
            {
                return Finish(new SkyApplyResult(false, false, preset, 0, 0,
                    "Sky: only " + targets.Count + " of 6 sky512 faces were found in " + skyFolder + "; nothing was changed."));
            }

            string backupFolder = Path.Combine(BackupRoot, versionHash);
            string manifestPath = ManifestPath(versionHash);
            ModManifest manifest = LoadManifest(manifestPath, versionHash);

            // Already in place (pre-launch / verify): every face still has the hash we wrote.
            if (!force && string.Equals(manifest.AppliedProfile, preset, StringComparison.OrdinalIgnoreCase) &&
                AllFacesMatchApplied(manifest, targets))
            {
                return new SkyApplyResult(true, true, preset, 0, 0, "Sky: " + preset + " in place (" + versionHash + ").");
            }

            // 1. Back up every vanilla face first (verified), and record it before writing anything.
            bool backedUp = false;
            foreach ((string face, string target) in targets)
            {
                string key = Path.GetFileName(target);
                if (manifest.Entries.ContainsKey(key)) continue;

                if (!TryBackup(target, backupFolder, out ModManifestEntry? entry, out string? error))
                {
                    return Finish(new SkyApplyResult(false, false, preset, 0, 0, "Sky not applied: " + error));
                }

                manifest.Entries[key] = entry!;
                backedUp = true;
            }

            if (backedUp) SaveManifest(manifestPath, manifest);

            // 2. The vanilla format (from the verified backup of the first face).
            string firstKey = Path.GetFileName(targets[Faces[0]]);
            byte[] vanillaSample = ReadAllBytesShared(Path.Combine(backupFolder, firstKey));
            bool targetIsDds = DdsCodec.TryReadInfo(vanillaSample, out DdsInfo vanillaInfo);
            int width, height, mips;

            if (targetIsDds)
            {
                (width, height, mips) = (vanillaInfo.Width, vanillaInfo.Height, vanillaInfo.MipCount);
            }
            else if (DdsCodec.IsPng(vanillaSample))
            {
                using var stream = new MemoryStream(vanillaSample);
                using Image image = Image.FromStream(stream);
                (width, height, mips) = (image.Width, image.Height, 1);
            }
            else
            {
                return Finish(new SkyApplyResult(false, false, preset, 0, 0,
                    "Sky: the vanilla sky files are in a format this version does not know; nothing was changed."));
            }

            // 3. Write each face (temp file next to the backup, then copied over the vanilla file).
            int written = 0, locked = 0;
            string? firstError = null;

            foreach ((string face, string target) in targets)
            {
                string key = Path.GetFileName(target);
                byte[] bytes;

                try
                {
                    bytes = BuildFaceBytes(preset, face, targetIsDds, width, height, mips, targetIsDds ? vanillaInfo.FourCC : null);

                    // DDS reserved block (writer tags such as "NVTT"): the vanilla bytes, so the
                    // replacement's header is byte-identical to the file Roblox ships.
                    if (targetIsDds && DdsCodec.IsDds(bytes) && DdsCodec.TryReadInfo(bytes, out DdsInfo faceInfo) &&
                        faceInfo.Width == width && faceInfo.Height == height)
                    {
                        Buffer.BlockCopy(vanillaSample, 32, bytes, 32, 44);
                    }

                    // v1.6: every face must have exactly the shape the client expects (format,
                    // dimensions, mip chain and so the same byte size); otherwise it is not written.
                    string? shapeError = CheckFaceShape(bytes, vanillaSample, targetIsDds, width, height, mips);
                    if (shapeError != null) throw new InvalidDataException(shapeError);
                }
                catch (Exception ex)
                {
                    firstError ??= face + ": " + ex.Message;
                    continue;
                }

                string temp = Path.Combine(backupFolder, key + ".new");
                try
                {
                    File.WriteAllBytes(temp, bytes);
                    string hash = AssetModManager.HashFile(temp);

                    if (!File.Exists(target) || !string.Equals(AssetModManager.HashFile(target), hash, StringComparison.Ordinal))
                    {
                        File.Copy(temp, target, overwrite: true);
                        written++;
                    }

                    manifest.Entries[key].AppliedSha256 = hash;
                }
                catch (IOException ex) when (IsSharingViolation(ex))
                {
                    locked++;
                }
                catch (Exception ex)
                {
                    firstError ??= face + ": " + ex.Message;
                }
                finally
                {
                    TryDeleteFile(temp);
                }
            }

            manifest.AppliedProfile = preset;
            manifest.UpdatedUtc = DateTime.UtcNow;
            SaveManifest(manifestPath, manifest);
            PruneStaleBackups(versionHash);

            bool ok = firstError == null && locked == 0;
            string note = (ok ? "Sky: applied " : "Sky: partly applied ") + preset + " (" + written + " face(s) written" +
                          (locked > 0 ? ", " + locked + " in use by a running client (retried next launch)" : string.Empty) +
                          (firstError != null ? ", failed: " + firstError : string.Empty) + ") to " + versionHash +
                          " [" + reason + "]";
            return Finish(new SkyApplyResult(ok, false, preset, written, locked, note));
        }
        catch (Exception ex)
        {
            return Finish(new SkyApplyResult(false, false, preset, 0, 0, "Sky not applied (" + reason + "): " + ex.Message));
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    /// <summary>v1.6: null when a face matches the vanilla face's format, size and mip layout.</summary>
    private static string? CheckFaceShape(byte[] bytes, byte[] vanilla, bool targetIsDds, int width, int height, int mips)
    {
        if (!targetIsDds) return DdsCodec.IsPng(bytes) ? null : "the face is not a PNG like the vanilla sky";
        if (!DdsCodec.TryReadInfo(bytes, out DdsInfo face) || !DdsCodec.TryReadInfo(vanilla, out DdsInfo want))
        {
            return "the face is not a readable DDS";
        }

        if (face.Width != width || face.Height != height) return "the face is " + face.Width + "x" + face.Height + ", the client expects " + width + "x" + height;
        if (face.MipCount != mips) return "the face has " + face.MipCount + " mip level(s), the client expects " + mips;
        if (!string.Equals(face.FourCC, want.FourCC, StringComparison.Ordinal)) return "the face is " + face.FourCC + ", the client expects " + want.FourCC;
        if (bytes.Length != vanilla.Length) return "the face is " + bytes.Length + " bytes, the client's are " + vanilla.Length;
        return null;
    }

    private byte[] BuildFaceBytes(string preset, string face, bool targetIsDds, int width, int height, int mips, string? fourCC = null)
    {
        // An imported DDS/TEX face of exactly the vanilla shape (format, size, mips) is used byte
        // for byte; anything else is decoded and re-encoded as DXT1 in the client's exact layout.
        if (!IsBuiltIn(preset))
        {
            Dictionary<string, string> faces = FindPackFaces(Path.Combine(PacksFolder, preset));
            if (!faces.TryGetValue(face, out string? source)) throw new FileNotFoundException("the pack has no " + face + " image");

            byte[] raw = File.ReadAllBytes(source);
            if (targetIsDds && DdsCodec.TryReadInfo(raw, out DdsInfo info) && info.Width == width && info.Height == height &&
                info.MipCount == mips && string.Equals(info.FourCC, fourCC ?? "DXT1", StringComparison.Ordinal))
            {
                return raw;
            }
        }

        using Bitmap image = LoadFaceImage(preset, face, Math.Max(width, height), forPreview: false)
                             ?? throw new InvalidDataException("the " + face + " image could not be read");

        if (targetIsDds) return DdsCodec.EncodeDxt1(image, width, height, mips);

        using var scaled = new Bitmap(image, new Size(width, height));
        using var stream = new MemoryStream();
        scaled.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    private SkyApplyResult RestoreCore(string reason, int lockTimeoutMs)
    {
        if (!Monitor.TryEnter(_lock, lockTimeoutMs))
        {
            return new SkyApplyResult(false, true, VanillaPreset, 0, 0, "Sky skipped: another sky operation is running.");
        }

        try
        {
            if (!TryLocate(out string versionHash, out _, out Dictionary<string, string> targets))
            {
                return Finish(new SkyApplyResult(false, false, VanillaPreset, 0, 0, "Sky: no Roblox sky folder was found."));
            }

            string backupFolder = Path.Combine(BackupRoot, versionHash);
            string manifestPath = ManifestPath(versionHash);
            if (!File.Exists(manifestPath))
            {
                return Finish(new SkyApplyResult(true, true, VanillaPreset, 0, 0, "Sky: already vanilla (" + versionHash + ")."));
            }

            ModManifest manifest = LoadManifest(manifestPath, versionHash);
            int restored = 0, locked = 0;
            string? firstError = null;

            foreach (string key in manifest.Entries.Keys.ToList())
            {
                ModManifestEntry entry = manifest.Entries[key];
                string backup = Path.Combine(backupFolder, key);
                string target = targets.Values.FirstOrDefault(t => string.Equals(Path.GetFileName(t), key, StringComparison.OrdinalIgnoreCase))
                                ?? Path.Combine(Path.GetDirectoryName(targets.Values.First())!, key);

                try
                {
                    if (!File.Exists(backup) || !string.Equals(AssetModManager.HashFile(backup), entry.OriginalSha256, StringComparison.Ordinal))
                    {
                        firstError ??= "backup of " + key + " is missing or failed its SHA-256 check (reinstall Roblox to repair it)";
                        continue;
                    }

                    if (!File.Exists(target) || !string.Equals(AssetModManager.HashFile(target), entry.OriginalSha256, StringComparison.Ordinal))
                    {
                        File.Copy(backup, target, overwrite: true);
                        if (!string.Equals(AssetModManager.HashFile(target), entry.OriginalSha256, StringComparison.Ordinal))
                        {
                            firstError ??= key + " did not verify after restore";
                            continue;
                        }

                        restored++;
                    }

                    TryDeleteFile(backup);
                    manifest.Entries.Remove(key);
                }
                catch (IOException ex) when (IsSharingViolation(ex))
                {
                    locked++;
                }
                catch (Exception ex)
                {
                    firstError ??= key + ": " + ex.Message;
                }
            }

            if (manifest.Entries.Count == 0)
            {
                TryDeleteFile(manifestPath);
                TryDeleteEmptyFolder(backupFolder);
            }
            else
            {
                manifest.AppliedProfile = "Partly vanilla";
                SaveManifest(manifestPath, manifest);
            }

            bool ok = firstError == null && locked == 0;
            string note = (ok ? "Sky: vanilla restored" : "Sky: partly restored") + " (" + restored + " face(s) written" +
                          (locked > 0 ? ", " + locked + " in use (retried next launch)" : string.Empty) +
                          (firstError != null ? ", failed: " + firstError : string.Empty) + ") on " + versionHash + " [" + reason + "]";
            return Finish(new SkyApplyResult(ok, false, VanillaPreset, restored, locked, note));
        }
        catch (Exception ex)
        {
            return Finish(new SkyApplyResult(false, false, VanillaPreset, 0, 0, "Sky not restored (" + reason + "): " + ex.Message));
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    /// <summary>What is on disk for the active version (no writes).</summary>
    public SkyStatus GetStatus()
    {
        try
        {
            if (!TryLocate(out string versionHash, out string skyFolder, out Dictionary<string, string> targets))
            {
                return new SkyStatus(null, null, SelectedPreset, "--", false, 0, "--", "No Roblox sky folder found.");
            }

            string format = "--";
            if (targets.TryGetValue(Faces[0], out string? first))
            {
                byte[] head = ReadHead(first, 128);
                format = DdsCodec.TryReadInfo(head, out DdsInfo info)
                    ? "DDS " + (info.FourCC.Length > 0 ? info.FourCC : "RGBA") + " " + info.Width + "x" + info.Height + ", " + info.MipCount + " mips"
                    : DdsCodec.IsPng(head) ? "PNG" : "unknown";
            }

            string manifestPath = ManifestPath(versionHash);
            bool selectedVanilla = string.Equals(SelectedPreset, VanillaPreset, StringComparison.OrdinalIgnoreCase);

            if (!File.Exists(manifestPath))
            {
                bool intact = selectedVanilla;
                return new SkyStatus(versionHash, skyFolder, SelectedPreset, VanillaPreset, intact, targets.Count, format,
                    intact ? "Vanilla sky." : "Not applied to " + versionHash + " yet (a Roblox update?): Re-Verify & Repair applies it.");
            }

            ModManifest manifest = LoadManifest(manifestPath, versionHash);
            bool match = AllFacesMatchApplied(manifest, targets);
            bool same = string.Equals(manifest.AppliedProfile, SelectedPreset, StringComparison.OrdinalIgnoreCase);
            bool ok = match && same;

            return new SkyStatus(versionHash, skyFolder, SelectedPreset, manifest.AppliedProfile, ok, targets.Count, format,
                ok ? manifest.AppliedProfile + " verified (SHA-256)."
                   : !match ? "Sky files changed on disk (a Roblox update?): Re-Verify & Repair puts them back."
                            : "Selected " + SelectedPreset + ", on disk " + manifest.AppliedProfile + ".");
        }
        catch (Exception ex)
        {
            return new SkyStatus(null, null, SelectedPreset, "--", false, 0, "--", "Status unavailable: " + ex.Message);
        }
    }

    private static bool AllFacesMatchApplied(ModManifest manifest, Dictionary<string, string> targets)
    {
        foreach (string target in targets.Values)
        {
            if (!manifest.Entries.TryGetValue(Path.GetFileName(target), out ModManifestEntry? entry) ||
                string.IsNullOrEmpty(entry.AppliedSha256) || !File.Exists(target) ||
                !string.Equals(AssetModManager.HashFile(target), entry.AppliedSha256, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    // =====================================================================
    // Disk helpers
    // =====================================================================

    /// <summary>The active version folder's sky folder and its six face files (face -> path).</summary>
    private static bool TryLocate(out string versionHash, out string skyFolder, out Dictionary<string, string> targets)
    {
        versionHash = string.Empty;
        skyFolder = string.Empty;
        targets = new Dictionary<string, string>();

        string? exe = RobloxLauncher.FindRobloxPlayerBetaPath();
        string? versionFolder = exe == null ? null : Path.GetDirectoryName(exe);
        if (string.IsNullOrEmpty(versionFolder)) return false;

        versionHash = Path.GetFileName(versionFolder);

        // v1.6: both places a client can keep the default sky faces are inspected. Current clients
        // ship them in PlatformContent\pc\textures\sky\ (content\sky\ only holds the sun, moon and
        // clouds); content\sky\ is used when a client keeps all six sky512 faces there instead.
        string platformSky = Path.Combine(versionFolder, "PlatformContent", "pc", "textures", "sky");
        string contentSky = Path.Combine(versionFolder, "content", "sky");
        Dictionary<string, string> platformFaces = FindSkyFaces(platformSky);
        Dictionary<string, string> contentFaces = FindSkyFaces(contentSky);

        if (platformFaces.Count < Faces.Count && contentFaces.Count == Faces.Count)
        {
            skyFolder = contentSky;
            targets = contentFaces;
            return true;
        }

        skyFolder = platformSky;
        targets = platformFaces;
        return Directory.Exists(platformSky) || Directory.Exists(contentSky);
    }

    /// <summary>The sky512_{bk,dn,ft,lf,rt,up} faces in one folder (face -> path; .tex preferred).</summary>
    private static Dictionary<string, string> FindSkyFaces(string skyFolder)
    {
        var targets = new Dictionary<string, string>();
        if (!Directory.Exists(skyFolder)) return targets;

        foreach (string file in Directory.EnumerateFiles(skyFolder, "sky512_*"))
        {
            string stem = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
            string face = stem.Length > 7 ? stem[7..] : string.Empty;
            if (!Faces.Contains(face)) continue;

            // Prefer .tex when a face exists in more than one format.
            if (!targets.TryGetValue(face, out string? existing) ||
                string.Equals(Path.GetExtension(file), ".tex", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(Path.GetExtension(existing), ".tex", StringComparison.OrdinalIgnoreCase))
            {
                targets[face] = file;
            }
        }

        return targets;
    }

    private string ManifestPath(string versionHash) => Path.Combine(BackupRoot, versionHash, ManifestFileName);

    private static bool TryBackup(string target, string backupFolder, out ModManifestEntry? entry, out string? error)
    {
        entry = null;
        error = null;

        try
        {
            Directory.CreateDirectory(backupFolder);
            string backup = Path.Combine(backupFolder, Path.GetFileName(target));
            string originalHash = AssetModManager.HashFile(target);
            string temp = backup + ".tmp";

            File.Copy(target, temp, overwrite: true);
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
                OriginalLength = new FileInfo(target).Length,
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

    private static ModManifest LoadManifest(string path, string versionHash)
    {
        try
        {
            if (File.Exists(path))
            {
                ModManifest? manifest = JsonSerializer.Deserialize<ModManifest>(File.ReadAllText(path), JsonOptions);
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

        return new ModManifest { VersionHash = versionHash, AppliedProfile = VanillaPreset };
    }

    private static void SaveManifest(string path, ModManifest manifest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(manifest, JsonOptions), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Removes ModsBackup\sky\&lt;hash&gt; folders whose Roblox version is gone.</summary>
    private void PruneStaleBackups(string currentHash)
    {
        try
        {
            string versions = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions");
            foreach (string folder in Directory.GetDirectories(BackupRoot))
            {
                string hash = Path.GetFileName(folder);
                if (string.Equals(hash, currentHash, StringComparison.OrdinalIgnoreCase)) continue;
                if (Directory.Exists(Path.Combine(versions, hash))) continue;
                Directory.Delete(folder, recursive: true);
            }
        }
        catch
        {
            // Best effort.
        }
    }

    private SkyApplyResult Finish(SkyApplyResult result)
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

    private static byte[] ReadHead(string path, int count)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buffer = new byte[count];
        int read = stream.Read(buffer, 0, count);
        return read == count ? buffer : buffer[..read];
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

    private static void TryDeleteEmptyFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch
        {
            // Ignore.
        }
    }

    // =====================================================================
    // Procedural presets (System.Drawing, deterministic)
    // =====================================================================

    /// <summary>One face of a built-in preset at size x size. Side faces share one vertical
    /// gradient and the up/down faces use its end colors, so the box has no visible seams.</summary>
    public static Bitmap RenderPreset(string preset, string face, int size)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(0, 0, size, size);
        var random = new Random(StableSeed(preset + "|" + face));
        bool side = face is "bk" or "ft" or "lf" or "rt";

        switch (preset)
        {
            case "Midnight Nebula":
            {
                Color top = Hex("#0A0A24"), mid = Hex("#1B1145"), horizon = Hex("#2E1660"), bottom = Hex("#06061A");
                if (side) FillVertical(g, rect, (0f, top), (0.55f, mid), (0.9f, horizon), (1f, Blend(horizon, bottom, 0.6f)));
                else Fill(g, rect, face == "up" ? top : bottom);

                int clouds = side ? 7 : face == "up" ? 4 : 1;
                for (int i = 0; i < clouds; i++)
                {
                    Color tint = random.Next(2) == 0 ? Hex("#7C3AED") : Hex("#4338CA");
                    float cx = (float)random.NextDouble() * size;
                    float cy = side ? size * (0.15f + (float)random.NextDouble() * 0.55f) : (float)random.NextDouble() * size;
                    float rx = size * (0.18f + (float)random.NextDouble() * 0.22f);
                    float ry = rx * (0.45f + (float)random.NextDouble() * 0.4f);
                    SoftBlob(g, cx, cy, rx, ry, Color.FromArgb(70, tint));
                }

                Stars(g, random, size, face == "dn" ? 0.15f : 1f, side ? 0.85f : 1f);
                break;
            }

            case "Cyber Sunset":
            {
                Color top = Hex("#140A33"), bottom = Hex("#0D0618");
                if (side)
                {
                    FillVertical(g, rect, (0f, top), (0.42f, Hex("#4A1670")), (0.66f, Hex("#FF2E88")),
                        (0.8f, Hex("#FF7A3D")), (0.87f, Hex("#FFB020")), (0.875f, Hex("#2A0E3D")), (1f, bottom));
                    Stars(g, random, size, 0.35f, 0.4f);

                    if (face == "ft")
                    {
                        // A striped synthwave sun sitting on the horizon.
                        float r = size * 0.17f, cx = size * 0.5f, cy = size * 0.875f - r * 0.55f;
                        var sun = new RectangleF(cx - r, cy - r, r * 2, r * 2);
                        using (var brush = new LinearGradientBrush(sun, Hex("#FFE066"), Hex("#FF2E88"), 90f))
                        {
                            g.FillEllipse(brush, sun);
                        }

                        using var stripe = new SolidBrush(Hex("#FF4F7A"));
                        for (int i = 0; i < 5; i++)
                        {
                            float y = cy + r * (0.1f + i * 0.2f);
                            g.FillRectangle(stripe, cx - r, y, r * 2, Math.Max(1f, r * (0.04f + i * 0.025f)));
                        }

                        using var ground = new SolidBrush(Hex("#2A0E3D"));
                        g.FillRectangle(ground, 0, size * 0.875f, size, size * 0.125f);
                    }
                }
                else if (face == "up")
                {
                    Fill(g, rect, top);
                    Stars(g, random, size, 0.5f, 1f);
                }
                else
                {
                    Fill(g, rect, bottom);
                    using var pen = new Pen(Color.FromArgb(90, Hex("#FF2E88")), Math.Max(1f, size / 256f));
                    int step = Math.Max(8, size / 16);
                    for (int p = 0; p <= size; p += step)
                    {
                        g.DrawLine(pen, p, 0, p, size);
                        g.DrawLine(pen, 0, p, size, p);
                    }
                }

                break;
            }

            case "Pure Void Black":
                Fill(g, rect, Hex("#050508"));
                break;

            default: // "Crisp Daylight Blue"
            {
                Color top = Hex("#1D5FD1");
                if (side) FillVertical(g, rect, (0f, top), (0.6f, Hex("#5AA9F0")), (0.9f, Hex("#CFE9FF")), (1f, Hex("#E8F4FF")));
                else if (face == "up") Radial(g, rect, Hex("#174FB5"), top);
                else Fill(g, rect, Hex("#DCEBFA"));
                break;
            }
        }

        return bitmap;
    }

    private static int StableSeed(string text)
    {
        unchecked
        {
            int hash = (int)2166136261;
            foreach (char c in text) hash = (hash ^ c) * 16777619;
            return hash;
        }
    }

    private static Color Hex(string html) => ColorTranslator.FromHtml(html);

    private static Color Blend(Color a, Color b, float t) => StrapPalette.Blend(a, b, t);

    private static void Fill(Graphics g, Rectangle rect, Color color)
    {
        using var brush = new SolidBrush(color);
        g.FillRectangle(brush, rect);
    }

    private static void FillVertical(Graphics g, Rectangle rect, params (float Position, Color Color)[] stops)
    {
        var area = new Rectangle(rect.X, rect.Y - 1, rect.Width, rect.Height + 2);
        using var brush = new LinearGradientBrush(area, stops[0].Color, stops[^1].Color, 90f)
        {
            InterpolationColors = new ColorBlend
            {
                Colors = stops.Select(s => s.Color).ToArray(),
                Positions = stops.Select(s => s.Position).ToArray()
            }
        };
        g.FillRectangle(brush, rect);
    }

    private static void Radial(Graphics g, Rectangle rect, Color center, Color edge)
    {
        Fill(g, rect, edge);
        using var path = new GraphicsPath();
        float grow = rect.Width * 0.22f;
        path.AddEllipse(rect.X - grow, rect.Y - grow, rect.Width + grow * 2, rect.Height + grow * 2);
        using var brush = new PathGradientBrush(path) { CenterColor = center, SurroundColors = new[] { edge } };
        g.FillRectangle(brush, rect);
    }

    private static void SoftBlob(Graphics g, float cx, float cy, float rx, float ry, Color color)
    {
        using var path = new GraphicsPath();
        path.AddEllipse(cx - rx, cy - ry, rx * 2, ry * 2);
        using var brush = new PathGradientBrush(path)
        {
            CenterColor = color,
            SurroundColors = new[] { Color.FromArgb(0, color) }
        };
        g.FillPath(brush, path);
    }

    /// <summary>A deterministic starfield; heightLimit keeps stars above the horizon (0 to 1).</summary>
    private static void Stars(Graphics g, Random random, int size, float density, float heightLimit)
    {
        int count = (int)(size * size / 2600f * density);
        float scale = Math.Max(1f, size / 512f);

        for (int i = 0; i < count; i++)
        {
            float x = (float)random.NextDouble() * size;
            float y = (float)random.NextDouble() * size * heightLimit;
            int brightness = 120 + random.Next(136);
            float dot = scale * (random.Next(10) == 0 ? 1.8f : 1f);
            Color tint = random.Next(6) == 0 ? Color.FromArgb(brightness, 200, 210, 255) : Color.FromArgb(brightness, 255, 255, 255);

            using var brush = new SolidBrush(tint);
            g.FillEllipse(brush, x, y, dot, dot);
        }
    }
}
