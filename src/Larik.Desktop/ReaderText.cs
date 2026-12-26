using Larik.Application;
using System.Text.RegularExpressions;
using Goo;
using Larik.Markdown;
using Markdig.Extensions.Abbreviations;
using Markdig.Extensions.Emoji;
using Markdig.Extensions.Figures;
using Markdig.Extensions.Footers;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Desktop;

/// <summary>Where the text of a table column stands.</summary>
internal enum ColumnSide
{
    Left,
    Center,
    Right,
}

/// <summary>What is read beyond ordinary Markdown.</summary>
internal sealed record Flavor(IReadOnlyDictionary<string, string> Alerts, bool AlignsTables)
{
    public static Flavor Plain { get; } = new(new Dictionary<string, string>(), false);

    /// <summary>The same for the same flavor, to notice when it changes.</summary>
    public string Key => $"{AlignsTables} {string.Join(',', Alerts.Keys)}";

    public static Flavor Of(IReadOnlyList<Plugin.Abstractions.MarkdownContribution> modules) => modules.Count == 0
        ? Plain
        : new(
            modules.SelectMany(m => m.Alerts).DistinctBy(a => a.Marker).ToDictionary(a => a.Marker, a => a.Title),
            modules.Any(m => m.AlignsTables));
}

/// <summary>What a line of the reader is, apart from ordinary text.</summary>
internal enum ReaderKind
{
    Text,
    Heading,
    Code,
    Row,
    Rule,
    Caption,
    Footer,
}

[Flags]
internal enum ReaderStyle
{
    None = 0,
    Strong = 1,
    Emphasis = 2,
    Strike = 4,
    Code = 8,
    Link = 16,
    Quiet = 32,
    Emoji = 64,
    Abbreviation = 128,
}

/// <param name="Address">Where a link leads, as it was written.</param>
/// <param name="Meaning">What an abbreviation stands for.</param>
internal readonly record struct ReaderRun(string Text, ReaderStyle Style, string? Address = null, string? Meaning = null);

/// <summary>Turns parsed Markdown into lines without its marks. The text itself is not changed.</summary>
internal static partial class ReaderText
{
    /// <summary>A web address written without marks. What ends a sentence or closes a bracket around it is not part of it.</summary>
    [GeneratedRegex(@"(?<![\w/.@])(?:https?://|www\.)(?=\w)(?:[^\s<>()]|\([^\s<>()]*\))+(?<![.,;:!?'""\u2019\u201D])")]
    private static partial Regex Address();

    private static List<ReaderRun> Linked(List<ReaderRun> runs) =>
    [
        .. runs.SelectMany(run =>
        {
            if ((run.Style & (ReaderStyle.Link | ReaderStyle.Code)) != 0)
            {
                return [run];
            }

            var parts = new List<ReaderRun>();
            var done = 0;
            foreach (Match found in Address().Matches(run.Text))
            {
                if (found.Index > done)
                {
                    parts.Add(run with { Text = run.Text[done..found.Index] });
                }

                parts.Add(new(found.Value, run.Style | ReaderStyle.Link, found.Value));
                done = found.Index + found.Length;
            }

            if (done == 0)
            {
                return [run];
            }

            if (done < run.Text.Length)
            {
                parts.Add(run with { Text = run.Text[done..] });
            }

            return parts;
        }),
    ];

    /// <summary>The cells of a table row are kept apart by a tab.</summary>
    private const string Cell = "\t";

