// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace RobloxAccountManager;

/// <summary>
/// v1.7 self-healing for the Roblox UI tint, so a color never gets stuck (for example on Teal)
/// and never compounds, without the user having to press Repair:
///
/// - BuilderIcons fonts: Roblox ships them monochrome (no COLR / CPAL). Every apply, color
///   switch and restore runs ClientThemeFormats.StripColrCpalTables first, so an old color table
///   (from an earlier theme, an older version or an adopted backup) is always removed.
///
/// - PNG icons and logos: a stale tint is judged for the whole Roblox version, not per file,
///   because some of Roblox's own art uses the very same shades as a design (its red alert, Blocked
///   and Muted icons sit exactly on Crimson Red's curve). DetectStaleDesign finds the design whose
///   tint covers at least a quarter of the UI PNGs (a real stuck theme covers about half of them;
///   vanilla art matches any one design in under 5%). Only then are the PNGs carrying that design
///   (85% or more of their colored pixels on its curve black → primary → highlight) put back to
///   neutral grayscale, before the new color is applied and before they are recorded as backups.
///   Designs the tint already recolors (whites, grays and blues: Platinum Silver, Cyber Blue,
///   Ultraviolet) are recolored by the normal mapping and need no neutralizing.
/// Disk-only, pure managed code; anything unreadable is returned unchanged.
/// </summary>
public static class ClientThemeHealing
{
    private const float OnCurveDistance = 14f;
    private const int MinStalePixels = 6;

    /// <summary>A design counts as a stuck theme when its tint covers this share of the UI PNGs.</summary>
    public const int StaleFolderPercent = 25;

    /// <summary>No stale design.</summary>
    public const int None = -1;

    private readonly record struct Curve(float Pr, float Pg, float Pb, float Hr, float Hg, float Hb);

    /// <summary>The designs whose tint output the normal mapping would not recolor again.</summary>
    private static readonly Curve[] StaleCurves = StrapPalette.AccentThemes
        .Where(t => !TintCatchesAgain(t.Primary))
        .Select(t => new Curve(t.Primary.R, t.Primary.G, t.Primary.B, t.Highlight.R, t.Highlight.G, t.Highlight.B))
        .ToArray();

    private static bool TintCatchesAgain(Color c)
    {
        int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
        bool white = c.R > 180 && c.G > 180 && c.B > 180 && max - min < 40;
        bool blue = c.B > c.R + 20 && c.B >= c.G;
        return white || blue;
    }

    /// <summary>The design name for a DetectStaleDesign result (for notes).</summary>
    public static string DesignName(int design) => design >= 0 && design < StaleNames.Length ? StaleNames[design] : "none";

    private static readonly string[] StaleNames = StrapPalette.AccentThemes.Where(t => !TintCatchesAgain(t.Primary)).Select(t => t.Name).ToArray();

    /// <summary>
    /// The bytes as stock Roblox would have them, as far as can be told: icon fonts always lose
    /// COLR/CPAL; a PNG is neutralized only when staleDesign (from DetectStaleDesign) is set.
    /// </summary>
    public static byte[] HealToVanilla(string rel, byte[] bytes, int staleDesign)
    {
        if (ClientThemeSyncManager.IsFont(rel)) return ClientThemeFormats.StripColrCpalTables(bytes);
        if (staleDesign >= 0 && DdsCodec.IsPng(bytes)) return NeutralizeStaleTint(bytes, staleDesign) ?? bytes;
        return bytes;
    }

