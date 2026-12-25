using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Goo;
using Goo.Widgets;
using Larik.Editor;

namespace Larik.Desktop;

internal sealed record Preset(string Name, string Group, int Canvas, int Body, int Secondary, int Accent);

/// <summary>How text is set for writing or for reading. Width is in characters.</summary>
internal sealed record Profile(string Font, double Size, int Weight, double LineHeight, int Width);

/// <summary>A preset with some colors changed, under a name of the writer's.</summary>
internal sealed record PersonalTheme(string Name, string Base, Dictionary<string, string> Colors);

/// <summary>Display preferences of this device. They are never part of a project.</summary>
internal sealed record Appearance(
    string Theme, List<PersonalTheme> Personal, Profile Writing, Profile Reading, string CodeFont,
    double Scale, bool Typewriter, double CaretHeight, bool ParagraphFocus, double Dim)
{
    public static Appearance Default => new(
        Themes.FollowWindows, [], new("Source Serif 4", 19, 400, 1.55, 68), new("Source Serif 4", 21, 400, 1.6, 64),
        "IBM Plex Mono", 1, false, 0.5, false, 0.6);
}

[JsonSerializable(typeof(Appearance))]
internal sealed partial class AppearanceJson : JsonSerializerContext;

/// <summary>What Windows asks for.</summary>
internal sealed record SystemLook(bool Dark, bool HighContrast, double TextScale)
{
    public static SystemLook Unknown { get; } = new(false, false, 1);
}

/// <summary>Every color and measure the window draws with, resolved.</summary>
internal sealed record ThemeSnapshot(
    string Name, IReadOnlyDictionary<string, int> Colors, Profile Writing, Profile Reading, string CodeFont, double Scale)
{
    public int this[string role] => Colors[role];
}

/// <summary>The presets of the architecture and how personal choices and Windows settings combine.</summary>
internal static class Themes
{
    public const string FollowWindows = "Follow Windows";
    public const string HighContrastName = "High Contrast";

    /// <summary>The roles a writer may change.</summary>
    public static IReadOnlyList<string> Roles { get; } =
        ["canvas", "text", "accent", "heading", "link", "selection", "syntax", "comment", "diagnostic"];

    public static IReadOnlyList<Preset> Presets { get; } =
    [
        new("Light", "Light", 0xFFFFFF, 0x20242B, 0x505D6B, 0x145DA0),
        new("Paper", "Light", 0xFAF3E3, 0x342B22, 0x665A49, 0x805022),
        new("Sage", "Light", 0xEDF4E8, 0x233529, 0x4C6353, 0x286347),
        new("Sea Glass", "Light", 0xE4F5F2, 0x193738, 0x456363, 0x006969),
        new("Cloud Blue", "Light", 0xECF3FC, 0x20324B, 0x4B607B, 0x2555A0),
        new("Lavender", "Light", 0xF2EEFC, 0x322943, 0x615674, 0x69429B),
        new("Rosewater", "Light", 0xFBECEF, 0x422931, 0x79515E, 0x973955),
        new("Apricot", "Light", 0xFFF0DF, 0x412E24, 0x745443, 0x9C431D),
        new("Dark", "Dark", 0x191C21, 0xE6E8EB, 0xADB7C4, 0x91C7FF),
        new("Midnight", "Dark", 0x111C33, 0xE0EAFF, 0xA0B3D3, 0x89C8FF),
        new("Deep Lagoon", "Dark", 0x0C292F, 0xD7F2EF, 0x99BFBE, 0x63DFCF),
        new("Pine", "Dark", 0x172B22, 0xE1EFDF, 0xAFC4AE, 0xA8DC87),
        new("Aubergine", "Dark", 0x291D32, 0xF4E5F9, 0xC8ABCE, 0xD5A4FF),
        new("Ember", "Dark", 0x32201F, 0xFCE8DE, 0xD2ACA3, 0xFF9779),
        new("Mocha", "Dark", 0x2B241F, 0xF6EADB, 0xC7B7A3, 0xF4C374),
        new(HighContrastName, "High contrast", 0x000000, 0xFFFFFF, 0xEEEEEE, 0xFFDD00),
    ];

    private static Preset Named(string name) => Presets.FirstOrDefault(p => p.Name == name) ?? Presets[0];