    public static IEnumerable<ReaderLine> Lines(Guid node, string text, SourceMap map, Flavor? flavor = null)
    {
        flavor ??= Flavor.Plain;
        var lines = new List<ReaderLine>();
        Add(LarikMarkdown.Parse(text), new("", 0, false));
        return lines;

        void Line(Block block, IReadOnlyList<ReaderRun> runs, Place place, ReaderKind kind = ReaderKind.Text, int level = 0)
        {
            var alone = place.Indent == 0 && !place.Quoted ? Alone(block) : null;
            lines.Add(new(node, map.ToSource(place.Start ?? block.Span.Start), string.Concat(runs.Select(r => r.Text)), false)
            {
                Runs = runs, Kind = kind, Level = level, Mark = place.Mark, Indent = place.Indent, Quoted = place.Quoted,
                Image = alone?.AssetId, Caption = alone?.AssetId is null ? null : alone.Caption,
                Diagram = block is FencedCodeBlock fence ? Diagrams.Of(fence) : null,
                Alert = place.Alert,
            });
        }

        // The image a paragraph consists of, with the caption under it if it has one.
        Placement? Alone(Block block)
        {
            if (block is not ParagraphBlock || block.Span.IsEmpty)
            {
                return null;
            }

            var source = text.Substring(block.Span.Start, block.Span.Length).TrimEnd();
            return Placements.Find(source) is [var found] && found.Start == 0 && found.Length == source.Length ? found : null;
        }

        // The marker of an alert a quote begins with, when a module that is on knows it.
        string? AlertOf(QuoteBlock quote)
        {
            if (quote.Count == 0 || quote[0] is not ParagraphBlock { Span.IsEmpty: false } first)
            {
                return null;
            }

            var source = text.Substring(first.Span.Start, first.Span.Length);
            var line = source.Split('\n')[0].TrimEnd();
            return line.StartsWith("[!", StringComparison.Ordinal) && line.EndsWith(']')
                && flavor.Alerts.ContainsKey(line[2..^1].ToUpperInvariant()) ? line[2..^1].ToUpperInvariant() : null;
        }

        List<ReaderRun> Unmarked(LeafBlock first, string alert)
        {
            var runs = Runs(first.Inline, text);
            var marker = alert.Length + 3;
            if (runs.Count > 0 && runs[0].Text.Length >= marker)
            {
                runs[0] = runs[0] with { Text = runs[0].Text[marker..].TrimStart() };
            }

            return [.. runs.Where(run => run.Text.Length > 0)];
        }

        void Add(ContainerBlock parent, Place place)
        {
            foreach (var block in parent)
            {
                switch (block)
                {
                    case HeadingBlock heading:
                        Line(block, Runs(heading.Inline, text), place, ReaderKind.Heading, heading.Level);
                        break;
                    case ThematicBreakBlock:
                        Line(block, [], place, ReaderKind.Rule);
                        break;
                    case CodeBlock code:
                        Line(block, [new(code.Lines.ToString().TrimEnd('\r', '\n'), ReaderStyle.Code)], place, ReaderKind.Code);
                        break;
                    case Table table:
                        IReadOnlyList<ColumnSide>? sides = !flavor.AlignsTables ? null :
                        [
                            .. table.ColumnDefinitions.Select(c => c.Alignment switch
                            {
                                TableColumnAlign.Center => ColumnSide.Center,
                                TableColumnAlign.Right => ColumnSide.Right,
                                _ => ColumnSide.Left,
                            }),
                        ];
                        foreach (var row in table.OfType<TableRow>())
                        {
                            var style = row.IsHeader ? ReaderStyle.Strong : ReaderStyle.None;
                            var cells = row.OfType<TableCell>().Select(cell => cell.OfType<LeafBlock>().SelectMany(b => Runs(b.Inline, text, style))
                                .Select(run => run with { Text = run.Text.Replace(Cell, " ", StringComparison.Ordinal) }));
                            Line(row, [.. cells.SelectMany((cell, i) => i == 0 ? cell : cell.Prepend(new(Cell, style)))], place, ReaderKind.Row);
                            lines[^1] = lines[^1] with { Align = sides };
                        }

                        break;
                    case ListBlock list:
                        foreach (var item in list.OfType<ListItemBlock>())
                        {
                            var mark = item.Descendants<TaskList>().FirstOrDefault(t => t.Parent?.ParentBlock?.Parent == item) is { } task
                                ? task.Checked ? "\u2611" : "\u2610"
                                : list.IsOrdered ? $"{item.Order}{list.OrderedDelimiter}" : "\u2022";
                            Add(item, place with { Mark = mark, Indent = place.Indent + 1, Start = item.Span.Start });
                        }

                        break;
                    case QuoteBlock quote:
                        if (!place.Quoted && AlertOf(quote) is { } alert)
                        {
                            var title = flavor.Alerts[alert];
                            Line(quote, [new(title, ReaderStyle.Strong)], place with { Quoted = true, Alert = alert });
                            Add(quote, place with { Quoted = true, Alert = alert, Marker = quote[0] });
                            break;
                        }

                        Add(quote, place with { Quoted = true });
                        break;
                    case FooterBlock footer:
                        Add(footer, place with { Footer = true });
                        break;
                    case Footnote note:
                        Add(note, place with { Mark = $"{note.Order}.", Indent = place.Indent + 1, Start = note.Span.Start });
                        break;
                    case LinkReferenceDefinition or LinkReferenceDefinitionGroup:
                        break;
                    case ContainerBlock container:
                        Add(container, place);
                        break;
                    case LeafBlock leaf when (leaf == place.Marker ? Unmarked(leaf, place.Alert!) : Runs(leaf.Inline, text)) is { Count: > 0 } runs:
                        Line(block, runs, place, block is FigureCaption ? ReaderKind.Caption
                            : place.Footer ? ReaderKind.Footer : ReaderKind.Text);
                        break;
                    default:
                        continue;
                }

                // The mark and place of an item belong to its first line only.
                place = place with { Mark = "", Start = null };
            }
        }
    }

