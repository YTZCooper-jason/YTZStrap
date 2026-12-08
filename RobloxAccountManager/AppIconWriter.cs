// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Drawing.Imaging;

namespace RobloxAccountManager;

/// <summary>
/// v1.4: writes the Obsidian Black &amp; Metallic Gold YTZ emblem (YtzEmblem, the same drawing as
/// the sidebar logo and the window/tray icons) as a multi-size Windows .ico: 16, 20, 24, 32, 40,
/// 48, 64 and 128 px as 32-bit BMP frames with alpha, 256 px as a PNG frame (what Explorer uses
/// for large and extra-large icons). YTZStrap.ico in the project is made with
/// "YTZStrap.exe --export-icon=&lt;path&gt;" and embedded as &lt;ApplicationIcon&gt;, so File
/// Explorer, the taskbar, shortcuts and Apps &amp; features show it.
/// </summary>
public static class AppIconWriter
{
    public const string ExportArgument = "--export-icon=";

    public static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

    /// <summary>"--export-icon=&lt;path&gt;": writes the icon and returns true (Program.Main exits).</summary>
    public static bool TryRunExportCommand(string[] args, out int exitCode)
    {
        exitCode = 0;
        string? arg = args.FirstOrDefault(a => a.StartsWith(ExportArgument, StringComparison.OrdinalIgnoreCase));
        if (arg == null) return false;

        try
        {
            string path = Path.GetFullPath(arg[ExportArgument.Length..].Trim('"'));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Write(path, StrapPalette.DefaultAccent);
        }
        catch
        {
            exitCode = 1;
        }

        return true;
    }

    public static void Write(string path, Color accent)
    {
        var frames = new List<(int Size, byte[] Data)>();
        foreach (int size in Sizes)
        {
            using Bitmap bitmap = YtzEmblem.Render(size, accent);
            frames.Add((size, size >= 256 ? EncodePng(bitmap) : EncodeDib(bitmap)));
        }

        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var writer = new BinaryWriter(stream);

        // ICONDIR
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)frames.Count);

        // ICONDIRENTRY x n
        int offset = 6 + 16 * frames.Count;
        foreach ((int size, byte[] data) in frames)
        {
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)0);      // palette
            writer.Write((byte)0);      // reserved
            writer.Write((ushort)1);    // planes
            writer.Write((ushort)32);   // bits per pixel
            writer.Write(data.Length);
            writer.Write(offset);
            offset += data.Length;
        }

        foreach ((_, byte[] data) in frames) writer.Write(data);
    }

    private static byte[] EncodePng(Bitmap bitmap)
    {
        using var buffer = new MemoryStream();
        bitmap.Save(buffer, ImageFormat.Png);
        return buffer.ToArray();
    }

    /// <summary>A 32-bit BGRA DIB (bottom-up) with an all-zero AND mask, as .ico frames store it.</summary>
    private static byte[] EncodeDib(Bitmap bitmap)
    {
        int w = bitmap.Width, h = bitmap.Height;
        int maskStride = ((w + 31) / 32) * 4;

        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);

        // BITMAPINFOHEADER (height covers the XOR image and the AND mask)
        writer.Write(40);
        writer.Write(w);
        writer.Write(h * 2);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0);                      // BI_RGB
        writer.Write(w * h * 4 + maskStride * h);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);

        BitmapData data = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] row = new byte[w * 4];
            for (int y = h - 1; y >= 0; y--)
            {
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                writer.Write(row); // Format32bppArgb is BGRA in memory, which is what a DIB wants.
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        writer.Write(new byte[maskStride * h]);
        return buffer.ToArray();
    }
}
