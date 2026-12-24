using System.Text;
using Larik.Application;
using Larik.FaultHost;
using Larik.Storage;
using Larik.Tests.P05;
using Microsoft.Data.Sqlite;

namespace Larik.Tests.D02;

public sealed class IntentTests
{
    private static readonly byte[] Bytes = Encoding.UTF8.GetBytes("synthetic original bytes\n");

    private static string Digest => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Bytes));

    private static string Original(string directory) => Path.Combine(directory, "assets", "originals", Digest + ".txt");

    private static string NewProject(string root)
    {
        var directory = Path.Combine(root, "p.larik");
        Project.Create(directory, Scenario.ProjectId, Scenario.RootId).Dispose();
        return directory;
    }

    /// <summary>Nothing of a finished or abandoned operation may stay beside the project.</summary>
    private static string Beside(string root) => string.Join(",", Directory.EnumerateFileSystemEntries(root, "*", SearchOption.TopDirectoryOnly)
        .Concat(Directory.Exists(Path.Combine(root, ".larik-intents")) ? Directory.EnumerateFiles(Path.Combine(root, ".larik-intents")) : [])
        .Select(path => Path.GetFileName(path))
        .Where(name => name != ".larik-intents")
        .Order(StringComparer.Ordinal));

    [Test]
    [Arguments("create:planned")]
    [Arguments("create:staged")]
    [Arguments("create:verified")]
    [Arguments("create:installed")]
    [Arguments("import:planned")]
    [Arguments("import:staged")]
    [Arguments("import:verified")]
    [Arguments("import:installed")]
    [Arguments("import:committed")]
    [Arguments("upgrade:planned")]
    [Arguments("upgrade:staged")]
    [Arguments("upgrade:verified")]
    [Arguments("upgrade:swapped")]
    public async Task Every_crash_point_recovers_to_the_control_and_leaves_no_temporaries(string phase)
    {
        var root = ProjectFixture.NewRoot();
        var controlRoot = Path.Combine(root, "control");
        var killedRoot = Path.Combine(root, "killed");
        Directory.CreateDirectory(controlRoot);
        Directory.CreateDirectory(killedRoot);
        var control = Path.Combine(controlRoot, "p.larik");
        var killed = Path.Combine(killedRoot, "p.larik");
        Scenario.Run(control);

        var host = ProjectFixture.StartHost("run", killed, phase);
        await ProjectFixture.Reached(host);
        await ProjectFixture.Kill(host);
        Scenario.Run(killed);

        await Assert.That(ProjectFixture.Describe(killed)).IsEqualTo(ProjectFixture.Describe(control));
        await Assert.That(Beside(killedRoot)).IsEqualTo(Beside(controlRoot));
        ProjectFixture.Delete(root);
    }

    [Test]
    public async Task The_intent_is_on_disk_with_relative_paths_and_digest_before_any_file_changes()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        var seen = "";
        using (var project = Project.Open(directory, phase =>
        {
            if (phase == "import:planned")
            {
                var intent = File.ReadAllText(Directory.GetFiles(Path.Combine(directory, "intents")).Single());
                seen = $"{intent}|staged={Directory.Exists(Path.Combine(directory, "staging"))}|{File.Exists(Original(directory))}";
            }
        }))
        {
            project.ImportOriginal(Guid.NewGuid(), Bytes, "txt");
        }

        await Assert.That(seen).Contains(Digest).And.Contains("assets/originals/").And.Contains("staging/")
            .And.EndsWith("|staged=False|False");
        await Assert.That(seen).DoesNotContain(root.Replace("\\", "\\\\"));
        ProjectFixture.Delete(root);
    }

    [Test]
    public async Task A_receipt_answers_a_retry_and_refuses_a_different_one()
    {
        var root = ProjectFixture.NewRoot();
        using var project = Project.Open(NewProject(root));
        var intent = Guid.NewGuid();
        project.ImportOriginal(intent, Bytes, "txt");
        var written = File.GetLastWriteTimeUtc(Original(project.Location));

        await Assert.That(project.ImportOriginal(intent, Bytes, "txt")).IsEqualTo(Digest);
        await Assert.That(File.GetLastWriteTimeUtc(Original(project.Location))).IsEqualTo(written);
        await Assert.That(() => project.ImportOriginal(intent, [1, 2, 3], "txt")).Throws<IntentConflictException>();
        await Assert.That(Directory.GetFiles(Path.Combine(project.Location, "staging"))).IsEmpty();
    }

    [Test]
    public async Task Removal_is_logical_first_and_the_file_waits_for_pins_and_references()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        using var project = Project.Open(directory);
        project.ImportOriginal(Guid.NewGuid(), Bytes, "txt");

        using (project.Pin())
        {
            project.RemoveOriginal(Guid.NewGuid(), Digest);
            await Assert.That(project.Originals).IsEmpty();
            await Assert.That(project.Reclaim()).IsEqualTo(0);
            await Assert.That(File.Exists(Original(directory))).IsTrue();
        }

        await Assert.That(project.Reclaim()).IsEqualTo(1);
        await Assert.That(File.Exists(Original(directory))).IsFalse();
    }

    [Test]
    public async Task A_file_still_named_by_history_is_kept()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "p.larik");
        Scenario.Run(directory);
        using var project = Project.Open(directory);
        var session = new ProjectSession(project, Scenario.Replayed(project), Larik.Contracts.ActorRole.Owner);
        session.Execute(Scenario.Replace(session.State, Guid.NewGuid(), $"![figure](asset://{Digest})\n"));
        session.Execute(Scenario.Replace(session.State, Guid.NewGuid(), "no longer shown\n"));

        project.RemoveOriginal(Guid.NewGuid(), Digest);

        await Assert.That(project.Reclaim()).IsEqualTo(0);
        await Assert.That(File.Exists(Original(directory))).IsTrue();
    }

    [Test]
    public async Task An_archive_carries_every_retained_original()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        var archive = Path.Combine(root, "p.zip");
        using (var project = Project.Open(directory))
        {
            project.ImportOriginal(Guid.NewGuid(), Bytes, "txt");
            using var pin = project.Pin();
            project.RemoveOriginal(Guid.NewGuid(), Digest);
            ProjectArchive.Create(project, archive);
        }

        var restored = Path.Combine(root, "restored.larik");
        ProjectArchive.Restore(archive, restored);

        await Assert.That(File.Exists(Original(restored))).IsTrue();
        ProjectFixture.Delete(root);
    }

    [Test]
    public async Task A_kill_after_logical_removal_keeps_the_record_and_finishes_later()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        using (var project = Project.Open(directory))
        {
            project.ImportOriginal(Guid.NewGuid(), Bytes, "txt");
        }

        var host = ProjectFixture.StartHost("remove", directory, "delete:committed", Digest);
        await ProjectFixture.Reached(host);
        await ProjectFixture.Kill(host);
        await Assert.That(File.Exists(Original(directory))).IsTrue();

        using var reopened = Project.Open(directory);
        await Assert.That(reopened.Originals).IsEmpty();
        await Assert.That(File.Exists(Original(directory))).IsFalse();
    }

    [Test]
    public async Task A_destination_beside_a_staged_copy_keeps_both()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "p.larik");
        var host = ProjectFixture.StartHost("run", directory, "create:verified");
        await ProjectFixture.Reached(host);
        await ProjectFixture.Kill(host);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "someone-elses.txt"), "keep");

        await Assert.That(() => Project.Create(directory, Scenario.ProjectId, Scenario.RootId)).Throws<AmbiguousInstallException>();
        await Assert.That(File.ReadAllText(Path.Combine(directory, "someone-elses.txt"))).IsEqualTo("keep");
        await Assert.That(Directory.GetDirectories(root, "*.staging")).Count().IsEqualTo(1);
    }

    [Test]
    public async Task A_verified_copy_that_changed_is_preserved()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "p.larik");
        var host = ProjectFixture.StartHost("run", directory, "create:verified");
        await ProjectFixture.Reached(host);
        await ProjectFixture.Kill(host);
        var staging = Directory.GetDirectories(root, "*.staging").Single();
        File.AppendAllText(Path.Combine(staging, "manifest.json"), " ");

        await Assert.That(() => Project.Create(directory, Scenario.ProjectId, Scenario.RootId)).Throws<AmbiguousInstallException>();
        await Assert.That(Directory.Exists(staging)).IsTrue();
        await Assert.That(Directory.Exists(directory)).IsFalse();
    }

    [Test]
    public async Task A_database_lost_during_the_swap_comes_back_from_the_complete_copy()
    {
        var root = ProjectFixture.NewRoot();
        var control = Path.Combine(root, "control.larik");
        Scenario.Run(control);
        var directory = Path.Combine(root, "p.larik");
        var host = ProjectFixture.StartHost("run", directory, "upgrade:verified");
        await ProjectFixture.Reached(host);
        await ProjectFixture.Kill(host);
        // What a replacement that stopped halfway leaves: the old database renamed, none in place.
        // The last clean close checkpoints the log into the database and removes it, as the swap does.
        // The killed process's handles can outlive it for a moment, so both steps retry briefly.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using (var connection = new SqliteConnection($"Data Source={Path.Combine(directory, "project.sqlite")};Pooling=False"))
                {
                    connection.Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
                    command.ExecuteNonQuery();
                }

                File.Move(Path.Combine(directory, "project.sqlite"), Path.Combine(directory, "project.sqlite.v1.bak"));
                break;
            }
            catch (Exception error) when ((error is IOException or SqliteException) && attempt < 80)
            {
                await Task.Delay(25);
            }
        }

        var log = new FileInfo(Path.Combine(directory, "project.sqlite-wal"));
        await Assert.That(log.Exists ? log.Length : 0L).IsEqualTo(0L);
        using (Project.Open(directory))
        {
        }

        Scenario.Run(directory);
        await Assert.That(ProjectFixture.Describe(directory)).IsEqualTo(ProjectFixture.Describe(control));
        ProjectFixture.Delete(root);
    }

    [Test]
    public async Task An_intent_that_points_outside_the_project_touches_nothing()
    {
        var root = ProjectFixture.NewRoot();
        var directory = NewProject(root);
        var victim = Path.Combine(root, "victim.txt");
        File.WriteAllText(victim, "keep");
        var id = Guid.NewGuid();
        Directory.CreateDirectory(Path.Combine(directory, "intents"));
        File.WriteAllText(
            Path.Combine(directory, "intents", $"{id:N}.json"),
            $$"""{"id":"{{id}}","type":"import","phase":"staging","files":[{"staged":"../victim.txt","target":"../victim.txt","sha256":"00"}]}""");

        using var project = Project.Open(directory);

        await Assert.That(File.ReadAllText(victim)).IsEqualTo("keep");
        await Assert.That(project.RecoveryNotes).Count().IsEqualTo(1);
        await Assert.That(Directory.GetFiles(Path.Combine(directory, "intents"))).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments("restore:staged")]
    [Arguments("restore:verified")]
    [Arguments("restore:installed")]
    public async Task A_killed_restore_can_be_run_again(string phase)
    {
        var root = ProjectFixture.NewRoot();
        var source = Path.Combine(root, "source.larik");
        Scenario.Run(source);
        var archive = Path.Combine(root, "source.larik.zip");
        using (var project = Project.Open(source))
        {
            ProjectArchive.Create(project, archive);
        }

        var destination = Path.Combine(root, "restored.larik");
        var host = ProjectFixture.StartHost("restore", destination, phase, archive);
        await ProjectFixture.Reached(host);
        await ProjectFixture.Kill(host);
        if (!Directory.Exists(destination))
        {
            ProjectArchive.Restore(archive, destination);
        }

        await Assert.That(ProjectFixture.Describe(destination)).IsEqualTo(ProjectFixture.Describe(source));
        await Assert.That(Directory.GetDirectories(root, "*.staging")).IsEmpty();
        ProjectFixture.Delete(root);
    }
}