    /// <summary>
    /// Windows contrast wins over any choice. Following Windows picks Light or Dark. An unknown name or
    /// an unreadable personal color falls back to the preset.
    /// </summary>
    public static ThemeSnapshot Resolve(Appearance appearance, SystemLook system)
    {
        var personal = appearance.Personal.FirstOrDefault(t => t.Name == appearance.Theme);
        var preset = system.HighContrast ? Named(HighContrastName)
            : appearance.Theme == FollowWindows ? Named(system.Dark ? "Dark" : "Light")
            : Named(personal?.Base ?? appearance.Theme);
        var colors = Colors(preset);
        var name = system.HighContrast || appearance.Theme == FollowWindows ? preset.Name : appearance.Theme;
        if (!system.HighContrast && personal is not null)
        {
            var changed = Apply(colors, personal.Colors);
            if (Problem(changed) is null)
            {
                colors = changed;
            }
        }

        var scale = Math.Clamp(appearance.Scale, 0.8, 2) * Math.Clamp(system.TextScale, 1, 2.25);
        return new(name, colors, appearance.Writing, appearance.Reading, appearance.CodeFont, scale);
    }

    public static Dictionary<string, int> Colors(Preset preset)
    {
        var dark = Luminance(preset.Canvas) < 0.2;
        return new(StringComparer.Ordinal)
        {
            ["canvas"] = preset.Canvas,
            ["text"] = preset.Body,
            ["secondary"] = preset.Secondary,
            ["accent"] = preset.Accent,
            ["heading"] = preset.Accent,
            ["link"] = preset.Accent,
            ["focus"] = preset.Accent,
            ["syntax"] = preset.Secondary,
            ["comment"] = preset.Secondary,
            ["panel"] = Mix(preset.Canvas, preset.Body, 0.04),
            ["sunken"] = Mix(preset.Canvas, preset.Body, 0.07),
            ["hover"] = Mix(preset.Canvas, preset.Body, 0.09),
            ["border"] = Mix(preset.Canvas, preset.Body, 0.16),
            ["input-border"] = Mix(preset.Canvas, preset.Body, 0.58),
            ["selection"] = Mix(preset.Canvas, preset.Accent, 0.18),
            ["good"] = dark ? 0x7FD6A5 : 0x17613B,
            ["waiting"] = dark ? 0xF2C46D : 0x7A5200,
            ["diagnostic"] = dark ? 0xFF9C91 : 0xA21F15,
        };
    }

    private static Dictionary<string, int> Apply(Dictionary<string, int> colors, IReadOnlyDictionary<string, string> changes)
    {
        var next = new Dictionary<string, int>(colors, StringComparer.Ordinal);
        foreach (var (role, hex) in changes)
        {
            if (Roles.Contains(role) && Parse(hex) is { } color)
            {
                next[role] = color;
            }
        }

        // A new canvas or text color carries the surfaces made from them.
        if (changes.ContainsKey("canvas") || changes.ContainsKey("text"))
        {
            var (canvas, text) = (next["canvas"], next["text"]);
            (next["panel"], next["sunken"], next["hover"]) = (Mix(canvas, text, 0.04), Mix(canvas, text, 0.07), Mix(canvas, text, 0.09));
            (next["border"], next["input-border"]) = (Mix(canvas, text, 0.16), Mix(canvas, text, 0.58));
        }

        return next;
    }

    /// <summary>Why a set of colors cannot be read, or null.</summary>
    public static string? Problem(IReadOnlyDictionary<string, int> colors)
    {
        foreach (var (role, surface, least) in new[]
        {
            ("text", "canvas", 4.5), ("secondary", "canvas", 4.5), ("accent", "canvas", 4.5), ("heading", "canvas", 4.5),
            ("link", "canvas", 4.5), ("syntax", "canvas", 4.5), ("comment", "canvas", 4.5), ("diagnostic", "canvas", 4.5),
            ("text", "panel", 4.5), ("text", "selection", 4.5), ("focus", "canvas", 3.0), ("input-border", "canvas", 3.0),
        })
        {
            var ratio = Contrast(colors[role], colors[surface]);
            if (ratio < least)
            {
                return string.Create(
                    CultureInfo.InvariantCulture, $"{role} on {surface} has a contrast of {ratio:0.00}:1; {least}:1 is needed.");
            }
        }

        return null;
    }

    /// <summary>The problem with a personal theme over its base, or null.</summary>
    public static string? Problem(PersonalTheme theme)
    {
        var bad = theme.Colors.FirstOrDefault(c => !Roles.Contains(c.Key) || Parse(c.Value) is null);
        return bad.Key is not null
            ? $"{bad.Key}: write a color as #RRGGBB."
            : Problem(Apply(Colors(Named(theme.Base)), theme.Colors));
    }

