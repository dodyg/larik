using System.Security.Cryptography;
using System.Text;
using Larik.Contracts;

namespace Larik.Application;

/// <summary>One reviewed item with the digest of what was reviewed.</summary>
public sealed record ReviewedItem(Guid ItemId, string Digest);

/// <param name="Predecessor">The round this one follows, or empty.</param>
public sealed record Round(
    Guid Id, Guid Predecessor, Guid RequesterId, string Title, IReadOnlyList<ReviewedItem> Scope,
    IReadOnlyList<Guid> Reviewers, int RequiredApprovals, DateTimeOffset? Due, bool Cancelled,
    IReadOnlyList<DecisionRecord> Decisions, ReviewChecklist? Checklist = null);

/// <summary>Everything the rounds of one project know, to be kept between openings.</summary>
public sealed record RoundBook(IReadOnlyList<Round> Rounds, IReadOnlyList<Notice> Notices, IReadOnlyList<Guid> Revoked);

/// <summary>
/// Review rounds, their decisions and the in-app notices they cause. Approval is advisory: nothing here
/// stops an export.
/// </summary>
public sealed class ReviewRounds
{
    private readonly TimeProvider time;
    private readonly Func<Guid, string?> currentText;
    private static readonly TimeSpan Soon = TimeSpan.FromDays(2);

    private readonly Dictionary<Guid, Round> rounds = [];
    private readonly Dictionary<(Guid Event, Guid Recipient, NoticeKind Kind), Notice> notices = [];
    private readonly HashSet<Guid> revoked = [];

    public ReviewRounds(TimeProvider time, Func<Guid, string?> currentText, RoundBook? kept = null)
    {
        (this.time, this.currentText) = (time, currentText);
        foreach (var round in kept?.Rounds ?? [])
        {
            rounds.Add(round.Id, round);
        }

        foreach (var notice in kept?.Notices ?? [])
        {
            notices[(notice.EventId, notice.RecipientId, notice.Kind)] = notice;
        }

        revoked.UnionWith(kept?.Revoked ?? []);
    }

    public RoundBook Book => new([.. rounds.Values], [.. notices.Values], [.. revoked]);

    /// <summary>In the order they were asked for.</summary>
    public IReadOnlyList<Round> All => [.. rounds.Values];

    public Round this[Guid id] => rounds[id];

    public static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Freezes the named items as they are now.</summary>
    public Round Request(
        Guid id, Guid requester, string title, IReadOnlyList<Guid> items, IReadOnlyList<Guid> reviewers,
        int requiredApprovals, DateTimeOffset? due = null, ReviewChecklist? checklist = null, Guid predecessor = default)
    {
        var distinct = reviewers.Distinct().Where(r => !revoked.Contains(r)).ToList();
        if (requiredApprovals < 1 || requiredApprovals > distinct.Count || items.Count == 0)
        {
            throw new ArgumentException("A round needs items and enough reviewers for its approvals.");
        }

        var scope = items.Select(item => new ReviewedItem(item, Digest(currentText(item)
            ?? throw new ArgumentException("An item of the round does not exist.", nameof(items))))).ToList();
        var round = new Round(id, predecessor, requester, title, scope, distinct, requiredApprovals, due, false, [], checklist);
        rounds.Add(id, round);
        foreach (var reviewer in distinct)
        {
            Notify(id, reviewer, id, NoticeKind.Assigned);
        }

        return round;
    }

    /// <summary>A new round after changes. Earlier decisions stay with the earlier round.</summary>
    public Round FollowUp(Guid previous, Guid id, DateTimeOffset? due = null)
    {
        var before = rounds[previous];
        return Request(id, before.RequesterId, before.Title, [.. before.Scope.Select(s => s.ItemId)], before.Reviewers,
            before.RequiredApprovals, due, before.Checklist, previous);
    }

    /// <summary>False when the person may not decide in this round. A repeated delivery counts once.</summary>
    public bool Decide(Guid roundId, Guid operationId, Guid reviewer, ReviewDecision decision, string reason = "")
    {
        var round = rounds[roundId];
        if (round.Decisions.Any(d => d.OperationId == operationId))
        {
            return true;
        }

        if (round.Cancelled || revoked.Contains(reviewer) || !round.Reviewers.Contains(reviewer)
            || Status(roundId) == ReviewStatus.Outdated)
        {
            return false;
        }

        rounds[roundId] = round with
        {
            Decisions = [.. round.Decisions, new(operationId, reviewer, decision, reason, time.GetUtcNow())],
        };
        Notify(operationId, round.RequesterId, roundId, NoticeKind.Decided);
        return true;
    }

