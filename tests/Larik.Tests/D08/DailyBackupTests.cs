using Larik.Desktop;
using Larik.Storage;
using Larik.Tests.O11;
using Larik.Tests.P05;
using Larik.FaultHost;
using Microsoft.Extensions.Time.Testing;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.D08;

/// <summary>Daily backups that an open project makes without being asked.</summary>
public sealed class DailyBackupTests
{
    private static FakeTimeProvider Clock() => new(new DateTimeOffset(2030, 1, 1, 9, 0, 0, TimeSpan.Zero));

    private static IReadOnlyList<string> Daily(Workspace workspace) => workspace.Backups.ListDaily(workspace.ProjectId);

    [Test]
    public async Task An_open_project_is_backed_up_soon_and_again_only_when_it_changed()
    {
        var time = Clock();
        using var window = new Window(time);
        var workspace = window.Workspace;
        window.Type("First day.");
        await Assert.That(Daily(workspace).Count).IsEqualTo(0);

        time.Advance(TimeSpan.FromMinutes(1));
        // One asked for meanwhile waits for it, and both are kept.
        var manual = await workspace.BackupAsync(workspace.Backups);
        await Assert.That(File.Exists(manual)).IsTrue();
        await Eventually.IsAsync(() => workspace.LastBackup?.LastSuccess, time.GetUtcNow());
        var first = Daily(workspace).Single();
        var bytes = File.ReadAllBytes(first);

        // Nothing changed, on this day or the next.
        time.Advance(TimeSpan.FromHours(4));
        await workspace.BackupRunning;
        time.Advance(TimeSpan.FromDays(1));
        await workspace.BackupRunning;
        await Assert.That(Daily(workspace)).IsEquivalentTo(new[] { first });
        await Assert.That(File.ReadAllBytes(first)).IsEquivalentTo(bytes);

        // Text that is still being typed is in the backup.
        window.Type(" Second day.");
        time.Advance(TimeSpan.FromHours(4));
        await Eventually.IsAsync(() => Daily(workspace).Count, 2);
        await workspace.BackupRunning;
        var restored = Path.Combine(window.Root, "restored.larik");
        ProjectArchive.Restore(Daily(workspace)[^1], restored);
        using var copy = Workspace.Open(restored, window.Services);
        await Assert.That(copy.Stored(window.Desk.Document!.Value)).IsEqualTo("First day. Second day.");
    }

    [Test]
    public async Task Two_copies_of_one_project_keep_their_backups_apart()
    {
        var time = Clock();
        using var window = new Window(time);
        window.Type("The original.");
        time.Advance(TimeSpan.FromMinutes(1));
        await Eventually.IsAsync(() => Daily(window.Workspace).Count, 1);
        await window.Workspace.BackupRunning;
        var original = Daily(window.Workspace).Single();
        var bytes = File.ReadAllBytes(original);
        var restored = Path.Combine(window.Root, "restored.larik");
        ProjectArchive.Restore(original, restored);
        await window.Launcher.CloseAsync();

        window.Launcher.Open(restored);
        window.Type("The copy. ");
        time.Advance(TimeSpan.FromMinutes(1));

        await Eventually.IsAsync(() => Daily(window.Workspace).Count, 1);
        await window.Workspace.BackupRunning;
        await Assert.That(Daily(window.Workspace).Single()).IsNotEqualTo(original);
        await Assert.That(File.ReadAllBytes(original)).IsEquivalentTo(bytes);
    }

    [Test]
    public async Task A_backup_that_fails_is_told_and_tried_again()
    {
        var time = Clock();
        using var window = new Window(time);
        var workspace = window.Workspace;
        // A file where the folder has to be.
        var blocked = Path.Combine(workspace.PreferencesDirectory, "backups");
        File.WriteAllText(blocked, "");

        time.Advance(TimeSpan.FromMinutes(1));
        await Eventually.TrueAsync(() => window.Desk.Message.StartsWith("The daily backup failed:", StringComparison.Ordinal));
        await workspace.BackupRunning;
        window.Type("Writing goes on.");
        await Assert.That(await workspace.FlushAsync()).IsTrue();

        File.Delete(blocked);
        time.Advance(TimeSpan.FromHours(1));
        await Eventually.IsAsync(() => Daily(workspace).Count, 1);
        await workspace.BackupRunning;
        await Assert.That(workspace.LastBackup!.LastSuccess).IsEqualTo(time.GetUtcNow());
    }

    [Test]
    public async Task A_stopped_backup_leaves_the_good_one_and_nothing_else()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "p.larik");
        Scenario.Run(directory);
        var time = Clock();
        var backups = new Backups(Path.Combine(root, "backups"), time);
        using var project = Project.Open(directory);
        var good = backups.Daily(project)!;
        project.ImportOriginal(Guid.NewGuid(), [9, 9], "png");
        time.Advance(TimeSpan.FromDays(1));
        // What a killed one leaves is cleared by the next.
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(good)!, "2029-12-31.larik.zip.new.staging"));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(good)!, "2029-12-31.larik.zip.new.tmp"), "");
        File.Delete(good);
        await Assert.That(backups.Daily(project)).IsNotNull();
        var kept = Directory.GetFileSystemEntries(Path.GetDirectoryName(good)!);
        await Assert.That(kept.Length).IsEqualTo(1);

        File.Delete(kept[0]);
        await Assert.That(() => backups.Daily(project, new CancellationToken(canceled: true))).Throws<OperationCanceledException>();

        await Assert.That(Directory.GetFileSystemEntries(Path.GetDirectoryName(good)!)).IsEmpty();
        await Assert.That(backups.Status(project.ProjectId).LastError).IsNull();
        ProjectFixture.Delete(root);
    }

    [Test]
    public async Task Closing_in_the_middle_of_a_backup_keeps_the_text_and_frees_the_folder()
    {
        var time = Clock();
        using var window = new Window(time);
        var id = window.Desk.Document!.Value;
        window.Type(string.Concat(Enumerable.Repeat("Many words of a long scene. ", 20_000)));
        await window.Workspace.FlushAsync();
        time.Advance(TimeSpan.FromMinutes(1));
        window.Type("The end.");

        await window.Launcher.CloseAsync();

        await Assert.That(window.Launcher.Desk).IsNull();
        Directory.Move(window.Directory, window.Directory + ".moved");
        Directory.Move(window.Directory + ".moved", window.Directory);
        window.Launcher.Open(window.Directory);
        await Assert.That(window.Workspace.Stored(id)).EndsWith("The end.");
        time.Advance(TimeSpan.FromMinutes(1));
        await Eventually.IsAsync(() => Daily(window.Workspace).Count, 1);
        await window.Workspace.BackupRunning;
    }
}
