namespace Larik.Markdown;

/// <summary>A finding tied to a source line. A blocking one stops any disclosure.</summary>
public sealed record Diagnostic(string Code, int Line, string Message, bool Blocks = true);

public sealed record CitationItem(string Id, string? Label, string? Locator);

/// <summary>One bracketed citation group and where it sits in the parsed source.</summary>
public sealed record Citation(IReadOnlyList<CitationItem> Items, int Start, int Length);

/// <summary>Private fields bound to the paragraph that follows the directive.</summary>
public sealed record ParagraphMetadata(int Line, IReadOnlyDictionary<string, IReadOnlyList<string>> Fields);

/// <summary>Places in the public text and in UTF-8, both from positions in the source string.</summary>
public sealed class SourceMap(string source, IReadOnlyList<(int Public, int Source)> segments)
{
    /// <summary>The source position of a position in the public text.</summary>
    public int ToSource(int publicOffset)
    {
        var found = (Public: 0, Source: 0);
        foreach (var segment in segments)
        {
            if (segment.Public > publicOffset)
            {
                break;
            }

            found = segment;
        }

        return found.Source + (publicOffset - found.Public);
    }

    /// <summary>The UTF-8 byte offset of a UTF-16 position in the source.</summary>
    public int ToByte(int sourceOffset) => System.Text.Encoding.UTF8.GetByteCount(source.AsSpan(0, sourceOffset));
}

/// <param name="PublicSource">
/// The source without header and directive lines and without a byte order mark, otherwise unchanged.
/// </param>
public sealed record MarkdownAnalysis(
    IReadOnlyDictionary<string, IReadOnlyList<string>> Header,
    IReadOnlyList<ParagraphMetadata> Metadata,
    string PublicSource,
    IReadOnlyList<Citation> Citations,
    IReadOnlyList<Diagnostic> Diagnostics,
    SourceMap Map)
{
    public bool Blocked => Diagnostics.Any(d => d.Blocks);
}
