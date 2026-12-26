using Larik.Plugin.Abstractions;

namespace Larik.Desktop;

/// <summary>The sound of a typewriter while writing, one of five. It is not told what is written.</summary>
internal sealed class TypewriterModule() : BundledModule(Id, Help, scope: ModuleScope.Device)
{
    public const string Id = "dev.larik.typewriter-sounds";

    private const string Help = """
        Plays the sound of a typewriter while you write in the text.

        Under the switch you choose one of five typewriters, the volume, and whether a bell rings at a new line. These choices hold for all your projects on this computer.

        The module is told what kind of key was pressed, never which letter.
        """;

    protected override void Register(IPluginContext context)
    {
        var settings = context.Settings;
        context.AddSetting(new ChoiceSetting(
            "typewriter", "Typewriter", [.. TypewriterSounds.Models.Select(m => new SettingOption(m.Id, m.Title))], TypewriterSounds.Models[0].Id));
        context.AddSetting(new NumberSetting("volume", "Volume", 50, 10, 100, 10));
        context.AddSetting(new SwitchSetting("bell", "Bell at a new line", true));
        context.AddSound(new(Id, key => TypewriterSounds.Make(
            settings.Choice("typewriter"), key, settings.Number("volume") / 100, settings.IsOn("bell"))));
    }
}

/// <param name="Seconds">How long a letter rings out.</param>
/// <param name="Body">The low knock of the frame, in Hz, and how fast it fades.</param>
/// <param name="Snap">The type hitting the paper: noise around a pitch in Hz.</param>
/// <param name="Rings">Metal that keeps sounding: pitch in Hz, time to fade and strength.</param>
/// <param name="Release">When the type falls back, in seconds.</param>
/// <param name="Tick">Time between the teeth the carriage passes on its way back, in seconds.</param>
internal sealed record TypewriterModel(
    string Id, string Title, double Seconds, double Level, (double Hz, double Fade) Body, (double Hz, double Fade, double Gain) Snap,
    (double Hz, double Fade, double Gain)[] Rings, double Release, double Tick, double Bell);

/// <summary>
/// Makes the sounds by calculation, so that there are no recordings to license or to ship: noise and
/// fading tones, a little different each time.
/// </summary>
internal static class TypewriterSounds
{
    private const int Rate = SoundContribution.Rate;

    public static IReadOnlyList<TypewriterModel> Models { get; } =
    [
        new("manual", "Manual", 0.16, 0.8, (170, 0.022), (2600, 0.007, 1), [(3150, 0.030, 0.10), (4720, 0.018, 0.06)], 0.055, 0.021, 2350),
        new("portable", "Portable", 0.11, 0.7, (290, 0.012), (4100, 0.004, 1), [(5300, 0.020, 0.09), (6900, 0.012, 0.05)], 0.040, 0.016, 3100),
        new("electric", "Electric", 0.09, 0.75, (120, 0.016), (1900, 0.003, 1.2), [(980, 0.010, 0.22)], 0.028, 0.007, 1760),
        new("quiet", "Quiet", 0.12, 0.35, (145, 0.020), (850, 0.008, 0.6), [], 0.050, 0.024, 1480),
        new("antique", "Old and heavy", 0.30, 0.9, (95, 0.040), (1700, 0.012, 1), [(1240, 0.075, 0.16), (2090, 0.055, 0.11), (3570, 0.035, 0.07)], 0.080, 0.030, 1950),
    ];

    /// <summary>Several sounds of one key, to take turns. The same arguments always give the same sounds.</summary>
    public static IReadOnlyList<short[]> Make(string id, TypingKey key, double volume, bool bell)
    {
        var at = Models.Index().Single(m => m.Item.Id == id);
        return [.. Enumerable.Range(0, key == TypingKey.Letter ? 6 : 3)
            .Select(turn => One(at.Item, key, volume, bell, new Random((at.Index * 1000) + ((int)key * 100) + turn)))];
    }

