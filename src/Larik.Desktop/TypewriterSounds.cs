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
/// <param name="Strike">The type hitting the paper: noise around a pitch in Hz, how fast it fades and its strength.</param>
/// <param name="Thud">The paper roller and the desk under it taking the blow.</param>
/// <param name="Frame">The metal or plastic that rings after a blow: pitch in Hz, time to fade and strength.</param>
/// <param name="Hits">The blows of one key press: when, in seconds, and how hard.</param>
/// <param name="Release">When the type has fallen back and the carriage moved one tooth, and how loud that is.</param>
/// <param name="Rattle">How many loose parts are shaken by a blow.</param>
/// <param name="Hum">The motor heard at each key, or 0.</param>
/// <param name="Muffle">Sound above this pitch is taken away, in Hz, or 0.</param>
/// <param name="Slide">How long the carriage takes to come back, in seconds.</param>
/// <param name="Tick">Time between the teeth the carriage passes on its way back, or 0 when a motor moves it.</param>
/// <param name="Bell">Pitch in Hz, time to fade and strength.</param>
internal sealed record TypewriterModel(
    string Id, string Title, double Seconds, double Level, (double Hz, double Fade, double Gain) Strike,
    (double Hz, double Fade, double Gain) Thud, (double Hz, double Fade, double Gain)[] Frame, (double Time, double Force)[] Hits,
    (double Time, double Gain) Release, int Rattle, double Hum, double Muffle, double Slide, double Tick,
    (double Hz, double Fade, double Gain) Bell);

/// <summary>
/// Makes the sounds by calculation, so that there are no recordings to license or to ship. A blow is a
/// short crack of noise that sets a few parts of the machine ringing, a little different each time.
/// </summary>
internal static class TypewriterSounds
{
    private const int Rate = SoundContribution.Rate;

    public static IReadOnlyList<TypewriterModel> Models { get; } =
    [
        // An office machine of steel: a bright clack, the roller's knock and the type dropping back.
        new("manual", "Manual", 0.24, 0.8, (3300, 0.0035, 1), (210, 0.014, 0.8),
            [(640, 0.016, 0.20), (1430, 0.022, 0.22), (2280, 0.015, 0.20), (3470, 0.010, 0.16), (5150, 0.006, 0.10)],
            [(0, 1), (0.007, 0.25)], (0.068, 0.34), 3, 0, 0, 0.42, 0.017, (2090, 0.40, 0.20)),
        // A light machine in a thin case: a dry, high tick-tack with little weight.
        new("portable", "Portable", 0.17, 0.62, (5200, 0.0025, 1), (480, 0.007, 0.35),
            [(1170, 0.008, 0.16), (2950, 0.010, 0.24), (4380, 0.008, 0.18), (6400, 0.005, 0.12)],
            [(0, 1)], (0.042, 0.55), 2, 0, 0, 0.30, 0.012, (3150, 0.25, 0.18)),
        // A motor drives the type: an even, hard double chunk, no ringing, and a hum behind it.
        new("electric", "Electric", 0.20, 0.72, (2300, 0.0045, 0.9), (135, 0.018, 1.2),
            [(420, 0.012, 0.30), (880, 0.010, 0.22), (1760, 0.006, 0.14)],
            [(0, 0.6), (0.019, 1)], (0.085, 0.12), 0, 0.10, 6500, 0.45, 0, (1560, 0.30, 0.16)),
        // Made to be silent: the type is pushed to the paper, so there is a soft thup and no clack.
        new("quiet", "Quiet", 0.15, 0.34, (850, 0.008, 0.6), (165, 0.022, 1),
            [(310, 0.018, 0.22), (690, 0.010, 0.10)],
            [(0, 1)], (0.070, 0.16), 0, 0, 1500, 0.40, 0.024, (1320, 0.22, 0.09)),
        // An iron machine with worn joints: a heavy crash, clanking metal, loose parts and a slow return.
        new("antique", "Old and heavy", 0.40, 0.84, (2100, 0.007, 1), (92, 0.035, 1.3),
            [(395, 0.055, 0.30), (910, 0.085, 0.20), (1517, 0.060, 0.18), (2390, 0.040, 0.14), (3710, 0.022, 0.10)],
            [(0, 0.75), (0.016, 1)], (0.130, 0.50), 8, 0, 5200, 0.60, 0.034, (1180, 0.45, 0.23)),
    ];