    private readonly record struct Place(
        string Mark, int Indent, bool Quoted, int? Start = null, string? Alert = null, Block? Marker = null, bool Footer = false);

    /// <summary>One line of text with its marks read, whatever it would mean at the start of a block.</summary>
    public static IReadOnlyList<ReaderRun> Inline(string line)
    {
        // Behind a word, nothing at the start of the line can make a heading or a list of it.
        const string word = "a ";
        var source = word + line;
        var runs = LarikMarkdown.Parse(source).OfType<ParagraphBlock>().SelectMany(p => Runs(p.Inline, source)).ToList();
        if (runs.Count == 0 || !runs[0].Text.StartsWith(word, StringComparison.Ordinal))
        {
            return runs.Count == 0 ? [] : [runs[0] with { Text = runs[0].Text[1..] }, .. runs.Skip(1)];
        }

        runs[0] = runs[0] with { Text = runs[0].Text[word.Length..] };
        return [.. runs.Where(run => run.Text.Length > 0)];
    }

    private static List<ReaderRun> Runs(ContainerInline? inlines, string source, ReaderStyle style = ReaderStyle.None)
    {
        var runs = new List<ReaderRun>();
        Add(inlines, style);
        if (runs.Count > 0)
        {
            runs[0] = runs[0] with { Text = runs[0].Text.TrimStart() };
        }

        return Linked(runs);

        void Say(string text, ReaderStyle style, string? address = null, string? meaning = null)
        {
            if (text.Length == 0)
            {
                return;
            }

            if (runs.Count > 0 && runs[^1].Style == style && runs[^1].Address == address && runs[^1].Meaning == meaning)
            {
                runs[^1] = runs[^1] with { Text = runs[^1].Text + text };
            }
            else
            {
                runs.Add(new(text, style, address, meaning));
            }
        }

        void Add(ContainerInline? parent, ReaderStyle style, string? address = null)
        {
            foreach (var inline in parent ?? Enumerable.Empty<Inline>())
            {
                switch (inline)
                {
                    case EmojiInline emoji:
                        Say(emoji.Content.ToString(), style | ReaderStyle.Emoji, address);
                        break;
                    case AbbreviationInline abbreviation:
                        Say(abbreviation.Abbreviation.Label ?? "", style | ReaderStyle.Abbreviation, address,
                            abbreviation.Abbreviation.Text.ToString());
                        break;
                    case LiteralInline literal:
                        Say(literal.Content.ToString(), style, address);
                        break;
                    case CodeInline code:
                        Say(code.Content, style | ReaderStyle.Code, address);
                        break;
                    case LineBreakInline end:
                        Say(end.IsHard ? "\n" : " ", style, address);
                        break;
                    case HtmlEntityInline entity:
                        Say(entity.Transcoded.ToString(), style, address);
                        break;
                    case AutolinkInline auto:
                        Say(auto.Url, style | ReaderStyle.Link, auto.IsEmail ? $"mailto:{auto.Url}" : auto.Url);
                        break;
                    case FootnoteLink note:
                        Say(note.IsBackLink ? "" : $"[{note.Footnote.Order}]", style | ReaderStyle.Quiet);
                        break;
                    case LinkInline { IsImage: true } image:
                        var described = string.Concat(Runs(image, source).Select(r => r.Text));
                        Say(described.Length == 0 ? "[Image]" : $"[Image: {described}]", style | ReaderStyle.Quiet);
                        break;
                    case LinkInline link:
                        Add(link, style | ReaderStyle.Link, link.Url);
                        break;
                    case EmphasisInline emphasis:
                        Add(emphasis, style | (emphasis.DelimiterChar == '~' ? ReaderStyle.Strike
                            : emphasis.DelimiterChar == '"' ? ReaderStyle.Emphasis
                            : emphasis.DelimiterCount >= 2 ? ReaderStyle.Strong : ReaderStyle.Emphasis), address);
                        break;
                    case TaskList:
                        break;
                    case ContainerInline container:
                        Add(container, style, address);
                        break;
                    default:
                        // Citations, and anything not known here, are shown as they were written.
                        Say(inline.Span.IsEmpty ? "" : source.Substring(inline.Span.Start, inline.Span.Length), style);
                        break;
                }
            }
        }
    }

