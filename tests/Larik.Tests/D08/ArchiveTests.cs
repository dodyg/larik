using System.IO.Compression;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.FaultHost;
using Larik.Storage;
using Larik.Tests.P05;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;

namespace Larik.Tests.D08;

public sealed class ArchiveTests
{
    private static string Zip(string root, Action<ZipArchive>? damage = null)
    {
        var directory = Path.Combine(root, "p.larik");
        Scenario.Run(directory);
        var archive = Path.Combine(root, "p.larik.zip");
        using (var project = Project.Open(directory))
        {
            project.ImportOriginal(Guid.NewGuid(), [1, 2, 3], "png");
            ProjectArchive.Create(project, archive);
        }

        if (damage is not null)
        {
            using var zip = ZipFile.Open(archive, ZipArchiveMode.Update);
            damage(zip);
        }

        return archive;
    }

    private static Rejection Write(Project project, string source)
    {
        var session = new ProjectSession(project, Scenario.Replayed(project), ActorRole.Owner);
        var state = session.State;
        return session.Execute(new ReplaceBodyCommand(
            ContractVersion.Current, Guid.NewGuid(), state.ProjectId, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow,
            state.Version, Scenario.DocumentId, source, Guid.NewGuid(), Engine.Revision(state, Scenario.DocumentId)));
    }

    [Test]
    public async Task A_restore_keeps_the_project_and_marks_a_new_copy()
    {
        var root = ProjectFixture.NewRoot();
        var archive = Zip(root);
        var (first, second) = (Path.Combine(root, "a.larik"), Path.Combine(root, "b.larik"));

        ProjectArchive.Restore(archive, first);
        ProjectArchive.Restore(archive, second);

        using var original = Project.Open(Path.Combine(root, "p.larik"));
        using var restored = Project.Open(first);
        using var other = Project.Open(second);
        await Assert.That(restored.ProjectId).IsEqualTo(original.ProjectId);
        await Assert.That(restored.ReadSources()[Scenario.DocumentId]).IsEqualTo(original.ReadSources()[Scenario.DocumentId]);
        await Assert.That(restored.Originals).IsEquivalentTo(original.Originals);
        await Assert.That(restored.CopyId).IsNotEqualTo(original.CopyId);
        await Assert.That(restored.CopyId).IsNotEqualTo(other.CopyId);
        await Assert.That(Write(restored, "written in the copy")).IsEqualTo(Rejection.None);
    }

    [Test]
    public async Task A_duplicate_is_a_new_project_with_the_same_documents_and_a_new_baseline()
    {
        var root = ProjectFixture.NewRoot();
        var archive = Zip(root);
        var destination = Path.Combine(root, "fork.larik");

        ProjectArchive.Duplicate(archive, destination);

        using var original = Project.Open(Path.Combine(root, "p.larik"));
        using (var fork = Project.Open(destination))
        {
            await Assert.That(fork.ProjectId).IsNotEqualTo(original.ProjectId);
            await Assert.That(fork.ReadBatches()).IsEmpty();
            await Assert.That(fork.ReadSources()[Scenario.DocumentId]).IsEqualTo(original.ReadSources()[Scenario.DocumentId]);
            await Assert.That(fork.ReadCheckpoint()!.ProjectId).IsEqualTo(fork.ProjectId);
            await Assert.That(Write(fork, "diverged")).IsEqualTo(Rejection.None);
        }

        using var reopened = Project.Open(destination);
        await Assert.That(Engine.Source(Scenario.Replayed(reopened), Scenario.DocumentId)).IsEqualTo("diverged");
        await Assert.That(original.ReadSources()[Scenario.DocumentId]).IsNotEqualTo("diverged");
    }

