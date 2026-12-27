using Goo;
using Goo.Widgets;
using Larik.Editor;
using Larik.Plugin.Abstractions;
using MenuItem = Goo.Widgets.MenuItem;

namespace Larik.Desktop;

/// <summary>The formatting commands as the bar, the menu of the text, the shortcuts and the command search offer them.</summary>
internal static class Formats
{
    public static IReadOnlyList<(string Command, FormatKind Kind)> All { get; } =
    [
        ("bold", FormatKind.Bold), ("italic", FormatKind.Italic), ("code", FormatKind.Code), ("link", FormatKind.Link), ("strike", FormatKind.Strike),
        ("heading1", FormatKind.Heading1), ("heading2", FormatKind.Heading2), ("heading3", FormatKind.Heading3),
        ("bullets", FormatKind.Bullets), ("numbers", FormatKind.Numbers), ("quote", FormatKind.Quote),
    ];

    public static FormatKind? Find(string command) =>
        All.Where(f => f.Command == command).Select(f => (FormatKind?)f.Kind).FirstOrDefault();
}

/// <summary>The row of formatting buttons over the text, and the menu a right click in the text opens.</summary>
internal sealed class FormatBar(Desk desk, Navigator navigator)
{
    /// <summary>Opens the form for fields. The argument is true for the paragraph at the cursor.</summary>
    public Action<bool> AddMetadata { get; set; } = _ => { };

    /// <summary>Whether the text is shown formatted beside where it is written.</summary>
    public bool Previewing { get; set; }

    public Action Comment { get; set; } = () => { };

    public Action Split { get; set; } = () => { };

    /// <summary>Opens the list of images at the caret.</summary>
    public Action PlaceImage { get; set; } = () => { };

    /// <summary>The switch between Markdown and outline, which stands with what acts on the document.</summary>
    public Func<Blob> Mode { get; set; } = () => new Column();

    /// <summary>Where the menu of the text is open, in the window.</summary>
    public Point? MenuAt { get; private set; }

    private string Name(string command) => UiText.Get(navigator.Locale, command);

    private void Run(string command) => navigator.Run(command);

    public Blob View()
    {
        Blob Letter(string text, int weight = 600, FontStyle style = FontStyle.Normal) => new Text(text)
        {
            Color = Look.Muted, FontSize = Look.Size(14), FontWeight = weight, FontStyle = style,
        };

        Blob Button(string command, Blob picture)
        {
            var name = $"{Name(command)} ({navigator.Keys[command]})";
            return new Tooltip(name, new IconButton(picture, name, () => Run(command)) { Density = Density.Compact });
        }

        Blob Gap() => new Column { Width = 1, Height = 18, FlexShrink = 0, BackgroundColor = Look.Border };

        Blob Tool(ToolContribution tool) => new Tooltip(tool.Title, new IconButton(
            Look.Glyph(tool.Icon), tool.Title, () => _ = desk.UseAsync(tool)) { Density = Density.Compact });

        // Tools of one menu stand under the icon of the first of them.
        Blob Menu(IReadOnlyList<ToolContribution> group) => new MenuButton
        {
            Trigger = new Row(Look.Glyph(group[0].Icon))
            {
                Width = 28, Height = 28, AlignItems = AlignItems.Center, JustifyContent = JustifyContent.Center,
            },
            Items = [.. group.Select(tool => new MenuItem(tool.Id, tool.Title, () => _ = desk.UseAsync(tool), null!))],
            Variant = ButtonVariant.Ghost,
            Density = Density.Compact,
            AccessibilityName = group[0].Menu,
        };

        var tools = desk.Workspace.Modules.Tools
            .GroupBy(tool => tool.Menu.Length > 0 ? $"menu {tool.Menu}" : $"tool {tool.Id}")
            .Select(group => group.ToList())
            .ToList();
        return new Row([
            Button("heading1", Letter("H1")), Button("heading2", Letter("H2")), Button("heading3", Letter("H3")), Gap(),
            Button("bold", Letter("B", 700)), Button("italic", Letter("I", 500, FontStyle.Italic)),
            Button("code", Look.Draw(Icon.Code)), Button("link", Look.Draw(Icon.Link)),
            Kit.Picture(Icon.Picture, "Place an image", () => PlaceImage()), Gap(),
            Button("bullets", Look.Draw(Icon.Bullets)), Button("numbers", Look.Draw(Icon.Numbers)),
            Button("quote", Look.Draw(Icon.Quote)), Gap(),
            .. tools.Select(group => group[0].Menu.Length > 0 ? Menu(group) : Tool(group[0])),
            .. tools.Count > 0 ? [Gap()] : Array.Empty<Blob>(),
            Kit.Picture(Icon.Tag, "Add metadata", () => AddMetadata(false)),
            new Column { FlexGrow = 1 },
            Mode(),
            Gap(),
            Kit.Picture(
                Icon.Eye, $"{Name("preview")}: the text formatted, beside where you write ({navigator.Keys["preview"]})",
                () => Run("preview"), Previewing)])
        {
            Gap = 4,
            Padding = new Edges(4, 12),
            AlignItems = AlignItems.Center,
            FlexShrink = 0,
            FlexWrap = FlexWrap.Wrap,
            BorderWidth = new Edges(0, 0, 1, 0),
            BorderColor = Look.Border,
            AccessibilityName = "Formatting",
        };
    }

