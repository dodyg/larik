using Larik.Contracts;
using Larik.Core;
using ThreadPriority = Larik.Contracts.ThreadPriority;

namespace Larik.Application;

/// <summary>What to show. Null means any.</summary>
public sealed record ReviewFilter(Guid? AssignedTo = null, Guid? RequestedBy = null, bool? Resolved = null, SuggestionState? Suggestion = null, bool? Responded = null);

/// <param name="RevisionId">The revision the thread was made on, to open it as it was then.</param>
public sealed record ReviewRow(
    Guid ThreadId, Guid DocumentId, Guid RevisionId, string Excerpt, ThreadPriority Priority, bool Resolved, int Replies,
    bool Responded);

/// <param name="Unresolved">Open threads among those the person filters match.</param>
public sealed record ReviewSummary(IReadOnlyList<ReviewRow> Rows, int Unresolved);

public static class ReviewDashboard
{
    public static ReviewSummary Read(ProjectState state, ReviewFilter filter)
    {
        var mine = Engine.Threads(state)
            .Where(t => filter.AssignedTo is not { } who || t.AssigneeId == who)
            .Where(t => filter.RequestedBy is not { } asker || t.Comments[0].AuthorId == asker)
            .ToList();
        static bool Answered(ReviewThread t) => t.Comments.Any(c => c.AuthorId != t.Comments[0].AuthorId);

        var rows = mine
            .Where(t => filter.Responded is not { } answered || Answered(t) == answered)
            .Where(t => filter.Resolved is not { } done || t.Resolved == done)
            .Where(t => filter.Suggestion is not { } wanted || t.Suggestion?.State == wanted)
            .OrderBy(t => t.Priority == ThreadPriority.High ? 0 : t.Priority == ThreadPriority.Normal ? 1 : 2)
            .ThenBy(t => t.Comments[0].At)
            .Select(t => new ReviewRow(
                t.ThreadId, t.DocumentId, t.OriginalRevisionId, t.Excerpt, t.Priority, t.Resolved, t.Comments.Count - 1,
                Answered(t)))
            .ToList();
        return new(rows, mine.Count(t => !t.Resolved));
    }
}
