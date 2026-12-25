using Larik.Integrations.Desk;

namespace Larik.Tests.L08;

public sealed class DeskTests
{
    private const string Me = "me";

    internal sealed class Desk(string id) : IDeskProvider
    {
        public string ConnectionId => id;

        public Guid WorkspaceId { get; } = Guid.NewGuid();

        public HashSet<string> Members { get; } = [Me];

        public List<Commission> Commissions { get; } = [];

        public List<DeskAction> Received { get; } = [];

        public bool Down { get; set; }

        public bool HasAccess(string userId) => Members.Contains(userId);

        public IReadOnlyList<Commission> Assigned(string userId) =>
            Down ? throw new IOException() : HasAccess(userId) ? [.. Commissions] : throw new UnauthorizedAccessException();

        public void Send(string userId, DeskAction action) => Received.Add(action);
    }

    private static readonly WorkflowMapping Mapping = new(new Dictionary<string, CommissionStatus>
    {
        ["new"] = CommissionStatus.Assigned,
        ["taken"] = CommissionStatus.Accepted,
        ["writing"] = CommissionStatus.InProgress,
        ["killed"] = CommissionStatus.Cancelled,
    });

    private static Commission Brief(string id, DateTimeOffset due, long version = 1, string state = "new") => new(
        id, version, "feature", "Title " + id, "Write about " + id, 2, due, 1500, ["interview"], ["photo"], state);

    private static (DeskInbox Inbox, Desk First, Desk Second) Two()
    {
        var inbox = new DeskInbox(Me, Guid.NewGuid);
        var first = new Desk("daily");
        var second = new Desk("weekly");
        first.Commissions.Add(Brief("a", DateTimeOffset.UnixEpoch.AddDays(2)));
        second.Commissions.Add(Brief("a", DateTimeOffset.UnixEpoch.AddDays(1)));
        inbox.Connect(first, Mapping);
        inbox.Connect(second, Mapping);
        inbox.Synchronize();
        return (inbox, first, second);
    }

    [Test]
    public async Task ASN_04_the_inbox_shows_two_desks_and_nothing_of_one_without_access()
    {
        var (inbox, first, second) = Two();
        await Assert.That(inbox.Items().Count).IsEqualTo(2);
        await Assert.That(inbox.Items(new(WorkspaceId: first.WorkspaceId)).Single().ConnectionId).IsEqualTo("daily");
        await Assert.That(inbox.Items(new(DueBefore: DateTimeOffset.UnixEpoch.AddDays(1))).Single().ConnectionId).IsEqualTo("weekly");

        second.Members.Remove(Me);
        await Assert.That(inbox.Items().Single().ConnectionId).IsEqualTo("daily");
        await Assert.That(inbox.Items(new(WorkspaceId: second.WorkspaceId))).IsEmpty();
    }

    [Test]
    public async Task ASN_05_accepting_keeps_the_brief_and_a_retry_makes_one_project()
    {
        var (inbox, first, _) = Two();
        var item = inbox.Items(new(ConnectionId: "daily")).Single();
        await Assert.That(() => inbox.CreateFrom(item.Id, "feature", (_, _, _) => { })).Throws<InvalidOperationException>();
        await Assert.That(inbox.Accept(item.Id)).IsTrue();
        await Assert.That(inbox.Decline(item.Id)).IsFalse();

        var created = new Dictionary<Guid, Commission>();
        var fail = true;
        void Create(Guid id, string template, Commission brief)
        {
            created.TryAdd(id, brief);
            if (fail)
            {
                fail = false;
                throw new IOException("disk");
            }
        }

        await Assert.That(() => inbox.CreateFrom(item.Id, "feature", Create)).Throws<IOException>();
        var project = inbox.CreateFrom(item.Id, "feature", Create);
        await Assert.That(created.Keys.Single()).IsEqualTo(project);
        var kept = created[project];
        await Assert.That((kept.TargetWords, kept.Priority, kept.RequiredSources[0], kept.RequiredAssets[0]))
            .IsEqualTo((1500, 2, "interview", "photo"));
        await Assert.That(inbox.Link(item.Id, project)).IsTrue();
        await Assert.That(inbox.Link(item.Id, Guid.NewGuid())).IsFalse();
        inbox.Synchronize();
        await Assert.That(first.Received.Single().State).IsEqualTo("taken");
    }

    [Test]
    public async Task ASN_06_changes_made_apart_are_flagged_and_a_cancellation_keeps_the_draft()
    {
        var (inbox, first, _) = Two();
        var item = inbox.Items(new(ConnectionId: "daily")).Single();
        inbox.Accept(item.Id);
        var draft = inbox.CreateFrom(item.Id, "feature", (_, _, _) => { });
        inbox.Synchronize();
        first.Down = true;
        inbox.Start(item.Id);
        await Assert.That(inbox.Synchronize()).IsEquivalentTo(new[] { "daily" });

        first.Commissions[0] = Brief("a", DateTimeOffset.UnixEpoch.AddDays(9), 2, "killed");
        first.Down = false;
        inbox.Synchronize();

        var after = inbox.Items(new(ConnectionId: "daily")).Single();
        await Assert.That((after.Status, after.ProjectId)).IsEqualTo((CommissionStatus.Cancelled, draft));
        await Assert.That(after.Flags.Count).IsEqualTo(2);
        await Assert.That(first.Received.Select(a => a.State)).IsEquivalentTo(new[] { "taken" });
        first.Commissions[0] = first.Commissions[0] with { Version = 3, State = "mystery" };
        inbox.Synchronize();
        await Assert.That(inbox.Items(new(ConnectionId: "daily")).Single().Flags[^1]).Contains("no meaning");
    }
}
