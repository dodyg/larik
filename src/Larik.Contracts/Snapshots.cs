namespace Larik.Contracts;

public sealed record NodeSnapshot(Guid NodeId, Guid ParentId, int Position, string Kind, string Title);

/// <summary>Canonical view of shared state: nodes in depth-first sibling order.</summary>
public sealed record ProjectSnapshot(
    int SchemaVersion,
    Guid ProjectId,
    Guid RootId,
    long Version,
    IReadOnlyList<NodeSnapshot> Nodes);

/// <summary>A structural action that undo or redo can name.</summary>
public sealed record ProjectAction(Guid ActionId, string Name, Guid NodeId);

/// <summary>
/// What an action left, or what undoing it left, beside what is there now, for when they differ.
/// <see cref="Reason"/> is None when the action can still be applied.
/// </summary>
public sealed record ActionComparison(
    Guid ActionId,
    string Name,
    Guid NodeId,
    string ExpectedTitle,
    string CurrentTitle,
    Guid ExpectedParentId,
    Guid CurrentParentId,
    Rejection Reason);
