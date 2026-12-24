using System.Collections.Concurrent;
using Goo;
using Goo.Widgets;
using Larik.Editor;

namespace Larik.Desktop;

/// <summary>The pictures on buttons and binder rows, drawn as strokes on a 24 unit square.</summary>
internal enum Icon
{
    Undo,
    Redo,
    Columns,
    Panel,
    NewDocument,
    NewFolder,
    More,
    Document,
    Folder,
    Book,
    Search,
    Trash,
    Up,
    Down,
}

/// <summary>Colours, spacing and icons shared by the whole window.</summary>
internal static class Look
{
    private static readonly EditorTheme Editor = EditorTheme.Light;
    private static readonly ConcurrentDictionary<(Icon Icon, Color Tint), SvgSource> Drawn = [];

    public static readonly Color Panel = Color.Rgb(0xF5, 0xF6, 0xF8);
    public static readonly Color Border = Color.Rgb(0xDD, 0xE1, 0xE6);
    public static readonly Color Good = Color.Rgb(0x1E, 0x7B, 0x4B);
    public static readonly Color Waiting = Color.Rgb(0x9A, 0x67, 0x00);
    public static readonly Color Bad = Color.Rgb(0xB4, 0x23, 0x18);

    public static Theme Theme { get; } = Build();

    public static Color Body => Editor.Body;

    public static Color Muted => Editor.Secondary;

    private static Theme Build()
    {
        var theme = new Theme { Color = Editor.Body, FontFamily = "Segoe UI", FontSize = 13 };
        return theme
            .SetColor("canvas", Editor.Canvas)
            .SetColor("panel", Panel)
            .SetColor("raised", Editor.Canvas)
            .SetColor("sunken", Color.Rgb(0xEC, 0xEE, 0xF2))
            .SetColor("text", Editor.Body)
            .SetColor("muted-text", Editor.Secondary)
            .SetColor("border", Border)
            // Control edges need more contrast than dividers do.
            .SetColor("input-border", Color.Rgb(0x87, 0x91, 0x9E))
            .SetColor("hover", Color.Rgb(0xE8, 0xEB, 0xF0))
            .SetColor("selection", Color.Rgb(0xDC, 0xE9, 0xF6))
            .SetColor("accent", Editor.Accent)
            .SetColor("accent-hover", Color.Rgb(0x10, 0x4C, 0x85))
            .SetColor("accent-pressed", Color.Rgb(0x0C, 0x3C, 0x6A))
            .SetColor("on-accent", Color.White)
            .SetColor("focus", Editor.Accent);
    }

    public static Blob Draw(Icon icon, Color? color = null)
    {
        var tint = color ?? Editor.Secondary;
        var source = Drawn.GetOrAdd((icon, tint), static key => SvgSource.Parse(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"><path d=\"{Path(key.Icon)}\" fill=\"none\" "
            + $"stroke=\"#{key.Tint.R:X2}{key.Tint.G:X2}{key.Tint.B:X2}\" stroke-width=\"{(key.Icon == Icon.More ? 3 : 1.8)}\" "
            + "stroke-linecap=\"round\" stroke-linejoin=\"round\"/></svg>"));
        return new Goo.Svg(source) { Width = 16, Height = 16, FlexShrink = 0 };
    }

    private static string Path(Icon icon) => icon switch
    {
        Icon.Undo => "M8 4 L3 9 L8 14 M3 9 H14 A6 6 0 0 1 14 21 H9",
        Icon.Redo => "M16 4 L21 9 L16 14 M21 9 H10 A6 6 0 0 0 10 21 H15",
        Icon.Columns => "M4 4 H20 V20 H4 Z M12 4 V20",
        Icon.Panel => "M4 4 H20 V20 H4 Z M15 4 V20",
        Icon.NewDocument => "M12 21 H5 V3 H13 L18 8 V11 M13 3 V8 H18 M18 15 V21 M15 18 H21",
        Icon.NewFolder => "M12 19 H3 V5 H9 L11 8 H21 V12 M18 15 V21 M15 18 H21",
        Icon.More => "M5 12 H5.01 M12 12 H12.01 M19 12 H19.01",
        Icon.Document => "M6 3 H14 L19 8 V21 H6 Z M14 3 V8 H19 M9 13 H15 M9 17 H15",
        Icon.Folder => "M3 19 V5 H9 L11 8 H21 V19 Z",
        Icon.Book => "M12 6 C10 4 6 4 3 5 V19 C6 18 10 18 12 20 C14 18 18 18 21 19 V5 C18 4 14 4 12 6 V20",
        Icon.Search => "M10 4 A6 6 0 1 0 10 16 A6 6 0 1 0 10 4 M15 15 L20 20",
        Icon.Trash => "M4 7 H20 M9 7 V4 H15 V7 M6 7 L7 20 H17 L18 7 M10 11 V16 M14 11 V16",
        Icon.Up => "M6 15 L12 9 L18 15",
        _ => "M6 9 L12 15 L18 9",
    };
}

