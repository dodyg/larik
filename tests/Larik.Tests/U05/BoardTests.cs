using Goo.Widgets;
using Larik.Contracts;
using Larik.Desktop;
using Larik.Tests.U01;

namespace Larik.Tests.U05;

public sealed class BoardTests
{
    private static BoardView Board(Window window, out BinderPanel binder, params string[] scenes)
    {
        binder = new BinderPanel(window.Desk);
        foreach (var scene in scenes)
        {
            window.Workspace.AddItem(window.Node("Chapter 1"), NodeKinds.Document, scene);
        }

        window.Desk.Select(window.Node("Chapter 1"));
        return new BoardView(window.Desk, binder);
    }

    private static string Order(BoardView board) => string.Join(",", board.Cards().Select(c => c.Title));

    [Test]
    public async Task The_board_shows_the_chosen_folder_or_the_folder_of_the_chosen_document()
    {
        using var window = new Window();
        var board = Board(window, out var binder, "Scene 2");
        await Assert.That(Order(board)).IsEqualTo("Scene 1,Scene 2");
        binder.Select(BinderPanel.Id(window.Node("Scene 2")));
        await Assert.That(board.Folder).IsEqualTo(window.Node("Chapter 1"));
        binder.Select(BinderPanel.Id(window.Workspace.ManuscriptId));
        await Assert.That(Order(board)).Contains("Chapter 1");

        // Choosing a folder's card does not go into it. Opening it does, and the path leads back.
        board.Pick(window.Node("Chapter 1"));
        await Assert.That(board.Folder).IsEqualTo(window.Workspace.ManuscriptId);
        await Assert.That(window.Desk.Selected).IsEqualTo(window.Node("Chapter 1"));
        board.Open(window.Node("Chapter 1"));
        await Assert.That(Order(board)).IsEqualTo("Scene 1,Scene 2");
        await Assert.That(string.Join("/", board.Path().Select(p => p.Title))).IsEqualTo("Manuscript/Chapter 1");
        board.Pick(window.Node("Scene 1"));
        binder.Select(BinderPanel.Id(window.Node("Chapter 1")));
        await Assert.That(board.Folder).IsEqualTo(window.Node("Chapter 1"));

        Guid? written = null;
        board.Write = () => written = window.Desk.Document;
        board.Open(window.Node("Scene 2"));
        await Assert.That(written).IsEqualTo(window.Node("Scene 2"));
        board.View(null);
    }

    [Test]
    public async Task A_synopsis_and_status_typed_on_a_card_are_kept_and_reach_the_other_views()
    {
        using var window = new Window();
        var board = Board(window, out _);
        var scene = window.Node("Scene 1");
        window.Workspace.SetDetails(scene, new NodeDetails("", "", 500, true));
        window.Desk.Select(scene);
        var side = new ReviseView(window.Desk);
        side.LoadDetails();

        board.Type(scene, synopsis: "They arrive.");
        board.Type(scene, status: "Draft");
        await Assert.That(window.Workspace.Outline().Row(scene).Details.Synopsis).IsEqualTo("");
        board.Keep(scene);
        // What the card does not show stays as it was.
        await Assert.That(window.Workspace.Outline().Row(scene).Details).IsEqualTo(new NodeDetails("They arrive.", "Draft", 500, true));
        side.LoadDetails();
        await Assert.That((side.Synopsis, side.Status)).IsEqualTo(("They arrive.", "Draft"));

        await window.Workspace.UndoAsync(window.Workspace.Undoable[0].ActionId);
        window.Desk.Refresh();
        await Assert.That(board.Cards().Single(c => c.NodeId == scene).Details.Synopsis).IsEqualTo("");

        // Closing keeps what is still in a box.
        board.Type(scene, synopsis: "They leave.");
        await window.ReopenAsync();
        await Assert.That(window.Workspace.Outline().Row(scene).Details.Synopsis).IsEqualTo("They leave.");
    }

    [Test]
    public async Task Cards_are_reordered_by_dropping_and_by_the_keys_of_the_binder()
    {
        using var window = new Window();
        var board = Board(window, out var binder, "Scene 2", "Scene 3");
        var (one, two, three) = (window.Node("Scene 1"), window.Node("Scene 2"), window.Node("Scene 3"));

        board.Drop(three, one, TreeDropPosition.Before);
        await Assert.That(Order(board)).IsEqualTo("Scene 3,Scene 1,Scene 2");
        board.Drop(three, two, TreeDropPosition.After);
        await Assert.That(Order(board)).IsEqualTo("Scene 1,Scene 2,Scene 3");
        board.Drop(one, null, TreeDropPosition.After);
        await Assert.That(Order(board)).IsEqualTo("Scene 2,Scene 3,Scene 1");
        await Assert.That(window.Desk.Selected).IsEqualTo(one);
        binder.MoveBy(-1);
        await Assert.That(Order(board)).IsEqualTo("Scene 2,Scene 1,Scene 3");
        await Assert.That(window.Workspace.Outline().Cards(window.Node("Chapter 1")).Select(r => r.Title).First()).IsEqualTo("Scene 2");
        await window.Workspace.UndoAsync(window.Workspace.Undoable[0].ActionId);
        await Assert.That(Order(board)).IsEqualTo("Scene 2,Scene 3,Scene 1");

        // The left and right parts of a card mean before and after, the middle of a folder means into it.
        await Assert.That(BoardView.Place(10, 240, folder: false, rightToLeft: false)).IsEqualTo(TreeDropPosition.Before);
        await Assert.That(BoardView.Place(130, 240, folder: false, rightToLeft: false)).IsEqualTo(TreeDropPosition.After);
        await Assert.That(BoardView.Place(130, 240, folder: true, rightToLeft: false)).IsEqualTo(TreeDropPosition.Into);
        await Assert.That(BoardView.Place(10, 240, folder: true, rightToLeft: true)).IsEqualTo(TreeDropPosition.After);
    }

    [Test]
    public async Task A_new_card_is_added_at_the_end_and_the_arrow_keys_stay_inside_the_board()
    {
        using var window = new Window();
        var board = Board(window, out var binder, "Scene 2");
        board.Pick(window.Node("Scene 1"));
        board.Add();
        await Assert.That(Order(board)).IsEqualTo("Scene 1,Scene 2,Untitled");
        await Assert.That(binder.Renaming).IsTrue();
        binder.Title = "Storm";
        binder.FinishRename(keep: true);
        await Assert.That(window.Desk.Selected).IsEqualTo(window.Node("Storm"));

        board.Step(1);
        await Assert.That(window.Desk.Selected).IsEqualTo(window.Node("Storm"));
        board.Step(-2);
        await Assert.That(window.Desk.Selected).IsEqualTo(window.Node("Scene 1"));

        // Trash has no cards, and a folder that is gone gives way to the manuscript.
        binder.Select(BinderPanel.Id(window.Workspace.TrashId));
        board.View(null);
        await Assert.That(board.Cards().Count).IsEqualTo(0);
        board.Add();
        await Assert.That(window.Workspace.Nodes.Count(n => n.Title == "Untitled")).IsEqualTo(0);
    }
}
