namespace Larik.Contracts;

public static class ContractVersion
{
    public const int Current = 1;
}

public static class NodeKinds
{
    public const string Folder = "folder";
    public const string Document = "document";
}

/// <summary>Creates a binder node. The caller supplies every identity and the time.</summary>
public sealed record CreateNodeCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId,
    Guid ParentId,
    string Kind,
    string Title);

/// <summary>Replaces the Markdown source of a document with exactly these characters.</summary>
public sealed record ReplaceBodyCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId,
    string Source);
