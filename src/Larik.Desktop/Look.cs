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
    Close,
    Columns,
    Panel,
    Binder,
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
    Code,
    Markdown,
    Outline,
    Eye,
    Link,
    Bullets,
    Numbers,
    Quote,
    Tag,
    Help,
    Pencil,
    Shelf,
    Picture,
    Plus,
    Clipboard,
    Crop,
    Blocks,
    Sliders,
    Switches,
    Calendar,
    Send,
    Fetch,
}

/// <summary>Colours, spacing and icons shared by the whole window.</summary>
internal static class Look
{
    private static readonly ConcurrentDictionary<(Icon Icon, Color Tint), SvgSource> Drawn = [];
    private static ThemeSnapshot snapshot = Themes.Resolve(Appearance.Default, SystemLook.Unknown);

    public static ThemeSnapshot Current => snapshot;

    public static EditorTheme Editor { get; private set; } = EditorTheme.Light;

    public static Color Canvas => Role("canvas");

    public static Color Panel => Role("panel");

    public static Color Accent => Role("accent");

    public static Color Border => Role("border");

    public static Color Good => Role("good");

    public static Color Waiting => Role("waiting");

    public static Color Bad => Role("diagnostic");

    public static Theme Theme { get; private set; } = Build(snapshot);

    public static Color Body => Role("text");

    public static Color Muted => Role("secondary");

    public static double Size(double size) => size * snapshot.Scale;

    /// <summary>Switches every part of the window at once. The next build draws with these.</summary>
    public static void Use(ThemeSnapshot next)
    {
        if (ReferenceEquals(snapshot, next))
        {
            return;
        }

        snapshot = next;
        Theme = Build(next);
        Editor = EditorTheme.Create(next.Name, next["canvas"], next["text"], next["secondary"], next["accent"], Themes.Families(next.CodeFont));
    }

    private static Color Role(string role) => Themes.Color(snapshot[role]);

    /// <summary>
    /// The colours the controls are drawn with. Every surface a control uses is named here: one left out
    /// keeps the library's light default, which is unreadable in a dark theme.
    /// </summary>
    public static IReadOnlyDictionary<string, int> Controls(ThemeSnapshot from) => new Dictionary<string, int>
    {
        ["canvas"] = from["canvas"], ["panel"] = from["panel"], ["raised"] = from["canvas"],
        ["overlay"] = from["canvas"], ["field"] = from["canvas"],
        ["sunken"] = from["sunken"], ["text"] = from["text"], ["muted-text"] = from["secondary"],
        ["disabled-text"] = from["secondary"], ["border"] = from["border"],
        // Control edges need more contrast than dividers do.
        ["input-border"] = from["input-border"],
        ["hover"] = from["hover"], ["pressed"] = from["hover"], ["active"] = from["selection"],
        ["selection"] = from["selection"], ["accent"] = from["accent"], ["accent-hover"] = from["accent"],
        ["accent-pressed"] = from["accent"], ["link"] = from["link"], ["focus"] = from["focus"],
        ["info"] = from["accent"], ["info-fill"] = from["sunken"], ["success"] = from["good"],
        ["success-fill"] = from["sunken"], ["warning"] = from["waiting"], ["warning-fill"] = from["sunken"],
        ["danger-quiet"] = from["sunken"],
    };

    private static Theme Build(ThemeSnapshot from)
    {
        var onAccent = Themes.Contrast(from["accent"], 0xFFFFFF) >= 4.5 ? Color.White : Color.Black;
        var theme = new Theme { Color = Themes.Color(from["text"]), FontFamily = Themes.Families("IBM Plex Sans"), FontSize = 13 * from.Scale };
        foreach (var (name, color) in Controls(from))
        {
            theme = theme.SetColor(name, Themes.Color(color));
        }

        return theme.SetColor("on-accent", onAccent);
    }

    public static Blob Draw(Icon icon, Color? color = null)
    {
        var tint = color ?? Muted;
        var source = Drawn.GetOrAdd((icon, tint), static key => SvgSource.Parse(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"><path d=\"{Path(key.Icon)}\" fill=\"none\" "
            + $"stroke=\"#{key.Tint.R:X2}{key.Tint.G:X2}{key.Tint.B:X2}\" stroke-width=\"{(key.Icon == Icon.More ? 3 : 1.8)}\" "
            + "stroke-linecap=\"round\" stroke-linejoin=\"round\"/></svg>"));
        return new Goo.Svg(source) { Width = 16, Height = 16, FlexShrink = 0 };
    }

