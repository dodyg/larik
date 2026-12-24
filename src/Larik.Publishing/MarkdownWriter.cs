using System.Text;
using Markdig.Extensions.Footnotes;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Publishing;

/// <summary>Rewrites only citations, footnote labels and internal links. Other bytes stay.</summary>
internal static class MarkdownWriter
{
    public static string Write(Plan plan, IReadOnlyList<List<Span>> bibliography)
    {
        var output = new StringBuilder();
        for (var i = 0; i < plan.Parts.Count; i++)
        {
            var part = plan.Parts[i];
            var (section, source, document) = part;
            if (plan.Linked.Contains(i + 1))
            {
                output.Append($"<a id=\"section-{i + 1}\"></a>\n\n");
            }

            if (section.Heading is { } heading)
            {
                output.Append('#', section.Level).Append(' ').Append(Escape(heading)).Append("\n\n");
            }

            // A title alone, as of a folder, adds no empty paragraph after its heading.
            var body = Rewrite(plan, part, source, document).TrimEnd('\r', '\n');
            if (body.Length > 0)
            {
                output.Append(body).Append("\n\n");
            }
        }

        if (bibliography.Count > 0)
        {
            output.Append("## References\n\n");
            foreach (var entry in bibliography)
            {
                output.Append(Format(entry)).Append("\n\n");
            }
        }

        return output.ToString().TrimEnd('\n') + "\n";
    }

    private static string Rewrite(Plan plan, Part part, string source, MarkdownDocument document)
    {
        var edits = new List<(int Start, int Length, string Text)>(
            part.Images.DistinctBy(i => i.Start).Select(i => (i.Start, i.Length, $"{plan.AssetsFolder}/{i.Name}")));
        foreach (var node in Plan.Nodes(document))
        {
            switch (node)
            {
                case Larik.Markdown.CitationInline citation:
                    edits.Add((citation.Span.Start, citation.Span.Length, Format(plan.Formatted[citation])));
                    break;
                case FootnoteLink { IsBackLink: false } link:
                    var reference = $"[{link.Footnote.Label}]";
                    var at = source.IndexOf(reference, Math.Max(0, link.Span.Start - 1), StringComparison.Ordinal);
                    edits.Add((Found(at), reference.Length, $"[^{plan.Notes[link.Footnote]}]"));
                    break;
                case Footnote note:
                    var definition = $"[{note.Label}]:";
                    var from = Math.Max(0, note.Span.Start - definition.Length);
                    edits.Add((Found(source.IndexOf(definition, from, StringComparison.Ordinal)), definition.Length, $"[^{plan.Notes[note]}]:"));
                    break;
                case LinkInline { IsImage: false, Url: { } url } link when Plan.IsInternal(url):
                    if (plan.Target(url) is { } anchor)
                    {
                        edits.Add((link.UrlSpan.Start, link.UrlSpan.Length, $"#section-{anchor}"));
                    }
                    else
                    {
                        // Keep the visible label and drop the private destination.
                        var labelEnd = link.LastChild is { } last ? last.Span.End + 1 : link.Span.Start + 1;
                        edits.Add((link.Span.Start, 1, ""));
                        edits.Add((labelEnd, link.Span.End + 1 - labelEnd, ""));
                    }

                    break;
            }
        }

        var text = new StringBuilder(source);
        foreach (var (start, length, replacement) in edits.OrderByDescending(e => e.Start))
        {
            text.Remove(start, length).Insert(start, replacement);
        }

        return text.ToString();
    }

    private static int Found(int index) =>
        index >= 0 ? index : throw new PublicationException("unsupported-content", "A footnote could not be located in the source.");

    private static string Format(List<Span> spans) => string.Concat(spans.Select(s =>
    {
        var mark = s.Italic && s.Bold ? "***" : s.Italic ? "*" : s.Bold ? "**" : "";
        return mark.Length == 0 || string.IsNullOrWhiteSpace(s.Text) ? Escape(s.Text) : mark + Escape(s.Text) + mark;
    }));

    private static string Escape(string text)
    {
        var output = new StringBuilder();
        foreach (var c in text)
        {
            if (c is '\\' or '`' or '*' or '_' or '[' or ']' or '<' or '>' or '#')
            {
                output.Append('\\');
            }

            output.Append(c is '\r' or '\n' ? ' ' : c);
        }

        return output.ToString();
    }
}
