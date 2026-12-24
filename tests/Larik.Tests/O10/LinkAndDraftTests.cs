using Goo;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Desktop;
using Larik.Tests.P05;

namespace Larik.Tests.O10;

public sealed class LinkAndDraftTests
{
    private sealed class Writing : IDisposable
    {
        public readonly string Root = ProjectFixture.NewRoot();
        public readonly WorkspaceServices Services;
        public Workspace Workspace;

        public Writing()
        {
            Services = new(new O06.OutlineTests.Immediate(), TimeProvider.System, Path.Combine(Root, "device"), Guid.NewGuid());
            Workspace = Workspace.Create(Path.Combine(Root, "p.larik"), ProjectTemplate.Novel, "Name", Services);
        }

        public void Reopen()
        {
            Workspace.Dispose();
            Workspace = Workspace.Open(Path.Combine(Root, "p.larik"), Services);
        }

        public Guid Scene => Workspace.Nodes.Single(n => n.Title == "Scene 1" && n.Kind == NodeKinds.Document
            && Workspace.Nodes.Single(p => p.NodeId == n.ParentId).Title == "Chapter 1").NodeId;

        public void Type(Guid document, string text)
        {
            var pane = Workspace.Show(0, document);
            pane.Controller.Execute(new TextCommand(TextCommandKind.SelectAll, false));
            pane.Controller.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = text });
        }

        public void Dispose()
        {
            Workspace.Dispose();
            ProjectFixture.Delete(Root);
        }
    }

    [Test]
    public async Task Links_follow_the_item_through_rename_split_Trash_and_restore()
    {
        using var binder = new O01.Binder();
        var first = binder.Add(binder.Manuscript, "Harbour");
        var second = binder.Add(binder.Research, "Harbour");
        var source = binder.Add(binder.Manuscript, "Source");
        binder.Write(first, "one two");
        binder.Write(source, $"See {Links.Markdown(first, "the [old] one")} and [gone](larik://document/{Guid.Empty:D}).\n\n`[no](larik://document/{second:D})`\n");
        var links = new Links();
        var state = () => binder.Session.State;

        await Assert.That(Links.Complete(state(), "harb").Select(t => t.Path))
            .IsEquivalentTo(new[] { "Harbour", "Harbour" });
        await Assert.That(Links.Complete(state(), "harb").Select(t => t.NodeId)).IsEquivalentTo(new[] { first, second });
        var link = links.Backlinks(state(), first).Single();
        await Assert.That((link.SourceId, link.Label, link.State)).IsEqualTo((source, "the [old] one", LinkState.Ok));
        await Assert.That(links.Backlinks(state(), second)).IsEmpty();

        binder.Rename(first, "Renamed");
        await Assert.That(binder.Split(first, 4, Guid.NewGuid(), "Tail")).IsEqualTo(Rejection.None);
        await Assert.That(links.Backlinks(state(), first).Single().State).IsEqualTo(LinkState.Ok);
        binder.Discard(first);
        await Assert.That(links.Backlinks(state(), first).Single().State).IsEqualTo(LinkState.InTrash);
        await Assert.That(links.All(state()).Count(l => l.State == LinkState.Missing)).IsEqualTo(1);
        binder.Restore(first);
        await Assert.That(links.Backlinks(state(), first).Single().State).IsEqualTo(LinkState.Ok);
    }

    [Test]
    public async Task Restoring_a_draft_gives_back_the_exact_text_and_keeps_the_replaced_one()
    {
        using var writing = new Writing();
        var scene = writing.Scene;
        const string earlier = "---\nstatus: early\n---\nFirst  draft.\t\n\nKept line.\n";
        const string later = "---\nstatus: late\n---\nSecond draft.\n\nKept line.\n\nAn ending.\n";
        writing.Type(scene, earlier);
        await Assert.That(await writing.Workspace.NameRevisionAsync(scene, "Draft one")).IsEqualTo(Rejection.None);
        writing.Type(scene, later);
        var draft = writing.Workspace.Drafts(scene).Single().SnapshotId;

        await Assert.That(await writing.Workspace.RestoreDraftAsync(scene, draft)).IsEqualTo(Rejection.None);

        await Assert.That(writing.Workspace.Current(scene)).IsEqualTo(earlier);
        writing.Reopen();
        await Assert.That(writing.Workspace.Current(scene)).IsEqualTo(earlier);
        var drafts = writing.Workspace.Drafts(scene);
        await Assert.That(drafts.Select(d => d.Name)).IsEquivalentTo(new[] { "Draft one", "Before restoring Draft one" });
        await Assert.That(drafts.Single(d => d.Name.StartsWith("Before")).Source).IsEqualTo(later);
    }

    [Test]
    public async Task Chosen_changes_are_applied_together_and_a_stale_comparison_is_refused()
    {
        using var writing = new Writing();
        var scene = writing.Scene;
        writing.Type(scene, "---\nstatus: early\n---\nThe old pier.\n\nSame.\n\nThe old end.\n");
        await writing.Workspace.NameRevisionAsync(scene, "Draft one");
        const string now = "---\nstatus: late\n---\nThe new pier.\n\nSame.\n\nThe new end.\n";
        writing.Type(scene, now);
        var draft = writing.Workspace.Drafts(scene)[0].SnapshotId;

        var comparison = writing.Workspace.Compare(scene, draft);

        await Assert.That(comparison.Fields).IsEquivalentTo(new[] { new FieldChange("document", "status", "late", "early") });
        await Assert.That(comparison.Paragraphs.Count).IsEqualTo(2);
        var words = Comparison.Words(comparison.Paragraphs[1]).Where(p => p.Kind != DiffKind.Same).Select(p => $"{p.Kind}:{p.Text}");
        await Assert.That(words).IsEquivalentTo(new[] { "Removed:new", "Added:old" });

        await Assert.That(await writing.Workspace.ApplyChangesAsync(scene, comparison, [1])).IsEqualTo(Rejection.None);
        await Assert.That(writing.Workspace.Current(scene)).IsEqualTo(now.Replace("new end", "old end"));
        await Assert.That(await writing.Workspace.ApplyChangesAsync(scene, comparison, [0])).IsEqualTo(Rejection.StaleRevision);

        var before = writing.Workspace.Drafts(scene).Single(d => d.Name == "Before applying changes").SnapshotId;
        await writing.Workspace.RestoreDraftAsync(scene, before);
        await Assert.That(writing.Workspace.Current(scene)).IsEqualTo(now);
    }

    [Test]
    public async Task A_draft_protects_its_image_and_purge_takes_drafts_along()
    {
        using var binder = new O01.Binder();
        var note = binder.Add(binder.Manuscript, "Note");
        binder.Write(note, "secret draft words");
        var state = binder.Session.State;
        var name = new NameRevisionCommand(
            ContractVersion.Current, Guid.NewGuid(), state.ProjectId, Guid.NewGuid(), Guid.NewGuid(),
            DateTimeOffset.UnixEpoch, state.Version, note, Guid.NewGuid(), "Kept");
        await Assert.That(binder.Session.Execute(name)).IsEqualTo(Rejection.None);
        binder.Project.Checkpoint();
        binder.Reopen();
        await Assert.That(Engine.NamedRevisions(binder.Session.State, note).Single().Source).IsEqualTo("secret draft words");

        binder.Discard(note);
        await Assert.That(binder.Purge(note)).IsEqualTo(Rejection.None);
        binder.Reopen();

        await Assert.That(Engine.NamedRevisions(binder.Session.State, note)).IsEmpty();
    }
}
