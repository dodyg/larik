using Goo;

namespace Larik.Editor;

/// <summary>The colors the editor draws with.</summary>
public sealed class EditorTheme
{
    public static readonly EditorTheme Light = new("Light", 0xFFFFFF, 0x20242B, 0x505D6B, 0x145DA0);
    public static readonly EditorTheme Dark = new("Dark", 0x191C21, 0xE6E8EB, 0xADB7C4, 0x91C7FF);

    private readonly Style heading;
    private readonly Style strong;
    private readonly Style emphasis;
    private readonly Style code;
    private readonly Style comment;
    private readonly Style literal;
    private readonly Style api;

    private EditorTheme(string name, int canvas, int body, int secondary, int accent, string codeFont = "IBM Plex Mono")
    {
        Name = name;
        Canvas = Rgb(canvas);
        Body = Rgb(body);
        Accent = Rgb(accent);
        Secondary = Rgb(secondary);
        heading = new Style { Color = Accent, FontWeight = 700 };
        strong = new Style { FontWeight = 700 };
        emphasis = new Style { FontStyle = FontStyle.Italic };
        code = new Style { Color = Secondary, FontFamily = codeFont };
        comment = new Style { Color = Secondary, FontStyle = FontStyle.Italic };
        literal = new Style { Color = Secondary };
        api = new Style { Color = Accent };
    }

    public static EditorTheme Create(
        string name, int canvas, int body, int secondary, int accent, string codeFont = "IBM Plex Mono") =>
        new(name, canvas, body, secondary, accent, codeFont);

    public string Name { get; }

    public Color Canvas { get; }

    public Color Body { get; }

    public Color Accent { get; }

    /// <summary>Text of less weight: hints, counts and labels.</summary>
    public Color Secondary { get; }

    public Style StyleFor(StyleKind kind) => kind switch
    {
        StyleKind.Heading => heading,
        StyleKind.Strong => strong,
        StyleKind.Emphasis => emphasis,
        StyleKind.Comment => comment,
        StyleKind.Literal => literal,
        StyleKind.Keyword => strong,
        StyleKind.Api => api,
        _ => code,
    };

    private static Color Rgb(int value) => Color.Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
}
