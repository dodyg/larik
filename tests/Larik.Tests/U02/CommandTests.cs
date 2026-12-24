using Larik.Application;
using Larik.Contracts;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U02;

public sealed class CommandTests
{
    private static CommandBar Bar(Window window) => new(window.Desk, window.Launcher);

    [Test]
    public async Task Undo_and_redo_reverse_the_newest_structural_action_or_say_there_is_none()
    {
        using var window = new Window();
        var bar = Bar(window);
        var scene = window.Node("Scene 1");
        window.Workspace.Rename(scene, "Arrival");

        await bar.UndoAsync();
        await Assert.That(window.Workspace.Nodes.Single(n => n.NodeId == scene).Title).IsEqualTo("Scene 1");
        await bar.RedoAsync();
        await Assert.That(window.Workspace.Nodes.Single(n => n.NodeId == scene).Title).IsEqualTo("Arrival");
        await bar.RedoAsync();
        await Assert.That(window.Desk.Message).IsEqualTo("There is nothing to redo.");
    }

    [Test]
    public async Task Export_leaves_out_what_was_chosen_and_asks_before_replacing()
    {
        using var window = new Window();
        var bar = Bar(window);
        window.Type("Kept words.");
        var other = window.Workspace.AddItem(window.Node("Chapter 1"), NodeKinds.Document, "Cut").Node;
        window.Workspace.Replace(other, "Left out words.");
        window.Desk.Select(other);
        bar.ToggleLeftOut();
        var path = Path.Combine(window.Root, "out.md");
        File.WriteAllText(path, "old file");

        window.Choices.Answers.Enqueue(path);
        await bar.ExportAsync();
        await Assert.That(window.Desk.Question).IsNotNull();
        await window.Desk.AnswerAsync(false);
        await Assert.That(File.ReadAllText(path)).IsEqualTo("old file");

        window.Choices.Answers.Enqueue(path);
        await bar.ExportAsync();
        await window.Desk.AnswerAsync(true);
        var written = File.ReadAllText(path);
        await Assert.That(written).Contains("Kept words.").And.DoesNotContain("Left out words.");

        window.Choices.Answers.Enqueue(Path.Combine(window.Root, "out.txt"));
        await bar.ExportAsync();
        await Assert.That(window.Desk.Message).StartsWith("Not exported:");
    }

    [Test]
    public async Task A_backup_restores_into_a_new_folder_and_opens()
    {
        using var window = new Window();
        var bar = Bar(window);
        window.Type("Backed up words.");
        var scene = window.Desk.Document!.Value;
        await bar.BackupAsync();
        var archive = Directory.GetFiles(window.Root, "*.larik.zip", SearchOption.AllDirectories).Single();
        var target = Directory.CreateDirectory(Path.Combine(window.Root, "restored")).FullName;

        window.Choices.Answers.Enqueue(archive);
        window.Choices.Answers.Enqueue(target);
        await bar.RestoreAsync();
        var restored = Directory.GetDirectories(target, "*.larik").Single();
        window.Choices.Answers.Enqueue(archive);
        window.Choices.Answers.Enqueue(target);
        await bar.RestoreAsync();
        await Assert.That(window.Desk.Message).Contains("exists already");

        await window.Launcher.CloseAsync();
        window.Launcher.Open(restored);
        await Assert.That(window.Workspace.Stored(scene)).IsEqualTo("Backed up words.");
    }

    [Test]
    public async Task A_failed_save_is_shown_copied_out_and_retried()
    {
        using var window = new Window();
        var bar = Bar(window);
        await bar.SaveCopyAsync();
        await Assert.That(window.Desk.Message).StartsWith("Everything is saved");

        window.Workspace.Rename(window.Node("Scene 1"), "Arrival");
        window.DiskFull = true;
        window.Type("Not on disk.");
        await window.Workspace.FlushAsync();
        await Assert.That(bar.SaveState).StartsWith("Not saved:");

        // A change to the project waits for the save, and typing can be taken back and put back meanwhile.
        await Assert.That(await window.Workspace.UndoAsync(window.Workspace.Undoable[0].ActionId)).IsEqualTo(Rejection.StaleRevision);
        await bar.UndoAsync();
        await bar.RedoAsync();

        var copies = Directory.CreateDirectory(Path.Combine(window.Root, "copies")).FullName;
        window.Choices.Answers.Enqueue(copies);
        await bar.SaveCopyAsync();
        await Assert.That(File.ReadAllText(Directory.GetFiles(copies, "*.md", SearchOption.AllDirectories).Single()))
            .IsEqualTo("Not on disk.");

        window.DiskFull = false;
        bar.Retry();
        await Assert.That(await window.Workspace.FlushAsync()).IsTrue();
        await Assert.That(bar.SaveState).IsEqualTo(nameof(SaveStatus.Saved));
    }
}