    /// <summary>
    /// The address to open for a link, or null when it may not be opened. Text can come from anywhere, and
    /// opening a file or a program's own kind of address can run things, so only web and email are taken,
    /// and links to a document of the project, which never leave the app.
    /// </summary>
    public static Uri? Target(string? address) =>
        address is not null
        && Uri.TryCreate(address.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? $"https://{address}" : address, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeMailto
            || Item(uri) is not null)
            ? uri
            : null;

    /// <summary>The item of the project that a link leads to, or null when it leads elsewhere.</summary>
    public static Guid? Item(Uri uri) =>
        uri.OriginalString.StartsWith(Links.Scheme, StringComparison.OrdinalIgnoreCase)
        && Guid.TryParse(uri.OriginalString[Links.Scheme.Length..].Split('#', '?')[0], out var id)
            ? id
            : null;

    /// <summary>One line as it is drawn. Sizes come from the reading profile.</summary>
    public static Blob Draw(ReaderLine line, Profile profile, string font, Blob? picture = null, Action<Uri>? open = null, bool selectable = false,
        Action<string>? explain = null)
    {
        var size = Look.Size(profile.Size);
        if (picture is not null)
        {
            return line.Caption is { Length: > 0 } caption
                ? new Column(picture, new Text(caption)
                {
                    Selectable = selectable,
                    Color = Look.Muted, FontFamily = font, FontSize = size * 0.85, FontWeight = profile.Weight, LineHeight = profile.LineHeight,
                })
                {
                    Gap = 6, AlignItems = AlignItems.Center,
                }
                : new Column(picture) { AlignItems = AlignItems.Center };
        }

        if (line.Kind == ReaderKind.Rule)
        {
            return new Column { Height = 1, Margin = new Edges(size * 0.6, 0), BackgroundColor = Look.Border };
        }

        var scale = line.Kind != ReaderKind.Heading ? 1 : line.Level switch { 1 => 1.6, 2 => 1.35, 3 => 1.15, _ => 1 };
        Action Pressed(ReaderRun run) =>
            open is not null && Target(run.Address) is { } uri ? () => open(uri)
            : explain is not null && run.Meaning is { } meaning ? () => explain($"{run.Text}: {meaning}")
            : null!;
        var small = line.Kind is ReaderKind.Caption or ReaderKind.Footer;
        Text Words(IEnumerable<ReaderRun> runs) => new([.. runs.Select(r => new TextSpan(r.Text, StyleOf(r.Style), Pressed(r)))])
        {
            Selectable = selectable,
            Color = line.Boundary || small || (line.Quoted && line.Alert is null) ? Look.Muted : Look.Body,
            FontFamily = font,
            FontSize = size * (line.Boundary ? 0.8 : small ? 0.85 : scale),
            FontWeight = line.Kind == ReaderKind.Heading ? 700 : profile.Weight,
            LineHeight = line.Kind == ReaderKind.Heading ? 1.3 : profile.LineHeight,
        };

        Blob body = line.Kind switch
        {
            ReaderKind.Code => new Column(Words(line.Runs))
            {
                Padding = new Edges(8, 12), BorderRadius = 6, BackgroundColor = Themes.Color(Look.Current["sunken"]),
            },
            ReaderKind.Row => new Row([.. Cells(line.Runs).Select((cell, i) => new Column(Words(cell))
            {
                FlexGrow = 1, FlexBasis = 0, MinWidth = 0,
                AlignItems = line.Align?.ElementAtOrDefault(i) switch
                {
                    ColumnSide.Center => AlignItems.Center,
                    ColumnSide.Right => AlignItems.End,
                    _ => AlignItems.Stretch,
                },
            })])
            {
                Gap = 12, Padding = new Edges(0, 0, 4, 0), BorderWidth = new Edges(0, 0, 1, 0), BorderColor = Look.Border,
            },
            ReaderKind.Caption => new Column(Words(line.Runs)) { AlignItems = AlignItems.Center },
            _ => Words(line.Boundary ? [new(line.Text, ReaderStyle.None)] : line.Runs),
        };
        if (line.Indent > 0)
        {
            body = new Row(
                new Column(Words([new(line.Mark, ReaderStyle.None)])) { Width = size * 1.6, FlexShrink = 0 },
                new Column(body) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0 })
            {
                Padding = new Edges(0, 0, 0, size * 1.6 * (line.Indent - 1)),
            };
        }

