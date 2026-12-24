using System.Text;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Storage;
using Larik.Tests.P05;

namespace Larik.Tests.O01;

public sealed class TreeTests
{
    private const ActorRole Owner = ActorRole.Owner;

    private sealed class Binder : IDisposable
    {
        private static readonly DateTimeOffset Time = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
        private readonly Guid actor = Guid.NewGuid();
        public readonly string Directory = Path.Combine(ProjectFixture.NewRoot(), "p.larik");
        public readonly Guid Manuscript = Guid.NewGuid();
        public readonly Guid Research = Guid.NewGuid();
        public readonly Guid Trash = Guid.NewGuid();
        private readonly Guid project = Guid.NewGuid();
        private readonly Guid replica = Guid.NewGuid();

        public Project Project { get; private set; }

        public ProjectSession Session { get; private set; }

        public Binder()
        {
            Project = Project.Create(Directory, new CreateProjectCommand(
                ContractVersion.Current, Guid.NewGuid(), project, actor, replica, Time, 0, "Synthetic",
                Manuscript, Research, Trash), Owner);
            Session = Load();
        }

        public void Reopen(Action<string>? reached = null)
        {
            Project.Dispose();
            Project = Project.Open(Directory, reached);
            Session = Load();
        }

        private ProjectSession Load()
        {
            var (rejection, state) = ProjectSession.Replay(Project, Project.ProjectId, Project.RootId);
            return rejection == Rejection.None
                ? new ProjectSession(Project, state, Owner)
                : throw new InvalidOperationException($"Replay stopped: {rejection}");
        }

        private long Version => Session.State.Version;

        public Guid Add(Guid parent, string title, string kind = NodeKinds.Document)
        {
            var id = Guid.NewGuid();
            var rejection = Session.Execute(new CreateNodeCommand(
                ContractVersion.Current, Guid.NewGuid(), project, actor, replica, Time, Version, id, parent, kind, title));
            return rejection == Rejection.None ? id : throw new InvalidOperationException($"{rejection}");
        }

        public Rejection Write(Guid id, string source) => Session.Execute(new ReplaceBodyCommand(
            ContractVersion.Current, Guid.NewGuid(), project, actor, replica, Time, Version, id, source,
            Guid.NewGuid(), Engine.Revision(Session.State, id)));

        public Rejection Rename(Guid id, string title) => Session.Execute(new RenameNodeCommand(
            ContractVersion.Current, Guid.NewGuid(), project, actor, replica, Time, Version, id, title));

        public Rejection Move(Guid id, Guid parent, int position, bool confirmed = false) => Session.Execute(new MoveNodeCommand(
            ContractVersion.Current, Guid.NewGuid(), project, actor, replica, Time, Version, id, parent, position, confirmed));

        public Rejection Discard(Guid id) => Session.Execute(new TrashNodeCommand(
            ContractVersion.Current, Guid.NewGuid(), project, actor, replica, Time, Version, id));

        public Rejection Restore(Guid id, Guid destination = default) => Session.Execute(new RestoreNodeCommand(
            ContractVersion.Current, Guid.NewGuid(), project, actor, replica, Time, Version, id, destination));

        public Rejection Purge(Guid id, bool confirmed = true, params Guid[] dependents) => Session.Execute(new PurgeNodeCommand(
            ContractVersion.Current, Guid.NewGuid(), project, actor, replica, Time, Version, id, confirmed, dependents));

        public IReadOnlyList<NodeSnapshot> Nodes => Engine.Snapshot(Session.State).Nodes;

        public string Children(Guid parent) => string.Join(',', Nodes.Where(n => n.ParentId == parent).Select(n => n.Title));

        public void Dispose() => Project.Dispose();
    }

    /// <summary>One valid parent, no cycle and positions from zero, for every node (I02).</summary>
    private static string? Broken(Binder binder)
    {
        var nodes = binder.Nodes;
        var byId = nodes.ToDictionary(n => n.NodeId);
        Guid[] roots = [binder.Manuscript, binder.Research, binder.Trash];
        foreach (var node in nodes)
        {
            var seen = new HashSet<Guid>();
            var at = node.NodeId;
            while (byId.TryGetValue(at, out var found))
            {
                if (!seen.Add(at))
                {
                    return "cycle";
                }

                at = found.ParentId;
            }

            if (!roots.Contains(at))
            {
                return "orphan";
            }
        }

        return nodes.GroupBy(n => n.ParentId).Any(g => !g.Select(n => n.Position).Order().SequenceEqual(Enumerable.Range(0, g.Count())))
            ? "positions"
            : null;
    }

