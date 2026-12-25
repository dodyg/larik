namespace Larik.Contracts;

/// <summary>A reusable review form. Each edit is a new version.</summary>
public sealed record ReviewTemplate(
    Guid TemplateId, int Version, string Name, IReadOnlyList<string> Stages, IReadOnlyList<string> Checks);

public sealed record ChecklistItem(string Text, bool Done, Guid DoneById);

/// <summary>What one review round took from a template.</summary>
/// <param name="Stage">The editorial stage the round is in, as an index of <see cref="Stages"/>.</param>
public sealed record ReviewChecklist(
    Guid TemplateId, int Version, string Name, IReadOnlyList<string> Stages, IReadOnlyList<ChecklistItem> Items, int Stage);

public enum ReviewDecision
{
    Approve,
    RequestChanges,
}

public enum ReviewStatus
{
    Open,
    Approved,
    ChangesRequested,
    /// <summary>The reviewed content changed after it was reviewed.</summary>
    Outdated,
    Cancelled,
}

/// <summary>One decision as it was made. It is never rewritten.</summary>
public sealed record DecisionRecord(Guid OperationId, Guid ReviewerId, ReviewDecision Decision, string Reason, DateTimeOffset At);

public enum NoticeKind
{
    Assigned,
    Mentioned,
    Replied,
    Decided,
    Outdated,
    DueSoon,
    Overdue,
}

/// <summary>An in-app notification. There is one per event, person and kind.</summary>
public sealed record Notice(Guid EventId, Guid RecipientId, Guid RoundId, NoticeKind Kind, DateTimeOffset At);
