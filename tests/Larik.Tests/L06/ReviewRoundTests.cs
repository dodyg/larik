using Larik.Application;
using Larik.Contracts;
using Microsoft.Extensions.Time.Testing;

namespace Larik.Tests.L06;

public sealed class ReviewRoundTests
{
    private readonly Guid writer = Guid.NewGuid();
    private readonly Guid anna = Guid.NewGuid();
    private readonly Guid ben = Guid.NewGuid();
    private readonly Guid scene = Guid.NewGuid();
    private readonly Guid unrelated = Guid.NewGuid();
    private readonly FakeTimeProvider time = new();
    private readonly Dictionary<Guid, string> texts = [];

    private ReviewRounds Rounds()
    {
        texts[scene] = "Draft.";
        texts[unrelated] = "Other.";
        return new(time, id => texts.GetValueOrDefault(id));
    }

    [Test]
    public async Task REV_09_two_distinct_approvals_are_needed_and_editing_outdates_them()
    {
        var rounds = Rounds();
        var id = rounds.Request(Guid.NewGuid(), writer, "Chapter", [scene], [anna, ben], 2).Id;
        var operation = Guid.NewGuid();

        rounds.Decide(id, operation, anna, ReviewDecision.Approve);
        rounds.Decide(id, operation, anna, ReviewDecision.Approve);
        rounds.Decide(id, Guid.NewGuid(), anna, ReviewDecision.Approve);
        await Assert.That(rounds.Status(id)).IsEqualTo(ReviewStatus.Open);
        rounds.Decide(id, Guid.NewGuid(), ben, ReviewDecision.RequestChanges, "Fix the date");
        await Assert.That(rounds.Status(id)).IsEqualTo(ReviewStatus.ChangesRequested);
        rounds.Decide(id, Guid.NewGuid(), ben, ReviewDecision.Approve);
        await Assert.That(rounds.Status(id)).IsEqualTo(ReviewStatus.Approved);
        await Assert.That(rounds.Decide(id, Guid.NewGuid(), writer, ReviewDecision.Approve)).IsFalse();

        texts[unrelated] = "Changed elsewhere.";
        await Assert.That(rounds.Status(id)).IsEqualTo(ReviewStatus.Approved);
        texts[scene] = "Draft, revised.";
        await Assert.That(rounds.Status(id)).IsEqualTo(ReviewStatus.Outdated);
        await Assert.That(rounds[id].Decisions.Count).IsEqualTo(4);
        await Assert.That(rounds.Decide(id, Guid.NewGuid(), anna, ReviewDecision.Approve)).IsFalse();

        var next = rounds.FollowUp(id, Guid.NewGuid());
        await Assert.That((next.Predecessor, next.Decisions.Count, rounds.Status(next.Id))).IsEqualTo((id, 0, ReviewStatus.Open));
        rounds.Cancel(next.Id);
        await Assert.That(rounds.Status(next.Id)).IsEqualTo(ReviewStatus.Cancelled);
    }

    [Test]
    public async Task REV_10_notices_are_sent_once_and_stop_when_access_ends()
    {
        var rounds = Rounds();
        var id = rounds.Request(Guid.NewGuid(), writer, "Chapter", [scene], [anna, ben], 1, time.GetUtcNow().AddDays(3)).Id;
        var reply = Guid.NewGuid();
        rounds.Reply(reply, id, anna);
        rounds.Reply(reply, id, anna);
        rounds.Mention(Guid.NewGuid(), id, ben);
        rounds.Refresh();
        await Assert.That(rounds.Notices(ben).Select(n => n.Kind))
            .IsEquivalentTo(new[] { NoticeKind.Assigned, NoticeKind.Replied, NoticeKind.Mentioned });

        time.Advance(TimeSpan.FromDays(2));
        rounds.Refresh();
        rounds.Refresh();
        await Assert.That(rounds.Notices(ben).Count(n => n.Kind == NoticeKind.DueSoon)).IsEqualTo(1);
        time.Advance(TimeSpan.FromDays(2));
        rounds.Refresh();
        await Assert.That(rounds.Overdue().Single().Id).IsEqualTo(id);
        await Assert.That(rounds.Notices(anna).Count(n => n.Kind == NoticeKind.Overdue)).IsEqualTo(1);

        rounds.Decide(id, Guid.NewGuid(), anna, ReviewDecision.Approve);
        await Assert.That(rounds.Notices(writer).Count(n => n.Kind == NoticeKind.Decided)).IsEqualTo(1);
        rounds.Revoke(ben);
        texts[scene] = "Changed.";
        rounds.Refresh();
        rounds.Mention(Guid.NewGuid(), id, ben);
        await Assert.That(rounds.Notices(ben)).IsEmpty();
        await Assert.That(rounds.Notices(anna).Count(n => n.Kind == NoticeKind.Outdated)).IsEqualTo(1);
    }
}
