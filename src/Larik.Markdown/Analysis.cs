namespace Larik.Markdown;

/// <summary>A finding tied to a source line. A blocking one stops any disclosure.</summary>
public sealed record Diagnostic(string Code, int Line, string Message, bool Blocks = true);

public sealed record CitationItem(string Id, string? Label, string? Locator);

/// <summary>One bracketed citation group and where it sits in the parsed source.</summary>
public sealed record Citation(IReadOnlyList<CitationItem> Items, int Start, int Length);

/// <summary>Private fields bound to the paragraph that follows the directive.</summary>
public sealed record ParagraphMetadata(int Line, IReadOnlyDictionary<string, IReadOnlyList<string>> Fields);

/// <param name="PublicSource">The source without header and directive lines, otherwise byte exact.</param>
public sealed record MarkdownAnalysis(
    IReadOnlyDictionary<string, IReadOnlyList<string>> Header,
    IReadOnlyList<ParagraphMetadata> Metadata,
    string PublicSource,
    IReadOnlyList<Citation> Citations,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    public bool Blocked => Diagnostics.Any(d => d.Blocks);
}
