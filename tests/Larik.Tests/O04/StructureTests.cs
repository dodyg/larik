using System.Globalization;
using Goo;
using Larik.Contracts;
using Larik.Core;
using Larik.Desktop;
using Larik.Tests.O01;
using Larik.Tests.P05;

namespace Larik.Tests.O04;

public sealed class StructureTests
{
    // CRLF, emphasis, a combining mark, Arabic, a surrogate pair and a joined emoji.
    private const string Source = "One **bold é** مرحبا\r\n\r\n- 𝄞 _x_ 👩‍👧\r\nend  \r\n";

    private static (Binder Binder, Guid Document) With(string source)
    {
        var binder = new Binder();
        var document = binder.Add(binder.Manuscript, "Scene");
        binder.Write(document, source);
        return (binder, document);
    }

    [Test]
    public async Task Splitting_at_every_boundary_and_merging_again_restores_the_exact_text()
    {
        var (binder, document) = With(Source);
        using var _ = binder;
        var boundaries = StringInfo.ParseCombiningCharacters(Source);

        for (var offset = 1; offset < Source.Length; offset++)
        {
            var added = Guid.NewGuid();
            var expected = boundaries.Contains(offset) ? Rejection.None : Rejection.InvalidBoundary;
            await Assert.That(binder.Split(document, offset, added)).IsEqualTo(expected);
            if (expected != Rejection.None)
            {
                continue;
            }

            await Assert.That(binder.Text(document)).IsEqualTo(Source[..offset]);
            await Assert.That(binder.Text(added)).IsEqualTo(Source[offset..]);
            await Assert.That(binder.Merge(document, added)).IsEqualTo(Rejection.None);
            await Assert.That(binder.Text(document)).IsEqualTo(Source);
        }

        binder.Reopen();
        await Assert.That(binder.Text(document)).IsEqualTo(Source);
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("Scene");
    }

    [Test]
    public async Task Split_and_merge_are_undone_and_redone_after_reopening()
    {
        var (binder, document) = With("First half. Second half. Third.");
        using var _ = binder;
        binder.Add(binder.Manuscript, "After");
        var (second, third) = (Guid.NewGuid(), Guid.NewGuid());

        binder.Split(document, 25, third, "Third");
        var one = binder.Last;
        binder.Split(document, 12, second, "Second");
        var two = binder.Last;
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("Scene,Second,Third,After");
        binder.Project.Checkpoint();
        binder.Reopen();

        await Assert.That(binder.Undo(two)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Undo(one)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Text(document)).IsEqualTo("First half. Second half. Third.");
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("Scene,After");
        binder.Reopen();
        await Assert.That(binder.Redo(one)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Redo(two)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Text(document)).IsEqualTo("First half. ");
        await Assert.That(binder.Text(second)).IsEqualTo("Second half. ");
        await Assert.That(binder.Text(third)).IsEqualTo("Third.");
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("Scene,Second,Third,After");
    }

    [Test]
    public async Task Undo_does_not_overwrite_text_written_after_the_split()
    {
        var (binder, document) = With("Head tail");
        using var _ = binder;
        var added = Guid.NewGuid();
        binder.Split(document, 5, added);
        var split = binder.Last;
        binder.Write(added, "tail, rewritten");

        await Assert.That(binder.Undo(split)).IsEqualTo(Rejection.ChangedSince);
        await Assert.That(binder.Text(document)).IsEqualTo("Head ");
        await Assert.That(binder.Text(added)).IsEqualTo("tail, rewritten");
    }

    [Test]
    public async Task Only_adjacent_documents_merge_and_a_link_to_the_second_blocks_it()
    {
        var (binder, first) = With("a");
        using var _ = binder;
        var second = binder.Add(binder.Manuscript, "B");
        var third = binder.Add(binder.Manuscript, "C");
        var folder = binder.Add(binder.Manuscript, "F", NodeKinds.Folder);

        await Assert.That(binder.Merge(first, third)).IsEqualTo(Rejection.NotAdjacent);
        await Assert.That(binder.Merge(second, first)).IsEqualTo(Rejection.NotAdjacent);
        await Assert.That(binder.Merge(third, folder)).IsEqualTo(Rejection.NotADocument);
        binder.Write(third, $"[see](larik://document/{second:D})");
        await Assert.That(binder.Merge(first, second)).IsEqualTo(Rejection.LinksWouldBreak);
        binder.Write(third, $"[see](larik://document/{first:D}#place)");
        await Assert.That(binder.Split(first, 0, Guid.NewGuid())).IsEqualTo(Rejection.InvalidBoundary);
        binder.Write(first, "ab");
        await Assert.That(binder.Split(first, 1, Guid.NewGuid())).IsEqualTo(Rejection.LinksWouldBreak);
    }