    /// <summary>A module's own picture, drawn as the app's are.</summary>
    public static Blob Glyph(string path)
    {
        var tint = Muted;
        return new Goo.Svg(Glyphs.GetOrAdd((path, tint), static key => SvgSource.Parse(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"><path d=\"{key.Path}\" fill=\"none\" "
            + $"stroke=\"#{key.Tint.R:X2}{key.Tint.G:X2}{key.Tint.B:X2}\" stroke-width=\"1.8\" "
            + "stroke-linecap=\"round\" stroke-linejoin=\"round\"/></svg>")))
        {
            Width = 16, Height = 16, FlexShrink = 0,
        };
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Path, Color Tint), SvgSource> Glyphs = new();

    private static string Path(Icon icon) => icon switch
    {
        Icon.Undo => "M8 4 L3 9 L8 14 M3 9 H14 A6 6 0 0 1 14 21 H9",
        Icon.Close => "M7 7 L17 17 M17 7 L7 17",
        Icon.Redo => "M16 4 L21 9 L16 14 M21 9 H10 A6 6 0 0 0 10 21 H15",
        Icon.Columns => "M4 4 H20 V20 H4 Z M12 4 V20",
        Icon.Panel => "M4 4 H20 V20 H4 Z M15 4 V20",
        Icon.Binder => "M4 4 H20 V20 H4 Z M9 4 V20",
        Icon.NewDocument => "M12 21 H5 V3 H13 L18 8 V11 M13 3 V8 H18 M18 15 V21 M15 18 H21",
        Icon.NewFolder => "M12 19 H3 V5 H9 L11 8 H21 V12 M18 15 V21 M15 18 H21",
        Icon.More => "M5 12 H5.01 M12 12 H12.01 M19 12 H19.01",
        Icon.Document => "M6 3 H14 L19 8 V21 H6 Z M14 3 V8 H19 M9 13 H15 M9 17 H15",
        Icon.Folder => "M3 19 V5 H9 L11 8 H21 V19 Z",
        Icon.Book => "M12 6 C10 4 6 4 3 5 V19 C6 18 10 18 12 20 C14 18 18 18 21 19 V5 C18 4 14 4 12 6 V20",
        Icon.Search => "M10 4 A6 6 0 1 0 10 16 A6 6 0 1 0 10 4 M15 15 L20 20",
        Icon.Trash => "M4 7 H20 M9 7 V4 H15 V7 M6 7 L7 20 H17 L18 7 M10 11 V16 M14 11 V16",
        Icon.Code => "M8 7 L3 12 L8 17 M16 7 L21 12 L16 17",
        Icon.Markdown => "M2 6 H22 V18 H2 Z M5 15 V9 L8 12 L11 9 V15 M17 9 V15 M14.5 12.5 L17 15 L19.5 12.5",
        // Lines set further in each, as in an outline, without the dots of a list.
        Icon.Outline => "M3 6 H15 M8 12 H20 M13 18 H21",
        Icon.Eye => "M2 12 C5 7 8.5 5.5 12 5.5 C15.5 5.5 19 7 22 12 C19 17 15.5 18.5 12 18.5 C8.5 18.5 5 17 2 12 Z M12 9 A3 3 0 1 0 12 15 A3 3 0 1 0 12 9",
        Icon.Link => "M10 14 A4 4 0 0 0 15.7 14 L19 10.7 A4 4 0 0 0 13.3 5 L12 6.3 M14 10 A4 4 0 0 0 8.3 10 L5 13.3 A4 4 0 0 0 10.7 19 L12 17.7",
        Icon.Bullets => "M9 6 H20 M9 12 H20 M9 18 H20 M4 6 H4.01 M4 12 H4.01 M4 18 H4.01",
        Icon.Numbers => "M10 6 H20 M10 12 H20 M10 18 H20 M3 5 L5 4 V9 M3 15 A1.5 1.5 0 0 1 6 15 C6 16.5 3 18 3 20 H6",
        Icon.Quote => "M4 5 V19 M9 7 H20 M9 12 H20 M9 17 H16",
        Icon.Tag => "M3 4 H12 L21 13 L13 21 L3 12 Z M7.5 8 H7.51",
        Icon.Help => "M12 3 A9 9 0 1 0 12 21 A9 9 0 1 0 12 3 M9.5 9.5 A2.5 2.5 0 1 1 13 11.8 C12.3 12.2 12 12.7 12 13.5 M12 17 H12.01",
        Icon.Pencil => "M4 20 L5 15 L16 4 L20 8 L9 19 Z M13.5 6.5 L17.5 10.5",
        Icon.Shelf => "M4 4 V20 M9 4 V20 M14 4 V20 M17 5 L21 19",
        Icon.Picture => "M4 5 H20 V19 H4 Z M4 16 L9 11 L14 16 L17 13 L20 16 M15 9 H15.01",
        Icon.Plus => "M12 5 V19 M5 12 H19",
        Icon.Clipboard => "M9 3 H15 V7 H9 Z M9 5 H5 V21 H19 V5 H15",
        Icon.Crop => "M7 2 V17 H22 M2 7 H17 V22",
        Icon.Blocks => "M4 4 H10 V10 H4 Z M4 14 H10 V20 H4 Z M14 14 H20 V20 H14 Z M17 3 L21 7 L17 11 L13 7 Z",
        Icon.Sliders => "M4 8 H12 M16 8 H20 M14 6 A2 2 0 1 0 14 10 A2 2 0 1 0 14 6 M4 16 H8 M12 16 H20 M10 14 A2 2 0 1 0 10 18 A2 2 0 1 0 10 14",
        Icon.Switches => "M8 4 H16 A3.5 3.5 0 0 1 16 11 H8 A3.5 3.5 0 0 1 8 4 M16 7.5 H16.01 M8 13 H16 A3.5 3.5 0 0 1 16 20 H8 A3.5 3.5 0 0 1 8 13 M8 16.5 H8.01",
        Icon.Calendar => "M4 6 H20 V20 H4 Z M4 10.5 H20 M8 3 V7 M16 3 V7",
        Icon.Send => "M12 15 V4 M7 9 L12 4 L17 9 M4 15 V20 H20 V15",
        Icon.Fetch => "M12 4 V15 M7 10 L12 15 L17 10 M4 15 V20 H20 V15",
        Icon.Up => "M6 15 L12 9 L18 15",
        _ => "M6 9 L12 15 L18 9",
    };
}