        return line.Quoted
            ? new Column(body) { Padding = new Edges(0, 0, 0, 14), BorderWidth = new Edges(0, 0, 0, 3), BorderColor = line.Alert is null ? Look.Border : Look.Accent }
            : body;
    }

    private static List<List<ReaderRun>> Cells(IReadOnlyList<ReaderRun> runs)
    {
        var cells = new List<List<ReaderRun>> { new() };
        foreach (var run in runs)
        {
            foreach (var (index, part) in run.Text.Split(Cell).Index())
            {
                if (index > 0)
                {
                    cells.Add([]);
                }

                cells[^1].Add(run with { Text = part });
            }
        }

        return cells;
    }

    internal static Style StyleOf(ReaderStyle style)
    {
        var made = new Style();
        if (style.HasFlag(ReaderStyle.Strong))
        {
            made.FontWeight = 700;
        }

        if (style.HasFlag(ReaderStyle.Emphasis))
        {
            made.FontStyle = FontStyle.Italic;
        }

        if (style.HasFlag(ReaderStyle.Strike))
        {
            made.TextDecoration = TextDecoration.LineThrough;
        }

        if (style.HasFlag(ReaderStyle.Code))
        {
            made.FontFamily = Themes.Families(Look.Current.CodeFont);
        }

        if (style.HasFlag(ReaderStyle.Abbreviation))
        {
            made.TextDecoration = TextDecoration.Underline;
        }

        // A reading font can have a plain glyph of its own, such as a black heart.
        if (style.HasFlag(ReaderStyle.Emoji))
        {
            made.FontFamily = "Segoe UI Emoji";
        }

        if (style.HasFlag(ReaderStyle.Link))
        {
            made.Color = Themes.Color(Look.Current["link"]);
        }

        if (style.HasFlag(ReaderStyle.Quiet))
        {
            made.Color = Look.Muted;
        }

        return made;
    }
}
