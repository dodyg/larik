using System.Text;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.FaultHost;
using Larik.Storage;
using Larik.Tests.P05;
using Microsoft.Data.Sqlite;

namespace Larik.Tests.D04;

public sealed class WriterTests
{
    private static string NewProject(string root)
    {
        var directory = Path.Combine(root, "p.larik");
        Scenario.Run(directory);
        return directory;
    }

    /// <summary>A body change decided against the project as it is now.</summary>
    private static EventBatch Change(Project project, string source)
    {
        var state = Scenario.Replayed(project);
        var decision = Engine.Decide(state, Scenario.Replace(state, Guid.NewGuid(), source), ActorRole.Owner);
        return decision.Accepted ? decision.Batch : throw new InvalidOperationException($"Rejected: {decision.Rejection}");
    }

    /// <summary>Every row of every table, read through a separate connection.</summary>
    private static string Tables(string directory)
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(directory, "project.sqlite")};Pooling=False");
        connection.Open();
        var text = new StringBuilder();
        foreach (var table in new[] { "operations", "nodes", "revisions", "search_pending", "meta", "receipts" })
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM {table} ORDER BY 1, 2";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                text.Append(table);
                for (var column = 0; column < reader.FieldCount; column++)
                {
                    var value = reader.GetValue(column);
                    text.Append('|').Append(value is byte[] bytes ? Encoding.UTF8.GetString(bytes) : value.ToString());
                }

                text.Append('\n');
            }
        }

        return text.ToString();
    }

    private static string Query(string directory, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(directory, "project.sqlite")};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar()?.ToString() ?? "";
    }

    [Test]
    public async Task The_writer_uses_a_log_with_full_synchronization()
    {
        var root = ProjectFixture.NewRoot();
        using var project = Project.Open(NewProject(root));

        await Assert.That(project.Durability).IsEqualTo(("wal", 2L));
    }

    [Test]
    public async Task One_commit_writes_source_generation_revision_batch_receipt_and_index_work()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        using var project = Project.Open(directory);
        var batch = Change(project, "second draft é");
        var replaced = (BodyReplaced)batch.Events.Single();

        await Assert.That(project.Append(batch)).IsEqualTo(Rejection.None);

        var sequence = batch.Sequence.ToString();
        await Assert.That(project.Receipt(batch.OperationId)).IsEqualTo(batch.Sequence);
        await Assert.That(project.ContentGeneration).IsEqualTo(batch.Sequence);
        await Assert.That(project.Revision(Scenario.DocumentId)).IsEqualTo(replaced.RevisionId);
        await Assert.That(Query(directory, "SELECT markdown || '#' || generation FROM nodes")).IsEqualTo($"second draft é#{sequence}");
        await Assert.That(Query(directory, "SELECT base_revision_id FROM revisions ORDER BY rowid DESC"))
            .IsEqualTo(batch.BaseRevisionIds!.Single().ToString("D"));
        await Assert.That(Query(directory, "SELECT generation FROM search_pending")).IsEqualTo(sequence);
        await Assert.That(Query(directory, $"SELECT replica_sequence FROM operations WHERE sequence = {sequence}"))
            .IsEqualTo(batch.ReplicaSequence.ToString());
    }

    [Test]
    [Arguments("commit:before")]
    [Arguments("commit:after")]
    public async Task A_kill_around_the_commit_leaves_all_of_it_or_none(string phase)
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        var before = Tables(directory);
        var host = ProjectFixture.StartHost("commit", directory, phase);
        await ProjectFixture.Reached(host);
        await ProjectFixture.Kill(host);

        Guid revision;
        using (var project = Project.Open(directory))
        {
            await Assert.That(ProjectSession.Replay(project, project.ProjectId, project.RootId).Rejection).IsEqualTo(Rejection.None);
            revision = project.Revision(Scenario.DocumentId);
        }

        var after = Tables(directory);
        if (phase == "commit:before")
        {
            await Assert.That(after).IsEqualTo(before);
        }
        else
        {
            await Assert.That(revision).IsEqualTo(Scenario.LaterRevision);
            await Assert.That(after).Contains("later draft").And.Contains($"meta|content_generation|3");
            await Assert.That(Query(directory, "SELECT COUNT(*) FROM operations") + Query(directory, "SELECT COUNT(*) FROM revisions")
                + Query(directory, "SELECT generation FROM search_pending")).IsEqualTo("323");
        }
    }

    [Test]
    public async Task A_commit_that_fails_changes_nothing_and_notifies_nobody()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        var fail = false;
        using var project = Project.Open(directory, phase =>
        {
            if (fail && phase == "commit:before")
            {
                throw new IOException("synthetic full disk");
            }
        });
        var batch = Change(project, "never saved");
        var before = Tables(directory);
        var notified = 0;
        using var subscription = project.Subscribe(_ => notified++);
        fail = true;

        await Assert.That(() => project.Append(batch)).Throws<IOException>();
        await Assert.That(Tables(directory)).IsEqualTo(before);
        fail = false;
        await Assert.That(project.Append(batch)).IsEqualTo(Rejection.None);
        await Assert.That(notified).IsEqualTo(1);
    }

    [Test]
    public async Task Of_many_writes_on_one_base_exactly_one_commits()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        using var project = Project.Open(directory);
        var batches = Enumerable.Range(0, 100).Select(number => Change(project, $"draft {number}")).ToList();

        var results = await Task.WhenAll(batches.Select(batch => Task.Run(() => project.AppendAsync(batch))));

        await Assert.That(results.Count(result => result == Rejection.None)).IsEqualTo(1);
        await Assert.That(results.Count(result => result == Rejection.StaleVersion)).IsEqualTo(99);
        await Assert.That(Query(directory, "SELECT COUNT(*) FROM revisions")).IsEqualTo("2");
    }

    [Test]
    public async Task Reused_identities_and_stale_bases_change_nothing()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        using var project = Project.Open(directory);
        var batch = Change(project, "next");
        var replaced = (BodyReplaced)batch.Events.Single();
        var first = (BodyReplaced)project.ReadBatches()[1].Events.Single();
        var before = Tables(directory);

        (EventBatch Batch, Rejection Expected)[] refused =
        [
            (batch with { OperationId = Scenario.Operation(2) }, Rejection.DuplicateOperation),
            (batch with { ReplicaSequence = batch.ReplicaSequence - 1 }, Rejection.SequenceGap),
            (batch with { ReplicaSequence = batch.ReplicaSequence + 1 }, Rejection.SequenceGap),
            (batch with { Events = [replaced with { RevisionId = first.RevisionId }] }, Rejection.DuplicateRevision),
            (batch with { BaseRevisionIds = [Guid.Empty] }, Rejection.StaleRevision),
            (batch with { Events = [replaced with { NodeId = Guid.NewGuid() }] }, Rejection.NotADocument),
        ];
        foreach (var (candidate, expected) in refused)
        {
            await Assert.That(project.Append(candidate)).IsEqualTo(expected);
            await Assert.That(Tables(directory)).IsEqualTo(before);
        }

        await Assert.That(() => Query(directory,
                "INSERT INTO operations SELECT 99, 'another', project_id, replica_id, replica_sequence, payload FROM operations WHERE sequence = 1"))
            .Throws<SqliteException>();
    }

    [Test]
    public async Task Observers_hear_of_commits_in_order_after_they_are_durable()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        using var project = Project.Open(directory);
        var failures = new List<Exception>();
        project.ObserverFailed = failures.Add;
        var heard = new List<string>();
        using var broken = project.Subscribe(_ => throw new InvalidOperationException("synthetic observer"));
        var subscription = project.Subscribe(batch =>
            heard.Add($"{batch.Sequence}:{Query(directory, "SELECT COUNT(*) FROM operations")}"));

        var first = Change(project, "one");
        await Assert.That(project.Append(first)).IsEqualTo(Rejection.None);
        await Assert.That(project.Append(first)).IsEqualTo(Rejection.DuplicateOperation);
        await Assert.That(project.Append(Change(project, "two"))).IsEqualTo(Rejection.None);
        subscription.Dispose();
        await Assert.That(project.Append(Change(project, "three"))).IsEqualTo(Rejection.None);

        await Assert.That(string.Join(' ', heard)).IsEqualTo("3:3 4:4");
        await Assert.That(failures.Count).IsEqualTo(3);
    }

    [Test]
    public async Task An_observer_cannot_write_or_close_from_inside_its_notification()
    {
        var root = ProjectFixture.NewRoot();
        using var project = Project.Open(NewProject(root));
        var failures = new List<Exception>();
        project.ObserverFailed = failures.Add;
        var batch = Change(project, "one");
        using var subscription = project.Subscribe(committed => project.Append(committed));

        await Assert.That(project.Append(batch)).IsEqualTo(Rejection.None);

        using var closing = project.Subscribe(_ => project.Dispose());
        subscription.Dispose();
        await Assert.That(project.Append(Change(project, "two"))).IsEqualTo(Rejection.None);

        await Assert.That(failures.Count).IsEqualTo(2);
        await Assert.That(failures.All(failure => failure is InvalidOperationException)).IsTrue();
    }

    [Test]
    public async Task A_write_sent_during_an_upgrade_waits_and_lands_in_the_new_database()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "p.larik");
        Project.Create(directory, Scenario.ProjectId, Scenario.RootId).Dispose();
        Project? project = null;
        EventBatch? batch = null;
        Task<Rejection>? queued = null;
        var waited = false;
        using var opened = Project.Open(directory, phase =>
        {
            if (phase == "upgrade:verified")
            {
                queued = project!.AppendAsync(batch!);
                waited = !queued.Wait(TimeSpan.FromMilliseconds(200));
            }
        });
        project = opened;
        var state = Scenario.Replayed(project);
        batch = Engine.Decide(state, new CreateNodeCommand(
            ContractVersion.Current, Guid.NewGuid(), Scenario.ProjectId, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch,
            0, Scenario.DocumentId, Scenario.RootId, NodeKinds.Document, "Scene"), ActorRole.Owner).Batch;

        project.Upgrade(Guid.NewGuid());

        await Assert.That(waited).IsTrue();
        await Assert.That(await queued!).IsEqualTo(Rejection.None);
        await Assert.That(project.SchemaVersion).IsEqualTo(Project.CurrentSchema);
        await Assert.That(project.Receipt(batch.OperationId)).IsEqualTo(1L);
    }

    [Test]
    public async Task Closing_finishes_the_writes_already_accepted()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        Task<Rejection> pending;
        EventBatch batch;
        Project project;
        using (project = Project.Open(directory, phase =>
        {
            if (phase == "commit:before")
            {
                Thread.Sleep(200);
            }
        }))
        {
            batch = Change(project, "written while closing");
            pending = project.AppendAsync(batch);
        }

        await Assert.That(await pending).IsEqualTo(Rejection.None);
        await Assert.That(Query(directory, "SELECT markdown FROM nodes")).IsEqualTo("written while closing");
        await Assert.That(async () => await project.AppendAsync(batch)).Throws<ObjectDisposedException>();
    }
}
