// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;

namespace RobloxAccountManager;

/// <summary>v1.6: one crosshair design (saved as StrapData\Crosshair\crosshair.json).</summary>
public sealed class CrosshairDesign
{
    public string Shape { get; set; } = CrosshairDesigner.Vanilla;
    /// <summary>"#RRGGBB", or empty for the active theme's accent.</summary>
    public string Color { get; set; } = string.Empty;
    /// <summary>Overall reticle size in pixels of the 64 x 64 canvas (8-60).</summary>
    public int Size { get; set; } = 22;
    /// <summary>Stroke width in pixels (1-8).</summary>
    public int Thickness { get; set; } = 2;
    /// <summary>Also replace the normal arrow cursor (off by default).</summary>
    public bool AlsoArrow { get; set; }

    public CrosshairDesign Clone() => (CrosshairDesign)MemberwiseClone();
}

/// <summary>
/// v1.6: Shift-Lock Crosshair &amp; Reticle Designer. Draws crisp 64 x 64 transparent PNG reticles
/// (Dot, Classic Cross, Open Cross, Circle Ring, Gold Diamond) and swaps them in for Roblox's
/// mouse-lock cursor: content\textures\MouseLockedCursor.png and, where a Roblox version ships it,
/// content\textures\Cursors\KeyboardMouse\MouseLockedCursor.png. Optionally the arrow cursor too
/// (both of its locations), unless a Mods quick slot already owns the arrow.
/// Backups: StrapData\ModsBackup\crosshair\ (see DiskSwapManager). The Roblox UI tint leaves these
/// files alone while a crosshair owns them (ClientThemeSyncManager.IsOwnedByMods).
/// </summary>
public sealed class CrosshairDesigner : DiskSwapManager
{
    public const string Vanilla = "Vanilla";
    public const string Dot = "Dot";
    public const string ClassicCross = "Classic Cross";
    public const string OpenCross = "Open Cross";
    public const string CircleRing = "Circle Ring";
    public const string GoldDiamond = "Gold Diamond";
    public const string BackupSub = "crosshair";
    public const string FolderName = "Crosshair";
    public const int CanvasSize = 64;
    private const string DesignFileName = "crosshair.json";

    public static readonly IReadOnlyList<string> Shapes = new[] { Vanilla, Dot, ClassicCross, OpenCross, CircleRing, GoldDiamond };

    public static readonly IReadOnlyList<string> MouseLockTargets = new[]
    {
        Path.Combine("content", "textures", "MouseLockedCursor.png"),
        Path.Combine("content", "textures", "Cursors", "KeyboardMouse", "MouseLockedCursor.png")
    };

    public static readonly IReadOnlyList<string> ArrowTargets = new[]
    {
        Path.Combine("content", "textures", "Cursors", "KeyboardMouse", "ArrowCursor.png"),
        Path.Combine("content", "textures", "ArrowCursor.png")
    };

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly Func<Color> _themeAccent;
    private readonly Func<bool> _arrowSlotInUse;

    public CrosshairDesigner(string dataFolder, Func<Color> themeAccent, Func<bool> arrowSlotInUse)
        : base(dataFolder, BackupSub, "Crosshair")
    {
        _themeAccent = themeAccent;
        _arrowSlotInUse = arrowSlotInUse;
    }

    public string Folder => Path.Combine(DataFolder, FolderName);

