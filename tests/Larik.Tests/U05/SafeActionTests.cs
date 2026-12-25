using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>What was written must survive a failed action, a change of place and closing the window.</summary>
public sealed class SafeActionTests
{
    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 400 && !done(); i++)
        {
            await Task.Delay(10);
        }

        await Assert.That(done()).IsTrue();
    }

    [Test]
    public async Task PUB_04_a_failed_export_offers_another_place_and_writes_there()
    {
        using var window = new Window();
        window.Type("Kept words.");
        var bar = new CommandBar(window.Desk, window.Launcher);
        var good = Path.Combine(window.Root, "good.md");

        window.Choices.Answers.Enqueue(Path.Combine(window.Root, "no such folder", "out.md"));
        await bar.ExportAsync();
        await Assert.That(window.Desk.Message).StartsWith("Not exported:");
        await Assert.That(window.Desk.Question?.Confirm).IsEqualTo("Choose another place");

        window.Choices.Answers.Enqueue(good);
        await window.Desk.AnswerAsync(true);
        await Assert.That(File.ReadAllText(good)).Contains("Kept words.");
        await Assert.That(window.Desk.Question).IsNull();
    }

    [Test]
    public async Task An_export_that_cannot_replace_a_locked_file_keeps_it_and_offers_another_place()
    {
        using var window = new Window();
        window.Type("Kept words.");
        var path = Path.Combine(window.Root, "out.docx");
        File.WriteAllText(path, "old file");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            window.Choices.Answers.Enqueue(path);
            await new PreviewView(window.Desk).ExportWordAsync();
            await Assert.That(window.Desk.Question?.Confirm).IsEqualTo("Choose another place");
        }

        await Assert.That(File.ReadAllText(path)).IsEqualTo("old file");
    }

    [Test]
    public async Task A_name_without_an_ending_gets_one_and_still_asks_before_replacing()
    {
        using var window = new Window();
        window.Type("Kept words.");
        File.WriteAllText(Path.Combine(window.Root, "out.docx"), "old file");
        window.Choices.Answers.Enqueue(Path.Combine(window.Root, "out"));
        await new PreviewView(window.Desk).ExportWordAsync();
        await Assert.That(window.Desk.Question?.Confirm).IsEqualTo("Replace");
        await window.Desk.AnswerAsync(false);
        await Assert.That(File.ReadAllText(Path.Combine(window.Root, "out.docx"))).IsEqualTo("old file");

        window.Choices.Answers.Enqueue(Path.Combine(window.Root, "fresh"));
        await new CommandBar(window.Desk, window.Launcher).ExportAsync();
        await Assert.That(File.Exists(Path.Combine(window.Root, "fresh.md"))).IsTrue();
    }

    [Test]
    public async Task A_private_session_leaves_the_places_marked_before_it()
    {
        using var window = new Window();
        var navigator = new Navigator(window.Desk, window.Workspace.PreferencesDirectory);
        var (first, second) = (window.Desk.Document!.Value, window.Workspace.CreateDocument("Second"));
        navigator.Run("bookmark");
        navigator.Run("pin");
        navigator.SetPrivate(true);
        window.Desk.Select(second);
        navigator.Run("bookmark");
        navigator.Run("pin");
        navigator.SetLocale("id");

        var later = new Navigator(window.Desk, window.Workspace.PreferencesDirectory);
        await Assert.That(later.Bookmarks.Select(b => b.Document)).IsEquivalentTo([first]);
        await Assert.That(later.Pinned).IsEquivalentTo([first]);
        navigator.SetPrivate(false);
        await Assert.That(navigator.Pinned).IsEquivalentTo([first]);
    }

    [Test]
    public async Task Clearing_the_history_asks_first()
    {
        using var window = new Window();
        var navigator = new Navigator(window.Desk, window.Workspace.PreferencesDirectory);
        navigator.Run("bookmark");
        navigator.RequestForget();
        await Assert.That(window.Desk.Question!.Destructive).IsTrue();
        await window.Desk.AnswerAsync(false);
        await Assert.That(navigator.Bookmarks.Count).IsEqualTo(1);
        navigator.RequestForget();
        await window.Desk.AnswerAsync(true);
        await Assert.That(navigator.Bookmarks).IsEmpty();
    }

    [Test]
    public async Task A_comment_being_written_survives_what_is_done_to_other_threads()
    {
        using var window = new Window();
        var view = new ReviseView(window.Desk);
        window.Type("Salt and rope.");
        window.Desk.Left!.Controller.Selection = new(new Goo.TextPosition(0), new Goo.TextPosition(4));
        view.Comment = "Why salt?";
        await view.CommentAsync();
        await Assert.That(view.Comment).IsEqualTo("");

        view.Comment = "Half a thought";
        var thread = view.Threads.Single();
        view.StartReply(thread.ThreadId);
        view.Reply = "For the ropes.";
        await view.AssignAsync(thread);
        await Assert.That(view.Reply).IsEqualTo("For the ropes.");
        await view.ReplyAsync(thread.ThreadId);
        await view.ResolveAsync(view.Threads.Single());
        await Assert.That(view.Threads.Single().Comments.Count).IsEqualTo(2);
        await Assert.That((view.Comment, view.Reply)).IsEqualTo(("Half a thought", ""));
    }

    [Test]
    public async Task Details_in_the_boxes_are_kept_when_another_item_is_chosen_or_the_project_closes()
    {
        using var window = new Window();
        var view = new ReviseView(window.Desk);
        var (scene, chapter) = (window.Node("Scene 1"), window.Node("Chapter 1"));
        window.Desk.Select(scene);
        view.LoadDetails();
        (view.Synopsis, view.Target) = ("They arrive.", "many");
        window.Desk.Select(chapter);
        view.LoadDetails();
        await Assert.That(window.Workspace.Nodes.Single(n => n.NodeId == scene).Details!.Synopsis).IsEqualTo("They arrive.");
        await Assert.That(view.Synopsis).IsEqualTo("");

        view.Synopsis = "The first day.";
        await window.ReopenAsync();
        await Assert.That(window.Workspace.Nodes.Single(n => n.NodeId == chapter).Details!.Synopsis).IsEqualTo("The first day.");
    }

    [Test]
    public async Task Setting_one_field_keeps_what_is_typed_into_another()
    {
        using var window = new Window();
        window.Type("---\nlanguage: en\nstatus: draft\n---\n\nText.\n");
        var inspector = window.Desk.Inspector!;
        var block = inspector.Blocks.Single();
        var box = inspector.Box(0, block.Fields[1]);
        box.Execute(new Goo.TextCommand(Goo.TextCommandKind.SelectAll, false));
        box.Execute(new Goo.TextCommand(Goo.TextCommandKind.Paste, false) { Text = "final" });
        inspector.Propose(block.Line, block.Fields[0].Key, ["id"]);
        await Assert.That(inspector.Commit()).IsTrue();
        await Assert.That(inspector.Box(0, inspector.Blocks.Single().Fields[1]).Document.GetText()).IsEqualTo("final");
    }

    [Test]
    public async Task Closing_the_window_saves_first_and_closes_once()
    {
        using var window = new Window();
        window.Type("Last words.");
        var (scene, closed) = (window.Desk.Document!.Value, 0);
        await Assert.That(window.Launcher.MayLeave(() => closed++)).IsFalse();
        window.Launcher.MayLeave(() => closed++);
        await Until(() => closed > 0);
        await Assert.That(window.Launcher.Desk).IsNull();
        await Assert.That(window.Launcher.MayLeave(() => closed++)).IsTrue();
        await Assert.That(closed).IsEqualTo(1);

        window.Launcher.Open(window.Directory);
        await Assert.That(window.Workspace.Current(scene)).IsEqualTo("Last words.");
    }

    [Test]
    public async Task Closing_with_a_full_disk_stays_open_and_offers_a_copy()
    {
        using var window = new Window();
        window.DiskFull = true;
        window.Type("Last words.");
        var closed = 0;
        window.Launcher.MayLeave(() => closed++);
        await Until(() => window.Launcher.Desk?.Question is not null);
        await window.Desk.AnswerAsync(false);
        await Assert.That(closed).IsEqualTo(0);
        await Assert.That(window.Workspace.HasUnsaved).IsTrue();

        window.Launcher.MayLeave(() => closed++);
        await Until(() => window.Launcher.Desk?.Question is not null);
        var place = Directory.CreateDirectory(Path.Combine(window.Root, "copy")).FullName;
        window.Choices.Answers.Enqueue(place);
        await window.Desk.AnswerAsync(true);
        await Assert.That(closed).IsEqualTo(1);
        await Assert.That(File.ReadAllText(Directory.GetFiles(place, "*.md", SearchOption.AllDirectories).Single())).IsEqualTo("Last words.");
    }

    [Test]
    public async Task A_damaged_project_says_so_and_is_let_go_of()
    {
        using var window = new Window();
        await window.Launcher.CloseAsync();
        var database = Path.Combine(window.Directory, "project.sqlite");
        var bytes = File.ReadAllBytes(database);
        bytes.AsSpan(0, 4096).Fill(7);
        File.WriteAllBytes(database, bytes);

        window.Launcher.Open(window.Directory);
        await Assert.That(window.Launcher.Desk).IsNull();
        await Assert.That(window.Launcher.Message).Contains("damaged").And.Contains("backup");
        // Nothing holds on to it, so it can be moved away.
        Directory.Move(window.Directory, window.Directory + "-away");
    }

    [Test]
    public async Task Deleting_for_good_takes_the_words_out_of_the_search_index()
    {
        using var window = new Window();
        var scene = window.Workspace.CreateDocument("Second");
        window.Workspace.Replace(scene, "zanzibarmarker\n");
        await window.Workspace.FlushAsync();
        bool Holds(string file)
        {
            try
            {
                // Shared, so that looking does not stop the file from being erased.
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, System.Text.Encoding.Latin1);
                return reader.ReadToEnd().Contains("zanzibarmarker", StringComparison.Ordinal);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Being erased just now. It counts as there until it can be seen to be gone.
                return File.Exists(file);
            }
        }

        bool Written() => Directory.EnumerateFiles(window.Root, "*", SearchOption.AllDirectories)
            .Where(f => f.Contains("search", StringComparison.OrdinalIgnoreCase))
            .Any(Holds);
        await Assert.That(window.Workspace.Index.Search(window.Workspace.CaptureSearchable()(), "zanzibarmarker", Larik.Search.SearchScope.Project).Count).IsEqualTo(1);
        await Assert.That(Written()).IsTrue();

        await window.Workspace.TrashAsync(scene);
        await window.Workspace.PurgeAsync(window.Workspace.PlanPurge(scene));
        await Until(() => !Written());
    }

    [Test]
    public async Task Any_failure_of_an_action_is_said_and_giving_up_is_not()
    {
        using var window = new Window();
        await Kit.Run(window.Desk, () => throw new NotSupportedException("no such thing"));
        await Assert.That(window.Desk.Message).IsEqualTo("Not done: no such thing");
        window.Desk.Say("");
        await Kit.Run(window.Desk, () => throw new OperationCanceledException());
        await Assert.That(window.Desk.Message).IsEqualTo("");
    }

    [Test]
    public async Task The_binder_is_made_again_only_when_its_items_change()
    {
        using var window = new Window();
        var binder = new BinderPanel(window.Desk);
        var (nodes, tree) = (window.Workspace.Nodes, binder.Tree());
        window.Type("More words.");
        await window.Workspace.FlushAsync();
        await Assert.That(ReferenceEquals(window.Workspace.Nodes, nodes)).IsTrue();
        await Assert.That(ReferenceEquals(binder.Tree(), tree)).IsTrue();

        var scene = window.Node("Scene 1");
        window.Workspace.Rename(scene, "Harbour");
        await Assert.That(window.Workspace.Nodes.Single(n => n.NodeId == scene).Title).IsEqualTo("Harbour");
        await Assert.That(ReferenceEquals(binder.Tree(), tree)).IsFalse();
        await window.Workspace.UndoAsync(window.Workspace.Undoable[0].ActionId, false);
        await Assert.That(window.Workspace.Nodes.Single(n => n.NodeId == scene).Title).IsEqualTo("Scene 1");
    }

    [Test]
    public async Task A_document_that_cannot_be_saved_is_told_of_while_another_is_open()
    {
        using var window = new Window();
        var second = window.Workspace.CreateDocument("Second");
        await window.Workspace.FlushAsync();
        window.DiskFull = true;
        window.Type("Unsaved.");
        await window.Workspace.FlushAsync();
        window.Desk.Select(second);
        // Leaving a document tries it once more.
        await Until(() => window.Workspace.SaveFailure is not null);
        window.DiskFull = false;
        window.Workspace.RetrySaves();
        await Until(() => window.Workspace.SaveFailure is null);
    }
}
