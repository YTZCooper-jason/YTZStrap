using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace RobloxAccountManager;

/// <summary>Phase 9: what a DDS header says about the image.</summary>
public readonly record struct DdsInfo(int Width, int Height, int MipCount, string FourCC, bool IsUncompressed32);

/// <summary>
/// Phase 9: a small, dependency-free DDS codec for Roblox's sky textures.
///
/// Roblox ships PlatformContent\pc\textures\sky\sky512_*.tex as plain DDS files (on the client
/// this was written against: DXT1, 1024x1024, a full 11-level mip chain, header flags 0xA1007,
/// caps 0x401008). The encoder writes exactly that layout for any size and mip count, so a
/// replacement face is shaped like the file it replaces. The decoder reads DXT1, DXT3, DXT5 and
/// uncompressed 32-bit DDS (top mip only), which is enough for previews and for re-encoding
/// imported packs. Pure managed code; nothing here throws except the documented TryX = false.
/// </summary>
public static class DdsCodec
{
    private const int HeaderSize = 128; // "DDS " + 124-byte header.
    private const uint DdsMagic = 0x20534444; // "DDS "
    private const uint FlagsCompressed = 0x000A1007; // CAPS | HEIGHT | WIDTH | PIXELFORMAT | MIPMAPCOUNT | LINEARSIZE
    private const uint CapsMipmapped = 0x00401008; // COMPLEX | TEXTURE | MIPMAP
    private const uint PfFourCC = 0x4;
    private const uint PfRgb = 0x40;

    public static bool IsDds(ReadOnlySpan<byte> data) =>
        data.Length >= HeaderSize && BitConverter.ToUInt32(data[..4]) == DdsMagic;

    public static bool IsPng(ReadOnlySpan<byte> data) =>
        data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47;

    public static bool TryReadInfo(ReadOnlySpan<byte> data, out DdsInfo info)
    {
        info = default;
        if (!IsDds(data)) return false;

        int height = (int)BitConverter.ToUInt32(data.Slice(12, 4));
        int width = (int)BitConverter.ToUInt32(data.Slice(16, 4));
        int mips = (int)BitConverter.ToUInt32(data.Slice(28, 4));
        uint pfFlags = BitConverter.ToUInt32(data.Slice(80, 4));
        string fourCC = System.Text.Encoding.ASCII.GetString(data.Slice(84, 4)).TrimEnd('\0');
        int rgbBits = (int)BitConverter.ToUInt32(data.Slice(88, 4));

        if (width <= 0 || height <= 0 || width > 16384 || height > 16384) return false;

        info = new DdsInfo(width, height, Math.Max(1, mips),
            (pfFlags & PfFourCC) != 0 ? fourCC : string.Empty,
            (pfFlags & PfFourCC) == 0 && (pfFlags & PfRgb) != 0 && rgbBits == 32);
        return true;
    }

    // =====================================================================
    // Encode (DXT1)
    // =====================================================================

    /// <summary>
    /// image as a DXT1 DDS of width x height with mipCount levels (each half the size of the one
    /// before, down to 1x1, exactly like Roblox's own sky files).
    /// </summary>
    public static byte[] EncodeDxt1(Bitmap image, int width, int height, int mipCount)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        int maxMips = 1 + (int)Math.Floor(Math.Log2(Math.Max(width, height)));
        mipCount = Math.Clamp(mipCount, 1, maxMips);

        byte[] level = ReadPixels(image, width, height);
        int w = width, h = height;

        using var output = new MemoryStream();
        output.Write(BuildHeader(width, height, mipCount));

        for (int mip = 0; mip < mipCount; mip++)
        {
            WriteDxt1Level(output, level, w, h);

            if (mip == mipCount - 1) break;
            (level, w, h) = Downsample(level, w, h);
        }