    [Test]
    [Arguments(":::metadata {scope=next}\nk: v\n:::\nParagraph.\n", ":::metadata {scope=next}\nk: v\n:::", "\nParagraph.\n")]
    [Arguments(":::metadata {scope=next}\nk: v\n:::\nParagraph.\n", ":::metadata {scope=next}\n", "k: v\n:::\nParagraph.\n")]
    [Arguments("---\ntitle: T\n---\nBody\n", "---\ntitle: T\n", "---\nBody\n")]
    [Arguments("```\n:::metadata {scope=next}\nk: v\n:::\n```\nText\n", "```\n", ":::metadata {scope=next}\nk: v\n:::\n```\nText\n")]
    public async Task A_cut_that_would_change_what_is_private_is_refused(string source, string head, string tail)
    {
        await Assert.That(head + tail).IsEqualTo(source);
        var (binder, document) = With(source);
        using var _ = binder;

        await Assert.That(binder.Split(document, head.Length, Guid.NewGuid())).IsEqualTo(Rejection.MetadataWouldMove);
    }

    [Test]
    public async Task A_split_leaves_the_directive_on_the_first_part_and_a_merge_asks_about_it()
    {
        const string source = ":::metadata {scope=next}\nk: v\n:::\nMarked paragraph goes on.\n";
        var (binder, document) = With(source);
        using var _ = binder;
        var added = Guid.NewGuid();

        await Assert.That(binder.Split(document, source.IndexOf("goes", StringComparison.Ordinal), added)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Text(document)).Contains(":::metadata");
        await Assert.That(binder.Text(added)).DoesNotContain(":::");
        await Assert.That(binder.Merge(document, added)).IsEqualTo(Rejection.NotConfirmed);
        await Assert.That(binder.Merge(document, added, confirmed: true)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Text(document)).IsEqualTo(source);
    }

    [Test]
    [Arguments("Text\n", "---\ntitle: T\n---\nBody\n")]
    [Arguments(":::metadata {scope=next}\nk: v\n:::\n", "Neighbour.\n")]
    [Arguments("Text", ":::metadata {scope=next}\nk: v\n:::\nMore.\n")]
    public async Task A_merge_that_would_expose_or_move_metadata_is_refused(string head, string tail)
    {
        var (binder, first) = With(head);
        using var _ = binder;
        var second = binder.Add(binder.Manuscript, "B");
        binder.Write(second, tail);

        await Assert.That(binder.Merge(first, second, confirmed: true)).IsEqualTo(Rejection.MetadataWouldMove);
    }

    [Test]
    public async Task Typing_undo_ends_for_a_document_that_is_split_or_joined_again()
    {
        var root = ProjectFixture.NewRoot();
        var services = new WorkspaceServices(new Immediate(), TimeProvider.System, Path.Combine(root, "device"), Guid.NewGuid());
        try
        {
            using var workspace = Workspace.Create(Path.Combine(root, "p.larik"), ProjectTemplate.Blank, "Name", services);
            var notices = new List<string>();
            workspace.Notice += notices.Add;
            var document = workspace.CreateDocument("Scene");
            var pane = workspace.Show(0, document);
            pane.Controller.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = "Head tail" });

            await Assert.That(await workspace.SplitAsync(document, 5, "Tail")).IsEqualTo(Rejection.None);

            var after = workspace.Show(0, document);
            await Assert.That(after.Buffer.Text).IsEqualTo("Head ");
            await Assert.That(after.Buffer.CanUndo).IsFalse();
            await Assert.That(notices).IsNotEmpty();

            after.Controller.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = "x" });
            await Assert.That(await workspace.UndoAsync(workspace.Undoable[0].ActionId)).IsEqualTo(Rejection.ChangedSince);
            await Assert.That(workspace.Show(0, document).Buffer.CanUndo).IsTrue();
            workspace.Show(0, document).Controller.Execute(new TextCommand(TextCommandKind.Undo, false));
            await Assert.That(await workspace.UndoAsync(workspace.Undoable[0].ActionId)).IsEqualTo(Rejection.None);
            await Assert.That(workspace.Current(document)).IsEqualTo("Head tail");
            await Assert.That(workspace.Show(0, document).Buffer.CanUndo).IsFalse();
        }
        finally
        {
            ProjectFixture.Delete(root);
        }
    }

    private sealed class Immediate : Larik.Application.IUiDispatcher
    {
        public void Post(Action action) => action();
    }
}
