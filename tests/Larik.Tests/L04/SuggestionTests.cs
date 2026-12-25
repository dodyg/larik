using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using ThreadPriority = Larik.Contracts.ThreadPriority;
using Larik.Tests.O01;

namespace Larik.Tests.L04;

public sealed class SuggestionTests
{
    private const string Text = "The tower is old. It stands.";

    private static readonly DateTimeOffset Time = new(2026, 12, 25, 0, 0, 0, TimeSpan.Zero);

    private sealed class Room : IDisposable
    {
        public Binder Binder { get; } = new();

        public Guid Scene { get; }

        public Room()
        {
            Scene = Binder.Add(Binder.Manuscript, "Scene");
            Binder.Write(Scene, Text);
        }

        public ProjectState State => Binder.Session.State;

        public (Guid Operation, Guid Actor, Guid Replica, Guid Project) Ids =>
            (Guid.NewGuid(), Binder.Actor, _replica, Binder.Project.ProjectId);

        private readonly Guid _replica = Guid.NewGuid();

        public Guid Suggest(string passage, string replacement)
        {
            var thread = Guid.NewGuid();
            var (op, actor, replica, project) = Ids;
            var rejection = Binder.Session.Execute(new SuggestCommand(
                ContractVersion.Current, op, project, actor, replica, Time, State.Version, thread, Guid.NewGuid(),
                Guid.NewGuid(), Scene, Binder.Text(Scene).IndexOf(passage, StringComparison.Ordinal), passage.Length,
                replacement, "Consider this"));
            return rejection == Rejection.None ? thread : throw new InvalidOperationException($"{rejection}");
        }

        public DecideSuggestionCommand Decision(Guid thread, SuggestionState state, string? edited = null)
        {
            var found = Binder.Thread(thread);
            var (op, actor, replica, project) = Ids;
            return new(
                ContractVersion.Current, op, project, actor, replica, Time, State.Version, thread, state,
                Engine.Revision(State, found.DocumentId),
                Binder.Text(found.DocumentId).Substring(found.Start, found.Length), edited);
        }

        public void Dispose() => Binder.Dispose();
    }

    [Test]
    public async Task REV_04_replies_priority_links_and_ownership_are_kept_through_resolve_and_reopen()
    {
        using var room = new Room();
        var thread = room.Binder.Comment(room.Scene, 4, 5, "Which tower?");
        room.Binder.Reply(thread, "The north one.");
        var someone = Guid.NewGuid();
        var (op, actor, replica, project) = room.Ids;
        await Assert.That(room.Binder.Session.Execute(new SetThreadTraitsCommand(
            ContractVersion.Current, op, project, actor, replica, Time, room.State.Version, thread, ThreadPriority.High,
            someone, [someone], ["https://example.invalid/towers"], []))).IsEqualTo(Rejection.None);
        room.Binder.Resolve(thread, true);
        room.Binder.Resolve(thread, false);
        room.Binder.Project.Checkpoint();
        room.Binder.Reopen();

        var found = room.Binder.Thread(thread);
        await Assert.That((found.Priority, found.OwnerId, found.Resolved)).IsEqualTo((ThreadPriority.High, someone, false));
        await Assert.That(found.Comments.Select(c => c.Body)).IsEquivalentTo(new[] { "Which tower?", "The north one." });
        await Assert.That(found.Changes.Select(c => c.What))
            .IsEquivalentTo(new[] { "opened", "owner: " + someone.ToString("D"), "resolved", "reopened" });
        await Assert.That(found.Mentions!.Single()).IsEqualTo(someone);

        // A mention gives no access: the role decides, and a reader may not reply.
        var reader = new ProjectSession(room.Binder.Project, room.State, ActorRole.Reader);
        await Assert.That(reader.Execute(new ReplyCommand(
            ContractVersion.Current, Guid.NewGuid(), project, someone, replica, Time, room.State.Version, thread,
            Guid.NewGuid(), "hello"))).IsEqualTo(Rejection.NotPermitted);
    }

