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

    /// <summary>
    /// Whether every step keeps private Markdown private. New text may add none that cannot be read safely,
    /// and existing text keeps its fields where they are.
    /// </summary>
    public static Rejection CheckChanges(ProjectState state, IReadOnlyList<ProjectChange> changes)
    {
        var texts = new Dictionary<Guid, string>();
        var added = new HashSet<Guid>();
        string Text(Guid id) => texts.TryGetValue(id, out var text) ? text : Engine.Source(state, id);
        foreach (var change in changes)
        {
            switch (change)
            {
                case AddItemChange add:
                    added.Add(add.NodeId);
                    break;
                case SplitDocumentChange cut:
                    var whole = Text(cut.NodeId);
                    int[] edges = [0, .. cut.Parts.Select(part => part.Offset), whole.Length];
                    if (cut.Parts.Count == 0 || edges.Zip(edges.Skip(1)).Any(edge => edge.First >= edge.Second))
                    {
                        return Rejection.InvalidBoundary;
                    }

                    var pieces = edges.Zip(edges.Skip(1), (from, to) => whole[from..to]).ToList();
                    if (!Same(whole, pieces))
                    {
                        return Rejection.MetadataWouldMove;
                    }

                    texts[cut.NodeId] = pieces[0];
                    foreach (var (part, piece) in cut.Parts.Zip(pieces.Skip(1)))
                    {
                        texts[part.NodeId] = piece;
                    }

                    break;
                case ReplaceTextChange replace:
                    if (replace.Source.Contains('\0') || !(added.Contains(replace.NodeId)
                            ? !LarikMarkdown.Analyze(replace.Source).Blocked
                            : Metadata.Kept(Text(replace.NodeId), replace.Source)))
                    {
                        return Rejection.MetadataWouldMove;
                    }

                    texts[replace.NodeId] = replace.Source;
                    break;
            }
        }

        return Rejection.None;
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

    private static bool Same(string whole, string head, string tail) => Same(whole, [head, tail]);

    /// <summary>True when the parts mean, apart, what they mean as one.</summary>
    private static bool Same(string whole, IReadOnlyList<string> parts)
    {
        var all = LarikMarkdown.Analyze(whole);
        var apart = parts.Select(part => LarikMarkdown.Analyze(part)).ToList();
        return all.PublicSource == string.Concat(apart.Select(part => part.PublicSource))
            && all.Metadata.Count == apart.Sum(part => part.Metadata.Count)
            && all.Header.Count == apart[0].Header.Count && apart.Skip(1).All(part => part.Header.Count == 0)
            // A directive that has no paragraph of its own would bind to the neighbour's.
            && !apart.Append(all).SelectMany(part => part.Diagnostics).Any(IsBoundary);
    }

    private static bool IsBoundary(Diagnostic diagnostic) =>
        diagnostic.Blocks && (diagnostic.Code.Contains("directive", StringComparison.Ordinal)
            || diagnostic.Code.Contains("header", StringComparison.Ordinal));
}