/// <summary>The few controls every part of the window is made of.</summary>
internal static class Kit
{
    public static Blob Label(string text) => new Text(text) { Color = Look.Body };

    public static Blob Muted(string text) => new Text(text) { Color = Look.Muted, FontSize = Look.Size(12) };

    public static Blob Strong(string text, double size = 13) => new Text(text) { Color = Look.Body, FontSize = Look.Size(size), FontWeight = 600 };

    public static Blob Press(string text, Action action, ButtonVariant variant = ButtonVariant.Outline) =>
        new ActionButton(text, action, variant) { Density = Density.Compact };

    public static Blob Press(Desk desk, string text, Action action, ButtonVariant variant = ButtonVariant.Outline) =>
        Press(text, () => Run(desk, action), variant);

    public static Blob Press(Desk desk, string text, Func<Task> action, ButtonVariant variant = ButtonVariant.Outline) =>
        Press(text, () => { _ = Run(desk, action); }, variant);

    /// <summary>A button that is only a picture. Its name shows on hover and is read aloud.</summary>
    public static Blob Picture(Icon icon, string name, Action action, bool active = false, bool disabled = false) =>
        Picture(Look.Draw(icon), name, action, active, disabled);

    public static Blob Picture(Blob drawn, string name, Action action, bool active = false, bool disabled = false) =>
        new Tooltip(name, new IconButton(drawn, name, action)
        {
            Active = active,
            Disabled = disabled,
            Density = Density.Compact,
        });

    public static Blob Field(string value, Action<string> changed, string label, string? placeholder = null) =>
        new TextField(value, changed, placeholder!) { Label = label, Density = Density.Compact };

    /// <summary>A box to search in. The ready-made field keeps the arrow keys and Escape to itself.</summary>
    public static Blob Search(
        string value, Action<string> changed, Action submit, Func<KeyEvent, bool> key, ElementHandle handle, string placeholder, string name) => new Row(
        Look.Draw(Icon.Search),
        new TextEntry
        {
            Value = value,
            OnChange = changed,
            OnSubmit = _ => submit(),
            OnKeyDown = key,
            Handle = handle,
            Placeholder = placeholder,
            PlaceholderColor = Look.Muted,
            Color = Look.Body,
            CaretColor = Look.Body,
            AccessibilityName = name,
            FlexGrow = 1,
            FlexBasis = 0,
            MinWidth = 0,
        })
    {
        Gap = 8,
        Padding = new Edges(6, 10),
        AlignItems = AlignItems.Center,
        FlexShrink = 0,
        BorderWidth = 1,
        BorderRadius = 6,
        BorderColor = Look.Muted,
        BackgroundColor = Look.Canvas,
    };

