using System.Text.Json;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.FaultHost;
using Larik.Storage;
using Larik.Tests.P05;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;

namespace Larik.Tests.D05;

public sealed class CheckpointTests
{
    private const string Text = "A synthetic paragraph about lighthouses and the ships that pass them.\n";

    private static string NewProject(string root)
    {
        var directory = Path.Combine(root, "p.larik");
        Scenario.Run(directory);
        return directory;
    }

    private static void Write(Project project, string source)
    {
        var session = new ProjectSession(project, Scenario.Replayed(project), ActorRole.Owner);
        var rejection = session.Execute(Scenario.Replace(session.State, Guid.NewGuid(), source));
        if (rejection != Rejection.None)
        {
            throw new InvalidOperationException($"Rejected: {rejection}");
        }
    }

    private static string Complete(ProjectState state) =>
        JsonSerializer.Serialize(Engine.Export(state), LarikJson.Default.CheckpointState);

    private static string Query(string directory, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(directory, "project.sqlite")};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar()?.ToString() ?? "";
    }

    private static void Sql(string directory, string sql) => Query(directory, sql);

    [Test]
    public async Task A_thousand_batches_make_a_checkpoint_by_default()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        using var project = Project.Open(directory);
        var session = new ProjectSession(project, Scenario.Replayed(project), ActorRole.Owner);

        while (session.State.Version < 999)
        {
            session.Execute(Scenario.Replace(session.State, Guid.NewGuid(), Text + session.State.Version));
        }

        await Assert.That(project.Checkpoints).IsEmpty();
        session.Execute(Scenario.Replace(session.State, Guid.NewGuid(), Text));
        await Assert.That(project.Checkpoints.Single()).IsEqualTo(1000L);
        await Assert.That(Complete(Scenario.Replayed(project))).IsEqualTo(Complete(session.State));
    }

    [Test]
    public async Task Sixty_four_mebibytes_of_log_make_a_checkpoint_by_default()
    {
        var root = ProjectFixture.NewRoot();
        using var project = Project.Open(NewProject(root));

        for (var number = 0; number < 7; number++)
        {
            Write(project, new string((char)('a' + number), 9 << 20));
        }

        await Assert.That(project.Checkpoints).IsEmpty();
        Write(project, new string('z', 9 << 20));
        await Assert.That(project.Checkpoints.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Two_checkpoints_are_kept_and_unchanged_bodies_are_stored_once()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        using var project = Project.Open(directory);

        Write(project, Text);
        await Assert.That(project.Checkpoint()).IsTrue();
        await Assert.That(project.Checkpoint()).IsFalse();
        Write(project, "elsewhere");
        Write(project, Text);
        await Assert.That(project.Checkpoint()).IsTrue();
        await Assert.That(Query(directory, "SELECT COUNT(*) FROM bodies")).IsEqualTo("1");
        Write(project, Text + "more");
        await Assert.That(project.Checkpoint()).IsTrue();

        await Assert.That(string.Join(' ', project.Checkpoints)).IsEqualTo("5 6");
        await Assert.That(Query(directory, "SELECT COUNT(*) FROM bodies")).IsEqualTo("2");
    }

    [Test]
    public async Task Payloads_are_pruned_only_past_thirty_days_and_receipts_stay()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        using var project = Project.Open(directory);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero));
        project.Clock = clock;
        var operations = () => Query(directory, "SELECT COUNT(*) FROM operations");
        var emptied = () => Query(directory, "SELECT COUNT(*) FROM operations WHERE length(payload) = 0");

        Write(project, Text);
        project.Checkpoint();
        Write(project, Text + "two");
        project.Checkpoint();
        clock.Advance(TimeSpan.FromDays(29));
        Write(project, Text + "three");
        project.Checkpoint();
        await Assert.That(emptied()).IsEqualTo("0");

        clock.Advance(TimeSpan.FromDays(2));
        Write(project, Text + "four");
        var full = Complete(Scenario.Replayed(project));
        project.Checkpoint();

        // Everything up to the oldest retained checkpoint, and nothing after it.
        var oldest = project.Checkpoints[0];
        await Assert.That(emptied()).IsEqualTo(oldest.ToString());
        await Assert.That(operations()).IsEqualTo(project.ContentGeneration.ToString());
        await Assert.That(project.Receipt(Scenario.Operation(1))).IsEqualTo(1L);
        await Assert.That(Complete(Scenario.Replayed(project))).IsEqualTo(full);
    }

    [Test]
    public async Task A_damaged_checkpoint_falls_back_to_the_older_one_and_blocks_pruning()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        using var project = Project.Open(directory);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero));
        project.Clock = clock;
        Write(project, Text);
        project.Checkpoint();
        Write(project, "a different body");
        project.Checkpoint();
        var full = Complete(Scenario.Replayed(project));

        Sql(directory, "UPDATE checkpoints SET sha256 = '00' WHERE sequence = (SELECT MAX(sequence) FROM checkpoints)");
        await Assert.That(Complete(Scenario.Replayed(project))).IsEqualTo(full);

        clock.Advance(TimeSpan.FromDays(40));
        Sql(directory, "UPDATE bodies SET body = x'00'");
        Write(project, "after damage");
        project.Checkpoint();
        await Assert.That(Query(directory, "SELECT COUNT(*) FROM operations WHERE length(payload) = 0")).IsEqualTo("0");
    }

    [Test]
    public async Task A_checkpoint_that_fails_does_not_fail_the_saved_change()
    {
        var root = ProjectFixture.NewRoot();
        using var project = Project.Open(NewProject(root), phase =>
        {
            if (phase == "checkpoint:before")
            {
                throw new IOException("synthetic full disk");
            }
        });
        project.CheckpointPolicy = new CheckpointPolicy(Batches: 1);
        var failures = new List<Exception>();
        project.CheckpointFailed = failures.Add;

        Write(project, Text);

        await Assert.That(failures.Single()).IsTypeOf<IOException>();
        await Assert.That(project.Checkpoints).IsEmpty();
        await Assert.That(project.ReadSources()[Scenario.DocumentId]).IsEqualTo(Text);
    }

    [Test]
    [Arguments("checkpoint:before")]
    [Arguments("checkpoint:after")]
    public async Task A_kill_around_a_checkpoint_leaves_it_whole_or_absent(string phase)
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        string full;
        using (var project = Project.Open(directory))
        {
            full = Complete(Scenario.Replayed(project));
        }

        var host = ProjectFixture.StartHost("checkpoint", directory, phase);
        await ProjectFixture.Reached(host);
        await ProjectFixture.Kill(host);

        using var reopened = Project.Open(directory);
        await Assert.That(reopened.Checkpoints.Count).IsEqualTo(phase == "checkpoint:before" ? 0 : 1);
        await Assert.That(Complete(Scenario.Replayed(reopened))).IsEqualTo(full);
    }

    [Test]
    public async Task An_original_named_only_by_an_assembled_revision_is_still_kept()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        using var project = Project.Open(directory);
        var digest = project.Originals.Single();

        // The digest arrives in two edits, so no single batch payload holds all of it.
        Write(project, Text + "asset://" + digest[..32]);
        Write(project, Text + "asset://" + digest);
        Write(project, Text);
        project.RemoveOriginal(Guid.NewGuid(), digest);

        await Assert.That(project.Reclaim()).IsEqualTo(0);
    }
}
