using System.Text.Json;
using FsCheck;
using FsCheck.Fluent;
using Larik.Contracts;
using Larik.Core;

namespace Larik.Tests.D01;

public sealed class DecisionTests
{
    private static readonly Guid Project = new("d0100000-0000-4000-8000-000000000001");
    private static readonly Guid Manuscript = new("d0100000-0000-4000-8000-000000000002");
    private static readonly Guid Research = new("d0100000-0000-4000-8000-000000000003");
    private static readonly Guid Trash = new("d0100000-0000-4000-8000-000000000004");
    private static readonly Guid Scene = new("d0100000-0000-4000-8000-000000000005");
    private static readonly Guid Actor = new("d0100000-0000-4000-8000-000000000006");
    private static readonly Guid Replica = new("d0100000-0000-4000-8000-000000000007");
    private static readonly DateTimeOffset Time = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);

    private static Guid Id(int number) => new($"d0100000-0000-4000-8000-{number:x12}");

    private static CreateProjectCommand NewProject() => new(
        ContractVersion.Current, Id(100), Project, Actor, Replica, Time, 0, "Novel é رواية", Manuscript, Research, Trash);

    private static CreateNodeCommand Node(ProjectState state, Guid operation, Guid node, Guid parent, string kind) => new(
        ContractVersion.Current, operation, Project, Actor, Replica, Time, state.Version, node, parent, kind, "Title");

    private static ReplaceBodyCommand Body(ProjectState state, Guid operation, Guid revision, Guid baseRevision, string source) =>
        new(ContractVersion.Current, operation, Project, Actor, Replica, Time, state.Version, Scene, source, revision, baseRevision);

    private static ProjectState Accept(ProjectState state, Decision decision)
    {
        if (!decision.Accepted)
        {
            throw new InvalidOperationException($"Rejected: {decision.Rejection}");
        }

        var applied = Engine.Apply(state, decision.Batch);
        return applied.Accepted ? applied.State : throw new InvalidOperationException($"Not applied: {applied.Rejection}");
    }

    private static ProjectState Created() =>
        Accept(Engine.New(Project), Engine.Decide(Engine.New(Project), NewProject(), ActorRole.Owner));

    private static ProjectState WithScene()
    {
        var state = Created();
        state = Accept(state, Engine.Decide(state, Node(state, Id(101), Scene, Manuscript, NodeKinds.Document), ActorRole.Editor));
        return Accept(state, Engine.Decide(state, Body(state, Id(102), Id(201), Guid.Empty, "first"), ActorRole.Editor));
    }

    /// <summary>Everything a rejection must leave alone.</summary>
    private static string Image(ProjectState state) =>
        JsonSerializer.Serialize(Engine.Snapshot(state), LarikJson.Default.ProjectSnapshot)
        + $"|{state.Version}|{Engine.Source(state, Scene)}|{Engine.Revision(state, Scene)}|{Engine.ReplicaSequence(state, Replica)}";

    [Test]
    public async Task A_project_gets_three_system_roots_and_bodies_carry_revisions()
    {
        var state = WithScene();

        await Assert.That(state.Version).IsEqualTo(3L);
        await Assert.That(Engine.ReplicaSequence(state, Replica)).IsEqualTo(3L);
        await Assert.That(Engine.Revision(state, Scene)).IsEqualTo(Id(201));
        await Assert.That(state.RootId).IsEqualTo(Manuscript);
        var research = Accept(state, Engine.Decide(state, Node(state, Id(103), Id(301), Research, NodeKinds.Folder), ActorRole.Owner));
        await Assert.That(Engine.Snapshot(research).Nodes.Select(n => n.NodeId)).Contains(Id(301)).And.Contains(Scene);
    }

    [Test]
    public async Task The_envelope_carries_replica_order_base_revisions_and_caller_identities()
    {
        var state = WithScene();
        var batch = Engine.Decide(state, Body(state, Id(103), Id(202), Id(201), "second"), ActorRole.Editor).Batch;
        var json = JsonSerializer.Serialize(batch, LarikJson.Default.EventBatch);
        var decoded = JsonSerializer.Deserialize(json, LarikJson.Default.EventBatch)!;

        await Assert.That((decoded.SchemaVersion, decoded.ReplicaSequence, decoded.Sequence, decoded.Timestamp))
            .IsEqualTo((ContractVersion.Current, 4L, 4L, Time));
        await Assert.That(decoded.BaseRevisionIds!.Single()).IsEqualTo(Id(201));
        await Assert.That(Image(Engine.Apply(state, decoded).State)).IsEqualTo(Image(Engine.Apply(state, batch).State));
    }

    [Test]
    [Arguments(ActorRole.None)]
    [Arguments(ActorRole.Reader)]
    [Arguments(ActorRole.Commenter)]
    [Arguments(ActorRole.Reviewer)]
    [Arguments((ActorRole)99)]
    public async Task Roles_without_edit_rights_change_nothing(ActorRole role)
    {
        var state = WithScene();
        var before = Image(state);

        await Assert.That(Engine.Decide(state, Node(state, Id(103), Id(302), Manuscript, NodeKinds.Folder), role).Rejection)
            .IsEqualTo(Rejection.NotPermitted);
        await Assert.That(Engine.Decide(state, Body(state, Id(103), Id(202), Id(201), "x"), role).Rejection)
            .IsEqualTo(Rejection.NotPermitted);
        await Assert.That(Engine.Decide(Engine.New(Project), NewProject(), role).Rejection).IsEqualTo(Rejection.NotPermitted);
        await Assert.That(Image(state)).IsEqualTo(before);
    }

    [Test]
    public async Task Only_an_owner_creates_a_project_and_only_once()
    {
        await Assert.That(Engine.Decide(Engine.New(Project), NewProject(), ActorRole.Editor).Rejection).IsEqualTo(Rejection.NotPermitted);
        var state = Created();
        var again = NewProject() with { OperationId = Id(104), ExpectedVersion = 1 };
        await Assert.That(Engine.Decide(state, again, ActorRole.Owner).Rejection).IsEqualTo(Rejection.ProjectExists);
        await Assert.That(Engine.Decide(Engine.New(Project), NewProject() with { ResearchId = Manuscript }, ActorRole.Owner).Rejection)
            .IsEqualTo(Rejection.DuplicateNode);
        await Assert.That(Engine.Decide(Engine.New(Project), NewProject() with { TrashId = Guid.Empty }, ActorRole.Owner).Rejection)
            .IsEqualTo(Rejection.EmptyIdentity);
        await Assert.That(Engine.Decide(Engine.New(Project), NewProject() with { Name = "  " }, ActorRole.Owner).Rejection)
            .IsEqualTo(Rejection.InvalidText);
    }

    [Test]
    public async Task Stale_versions_and_revisions_and_reused_identities_change_nothing()
    {
        var state = WithScene();
        var before = Image(state);
        var body = Body(state, Id(103), Id(202), Id(201), "second");

        await Assert.That(Engine.Decide(state, body with { ExpectedVersion = 2 }, ActorRole.Editor).Rejection).IsEqualTo(Rejection.StaleVersion);
        await Assert.That(Engine.Decide(state, body with { BaseRevisionId = Guid.Empty }, ActorRole.Editor).Rejection).IsEqualTo(Rejection.StaleRevision);
        await Assert.That(Engine.Decide(state, body with { RevisionId = Id(201) }, ActorRole.Editor).Rejection).IsEqualTo(Rejection.DuplicateRevision);
        await Assert.That(Engine.Decide(state, body with { RevisionId = Guid.Empty }, ActorRole.Editor).Rejection).IsEqualTo(Rejection.EmptyIdentity);
        await Assert.That(Engine.Decide(state, body with { OperationId = Id(102) }, ActorRole.Editor).Rejection).IsEqualTo(Rejection.DuplicateOperation);
        await Assert.That(Engine.Decide(state, Node(state, Id(103), Id(303), Trash, NodeKinds.Folder), ActorRole.Owner).Rejection)
            .IsEqualTo(Rejection.ParentNotWritable);
        await Assert.That(Engine.Decide(state, Node(state, Id(103), Trash, Manuscript, NodeKinds.Folder), ActorRole.Owner).Rejection)
            .IsEqualTo(Rejection.DuplicateNode);
        await Assert.That(Image(state)).IsEqualTo(before);
    }

    [Test]
    public async Task Exhausted_counters_change_nothing()
    {
        foreach (var state in new[] { Testing.atVersion(WithScene(), long.MaxValue), Testing.atReplicaSequence(WithScene(), Replica, long.MaxValue) })
        {
            var before = Image(state);
            await Assert.That(Engine.Decide(state, Body(state, Id(103), Id(202), Id(201), "x"), ActorRole.Editor).Rejection)
                .IsEqualTo(Rejection.CounterExhausted);
            await Assert.That(Image(state)).IsEqualTo(before);
        }
    }

    [Test]
    public async Task A_batch_that_does_not_fit_is_refused_whole()
    {
        var state = WithScene();
        var batch = Engine.Decide(state, Body(state, Id(103), Id(202), Id(201), "second"), ActorRole.Editor).Batch;
        var before = Image(state);
        var folder = new NodeCreated(Id(304), Manuscript, 1, NodeKinds.Folder, "partial");

        (EventBatch Batch, Rejection Expected)[] broken =
        [
            (batch with { ReplicaSequence = 3 }, Rejection.SequenceGap),
            (batch with { ReplicaSequence = 5 }, Rejection.SequenceGap),
            (batch with { BaseRevisionIds = [Id(999)] }, Rejection.StaleRevision),
            (batch with { BaseRevisionIds = null }, Rejection.StaleRevision),
            (batch with { Events = [] }, Rejection.UnknownEvent),
            (batch with { Events = [folder, new BodyReplaced(Id(998), "x", Id(997))] }, Rejection.NotADocument),
            (batch with { SchemaVersion = ContractVersion.Current + 1 }, Rejection.UnsupportedSchema),
            (batch with { SchemaVersion = 1 }, Rejection.UnsupportedSchema),
        ];
        foreach (var (candidate, expected) in broken)
        {
            var result = Engine.Apply(state, candidate);
            await Assert.That(result.Rejection).IsEqualTo(expected);
            await Assert.That(Image(result.State)).IsEqualTo(before);
        }
    }

    [Test]
    public void Generated_commands_either_advance_by_one_or_change_nothing()
    {
        Prop.ForAll(ArbMap.Default.ArbFor<int[]>(), choices =>
        {
            var state = WithScene();
            var accepted = new List<EventBatch>();
            var operation = 1000;
            foreach (var choice in choices.Take(40).Select(c => c & int.MaxValue))
            {
                var role = (ActorRole)(choice % 7);
                var parent = new[] { Manuscript, Research, Trash, Scene, Id(9) }[choice / 7 % 5];
                var command = Node(state, Id(++operation), Id(choice / 35 % 30 + 400), parent, NodeKinds.Folder) with
                {
                    ExpectedVersion = state.Version - (choice % 11 == 0 ? 1 : 0),
                };
                var before = Image(state);
                var decision = Engine.Decide(state, command, role);
                if (decision.Accepted)
                {
                    var next = Accept(state, decision);
                    if (next.Version != state.Version + 1 || Image(state) != before)
                    {
                        return false;
                    }

                    accepted.Add(decision.Batch);
                    state = next;
                }
                else if (Image(state) != before)
                {
                    return false;
                }
            }

            var replayed = WithScene();
            foreach (var batch in accepted)
            {
                replayed = Engine.Apply(replayed, batch).State;
            }

            return Image(replayed) == Image(state);
        }).QuickCheckThrowOnFailure();
    }
}
