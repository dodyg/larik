using Goo.Widgets;
using Larik.Contracts;
using Larik.Desktop;

namespace Larik.Tests.U01;

public sealed class BinderTests
{
    private static List<string> Flat(IReadOnlyList<TreeNode> nodes, int level = 0) =>
    [
        .. nodes.SelectMany(n => Flat(n.Children ?? [], level + 1).Prepend($"{level} {n.Label}")),
    ];

    private static List<string> Outlined(Workspace workspace) =>
        [.. workspace.Outline().Rows.Select(r => $"{r.Level} {r.Title}")];

    /// <summary>The tree under Manuscript and Research, which is what the outline lists.</summary>
    private static List<string> Written(BinderPanel binder)
    {
        var roots = binder.Tree();
        return [.. Flat(roots[0].Children!, 1), .. Flat(roots[1].Children ?? [], 1)];
    }

    [Test]
    public async Task The_tree_keeps_the_outline_s_order_through_every_change_and_reopen()
    {
        using var window = new Window();
        var binder = new BinderPanel(window.Desk);
        async Task Matches()
        {
            await Assert.That(Written(binder)).IsEquivalentTo(Outlined(window.Workspace), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        }

        binder.Select(BinderPanel.Id(window.Workspace.ManuscriptId));
        binder.Add(NodeKinds.Folder);
        binder.Title = "Chapter 2";
        binder.Rename();
        binder.Add(NodeKinds.Document);
        binder.Title = "Arrival";
        binder.Rename();
        await Assert.That(window.Desk.Document).IsEqualTo(window.Node("Arrival"));
        await Matches();

        binder.MoveBy(1);
        await Assert.That(window.Desk.Message).IsNotEmpty();
        binder.Select(BinderPanel.Id(window.Node("Chapter 2")));
        binder.MoveBy(-1);
        await Assert.That(window.Workspace.Outline().Rows[0].Title).IsEqualTo("Chapter 2");
        binder.Select(BinderPanel.Id(window.Node("Arrival")));
        binder.Outdent();
        await Assert.That(window.Workspace.Nodes.Single(n => n.Title == "Arrival").ParentId).IsEqualTo(window.Workspace.ManuscriptId);
        binder.Indent();
        await Assert.That(window.Workspace.Nodes.Single(n => n.Title == "Arrival").ParentId).IsEqualTo(window.Node("Chapter 2"));
        await Matches();

        // Dragging: before a sibling of another folder, then into a folder.
        binder.Drop(new([BinderPanel.Id(window.Node("Arrival"))], BinderPanel.Id(window.Node("Scene 1")), TreeDropPosition.Before));
        await Assert.That(window.Workspace.Outline().Cards(window.Node("Chapter 1")).Select(r => r.Title))
            .IsEquivalentTo(new[] { "Arrival", "Scene 1" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        binder.Drop(new([BinderPanel.Id(window.Node("Arrival"))], BinderPanel.Id(window.Node("Scene 1")), TreeDropPosition.After));
        binder.Drop(new([BinderPanel.Id(window.Node("Scene 1"))], BinderPanel.Id(window.Node("Chapter 2")), TreeDropPosition.Into));
        await Assert.That(window.Workspace.Nodes.Single(n => n.Title == "Scene 1").ParentId).IsEqualTo(window.Node("Chapter 2"));
        await Matches();

        var before = Written(binder);
        await window.ReopenAsync();
        binder = new BinderPanel(window.Desk);
        await Assert.That(Written(binder)).IsEquivalentTo(before, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Trash_restore_and_a_confirmed_purge()
    {
        using var window = new Window();
        var binder = new BinderPanel(window.Desk);
        var scene = window.Node("Scene 1");
        window.Type("words to keep");

        binder.Select(BinderPanel.Id(scene));
        await binder.TrashAsync();
        await Assert.That(Flat(binder.Tree())).Contains("1 Scene 1");
        await Assert.That(window.Workspace.Current(scene)).IsEqualTo("words to keep");
        await binder.RestoreAsync();
        await Assert.That(window.Workspace.Nodes.Single(n => n.NodeId == scene).ParentId).IsEqualTo(window.Node("Chapter 1"));

        binder.RequestPurge();
        await Assert.That(window.Desk.Question).IsNull();
        await Assert.That(window.Desk.Message).IsNotEmpty();
        await binder.TrashAsync();
        binder.RequestPurge();
        await window.Desk.AnswerAsync(false);
        await Assert.That(window.Workspace.Nodes.Any(n => n.NodeId == scene)).IsTrue();
        binder.RequestPurge();
        await window.Desk.AnswerAsync(true);

        await Assert.That(window.Workspace.Nodes.Any(n => n.NodeId == scene)).IsFalse();
        await Assert.That(window.Desk.Document).IsNotEqualTo(scene);
    }

    [Test]
    public async Task Moving_out_of_Research_asks_first()
    {
        using var window = new Window();
        var binder = new BinderPanel(window.Desk);
        binder.Select(BinderPanel.Id(window.Workspace.ResearchId));
        binder.Add(NodeKinds.Document);
        var note = window.Desk.Selected!.Value;

        binder.Drop(new([BinderPanel.Id(note)], BinderPanel.Id(window.Workspace.ManuscriptId), TreeDropPosition.Into));
        await Assert.That(window.Desk.Question).IsNotNull();
        await window.Desk.AnswerAsync(false);
        await Assert.That(window.Workspace.Nodes.Single(n => n.NodeId == note).ParentId).IsEqualTo(window.Workspace.ResearchId);

        binder.Drop(new([BinderPanel.Id(note)], BinderPanel.Id(window.Workspace.ManuscriptId), TreeDropPosition.Into));
        await window.Desk.AnswerAsync(true);
        await Assert.That(window.Workspace.Nodes.Single(n => n.NodeId == note).ParentId).IsEqualTo(window.Workspace.ManuscriptId);
    }

    [Test]
    public async Task A_project_is_created_and_opened_without_a_command_line()
    {
        using var window = new Window();
        await Assert.That(window.Desk.Document).IsNotNull();
        await window.Launcher.CloseAsync();
        await Assert.That(window.Launcher.Desk).IsNull();

        window.Choices.Answers.Enqueue(window.Root);
        await window.Launcher.OpenAsync();
        await Assert.That(window.Launcher.Message).Contains("not a Larik project");
        await Assert.That(File.Exists(Path.Combine(window.Root, "project.sqlite"))).IsFalse();

        window.Choices.Answers.Enqueue(window.Root);
        window.Launcher.Name = "Book";
        await window.Launcher.CreateAsync();
        await Assert.That(window.Launcher.Message).Contains("exists already");

        window.Choices.Answers.Enqueue(window.Directory);
        await window.Launcher.OpenAsync();
        await Assert.That(window.Workspace.Nodes.Select(n => n.Title)).Contains("Scene 1");
    }

    [Test]
    public async Task A_synchronized_folder_is_refused_with_where_to_go_instead()
    {
        using var window = new Window();
        await window.Launcher.CloseAsync();
        var synced = Directory.CreateDirectory(Path.Combine(window.Root, "synced")).FullName;
        // Any variable of this prefix names a synchronized root. Only this test's folder is under it.
        Environment.SetEnvironmentVariable("OneDriveLarikTest", synced);
        try
        {
            window.Choices.Answers.Enqueue(synced);
            await window.Launcher.CreateAsync();
        }
        finally
        {
            Environment.SetEnvironmentVariable("OneDriveLarikTest", null);
        }

        await Assert.That(window.Launcher.Desk).IsNull();
        await Assert.That(window.Launcher.Message).Contains("synchronized folder").And.Contains("do not sync");
        await Assert.That(Directory.GetFileSystemEntries(synced)).IsEmpty();
    }
}
