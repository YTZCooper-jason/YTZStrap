namespace RobloxAccountManager;

/// <summary>
/// v1.2: the non-PNG Roblox UI asset formats the client theme can recolor, all disk only:
///
/// - DDS / TEX texture atlases (Roblox's .tex files are plain DDS). The tint works in the
///   compressed domain: for BC1/DXT1, BC2/DXT3 and BC3/DXT5 only the two 5:6:5 color endpoints of
///   each 4x4 block go through the same TintPixel mapping as the PNGs (every texel is a blend of
///   those endpoints, so the whole block follows), and the alpha blocks, the index bits, the
///   header, the dimensions and every mip level / cube face stay byte for byte. Uncompressed
///   32-bit BGRA / RGBA DDS is tinted per pixel, alpha untouched. The output always has exactly
///   the input's length. Premultiplied (DXT2 / DXT4) and other formats are left vanilla.
///
/// - The BuilderIcons icon font (ExtraContent\LuaPackages\...\BuilderIcons\Font\*.ttf): modern
///   Roblox draws its TopBar ("unibar": chat, voice, backpack, leaderboard, menu) and in-game menu
///   icons as glyphs of this font, colored white at run time, so no image tint can reach them. The
///   colorizer adds a one-color COLR v0 + CPAL table (the color-font format Roblox already renders
///   for its own emoji fonts, RobloxEmoji.ttf and TwemojiMozilla.ttf): every outline glyph becomes
///   a single layer of itself in the design color. No outline, metric, cmap or GSUB byte changes;
///   the table directory, table checksums and head.checkSumAdjustment are rebuilt to spec.
/// Pure managed code; every method returns null (leave the file vanilla) instead of throwing.
/// </summary>
public static class ClientThemeFormats
{
    // =====================================================================
    // DDS / TEX
    // =====================================================================

    private enum DdsKind
    {
        None,
        Bc1,
        Bc2,
        Bc3,
        Bgra32,
        Rgba32
    }

