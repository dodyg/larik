using Larik.Assets;
using Larik.Contracts;
using Larik.Core;
using Larik.Desktop;
using Larik.Storage;
using Larik.Tests.O07;
using Larik.Tests.P05;
using SkiaSharp;
using Library = Larik.Tests.O07.ImportTests.Library;

namespace Larik.Tests.O08;

public sealed class UsageTests
{
    private static async Task<AssetRecord> Import(Library library, uint colour) =>
        (await library.Import(ImportTests.Image(SKEncodedImageFormat.Png, colour), $"{colour}.png")).Asset!;

    private static Guid Write(Library library, string text)
    {
        var id = Guid.NewGuid();
        var state = library.Session.State;
        library.Session.Execute(new CreateNodeCommand(
            ContractVersion.Current, Guid.NewGuid(), state.ProjectId, library.Identity.ActorId, library.Identity.ReplicaId,
            DateTimeOffset.UnixEpoch, state.Version, id, state.RootId, NodeKinds.Document, "Doc"));
        Save(library, id, text);
        return id;
    }

    private static void Save(Library library, Guid id, string text)
    {
        var state = library.Session.State;
        var rejection = library.Session.Execute(new ReplaceBodyCommand(
            ContractVersion.Current, Guid.NewGuid(), state.ProjectId, library.Identity.ActorId, library.Identity.ReplicaId,
            DateTimeOffset.UnixEpoch, state.Version, id, text, Guid.NewGuid(), Engine.Revision(state, id)));
        if (rejection != Rejection.None)
        {
            throw new InvalidOperationException($"{rejection}");
        }
    }

    [Test]
    public async Task Each_use_has_its_own_caption_and_code_is_not_a_use()
    {
        using var library = new Library();
        var shared = await Import(library, 0xFF000001);
        var unused = await Import(library, 0xFF000002);
        var text = Usage.Markdown(shared.AssetId, "North [wall]", "First *caption*") + "\n\n"
            + Usage.Markdown(shared.AssetId, "Another view") + "\n\n"
            + $"`![no]({Usage.Reference(unused.AssetId)})`\n\n![gone](asset://{new string('0', 32)})\n";
        var document = Write(library, text);

        var report = Usage.Scan(library.Project, library.Session.State);

        var uses = report.Of(shared.AssetId).Uses;
        await Assert.That(uses.Select(u => $"{u.DocumentId}|{u.Placement.Alt}|{u.Placement.Caption}"))
            .IsEquivalentTo(new[] { $"{document}|North [wall]|First *caption*", $"{document}|Another view|" });
        await Assert.That(report.Of(unused.AssetId).Uses).IsEmpty();
        await Assert.That(report.Unresolved.Single().Placement.Alt).IsEqualTo("gone");
    }

    [Test]
    public async Task Removal_is_refused_while_anything_can_need_the_image()
    {
        using var library = new Library();
        var used = await Import(library, 0xFF000001);
        var drafted = await Import(library, 0xFF000002);
        var free = await Import(library, 0xFF000003);
        var document = Write(library, Usage.Markdown(drafted.AssetId, "old") + "\n");
        Save(library, document, Usage.Markdown(used.AssetId, "new") + "\n");
        string? Remove(AssetRecord asset, Dictionary<Guid, string>? unsaved = null) =>
            Usage.Remove(library.Project, library.Session, library.Identity, Guid.NewGuid(), asset, unsaved);

        await Assert.That(Remove(used)).IsNotNull();
        await Assert.That(Remove(drafted)).IsEqualTo("An earlier draft uses this image.");
        await Assert.That(Remove(free, new() { [document] = Usage.Markdown(free.AssetId, "typed") })).IsNotNull();

        var state = library.Session.State;
        library.Session.Execute(new TrashNodeCommand(
            ContractVersion.Current, Guid.NewGuid(), state.ProjectId, library.Identity.ActorId, library.Identity.ReplicaId,
            DateTimeOffset.UnixEpoch, state.Version, document));
        var trashed = Usage.Scan(library.Project, library.Session.State).Of(used.AssetId);
        await Assert.That((trashed.UnusedInManuscript, trashed.Unreferenced)).IsEqualTo((true, false));
        await Assert.That(Remove(used)).IsNotNull();

        await Assert.That(Remove(free)).IsNull();
        library.Reopen();
        await Assert.That(library.Project.ReadOriginal(free.Digest)).IsNull();
        await Assert.That(Engine.Assets(library.Session.State).Select(a => a.AssetId))
            .IsEquivalentTo(new[] { used.AssetId, drafted.AssetId });
    }

