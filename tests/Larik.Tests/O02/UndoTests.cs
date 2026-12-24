using Larik.Contracts;
using Larik.Core;
using Larik.Tests.O01;

namespace Larik.Tests.O02;

public sealed class UndoTests
{
    [Test]
    public async Task A_move_is_undone_after_reopen_and_unrelated_edits()
    {
        using var binder = new Binder();
        var chapter = binder.Add(binder.Manuscript, "Chapter", NodeKinds.Folder);
        var scene = binder.Add(chapter, "Scene");
        binder.Add(chapter, "Stays");
        var other = binder.Add(binder.Manuscript, "Other");
        binder.Move(scene, binder.Manuscript, 0);
        var move = binder.Last;

        binder.Write(other, "typed afterwards");
        binder.Rename(other, "Renamed");
        binder.Add(binder.Manuscript, "New");
        binder.Reopen();

        await Assert.That(Engine.Undoable(binder.Session.State).Single(a => a.ActionId == move).Name)
            .IsEqualTo("Move \u201CScene\u201D");
        await Assert.That(binder.Undo(move)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Children(chapter)).IsEqualTo("Scene,Stays");
        await Assert.That(Engine.Source(binder.Session.State, other)).IsEqualTo("typed afterwards");
        binder.Reopen();
        await Assert.That(binder.Redo(move)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Children(chapter)).IsEqualTo("Stays");
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("Scene,Chapter,Renamed,New");
    }

    [Test]
    public async Task A_stale_redo_changes_nothing_and_can_be_compared()
    {
        using var binder = new Binder();
        var scene = binder.Add(binder.Manuscript, "First");
        binder.Rename(scene, "Second");
        var rename = binder.Last;
        binder.Undo(rename);
        binder.Rename(scene, "Newer");
        var version = binder.Session.State.Version;

        await Assert.That(binder.Redo(rename)).IsEqualTo(Rejection.ChangedSince);

        await Assert.That(binder.Session.State.Version).IsEqualTo(version);
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("Newer");
        var comparison = Engine.Compare(binder.Session.State, rename)!;
        await Assert.That((comparison.ExpectedTitle, comparison.CurrentTitle, comparison.Reason))
            .IsEqualTo(("First", "Newer", Rejection.ChangedSince));
    }