    public CrosshairDesign Design
    {
        get => LoadDesign(DataFolder);
        set
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(Path.Combine(Folder, DesignFileName), JsonSerializer.Serialize(Normalize(value), JsonOptions), new UTF8Encoding(false));
            }
            catch
            {
                // Not remembered; the apply still runs.
            }
        }
    }

    public static CrosshairDesign LoadDesign(string dataFolder)
    {
        try
        {
            string path = Path.Combine(dataFolder, FolderName, DesignFileName);
            if (File.Exists(path)) return Normalize(JsonSerializer.Deserialize<CrosshairDesign>(File.ReadAllText(path)) ?? new CrosshairDesign());
        }
        catch
        {
            // Default design.
        }

        return new CrosshairDesign();
    }

    public static CrosshairDesign Normalize(CrosshairDesign design)
    {
        CrosshairDesign d = design.Clone();
        if (!Shapes.Contains(d.Shape)) d.Shape = Vanilla;
        d.Size = Math.Clamp(d.Size, 8, 60);
        d.Thickness = Math.Clamp(d.Thickness, 1, 8);
        d.Color = TryParseColor(d.Color, out Color c) ? ToHex(c) : string.Empty;
        return d;
    }

    /// <summary>The colour a design draws with (its own, or the theme accent; Gold by default).</summary>
    public Color ResolveColor(CrosshairDesign design) =>
        TryParseColor(design.Color, out Color c) ? c : SafeAccent();

    private Color SafeAccent()
    {
        try
        {
            Color c = _themeAccent();
            return c.A == 0 ? StrapPalette.DefaultAccent : Color.FromArgb(255, c);
        }
        catch
        {
            return StrapPalette.DefaultAccent;
        }
    }

    public override string SelectionKey
    {
        get
        {
            CrosshairDesign d = Design;
            if (d.Shape == Vanilla) return Vanilla;
            return d.Shape + " " + d.Size + "px/" + d.Thickness + " " + ToHex(ResolveColor(d)) + (d.AlsoArrow ? " +arrow" : string.Empty);
        }
    }

    public override bool SelectionIsVanilla => Design.Shape == Vanilla;

    /// <summary>For the Roblox UI tint: true while a crosshair owns rel.</summary>
    public static bool OwnsTarget(string dataFolder, string rel) =>
        (MouseLockTargets.Contains(rel, StringComparer.OrdinalIgnoreCase) || ArrowTargets.Contains(rel, StringComparer.OrdinalIgnoreCase)) &&
        LoadDesign(dataFolder).Shape != Vanilla &&
        DiskSwapManager.OwnsTarget(dataFolder, BackupSub, rel);

    protected override IEnumerable<string> TargetsFor(string versionFolder)
    {
        CrosshairDesign d = Design;
        IEnumerable<string> targets = MouseLockTargets;
        if (d.AlsoArrow && !SafeArrowSlotInUse()) targets = targets.Concat(ArrowTargets);
        return targets;
    }

    private bool SafeArrowSlotInUse()
    {
        try
        {
            return _arrowSlotInUse();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True when the arrow option is on but a Mods quick slot owns the arrow cursor.</summary>
    public bool ArrowBlockedBySlot => Design.AlsoArrow && SafeArrowSlotInUse();

    protected override void Render(string rel, string vanilla, string output)
    {
        CrosshairDesign d = Design;
        using Bitmap bitmap = RenderReticle(d, ResolveColor(d));

        // v1.9: exactly the vanilla cursor's pixel size (64x64 / 32x32 ...) in 32bppArgb PNG.
        using var encoded = new MemoryStream();
        bitmap.Save(encoded, ImageFormat.Png);
        Size? size = CursorTexture.TryReadSize(File.Exists(vanilla) ? File.ReadAllBytes(vanilla) : null);
        File.WriteAllBytes(output, CursorTexture.NormalizePng(encoded.ToArray(), size));
    }

    /// <summary>Draws a design on a transparent 64 x 64 canvas, centred (Roblox centres cursor images).</summary>
    public static Bitmap RenderReticle(CrosshairDesign design, Color color)
    {
        CrosshairDesign d = Normalize(design);
        var bitmap = new Bitmap(CanvasSize, CanvasSize, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bitmap);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        float c = CanvasSize / 2f;
        float r = d.Size / 2f;
        float t = d.Thickness;
        Color main = Color.FromArgb(255, color);
        Color outline = Color.FromArgb(170, 0, 0, 0);

        // A thin dark outline under every stroke keeps the reticle visible on bright scenes.
        void Stroke(Action<Pen> draw)
        {
            using (var under = new Pen(outline, t + 2) { StartCap = LineCap.Flat, EndCap = LineCap.Flat, LineJoin = LineJoin.Miter }) draw(under);
            using (var pen = new Pen(main, t) { StartCap = LineCap.Flat, EndCap = LineCap.Flat, LineJoin = LineJoin.Miter }) draw(pen);
        }

        void Fill(Action<Brush> draw, Action<Pen> edge)
        {
            using (var under = new Pen(outline, 2)) edge(under);
            using (var brush = new SolidBrush(main)) draw(brush);
        }

        switch (d.Shape)
        {
            case Dot:
            {
                float dr = Math.Max(1.5f, Math.Min(r, t * 1.6f + 1));
                var rect = new RectangleF(c - dr, c - dr, dr * 2, dr * 2);
                Fill(b => g.FillEllipse(b, rect), p => g.DrawEllipse(p, rect));
                break;
            }
            case ClassicCross:
                Stroke(p =>
                {
                    g.DrawLine(p, c - r, c, c + r, c);
                    g.DrawLine(p, c, c - r, c, c + r);
                });
                break;
            case OpenCross:
            {
                float gap = Math.Max(2, r * 0.35f);
                Stroke(p =>
                {
                    g.DrawLine(p, c - r, c, c - gap, c);
                    g.DrawLine(p, c + gap, c, c + r, c);
                    g.DrawLine(p, c, c - r, c, c - gap);
                    g.DrawLine(p, c, c + gap, c, c + r);
                });
                float dot = Math.Max(1, t / 2f);
                var centre = new RectangleF(c - dot, c - dot, dot * 2, dot * 2);
                Fill(b => g.FillEllipse(b, centre), p => g.DrawEllipse(p, centre));
                break;
            }
            case CircleRing:
            {
                float rr = Math.Max(3, r - t / 2f);
                Stroke(p => g.DrawEllipse(p, c - rr, c - rr, rr * 2, rr * 2));
                float dot = Math.Max(1, t / 2f);
                var centre = new RectangleF(c - dot, c - dot, dot * 2, dot * 2);
                Fill(b => g.FillEllipse(b, centre), p => g.DrawEllipse(p, centre));
                break;
            }
            case GoldDiamond:
            {
                float dr = Math.Max(3, r - t / 2f);
                PointF[] diamond = { new(c, c - dr), new(c + dr, c), new(c, c + dr), new(c - dr, c) };
                Stroke(p => g.DrawPolygon(p, diamond));
                float inner = Math.Max(1.5f, dr * 0.28f);
                PointF[] core = { new(c, c - inner), new(c + inner, c), new(c, c + inner), new(c - inner, c) };
                Fill(b => g.FillPolygon(b, core), p => g.DrawPolygon(p, core));
                break;
            }
        }

        return bitmap;
    }

    public static bool TryParseColor(string? text, out Color color)
    {
        color = Color.Empty;
        string s = (text ?? string.Empty).Trim().TrimStart('#');
        if (s.Length != 6 || !int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out int rgb)) return false;
        color = Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        return true;
    }

    public static string ToHex(Color c) => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
}

