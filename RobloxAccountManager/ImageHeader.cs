using System.Buffers.Binary;

namespace RobloxAccountManager;

/// <summary>
/// Phase 5: reads an image's width and height from its PNG, BMP or JPEG header without
/// decoding it (used by the potato savings estimate). Never throws.
/// </summary>
internal static class ImageHeader
{
    public static bool TryReadSize(string path, out int width, out int height)
    {
        width = 0;
        height = 0;

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> head = stackalloc byte[26];
            int read = stream.Read(head);
            if (read < 10) return false;

            // PNG: signature, then the IHDR chunk (width and height big-endian at 16 and 20).
            if (read >= 24 && head[0] == 0x89 && head[1] == (byte)'P' && head[2] == (byte)'N' && head[3] == (byte)'G')
            {
                width = BinaryPrimitives.ReadInt32BigEndian(head.Slice(16, 4));
                height = BinaryPrimitives.ReadInt32BigEndian(head.Slice(20, 4));
                return Valid(width, height);
            }

            // BMP: "BM", BITMAPINFOHEADER width and height little-endian at 18 and 22.
            if (read >= 26 && head[0] == (byte)'B' && head[1] == (byte)'M')
            {
                width = BinaryPrimitives.ReadInt32LittleEndian(head.Slice(18, 4));
                height = Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(head.Slice(22, 4)));
                return Valid(width, height);
            }

            // JPEG: walk the markers to the first SOFn frame header.
            if (head[0] == 0xFF && head[1] == 0xD8)
            {
                stream.Position = 2;
                return TryReadJpeg(stream, out width, out height);
            }
        }
        catch
        {
            // Unreadable.
        }

        width = 0;
        height = 0;
        return false;
    }

    private static bool TryReadJpeg(Stream stream, out int width, out int height)
    {
        width = 0;
        height = 0;
        Span<byte> buffer = stackalloc byte[7];

        for (int guard = 0; guard < 512; guard++)
        {
            int b = stream.ReadByte();
            while (b == 0xFF) b = stream.ReadByte();
            if (b < 0) return false;

            int marker = b;
            if (marker == 0xD9 || marker == 0xDA) return false; // End of image or start of scan.
            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7)) continue; // No length.

            if (stream.Read(buffer[..2]) != 2) return false;
            int length = BinaryPrimitives.ReadUInt16BigEndian(buffer[..2]);
            if (length < 2) return false;

            bool sof = marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC;
            if (sof)
            {
                if (stream.Read(buffer[..5]) != 5) return false;
                height = BinaryPrimitives.ReadUInt16BigEndian(buffer.Slice(1, 2));
                width = BinaryPrimitives.ReadUInt16BigEndian(buffer.Slice(3, 2));
                return Valid(width, height);
            }

            stream.Seek(length - 2, SeekOrigin.Current);
        }

        return false;
    }

    private static bool Valid(int width, int height) =>
        width > 0 && height > 0 && width <= 16384 && height <= 16384;
}