    [Test]
    public async Task Changes_to_one_item_are_undone_newest_first()
    {
        using var binder = new Binder();
        var folder = binder.Add(binder.Manuscript, "Folder", NodeKinds.Folder);
        var scene = binder.Add(binder.Manuscript, "A");
        binder.Move(scene, folder, 0);
        var move = binder.Last;
        binder.Discard(scene);
        var trash = binder.Last;

        await Assert.That(binder.Undo(move)).IsEqualTo(Rejection.ChangedSince);
        await Assert.That(binder.Undo(trash)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Undo(move)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("Folder,A");
        await Assert.That(binder.Redo(move)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Redo(trash)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Children(binder.Trash)).IsEqualTo("A");
    }

    [Test]
    public async Task Undoing_a_restore_puts_the_item_back_in_trash_as_it_was()
    {
        using var binder = new Binder();
        var chapter = binder.Add(binder.Manuscript, "Chapter", NodeKinds.Folder);
        var scene = binder.Add(chapter, "Scene");
        binder.Discard(scene);
        binder.Restore(scene, binder.Manuscript);
        var restore = binder.Last;

        await Assert.That(binder.Undo(restore)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Children(binder.Trash)).IsEqualTo("Scene");
        await Assert.That(binder.Restore(scene)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Children(chapter)).IsEqualTo("Scene");
    }

    [Test]
    public async Task Undo_into_a_missing_folder_or_out_of_research_is_refused()
    {
        using var binder = new Binder();
        var folder = binder.Add(binder.Manuscript, "Folder", NodeKinds.Folder);
        var scene = binder.Add(folder, "Scene");
        binder.Move(scene, binder.Manuscript, 0);
        var move = binder.Last;
        binder.Discard(folder);
        var note = binder.Add(binder.Manuscript, "Note");
        binder.Move(note, binder.Research, 0);
        var shelved = binder.Last;

        await Assert.That(binder.Undo(move)).IsEqualTo(Rejection.ParentNotWritable);
        await Assert.That(binder.Undo(shelved)).IsEqualTo(Rejection.NotConfirmed);
        await Assert.That(binder.Undo(shelved, confirmed: true)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Undo(Guid.NewGuid())).IsEqualTo(Rejection.UnknownAction);
        await Assert.That(binder.Redo(move)).IsEqualTo(Rejection.UnknownAction);
    }

    [Test]
    public async Task A_purge_is_not_undoable_and_forgets_what_it_deleted()
    {
        using var binder = new Binder();
        var scene = binder.Add(binder.Manuscript, "Secret");
        var kept = binder.Add(binder.Manuscript, "Kept");
        binder.Rename(kept, "Still kept");
        binder.Rename(scene, "Secret two");
        binder.Discard(scene);
        binder.Purge(scene);
        binder.Reopen();

        await Assert.That(Engine.Undoable(binder.Session.State).Select(a => a.NodeId)).IsEquivalentTo(new[] { kept });
        await Assert.That(Engine.Redoable(binder.Session.State)).IsEmpty();
    }

    [Test]
    public async Task History_survives_a_checkpoint_in_the_same_order()
    {
        using var binder = new Binder();
        var scene = binder.Add(binder.Manuscript, "One");
        binder.Rename(scene, "Two");
        var first = binder.Last;
        binder.Rename(scene, "Three");
        var second = binder.Last;
        binder.Undo(second);
        binder.Undo(first);
        binder.Project.Checkpoint();
        binder.Reopen();

        await Assert.That(Engine.Redoable(binder.Session.State).Select(a => a.ActionId)).IsEquivalentTo(
            new[] { first, second }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(binder.Redo(first)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Redo(second)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("Three");
        await Assert.That(Engine.Undoable(binder.Session.State).Select(a => a.ActionId)).IsEquivalentTo(
            new[] { second, first }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Replay_refuses_an_undo_that_does_not_match_the_history()
    {
        using var binder = new Binder();
        var scene = binder.Add(binder.Manuscript, "One");
        binder.Rename(scene, "Two");
        var before = binder.Session.State;
        binder.Undo(binder.Last);
        var batch = binder.Project.ReadBatches()[^1];

        var altered = batch with { Events = [batch.Events[0], new NodeRenamed(scene, "Forged", "Two")] };
        await Assert.That(Engine.Apply(before, altered).Rejection).IsEqualTo(Rejection.StaleRevision);
        await Assert.That(Engine.Apply(before, batch with { Events = [batch.Events[0]] }).Accepted).IsFalse();
        await Assert.That(Engine.Apply(before, batch).Accepted).IsTrue();
    }

    [Test]
    public async Task Undoing_everything_returns_the_starting_tree()
    {
        using var binder = new Binder();
        var random = new Random(2002);
        var folders = new[] { binder.Manuscript, binder.Research };
        var ids = new List<Guid>();
        for (var index = 0; index < 8; index++)
        {
            ids.Add(binder.Add(folders[random.Next(2)], "Same", index < 3 ? NodeKinds.Folder : NodeKinds.Document));
        }

        var start = binder.Nodes.ToArray();
        Guid Any() => ids[random.Next(ids.Count)];
        for (var step = 0; step < 200; step++)
        {
            _ = random.Next(4) switch
            {
                0 => binder.Move(Any(), random.Next(3) == 0 ? folders[random.Next(2)] : Any(), random.Next(3), confirmed: true),
                1 => binder.Discard(Any()),
                2 => binder.Restore(Any()),
                _ => binder.Rename(Any(), "Title " + step),
            };
        }

        var end = binder.Nodes.ToArray();
        while (Engine.Undoable(binder.Session.State).Count > 0)
        {
            await Assert.That(binder.Undo(binder.Last, confirmed: true)).IsEqualTo(Rejection.None);
        }

        await Assert.That(binder.Nodes.SequenceEqual(start)).IsTrue();
        binder.Project.Checkpoint();
        binder.Reopen();
        while (Engine.Redoable(binder.Session.State).Count > 0)
        {
            var next = Engine.Redoable(binder.Session.State)[0].ActionId;
            await Assert.That(binder.Redo(next, confirmed: true)).IsEqualTo(Rejection.None);
        }

        await Assert.That(binder.Nodes.SequenceEqual(end)).IsTrue();
    }
}