    /// <summary>Ticks or unticks a check of the round's own checklist.</summary>
    public bool Check(Guid roundId, int index, bool done, Guid actor) =>
        Change(roundId, checklist => Core.Templates.Check(checklist, index, done, actor));

    /// <summary>Moves the round to its next editorial stage once every check is ticked.</summary>
    public bool Advance(Guid roundId) => Change(roundId, Core.Templates.Advance);

    private bool Change(Guid roundId, Func<ReviewChecklist, ReviewChecklist?> change)
    {
        if (rounds[roundId] is not { Cancelled: false, Checklist: { } checklist } round || change(checklist) is not { } next)
        {
            return false;
        }

        rounds[roundId] = round with { Checklist = next };
        return true;
    }

    public void Cancel(Guid roundId) => rounds[roundId] = rounds[roundId] with { Cancelled = true };

    /// <summary>Ends a person's access: they decide nothing more and receive nothing more.</summary>
    public void Revoke(Guid userId)
    {
        revoked.Add(userId);
        foreach (var key in notices.Keys.Where(k => k.Recipient == userId).ToList())
        {
            notices.Remove(key);
        }
    }

    public ReviewStatus Status(Guid roundId)
    {
        var round = rounds[roundId];
        if (round.Cancelled)
        {
            return ReviewStatus.Cancelled;
        }

        if (round.Scope.Any(s => currentText(s.ItemId) is not { } text || Digest(text) != s.Digest))
        {
            return ReviewStatus.Outdated;
        }

        // A reviewer's newest decision is the one that stands.
        var standing = round.Decisions.Where(d => !revoked.Contains(d.ReviewerId))
            .GroupBy(d => d.ReviewerId).Select(g => g.Last().Decision).ToList();
        return standing.Contains(ReviewDecision.RequestChanges) ? ReviewStatus.ChangesRequested
            : standing.Count(d => d == ReviewDecision.Approve) >= round.RequiredApprovals ? ReviewStatus.Approved
            : ReviewStatus.Open;
    }

    public void Mention(Guid eventId, Guid roundId, Guid userId) => Notify(eventId, userId, roundId, NoticeKind.Mentioned);

    public void Reply(Guid eventId, Guid roundId, Guid author)
    {
        var round = rounds[roundId];
        foreach (var person in round.Reviewers.Append(round.RequesterId).Where(p => p != author).Distinct())
        {
            Notify(eventId, person, roundId, NoticeKind.Replied);
        }
    }

    /// <summary>Adds what time and changes have made true. Calling it again adds nothing twice.</summary>
    public void Refresh()
    {
        var now = time.GetUtcNow();
        foreach (var round in rounds.Values.Where(r => !r.Cancelled).ToList())
        {
            var status = Status(round.Id);
            if (status == ReviewStatus.Outdated)
            {
                foreach (var person in round.Reviewers.Append(round.RequesterId).Distinct())
                {
                    Notify(round.Id, person, round.Id, NoticeKind.Outdated);
                }
            }

            if (round.Due is not { } due || status == ReviewStatus.Approved)
            {
                continue;
            }

            var waiting = round.Reviewers.Where(r => round.Decisions.All(d => d.ReviewerId != r));
            var kind = now > due ? NoticeKind.Overdue : due - now <= Soon ? NoticeKind.DueSoon : (NoticeKind?)null;
            if (kind is { } found)
            {
                foreach (var person in waiting)
                {
                    Notify(round.Id, person, round.Id, found);
                }
            }
        }
    }

    public IReadOnlyList<Round> Overdue() =>
    [
        .. rounds.Values.Where(r => r.Due is { } due && time.GetUtcNow() > due
            && Status(r.Id) is not (ReviewStatus.Approved or ReviewStatus.Cancelled)),
    ];

    public IReadOnlyList<Notice> Notices(Guid userId) =>
        [.. notices.Values.Where(n => n.RecipientId == userId).OrderBy(n => n.At)];

    private void Notify(Guid eventId, Guid recipient, Guid roundId, NoticeKind kind)
    {
        if (!revoked.Contains(recipient))
        {
            notices.TryAdd((eventId, recipient, kind), new(eventId, recipient, roundId, kind, time.GetUtcNow()));
        }
    }
}
