using System.Text.Json.Serialization;

namespace Larik.Contracts;

public sealed record CheckpointTrash(Guid NodeId, Guid FormerParentId, int FormerPosition, DateTimeOffset DeletedAt);

public sealed record CheckpointNode(Guid NodeId, Guid ParentId, int Position, string Kind, string Title);

public sealed record CheckpointOperation(Guid OperationId, string Sha256);

public sealed record CheckpointReplica(Guid ReplicaId, long Sequence);

public sealed record CheckpointBody(Guid NodeId, string Source);

public sealed record CheckpointRevision(Guid NodeId, Guid RevisionId);

/// <summary>
/// The complete shared state after the batch with sequence <see cref="Version"/>. Lists are in a fixed
/// order, so equal states serialize to equal bytes. <see cref="SchemaVersion"/> is that of the newest
/// batch applied.
/// </summary>
public sealed record CheckpointState(
    int SchemaVersion,
    Guid ProjectId,
    Guid RootId,
    IReadOnlyList<Guid> Roots,
    Guid TrashId,
    string Name,
    long Version,
    IReadOnlyList<CheckpointNode> Nodes,
    IReadOnlyList<CheckpointOperation> Operations,
    IReadOnlyList<CheckpointReplica> Replicas,
    IReadOnlyList<CheckpointBody> Bodies,
    IReadOnlyList<CheckpointRevision> Revisions,
    IReadOnlyList<Guid> UsedRevisions,
    // Absent when nothing is in Trash, so that earlier checkpoints keep their digests.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CheckpointTrash>? Trashed = null);