    [Test]
    [Arguments("delete:committed")]
    [Arguments("delete:removed")]
    public async Task An_interrupted_removal_finishes_on_retry(string phase)
    {
        using var library = new Library();
        var free = await Import(library, 0xFF000003);
        var kept = await Import(library, 0xFF000004);
        var intent = Guid.NewGuid();
        library.Reached = reached =>
        {
            if (reached == phase)
            {
                throw new IOException("synthetic stop");
            }
        };
        library.Reopen();

        await Assert.That(() => Usage.Remove(library.Project, library.Session, library.Identity, intent, free))
            .Throws<IOException>();
        library.Reached = null;
        library.Reopen();

        await Assert.That(Usage.Remove(library.Project, library.Session, library.Identity, intent, free)).IsNull();
        library.Project.Reclaim();
        await Assert.That(library.Project.ReadOriginal(free.Digest)).IsNull();
        await Assert.That(library.Project.ReadOriginal(kept.Digest)).IsNotNull();
        await Assert.That(Directory.GetFiles(Path.Combine(library.Root, "p.larik", "assets", "originals")).Length).IsEqualTo(1);
    }

    [Test]
    public async Task A_restored_archive_keeps_unused_shared_and_earlier_draft_originals()
    {
        using var library = new Library();
        var unused = await Import(library, 0xFF000001);
        var shared = await Import(library, 0xFF000002);
        var earlier = await Import(library, 0xFF000003);
        var document = Write(library, Usage.Markdown(earlier.AssetId, "old") + "\n");
        Save(library, document, Usage.Markdown(shared.AssetId, "a") + "\n");
        Write(library, Usage.Markdown(shared.AssetId, "b") + "\n");
        var archive = Path.Combine(library.Root, "copy.larik.zip");
        var restored = Path.Combine(library.Root, "restored.larik");

        ProjectArchive.Create(library.Project, archive);
        ProjectArchive.Restore(archive, restored);

        using var copy = Project.Open(restored);
        foreach (var asset in new[] { unused, shared, earlier })
        {
            await Assert.That(copy.ReadOriginal(asset.Digest)).IsNotNull();
        }

        await Assert.That(copy.Remembers(Usage.Reference(earlier.AssetId))).IsTrue();
    }

    [Test]
    public async Task Relinking_takes_only_the_expected_bytes()
    {
        using var library = new Library();
        var bytes = ImportTests.Image(SKEncodedImageFormat.Png);
        var asset = (await library.Import(bytes, "a.png")).Asset!;
        var originals = Path.Combine(library.Root, "p.larik", "assets", "originals");
        File.WriteAllBytes(Path.Combine(originals, $"{asset.Digest}.png"), [1, 2, 3]);
        await Assert.That(Usage.Scan(library.Project, library.Session.State).Of(asset.AssetId).Missing).IsTrue();

        await Assert.That(() => Usage.Relink(library.Project, asset, Guid.NewGuid(), [4, 5, 6])).Throws<InvalidDataException>();
        Usage.Relink(library.Project, asset, Guid.NewGuid(), bytes);

        await Assert.That(library.Project.ReadOriginal(asset.Digest)!.SequenceEqual(bytes)).IsTrue();
        await Assert.That(Directory.GetFiles(originals, "*.damaged-*").Length).IsEqualTo(1);
    }

    [Test]
    public async Task Editing_one_placement_and_undoing_it_leaves_the_other_and_survives_reopening()
    {
        var root = ProjectFixture.NewRoot();
        var services = new WorkspaceServices(
            new O06.OutlineTests.Immediate(), TimeProvider.System, Path.Combine(root, "device"), Guid.NewGuid());
        var directory = Path.Combine(root, "p.larik");
        try
        {
            var workspace = Workspace.Create(directory, ProjectTemplate.Novel, "Name", services);
            var scene = workspace.Nodes.Single(n => n.Title == "Scene 1").NodeId;
            var pane = workspace.Show(0, scene);
            var asset = Guid.NewGuid();
            workspace.InsertImage(scene, 0, asset, "first", "One");
            workspace.InsertImage(scene, workspace.Current(scene).Length, asset, "second", "Two");
            var inserted = workspace.Current(scene);

            await Assert.That(workspace.EditImage(scene, 0, "changed", "New")).IsTrue();
            await Assert.That(Placed(workspace, scene)).IsEquivalentTo(new[] { "changed|New", "second|Two" });
            pane.Controller.Execute(new Goo.TextCommand(Goo.TextCommandKind.Undo, false));
            await Assert.That(workspace.Current(scene)).IsEqualTo(inserted);
            pane.Controller.Execute(new Goo.TextCommand(Goo.TextCommandKind.Redo, false));
            await workspace.CloseAsync();

            using var reopened = Workspace.Open(directory, services);
            await Assert.That(Placed(reopened, scene)).IsEquivalentTo(new[] { "changed|New", "second|Two" });
        }
        finally
        {
            ProjectFixture.Delete(root);
        }

        static string[] Placed(Workspace workspace, Guid id) =>
            [.. Larik.Markdown.Placements.Find(workspace.Current(id)).Select(p => $"{p.Alt}|{p.Caption}")];
    }
}