        return output.ToArray();
    }

    private static byte[] BuildHeader(int width, int height, int mipCount)
    {
        var header = new byte[HeaderSize];
        void Put(int offset, uint value) => BitConverter.TryWriteBytes(header.AsSpan(offset, 4), value);

        Put(0, DdsMagic);
        Put(4, 124);
        Put(8, FlagsCompressed);
        Put(12, (uint)height);
        Put(16, (uint)width);
        Put(20, (uint)(Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * 8)); // linear size of mip 0
        Put(24, 0);
        Put(28, (uint)mipCount);
        // 44..75: reserved.
        Put(76, 32);       // pixel format size
        Put(80, PfFourCC); // pixel format flags
        header[84] = (byte)'D';
        header[85] = (byte)'X';
        header[86] = (byte)'T';
        header[87] = (byte)'1';
        Put(108, CapsMipmapped);
        return header;
    }

    /// <summary>The image scaled to width x height as top-down BGRA bytes.</summary>
    private static byte[] ReadPixels(Bitmap image, int width, int height)
    {
        using var scaled = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(scaled))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;

            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY); // no dark seams at the edges
            g.DrawImage(image, new Rectangle(0, 0, width, height), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
        }

        BitmapData data = scaled.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * width * 4, width * 4);
            }

            return pixels;
        }
        finally
        {
            scaled.UnlockBits(data);
        }
    }

    private static (byte[] Pixels, int Width, int Height) Downsample(byte[] src, int w, int h)
    {
        int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
        var dst = new byte[nw * nh * 4];

        for (int y = 0; y < nh; y++)
        {
            int y0 = Math.Min(h - 1, y * 2), y1 = Math.Min(h - 1, y * 2 + 1);
            for (int x = 0; x < nw; x++)
            {
                int x0 = Math.Min(w - 1, x * 2), x1 = Math.Min(w - 1, x * 2 + 1);
                for (int c = 0; c < 4; c++)
                {
                    int sum = src[(y0 * w + x0) * 4 + c] + src[(y0 * w + x1) * 4 + c] +
                              src[(y1 * w + x0) * 4 + c] + src[(y1 * w + x1) * 4 + c];
                    dst[(y * nw + x) * 4 + c] = (byte)((sum + 2) / 4);
                }
            }
        }

        return (dst, nw, nh);
    }

    private static void WriteDxt1Level(Stream output, byte[] pixels, int w, int h)
    {
        int blocksX = Math.Max(1, (w + 3) / 4), blocksY = Math.Max(1, (h + 3) / 4);
        Span<byte> block = stackalloc byte[8];
        Span<int> r = stackalloc int[16];
        Span<int> g = stackalloc int[16];
        Span<int> b = stackalloc int[16];

        for (int by = 0; by < blocksY; by++)
        {
            for (int bx = 0; bx < blocksX; bx++)
            {
                for (int i = 0; i < 16; i++)
                {
                    int px = Math.Min(w - 1, bx * 4 + (i & 3));
                    int py = Math.Min(h - 1, by * 4 + (i >> 2));
                    int o = (py * w + px) * 4;
                    b[i] = pixels[o];
                    g[i] = pixels[o + 1];
                    r[i] = pixels[o + 2];
                }

                EncodeBlock(r, g, b, block);
                output.Write(block);
            }
        }
    }

    /// <summary>One 4x4 DXT1 block (opaque 4-color mode): bounding-box endpoints, inset by 1/16.</summary>
    private static void EncodeBlock(ReadOnlySpan<int> r, ReadOnlySpan<int> g, ReadOnlySpan<int> b, Span<byte> block)
    {
        int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0;
        for (int i = 0; i < 16; i++)
        {
            minR = Math.Min(minR, r[i]); maxR = Math.Max(maxR, r[i]);
            minG = Math.Min(minG, g[i]); maxG = Math.Max(maxG, g[i]);
            minB = Math.Min(minB, b[i]); maxB = Math.Max(maxB, b[i]);
        }

        int insetR = (maxR - minR) >> 4, insetG = (maxG - minG) >> 4, insetB = (maxB - minB) >> 4;
        ushort c0 = Pack565(maxR - insetR, maxG - insetG, maxB - insetB);
        ushort c1 = Pack565(minR + insetR, minG + insetG, minB + insetB);

        if (c0 < c1) (c0, c1) = (c1, c0);

        uint indices = 0;
        if (c0 != c1)
        {
            Span<int> pr = stackalloc int[4];
            Span<int> pg = stackalloc int[4];
            Span<int> pb = stackalloc int[4];
            Unpack565(c0, out pr[0], out pg[0], out pb[0]);
            Unpack565(c1, out pr[1], out pg[1], out pb[1]);
            pr[2] = (2 * pr[0] + pr[1]) / 3; pg[2] = (2 * pg[0] + pg[1]) / 3; pb[2] = (2 * pb[0] + pb[1]) / 3;
            pr[3] = (pr[0] + 2 * pr[1]) / 3; pg[3] = (pg[0] + 2 * pg[1]) / 3; pb[3] = (pb[0] + 2 * pb[1]) / 3;

            for (int i = 0; i < 16; i++)
            {
                int best = 0, bestDistance = int.MaxValue;
                for (int p = 0; p < 4; p++)
                {
                    int dr = r[i] - pr[p], dg = g[i] - pg[p], db = b[i] - pb[p];
                    int distance = dr * dr * 3 + dg * dg * 4 + db * db * 2; // rough luminance weighting
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = p;
                    }
                }

                indices |= (uint)best << (i * 2);
            }
        }

        BitConverter.TryWriteBytes(block[..2], c0);
        BitConverter.TryWriteBytes(block.Slice(2, 2), c1);
        BitConverter.TryWriteBytes(block.Slice(4, 4), indices);
    }

    private static ushort Pack565(int r, int g, int b) =>
        (ushort)(((Math.Clamp(r, 0, 255) * 31 + 127) / 255 << 11) |
                 ((Math.Clamp(g, 0, 255) * 63 + 127) / 255 << 5) |
                 ((Math.Clamp(b, 0, 255) * 31 + 127) / 255));

    private static void Unpack565(ushort c, out int r, out int g, out int b)
    {
        int r5 = (c >> 11) & 31, g6 = (c >> 5) & 63, b5 = c & 31;
        r = (r5 << 3) | (r5 >> 2);
        g = (g6 << 2) | (g6 >> 4);
        b = (b5 << 3) | (b5 >> 2);
    }

    // =====================================================================
    // Decode (top mip only)
    // =====================================================================

    /// <summary>The top mip of a DXT1/DXT3/DXT5 or uncompressed 32-bit DDS, or null.</summary>
    public static Bitmap? TryDecode(byte[] data)
    {
        if (!TryReadInfo(data, out DdsInfo info)) return null;

        try
        {
            int w = info.Width, h = info.Height;
            var pixels = new byte[w * h * 4];
            int offset = HeaderSize;

            switch (info.FourCC)
            {
                case "DXT1":
                    DecodeBlocks(data, offset, w, h, 8, pixels, DecodeDxt1Block);
                    break;
                case "DXT3":
                    DecodeBlocks(data, offset, w, h, 16, pixels, DecodeDxt3Block);
                    break;
                case "DXT5":
                    DecodeBlocks(data, offset, w, h, 16, pixels, DecodeDxt5Block);
                    break;
                default:
                    if (!info.IsUncompressed32 || data.Length < offset + w * h * 4) return null;
                    uint rMask = BitConverter.ToUInt32(data, 92);
                    bool rgba = rMask == 0x000000FF; // otherwise BGRA (0x00FF0000)
                    for (int i = 0; i < w * h; i++)
                    {
                        int s = offset + i * 4, d = i * 4;
                        pixels[d] = data[s + (rgba ? 2 : 0)];
                        pixels[d + 1] = data[s + 1];
                        pixels[d + 2] = data[s + (rgba ? 0 : 2)];
                        pixels[d + 3] = 255;
                    }

                    break;
            }

            var bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            BitmapData bits = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(pixels, y * w * 4, bits.Scan0 + y * bits.Stride, w * 4);
                }
            }
            finally
            {
                bitmap.UnlockBits(bits);
            }

            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private delegate void BlockDecoder(byte[] data, int offset, Span<uint> outPixels);

    private static void DecodeBlocks(byte[] data, int offset, int w, int h, int blockSize, byte[] pixels, BlockDecoder decode)
    {
        int blocksX = Math.Max(1, (w + 3) / 4), blocksY = Math.Max(1, (h + 3) / 4);
        Span<uint> block = stackalloc uint[16];

        for (int by = 0; by < blocksY; by++)
        {
            for (int bx = 0; bx < blocksX; bx++)
            {
                int o = offset + (by * blocksX + bx) * blockSize;
                if (o + blockSize > data.Length) return;

                decode(data, o, block);
                for (int i = 0; i < 16; i++)
                {
                    int px = bx * 4 + (i & 3), py = by * 4 + (i >> 2);
                    if (px >= w || py >= h) continue;
                    BitConverter.TryWriteBytes(pixels.AsSpan((py * w + px) * 4, 4), block[i]);
                }
            }
        }
    }

    private static void DecodeColorBlock(byte[] data, int o, Span<uint> outPixels, bool allowTransparent)
    {
        ushort c0 = BitConverter.ToUInt16(data, o), c1 = BitConverter.ToUInt16(data, o + 2);
        uint bits = BitConverter.ToUInt32(data, o + 4);
        Unpack565(c0, out int r0, out int g0, out int b0);
        Unpack565(c1, out int r1, out int g1, out int b1);

        Span<uint> palette = stackalloc uint[4];
        palette[0] = Argb(255, r0, g0, b0);
        palette[1] = Argb(255, r1, g1, b1);

        if (c0 > c1 || !allowTransparent)
        {
            palette[2] = Argb(255, (2 * r0 + r1) / 3, (2 * g0 + g1) / 3, (2 * b0 + b1) / 3);
            palette[3] = Argb(255, (r0 + 2 * r1) / 3, (g0 + 2 * g1) / 3, (b0 + 2 * b1) / 3);
        }
        else
        {
            palette[2] = Argb(255, (r0 + r1) / 2, (g0 + g1) / 2, (b0 + b1) / 2);
            palette[3] = 0; // transparent black
        }

        for (int i = 0; i < 16; i++)
        {
            outPixels[i] = palette[(int)((bits >> (i * 2)) & 3)];
        }
    }

    private static void DecodeDxt1Block(byte[] data, int o, Span<uint> outPixels) => DecodeColorBlock(data, o, outPixels, true);

    private static void DecodeDxt3Block(byte[] data, int o, Span<uint> outPixels)
    {
        DecodeColorBlock(data, o + 8, outPixels, false);
        ulong alpha = BitConverter.ToUInt64(data, o);
        for (int i = 0; i < 16; i++)
        {
            uint a = (uint)((alpha >> (i * 4)) & 0xF) * 17;
            outPixels[i] = (outPixels[i] & 0x00FFFFFF) | (a << 24);
        }
    }

    private static void DecodeDxt5Block(byte[] data, int o, Span<uint> outPixels)
    {
        DecodeColorBlock(data, o + 8, outPixels, false);

        int a0 = data[o], a1 = data[o + 1];
        Span<int> alphas = stackalloc int[8];
        alphas[0] = a0;
        alphas[1] = a1;
        if (a0 > a1)
        {
            for (int i = 1; i < 7; i++) alphas[i + 1] = ((7 - i) * a0 + i * a1) / 7;
        }
        else
        {
            for (int i = 1; i < 5; i++) alphas[i + 1] = ((5 - i) * a0 + i * a1) / 5;
            alphas[6] = 0;
            alphas[7] = 255;
        }

        ulong bits = 0;
        for (int i = 0; i < 6; i++) bits |= (ulong)data[o + 2 + i] << (8 * i);

        for (int i = 0; i < 16; i++)
        {
            uint a = (uint)alphas[(int)((bits >> (i * 3)) & 7)];
            outPixels[i] = (outPixels[i] & 0x00FFFFFF) | (a << 24);
        }
    }

    private static uint Argb(int a, int r, int g, int b) => (uint)((a << 24) | (r << 16) | (g << 8) | b);
}