    /// <summary>One choice of several. The value has to be one of the options.</summary>
    public static Blob Choose<T>(string label, IEnumerable<(T Value, string Title)> options, T value, Action<T> set)
    {
        var all = options.ToList();
        return new ComboBox(
            [.. all.Select((option, index) => new SelectionItem($"{index}", option.Title, null!, false))],
            $"{all.FindIndex(option => Equals(option.Value, value))}",
            id => set(all[int.Parse(id, System.Globalization.CultureInfo.InvariantCulture)].Value), null!)
        {
            Label = label, Density = Density.Compact, Searchable = all.Count > 12,
        };
    }

    public static Blob Toggle(string label, bool on, Action<bool> set) => new Checkbox(on, set, label) { Density = Density.Compact };

    /// <summary>What would change, paragraph by paragraph: the text now and the text after.</summary>
    public static IEnumerable<Blob> Difference(string before, string after)
    {
        var compared = Comparison.Of(before, after);
        foreach (var change in compared.Paragraphs)
        {
            yield return Muted("Now");
            yield return Label(change.Current.Trim() is { Length: > 0 } now ? now : "(nothing)");
            yield return Muted("After");
            yield return Label(change.Other.Trim() is { Length: > 0 } next ? next : "(nothing)");
        }

        foreach (var field in compared.Fields)
        {
            yield return Muted($"{field.Scope} {field.Key}: {field.Current ?? "none"} \u2192 {field.Other ?? "none"}");
        }
    }

    /// <summary>A box of several lines. Every <see cref="TextArea"/> goes through here.</summary>
    /// <param name="takes">Asked first about each command of the box. True keeps the box from doing it.</param>
    public static Blob Area(TextArea area, Func<TextCommand, bool>? takes = null) =>
        Cell.Mount<(TextArea, Func<TextCommand, bool>?), AreaBox>((area, takes), area.Key);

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

    /// <summary>A result or a place: a whole row to press, so that a long name wraps instead of being cut.</summary>
    public static Button Pick(string title, string? note, Action action, string? end = null, bool marked = false, int level = 0)
    {
        Blob[] words = string.IsNullOrEmpty(note) ? [Label(title)] : [Label(title), Muted(note)];
        var text = new Column(words) { Gap = 1, FlexGrow = 1, FlexBasis = 0, MinWidth = 0 };
        Blob[] row = string.IsNullOrEmpty(end) ? [text] : [text, Muted(end)];
        // A button stacks what it holds, so the row inside is stretched to its width.
        return new Button(action, new Row(row) { Gap = 8, AlignItems = AlignItems.Center })
        {
            AlignItems = AlignItems.Stretch,
            Padding = new Edges(5, 8, 5, 8 + (12 * level)),
            BorderRadius = 6,
            FlexShrink = 0,
            BackgroundColor = marked ? Look.Border : Color.Transparent,
            HoverStyle = new Style { BackgroundColor = Look.Border },
        };
    }

    /// <summary>Rows that belong together, close to each other.</summary>
    public static Blob List(params IEnumerable<Blob> rows) => new Column([.. rows]) { Gap = 1, FlexShrink = 0 };

