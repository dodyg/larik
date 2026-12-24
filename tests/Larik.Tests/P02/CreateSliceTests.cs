using System.Text.Json;
using TUnit.Assertions.Enums;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Storage;

namespace Larik.Tests.P02;

public sealed class CreateSliceTests
{
    private static readonly Guid Project = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Root = new("10000000-0000-0000-0000-000000000002");
    private static readonly Guid Folder = new("10000000-0000-0000-0000-000000000003");
    private static readonly Guid Scene = new("10000000-0000-0000-0000-000000000004");

    // Arabic, a combining mark and a non-BMP character must survive JSON and storage unchanged.
    private const string Title = "Scene é فصل 𝄞";

    private static CreateNodeCommand Create(
        long expectedVersion, Guid node, Guid parent, string kind = NodeKinds.Folder, Guid? operation = null) =>
        new(ContractVersion.Current, operation ?? node, Project,
            new Guid("20000000-0000-0000-0000-000000000001"),
            new Guid("30000000-0000-0000-0000-000000000001"),
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), expectedVersion, node, parent, kind, Title);

    private static string Canonical(ProjectState state) =>
        JsonSerializer.Serialize(Engine.Snapshot(state), LarikJson.Default.ProjectSnapshot);

    [Test]
    public async Task Create_survives_json_commit_reopen_and_replay()
    {
        using var temp = new TempDirectory();
        var database = temp.File("project.sqlite");
        string committed;

        using (var store = SqliteProjectStore.Open(database, Project))
        {
            var session = new ProjectSession(store, Engine.Empty(Project, Root), ActorRole.Owner);
            foreach (var command in new[] { Create(0, Folder, Root), Create(1, Scene, Folder, NodeKinds.Document) })
            {
                var json = JsonSerializer.Serialize(command, LarikJson.Default.CreateNodeCommand);
                var decoded = JsonSerializer.Deserialize(json, LarikJson.Default.CreateNodeCommand)!;
                await Assert.That(decoded).IsEqualTo(command);
                await Assert.That(session.Execute(decoded)).IsEqualTo(Rejection.None);
            }

            committed = Canonical(session.State);
        }

        using var reopened = SqliteProjectStore.Open(database, Project);
        var (rejection, replayed) = ProjectSession.Replay(reopened, Project, Root);

        await Assert.That(rejection).IsEqualTo(Rejection.None);
        await Assert.That(Canonical(replayed)).IsEqualTo(committed);
        var nodes = Engine.Snapshot(replayed).Nodes;
        await Assert.That(nodes.Select(n => n.NodeId)).IsEquivalentTo(new[] { Folder, Scene }, CollectionOrdering.Matching);
        await Assert.That(nodes[1].Title).IsEqualTo(Title);
        await Assert.That(replayed.Version).IsEqualTo(2L);
    }

    [Test]
    public async Task Stale_base_is_rejected_without_increment()
    {
        using var temp = new TempDirectory();
        using var store = SqliteProjectStore.Open(temp.File("project.sqlite"), Project);
        var session = new ProjectSession(store, Engine.Empty(Project, Root), ActorRole.Owner);
        session.Execute(Create(0, Folder, Root));
        var before = Canonical(session.State);

        await Assert.That(session.Execute(Create(0, Scene, Root))).IsEqualTo(Rejection.StaleVersion);
        await Assert.That(Canonical(session.State)).IsEqualTo(before);
        await Assert.That(store.ReadBatches().Count).IsEqualTo(1);
    }

    [Test]
    public async Task Store_rejects_a_second_writer_holding_an_old_base()
    {
        using var temp = new TempDirectory();
        var database = temp.File("project.sqlite");
        using var firstStore = SqliteProjectStore.Open(database, Project);
        using var secondStore = SqliteProjectStore.Open(database, Project);
        var first = new ProjectSession(firstStore, Engine.Empty(Project, Root), ActorRole.Owner);
        var second = new ProjectSession(secondStore, Engine.Empty(Project, Root), ActorRole.Owner);

        await Assert.That(first.Execute(Create(0, Folder, Root))).IsEqualTo(Rejection.None);
        await Assert.That(second.Execute(Create(0, Scene, Root))).IsEqualTo(Rejection.StaleVersion);
        await Assert.That(second.State.Version).IsEqualTo(0L);
        await Assert.That(firstStore.ReadBatches().Count).IsEqualTo(1);
    }

    [Test]
    [Arguments("duplicate node", Rejection.DuplicateNode)]
    [Arguments("duplicate operation", Rejection.DuplicateOperation)]
    [Arguments("unknown parent", Rejection.UnknownParent)]
    [Arguments("document parent", Rejection.ParentNotFolder)]
    [Arguments("unknown kind", Rejection.UnknownKind)]
    [Arguments("wrong project", Rejection.WrongProject)]
    [Arguments("newer schema", Rejection.UnsupportedSchema)]
    [Arguments("empty node", Rejection.EmptyIdentity)]
    public async Task Invalid_commands_change_nothing(string name, Rejection expected)
    {
        using var temp = new TempDirectory();
        using var store = SqliteProjectStore.Open(temp.File("project.sqlite"), Project);
        var session = new ProjectSession(store, Engine.Empty(Project, Root), ActorRole.Owner);
        session.Execute(Create(0, Scene, Root, NodeKinds.Document));
        var before = Canonical(session.State);
        var valid = Create(1, Folder, Root);

        var command = name switch
        {
            "duplicate node" => valid with { NodeId = Scene },
            "duplicate operation" => valid with { OperationId = Scene },
            "unknown parent" => valid with { ParentId = Folder },
            "document parent" => valid with { ParentId = Scene },
            "unknown kind" => valid with { Kind = "spreadsheet" },
            "wrong project" => valid with { ProjectId = Root },
            "newer schema" => valid with { SchemaVersion = ContractVersion.Current + 1 },
            _ => valid with { NodeId = Guid.Empty },
        };

        await Assert.That(session.Execute(command)).IsEqualTo(expected);
        await Assert.That(Canonical(session.State)).IsEqualTo(before);
        await Assert.That(store.ReadBatches().Count).IsEqualTo(1);
    }

    [Test]
    public async Task Apply_stops_at_a_sequence_gap()
    {
        var empty = Engine.Empty(Project, Root);
        var batch = Engine.Decide(empty, Create(0, Folder, Root), ActorRole.Owner).Batch;

        var result = Engine.Apply(empty, batch with { BaseVersion = 1, Sequence = 2 });

        await Assert.That(result.Rejection).IsEqualTo(Rejection.SequenceGap);
        await Assert.That(result.State.Version).IsEqualTo(0L);
    }

    [Test]
    public async Task Unknown_event_kind_is_not_deserialized()
    {
        var batch = Engine.Decide(Engine.Empty(Project, Root), Create(0, Folder, Root), ActorRole.Owner);
        var json = batch.Accepted
            ? JsonSerializer.Serialize(batch.Batch, LarikJson.Default.EventBatch).Replace("nodeCreated", "nodeExploded")
            : "";

        await Assert.That(() => JsonSerializer.Deserialize(json, LarikJson.Default.EventBatch)).Throws<JsonException>();
        await Assert.That(json).Contains("nodeExploded");
    }

    private sealed class TempDirectory : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("larik-test-");

        public string File(string name) => Path.Combine(directory.FullName, name);

        public void Dispose() => directory.Delete(recursive: true);
    }
}