    /// <summary>A right click outside the selection moves the caret there first, as writers expect.</summary>
    public void Press(EditorPane pane, PointerEvent press)
    {
        if (press.Button != PointerButton.Secondary)
        {
            return;
        }

        if (pane.Handle.GetTextPositionAt(press.WindowPosition, TextCoordinateSpace.Window) is { } at)
        {
            var (from, to) = pane.Range;
            if (at.Offset < from || at.Offset > to || from == to)
            {
                pane.Controller.Selection = new(at, at);
            }
        }

        desk.Use(pane);
        press.PreventDefault();
        OpenMenu(press.WindowPosition);
    }

    /// <summary>The menu key opens the menu at the caret.</summary>
    public bool Key(KeyEvent key)
    {
        if (!Kit.AsksForMenu(key) || desk.Pane is not { Controller.IsFocused: true } pane
            || pane.Handle.GetTextCaretRect(pane.Controller.Selection.Active, TextCoordinateSpace.Window) is not { } caret)
        {
            return false;
        }

        OpenMenu(new(caret.X, caret.Y + caret.Height));
        return true;
    }

    private void OpenMenu(Point at)
    {
        MenuAt = at;
        desk.Say(desk.Message);
    }

    public Blob Menu(Window? window) => Kit.ContextMenu(MenuAt, MenuAt is null ? [] : Actions(), "Actions on the text", window, () =>
    {
        MenuAt = null;
        desk.Say(desk.Message);
    });

    public IReadOnlyList<MenuItem> Actions()
    {
        var chosen = desk.Pane?.Range is { } range && range.End > range.Start;
        MenuItem Do(string id, string label, Action action, string? shortcut = null, bool enabled = true) =>
            new(id, label, action, shortcut!) { Disabled = !enabled };
        MenuItem Format(string command) => Do(command, Name(command), () => Run(command), navigator.Keys[command].ToString());
        void Edit(TextCommand command) => desk.Pane?.Controller.Execute(command);

        return
        [
            Do("cut", "Cut", () => Edit(new(TextCommandKind.Cut, false)), "Ctrl+X", chosen),
            Do("copy", "Copy", () => Edit(new(TextCommandKind.Copy, false)), "Ctrl+C", chosen),
            Do("paste", "Paste", () => Edit(TextCommand.PasteFromClipboard()), "Ctrl+V"),
            Do("all", "Select all", () => Edit(new(TextCommandKind.SelectAll, false)), "Ctrl+A"),
            MenuItem.Divider("formatting"),
            Format("bold"), Format("italic"), Format("strike"), Format("code"), Format("link"),
            new MenuItem("lines", "Heading, list or quote", null!, null!)
            {
                Children =
                [
                    Format("heading1"), Format("heading2"), Format("heading3"),
                    Format("bullets"), Format("numbers"), Format("quote"),
                ],
            },
            MenuItem.Divider("more"),
            Do("image", "Place an image\u2026", PlaceImage),
            Do("metadata", "Add metadata to this paragraph\u2026", () => AddMetadata(true)),
            Do("comment", "Comment on the selection\u2026", Comment, enabled: chosen),
            Do("split", "Split the document here", Split, "F7"),
        ];
    }
}
