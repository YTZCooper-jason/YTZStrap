// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>
/// v1.6: a small, spec-conformant Ogg Vorbis I encoder for the Sound Pack Studio presets, so the
/// sounds YTZStrap writes into Roblox's .ogg slots are real Ogg Vorbis streams (the same format as
/// Roblox's own ouch.ogg), not WAV data under an .ogg name.
///
/// The stream is deliberately simple, and every part of it is a plain Vorbis I feature that all
/// decoders support (libvorbis, FFmpeg, stb_vorbis, FMOD, NVorbis):
///   - mono, 512-sample blocks (one mode, blockflag 0, the standard Vorbis power-sine window);
///   - floor type 1 with only its two end posts: a flat spectral floor per block;
///   - residue type 1, 16-wide partitions, one class, one 256-entry scalar codebook with equal
///     8-bit codewords holding the integers -128..127 (no Huffman trees to get wrong);
///   - silent blocks are sent as "floor unused" (2 bits).
/// Each block's MDCT coefficients are divided by the floor (chosen from the floor1 dB table so the
/// loudest coefficient lands near ±127) and rounded: 30-45 dB signal-to-noise on the presets,
/// plenty for short game sound effects. The bit rate is roughly 8 bits per sample before Ogg
/// framing, so a one-second 44.1 kHz clip is about 45 KB.
/// </summary>
public static class VorbisEncoder
{
    private const int BlockExponent = 9;
    private const int BlockSize = 1 << BlockExponent;   // 512 samples per block
    private const int Half = BlockSize / 2;              // 256 coefficients / hop
    private const int PartitionSize = 16;
    private const int ValueEntries = 256;                // -128 .. 127
    private const int ValueBits = 8;
    private const int ValueMin = -128;
    private const int MaxQuant = 127;

    /// <summary>floor1_inverse_dB_table from the Vorbis I specification (section 10.1).</summary>
    private static readonly float[] FloorTable = BuildFloorTable();

    private static readonly double[] Window = BuildWindow();

