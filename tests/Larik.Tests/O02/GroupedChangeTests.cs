using Larik.Contracts;
using Larik.Core;
using Larik.Tests.O01;

namespace Larik.Tests.O02;

/// <summary>Several changes accepted together are one batch and one step of undo.</summary>
public sealed class GroupedChangeTests
{
    private const string Text = "Opening.\n# One\nFirst.\n# Two\nSecond.\n";

    private static readonly int One = Text.IndexOf("# One", StringComparison.Ordinal);
    private static readonly int Two = Text.IndexOf("# Two", StringComparison.Ordinal);

    private sealed record Draft(Guid Scene, Guid First, Guid Second, Guid Folder, Guid Operation, Rejection Rejection);

    /// <summary>Cuts a document in three, files the second part in a new folder and takes its heading out.</summary>
    private static Draft Rearrange(Binder binder, IReadOnlyList<ProjectChange>? also = null)
    {
        var scene = binder.Add(binder.Manuscript, "Draft");
        binder.Write(scene, Text);
        var (first, second, folder, operation) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var state = binder.Session.State;
        var rejection = binder.Session.Execute(new ApplyChangesCommand(
            ContractVersion.Current, operation, state.ProjectId, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch, state.Version,
            "Split the draft",
            [
                new SplitDocumentChange(scene, [new(One, first, "One"), new(Two, second, "Two")]),
                new AddItemChange(folder, binder.Manuscript, NodeKinds.Folder, "Chapter"),
                new MoveItemChange(first, folder, 0),
                new ReplaceTextChange(first, "First.\n"),
                new RenameItemChange(scene, "Opening"),
                .. also ?? [],
            ]));
        return new(scene, first, second, folder, operation, rejection);
    }

    [Test]
    public async Task Several_changes_are_one_undo_that_survives_reopening()
    {
        using var binder = new Binder();
        var draft = Rearrange(binder);
        await Assert.That(draft.Rejection).IsEqualTo(Rejection.None);
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("Opening,Two,Chapter");
        await Assert.That(binder.Children(draft.Folder)).IsEqualTo("One");
        await Assert.That(Engine.Source(binder.Session.State, draft.First)).IsEqualTo("First.\n");
        var action = Engine.Undoable(binder.Session.State)[0];
        await Assert.That((action.ActionId, action.Name)).IsEqualTo((draft.Operation, "Split the draft"));

        binder.Reopen();
        await Assert.That(binder.Undo(draft.Operation)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("Draft");
        await Assert.That(Engine.Source(binder.Session.State, draft.Scene)).IsEqualTo(Text);

        binder.Reopen();
        await Assert.That(binder.Redo(draft.Operation)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("Opening,Two,Chapter");
        await Assert.That(binder.Children(draft.Folder)).IsEqualTo("One");
        await Assert.That(Engine.Source(binder.Session.State, draft.First)).IsEqualTo("First.\n");
        await Assert.That(Engine.Source(binder.Session.State, draft.Second)).IsEqualTo("# Two\nSecond.\n");
        await Assert.That(binder.Undo(draft.Operation)).IsEqualTo(Rejection.None);
        await Assert.That(Engine.Source(binder.Session.State, draft.Scene)).IsEqualTo(Text);
    }

    [Test]
    public async Task One_impossible_change_means_none_is_made()
    {
        using var binder = new Binder();
        var draft = Rearrange(binder, [new RenameItemChange(Guid.NewGuid(), "Nobody")]);
        await Assert.That(draft.Rejection).IsEqualTo(Rejection.UnknownNode);
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("Draft");
        await Assert.That(Engine.Source(binder.Session.State, draft.Scene)).IsEqualTo(Text);
    }

    [Test]
    [Arguments("text")]
    [Arguments("folder")]
    [Arguments("title")]
    public async Task Newer_work_on_any_part_stops_the_undo_as_a_whole(string newer)
    {
        using var binder = new Binder();
        var draft = Rearrange(binder);
        if (newer == "text")
        {
            binder.Write(draft.First, "Rewritten.\n");
        }
        else if (newer == "folder")
        {
            binder.Add(draft.Folder, "Mine");
        }
        else
        {
            binder.Rename(draft.Scene, "Mine");
        }

        var version = binder.Session.State.Version;
        await Assert.That(binder.Undo(draft.Operation)).IsEqualTo(Rejection.ChangedSince);
        await Assert.That(binder.Session.State.Version).IsEqualTo(version);
        await Assert.That(Engine.Compare(binder.Session.State, draft.Operation)!.Reason).IsEqualTo(Rejection.ChangedSince);
    }

    [Test]
    public async Task A_checkpoint_keeps_a_grouped_undo_and_a_forged_batch_is_refused()
    {
        using var binder = new Binder();
        var draft = Rearrange(binder);
        var state = binder.Session.State;
        var restored = Engine.Restore(Engine.Export(state));
        UndoCommand Undo(Guid operation) => new(
            ContractVersion.Current, operation, state.ProjectId, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch,
            state.Version, draft.Operation);
        var decided = Engine.Decide(restored, Undo(Guid.NewGuid()), ActorRole.Owner);
        await Assert.That(decided.Accepted).IsTrue();
        var undone = Engine.Apply(restored, decided.Batch);
        await Assert.That(Engine.Source(undone.State, draft.Scene)).IsEqualTo(Text);
        await Assert.That(Engine.Redoable(Engine.Restore(Engine.Export(undone.State))).Single().ActionId).IsEqualTo(draft.Operation);

        var forged = decided.Batch with { Events = [.. decided.Batch.Events.SkipLast(1)] };
        await Assert.That(Engine.Apply(restored, forged).Accepted).IsFalse();
    }
}