    public static int? Parse(string hex) =>
        hex is ['#', ..] && hex.Length == 7 && int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    public static double Contrast(int first, int second)
    {
        var (a, b) = (Luminance(first), Luminance(second));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(int color)
    {
        static double Channel(int value)
        {
            var c = value / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color >> 16 & 255) + 0.7152 * Channel(color >> 8 & 255) + 0.0722 * Channel(color & 255);
    }

    private static int Mix(int from, int to, double amount)
    {
        int Channel(int shift) =>
            (int)Math.Round((from >> shift & 255) + ((to >> shift & 255) - (from >> shift & 255)) * amount);
        return Channel(16) << 16 | Channel(8) << 8 | Channel(0);
    }

    /// <summary>Text faded toward the canvas as far as asked, and never below readable contrast.</summary>
    public static int Faded(ThemeSnapshot theme, double amount)
    {
        var faded = Mix(theme["text"], theme["canvas"], Math.Clamp(amount, 0, 1));
        while (Contrast(faded, theme["canvas"]) < 4.5 && amount > 0)
        {
            amount -= 0.05;
            faded = Mix(theme["text"], theme["canvas"], Math.Max(0, amount));
        }

        return faded;
    }

    /// <summary>The first of the preferred and fallback families this computer has.</summary>
    public static string Family(string preferred, IReadOnlySet<string> installed) =>
        new[] { preferred, "Georgia", "Segoe UI" }.FirstOrDefault(installed.Contains) ?? "Segoe UI";

    /// <summary>The faces for a text, in order. Without one that has them, Arabic letters are not drawn at all.</summary>
    public static string Families(string first, bool serif = false)
    {
        SystemFonts.Use(first);
        return $"{first}, {(serif ? "Amiri" : "IBM Plex Sans Arabic")}, Segoe UI";
    }

    public static Color Color(int value) => Goo.Color.Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
}

/// <summary>Loads and keeps the display preferences, and lets a change be tried before it is kept.</summary>
internal sealed class ThemeService
{
    private readonly string path;
    private Appearance kept;
    private Appearance? trial;

    public ThemeService(string preferencesDirectory)
    {
        path = Path.Combine(preferencesDirectory, "appearance.json");
        kept = Load();
    }

    public Appearance Current => trial ?? kept;

    public bool Previewing => trial is not null;

    public SystemLook System { get; set; } = SystemLook.Unknown;

    private (Appearance Appearance, SystemLook System, ThemeSnapshot Snapshot)? resolved;

    /// <summary>The same one until a choice or a Windows setting changes, so that drawing again costs nothing.</summary>
    public ThemeSnapshot Snapshot
    {
        get
        {
            if (resolved is not { } last || !ReferenceEquals(last.Appearance, Current) || last.System != System)
            {
                resolved = last = (Current, System, Themes.Resolve(Current, System));
            }

            return last.Snapshot;
        }
    }

    public void Preview(Appearance next) => trial = next;

    public void Cancel() => trial = null;

    public void Keep()
    {
        if (trial is { } next)
        {
            Save(next);
        }
    }

    public void Save(Appearance next)
    {
        (kept, trial) = (next, null);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var staged = path + ".tmp";
            File.WriteAllBytes(staged, JsonSerializer.SerializeToUtf8Bytes(next, AppearanceJson.Default.Appearance));
            File.Move(staged, path, overwrite: true);
            Problem = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It still applies until the window closes.
            Problem = $"This is not kept for next time: {error.Message}";
        }
    }

    /// <summary>Why the last choice was not written down.</summary>
    public string? Problem { get; private set; }

    private Appearance Load()
    {
        try
        {
            return File.Exists(path)
                && JsonSerializer.Deserialize(File.ReadAllBytes(path), AppearanceJson.Default.Appearance) is
                    { Theme: not null, Personal: not null, Writing.Font: not null, Reading.Font: not null, CodeFont: not null } read
                ? read
                : Appearance.Default;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return Appearance.Default;
        }
    }
}

/// <summary>What is around the text. Focus mode hides it all and puts it back as it was.</summary>
internal sealed record PanelLayout(bool Splitting, bool Beside, bool Outlining, bool Binder, bool Header, bool Previewing = false);

internal sealed class FocusMode
{
    private PanelLayout? before;

    public bool On => before is not null;

    public PanelLayout Toggle(PanelLayout now)
    {
        if (before is { } restore)
        {
            before = null;
            return restore;
        }

        before = now;
        return new(false, false, false, false, false);
    }
}

/// <summary>The side tab for colors, text setting and writing aids.</summary>
internal sealed class ThemeView(ThemeService themes, Action changed)
{
    private const string Sample = "The north wall still stood. \u0627\u0644\u0633\u0648\u0631 \u0627\u0644\u0634\u0645\u0627\u0644\u064a";

    private bool readingText;