    [Test]
    public async Task An_archive_is_made_and_restored_where_paths_pass_the_old_windows_limit()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "p.larik");
        Scenario.Run(directory);
        var deep = Path.Combine(root, new string('a', 100), new string('b', 100));
        Directory.CreateDirectory(deep);
        var archive = Path.Combine(deep, "p.larik.zip");
        using (var project = Project.Open(directory))
        {
            ProjectArchive.Create(project, archive);
        }

        var destination = Path.Combine(deep, "r.larik");
        ProjectArchive.Restore(archive, destination);
        using var restored = Project.Open(destination);
        await Assert.That(restored.ReadSources()[Scenario.DocumentId]).IsNotEmpty();
    }

    [Test]
    [Arguments("../escape.txt")]
    [Arguments("PROJECT.SQLITE")]
    [Arguments("intents/queued.json")]
    public async Task An_entry_a_project_cannot_contain_is_refused_before_anything_is_written(string name)
    {
        var root = ProjectFixture.NewRoot();
        var archive = Zip(root, zip => zip.CreateEntry(name));
        var destination = Path.Combine(root, "r.larik");

        await Assert.That(() => ProjectArchive.Restore(archive, destination)).Throws<InvalidDataException>();
        await Assert.That(Directory.Exists(destination)).IsFalse();
        await Assert.That(Directory.GetDirectories(root, "*.staging")).IsEmpty();
    }

    [Test]
    public async Task A_link_entry_and_a_changed_file_are_refused()
    {
        var linked = ProjectFixture.NewRoot();
        var link = Zip(linked, zip => zip.GetEntry("manifest.json")!.ExternalAttributes = unchecked((int)0xA1FF0000));
        var changed = ProjectFixture.NewRoot();
        var tampered = Zip(changed, zip =>
        {
            var name = zip.Entries.First(entry => entry.FullName.StartsWith("assets/", StringComparison.Ordinal)).FullName;
            zip.GetEntry(name)!.Delete();
            using var stream = zip.CreateEntry(name).Open();
            stream.Write([1, 2, 4]);
        });

        await Assert.That(() => ProjectArchive.Restore(link, Path.Combine(linked, "r.larik"))).Throws<InvalidDataException>();
        await Assert.That(() => ProjectArchive.Restore(tampered, Path.Combine(changed, "r.larik"))).Throws<InvalidDataException>();
    }

    [Test]
    public async Task Seven_changed_days_are_kept_apart_from_manual_copies()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "p.larik");
        Scenario.Run(directory);
        var time = new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var backups = new Backups(Path.Combine(root, "backups"), time);
        using var project = Project.Open(directory);
        var manual = backups.Manual(project);

        for (var day = 0; day < 10; day++)
        {
            await Assert.That(Write(project, $"day {day}")).IsEqualTo(Rejection.None);
            await Assert.That(backups.Daily(project)).IsNotNull();
            // Unchanged since the last one, so nothing new is made that day or the next.
            await Assert.That(backups.Daily(project)).IsNull();
            time.Advance(TimeSpan.FromDays(1));
            await Assert.That(backups.Daily(project)).IsNull();
        }

        var daily = backups.ListDaily(project.ProjectId);
        await Assert.That(daily.Count).IsEqualTo(7);
        await Assert.That(Path.GetFileName(daily[0])).IsEqualTo("2030-01-04.larik.zip");
        await Assert.That(File.Exists(manual)).IsTrue();
        await Assert.That(backups.Status(project.ProjectId).LastSuccessPath).IsEqualTo(daily[^1]);
    }

    [Test]
    public async Task A_failed_backup_removes_no_good_one_and_is_reported()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "p.larik");
        Scenario.Run(directory);
        var time = new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var backups = new Backups(Path.Combine(root, "backups"), time);
        using var project = Project.Open(directory);
        var digest = project.ImportOriginal(Guid.NewGuid(), [9, 9], "png");
        for (var day = 0; day < 7; day++)
        {
            Write(project, $"day {day}");
            backups.Daily(project);
            time.Advance(TimeSpan.FromDays(1));
        }

        var good = backups.ListDaily(project.ProjectId);
        File.WriteAllBytes(Path.Combine(directory, "assets", "originals", $"{digest}.png"), [0]);
        Write(project, "after damage");

        await Assert.That(() => backups.Daily(project)).Throws<InvalidDataException>();
        await Assert.That(backups.ListDaily(project.ProjectId)).IsEquivalentTo(good);
        var status = backups.Status(project.ProjectId);
        await Assert.That(status.LastError).IsNotNull();
        await Assert.That(status.LastSuccessPath).IsEqualTo(good[^1]);
    }

    [Test]
    public async Task A_backup_folder_inside_the_project_is_refused()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "p.larik");
        Scenario.Run(directory);
        using var project = Project.Open(directory);

        await Assert.That(() => new Backups(Path.Combine(directory, "backups"), TimeProvider.System).Manual(project))
            .Throws<IOException>();
    }
}
