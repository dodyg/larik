using System.Text.Json.Serialization;

namespace Larik.Contracts;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(NodeCreated), "nodeCreated")]
[JsonDerivedType(typeof(BodyReplaced), "bodyReplaced")]
public abstract record ProjectEvent;

public sealed record NodeCreated(Guid NodeId, Guid ParentId, int Position, string NodeKind, string Title) : ProjectEvent;

/// <summary>The whole Markdown source of a document. D05 adds range replacements.</summary>
public sealed record BodyReplaced(Guid NodeId, string Source) : ProjectEvent;

/// <summary>One accepted batch. <see cref="Sequence"/> is the project version after applying it.</summary>
public sealed record EventBatch(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long BaseVersion,
    long Sequence,
    IReadOnlyList<ProjectEvent> Events);