/// <summary>
/// v1.9: the exact native cursor texture format. Roblox's cursor loader expects
/// ArrowCursor.png, ArrowFarCursor.png and MouseLockedCursor.png (content\textures\ and
/// content\textures\Cursors\KeyboardMouse\) at the vanilla file's pixel size (64x64 / 32x32) as
/// 8-bit RGBA (32bppArgb) PNGs. A texture of another size or format makes the loader fall back,
/// which showed up as the cursor hitching on launch. Every cursor YTZStrap writes (Mods quick
/// slots, the crosshair designer and the Roblox UI tint) goes through NormalizePng.
/// </summary>
public static class CursorTexture
{
    public const int DefaultSize = 64;

    private static readonly HashSet<string> CursorFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "ArrowCursor.png", "ArrowFarCursor.png", "MouseLockedCursor.png"
    };

    /// <summary>True for a cursor texture path (relative to the version or content folder).</summary>
    public static bool IsCursorRel(string rel) =>
        CursorFiles.Contains(Path.GetFileName(rel)) ||
        rel.Replace('/', '\\').Contains(@"textures\Cursors\", StringComparison.OrdinalIgnoreCase) &&
        rel.EndsWith(".png", StringComparison.OrdinalIgnoreCase);

    /// <summary>The pixel size of a PNG, or null when it cannot be read.</summary>
    public static Size? TryReadSize(byte[]? png)
    {
        if (png == null || png.Length == 0 || !DdsCodec.IsPng(png)) return null;
        try
        {
            using var stream = new MemoryStream(png);
            using Image image = Image.FromStream(stream, false, false);
            return image.Size;
        }
        catch
        {
            return null;
        }
    }

    public static Size? TryReadSize(string path)
    {
        try
        {
            return File.Exists(path) ? TryReadSize(File.ReadAllBytes(path)) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// png re-encoded as a 32bppArgb PNG of exactly size (the vanilla cursor's size; the image's
    /// own size when null), scaled with high-quality bicubic filtering and transparent padding.
    /// Returns png unchanged when it already matches or cannot be decoded.
    /// </summary>
    public static byte[] NormalizePng(byte[] png, Size? size)
    {
        try
        {
            using var input = new MemoryStream(png);
            using var source = new Bitmap(input);
            Size target = size is { Width: > 0, Height: > 0 } s ? s : source.Size;

            if (source.Size == target && source.PixelFormat == PixelFormat.Format32bppArgb) return png;

            using var output = new Bitmap(target.Width, target.Height, PixelFormat.Format32bppArgb);
            output.SetResolution(96, 96);
            using (Graphics g = Graphics.FromImage(output))
            {
                g.Clear(Color.Transparent);
                g.CompositingMode = CompositingMode.SourceOver;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.InterpolationMode = source.Size == target ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.None;

                using var attributes = new ImageAttributes();
                attributes.SetWrapMode(WrapMode.TileFlipXY); // no dark fringe at the edges
                g.DrawImage(source, new Rectangle(0, 0, target.Width, target.Height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
            }

            using var encoded = new MemoryStream();
            output.Save(encoded, ImageFormat.Png);
            return encoded.ToArray();
        }
        catch
        {
            return png;
        }
    }
}