    [Test]
    public async Task A_moved_chapter_keeps_its_scenes_order_and_identities_after_reopen()
    {
        using var binder = new Binder();
        var part = binder.Add(binder.Manuscript, "Part", NodeKinds.Folder);
        var chapter = binder.Add(binder.Manuscript, "Chapter", NodeKinds.Folder);
        var scenes = new[] { binder.Add(chapter, "Scene"), binder.Add(chapter, "Scene"), binder.Add(chapter, "Third") };

        await Assert.That(binder.Move(scenes[2], chapter, 0)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Move(chapter, part, 0)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Rename(scenes[1], "Renamed")).IsEqualTo(Rejection.None);
        binder.Reopen();

        await Assert.That(binder.Children(chapter)).IsEqualTo("Third,Scene,Renamed");
        await Assert.That(binder.Nodes.Where(n => n.ParentId == chapter).Select(n => n.NodeId))
            .IsEquivalentTo(new[] { scenes[2], scenes[0], scenes[1] });
        await Assert.That(binder.Nodes.Single(n => n.NodeId == chapter).ParentId).IsEqualTo(part);
        await Assert.That(Broken(binder)).IsNull();
    }

    [Test]
    public async Task A_move_into_itself_a_descendant_a_document_or_a_root_is_refused()
    {
        using var binder = new Binder();
        var outer = binder.Add(binder.Manuscript, "Outer", NodeKinds.Folder);
        var inner = binder.Add(outer, "Inner", NodeKinds.Folder);
        var scene = binder.Add(inner, "Scene");

        await Assert.That(binder.Move(outer, outer, 0)).IsEqualTo(Rejection.Cycle);
        await Assert.That(binder.Move(outer, inner, 0)).IsEqualTo(Rejection.Cycle);
        await Assert.That(binder.Move(outer, scene, 0)).IsEqualTo(Rejection.ParentNotFolder);
        await Assert.That(binder.Move(binder.Manuscript, outer, 0)).IsEqualTo(Rejection.SystemArea);
        await Assert.That(binder.Move(scene, binder.Trash, 0)).IsEqualTo(Rejection.ParentNotWritable);
        await Assert.That(binder.Move(scene, outer, 5)).IsEqualTo(Rejection.InvalidPosition);
        await Assert.That(binder.Move(Guid.NewGuid(), outer, 0)).IsEqualTo(Rejection.UnknownNode);
    }

    [Test]
    public async Task Taking_research_into_the_manuscript_needs_confirmation()
    {
        using var binder = new Binder();
        var note = binder.Add(binder.Research, "Note");

        await Assert.That(binder.Move(note, binder.Manuscript, 0)).IsEqualTo(Rejection.NotConfirmed);
        await Assert.That(binder.Move(note, binder.Manuscript, 0, confirmed: true)).IsEqualTo(Rejection.None);
    }

