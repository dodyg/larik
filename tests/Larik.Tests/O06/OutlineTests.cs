using Goo;
using Larik.Contracts;
using Larik.Core;
using Larik.Desktop;
using Larik.Markdown;
using Larik.Tests.P05;

namespace Larik.Tests.O06;

public sealed class OutlineTests
{
    internal sealed class Immediate : Larik.Application.IUiDispatcher
    {
        public void Post(Action action) => action();
    }

    private static void Type(Workspace workspace, Guid document, string text) =>
        workspace.Show(0, document).Controller.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = text });

    [Test]
    public async Task Captions_and_notes_are_counted_apart_from_the_body()
    {
        var count = WordCounter.CountSource(
            "# Two words\n\nSee [the label](https://example.org/a-long-path) now.[^n]\n\n"
            + "![hidden description](asset://11111111111111111111111111111111)\n: A caption of five words\n\n"
            + "![also hidden](asset://11111111111111111111111111111111)\n\n[^n]: A note here.\n");

        await Assert.That((count.Body, count.Footnotes, count.Captions)).IsEqualTo((6, 3, 5));
    }

    /// <summary>The digest CI compares across targets; a field nobody set must not change it.</summary>
    [Test]
    public async Task The_published_engine_probe_keeps_its_digest()
    {
        var root = ProjectFixture.NewRoot();
        try
        {
            await Assert.That(CreateProbe.Run(root, "f850c76a3d3acaf0d75c64947200964edbde895db3e4abca736a3172e32fb64a"))
                .IsEqualTo(0);
        }
        finally
        {
            ProjectFixture.Delete(root);
        }
    }

    [Test]
    public async Task Exclusion_and_status_change_totals_at_once_without_touching_descendants()
    {
        var root = ProjectFixture.NewRoot();
        var services = new WorkspaceServices(new Immediate(), TimeProvider.System, Path.Combine(root, "device"), Guid.NewGuid());
        var directory = Path.Combine(root, "p.larik");
        try
        {
            var workspace = Workspace.Create(directory, ProjectTemplate.Novel, "Name", services);
            var chapter = workspace.Nodes.Single(n => n.Title == "Chapter 1").NodeId;
            var scene = workspace.Nodes.Single(n => n.Title == "Scene 1").NodeId;
            var second = workspace.CreateDocument("Second");
            Type(workspace, scene, "one two three");
            Type(workspace, second, "four five");

            await Assert.That(workspace.Outline().Manuscript.Body).IsEqualTo(5);
            await Assert.That(workspace.Outline().Row(chapter).Total.Body).IsEqualTo(3);
            var details = new NodeDetails("A synopsis", "Draft", 1000, Excluded: true);
            await Assert.That(workspace.SetDetails(chapter, details)).IsEqualTo(Rejection.None);

            var outline = workspace.Outline();
            await Assert.That(outline.Manuscript.Body).IsEqualTo(2);
            await Assert.That(outline.Row(chapter).Total.Body).IsEqualTo(3);
            await Assert.That((outline.Row(scene).Compiled, outline.Row(scene).Details.Excluded)).IsEqualTo((false, false));

            var export = Path.Combine(root, "out.md");
            await Assert.That(await workspace.FlushAsync()).IsTrue();
            await workspace.ExportMarkdownAsync(export, new HashSet<Guid>(), confirmedReplace: true);
            await Assert.That(File.ReadAllText(export)).Contains("four five").And.DoesNotContain("one two three");

            // Keyboard reorder: the cards, outline and tree read the same order.
            await Assert.That(workspace.MoveBy(second, -1)).IsEqualTo(Rejection.None);
            var manuscript = workspace.Outline().Row(chapter).ParentId;
            await Assert.That(workspace.Outline().Cards(manuscript).Select(r => r.Title))
                .IsEquivalentTo(new[] { "Second", "Chapter 1" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);

            await Assert.That(await workspace.UndoAsync(workspace.Undoable.First(a => a.NodeId == chapter).ActionId))
                .IsEqualTo(Rejection.None);
            await Assert.That(workspace.Outline().Manuscript.Body).IsEqualTo(5);
            await Assert.That(await workspace.RedoAsync(workspace.Redoable[0].ActionId)).IsEqualTo(Rejection.None);
            await workspace.CloseAsync();

            using var reopened = Workspace.Open(directory, services);
            await Assert.That(reopened.Outline().Row(chapter).Details).IsEqualTo(details);
            await Assert.That(reopened.Outline().Manuscript.Body).IsEqualTo(2);
        }
        finally
        {
            ProjectFixture.Delete(root);
        }
    }
}
