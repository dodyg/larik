namespace Larik.Contracts;

public sealed record NodeSnapshot(Guid NodeId, Guid ParentId, int Position, string Kind, string Title);

/// <summary>Canonical view of shared state: nodes in depth-first sibling order.</summary>
public sealed record ProjectSnapshot(
    int SchemaVersion,
    Guid ProjectId,
    Guid RootId,
    long Version,
    IReadOnlyList<NodeSnapshot> Nodes);
