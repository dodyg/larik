using Larik.Contracts;
using Larik.Core;
using Larik.Markdown;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Application;

/// <summary>A place a link can lead to. The path tells items with the same title apart.</summary>
public sealed record LinkTarget(Guid NodeId, string Title, string Path, bool InTrash);

public enum LinkState
{
    Ok,
    InTrash,
    Missing,
}

/// <summary>One internal link of a document, where it is in the source.</summary>
public sealed record InternalLink(Guid SourceId, Guid TargetId, string Label, int Start, int Length, LinkState State);

/// <summary>
/// Internal links by ID, so renaming, splitting, moving and restoring never break them. The index
/// reads a document again only when its text has changed.
/// </summary>
public sealed class Links
{
    public const string Scheme = "larik://document/";
    private readonly Dictionary<Guid, (string Source, List<(Guid Target, string Label, int Start, int Length)> Links)> cache = [];

    public static string Markdown(Guid target, string label) =>
        $"[{label.Replace("\\", "\\\\").Replace("[", "\\[").Replace("]", "\\]").ReplaceLineEndings(" ")}]({Scheme}{target:D})";

    /// <summary>Items whose title holds what was typed, in binder order, Trash left out.</summary>
    public static IReadOnlyList<LinkTarget> Complete(ProjectState state, string typed) =>
        [.. Targets(state).Where(t => !t.InTrash && t.Title.Contains(typed, StringComparison.CurrentCultureIgnoreCase))];

    /// <summary>Every item a link can name. The system roots are not among them.</summary>
    public static IReadOnlyList<LinkTarget> Targets(ProjectState state)
    {
        var nodes = Engine.Snapshot(state).Nodes;
        var byId = nodes.ToDictionary(n => n.NodeId);
        var research = Engine.Research(state);
        return
        [
            .. nodes.Where(n => n.ParentId != Guid.Empty).Select(node =>
            {
                var names = new List<string> { node.Title };
                var at = node.ParentId;
                while (byId.TryGetValue(at, out var parent) && parent.ParentId != Guid.Empty)
                {
                    names.Insert(0, parent.Title);
                    at = parent.ParentId;
                }

                return new LinkTarget(node.NodeId, node.Title, string.Join(" / ", names), at != state.RootId && at != research);
            }),
        ];
    }

    /// <summary>The links of every document, with what has been typed and not saved.</summary>
    public IReadOnlyList<InternalLink> All(ProjectState state, IReadOnlyDictionary<Guid, string>? unsaved = null)
    {
        var targets = Targets(state).ToDictionary(t => t.NodeId);
        var documents = Engine.Snapshot(state).Nodes.Where(n => n.Kind == NodeKinds.Document).Select(n => n.NodeId);
        return
        [
            .. documents.SelectMany(id =>
            {
                var source = unsaved is not null && unsaved.TryGetValue(id, out var typed) ? typed : Engine.Source(state, id);
                return Read(id, source).Select(link => new InternalLink(
                    id, link.Target, link.Label, link.Start, link.Length,
                    !targets.TryGetValue(link.Target, out var target) ? LinkState.Missing
                    : target.InTrash ? LinkState.InTrash
                    : LinkState.Ok));
            }),
        ];
    }

    /// <summary>Links leading to an item from documents outside the Trash.</summary>
    public IReadOnlyList<InternalLink> Backlinks(ProjectState state, Guid target, IReadOnlyDictionary<Guid, string>? unsaved = null)
    {
        var trashed = Targets(state).Where(t => t.InTrash).Select(t => t.NodeId).ToHashSet();
        return [.. All(state, unsaved).Where(l => l.TargetId == target && !trashed.Contains(l.SourceId))];
    }

    private List<(Guid Target, string Label, int Start, int Length)> Read(Guid id, string source)
    {
        if (cache.TryGetValue(id, out var known) && string.Equals(known.Source, source, StringComparison.Ordinal))
        {
            return known.Links;
        }

        var links = LarikMarkdown.Parse(source).Descendants<LinkInline>()
            .Where(link => !link.IsImage && link.Url?.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) == true)
            .Select(link => (
                Parsed: Guid.TryParse(link.Url![Scheme.Length..].Split('#', '?')[0], out var target) ? target : Guid.Empty,
                Label: string.Concat(link.Descendants<LiteralInline>().Select(l => l.Content.ToString())),
                link.Span.Start,
                link.Span.Length))
            .ToList();
        cache[id] = (source, links);
        return links;
    }
}
