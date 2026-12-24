using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fsharp.Citeproc;
using Larik.Markdown;

namespace Larik.Publishing;

internal sealed record Span(string Text, bool Italic = false, bool Bold = false, bool Superscript = false);

/// <summary>Formats every citation of the publication in one offline pass.</summary>
internal static partial class Citations
{
    public static (List<List<Span>> Clusters, List<List<Span>> Bibliography) Format(
        string style, IReadOnlyList<JsonElement> items, IReadOnlyList<Citation> citations)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            json.WriteString("style", style);
            json.WriteString("format", "html");
            json.WriteStartArray("items");
            foreach (var item in items)
            {
                item.WriteTo(json);
            }

            json.WriteEndArray();
            json.WriteStartArray("citations");
            // Fsharp.Citeproc 1.1.0 gives no year suffix to works that are only ever cited together.
            // Citing each work once more, alone, restores it. Those extra results are discarded.
            var alone = citations.SelectMany(c => c.Items).DistinctBy(i => i.Id)
                .Select(i => new Citation([new Larik.Markdown.CitationItem(i.Id, null, null)], 0, 0));
            foreach (var citation in citations.Concat(alone))
            {
                json.WriteStartArray();
                foreach (var item in citation.Items)
                {
                    json.WriteStartObject();
                    json.WriteString("id", item.Id);
                    if (item.Locator is not null)
                    {
                        json.WriteString("locator", item.Locator);
                        json.WriteString("label", item.Label);
                    }

                    json.WriteEndObject();
                }

                json.WriteEndArray();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        var result = Citeproc.renderJson(Encoding.UTF8.GetString(stream.ToArray()));
        if (result.IsError)
        {
            throw new PublicationException("citation-processor", string.Join(" ", result.ErrorValue.Select(e => e.Message)));
        }

        using var output = JsonDocument.Parse(result.ResultValue);
        List<List<Span>> Read(string name) =>
            [.. output.RootElement.GetProperty(name).EnumerateArray().Select(e => Spans(e.GetString()!))];
        return (Read("citations")[..citations.Count], Read("bibliography"));
    }

    /// <summary>Keeps italic, bold and superscript from the processor's HTML.</summary>
    private static List<Span> Spans(string html)
    {
        var spans = new List<Span>();
        var open = new Stack<(bool Italic, bool Bold, bool Superscript)>();
        var current = (Italic: false, Bold: false, Superscript: false);
        foreach (var token in Tokens().Matches(html).Select(m => m.Value))
        {
            if (token.StartsWith("</", StringComparison.Ordinal))
            {
                current = open.Count > 0 ? open.Pop() : default;
            }
            else if (token.StartsWith('<'))
            {
                if (token.EndsWith("/>", StringComparison.Ordinal))
                {
                    continue;
                }

                open.Push(current);
                var name = token[1..].Split(' ', '>')[0];
                current.Italic |= name is "i" or "em" || token.Contains("font-style:italic", StringComparison.Ordinal);
                current.Bold |= name is "b" or "strong" || token.Contains("font-weight:bold", StringComparison.Ordinal);
                current.Superscript |= name is "sup";
            }
            else
            {
                spans.Add(new(WebUtility.HtmlDecode(token), current.Italic, current.Bold, current.Superscript));
            }
        }

        while (spans.Count > 0 && string.IsNullOrWhiteSpace(spans[0].Text))
        {
            spans.RemoveAt(0);
        }

        while (spans.Count > 0 && string.IsNullOrWhiteSpace(spans[^1].Text))
        {
            spans.RemoveAt(spans.Count - 1);
        }

        return spans;
    }

    [GeneratedRegex("<[^>]*>|[^<]+")]
    private static partial Regex Tokens();
}

internal sealed class PublicationException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
