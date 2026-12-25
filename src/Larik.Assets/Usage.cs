using System.Text;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Markdown;
using Larik.Storage;

namespace Larik.Assets;

public enum UseArea
{
    Manuscript,
    Research,
    Trash,

    /// <summary>A named draft, which restoring would bring back.</summary>
    Snapshot,

    /// <summary>Typed and not yet saved.</summary>
    Unsaved,
}

/// <summary>One place a text shows an image.</summary>
public sealed record AssetUse(Guid DocumentId, UseArea Area, Placement Placement);

/// <param name="Remembered">An earlier revision held it, so an older draft may need it.</param>
/// <param name="Missing">The original is not there or does not match its digest.</param>
public sealed record AssetUsage(AssetRecord Asset, IReadOnlyList<AssetUse> Uses, bool Remembered, bool Missing)
{
    public bool UnusedInManuscript => !Uses.Any(use => use.Area == UseArea.Manuscript);

    public bool Unreferenced => Uses.Count == 0 && !Remembered;
}

/// <param name="Unresolved">References to assets that the catalog does not have.</param>
public sealed record UsageReport(IReadOnlyList<AssetUsage> Assets, IReadOnlyList<AssetUse> Unresolved)
{
    public AssetUsage Of(Guid assetId) => Assets.Single(usage => usage.Asset.AssetId == assetId);
}

/// <summary>
/// Where images are used, read with the parser that publishing uses. Removal is refused while anything
/// can still need the image.
/// </summary>
public static class Usage
{
    /// <summary>Where library images are shown, without a look at their files.</summary>
    /// <param name="unsaved">The text of open buffers, which may be ahead of what is saved.</param>
    public static IReadOnlyList<AssetUse> Uses(ProjectState state, IReadOnlyDictionary<Guid, string>? unsaved = null) =>
        Uses(Texts(state, unsaved));

    private static List<AssetUse> Uses(List<(Guid NodeId, string Source, UseArea Area)> texts) =>
    [
        .. texts.SelectMany(text => Placements.Find(text.Source)
            .Where(p => p.Url.StartsWith(Placement.Scheme, StringComparison.OrdinalIgnoreCase))
            .Select(p => new AssetUse(text.NodeId, text.Area, p))),
    ];

    private static List<(Guid NodeId, string Source, UseArea Area)> Texts(ProjectState state, IReadOnlyDictionary<Guid, string>? unsaved)
    {
        var snapshot = Engine.Snapshot(state);
        var areas = Areas(state, snapshot.Nodes);
        var texts = snapshot.Nodes.Where(n => n.Kind == NodeKinds.Document)
            .Select(n => (n.NodeId, Source: Engine.Source(state, n.NodeId), Area: areas[n.NodeId])).ToList();
        texts.AddRange(snapshot.Nodes.SelectMany(n => Engine.NamedRevisions(state, n.NodeId))
            .Select(draft => (NodeId: draft.NodeId, draft.Source, Area: UseArea.Snapshot)));
        texts.AddRange((unsaved ?? new Dictionary<Guid, string>())
            .Where(buffer => !texts.Any(t => t.NodeId == buffer.Key && t.Source == buffer.Value))
            .Select(buffer => (buffer.Key, buffer.Value, UseArea.Unsaved)));
        return texts;
    }

    /// <summary>The uses, and whether each original is there and whole, which reads every file.</summary>
    /// <param name="unsaved">The text of open buffers, which may be ahead of what is saved.</param>
    public static UsageReport Scan(Project project, ProjectState state, IReadOnlyDictionary<Guid, string>? unsaved = null)
    {
        var texts = Texts(state, unsaved);
        var uses = Uses(texts);
        var assets = Engine.Assets(state);
        var known = assets.Select(a => a.AssetId).ToHashSet();
        return new(
            [.. assets.Select(asset =>
            {
                var reference = Reference(asset.AssetId);
                var own = uses.Where(use => use.Placement.AssetId == asset.AssetId).ToList();
                // A reference that is not an image, or is in code, still stops removal.
                bool Mentioned() => texts.Any(t => t.Source.Contains(reference, StringComparison.OrdinalIgnoreCase));
                return new AssetUsage(
                    asset, own, project.Remembers(reference) || (own.Count == 0 && Mentioned()),
                    project.ReadOriginal(asset.Digest) is null);
            })],
            [.. uses.Where(use => use.Placement.AssetId is not { } id || !known.Contains(id))]);
    }

    /// <summary>
    /// Removes an asset that nothing can need. Safe to repeat with the same intent after an
    /// interruption. The problem says why nothing was removed.
    /// </summary>
    public static string? Remove(
        Project project, ProjectSession session, AssetIdentity identity, Guid intentId, AssetRecord asset,
        IReadOnlyDictionary<Guid, string>? unsaved = null)
    {
        var report = Scan(project, session.State, unsaved);
        if (report.Assets.FirstOrDefault(a => a.Asset.AssetId == asset.AssetId) is { } usage)
        {
            if (!usage.Unreferenced)
            {
                return usage.Uses.Count == 0
                    ? "An earlier draft uses this image."
                    : "A document, Research note or Trash item uses this image.";
            }

            var rejection = session.Execute(new RemoveAssetCommand(
                ContractVersion.Current, identity.NewId(), session.State.ProjectId, identity.ActorId, identity.ReplicaId,
                identity.Time.GetUtcNow(), session.State.Version, asset.AssetId));
            if (rejection != Rejection.None)
            {
                return $"The image was not removed: {rejection}.";
            }
        }

        if (!Engine.Assets(session.State).Any(a => a.Digest == asset.Digest))
        {
            project.RemoveOriginal(intentId, asset.Digest);
            project.Reclaim();
        }

        return null;
    }

    public static void Relink(Project project, AssetRecord asset, Guid intentId, byte[] bytes) =>
        project.RestoreOriginal(intentId, bytes, asset.Format, asset.Digest);

    public static string Reference(Guid assetId) => Placement.Scheme + assetId.ToString("N");

    /// <summary>
    /// The image and its optional caption as Markdown. It needs blank lines around it for the caption
    /// to belong to it.
    /// </summary>
    public static string Markdown(Guid assetId, string alt, string? caption = null)
    {
        var line = string.IsNullOrWhiteSpace(caption) ? "" : "\n: " + Escape(caption);
        return $"![{Escape(alt)}]({Reference(assetId)}){line}";
    }

    /// <summary>One line of plain text: nothing in it can close the brackets or start markup.</summary>
    private static string Escape(string text)
    {
        var escaped = new StringBuilder();
        foreach (var c in text.ReplaceLineEndings(" "))
        {
            if (c is '\\' or '[' or ']' or '*' or '_' or '`' or '<' or '>')
            {
                escaped.Append('\\');
            }

            escaped.Append(c);
        }

        return escaped.ToString();
    }

    private static Dictionary<Guid, UseArea> Areas(ProjectState state, IReadOnlyList<NodeSnapshot> nodes)
    {
        var parents = nodes.ToDictionary(n => n.NodeId, n => n.ParentId);
        var research = Engine.Research(state);
        return parents.Keys.ToDictionary(id => id, id =>
        {
            var at = id;
            while (parents.TryGetValue(at, out var parent) && parent != Guid.Empty)
            {
                at = parent;
            }

            return at == state.RootId ? UseArea.Manuscript : at == research ? UseArea.Research : UseArea.Trash;
        });
    }
}