    public Folds Folds { get; } = new(changed);

    private string name = "My theme";
    private readonly Dictionary<string, string> colors = [];
    private string message = "";

    private void Try(Appearance next)
    {
        themes.Preview(next);
        changed();
    }

    private void Keep(Appearance next)
    {
        themes.Save(next);
        changed();
    }

    private void SavePersonal()
    {
        var current = themes.Current;
        var baseName = current.Personal.FirstOrDefault(t => t.Name == current.Theme)?.Base ?? themes.Snapshot.Name;
        var theme = new PersonalTheme(
            name.Trim(), baseName, colors.Where(c => c.Value.Trim().Length > 0).ToDictionary(c => c.Key, c => c.Value.Trim()));
        var problem = theme.Name.Length == 0 || theme.Name == Themes.FollowWindows || Themes.Presets.Any(p => p.Name == theme.Name)
            ? "Choose a name of your own."
            : Themes.Problem(theme);
        message = problem ?? $"Saved {theme.Name}.";
        if (problem is null)
        {
            Keep(current with { Theme = theme.Name, Personal = [.. current.Personal.Where(t => t.Name != theme.Name), theme] });
        }
        else
        {
            changed();
        }
    }

    /// <summary>A theme shown in its own colors.</summary>
    private Blob Swatch(string theme, IReadOnlyDictionary<string, int> look, Appearance current)
    {
        var chosen = current.Theme == theme;
        return new Button(
            () => Try(current with { Theme = theme }),
            new Row(
                new Text(theme) { Color = Themes.Color(look["text"]), FontSize = Look.Size(13), FontWeight = chosen ? 600 : 400, FlexGrow = 1 },
                new Column { Width = 10, Height = 10, BorderRadius = 5, FlexShrink = 0, BackgroundColor = Themes.Color(look["accent"]) })
            {
                Gap = 6, AlignItems = AlignItems.Center,
            })
        {
            AlignItems = AlignItems.Stretch,
            Width = Length.Percent(48.5),
            Padding = new Edges(8, 10),
            BorderRadius = 6,
            BorderWidth = chosen ? 2 : 1,
            BorderColor = chosen ? Themes.Color(themes.Snapshot["accent"]) : Look.Border,
            BackgroundColor = Themes.Color(look["canvas"]),
            FlexShrink = 0,
        };
    }

    private static Blob Grid(IEnumerable<Blob> items) =>
        new Row([.. items]) { Gap = 6, FlexWrap = FlexWrap.Wrap, FlexShrink = 0 };