    /// <summary>A name on the left and what sets it on the right.</summary>
    public static Blob Setting(string name, params Blob[] controls) => new Row(
        new Column(Label(name)) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0 },
        new Row(controls) { Gap = 6, AlignItems = AlignItems.Center, FlexShrink = 0 })
    {
        Gap = 8, AlignItems = AlignItems.Center, FlexShrink = 0,
    };

    /// <summary>A number with a button on each side.</summary>
    public static Blob Step(string label, double value, double step, double least, double most, Action<double> set) => Setting(
        label,
        new Tooltip("Less", new IconButton(Label("\u2212"), $"Less: {label}", () => set(Math.Round(Math.Max(least, value - step), 2)))
        {
            Density = Density.Compact, Disabled = value <= least,
        }),
        new Column(new Text(value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)) { Color = Look.Body, TextAlign = TextAlign.Center }) { Width = 34 },
        new Tooltip("More", new IconButton(Label("+"), $"More: {label}", () => set(Math.Round(Math.Min(most, value + step), 2)))
        {
            Density = Density.Compact, Disabled = value >= most,
        }));

    /// <summary>The less used actions, behind three dots.</summary>
    public static Blob More(string name, IReadOnlyList<Goo.Widgets.MenuItem> items) => new MenuButton
    {
        Trigger = new Row(Look.Draw(Icon.More))
        {
            Width = 28, Height = 28, AlignItems = AlignItems.Center, JustifyContent = JustifyContent.Center,
        },
        Items = items,
        Variant = ButtonVariant.Ghost,
        Density = Density.Compact,
        Placement = PortalPlacement.BottomEnd,
        AccessibilityName = name,
    };

    public static Blob Card(params IEnumerable<Blob> items) => new Column([.. items])
    {
        Gap = 6,
        Padding = 10,
        FlexShrink = 0,
        BorderWidth = 1,
        BorderColor = Look.Border,
        BorderRadius = 6,
        BackgroundColor = Look.Canvas,
    };

    /// <summary>The scrolling content of a side column.</summary>
    public static Column Scroll(params IEnumerable<Blob> items) =>
        new([.. items]) { FlexGrow = 1, FlexBasis = 0, MinHeight = 0, OverflowY = Overflow.Scroll };

    private const double MenuHeight = 620;

    /// <summary>Where a menu opens so that it fits: a menu does not move away from the window's edge by itself.</summary>
    public static Point Within(Point at, IReadOnlyList<Goo.Widgets.MenuItem> items, LayoutSize window)
    {
        var height = Math.Min(MenuHeight, items.Sum(i => i.Separator ? 12 : Look.Size(34)) + 16);
        return new(
            Math.Max(0, Math.Min(at.X, window.Width - Look.Size(280) - 8)),
            Math.Max(0, Math.Min(at.Y, window.Height - height - 8)));
    }

    /// <summary>A menu at a place in the window, open while there is a place.</summary>
    public static Blob ContextMenu(
        Point? at, IReadOnlyList<Goo.Widgets.MenuItem> items, string name, Window? window, Action closed) => at is { } point
        ? new Menu
        {
            Open = true,
            WindowPoint = window is null ? point : Within(point, items, window.Size),
            Items = items,
            AccessibilityName = name,
            Style = new Style { Width = Look.Size(280), MaxHeight = MenuHeight },
            OnOpenChange = open =>
            {
                if (!open)
                {
                    closed();
                }
            },
        }
        : new Column();

    public static bool AsksForMenu(KeyEvent key) =>
        key.Key == Goo.Key.Menu || (key.Key == Goo.Key.F10 && key.Modifiers.HasShift);

    public static Blob Dialog(Desk desk) => desk.Question is { } question
        ? new Goo.Widgets.Dialog(true, question.Title, Label(question.Body), _ => { })
        {
            Preset = question.Destructive ? DialogPreset.Destructive : DialogPreset.Confirm,
            ConfirmText = question.Confirm!,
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
        catch (OperationCanceledException)
        {
            // Given up on purpose.
        }
        catch (Exception error)
        {
            desk.Say($"Not done: {error.Message}");
        }
    }

    public static void Run(Desk desk, Action action) => _ = Run(desk, () =>
    {
        action();
        return Task.CompletedTask;
    });
}

/// <summary>The groups of a side column that open and close, each staying as the writer left it.</summary>
internal sealed class Folds(Action changed)
{
    private readonly Dictionary<string, bool> open = [];
    private readonly HashSet<string> titles = [];

    /// <summary>The groups shown so far.</summary>
    public IReadOnlyCollection<string> Titles => titles;

    public bool IsOpen(string title, bool otherwise = false) => open.GetValueOrDefault(title, otherwise);

    public void Set(string title, bool value)
    {
        open[title] = value;
        changed();
    }

    /// <summary>What a closed group holds is not made at all.</summary>
    public Blob Show(string title, string? note, bool otherwise, Func<IEnumerable<Blob>> items)
    {
        titles.Add(title);
        var shown = IsOpen(title, otherwise);
        Blob[] head = string.IsNullOrEmpty(note) ? [Kit.Strong(title)] : [Kit.Strong(title), Kit.Muted(note)];
        return new Column(new Disclosure(
            title, shown, value => Set(title, value),
            new Column([.. shown ? items() : []]) { Gap = 8, Padding = new Edges(4, 6, 10, 6), FlexShrink = 0 })
        {
            Header = new Row(head) { Gap = 8, AlignItems = AlignItems.Center },
            AccessibilityName = title,
            Density = Density.Compact,
            Style = new Style { BorderWidth = 0, BackgroundColor = Color.Transparent },
            HeaderStyle = new Style { BorderWidth = 0, BackgroundColor = Color.Transparent },
            ContentStyle = new Style { BorderWidth = 0, Padding = 0 },
        })
        {
            Padding = new Edges(4, 8),
            FlexShrink = 0,
            BorderWidth = new Edges(0, 0, 1, 0),
            BorderColor = Look.Border,
        };
    }
}
