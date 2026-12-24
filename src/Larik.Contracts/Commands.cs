namespace Larik.Contracts;

public static class ContractVersion
{
    /// <summary>Version 2 added replica sequence, base revisions and system roots. Version 1 still replays.</summary>
    public const int Current = 2;
}

public static class NodeKinds
{
    public const string Folder = "folder";
    public const string Document = "document";
}

/// <summary>
/// What the host has established the actor may do. It is passed beside a command and never read from
/// commands, events or imported data.
/// </summary>
public enum ActorRole
{
    None = 0,
    Reader,
    Commenter,
    Reviewer,
    Editor,
    Owner,
}

/// <summary>Creates the project and its three system roots. The caller supplies every identity.</summary>
public sealed record CreateProjectCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    string Name,
    Guid ManuscriptId,
    Guid ResearchId,
    Guid TrashId);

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
    string Source,
    Guid RevisionId,
    Guid BaseRevisionId);
