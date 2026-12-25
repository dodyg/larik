namespace Larik.Editor;

public enum StyleKind
{
    Heading,
    Strong,
    Emphasis,
    Code,

    /// <summary>The kinds below are of script code, never of a manuscript.</summary>
    Comment,
    Literal,
    Keyword,
    Api,
}

/// <summary>A half-open UTF-16 range of the source. Styling never changes the text.</summary>
public readonly record struct StyleSpan(int Start, int Length, StyleKind Kind);

/// <summary>
/// P04 stand-in that gives background styling a realistic cost: ATX headings, strong, emphasis and
/// inline code on one line. It is not the Larik dialect. D09 replaces it with the Markdig parser.
/// </summary>
public static class MarkdownStyler
{
    public static IReadOnlyList<StyleSpan> Analyze(string text, CancellationToken cancellation = default)
    {
        var spans = new List<StyleSpan>();
        var lineStart = 0;
        while (lineStart < text.Length)
        {
            cancellation.ThrowIfCancellationRequested();
            var newline = text.IndexOf('\n', lineStart);
            var next = newline < 0 ? text.Length : newline + 1;
            var end = newline < 0 ? text.Length : newline;
            if (end > lineStart && text[end - 1] == '\r')
            {
                end--;
            }

            AnalyzeLine(text, lineStart, end, spans);
            lineStart = next;
        }

        return spans;
    }

    private static void AnalyzeLine(string text, int start, int end, List<StyleSpan> spans)
    {
        var hashes = 0;
        while (start + hashes < end && text[start + hashes] == '#')
        {
            hashes++;
        }

        if (hashes is >= 1 and <= 3 && start + hashes < end && text[start + hashes] == ' ')
        {
            spans.Add(new StyleSpan(start, end - start, StyleKind.Heading));
            return;
        }

        var index = start;
        while (index < end)
        {
            var (marker, kind) = text[index] switch
            {
                '`' => ("`", StyleKind.Code),
                '*' when index + 1 < end && text[index + 1] == '*' => ("**", StyleKind.Strong),
                '*' => ("*", StyleKind.Emphasis),
                _ => ("", default),
            };

            if (marker.Length == 0)
            {
                index++;
                continue;
            }

            var from = index + marker.Length;
            var close = text.AsSpan(from, end - from).IndexOf(marker);
            if (close <= 0)
            {
                index = from;
                continue;
            }

            var after = from + close + marker.Length;
            spans.Add(new StyleSpan(index, after - index, kind));
            index = after;
        }
    }
}