    /// <summary>How the window looks and what else is set on this computer.</summary>
    public Blob Sections(IEnumerable<Blob> others)
    {
        var current = themes.Current;
        var all = Kit.Scroll(
        [
            Folds.Show("Theme", themes.Snapshot.Name, true, () => Choices(current)),
            Folds.Show("Text", null, true, () => TextSettings(current)),
            Folds.Show("Writing aids", null, false, () => Aids(current)),
            Folds.Show("Your colors", null, false, () => Personal(current)),
            .. others,
        ]);
        if (themes.Problem is { } problem)
        {
            all = new Column(Kit.Muted(problem), all) { FlexGrow = 1, FlexBasis = 0, MinHeight = 0 };
        }

        if (!themes.Previewing)
        {
            return all;
        }

        // Asked over the list, so that the answer is in sight wherever the theme was found.
        var ask = new Row(
            new Column(Kit.Label($"Trying {current.Theme}")) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0 },
            Kit.Press("Keep", () =>
            {
                themes.Keep();
                changed();
            }, ButtonVariant.Primary),
            Kit.Press("Cancel", () =>
            {
                themes.Cancel();
                changed();
            }))
        {
            Gap = 6, Padding = new Edges(4, 14, 10, 14), AlignItems = AlignItems.Center, FlexShrink = 0,
        };
        return new Column(ask, all) { FlexGrow = 1, FlexBasis = 0, MinHeight = 0 };
    }

    private IEnumerable<Blob> Choices(Appearance current)
    {
        if (themes.System.HighContrast)
        {
            yield return Kit.Muted("Windows contrast mode is on, so High Contrast is used.");
        }

        yield return new ToggleSwitch(
            current.Theme == Themes.FollowWindows,
            on => Try(current with { Theme = on ? Themes.FollowWindows : themes.Snapshot.Name }), Themes.FollowWindows)
        {
            Density = Density.Compact,
        };
        foreach (var group in Themes.Presets.GroupBy(p => p.Group))
        {
            yield return Kit.Muted(group.Key);
            yield return Grid(group.Select(p => Swatch(p.Name, Themes.Colors(p), current)));
        }

        if (current.Personal.Count > 0)
        {
            yield return Kit.Muted("Yours");
            yield return Grid(current.Personal.Select(p => Swatch(
                p.Name, Themes.Resolve(current with { Theme = p.Name }, SystemLook.Unknown).Colors, current)));
        }
    }

    private IEnumerable<Blob> TextSettings(Appearance current)
    {
        var profile = readingText ? current.Reading : current.Writing;
        Appearance With(Profile next) => readingText
            ? themes.Current with { Reading = next }
            : themes.Current with { Writing = next };
        yield return new ToggleGroup(
            [new("Writing", "Writing", null!, false), new("Reading", "Reading", null!, false)],
            readingText ? "Reading" : "Writing",
            id =>
            {
                readingText = id == "Reading";
                changed();
            })
        {
            Stretch = true, Density = Density.Compact, AccessibilityName = "Which text is set",
        };
        yield return new Text(Sample)
        {
            Color = Look.Body, FontFamily = Themes.Families(profile.Font, serif: true), FontSize = profile.Size, FontWeight = profile.Weight,
        };
        yield return FontChoices.Box("Font", profile.Font, code: false, v => Keep(With(profile with { Font = v })));
        yield return Kit.Step("Size", profile.Size, 1, 12, 40, v => Keep(With(profile with { Size = v })));
        yield return Kit.Step("Weight", profile.Weight, 100, 300, 700, v => Keep(With(profile with { Weight = (int)v })));
        yield return Kit.Step("Line height", profile.LineHeight, 0.05, 1.2, 2.4, v => Keep(With(profile with { LineHeight = v })));
        yield return Kit.Step("Characters a line", profile.Width, 4, 40, 100, v => Keep(With(profile with { Width = (int)v })));
        yield return Kit.Muted("For both, and the window");
        yield return FontChoices.Box("Code font", current.CodeFont, code: true, v => Keep(themes.Current with { CodeFont = v }));
        yield return Kit.Step("Interface scale", current.Scale, 0.1, 0.8, 2, v => Keep(current with { Scale = v }));
    }

    private IEnumerable<Blob> Aids(Appearance current)
    {
        yield return new ToggleSwitch(current.Typewriter, on => Keep(current with { Typewriter = on }), "Typewriter scrolling")
        {
            Description = "Keeps the line being written at one height.", Density = Density.Compact,
        };
        if (current.Typewriter)
        {
            yield return Kit.Step("Height of the line", current.CaretHeight, 0.1, 0.2, 0.8, v => Keep(current with { CaretHeight = v }));
        }

        yield return new ToggleSwitch(current.ParagraphFocus, on => Keep(current with { ParagraphFocus = on }), "Paragraph focus")
        {
            Description = "Dims every other paragraph.", Density = Density.Compact,
        };
        if (current.ParagraphFocus)
        {
            yield return Kit.Step("Dimming", current.Dim, 0.1, 0.1, 0.9, v => Keep(current with { Dim = v }));
        }
    }

    private IEnumerable<Blob> Personal(Appearance current)
    {
        var snapshot = themes.Snapshot;
        yield return Kit.Muted($"Changes {snapshot.Name} into a theme of your own. An empty box keeps its color.");
        yield return Kit.Field(name, value => name = value, "Name");
        foreach (var role in Themes.Roles)
        {
            var typed = colors.GetValueOrDefault(role, "");
            yield return Kit.Setting(
                char.ToUpperInvariant(role[0]) + role[1..].Replace('-', ' '),
                new Column
                {
                    Width = 18, Height = 18, BorderRadius = 4, BorderWidth = 1, BorderColor = Look.Border, FlexShrink = 0,
                    BackgroundColor = Themes.Color(Themes.Parse(typed.Trim()) ?? snapshot[role]),
                },
                new Column(new TextField(
                    typed,
                    value =>
                    {
                        colors[role] = value;
                        changed();
                    },
                    $"#{snapshot[role]:X6}")
                {
                    AccessibilityName = role, Density = Density.Compact,
                }) { Width = 110 });
        }

        yield return Kit.Line(
            Kit.Press("Save theme", SavePersonal, ButtonVariant.Primary),
            Kit.Press("Reset", () =>
            {
                colors.Clear();
                Keep(current with
                {
                    Theme = current.Personal.FirstOrDefault(t => t.Name == current.Theme)?.Base ?? current.Theme,
                    Personal = [.. current.Personal.Where(t => t.Name != current.Theme)],
                });
            }, ButtonVariant.Ghost));
        if (message.Length > 0)
        {
            yield return Kit.Muted(message);
        }
    }
}