    /// <summary>The tinted DDS (same length, header, mips and alpha), or null when nothing changes.</summary>
    public static byte[]? TintDds(byte[] source, in ClientThemeSyncManager.TintColors tint)
    {
        try
        {
            if (!DdsCodec.IsDds(source)) return null;

            (DdsKind kind, int dataOffset) = ReadDdsKind(source);
            if (kind == DdsKind.None || dataOffset >= source.Length) return null;

            byte[] data = (byte[])source.Clone();
            bool changed = false;

            switch (kind)
            {
                case DdsKind.Bc1:
                    for (int o = dataOffset; o + 8 <= data.Length; o += 8) changed |= TintColorBlock(data, o, bc1: true, tint);
                    break;
                case DdsKind.Bc2:
                case DdsKind.Bc3:
                    for (int o = dataOffset; o + 16 <= data.Length; o += 16) changed |= TintColorBlock(data, o + 8, bc1: false, tint);
                    break;
                default:
                    int ri = kind == DdsKind.Bgra32 ? 2 : 0, bi = kind == DdsKind.Bgra32 ? 0 : 2;
                    for (int o = dataOffset; o + 4 <= data.Length; o += 4)
                    {
                        if (data[o + 3] == 0) continue; // fully transparent
                        byte r = data[o + ri], g = data[o + 1], b = data[o + bi];
                        if (!ClientThemeSyncManager.TintPixel(ref r, ref g, ref b, tint)) continue;
                        data[o + ri] = r;
                        data[o + 1] = g;
                        data[o + bi] = b;
                        changed = true;
                    }

                    break;
            }

            return changed ? data : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>A short format name for the audit ("DXT1", "BC3 (DX10)", "BGRA8" ...), or null.</summary>
    public static string? DescribeDds(byte[] head)
    {
        if (!DdsCodec.IsDds(head)) return null;
        (DdsKind kind, _) = ReadDdsKind(head);
        return kind == DdsKind.None ? "unsupported" : kind.ToString().ToUpperInvariant();
    }

    private static (DdsKind Kind, int DataOffset) ReadDdsKind(byte[] d)
    {
        const int header = 128;
        uint pfFlags = BitConverter.ToUInt32(d, 80);
        string fourCC = System.Text.Encoding.ASCII.GetString(d, 84, 4);

        if ((pfFlags & 0x4) != 0)
        {
            switch (fourCC)
            {
                case "DXT1": return (DdsKind.Bc1, header);
                case "DXT3": return (DdsKind.Bc2, header);
                case "DXT5": return (DdsKind.Bc3, header);
                case "DX10" when d.Length >= header + 20:
                    uint dxgi = BitConverter.ToUInt32(d, header);
                    DdsKind kind = dxgi switch
                    {
                        71 or 72 => DdsKind.Bc1,
                        74 or 75 => DdsKind.Bc2,
                        77 or 78 => DdsKind.Bc3,
                        87 or 91 => DdsKind.Bgra32,
                        28 or 29 => DdsKind.Rgba32,
                        _ => DdsKind.None
                    };
                    return (kind, header + 20);
                default:
                    return (DdsKind.None, header); // DXT2 / DXT4 (premultiplied) and others: vanilla
            }
        }

        if ((pfFlags & 0x40) != 0 && BitConverter.ToUInt32(d, 88) == 32)
        {
            uint rMask = BitConverter.ToUInt32(d, 92), gMask = BitConverter.ToUInt32(d, 96), bMask = BitConverter.ToUInt32(d, 100);
            if (gMask != 0x0000FF00) return (DdsKind.None, header);
            if (rMask == 0x00FF0000 && bMask == 0x000000FF) return (DdsKind.Bgra32, header);
            if (rMask == 0x000000FF && bMask == 0x00FF0000) return (DdsKind.Rgba32, header);
        }

        return (DdsKind.None, header);
    }

    /// <summary>
    /// Tints the two endpoints of one color block. BC1 keeps its mode: a 4-color block
    /// (c0 &gt; c1) stays 4-color and a 3-color + transparent block (c0 &lt;= c1) stays 3-color; when the
    /// tint flips their order the endpoints are swapped and the indices remapped to match.
    /// </summary>
    private static bool TintColorBlock(byte[] d, int o, bool bc1, in ClientThemeSyncManager.TintColors tint)
    {
        ushort c0 = BitConverter.ToUInt16(d, o), c1 = BitConverter.ToUInt16(d, o + 2);
        ushort n0 = TintEndpoint(c0, tint), n1 = TintEndpoint(c1, tint);
        if (n0 == c0 && n1 == c1) return false;

        uint indices = BitConverter.ToUInt32(d, o + 4);

        if (bc1)
        {
            if (c0 > c1)
            {
                if (n0 < n1)
                {
                    (n0, n1) = (n1, n0);
                    indices ^= 0x55555555; // 0<->1, 2<->3
                }
                else if (n0 == n1)
                {
                    // Equal endpoints would switch the block to 3-color + transparent mode.
                    if (n0 < ushort.MaxValue) n0++;
                    else n1--;
                }
            }
            else if (n0 > n1)
            {
                (n0, n1) = (n1, n0);
                uint remapped = 0;
                for (int i = 0; i < 16; i++)
                {
                    uint code = (indices >> (i * 2)) & 3;
                    if (code < 2) code ^= 1; // 0<->1; the midpoint (2) and transparent (3) stay
                    remapped |= code << (i * 2);
                }

                indices = remapped;
            }
        }

        BitConverter.TryWriteBytes(d.AsSpan(o, 2), n0);
        BitConverter.TryWriteBytes(d.AsSpan(o + 2, 2), n1);
        BitConverter.TryWriteBytes(d.AsSpan(o + 4, 4), indices);
        return true;
    }

    private static ushort TintEndpoint(ushort c, in ClientThemeSyncManager.TintColors tint)
    {
        int r5 = (c >> 11) & 31, g6 = (c >> 5) & 63, b5 = c & 31;
        byte r = (byte)((r5 << 3) | (r5 >> 2)), g = (byte)((g6 << 2) | (g6 >> 4)), b = (byte)((b5 << 3) | (b5 >> 2));
        if (!ClientThemeSyncManager.TintPixel(ref r, ref g, ref b, tint)) return c;

        return (ushort)(((r * 31 + 127) / 255 << 11) | ((g * 63 + 127) / 255 << 5) | ((b * 31 + 127) / 255));
    }

    // =====================================================================
    // Icon font (COLR v0 + CPAL)
    // =====================================================================

    private readonly record struct SfntTable(string Tag, int Offset, int Length);

    /// <summary>True when the font already has a color table (colored by us or shipped that way).</summary>
    public static bool IsColorFont(byte[] font) =>
        TryReadTables(font, out List<SfntTable> tables) && tables.Any(t => t.Tag is "COLR" or "CPAL");

    /// <summary>
    /// v1.7: Roblox's stock BuilderIcons fonts are monochrome (no COLR or CPAL table). Returns the
    /// font with any COLR and CPAL tables removed: the remaining tables are copied byte for byte,
    /// re-laid out 4-byte aligned, and the table directory (numTables, searchRange, entrySelector,
    /// rangeShift, per-table checksums) and head.checkSumAdjustment are rebuilt to the OpenType
    /// spec. The same array comes back when there is nothing to strip or the font cannot be read.
    /// </summary>
    public static byte[] StripColrCpalTables(byte[] ttfBytes)
    {
        try
        {
            if (!TryReadTables(ttfBytes, out List<SfntTable> tables)) return ttfBytes;
            if (!tables.Any(t => t.Tag is "COLR" or "CPAL")) return ttfBytes;

            var parts = tables.Where(t => t.Tag is not ("COLR" or "CPAL"))
                .Select(t => (t.Tag, Data: ttfBytes.AsSpan(t.Offset, t.Length).ToArray()))
                .ToList();
            if (parts.Count == 0) return ttfBytes;
            parts.Sort((a, b) => string.CompareOrdinal(a.Tag, b.Tag));
            return WriteFont(U32(ttfBytes, 0), parts);
        }
        catch
        {
            return ttfBytes;
        }
    }

    /// <summary>
    /// The font with every outline glyph drawn in color (COLR v0 + CPAL, one palette entry), or
    /// null when the font cannot be read. v1.7: an old color table (an earlier theme, or a backup
    /// an older version captured tinted) is stripped first, so a new color always replaces it.
    /// </summary>
    public static byte[]? ColorizeFont(byte[] font, Color color)
    {
        try
        {
            font = StripColrCpalTables(font);
            if (!TryReadTables(font, out List<SfntTable> tables)) return null;
            if (tables.Any(t => t.Tag is "COLR" or "CPAL")) return null;

            SfntTable? maxp = Find(tables, "maxp");
            if (maxp == null || maxp.Value.Length < 6) return null;
            int numGlyphs = U16(font, maxp.Value.Offset + 4);
            if (numGlyphs < 2) return null;

            List<int> glyphs = OutlineGlyphs(font, tables, numGlyphs);
            if (glyphs.Count == 0) return null;

            byte[] colr = BuildColr(glyphs);
            byte[] cpal = BuildCpal(color);

            var parts = tables.Select(t => (t.Tag, Data: font.AsSpan(t.Offset, t.Length).ToArray())).ToList();
            parts.Add(("COLR", colr));
            parts.Add(("CPAL", cpal));
            parts.Sort((a, b) => string.CompareOrdinal(a.Tag, b.Tag));

            return WriteFont(U32(font, 0), parts);
        }
        catch
        {
            return null;
        }
    }

    private static bool TryReadTables(byte[] font, out List<SfntTable> tables)
    {
        tables = new List<SfntTable>();
        if (font.Length < 12) return false;

        uint version = U32(font, 0);
        if (version is not (0x00010000u or 0x74727565u or 0x4F54544Fu)) return false; // 1.0, 'true', 'OTTO'

        int count = U16(font, 4);
        if (count <= 0 || 12 + count * 16 > font.Length) return false;

        for (int i = 0; i < count; i++)
        {
            int r = 12 + i * 16;
            string tag = System.Text.Encoding.ASCII.GetString(font, r, 4);
            int offset = (int)U32(font, r + 8), length = (int)U32(font, r + 12);
            if (offset < 0 || length < 0 || offset + (long)length > font.Length) return false;
            tables.Add(new SfntTable(tag, offset, length));
        }

        return true;
    }

    private static SfntTable? Find(List<SfntTable> tables, string tag)
    {
        foreach (SfntTable t in tables)
        {
            if (t.Tag == tag) return t;
        }

        return null;
    }

    /// <summary>Glyph ids 1..n-1 that have an outline (every glyph for CFF fonts).</summary>
    private static List<int> OutlineGlyphs(byte[] font, List<SfntTable> tables, int numGlyphs)
    {
        var glyphs = new List<int>();
        SfntTable? head = Find(tables, "head"), loca = Find(tables, "loca"), glyf = Find(tables, "glyf");

        if (head == null || loca == null || glyf == null)
        {
            for (int g = 1; g < numGlyphs; g++) glyphs.Add(g);
            return glyphs;
        }

        bool longOffsets = (short)U16(font, head.Value.Offset + 50) == 1;
        int entry = longOffsets ? 4 : 2;
        if (loca.Value.Length < (numGlyphs + 1) * entry) return glyphs;

        for (int g = 1; g < numGlyphs; g++)
        {
            int p = loca.Value.Offset + g * entry;
            long start = longOffsets ? U32(font, p) : U16(font, p) * 2L;
            long end = longOffsets ? U32(font, p + entry) : U16(font, p + entry) * 2L;
            if (end > start) glyphs.Add(g);
        }

        return glyphs;
    }

    private static byte[] BuildColr(List<int> glyphs)
    {
        int n = glyphs.Count;
        var colr = new byte[14 + n * 6 + n * 4];
        PutU16(colr, 0, 0);                 // version 0
        PutU16(colr, 2, n);                 // numBaseGlyphRecords
        PutU32(colr, 4, 14);                // baseGlyphRecordsOffset
        PutU32(colr, 8, (uint)(14 + n * 6)); // layerRecordsOffset
        PutU16(colr, 12, n);                // numLayerRecords

        for (int i = 0; i < n; i++)
        {
            int b = 14 + i * 6;
            PutU16(colr, b, glyphs[i]); // base glyph (sorted ascending)
            PutU16(colr, b + 2, i);     // first layer
            PutU16(colr, b + 4, 1);     // one layer

            int l = 14 + n * 6 + i * 4;
            PutU16(colr, l, glyphs[i]); // the glyph's own outline...
            PutU16(colr, l + 2, 0);     // ...in palette color 0
        }

        return colr;
    }

    private static byte[] BuildCpal(Color color)
    {
        var cpal = new byte[18];
        PutU16(cpal, 0, 0);  // version 0
        PutU16(cpal, 2, 1);  // numPaletteEntries
        PutU16(cpal, 4, 1);  // numPalettes
        PutU16(cpal, 6, 1);  // numColorRecords
        PutU32(cpal, 8, 14); // colorRecordsArrayOffset
        PutU16(cpal, 12, 0); // colorRecordIndices[0]
        cpal[14] = color.B;
        cpal[15] = color.G;
        cpal[16] = color.R;
        cpal[17] = 255;
        return cpal;
    }

    private static byte[] WriteFont(uint sfntVersion, List<(string Tag, byte[] Data)> parts)
    {
        int count = parts.Count;
        int log2 = (int)Math.Floor(Math.Log2(count));
        int searchRange = (1 << log2) * 16;

        int directory = 12 + count * 16;
        int size = directory + parts.Sum(p => (p.Data.Length + 3) & ~3);
        var output = new byte[size];

        PutU32(output, 0, sfntVersion);
        PutU16(output, 4, count);
        PutU16(output, 6, searchRange);
        PutU16(output, 8, log2);
        PutU16(output, 10, count * 16 - searchRange);

        int offset = directory, headOffset = -1;
        for (int i = 0; i < count; i++)
        {
            (string tag, byte[] data) = parts[i];
            if (tag == "head" && data.Length >= 12)
            {
                data = (byte[])data.Clone();
                PutU32(data, 8, 0); // checkSumAdjustment is computed below
                headOffset = offset;
            }

            Buffer.BlockCopy(data, 0, output, offset, data.Length);

            int r = 12 + i * 16;
            System.Text.Encoding.ASCII.GetBytes(tag, 0, 4, output, r);
            PutU32(output, r + 4, Checksum(output, offset, data.Length));
            PutU32(output, r + 8, (uint)offset);
            PutU32(output, r + 12, (uint)data.Length);
            offset += (data.Length + 3) & ~3;
        }

        if (headOffset >= 0) PutU32(output, headOffset + 8, unchecked(0xB1B0AFBAu - Checksum(output, 0, output.Length)));
        return output;
    }

    private static uint Checksum(byte[] data, int offset, int length)
    {
        uint sum = 0;
        int end = offset + ((length + 3) & ~3);
        for (int i = offset; i < end; i += 4)
        {
            uint word = 0;
            for (int k = 0; k < 4; k++) word = (word << 8) | (i + k < data.Length && i + k < offset + length ? data[i + k] : 0u);
            sum = unchecked(sum + word);
        }

        return sum;
    }

    private static int U16(byte[] d, int o) => (d[o] << 8) | d[o + 1];

    private static uint U32(byte[] d, int o) => ((uint)d[o] << 24) | ((uint)d[o + 1] << 16) | ((uint)d[o + 2] << 8) | d[o + 3];

    private static void PutU16(byte[] d, int o, int v)
    {
        d[o] = (byte)(v >> 8);
        d[o + 1] = (byte)v;
    }

    private static void PutU32(byte[] d, int o, uint v)
    {
        d[o] = (byte)(v >> 24);
        d[o + 1] = (byte)(v >> 16);
        d[o + 2] = (byte)(v >> 8);
        d[o + 3] = (byte)v;
    }
}