    /// <summary>Encodes mono PCM (-1..1) as an Ogg Vorbis file.</summary>
    public static byte[] EncodeMono(float[] pcm, int sampleRate, string comment = "YTZStrap Sound Pack Studio")
    {
        if (sampleRate is < 8000 or > 192000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        pcm ??= Array.Empty<float>();

        int serial = unchecked((int)(0x59545A00u ^ (uint)pcm.Length ^ (uint)sampleRate));
        var ogg = new OggWriter(serial);

        ogg.AddPacket(IdentificationHeader(sampleRate), granule: 0, flushAfter: true);
        ogg.AddPacket(CommentHeader(comment), granule: 0, flushAfter: false);
        ogg.AddPacket(SetupHeader(), granule: 0, flushAfter: true); // Audio must start on a new page.

        int length = pcm.Length;
        int blocks = (length + Half - 1) / Half + 1;
        var frame = new double[BlockSize];
        var coefficients = new double[Half];

        for (int j = 0; j < blocks; j++)
        {
            int start = (j - 1) * Half;
            for (int n = 0; n < BlockSize; n++)
            {
                int index = start + n;
                frame[n] = index >= 0 && index < length ? pcm[index] * Window[n] : 0;
            }

            ForwardMdct(frame, coefficients);

            long granule = Math.Min((long)j * Half, length);
            bool last = j == blocks - 1;
            ogg.AddPacket(AudioPacket(coefficients), last ? length : granule, flushAfter: last, endOfStream: last);
        }

        return ogg.ToArray();
    }

    /// <summary>
    /// Decodes a stream this encoder wrote (its setup header must match byte for byte), so the
    /// app can preview a preset even though Windows has no Vorbis decoder. Any other Ogg file
    /// returns false. Exact inverse of EncodeMono, apart from the quantization.
    /// </summary>
    public static bool TryDecodeOwn(byte[] ogg, out float[] pcm, out int sampleRate)
    {
        pcm = Array.Empty<float>();
        sampleRate = 0;
        try
        {
            var packets = new List<byte[]>();
            var current = new List<byte>();
            long lastGranule = 0;
            int pos = 0;
            while (pos + 27 <= ogg.Length)
            {
                if (ogg[pos] != 'O' || ogg[pos + 1] != 'g' || ogg[pos + 2] != 'g' || ogg[pos + 3] != 'S') return false;
                lastGranule = BitConverter.ToInt64(ogg, pos + 6);
                int segments = ogg[pos + 26];
                int body = pos + 27 + segments;
                for (int i = 0; i < segments; i++)
                {
                    int length = ogg[pos + 27 + i];
                    if (body + length > ogg.Length) return false;
                    current.AddRange(new ArraySegment<byte>(ogg, body, length));
                    body += length;
                    if (length < 255)
                    {
                        packets.Add(current.ToArray());
                        current.Clear();
                    }
                }

                pos = body;
            }

            if (packets.Count < 3 || !packets[2].AsSpan().SequenceEqual(SetupHeader())) return false;
            byte[] id = packets[0];
            if (id.Length < 30 || id[11] != 1) return false; // mono
            sampleRate = BitConverter.ToInt32(id, 12);

            var output = new List<float>();
            var previous = new double[BlockSize];
            var spectrum = new double[Half];
            var frame = new double[BlockSize];
            bool first = true;
            for (int p = 3; p < packets.Count; p++)
            {
                var r = new BitReader(packets[p]);
                if (r.Read(1) != 0) return false;
                Array.Clear(spectrum);
                bool used = r.Read(1) == 1;
                if (used)
                {
                    int y0 = (int)r.Read(8);
                    int y1 = (int)r.Read(8);
                    if (y0 != y1) return false;
                    double step = FloorTable[y0];
                    for (int k = 0; k < Half; k++)
                    {
                        if (k % PartitionSize == 0 && r.Read(1) != 0) return false;
                        int entry = 0;
                        for (int bit = 0; bit < ValueBits; bit++) entry = (entry << 1) | (int)r.Read(1);
                        spectrum[k] = (entry + ValueMin) * step;
                    }
                }

                InverseMdct(spectrum, frame, used);
                if (!first)
                {
                    for (int i = 0; i < Half; i++) output.Add((float)(previous[Half + i] + frame[i]));
                }

                (previous, frame) = (frame, previous);
                first = false;
            }

            if (lastGranule >= 0 && lastGranule < output.Count) output.RemoveRange((int)lastGranule, output.Count - (int)lastGranule);
            pcm = output.ToArray();
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or EndOfStreamException)
        {
            return false;
        }
    }

    /// <summary>16-bit PCM WAV bytes, for previews (Windows plays WAV natively).</summary>
    public static byte[] ToWav(float[] pcm, int sampleRate)
    {
        using var buffer = new MemoryStream();
        using var w = new BinaryWriter(buffer, System.Text.Encoding.ASCII);
        int dataBytes = pcm.Length * 2;
        w.Write("RIFF"u8);
        w.Write(36 + dataBytes);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(sampleRate);
        w.Write(sampleRate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(dataBytes);
        foreach (float s in pcm) w.Write((short)Math.Clamp(Math.Round(s * short.MaxValue), short.MinValue, short.MaxValue));
        w.Flush();
        return buffer.ToArray();
    }

    /// <summary>The decoder's unscaled inverse MDCT followed by the Vorbis window.</summary>
    private static void InverseMdct(double[] spectrum, double[] output, bool any)
    {
        for (int n = 0; n < BlockSize; n++)
        {
            double sum = 0;
            if (any)
            {
                double phase = n + 0.5 + BlockSize / 4.0;
                for (int k = 0; k < Half; k++)
                {
                    if (spectrum[k] != 0) sum += spectrum[k] * Math.Cos(2 * Math.PI / BlockSize * phase * (k + 0.5));
                }
            }

            output[n] = sum * Window[n];
        }
    }

    private sealed class BitReader
    {
        private readonly byte[] _data;
        private int _bit;

        public BitReader(byte[] data) => _data = data;

        public uint Read(int bits)
        {
            uint value = 0;
            for (int i = 0; i < bits; i++)
            {
                if (_bit >= _data.Length * 8) throw new EndOfStreamException();
                if (((_data[_bit >> 3] >> (_bit & 7)) & 1) != 0) value |= 1u << i;
                _bit++;
            }

            return value;
        }
    }
    // =====================================================================
    // Headers
    // =====================================================================

    private static byte[] IdentificationHeader(int sampleRate)
    {
        var w = new BitWriter();
        w.Write(1, 8);
        WriteVorbisSignature(w);
        w.Write(0, 32);                       // vorbis_version
        w.Write(1, 8);                        // audio_channels
        w.Write((uint)sampleRate, 32);        // audio_sample_rate
        w.Write(0, 32);                       // bitrate_maximum
        w.Write(0, 32);                       // bitrate_nominal
        w.Write(0, 32);                       // bitrate_minimum
        w.Write(BlockExponent, 4);            // blocksize_0
        w.Write(BlockExponent, 4);            // blocksize_1
        w.Write(1, 1);                        // framing
        return w.ToArray();
    }

    private static byte[] CommentHeader(string comment)
    {
        byte[] vendor = System.Text.Encoding.UTF8.GetBytes("YTZStrap Vorbis encoder (Built by YTZ / Cooper_jason)");
        byte[] note = System.Text.Encoding.UTF8.GetBytes("COMMENT=" + comment);

        var w = new BitWriter();
        w.Write(3, 8);
        WriteVorbisSignature(w);
        w.Write((uint)vendor.Length, 32);
        foreach (byte b in vendor) w.Write(b, 8);
        w.Write(1, 32);                       // user_comment_list_length
        w.Write((uint)note.Length, 32);
        foreach (byte b in note) w.Write(b, 8);
        w.Write(1, 1);                        // framing
        return w.ToArray();
    }

    private static byte[] SetupHeader()
    {
        var w = new BitWriter();
        w.Write(5, 8);
        WriteVorbisSignature(w);

        // ---- Codebooks ----
        w.Write(2 - 1, 8);

        // 0: the residue class book (2 entries of 1 bit; only entry 0 is ever written).
        w.Write(0x564342, 24);
        w.Write(1, 16);                       // dimensions
        w.Write(2, 24);                       // entries
        w.Write(0, 1);                        // ordered
        w.Write(0, 1);                        // sparse
        w.Write(1 - 1, 5);                    // length 1
        w.Write(1 - 1, 5);
        w.Write(0, 4);                        // lookup type 0

        // 1: the residue value book: 256 entries, equal 8-bit codewords, values -128..127.
        w.Write(0x564342, 24);
        w.Write(1, 16);
        w.Write(ValueEntries, 24);
        w.Write(0, 1);
        w.Write(0, 1);
        for (int i = 0; i < ValueEntries; i++) w.Write(ValueBits - 1, 5);
        w.Write(1, 4);                        // lookup type 1
        w.Write(PackFloat(ValueMin), 32);     // minimum value
        w.Write(PackFloat(1), 32);            // delta
        w.Write(ValueBits - 1, 4);            // value bits
        w.Write(0, 1);                        // sequence_p
        for (int i = 0; i < ValueEntries; i++) w.Write((uint)i, ValueBits); // multiplicands

        // ---- Time domain transforms (placeholders) ----
        w.Write(1 - 1, 6);
        w.Write(0, 16);

        // ---- Floors: one floor 1 with only its two end posts ----
        w.Write(1 - 1, 6);
        w.Write(1, 16);                       // floor type 1
        w.Write(0, 5);                        // partitions
        w.Write(1 - 1, 2);                    // multiplier 1 (range 256)
        w.Write(8, 4);                        // rangebits: X[1] = 256 = Half
        // (no partitions: no extra posts)

        // ---- Residues: one residue type 1 ----
        w.Write(1 - 1, 6);
        w.Write(1, 16);                       // residue type 1
        w.Write(0, 24);                       // begin
        w.Write(Half, 24);                    // end
        w.Write(PartitionSize - 1, 24);       // partition size
        w.Write(1 - 1, 6);                    // classifications
        w.Write(0, 8);                        // classbook
        w.Write(1, 3);                        // class 0 cascade: pass 0 only
        w.Write(0, 1);                        // no high bits
        w.Write(1, 8);                        // class 0, pass 0: book 1

        // ---- Mappings: one type 0, one submap ----
        w.Write(1 - 1, 6);
        w.Write(0, 16);                       // mapping type 0
        w.Write(0, 1);                        // submaps flag (1 submap)
        w.Write(0, 1);                        // coupling flag
        w.Write(0, 2);                        // reserved
        w.Write(0, 8);                        // time config placeholder
        w.Write(0, 8);                        // floor 0
        w.Write(0, 8);                        // residue 0

        // ---- Modes: one short-block mode ----
        w.Write(1 - 1, 6);
        w.Write(0, 1);                        // blockflag
        w.Write(0, 16);                       // window type
        w.Write(0, 16);                       // transform type
        w.Write(0, 8);                        // mapping 0

        w.Write(1, 1);                        // framing
        return w.ToArray();
    }

    private static void WriteVorbisSignature(BitWriter w)
    {
        foreach (char c in "vorbis") w.Write(c, 8);
    }

    /// <summary>The Vorbis 32-bit float: 21-bit mantissa, 10-bit exponent biased by 788, sign.</summary>
    private static uint PackFloat(double value)
    {
        if (value == 0) return 0;
        uint sign = value < 0 ? 0x80000000u : 0;
        double magnitude = Math.Abs(value);
        int exponent = 788;
        while (magnitude >= 1 << 21) { magnitude /= 2; exponent++; }
        while (magnitude < 1 << 20) { magnitude *= 2; exponent--; }
        uint mantissa = (uint)Math.Round(magnitude);
        return sign | ((uint)exponent << 21) | mantissa;
    }

    // =====================================================================
    // Audio packets
    // =====================================================================

    private static byte[] AudioPacket(double[] coefficients)
    {
        var w = new BitWriter();
        w.Write(0, 1);                        // audio packet
        // One mode: 0 mode bits. blockflag 0: no window flags.

        double peak = 0;
        foreach (double c in coefficients) peak = Math.Max(peak, Math.Abs(c));

        // The floor level whose ±127 steps cover the loudest coefficient.
        int y = -1;
        if (peak > 1e-6)
        {
            for (int i = 0; i < FloorTable.Length; i++)
            {
                if (FloorTable[i] * MaxQuant >= peak)
                {
                    y = i;
                    break;
                }
            }

            if (y < 0) y = FloorTable.Length - 1;
        }

        int[] quantized = new int[Half];
        bool any = false;
        if (y >= 0)
        {
            double step = FloorTable[y];
            for (int k = 0; k < Half; k++)
            {
                int q = (int)Math.Round(coefficients[k] / step);
                quantized[k] = Math.Clamp(q, ValueMin, ValueMin + ValueEntries - 1);
                any |= quantized[k] != 0;
            }
        }

        if (!any)
        {
            w.Write(0, 1);                    // floor unused: the block is silent
            return w.ToArray();
        }

        // Floor 1: used, Y[0] = Y[1] = y (8 bits each: ilog(range - 1)).
        w.Write(1, 1);
        w.Write((uint)y, 8);
        w.Write((uint)y, 8);

        // Residue 1, pass 0: per partition, the class word (entry 0 of book 0, codeword "0"),
        // then its 16 values from book 1 (8-bit codewords, most significant bit first).
        for (int partition = 0; partition < Half / PartitionSize; partition++)
        {
            w.Write(0, 1);
            for (int i = 0; i < PartitionSize; i++)
            {
                int entry = quantized[partition * PartitionSize + i] - ValueMin;
                for (int bit = ValueBits - 1; bit >= 0; bit--) w.Write((uint)((entry >> bit) & 1), 1);
            }
        }

        return w.ToArray();
    }

    /// <summary>
    /// X[k] = (4/N) Σ x[n]·cos(2π/N·(n + 1/2 + N/4)·(k + 1/2)) (libvorbis scales its forward MDCT by 4/n
    /// too): with the decoder's unscaled inverse MDCT, windowed overlap-add rebuilds the input at unity gain.
    /// </summary>
    private static void ForwardMdct(double[] input, double[] output)
    {
        double n0 = 0.5 + BlockSize / 4.0;
        double scale = 4.0 / BlockSize;
        for (int k = 0; k < Half; k++)
        {
            double sum = 0;
            double w = 2 * Math.PI / BlockSize * (k + 0.5);
            for (int n = 0; n < BlockSize; n++)
            {
                double x = input[n];
                if (x != 0) sum += x * Math.Cos(w * (n + n0));
            }

            output[k] = sum * scale;
        }
    }

    private static double[] BuildWindow()
    {
        var window = new double[BlockSize];
        for (int i = 0; i < BlockSize; i++)
        {
            double s = Math.Sin((i + 0.5) / BlockSize * Math.PI);
            window[i] = Math.Sin(Math.PI / 2 * s * s);
        }

        return window;
    }

    /// <summary>The 256 floor1 amplitudes: 1.0649863e-07 · (1/1.0649863e-07)^(i/255).</summary>
    private static float[] BuildFloorTable()
    {
        // The specification lists the values; they are this geometric series (to float precision).
        var table = new float[256];
        double first = 1.0649863e-07;
        double ratio = Math.Pow(1.0 / first, 1.0 / 255.0);
        for (int i = 0; i < 256; i++) table[i] = (float)(first * Math.Pow(ratio, i));
        table[255] = 1f;
        return table;
    }

    // =====================================================================
    // Bits and Ogg pages
    // =====================================================================

    /// <summary>Vorbis packs bits least-significant first.</summary>
    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = new();
        private int _bit;

        public void Write(uint value, int bits)
        {
            for (int i = 0; i < bits; i++)
            {
                if (_bit == 0) _bytes.Add(0);
                if (((value >> i) & 1) != 0) _bytes[^1] |= (byte)(1 << _bit);
                _bit = (_bit + 1) & 7;
            }
        }

        public void Write(int value, int bits) => Write(unchecked((uint)value), bits);

        public byte[] ToArray() => _bytes.ToArray();
    }

    private sealed class OggWriter
    {
        private const int MaxPageBody = 4096;

        private readonly MemoryStream _out = new();
        private readonly List<byte[]> _packets = new();
        private readonly int _serial;
        private int _sequence;
        private long _granule;
        private bool _first = true;

        public OggWriter(int serial) => _serial = serial;

        public void AddPacket(byte[] packet, long granule, bool flushAfter, bool endOfStream = false)
        {
            int body = _packets.Sum(p => p.Length);
            int segments = _packets.Sum(Segments);
            if (_packets.Count > 0 && (body + packet.Length > MaxPageBody || segments + Segments(packet) > 255))
            {
                Flush(false);
            }

            _packets.Add(packet);
            _granule = granule;
            if (flushAfter) Flush(endOfStream);
        }

        private static int Segments(byte[] packet) => packet.Length / 255 + 1;

        private void Flush(bool endOfStream)
        {
            if (_packets.Count == 0) return;

            var lacing = new List<byte>();
            foreach (byte[] packet in _packets)
            {
                int left = packet.Length;
                while (left >= 255)
                {
                    lacing.Add(255);
                    left -= 255;
                }

                lacing.Add((byte)left);
            }

            var page = new MemoryStream();
            page.Write("OggS"u8);
            page.WriteByte(0);                                               // version
            page.WriteByte((byte)((_first ? 0x02 : 0) | (endOfStream ? 0x04 : 0)));
            page.Write(BitConverter.GetBytes(_granule));
            page.Write(BitConverter.GetBytes(_serial));
            page.Write(BitConverter.GetBytes(_sequence++));
            page.Write(new byte[4]);                                         // CRC, filled below
            page.WriteByte((byte)lacing.Count);
            page.Write(lacing.ToArray());
            foreach (byte[] packet in _packets) page.Write(packet);

            byte[] bytes = page.ToArray();
            uint crc = Crc(bytes);
            BitConverter.GetBytes(crc).CopyTo(bytes, 22);
            _out.Write(bytes);

            _packets.Clear();
            _first = false;
        }

        public byte[] ToArray()
        {
            Flush(true);
            return _out.ToArray();
        }

        private static readonly uint[] CrcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint r = i << 24;
                for (int j = 0; j < 8; j++) r = (r & 0x80000000u) != 0 ? (r << 1) ^ 0x04C11DB7u : r << 1;
                table[i] = r;
            }

            return table;
        }

        private static uint Crc(byte[] data)
        {
            uint crc = 0;
            foreach (byte b in data) crc = (crc << 8) ^ CrcTable[((crc >> 24) ^ b) & 0xFF];
            return crc;
        }
    }
}
