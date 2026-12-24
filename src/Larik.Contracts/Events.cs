using System.Text.Json.Serialization;

namespace Larik.Contracts;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ProjectCreated), "projectCreated")]
[JsonDerivedType(typeof(NodeCreated), "nodeCreated")]
[JsonDerivedType(typeof(BodyReplaced), "bodyReplaced")]
public abstract record ProjectEvent;

public sealed record ProjectCreated(string Name, Guid ManuscriptId, Guid ResearchId, Guid TrashId) : ProjectEvent;

public sealed record NodeCreated(Guid NodeId, Guid ParentId, int Position, string NodeKind, string Title) : ProjectEvent;

/// <summary>The whole Markdown source of a document. D05 adds range replacements.</summary>
/// <remarks>Version 1 events carry no revision.</remarks>
public sealed record BodyReplaced(Guid NodeId, string Source, Guid RevisionId = default) : ProjectEvent;

/// <summary>One accepted batch. <see cref="Sequence"/> is the project version after applying it.</summary>
/// <remarks>
/// <see cref="ReplicaSequence"/> counts the batches of one replica. <see cref="BaseRevisionIds"/> holds the
/// revision each body change was made against, in event order, empty for a first body. Version 1
/// batches have neither.
/// </remarks>
public sealed record EventBatch(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long BaseVersion,
    long Sequence,
    IReadOnlyList<ProjectEvent> Events,
    long ReplicaSequence = 0,
    IReadOnlyList<Guid>? BaseRevisionIds = null);