    private static short[] One(TypewriterModel model, TypingKey key, double volume, bool bell, Random random)
    {
        var slide = key == TypingKey.Return ? 0.26 : 0;
        var seconds = key == TypingKey.Return ? (bell ? 1.4 : slide + model.Seconds + 0.05) : model.Seconds;
        var sound = new double[(int)(seconds * Rate)];
        var pitch = 1 + ((random.NextDouble() - 0.5) * 0.08);
        var (body, snap) = (model.Body, model.Snap);
        switch (key)
        {
            case TypingKey.Letter:
                Noise(sound, 0, snap.Hz * pitch, 1.2, snap.Fade, snap.Gain, random);
                Tone(sound, 0, body.Hz * pitch, body.Fade, 0.35);
                foreach (var ring in model.Rings)
                {
                    Tone(sound, 0.0005, ring.Hz * pitch, ring.Fade, ring.Gain);
                }

                Noise(sound, model.Release * pitch, snap.Hz * 0.7, 1.5, snap.Fade * 0.7, snap.Gain * 0.18, random);
                break;
            case TypingKey.Space:
                // A wide bar on felt: lower and without metal.
                Noise(sound, 0, snap.Hz * 0.45 * pitch, 0.8, snap.Fade * 1.3, snap.Gain * 0.6, random);
                Tone(sound, 0, body.Hz * 0.8 * pitch, body.Fade * 1.2, 0.45);
                Noise(sound, model.Release * 0.8, snap.Hz * 0.5, 1, snap.Fade, snap.Gain * 0.2, random);
                break;
            case TypingKey.Delete:
                // The carriage goes back one tooth.
                Noise(sound, 0, snap.Hz * 0.8 * pitch, 2, snap.Fade * 0.6, snap.Gain * 0.8, random);
                Tone(sound, 0, body.Hz * 1.3 * pitch, body.Fade * 0.6, 0.3);
                Noise(sound, 0.024, snap.Hz * 1.2 * pitch, 3, snap.Fade * 0.6, snap.Gain * 0.6, random);
                break;
            default:
                Noise(sound, 0, snap.Hz * 0.6 * pitch, 1, snap.Fade, snap.Gain * 0.8, random);
                Tone(sound, 0, body.Hz * pitch, body.Fade, 0.35);
                for (var time = 0.03; time < slide; time += model.Tick * (0.9 + (random.NextDouble() * 0.2)))
                {
                    Noise(sound, time, snap.Hz * 1.3, 3, 0.0025, snap.Gain * 0.22, random);
                }

                Tone(sound, slide, body.Hz * 0.85, body.Fade * 1.3, 0.45);
                Noise(sound, slide, snap.Hz * 0.5, 1, snap.Fade * 1.4, snap.Gain * 0.6, random);
                if (bell)
                {
                    Tone(sound, 0.02, model.Bell, 0.30, 0.22);
                    Tone(sound, 0.02, model.Bell * 2.76, 0.13, 0.08);
                    Tone(sound, 0.02, model.Bell * 5.4, 0.05, 0.03);
                }

                break;
        }

        return Finish(sound, model.Level * (0.92 + (random.NextDouble() * 0.08)), volume);
    }

    private static void Tone(double[] sound, double start, double hz, double fade, double gain)
    {
        for (int i = (int)(start * Rate), n = 0; i < sound.Length; i++, n++)
        {
            var time = (double)n / Rate;
            sound[i] += gain * Math.Exp(-time / fade) * Math.Sin(2 * Math.PI * hz * time);
        }
    }

    /// <summary>A burst of noise around a pitch; a higher <paramref name="q"/> is closer to a tone.</summary>
    private static void Noise(double[] sound, double start, double hz, double q, double fade, double gain, Random random)
    {
        var turn = 2 * Math.PI * hz / Rate;
        var alpha = Math.Sin(turn) / (2 * q);
        var (scale, b1, b2) = (alpha / (1 + alpha), -2 * Math.Cos(turn) / (1 + alpha), (1 - alpha) / (1 + alpha));
        // Narrow noise is weaker, so it is lifted to be as strong as wide noise.
        var lift = gain / Math.Sqrt(scale);
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (int i = (int)(start * Rate), n = 0; i < sound.Length; i++, n++)
        {
            var x = ((random.NextDouble() * 2) - 1) * Math.Exp(-n / (fade * Rate));
            var y = (scale * (x - x2)) - (b1 * y1) - (b2 * y2);
            (x2, x1, y2, y1) = (x1, x, y1, y);
            sound[i] += y * lift;
        }
    }

    /// <summary>Brings it to its strength, and lets its end fade so that it does not click.</summary>
    private static short[] Finish(double[] sound, double level, double volume)
    {
        var peak = sound.Max(Math.Abs);
        // Loudness is felt slower than strength grows.
        var gain = 30000 * level * Math.Pow(volume, 1.5) / peak;
        var tail = Rate / 100;
        return [.. sound.Select((s, i) => (short)(s * gain * Math.Min(1, (double)(sound.Length - 1 - i) / tail)))];
    }
}
