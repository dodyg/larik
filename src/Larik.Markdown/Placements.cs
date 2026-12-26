using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Markdown;

/// <summary>One use of an image in a text. The caption belongs to this use only.</summary>
public sealed record Placement(string Url, string Alt, string? Caption, int Start, int Length, int Line)
{
    public const string Scheme = "asset://";

    /// <summary>The asset this refers to, or null for another kind of image or a malformed reference.</summary>
    public Guid? AssetId =>
        Url.StartsWith(Scheme, StringComparison.Ordinal) && Guid.TryParseExact(Url.AsSpan(Scheme.Length), "N", out var id)
            ? id
            : null;
}

/// <summary>
/// Finds image uses as the parser sees them, so that image-like text in code is not one. A caption is
/// the line directly after a standalone image that starts with a colon and a space.
/// </summary>
public static class Placements
{
    /// <summary>What was found in a text, for as long as something holds that text.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, IReadOnlyList<Placement>> Known = [];

    /// <summary>Reads a text once, however often it is asked about.</summary>
    public static IReadOnlyList<Placement> Find(string source) => Known.GetValue(source, Read);

    private static IReadOnlyList<Placement> Read(string source) =>
        !source.Contains("![", StringComparison.Ordinal) ? [] :
    [
        .. LarikMarkdown.Parse(source).Descendants<LinkInline>().Where(link => link.IsImage).Select(link =>
        {
            var caption = Caption(link);
            var end = caption is { } found ? found.End : link.Span.End;
            return new Placement(
                link.Url ?? "", Text(link), caption?.Text, link.Span.Start, end - link.Span.Start + 1, link.Line + 1);
        }),
    ];

    private static (string Text, int End)? Caption(LinkInline image)
    {
        if (image.PreviousSibling is not null || image.NextSibling is not LineBreakInline { NextSibling: { } first }
            || first is not LiteralInline literal || !literal.Content.ToString().StartsWith(": ", StringComparison.Ordinal))
        {
            return null;
        }

        var text = new System.Text.StringBuilder();
        var end = first.Span.End;
        for (Inline? inline = first; inline is not null and not LineBreakInline; inline = inline.NextSibling)
        {
            text.Append(inline switch
            {
                LiteralInline part => part.Content.ToString(),
                Markdig.Extensions.Abbreviations.AbbreviationInline abbreviation => abbreviation.Abbreviation.Label,
                CodeInline code => code.Content,
                ContainerInline container => Text(container),
                _ => " ",
            });
            end = inline.Span.End;
        }

        return (text.ToString()[2..], end);
    }

    private static string Text(ContainerInline container) => string.Concat(container.Select(inline => inline switch
    {
        LiteralInline literal => literal.Content.ToString(),
        Markdig.Extensions.Abbreviations.AbbreviationInline abbreviation => abbreviation.Abbreviation.Label,
        CodeInline code => code.Content,
        ContainerInline inner => Text(inner),
        _ => " ",
    }));
}