    /// <summary>Several sounds of one key, to take turns. The same arguments always give the same sounds.</summary>
    public static IReadOnlyList<short[]> Make(string id, TypingKey key, double volume, bool bell)
    {
        var at = Models.Index().Single(m => m.Item.Id == id);
        return [.. Enumerable.Range(0, key == TypingKey.Letter ? 10 : 4)
            .Select(turn => One(at.Item, key, volume, bell, new Random((at.Index * 1000) + ((int)key * 100) + turn)))];
    }

    private static short[] One(TypewriterModel model, TypingKey key, double volume, bool bell, Random random)
    {
        var seconds = key != TypingKey.Return ? model.Seconds : bell ? Math.Min(1.95, 0.2 + (model.Bell.Fade * 5)) : model.Slide + model.Seconds;
        var sound = new double[(int)(seconds * Rate)];
        var loud = 1.0;
        switch (key)
        {
            case TypingKey.Letter:
                foreach (var (time, force) in model.Hits)
                {
                    Blow(sound, time * Vary(random, 0.2), force * Vary(random, 0.12), 1, 1, model, random);
                }

                Shake(sound, model, random);
                Release(sound, model.Release.Time * Vary(random, 0.12), model.Release.Gain, model, random);
                break;
            case TypingKey.Space:
                // A long bar: a hollow, low knock and the carriage moving on, with no type on the paper.
                loud = 0.75;
                Blow(sound, 0, 0.9, 0.42, 1.5, model, random);
                Blow(sound, 0.011 * Vary(random, 0.3), 0.35, 0.6, 1, model, random);
                Release(sound, model.Release.Time * Vary(random, 0.15), model.Release.Gain * 1.4, model, random);
                break;
            case TypingKey.Delete:
                // The carriage goes back one tooth: two small dry clicks.
                loud = 0.6;
                Blow(sound, 0, 0.8, 1.35, 0.15, model, random);
                Blow(sound, 0.034 * Vary(random, 0.15), 1, 1.1, 0.25, model, random);
                break;
            default:
                Return(sound, model, random);
                if (bell)
                {
                    Ring(sound, 0.004, model.Bell);
                }

                break;
        }

        Humming(sound, model.Hum, key == TypingKey.Return ? model.Slide : 0.09);
        Room(sound);
        Muffle(sound, model.Muffle);
        return Finish(sound, model.Level * loud * (0.9 + (random.NextDouble() * 0.1)), volume);
    }

    private static double Vary(Random random, double by) => 1 + ((random.NextDouble() - 0.5) * 2 * by);

    /// <summary>One part striking another. <paramref name="pitch"/> and <paramref name="weight"/> tell apart the keys.</summary>
    private static void Blow(double[] sound, double start, double force, double pitch, double weight, TypewriterModel model, Random random)
    {
        var (strike, thud) = (model.Strike, model.Thud);
        var rise = model.Muffle is > 0 and < 2000 ? 0.0025 : 0.0001;
        Noise(sound, start, strike.Hz * pitch * Vary(random, 0.08), 0.7, strike.Fade * Vary(random, 0.2), rise, force * strike.Gain, random);
        Noise(sound, start, thud.Hz * pitch * Vary(random, 0.05), 1.4, thud.Fade, rise * 4, force * thud.Gain * weight, random);
        foreach (var part in model.Frame)
        {
            Struck(sound, start, part.Hz * pitch * Vary(random, 0.025), part.Fade * Vary(random, 0.2), force * part.Gain * Vary(random, 0.35), random);
        }
    }

