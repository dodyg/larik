using System.Text.RegularExpressions;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Syntax.Inlines;

namespace Larik.Markdown;

public sealed class CitationInline : LeafInline
{
    public required IReadOnlyList<CitationItem> Items { get; init; }
}

/// <summary>
/// Recognizes <c>[@key]</c>, <c>[@key, p. 14]</c> and groups separated by semicolons. Running as an
/// inline parser keeps it out of code spans and link destinations.
/// </summary>
internal sealed partial class CitationParser : InlineParser
{
    public CitationParser() => OpeningCharacters = ['['];

    public override bool Match(InlineProcessor processor, ref StringSlice slice)
    {
        if (slice.PeekChar() != '@')
        {
            return false;
        }

        var text = slice.Text.AsSpan(slice.Start, slice.Length);
        var close = text.IndexOf(']');
        if (close < 0 || (close + 1 < text.Length && text[close + 1] is '(' or '['))
        {
            return false;
        }

        var items = new List<CitationItem>();
        foreach (var part in text[1..close].ToString().Split(';'))
        {
            var match = Item().Match(part.Trim());
            if (!match.Success)
            {
                return false;
            }

            var label = match.Groups["label"].Value switch
            {
                "p." or "pp." => "page",
                "chap." => "chapter",
                "sec." or "§" => "section",
                _ => null,
            };
            items.Add(new CitationItem(match.Groups["key"].Value, label, label is null ? null : match.Groups["locator"].Value));
        }

        var start = processor.GetSourcePosition(slice.Start, out var line, out var column);
        processor.Inline = new CitationInline
        {
            Items = items,
            Line = line,
            Column = column,
            Span = new(start, start + close),
        };
        slice.Start += close + 1;
        return true;
    }

    [GeneratedRegex(@"^@(?<key>[\p{L}\p{N}_](?:[\p{L}\p{N}_:.\-/]*[\p{L}\p{N}_])?)(?:,\s*(?<label>pp?\.|chap\.|sec\.|§)\s*(?<locator>[\p{N}ivxlc]+(?:\s*[-–]\s*[\p{N}ivxlc]+)?))?$")]
    private static partial Regex Item();
}
