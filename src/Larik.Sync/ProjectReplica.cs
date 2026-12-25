using System.Text.Json;
using System.Text.Json.Nodes;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Protocol;

namespace Larik.Sync;

/// <summary>Where the project keeps the bytes of its images.</summary>
/// <param name="Read">The original with this digest, or null.</param>
/// <param name="Store">Keeps bytes under their digest before they are catalogued.</param>
public sealed record ReplicaAssets(Func<AssetRecord, byte[]?> Read, Action<byte[], AssetRecord> Store);

/// <summary>
/// A desktop project as a replica: the manuscript, research and images outside Trash. Comments, history
/// and device settings are not part of what is shared.
/// </summary>
public sealed class ProjectReplica(
    ProjectSession session, Guid actorId, Guid replicaId, TimeProvider time, ReplicaAssets assets) : ILocalReplica
{
    private readonly Dictionary<string, byte[]> arrived = new(StringComparer.Ordinal);

    public IReadOnlyList<LocalItem> Read()
    {
        var state = session.State;
        var research = Engine.Research(state);
        var inside = new Dictionary<Guid, bool> { [state.RootId] = false, [research] = true };
        var items = new List<LocalItem>();
        foreach (var node in Engine.Snapshot(state).Nodes)
        {
            if (!inside.TryGetValue(node.ParentId, out var note))
            {
                continue;
            }

            inside[node.NodeId] = note;
            var details = node.Details ?? NodeDetails.None;
            var extra = new JsonObject
            {
                ["research"] = note,
                ["synopsis"] = details.Synopsis,
                ["status"] = details.Status,
                ["target"] = details.Target,
                ["excluded"] = details.Excluded,
            };
            items.Add(new(node.NodeId, node.ParentId, node.Kind, node.Title,
                node.Kind == NodeKinds.Document ? Engine.Source(state, node.NodeId) : "", null, extra.ToJsonString()));
        }

        items.AddRange(Engine.Assets(state).OrderBy(a => a.AssetId).Select(a => new LocalItem(
            a.AssetId, Guid.Empty, SyncKinds.Asset, a.FileName, "", a.Digest,
            JsonSerializer.Serialize(a, LarikAssetJson.Default.AssetRecord))));
        return items;
    }

    public void Apply(IReadOnlyList<LocalItem> items)
    {
        var current = Read().ToDictionary(i => i.Id);
        var wanted = items.ToDictionary(i => i.Id);
        foreach (var item in items.Where(i => i.Kind == SyncKinds.Asset && !current.ContainsKey(i.Id)))
        {
            var record = JsonSerializer.Deserialize(item.Extra!, LarikAssetJson.Default.AssetRecord)!;
            if (arrived.TryGetValue(record.Digest, out var bytes))
            {
                assets.Store(bytes, record);
            }

            Check(session.Execute(new AddAssetCommand(
                ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, actorId, replicaId, time.GetUtcNow(),
                session.State.Version, record)));
        }

        var changes = new List<ProjectChange>();
        var nodes = items.Where(i => i.Kind is NodeKinds.Folder or NodeKinds.Document).ToList();
        foreach (var item in nodes)
        {
            if (!current.TryGetValue(item.Id, out var old))
            {
                changes.Add(new AddItemChange(item.Id, item.ParentId, item.Kind, item.Title));
                if (item.Markdown.Length > 0)
                {
                    changes.Add(new ReplaceTextChange(item.Id, item.Markdown));
                }

                continue;
            }

            if (old.Title != item.Title)
            {
                changes.Add(new RenameItemChange(item.Id, item.Title));
            }

            if (old.Markdown != item.Markdown && item.Kind == NodeKinds.Document)
            {
                changes.Add(new ReplaceTextChange(item.Id, item.Markdown));
            }
        }

        // Moves come after what they may need, one folder at a time and in order.
        foreach (var siblings in nodes.GroupBy(i => i.ParentId))
        {
            var target = siblings.Select(i => i.Id).ToList();
            var now = current.Values.Where(i => i.ParentId == siblings.Key && i.Kind != SyncKinds.Asset).Select(i => i.Id).ToList();
            if (target.SequenceEqual(now))
            {
                continue;
            }

            for (var at = 0; at < target.Count; at++)
            {
                if (at >= now.Count || now[at] != target[at])
                {
                    changes.Add(new MoveItemChange(target[at], siblings.Key, at));
                    now.Remove(target[at]);
                    now.Insert(at, target[at]);
                }
            }
        }

        // Removals last, so that what was moved out of a removed folder is already out.
        var removed = current.Values.Where(i => i.Kind != SyncKinds.Asset && !wanted.ContainsKey(i.Id)).ToList();
        var gone = removed.Select(i => i.Id).ToHashSet();
        changes.AddRange(removed.Where(i => !gone.Contains(i.ParentId)).Select(i => new TrashItemChange(i.Id)));
        if (changes.Count > 0)
        {
            Check(session.BetweenSaves(() => session.Execute(new ApplyChangesCommand(
                ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, actorId, replicaId, time.GetUtcNow(),
                session.State.Version, "Synchronize", changes, ConfirmedForPublication: true))));
        }

        foreach (var item in nodes.Where(i => i.Extra is not null))
        {
            var json = JsonNode.Parse(item.Extra!)!.AsObject();
            var details = new NodeDetails(
                (string?)json["synopsis"] ?? "", (string?)json["status"] ?? "", (int?)json["target"] ?? 0,
                (bool?)json["excluded"] ?? false);
            var node = Engine.Snapshot(session.State).Nodes.First(n => n.NodeId == item.Id);
            if ((node.Details ?? NodeDetails.None) != details)
            {
                Check(session.Execute(new SetDetailsCommand(
                    ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, actorId, replicaId, time.GetUtcNow(),
                    session.State.Version, item.Id, details)));
            }
        }
    }

    private static void Check(Rejection rejection)
    {
        if (rejection != Rejection.None)
        {
            throw new InvalidOperationException($"A synchronized change was refused: {rejection}.");
        }
    }

    public byte[]? Asset(string digest) =>
        arrived.GetValueOrDefault(digest)
        ?? (Engine.Assets(session.State).FirstOrDefault(a => a.Digest == digest) is { } record ? assets.Read(record) : null);

    public void StoreAsset(string digest, byte[] bytes) => arrived[digest] = bytes;
}

[System.Text.Json.Serialization.JsonSerializable(typeof(AssetRecord))]
internal sealed partial class LarikAssetJson : System.Text.Json.Serialization.JsonSerializerContext;