    private static void Release(double[] sound, double start, double gain, TypewriterModel model, Random random)
    {
        Blow(sound, start, gain, 0.8, 0.4, model, random);
        Blow(sound, start + (0.009 * Vary(random, 0.3)), gain * 0.45, 1.25, 0, model, random);
    }

    private static void Shake(double[] sound, TypewriterModel model, Random random)
    {
        for (var i = 0; i < model.Rattle; i++)
        {
            var time = 0.008 + (random.NextDouble() * model.Release.Time * 1.4);
            var hz = model.Strike.Hz * (0.5 + random.NextDouble());
            Noise(sound, time, hz, 3, 0.0015, 0.0001, 0.12 + (random.NextDouble() * 0.14), random);
        }
    }

    /// <summary>The carriage comes back and stops against its end, by hand over its teeth or pulled by the motor.</summary>
    private static void Return(double[] sound, TypewriterModel model, Random random)
    {
        var slide = model.Slide;
        var soft = model.Muffle is > 0 and < 2000 ? 0.5 : 1;
        Blow(sound, 0, 0.55, 0.7, 0.6, model, random);
        // The rush of the carriage along its rail, loudest half way.
        Noise(sound, 0.02, model.Strike.Hz * 0.55, 0.9, slide - 0.02, t => 0.12 * soft * Math.Sin(Math.PI * t / (slide - 0.02)), random);
        if (model.Tick > 0)
        {
            // A hand pushes it, fastest half way.
            for (var time = 0.035; time < slide - 0.015; time += model.Tick * (1.5 - Math.Sin(Math.PI * time / slide)) * Vary(random, 0.12))
            {
                Noise(sound, time, model.Strike.Hz * 1.15 * Vary(random, 0.1), 2.5, 0.0018, 0.0001, 0.34 * soft * Vary(random, 0.3), random);
                Struck(sound, time, model.Frame[^1].Hz * 0.7, 0.004, 0.07 * soft, random);
            }
        }

        Blow(sound, slide, 1.1, 0.65, 1.3, model, random);
        Blow(sound, slide + 0.022, 0.4, 0.9, 0.5, model, random);
    }

    /// <summary>A small dome bell: partials that are not in tune with each other, the lowest two beating.</summary>
    private static void Ring(double[] sound, double start, (double Hz, double Fade, double Gain) bell)
    {
        Tone(sound, start, bell.Hz, bell.Fade, bell.Gain);
        Tone(sound, start, bell.Hz * 1.004, bell.Fade * 0.9, bell.Gain * 0.5);
        Tone(sound, start, bell.Hz * 2.32, bell.Fade * 0.45, bell.Gain * 0.45);
        Tone(sound, start, bell.Hz * 4.25, bell.Fade * 0.18, bell.Gain * 0.2);
    }

    private static void Tone(double[] sound, double start, double hz, double fade, double gain)
    {
        for (int i = (int)(start * Rate), n = 0; i < sound.Length; i++, n++)
        {
            var time = (double)n / Rate;
            // Dies away before the sound ends, so that the bell is not cut off.
            var end = Math.Min(1, (sound.Length - i) / (0.4 * Rate));
            sound[i] += gain * end * Math.Min(1, time / 0.0004) * Math.Exp(-time / fade) * Math.Sin(2 * Math.PI * hz * time);
        }
    }

    /// <summary>A part that rings at its own pitch after being hit, a little rough as metal is.</summary>
    private static void Struck(double[] sound, double start, double hz, double fade, double gain, Random random)
    {
        var turn = 2 * Math.PI * Math.Min(hz, Rate * 0.45) / Rate;
        var r = Math.Exp(-1 / (fade * Rate));
        var (b1, b2, from) = (2 * r * Math.Cos(turn), -r * r, (int)(start * Rate));
        var end = Math.Min(sound.Length, from + (int)(fade * 8 * Rate));
        double y1 = 0, y2 = 0;
        for (int i = from, n = 0; i < end; i++, n++)
        {
            // The blow itself lasts a millisecond, and only part of it is clean.
            var x = (n == 0 ? 0.7 : 0) + (n < 44 ? ((random.NextDouble() * 2) - 1) * 0.18 : 0);
            var y = (x * Math.Sin(turn)) + (b1 * y1) + (b2 * y2);
            (y2, y1) = (y1, y);
            sound[i] += gain * y;
        }
    }

