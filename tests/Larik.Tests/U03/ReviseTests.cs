using Larik.Contracts;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U03;

public sealed class ReviseTests
{
    private const string Text = "First paragraph.\n\nSecond paragraph.\n";

    private static void Select(Window window, int start, int end) =>
        window.Desk.Left!.Controller.Selection = new Goo.TextSelection(new Goo.TextPosition(start), new Goo.TextPosition(end));

    [Test]
    public async Task Split_and_merge_keep_every_character()
    {
        using var window = new Window();
        var view = new ReviseView(window.Desk);
        window.Type(Text);
        var scene = window.Desk.Document!.Value;
        Select(window, 18, 18);

        view.NewTitle = "Second half";
        await view.SplitAsync();
        var second = window.Node("Second half");
        await Assert.That(window.Workspace.Current(scene) + window.Workspace.Current(second)).IsEqualTo(Text);

        view.RequestMerge();
        await window.Desk.AnswerAsync(false);
        await Assert.That(window.Workspace.Current(second)).IsNotEmpty();
        view.RequestMerge();
        await window.Desk.AnswerAsync(true);
        await Assert.That(window.Workspace.Current(scene)).IsEqualTo(Text);
        view.RequestMerge();
        await Assert.That(window.Desk.Message).IsNotEmpty();
    }

    [Test]
    public async Task Threads_are_worked_through_and_never_exported()
    {
        using var window = new Window();
        var view = new ReviseView(window.Desk);
        window.Type(Text);
        var scene = window.Desk.Document!.Value;
        Select(window, 0, 5);

        view.Comment = "PRIVATE-NOTE opening";
        await view.CommentAsync();
        var thread = view.Threads.Single();
        await Assert.That(thread.Excerpt).IsEqualTo("First");
        view.Comment = "PRIVATE-NOTE reply";
        await view.ReplyAsync(thread.ThreadId);
        await view.AssignAsync(view.Threads.Single());
        await view.ResolveAsync(view.Threads.Single());
        await Assert.That((view.Threads.Single().Resolved, view.Threads.Single().Comments.Count)).IsEqualTo((true, 2));
        Select(window, 18, 24);
        await view.ReattachAsync(thread.ThreadId);
        await Assert.That(view.Threads.Single().Excerpt).IsEqualTo("Second");

        await view.CommentAsync();
        await Assert.That(window.Desk.Message).IsNotEmpty();
        await Assert.That(view.Threads.Count).IsEqualTo(1);

        var path = Path.Combine(window.Root, "out.md");
        await window.Workspace.ExportMarkdownAsync(path, new HashSet<Guid>(), false);
        await Assert.That(File.ReadAllText(path)).Contains("Second paragraph.").And.DoesNotContain("PRIVATE-NOTE");
        await Assert.That(window.Workspace.Current(scene)).IsEqualTo(Text);
    }

    [Test]
    public async Task Details_and_cards_follow_the_chosen_item()
    {
        using var window = new Window();
        var view = new ReviseView(window.Desk);
        var scene = window.Node("Scene 1");
        window.Desk.Select(scene);
        view.LoadDetails();

        view.Target = "many";
        view.SaveDetails();
        await Assert.That(window.Desk.Message).IsEqualTo("A target is a number of words.");
        (view.Synopsis, view.Status, view.Target, view.Excluded) = ("They arrive.", "Draft", "500", true);
        view.SaveDetails();

        window.Desk.Select(window.Node("Chapter 1"));
        var card = new BoardView(window.Desk, new BinderPanel(window.Desk)).Cards().Single();
        await Assert.That((card.Details.Synopsis, card.Details.Status, card.Details.Target, card.Details.Excluded))
            .IsEqualTo(("They arrive.", "Draft", 500, true));
    }

    [Test]
    public async Task A_draft_is_read_compared_applied_and_restored()
    {
        using var window = new Window();
        var view = new ReviseView(window.Desk);
        const string Draft = "First paragraph.\n\nKept.\n\nSecond paragraph.\n";
        window.Type(Draft);
        var scene = window.Desk.Document!.Value;
        view.DraftName = "Early";
        await view.NameDraftAsync();
        var draft = view.Drafts.Single();

        Select(window, 0, 5);
        window.Type("Opening");
        Select(window, window.Workspace.Current(scene).Length - 1, window.Workspace.Current(scene).Length - 1);
        window.Type(" More.");
        var changed = window.Workspace.Current(scene);

        view.Preview(draft.SnapshotId);
        await Assert.That(view.Previewed).IsEqualTo(draft.SnapshotId);
        view.Compare(draft.SnapshotId);
        await Assert.That(view.Compared!.Paragraphs.Count).IsEqualTo(2);
        view.Toggle(0);
        await view.ApplyAsync();
        await Assert.That(window.Workspace.Current(scene)).IsEqualTo("First paragraph.\n\nKept.\n\nSecond paragraph. More.\n");

        view.RequestRestore(draft);
        await window.Desk.AnswerAsync(true);
        await Assert.That(window.Workspace.Current(scene)).IsEqualTo(Draft);
        await Assert.That(view.Drafts.Select(d => d.Source)).Contains("First paragraph.\n\nKept.\n\nSecond paragraph. More.\n");
        await Assert.That(changed).IsNotEqualTo(Draft);
    }
}
