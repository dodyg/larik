using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

public sealed class RenameProjectTests
{
    [Test]
    public async Task A_renamed_project_keeps_its_text_history_and_place()
    {
        using var window = new Window();
        window.Type("Salt and rope.");
        window.Desk.Report(window.Workspace.Rename(window.Node("Scene 1"), "Arrival"));
        window.Desk.Left!.Controller.Selection = new(new Goo.TextPosition(5), new Goo.TextPosition(5));
        var (document, replica) = (window.Desk.Document, window.Workspace.ReplicaId);
        var bar = new CommandBar(window.Desk, window.Launcher);

        bar.StartRename();
        await Assert.That((bar.Renaming, bar.ProjectName)).IsEqualTo((true, "Book"));
        bar.ProjectName = " Harbour ";
        await bar.FinishRenameAsync(keep: true);

        await Assert.That((bar.Renaming, window.Workspace.Name)).IsEqualTo((false, "Harbour"));
        await Assert.That(Directory.Exists(window.Directory)).IsFalse();
        await Assert.That(File.Exists(Path.Combine(window.Root, "Harbour.larik", "project.sqlite"))).IsTrue();
        await Assert.That(window.Desk.Document).IsEqualTo(document);
        await Assert.That(window.Workspace.Current(document!.Value)).IsEqualTo("Salt and rope.");
        await Assert.That(window.Desk.Left!.Controller.Selection.Active.Offset).IsEqualTo(5);
        await Assert.That(window.Workspace.Undoable.Count).IsGreaterThan(0);
        // It is the same copy in another place, so it stays the same replica.
        await Assert.That(window.Workspace.ReplicaId).IsEqualTo(replica);

        // Only the case of the letters may differ too.
        await window.Launcher.RenameAsync("harbour");
        await Assert.That(window.Workspace.Name).IsEqualTo("harbour");
    }

    [Test]
    public async Task A_name_that_is_taken_or_unusable_leaves_the_project_open_as_it_was()
    {
        using var window = new Window();
        var taken = Directory.CreateDirectory(Path.Combine(window.Root, "Taken.larik")).FullName;
        var workspace = window.Workspace;
        foreach (var (name, why) in new[] { ("Taken", "exists already"), ("a/b", "usable as a folder name"), ("  ", "usable as a folder name") })
        {
            await window.Launcher.RenameAsync(name);
            await Assert.That(window.Desk.Message).Contains(why);
            await Assert.That(window.Workspace).IsSameReferenceAs(workspace);
        }

        await Assert.That(Directory.GetFileSystemEntries(taken)).IsEmpty();
        await window.Launcher.RenameAsync("Book");
        await Assert.That(window.Workspace).IsSameReferenceAs(workspace);
    }

    [Test]
    public async Task Text_that_cannot_be_saved_or_a_folder_in_use_stops_the_renaming()
    {
        using var window = new Window();
        window.DiskFull = true;
        window.Type("Unsaved.");
        await window.Launcher.RenameAsync("Harbour");
        await Assert.That((window.Workspace.Name, window.Workspace.Current(window.Desk.Document!.Value))).IsEqualTo(("Book", "Unsaved."));
        window.DiskFull = false;
        window.Workspace.RetrySaves();
        await window.Workspace.FlushAsync();

        var held = Path.Combine(window.Directory, "held.txt");
        using (new FileStream(held, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await window.Launcher.RenameAsync("Harbour");
        }

        await Assert.That(window.Workspace.Name).IsEqualTo("Book");
        await Assert.That(window.Desk.Message).Contains("Not renamed");
        await Assert.That(window.Workspace.Current(window.Desk.Document!.Value)).IsEqualTo("Unsaved.");
    }
}