    private static void Noise(double[] sound, double start, double hz, double q, double fade, double rise, double gain, Random random) =>
        Noise(sound, start, hz, q, fade * 8, t => gain * Math.Min(1, t / rise) * Math.Exp(-t / fade), random);

    /// <summary>Noise around a pitch, as strong over time as <paramref name="strength"/> says; a higher <paramref name="q"/> is closer to a tone.</summary>
    private static void Noise(double[] sound, double start, double hz, double q, double seconds, Func<double, double> strength, Random random)
    {
        var turn = 2 * Math.PI * hz / Rate;
        var alpha = Math.Sin(turn) / (2 * q);
        var (scale, b1, b2) = (alpha / (1 + alpha), -2 * Math.Cos(turn) / (1 + alpha), (1 - alpha) / (1 + alpha));
        // Narrow noise is weaker, so it is lifted to be as strong as wide noise.
        var lift = 1 / Math.Sqrt(scale);
        var from = (int)(start * Rate);
        var end = Math.Min(sound.Length, from + (int)(seconds * Rate));
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (int i = from, n = 0; i < end; i++, n++)
        {
            var x = ((random.NextDouble() * 2) - 1) * strength((double)n / Rate);
            var y = (scale * (x - x2)) - (b1 * y1) - (b2 * y2);
            (x2, x1, y2, y1) = (x1, x, y1, y);
            sound[i] += y * lift;
        }
    }

    private static void Humming(double[] sound, double gain, double seconds)
    {
        var end = Math.Min(sound.Length, (int)(seconds * Rate));
        for (var i = 0; i < end; i++)
        {
            var wave = 2 * Math.PI * 100 * i / Rate;
            var buzz = Math.Sin(wave) + (0.6 * Math.Sin(3 * wave)) + (0.35 * Math.Sin(7 * wave));
            sound[i] += gain * Math.Sin(Math.PI * i / end) * buzz;
        }
    }

    /// <summary>The first echoes off the desk and the wall, which set the machine in a place.</summary>
    private static void Room(double[] sound)
    {
        var dry = (double[])sound.Clone();
        Muffle(dry, 3500);
        foreach (var (time, gain) in new[] { (0.0043, 0.22), (0.0097, -0.16), (0.0171, 0.11), (0.0263, -0.07), (0.0389, 0.045) })
        {
            var late = (int)(time * Rate);
            for (var i = late; i < sound.Length; i++)
            {
                sound[i] += gain * dry[i - late];
            }
        }
    }

    private static void Muffle(double[] sound, double hz)
    {
        if (hz <= 0)
        {
            return;
        }

        var keep = Math.Exp(-2 * Math.PI * hz / Rate);
        for (var pass = 0; pass < 2; pass++)
        {
            var last = 0.0;
            for (var i = 0; i < sound.Length; i++)
            {
                sound[i] = last = (sound[i] * (1 - keep)) + (last * keep);
            }
        }
    }

    /// <summary>Rounds off the sharpest peaks, brings it to its strength, and fades its end so that it does not click.</summary>
    private static short[] Finish(double[] sound, double level, double volume)
    {
        var peak = sound.Max(Math.Abs);
        // Loudness is felt slower than strength grows.
        var gain = 30000 * level * Math.Pow(volume, 1.5) / Math.Tanh(1.6);
        var tail = Rate / 50;
        return [.. sound.Select((s, i) => (short)(Math.Tanh(1.6 * s / peak) * gain * Math.Min(1, (double)(sound.Length - 1 - i) / tail)))];
    }
}
