// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
using System.Text;

namespace RobloxAccountManager;

/// <summary>
/// v1.4: Sound Pack Studio presets. Every preset sound is synthesized here (no audio files ship
/// with the app or are downloaded): short 22.05 kHz 16-bit mono clips, shaped per sound (a soft
/// thump for footsteps, a rising sweep for jump, a filtered noise burst for a splash ...) in one
/// of four styles. They are written as standard PCM WAV data under Roblox's own file names;
/// Roblox's audio engine (FMOD) picks the decoder from the content, not the extension.
/// The clips go through AssetModManager.TrySetSlot, so the usual SHA-256 backup / restore applies.
/// </summary>
public static class SoundPackStudio
{
    public const string Silent = "Silent";
    public const string Soft = "Soft";
    public const string Retro = "Retro 8-bit";
    public const string GoldChime = "Gold Chime";

    public static readonly IReadOnlyList<string> Presets = new[] { Soft, Retro, GoldChime, Silent };

    private const int SampleRate = 22050;

    /// <summary>The preset clip for a sound slot as WAV bytes.</summary>
    public static byte[] Render(string slotId, string preset)
    {
        (double seconds, double f0, double f1, double noise, double attack) shape = slotId switch
        {
            "footsteps" => (0.11, 140, 90, 0.55, 0.004),
            "jump" => (0.20, 320, 760, 0.05, 0.006),
            "land" => (0.16, 120, 60, 0.45, 0.003),
            "splash" => (0.45, 500, 180, 0.95, 0.01),
            "swim" => (0.38, 260, 200, 0.85, 0.06),
            "falling" => (0.65, 900, 250, 0.15, 0.02),
            "uiclick" => (0.05, 1800, 1500, 0.05, 0.001),
            "ouch" => (0.30, 520, 260, 0.10, 0.005),
            _ => (0.2, 440, 440, 0.1, 0.005)
        };

        if (preset == Silent) return Wav(new short[(int)(SampleRate * 0.05)]);

        int count = (int)(SampleRate * shape.seconds);
        var samples = new short[count];
        // A stable seed (string.GetHashCode changes every run), so a preset is byte-identical each time.
        var random = new Random((slotId + "|" + preset).Aggregate(17, (h, ch) => unchecked(h * 31 + ch)));
        double phase = 0, lowpass = 0;
        double volume = preset == Soft ? 0.32 : preset == GoldChime ? 0.45 : 0.40;

        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            double p = t / shape.seconds;
            double freq = shape.f0 + (shape.f1 - shape.f0) * p;
            phase += 2 * Math.PI * freq / SampleRate;

            double tone = preset switch
            {
                Retro => Math.Sign(Math.Sin(phase)) * 0.8,                                     // square wave
                GoldChime => Math.Sin(phase * 2) * 0.55 + Math.Sin(phase * 5.04) * 0.25 + Math.Sin(phase * 8.1) * 0.12, // bell partials
                _ => Math.Sin(phase)
            };

            double white = random.NextDouble() * 2 - 1;
            double cutoff = preset == Soft ? 0.08 : 0.25;
            lowpass += (white - lowpass) * cutoff;
            double grit = preset == Retro ? Math.Round(white * 3) / 3 : lowpass * 2.2;

            double mix = tone * (1 - shape.noise) + grit * shape.noise;
            double envelope = Math.Min(1, t / Math.Max(0.0005, shape.attack)) *
                              (preset == GoldChime ? Math.Exp(-p * 4.2) : Math.Pow(1 - p, preset == Soft ? 2.4 : 1.6));

            if (preset == Retro) mix = Math.Round(mix * 8) / 8; // 4-bit-ish steps

            samples[i] = (short)Math.Clamp(mix * envelope * volume * short.MaxValue, short.MinValue, short.MaxValue);
        }

        return Wav(samples);
    }

    private static byte[] Wav(short[] samples)
    {
        using var buffer = new MemoryStream();
        using var w = new BinaryWriter(buffer, Encoding.ASCII);
        int dataBytes = samples.Length * 2;

        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + dataBytes);
        w.Write(Encoding.ASCII.GetBytes("WAVE"));
        w.Write(Encoding.ASCII.GetBytes("fmt "));
        w.Write(16);
        w.Write((short)1);              // PCM
        w.Write((short)1);              // mono
        w.Write(SampleRate);
        w.Write(SampleRate * 2);        // byte rate
        w.Write((short)2);              // block align
        w.Write((short)16);             // bits per sample
        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(dataBytes);
        foreach (short s in samples) w.Write(s);

        w.Flush();
        return buffer.ToArray();
    }
}
