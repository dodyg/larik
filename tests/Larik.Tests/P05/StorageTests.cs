using Larik.Contracts;
using Larik.FaultHost;
using Larik.Storage;

namespace Larik.Tests.P05;

public sealed class StorageTests
{
    [Test]
    public async Task Only_one_of_two_racing_writers_opens_the_project()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "race.larik");
        Scenario.Run(directory);

        var winners = 0;
        var refused = 0;
        using var start = new Barrier(2);
        using var both = new Barrier(2);
        var threads = Enumerable.Range(0, 2).Select(_ => new Thread(() =>
        {
            start.SignalAndWait();
            Project? project = null;
            try
            {
                project = Project.Open(directory);
                Interlocked.Increment(ref winners);
            }
            catch (ProjectLockedException)
            {
                Interlocked.Increment(ref refused);
            }

            both.SignalAndWait();
            project?.Dispose();
        })).ToList();
        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());

        await Assert.That((winners, refused)).IsEqualTo((1, 1));
        ProjectFixture.Delete(root);
    }

    [Test]
    public async Task A_writer_in_another_process_is_refused_until_that_process_dies()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "held.larik");
        Scenario.Run(directory);
        var host = ProjectFixture.StartHost("hold", directory);
        await ProjectFixture.Reached(host);

        await Assert.That(() => Project.Open(directory)).Throws<ProjectLockedException>();
        await ProjectFixture.Kill(host);
        using var project = Project.Open(directory);

        await Assert.That(project.ProjectId).IsEqualTo(Scenario.ProjectId);
        project.Dispose();
        ProjectFixture.Delete(root);
    }

    [Test]
    [Arguments("create:staged")]
    [Arguments("commit:before")]
    [Arguments("commit:after")]
    [Arguments("import:staged")]
    [Arguments("import:installed")]
    [Arguments("import:committed")]
    [Arguments("upgrade:staged")]
    [Arguments("upgrade:verified")]
    [Arguments("upgrade:swapped")]
    public async Task A_process_killed_at_a_phase_recovers_to_the_uninterrupted_result(string phase)
    {
        var root = ProjectFixture.NewRoot();
        var control = Path.Combine(root, "control.larik");
        var killed = Path.Combine(root, "killed.larik");
        Scenario.Run(control);

        var host = ProjectFixture.StartHost("run", killed, phase);
        await ProjectFixture.Reached(host);
        await ProjectFixture.Kill(host);
        Scenario.Run(killed);

        await Assert.That(ProjectFixture.Describe(killed)).IsEqualTo(ProjectFixture.Describe(control));
        ProjectFixture.Delete(root);
    }

    [Test]
    public async Task A_newer_schema_is_refused_without_changing_it()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "newer.larik");
        Scenario.Run(directory);
        var database = Path.Combine(directory, "project.sqlite");
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={database};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99";
            command.ExecuteNonQuery();
        }

        var before = File.ReadAllBytes(database);

        await Assert.That(() => Project.Open(directory)).Throws<UnsupportedProjectException>();
        await Assert.That(File.ReadAllBytes(database).SequenceEqual(before)).IsTrue();
        ProjectFixture.Delete(root);
    }
}
