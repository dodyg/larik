using Larik.Contracts;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

public sealed class PanelTests
{
    private static Navigator Navigator(Window window) => new(window.Desk, window.Workspace.PreferencesDirectory);

    private static (int Start, int End) Selected(Window window) =>
        (window.Desk.Left!.Controller.Selection.Anchor.Offset, window.Desk.Left.Controller.Selection.Active.Offset);

    [Test]
    public async Task Find_starts_with_documents_and_lists_bookmarks_by_their_words()
    {
        using var window = new Window();
        var navigator = Navigator(window);
        window.Type("Salt and rope.");
        navigator.ToggleBookmark();

        await Assert.That(navigator.Mode).IsEqualTo("quickOpen");
        await Assert.That(navigator.Entries().Any(e => e.Label == "Scene 1" && e.Note.Contains("Chapter 1", StringComparison.Ordinal))).IsTrue();
        var mark = navigator.Entries().Single(e => e.Group == UiText.Get("en", "bookmarks"));
        await Assert.That((mark.Label, mark.Note)).IsEqualTo(("Salt and rope.", "Scene 1"));

        // Words typed look for documents only, each once.
        navigator.Query = "scene 1";
        await Assert.That(navigator.Entries().Count).IsEqualTo(1);
    }

    [Test]
    public async Task Commands_are_grouped_and_a_choice_is_moved_and_run_by_keyboard()
    {
        using var window = new Window();
        var navigator = Navigator(window);
        window.Type("word");
        navigator.Run("commandSearch");
        var groups = navigator.Entries().Select(e => e.Group).ToList();
        await Assert.That(groups.Distinct().Count()).IsEqualTo(3);
        // Each group is one run, so that its heading shows once.
        await Assert.That(groups.Zip(groups.Skip(1)).Count(p => p.First != p.Second)).IsEqualTo(2);

        navigator.Query = "heading";
        var second = navigator.Entries()[1];
        navigator.Move(1);
        await Assert.That(navigator.Entries()[navigator.Marked].Label).IsEqualTo(second.Label);
        navigator.Move(-5);
        await Assert.That(navigator.Marked).IsEqualTo(0);
        navigator.Query = "bold";
        navigator.Move(5);
        navigator.Choose();
        await Assert.That(window.Workspace.Current(window.Desk.Document!.Value)).IsEqualTo("**word**");
    }

    [Test]
    public async Task Words_are_found_and_replaced_in_the_open_document_from_one_box()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        window.Type("One sea.\n\nTwo Sea.\n");
        window.Desk.Left!.Controller.Selection = new(new Goo.TextPosition(0), new Goo.TextPosition(0));

        library.Seek("sea");
        await Assert.That(library.InDocument).IsTrue();
        await Assert.That(library.Matches.Count).IsEqualTo(2);
        library.Next();
        await Assert.That(Selected(window)).IsEqualTo((4, 7));
        library.Next();
        await Assert.That(Selected(window)).IsEqualTo((14, 17));
        library.Next();
        await Assert.That(Selected(window)).IsEqualTo((4, 7));

        library.With = "bay";
        library.Replace(all: true);
        await Assert.That(window.Workspace.Current(window.Desk.Document!.Value)).IsEqualTo("One bay.\n\nTwo bay.\n");
        await Assert.That(library.Matches.Count).IsEqualTo(0);
    }

    [Test]
    public async Task Details_are_saved_once_when_they_changed()
    {
        using var window = new Window();
        var view = new ReviseView(window.Desk);
        window.Desk.Select(window.Node("Scene 1"));
        view.LoadDetails();
        var before = window.Workspace.Undoable.Count;

        view.SaveDetails();
        await Assert.That(window.Workspace.Undoable.Count).IsEqualTo(before);
        view.Status = "Draft";
        view.SaveDetails();
        view.SaveDetails();
        await Assert.That(window.Workspace.Undoable.Count).IsEqualTo(before + 1);
        await Assert.That(window.Workspace.Nodes.Single(n => n.Title == "Scene 1").Details!.Status).IsEqualTo("Draft");
    }

    [Test]
    public async Task A_reply_is_written_under_its_own_thread_and_a_thread_leads_to_its_text()
    {
        using var window = new Window();
        var view = new ReviseView(window.Desk);
        window.Type("Salt and rope.");
        window.Desk.Left!.Controller.Selection = new(new Goo.TextPosition(0), new Goo.TextPosition(4));
        view.Comment = "Why salt?";
        await view.CommentAsync();
        window.Desk.Left!.Controller.Selection = new(new Goo.TextPosition(9), new Goo.TextPosition(9));

        var thread = view.Threads.Single();
        view.GoTo(thread);
        await Assert.That(Selected(window)).IsEqualTo((0, 4));
        view.StartReply(thread.ThreadId);
        await Assert.That(view.Replying).IsEqualTo(thread.ThreadId);
        view.Reply = "For the ropes.";
        await view.ReplyAsync(thread.ThreadId);
        await Assert.That(view.Threads.Single().Comments.Count).IsEqualTo(2);
        await Assert.That(view.Replying).IsNull();
    }

    [Test]
    public async Task Every_tab_is_built_with_each_section_open_with_and_without_a_document()
    {
        using var window = new Window();
        using var library = new LibraryView(window.Desk);
        var revise = new ReviseView(window.Desk);
        var navigator = Navigator(window);
        navigator.Library = library;
        var themes = new ThemeService(window.Workspace.PreferencesDirectory);
        var look = new ThemeView(themes, () => { });
        window.Type("# Salt\n\nRope.");

        void Build()
        {
            foreach (var mode in new[] { "quickOpen", "headings", "findText", "commandSearch", "gotoLine", "recent" })
            {
                navigator.Run(mode);
                navigator.View();
            }

            _ = (revise.View(), revise.Details(), library.View(null), library.ModuleSections(), look.Sections(navigator.Settings()));
        }

        Build();
        await Assert.That(window.Desk.Folds.Titles).Contains("Spelling").And.Contains("Sources");
        foreach (var folds in new[] { window.Desk.Folds, look.Folds })
        {
            foreach (var title in folds.Titles.ToList())
            {
                folds.Set(title, true);
            }
        }

        Build();
        await window.Desk.Workspace.FlushAsync();
        window.Desk.Report(await window.Workspace.TrashAsync(window.Node("Scene 1")));
        Build();
    }

    [Test]
    public async Task A_group_stays_as_the_writer_left_it()
    {
        var changes = 0;
        var folds = new Folds(() => changes++);
        await Assert.That(folds.IsOpen("Images", true)).IsTrue();
        folds.Set("Images", false);
        await Assert.That((folds.IsOpen("Images", true), changes)).IsEqualTo((false, 1));
    }
}