    /// <summary>The design (index) this one PNG's colored pixels follow, or None.</summary>
    public static int StaleDesignOf(byte[] png)
    {
        try
        {
            using var input = new MemoryStream(png);
            using var bitmap = new Bitmap(input);
            var colors = new List<(byte, byte, byte)>();
            if ((bitmap.PixelFormat & PixelFormat.Indexed) != 0)
            {
                colors.AddRange(bitmap.Palette.Entries.Where(c => c.A >= 64).Select(c => (c.R, c.G, c.B)));
            }
            else
            {
                var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
                BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int length = Math.Abs(data.Stride) * bitmap.Height;
                    var buffer = new byte[length];
                    Marshal.Copy(data.Scan0, buffer, 0, length);
                    for (int i = 0; i + 3 < length; i += 4)
                    {
                        if (buffer[i + 3] >= 64) colors.Add((buffer[i + 2], buffer[i + 1], buffer[i]));
                    }
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }
            }

            return DetectCurve(colors);
        }
        catch
        {
            return None;
        }
    }

    /// <summary>
    /// The design whose tint is stuck on this Roblox version (from the PNGs as they would be
    /// restored: the backup of a tracked file, the live file otherwise), or None.
    /// </summary>
    public static int DetectStaleDesign(IReadOnlyList<Func<byte[]?>> pngSources)
    {
        if (StaleCurves.Length == 0 || pngSources.Count == 0) return None;
        var counts = new int[StaleCurves.Length];
        int pngs = 0;
        Parallel.For(0, pngSources.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) }, i =>
        {
            byte[]? bytes;
            try { bytes = pngSources[i](); }
            catch { return; }
            if (bytes == null || !DdsCodec.IsPng(bytes)) return;
            Interlocked.Increment(ref pngs);
            int d = StaleDesignOf(bytes);
            if (d >= 0) Interlocked.Increment(ref counts[d]);
        });

        int best = None;
        for (int d = 0; d < counts.Length; d++)
        {
            if (best < 0 || counts[d] > counts[best]) best = d;
        }

        return best >= 0 && pngs > 0 && counts[best] >= 20 && counts[best] * 100 / pngs >= StaleFolderPercent ? best : None;
    }

    /// <summary>
    /// A PNG carrying design's tint put back to neutral grayscale (same size, pixel format and
    /// alpha), or null when it does not carry that design's tint.
    /// </summary>
    public static byte[]? NeutralizeStaleTint(byte[] png, int design)
    {
        if (design < 0 || design >= StaleCurves.Length) return null;

        try
        {
            using var input = new MemoryStream(png);
            using var bitmap = new Bitmap(input);
            PixelFormat format = bitmap.PixelFormat;

            if ((format & PixelFormat.Indexed) != 0)
            {
                ColorPalette palette = bitmap.Palette;
                var colors = palette.Entries.Where(c => c.A >= 64).Select(c => (c.R, c.G, c.B)).ToList();
                int curve = DetectCurve(colors);
                if (curve != design) return null;

                for (int i = 0; i < palette.Entries.Length; i++)
                {
                    Color c = palette.Entries[i];
                    byte r = c.R, g = c.G, b = c.B;
                    if (c.A > 0 && Neutralize(ref r, ref g, ref b, StaleCurves[curve])) palette.Entries[i] = Color.FromArgb(c.A, r, g, b);
                }

                bitmap.Palette = palette;
            }
            else
            {
                bool rgb24 = format == PixelFormat.Format24bppRgb;
                PixelFormat lockFormat = rgb24 ? PixelFormat.Format24bppRgb : PixelFormat.Format32bppArgb;
                int bpp = rgb24 ? 3 : 4;
                var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
                BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadWrite, lockFormat);
                try
                {
                    int length = Math.Abs(data.Stride) * bitmap.Height;
                    var buffer = new byte[length];
                    Marshal.Copy(data.Scan0, buffer, 0, length);

                    var colors = new List<(byte, byte, byte)>();
                    for (int y = 0; y < bitmap.Height; y++)
                    {
                        int row = y * Math.Abs(data.Stride);
                        for (int x = 0; x < bitmap.Width; x++)
                        {
                            int i = row + x * bpp;
                            if (bpp == 4 && buffer[i + 3] < 64) continue;
                            colors.Add((buffer[i + 2], buffer[i + 1], buffer[i]));
                        }
                    }

                    int curve = DetectCurve(colors);
                    if (curve != design) return null;

                    for (int y = 0; y < bitmap.Height; y++)
                    {
                        int row = y * Math.Abs(data.Stride);
                        for (int x = 0; x < bitmap.Width; x++)
                        {
                            int i = row + x * bpp;
                            if (bpp == 4 && buffer[i + 3] == 0) continue;
                            byte r = buffer[i + 2], g = buffer[i + 1], b = buffer[i];
                            if (!Neutralize(ref r, ref g, ref b, StaleCurves[curve])) continue;
                            buffer[i] = b;
                            buffer[i + 1] = g;
                            buffer[i + 2] = r;
                        }
                    }

                    Marshal.Copy(buffer, 0, data.Scan0, length);
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }
            }

            using var output = new MemoryStream();
            bitmap.Save(output, ImageFormat.Png);
            return output.ToArray();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The index of the design whose tint the colors carry, or -1.</summary>
    private static int DetectCurve(List<(byte R, byte G, byte B)> colors)
    {
        int saturated = 0;
        var hits = new int[StaleCurves.Length];

        foreach ((byte r, byte g, byte b) in colors)
        {
            int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            if (Lum(r, g, b) < 40f || max - min < 30) continue; // dark, white or gray: no hue to judge
            saturated++;
            for (int k = 0; k < StaleCurves.Length; k++)
            {
                if (OnCurve(r, g, b, StaleCurves[k], out _, out _)) hits[k]++;
            }
        }

        int best = -1;
        for (int k = 0; k < hits.Length; k++)
        {
            if (best < 0 || hits[k] > hits[best]) best = k;
        }

        if (best < 0 || hits[best] < MinStalePixels || saturated == 0) return -1;
        return hits[best] * 100 / saturated >= 85 ? best : -1;
    }

    /// <summary>
    /// Whether the pixel lies on the curve black → primary (t = share of the primary) or
    /// primary → highlight (k = share of the way to the highlight).
    /// </summary>
    private static bool OnCurve(float r, float g, float b, Curve c, out float t, out float k)
    {
        float pp = c.Pr * c.Pr + c.Pg * c.Pg + c.Pb * c.Pb;
        t = pp <= 0 ? 0 : Math.Clamp((r * c.Pr + g * c.Pg + b * c.Pb) / pp, 0f, 1f);
        float d1 = Dist(r, g, b, c.Pr * t, c.Pg * t, c.Pb * t);

        float hr = c.Hr - c.Pr, hg = c.Hg - c.Pg, hb = c.Hb - c.Pb;
        float hh = hr * hr + hg * hg + hb * hb;
        k = hh <= 0 ? 0 : Math.Clamp(((r - c.Pr) * hr + (g - c.Pg) * hg + (b - c.Pb) * hb) / hh, 0f, 1f);
        float d2 = Dist(r, g, b, c.Pr + hr * k, c.Pg + hg * k, c.Pb + hb * k);

        if (d2 <= d1 && d2 <= OnCurveDistance)
        {
            t = 1f;
            return true;
        }

        k = 0f;
        return d1 <= OnCurveDistance && t >= 0.5f;
    }

    /// <summary>
    /// The inverse of the tint mapping, as near as it can be: primary → highlight goes back to
    /// white (180..255), 62%..92% of the primary back to light-gray chrome (140..210), deeper
    /// shades to the darkest gray the tint still recolors. Alpha is never touched.
    /// </summary>
    private static bool Neutralize(ref byte r, ref byte g, ref byte b, Curve c)
    {
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        if (Lum(r, g, b) < 40f || max - min < 12) return false;
        if (!OnCurve(r, g, b, c, out float t, out float k)) return false;

        float v;
        if (t >= 1f && k > 0f) v = 180f + 75f * Math.Clamp((k - 0.2f) / 0.8f, 0f, 1f);
        else if (t >= 0.62f) v = 140f + 70f * Math.Clamp((t - 0.62f) / 0.30f, 0f, 1f);
        else v = 140f;

        if (t >= 1f && k > 0f) v = Math.Max(v, 186f); // stays "white" for the tint
        byte n = (byte)Math.Clamp((int)Math.Round(v), 0, 255);
        r = g = b = n;
        return true;
    }

    private static float Lum(float r, float g, float b) => r * 0.299f + g * 0.587f + b * 0.114f;

    private static float Dist(float r, float g, float b, float r2, float g2, float b2)
    {
        float dr = r - r2, dg = g - g2, db = b - b2;
        return MathF.Sqrt(dr * dr + dg * dg + db * db);
    }
}