/// <summary>The few controls every part of the window is made of.</summary>
internal static class Kit
{
    public static Blob Label(string text) => new Text(text) { Color = Look.Body };

    public static Blob Muted(string text) => new Text(text) { Color = Look.Muted, FontSize = 12 };

    public static Blob Strong(string text, double size = 13) => new Text(text) { Color = Look.Body, FontSize = size, FontWeight = 600 };

    public static Blob Press(string text, Action action, ButtonVariant variant = ButtonVariant.Outline) =>
        new ActionButton(text, action, variant) { Density = Density.Compact };

    public static Blob Press(Desk desk, string text, Action action, ButtonVariant variant = ButtonVariant.Outline) =>
        Press(text, () => Run(desk, action), variant);

    public static Blob Press(Desk desk, string text, Func<Task> action, ButtonVariant variant = ButtonVariant.Outline) =>
        Press(text, () => { _ = Run(desk, action); }, variant);

    /// <summary>A button that is only a picture. Its name shows on hover and is read aloud.</summary>
    public static Blob Picture(Icon icon, string name, Action action, bool active = false, bool disabled = false) =>
        new Tooltip(name, new IconButton(Look.Draw(icon), name, action)
        {
            Active = active,
            Disabled = disabled,
            Density = Density.Compact,
        });

    public static Blob Field(string value, Action<string> changed, string label, string? placeholder = null) =>
        new TextField(value, changed, placeholder!) { Label = label, Density = Density.Compact };

    public static Blob Line(params Blob[] items) =>
        new Row(items) { Gap = 6, FlexWrap = FlexWrap.Wrap, AlignItems = AlignItems.Center, FlexShrink = 0 };

    /// <summary>A titled group in a side column, set apart from the one above by a rule.</summary>
    public static Blob Section(string title, string? hint, params IEnumerable<Blob> items)
    {
        Blob[] head = hint is null ? [Strong(title)] : [Strong(title), Muted(hint)];
        return new Column([.. head, .. items])
        {
            Gap = 8,
            Padding = new Edges(14, 14),
            FlexShrink = 0,
            BorderWidth = new Edges(0, 0, 1, 0),
            BorderColor = Look.Border,
        };
    }

    public static Blob Card(params IEnumerable<Blob> items) => new Column([.. items])
    {
        Gap = 6,
        Padding = 10,
        FlexShrink = 0,
        BorderWidth = 1,
        BorderColor = Look.Border,
        BorderRadius = 6,
        BackgroundColor = Color.White,
    };

    /// <summary>The scrolling content of a side column.</summary>
    public static Column Scroll(params IEnumerable<Blob> items) =>
        new([.. items]) { FlexGrow = 1, FlexBasis = 0, MinHeight = 0, OverflowY = Overflow.Scroll };

    public static Blob Dialog(Desk desk) => desk.Question is { } question
        ? new Goo.Widgets.Dialog(true, question.Title, Label(question.Body), _ => { })
        {
            Preset = question.Destructive ? DialogPreset.Destructive : DialogPreset.Confirm,
            OnConfirm = () => { _ = Run(desk, () => desk.AnswerAsync(true)); },
            OnCancel = () => { _ = Run(desk, () => desk.AnswerAsync(false)); },
        }
        : new Column();

    /// <summary>A failed action says so; it never ends the window.</summary>
    public static async Task Run(Desk desk, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
                                          or InvalidOperationException or ArgumentException)
        {
            desk.Say($"Not done: {error.Message}");
        }
    }

    private static void Run(Desk desk, Action action) => _ = Run(desk, () =>
    {
        action();
        return Task.CompletedTask;
    });
}
