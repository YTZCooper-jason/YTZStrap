// YTZStrap - Built by YTZ / Cooper_jason. Licensed under GPL-3.0 (see LICENSE).
namespace RobloxAccountManager;

/// <summary>
/// v1.4: Sound Pack Studio presets. Every preset sound is synthesized here (no audio files ship
/// with the app or are downloaded): short 44.1 kHz mono clips, shaped per sound (a soft thump for
/// footsteps, a rising sweep for jump, a filtered noise burst for a splash ...) in one of four
/// styles. v1.6: they are encoded as real Ogg Vorbis streams (VorbisEncoder), the format of
/// Roblox's own ouch.ogg, instead of WAV data under Roblox's file names.
/// The clips go through AssetModManager.TrySetSlot, so the usual SHA-256 backup / restore applies.
/// </summary>
public static class SoundPackStudio
{
    public const string Silent = "Silent";
    public const string Soft = "Soft";
    public const string Retro = "Retro 8-bit";
    public const string GoldChime = "Gold Chime";

    /// <summary>
    /// v2.0: Competitive Clarity. Damage / hit cues are short, bright and start on the first sample
    /// (zero attack, no reverb tail) so they cut through game audio; movement sounds (footsteps,
    /// swim, splash, falling) are quiet, short and low-passed so they never mask the cues that matter.
    /// </summary>
    public const string CompetitiveClarity = "Competitive Clarity";

    public static readonly IReadOnlyList<string> Presets = new[] { CompetitiveClarity, Soft, Retro, GoldChime, Silent };

    public const int SampleRate = 44100;

    /// <summary>The preset clip for a sound slot as an Ogg Vorbis file.</summary>
    public static byte[] Render(string slotId, string preset) =>
        VorbisEncoder.EncodeMono(RenderPcm(slotId, preset), SampleRate, AppBrand.Name + " " + preset + " / " + slotId);

    /// <summary>The preset clip as mono samples (-1..1).</summary>
    public static float[] RenderPcm(string slotId, string preset)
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

        if (preset == Silent) return new float[(int)(SampleRate * 0.05)];
        if (preset == CompetitiveClarity) return RenderClarity(slotId);

        int count = (int)(SampleRate * shape.seconds);
        var samples = new float[count];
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

            samples[i] = (float)Math.Clamp(mix * envelope * volume, -1.0, 1.0);
        }

        return samples;
    }

    /// <summary>
    /// v2.0 Competitive Clarity: (seconds, pitch, volume, noise, decay) per slot. Cues (ouch, land,
    /// UI click, jump) are crisp tones with a 0.3 ms attack and a fast exponential decay; movement
    /// (footsteps, swim, splash, falling) is a soft, low-passed tick well below the cue level.
    /// </summary>
    private static float[] RenderClarity(string slotId)
    {
        (double seconds, double freq, double volume, double noise, double decay) shape = slotId switch
        {
            "ouch" => (0.12, 1250, 0.62, 0.10, 26),     // the damage cue: bright, short, loudest
            "land" => (0.07, 420, 0.30, 0.25, 48),
            "jump" => (0.06, 900, 0.24, 0.05, 55),
            "uiclick" => (0.025, 2600, 0.34, 0.0, 140),
            "footsteps" => (0.045, 180, 0.10, 0.60, 75), // minimal movement audio
            "swim" => (0.10, 220, 0.08, 0.70, 30),
            "splash" => (0.14, 300, 0.10, 0.85, 24),
            "falling" => (0.20, 520, 0.08, 0.30, 14),
            _ => (0.08, 800, 0.25, 0.10, 40)
        };

        int count = (int)(SampleRate * shape.seconds);
        var samples = new float[count];
        var random = new Random(slotId.Aggregate(23, (h, ch) => unchecked(h * 31 + ch)));
        double phase = 0, lowpass = 0;
        const double attack = 0.0003;

        for (int i = 0; i < count; i++)
        {
            double t = (double)i / SampleRate;
            phase += 2 * Math.PI * shape.freq / SampleRate;

            // A clean fundamental plus one octave for presence (no inharmonic ring).
            double tone = Math.Sin(phase) * 0.8 + Math.Sin(phase * 2) * 0.2;
            lowpass += (random.NextDouble() * 2 - 1 - lowpass) * 0.12;
            double mix = tone * (1 - shape.noise) + lowpass * 2.0 * shape.noise;

            double envelope = Math.Min(1, t / attack) * Math.Exp(-t * shape.decay);
            // The last 2 ms fade to silence so no clip ends on a click.
            double tail = Math.Min(1, (count - i) / (SampleRate * 0.002));
            samples[i] = (float)Math.Clamp(mix * envelope * tail * shape.volume, -1.0, 1.0);
        }

        return samples;
    }
}
