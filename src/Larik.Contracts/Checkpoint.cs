using System.Text.Json.Serialization;

namespace Larik.Contracts;

/// <summary>One undoable or undone action. Title fields are set for a rename, the rest for a place.
/// A new item has only the place after it.</summary>
public sealed record CheckpointAction(
    Guid ActionId,
    string Name,
    Guid NodeId,
    Guid PreviousStamp,
    string? TitleBefore,
    string? TitleAfter,
    CheckpointSide? Before,
    CheckpointSide? After,
    bool Undone,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CheckpointJoin? Join = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NodeDetails? DetailsBefore = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NodeDetails? DetailsAfter = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CheckpointText? Text = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CheckpointAction>? Parts = null);

/// <summary>A change of text inside a group, with the digests of the text before and after it.</summary>
public sealed record CheckpointText(IReadOnlyList<TextReplacement> Replacements, string Before, string After);

public sealed record CheckpointJoin(
    Guid SecondId, bool JoinedAfter, int Offset, string Joined, string First, string Second);

public sealed record CheckpointSide(Guid ParentId, int Position, CheckpointTrash? Trashed);

public sealed record CheckpointTrash(Guid NodeId, Guid FormerParentId, int FormerPosition, DateTimeOffset DeletedAt);

public sealed record CheckpointNode(
    Guid NodeId,
    Guid ParentId,
    int Position,
    string Kind,
    string Title,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] Guid TitleStamp = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] Guid PlaceStamp = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NodeDetails? Details = null);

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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CheckpointTrash>? Trashed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CheckpointAction>? History = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ReviewThread>? Threads = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<AssetRecord>? Assets = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<AssetFolder>? AssetFolders = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<NamedRevision>? NamedRevisions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<BibliographySource>? Sources = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SpellingSettings? Spelling = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ModuleData>? ModuleData = null);
