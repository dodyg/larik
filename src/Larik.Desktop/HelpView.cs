using Goo;
using Goo.Widgets;
using Larik.Markdown;

namespace Larik.Desktop;

/// <summary>One page of the help.</summary>
/// <param name="ModuleId">The module that brought it, or null for a part of the app itself.</param>
/// <param name="State">Whether its module is on, in words.</param>
internal sealed record HelpPage(string Group, string Title, string Markdown, string? ModuleId = null, string State = "")
{
    public string Key => $"{ModuleId}/{Title}";
}

/// <summary>
/// The help: a list of topics to search, and the one being read. The topics are asked for each time,
/// so that a module that is turned on or off brings its own or takes them with it.
/// </summary>
internal sealed class HelpView(Func<IReadOnlyList<HelpPage>> pages, Action changed)
{
    private static readonly Profile Text = new("IBM Plex Sans", 14, 400, 1.55, 84);

    private readonly Dictionary<string, IReadOnlyList<ReaderLine>> read = [];
    private string? chosen;

    public ElementHandle Field { get; } = new();

    public string Query { get; set; } = "";

    /// <summary>The topics that hold every word searched for, those with one in the title first.</summary>
    public IReadOnlyList<HelpPage> Found
    {
        get
        {
            var words = UiText.Fold(Query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool Holds(string text) => words.All(word => text.Contains(word, StringComparison.Ordinal));
            return words.Length == 0 ? pages()
                : [.. pages().Select(page => (Page: page, Title: UiText.Fold(page.Title)))
                    .Where(p => Holds($"{p.Title} {UiText.Fold(p.Page.Markdown)}"))
                    .OrderBy(p => words.Any(word => p.Title.Contains(word, StringComparison.Ordinal)) ? 0 : 1).Select(p => p.Page)];
        }
    }

    /// <summary>The topic being read. The first one when its module took it away.</summary>
    public HelpPage Current
    {
        get
        {
            var all = pages();
            return all.FirstOrDefault(page => page.Key == chosen) ?? all[0];
        }
    }

    /// <summary>Goes to the first topic of a module.</summary>
    public void Open(string moduleId)
    {
        (chosen, Query) = (pages().FirstOrDefault(page => page.ModuleId == moduleId)?.Key, "");
        changed();
    }

    /// <summary>Goes to the first topic that was found.</summary>
    public void Choose()
    {
        if (Found is [var first, ..])
        {
            Read(first);
        }
    }

    private void Read(HelpPage page)
    {
        chosen = page.Key;
        changed();
    }

    /// <summary>The lines of a topic. A module wrote it, so text that cannot be read as Markdown is shown as it is.</summary>
    public static IReadOnlyList<ReaderLine> Lines(string markdown)
    {
        try
        {
            return [.. ReaderText.Lines(Guid.Empty, markdown, new SourceMap(markdown, []))];
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return [new(Guid.Empty, 0, markdown, false) { Runs = [new(markdown, ReaderStyle.None)] }];
        }
    }

    public Blob View(string locale, Action close)
    {
        var (found, page) = (Found, Current);
        var rows = new List<Blob>();
        var group = "";
        foreach (var (index, item) in found.Index())
        {
            // Results stand in the order they fit, not under headings.
            if (Query.Trim().Length == 0 && item.Group != group)
            {
                group = item.Group;
                rows.Add(new Column(Kit.Muted(group)) { Padding = new Edges(index == 0 ? 2 : 14, 8, 4, 8), FlexShrink = 0 });
            }

            rows.Add(Kit.Pick(item.Title, null, () => Read(item), marked: item.Key == page.Key));
        }

        if (found.Count == 0)
        {
            rows.Add(new Column(Kit.Muted(UiText.Get(locale, "nothing"))) { Padding = new Edges(6, 8), FlexShrink = 0 });
        }

        var list = Kit.Scroll(rows);
        (list.Padding, list.Gap) = (new Edges(0, 8, 14, 8), 1);
        var search = Kit.Search(
            Query,
            value =>
            {
                Query = value;
                changed();
            },
            Choose,
            key =>
            {
                if (key.Key != Goo.Key.Escape || key.IsComposing)
                {
                    return false;
                }

                close();
                return true;
            },
            Field, UiText.Get(locale, "askHelp"), UiText.Get(locale, "askHelp"));

        if (!read.TryGetValue(page.Markdown, out var lines))
        {
            read[page.Markdown] = lines = Lines(page.Markdown);
        }

        var text = new List<Blob> { Kit.Strong(page.Title, 24) };
        if (page.State.Length > 0)
        {
            text.Add(Kit.Muted(page.State));
        }

        var font = Themes.Families(Text.Font);
        text.AddRange(lines.Select(line => new Column(ReaderText.Draw(line, Text, font))
        {
            Padding = new Edges(line.Kind == ReaderKind.Heading ? 12 : 0, 0, 0, 0), FlexShrink = 0,
        }));
        var body = new Column([.. text])
        {
            Gap = 10, Width = Length.Percent(100), MaxWidth = Look.Size(Text.Size) * Text.Width * 0.5, FlexShrink = 0,
        };
        // In brackets, because a column alone would be taken for the list of what it holds.
        var column = Kit.Scroll([body]);
        // Another topic starts at its top.
        (column.Key, column.Padding, column.AlignItems, column.MinWidth) = (page.Key, new Edges(24, 32), AlignItems.Center, 0);

        return new Row(
            new Column(
                new Column(
                    new Row(
                        new Column(Kit.Strong(UiText.Get(locale, "help"), 15)) { FlexGrow = 1 },
                        Kit.Picture(Icon.Close, "Close the help", close)) { AlignItems = AlignItems.Center, FlexShrink = 0 },
                    search)
                {
                    Gap = 8, Padding = new Edges(10, 14), FlexShrink = 0,
                },
                list)
            {
                Width = 250,
                FlexShrink = 0,
                MinHeight = 0,
                BackgroundColor = Look.Panel,
                BorderWidth = new Edges(0, 1, 0, 0),
                BorderColor = Look.Border,
            },
            column)
        {
            FlexGrow = 1, FlexBasis = 0, MinHeight = 0, BackgroundColor = Look.Canvas, AccessibilityName = "Help",
        };
    }
}
