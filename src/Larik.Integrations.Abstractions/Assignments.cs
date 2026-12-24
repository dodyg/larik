using Larik.Contracts;

namespace Larik.Integrations.Abstractions;

/// <summary>A brief as a desk describes it. Its metadata is data and grants nothing.</summary>
public sealed record ExternalBrief(
    int SchemaVersion, string ExternalId, long Version, string Title, string Brief, DateTimeOffset? Due,
    IReadOnlyDictionary<string, string> Metadata);

/// <summary>Everything that may leave: which work, and where it stands.</summary>
public sealed record StatusReport(Guid OperationId, string ExternalId, AssignmentStatus Status);

public interface IAssignmentProvider
{
    /// <summary>The identity of one connection. Two desks never share it.</summary>
    string ConnectionId { get; }

    IReadOnlyList<ExternalBrief> Receive();
}

public interface IAssignmentStatusSink
{
    void Send(StatusReport report);
}

/// <summary>Work owned by the workspace, apart from any project.</summary>
public sealed record WorkAssignment(
    Guid Id, string Title, string Brief, string Assigner, IReadOnlyList<string> Assignees,
    DateTimeOffset? Due, AssignmentStatus Status, long Version, IReadOnlyList<Guid> ReviewRounds);

/// <summary>Which internal assignment an external identity is, unique per connection and kind.</summary>
public sealed record ExternalReference(
    string ConnectionId, string EntityKind, string ExternalId, Guid InternalId, long ExternalVersion,
    IReadOnlyDictionary<string, string> Metadata);

/// <summary>An assignment bound to one physical copy of a project.</summary>
public sealed record WorkLink(Guid AssignmentId, Guid ProjectId, Guid CopyId, Guid? DocumentId);

/// <summary>The local catalog of the implicit personal workspace.</summary>
public sealed record AssignmentCatalog(
    int SchemaVersion, IReadOnlyList<WorkAssignment> Assignments, IReadOnlyList<ExternalReference> References,
    IReadOnlyList<WorkLink> Links)
{
    public const int CurrentSchema = 1;

    public static AssignmentCatalog Empty { get; } = new(CurrentSchema, [], [], []);
}
