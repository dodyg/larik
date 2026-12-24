using Larik.Contracts;
using Larik.Core;
using Larik.Markdown;

namespace Larik.Application;

/// <summary>What merging two documents would give, shown before it is done.</summary>
/// <param name="Text">The exact concatenation.</param>
/// <param name="Metadata">The directives of both, which stay with their paragraphs.</param>
public sealed record MergePreview(string Text, IReadOnlyList<MetadataBlock> Metadata, Rejection Rejection)
{
    /// <summary>Marked paragraphs are only merged on an explicit choice.</summary>
    public bool NeedsConfirmation => Metadata.Count > 0;
}

/// <summary>
/// What private Markdown allows of a split or merge. Both keep every character, so the only danger is
/// that a character changes meaning: a header or directive that stops being one would be published.
/// </summary>
public static class Structuring
{
    public static Rejection CheckSplit(string source, int offset)
    {
        if (offset <= 0 || offset >= source.Length)
        {
            return Rejection.InvalidBoundary;
        }

        return Same(source, source[..offset], source[offset..]) ? Rejection.None : Rejection.MetadataWouldMove;
    }

    public static MergePreview PreviewMerge(ProjectState state, Guid first, Guid second)
    {
        var (head, tail) = (Engine.Source(state, first), Engine.Source(state, second));
        var text = head + tail;
        IReadOnlyList<MetadataBlock> directives =
        [
            .. Metadata.Read(head).Concat(Metadata.Read(tail)).Where(block => block.Scope == MetadataScope.Paragraph),
        ];
        return new(text, directives, Same(text, head, tail) ? Rejection.None : Rejection.MetadataWouldMove);
    }

    /// <summary>True when the two parts mean, apart, what they mean as one.</summary>
    private static bool Same(string whole, string head, string tail)
    {
        var (all, a, b) = (LarikMarkdown.Analyze(whole), LarikMarkdown.Analyze(head), LarikMarkdown.Analyze(tail));
        return all.PublicSource == a.PublicSource + b.PublicSource
            && all.Metadata.Count == a.Metadata.Count + b.Metadata.Count
            && all.Header.Count == a.Header.Count && b.Header.Count == 0
            // A directive that has no paragraph of its own would bind to the neighbour's.
            && !a.Diagnostics.Concat(b.Diagnostics).Concat(all.Diagnostics).Any(IsBoundary);
    }

    private static bool IsBoundary(Diagnostic diagnostic) =>
        diagnostic.Blocks && (diagnostic.Code.Contains("directive", StringComparison.Ordinal)
            || diagnostic.Code.Contains("header", StringComparison.Ordinal));
}