    [Test]
    public async Task REV_05_an_accepted_suggestion_changes_the_text_once_and_is_undone_as_one_step()
    {
        using var room = new Room();
        var thread = room.Suggest("is old", "is ancient");
        await Assert.That(room.Binder.Text(room.Scene)).IsEqualTo(Text);

        var accept = room.Decision(thread, SuggestionState.Accepted);
        await Assert.That(room.Binder.Session.Execute(accept)).IsEqualTo(Rejection.None);
        await Assert.That(room.Binder.Session.Execute(accept)).IsEqualTo(Rejection.DuplicateOperation);
        await Assert.That(room.Binder.Text(room.Scene)).IsEqualTo("The tower is ancient. It stands.");
        room.Binder.Reopen();
        await Assert.That(room.Binder.Thread(thread).Suggestion!.State).IsEqualTo(SuggestionState.Accepted);

        await Assert.That(room.Binder.Undo(room.Binder.Last)).IsEqualTo(Rejection.None);
        await Assert.That(room.Binder.Text(room.Scene)).IsEqualTo(Text);
    }

    [Test]
    public async Task REV_05_a_stale_acceptance_is_refused_and_an_edited_one_is_a_new_decision()
    {
        using var room = new Room();
        var thread = room.Suggest("is old", "is ancient");
        var stale = room.Decision(thread, SuggestionState.Accepted);
        room.Binder.Write(room.Scene, Text.Replace("is old", "is very old"));

        await Assert.That(room.Binder.Session.Execute(stale with { ExpectedVersion = room.State.Version }))
            .IsEqualTo(Rejection.StaleRevision);
        var found = room.Binder.Thread(thread);
        await Assert.That((found.Suggestion!.Original, room.Binder.Text(room.Scene).Substring(found.Start, found.Length)))
            .IsEqualTo(("is old", "is very old"));

        var fresh = room.Decision(thread, SuggestionState.Accepted, "is truly ancient");
        await Assert.That(room.Binder.Session.Execute(fresh)).IsEqualTo(Rejection.None);
        await Assert.That(room.Binder.Text(room.Scene)).IsEqualTo("The tower is truly ancient. It stands.");
    }

    [Test]
    public async Task REV_05_a_deferred_or_rejected_suggestion_leaves_the_text_alone()
    {
        using var room = new Room();
        var thread = room.Suggest("It stands", "It leans");
        await Assert.That(room.Binder.Session.Execute(room.Decision(thread, SuggestionState.Deferred))).IsEqualTo(Rejection.None);
        await Assert.That(room.Binder.Session.Execute(room.Decision(thread, SuggestionState.Rejected))).IsEqualTo(Rejection.None);
        await Assert.That(room.Binder.Session.Execute(room.Decision(thread, SuggestionState.Accepted)))
            .IsEqualTo(Rejection.ChangedSince);
        await Assert.That(room.Binder.Text(room.Scene)).IsEqualTo(Text);
    }

    [Test]
    public async Task REV_06_the_dashboard_filters_by_person_and_status_and_counts_follow()
    {
        using var room = new Room();
        var mine = room.Binder.Comment(room.Scene, 0, 3, "a", self: true);
        var other = room.Suggest("It stands", "It leans");
        var me = room.Binder.Actor;

        var assigned = ReviewDashboard.Read(room.State, new(AssignedTo: me));
        await Assert.That(assigned.Rows.Single().ThreadId).IsEqualTo(mine);
        var requested = ReviewDashboard.Read(room.State, new(RequestedBy: me, Resolved: false));
        await Assert.That(requested.Unresolved).IsEqualTo(2);
        await Assert.That(ReviewDashboard.Read(room.State, new(Suggestion: SuggestionState.Pending)).Rows.Single().ThreadId)
            .IsEqualTo(other);

        room.Binder.Resolve(mine, true);
        await Assert.That(ReviewDashboard.Read(room.State, new(RequestedBy: me)).Unresolved).IsEqualTo(1);
        await Assert.That(assigned.Rows.Single().RevisionId).IsNotEqualTo(Guid.Empty);
    }
}