    [Test]
    public async Task A_trashed_chapter_returns_to_its_place_with_its_scenes_and_text()
    {
        using var binder = new Binder();
        binder.Add(binder.Manuscript, "A");
        var chapter = binder.Add(binder.Manuscript, "B", NodeKinds.Folder);
        binder.Add(binder.Manuscript, "C");
        var scene = binder.Add(chapter, "Scene");
        binder.Write(scene, "kept text");

        await Assert.That(binder.Discard(chapter)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("A,C");
        await Assert.That(binder.Children(binder.Trash)).IsEqualTo("B");
        binder.Reopen();
        await Assert.That(binder.Restore(chapter)).IsEqualTo(Rejection.None);

        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("A,B,C");
        await Assert.That(binder.Children(chapter)).IsEqualTo("Scene");
        await Assert.That(Engine.Source(binder.Session.State, scene)).IsEqualTo("kept text");
        await Assert.That(Broken(binder)).IsNull();
    }

    [Test]
    public async Task A_missing_former_folder_asks_for_a_destination()
    {
        using var binder = new Binder();
        var chapter = binder.Add(binder.Manuscript, "Chapter", NodeKinds.Folder);
        var scene = binder.Add(chapter, "Scene");
        binder.Discard(scene);
        binder.Discard(chapter);

        await Assert.That(binder.Restore(scene)).IsEqualTo(Rejection.ParentMissing);
        await Assert.That(binder.Restore(scene, chapter)).IsEqualTo(Rejection.ParentNotWritable);
        await Assert.That(binder.Restore(scene, binder.Manuscript)).IsEqualTo(Rejection.None);
        await Assert.That(binder.Children(binder.Manuscript)).IsEqualTo("Scene");
    }

    [Test]
    public async Task A_purge_needs_confirmation_and_the_current_list_of_links()
    {
        using var binder = new Binder();
        var scene = binder.Add(binder.Manuscript, "Scene");
        var other = binder.Add(binder.Manuscript, "Other");
        binder.Write(other, $"See [it](larik://document/{scene:D}).");

        await Assert.That(binder.Purge(scene)).IsEqualTo(Rejection.NotInTrash);
        binder.Discard(scene);
        await Assert.That(binder.Purge(scene, confirmed: false, other)).IsEqualTo(Rejection.NotConfirmed);
        await Assert.That(binder.Purge(scene)).IsEqualTo(Rejection.DependentsChanged);
        await Assert.That(Engine.Dependents(binder.Session.State, scene).Single()).IsEqualTo(other);
        await Assert.That(binder.Purge(scene, true, other)).IsEqualTo(Rejection.None);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_purge_removes_the_content_from_the_project_files_even_if_interrupted(bool interrupted)
    {
        const string secret = "PURGED-SENTINEL-TEXT";
        using var binder = new Binder();
        var chapter = binder.Add(binder.Manuscript, $"{secret} title", NodeKinds.Folder);
        var scene = binder.Add(chapter, "Scene");
        binder.Write(scene, $"{secret} first");
        binder.Project.Checkpoint();
        binder.Write(scene, $"{secret} second");
        var kept = binder.Add(binder.Manuscript, "Kept");
        binder.Write(kept, "stays");
        binder.Discard(chapter);
        if (interrupted)
        {
            binder.Reopen(phase =>
            {
                if (phase == "baseline:before")
                {
                    throw new IOException("synthetic stop");
                }
            });
        }

        await Assert.That(binder.Purge(chapter)).IsEqualTo(Rejection.None);
        binder.Reopen();
        await Assert.That(binder.Write(kept, "stays and grows")).IsEqualTo(Rejection.None);
        binder.Reopen();

        await Assert.That(binder.Nodes.Select(n => n.Title)).IsEquivalentTo(new[] { "Kept" });
        await Assert.That(Engine.Source(binder.Session.State, kept)).IsEqualTo("stays and grows");
        binder.Project.Dispose();
        foreach (var file in Directory.GetFiles(binder.Directory, "project.sqlite*").Where(f => !f.EndsWith(".bak")))
        {
            await Assert.That(Encoding.UTF8.GetString(File.ReadAllBytes(file))).DoesNotContain(secret);
        }
    }

    [Test]
    public async Task Random_changes_with_repeated_titles_keep_the_tree_sound_and_replayable()
    {
        using var binder = new Binder();
        var random = new Random(1001);
        var ids = new List<Guid>();
        var accepted = new Dictionary<string, int>();
        Guid[] roots = [binder.Manuscript, binder.Research];
        Guid Any() => ids.Count == 0 || random.Next(4) == 0 ? roots[random.Next(2)] : ids[random.Next(ids.Count)];

        for (var step = 0; step < 600; step++)
        {
            var (name, result) = random.Next(6) switch
            {
                0 when ids.Count < 40 => ("add", TryAdd(binder, ids, Any(), random.Next(2) == 0)),
                1 => ("move", binder.Move(Any(), Any(), random.Next(4), confirmed: true)),
                2 => ("trash", binder.Discard(Any())),
                3 => ("restore", binder.Restore(Any(), random.Next(2) == 0 ? default : Any())),
                4 when random.Next(3) == 0 => ("purge", TryPurge(binder, ids, Any())),
                _ => ("rename", binder.Rename(Any(), "Same")),
            };
            if (result == Rejection.None)
            {
                accepted[name] = accepted.GetValueOrDefault(name) + 1;
            }

            await Assert.That(Broken(binder)).IsNull();
            if (step % 97 == 0)
            {
                binder.Project.Checkpoint();
                binder.Reopen();
            }
        }

        var before = Engine.Snapshot(binder.Session.State).Nodes;
        binder.Reopen();
        await Assert.That(binder.Nodes.SequenceEqual(before)).IsTrue();
        await Assert.That(accepted.Keys).IsEquivalentTo(new[] { "add", "move", "trash", "restore", "purge", "rename" });
    }

    private static Rejection TryAdd(Binder binder, List<Guid> ids, Guid parent, bool folder)
    {
        var target = binder.Nodes.FirstOrDefault(n => n.NodeId == parent);
        if (target is { Kind: NodeKinds.Document } || (target is not null && InTrash(binder, parent)))
        {
            return Rejection.ParentNotFolder;
        }

        ids.Add(binder.Add(parent, "Same", folder ? NodeKinds.Folder : NodeKinds.Document));
        return Rejection.None;
    }

    private static bool InTrash(Binder binder, Guid id)
    {
        var byId = binder.Nodes.ToDictionary(n => n.NodeId);
        while (byId.TryGetValue(id, out var node))
        {
            id = node.ParentId;
        }

        return id == binder.Trash;
    }

    private static Rejection TryPurge(Binder binder, List<Guid> ids, Guid id)
    {
        var entry = binder.Nodes.Where(n => n.ParentId == binder.Trash).Select(n => (Guid?)n.NodeId).FirstOrDefault();
        var result = entry is { } found ? binder.Purge(found) : binder.Purge(id);
        ids.RemoveAll(known => binder.Nodes.All(n => n.NodeId != known));
        return result;
    }
}
