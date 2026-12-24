using System.Text;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Storage;
using Larik.Tests.P05;

namespace Larik.Tests.O01;

internal sealed class Binder : IDisposable
{
    private const ActorRole Owner = ActorRole.Owner;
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

    public Guid Last => Engine.Undoable(Session.State)[0].ActionId;

    public Rejection Undo(Guid action, bool confirmed = false) => Session.Execute(new UndoCommand(
        ContractVersion.Current, Guid.NewGuid(), project, actor, replica, Time, Version, action, confirmed));

    public Rejection Redo(Guid action, bool confirmed = false) => Session.Execute(new RedoCommand(
        ContractVersion.Current, Guid.NewGuid(), project, actor, replica, Time, Version, action, confirmed));

    public Rejection Split(Guid id, int offset, Guid added, string title = "Rest") => Session.Execute(new SplitCommand(
        ContractVersion.Current, Guid.NewGuid(), project, actor, replica, Time, Version, id, offset, added, title,
        Guid.NewGuid(), Guid.NewGuid(), Engine.Revision(Session.State, id)));

    public Rejection Merge(Guid first, Guid second, bool confirmed = false) => Session.Execute(new MergeCommand(
        ContractVersion.Current, Guid.NewGuid(), project, actor, replica, Time, Version, first, second, Guid.NewGuid(),
        Engine.Revision(Session.State, first), Engine.Revision(Session.State, second), confirmed));

    public string Text(Guid id) => Engine.Source(Session.State, id);

    public IReadOnlyList<NodeSnapshot> Nodes => Engine.Snapshot(Session.State).Nodes;

    public string Children(Guid parent) => string.Join(',', Nodes.Where(n => n.ParentId == parent).Select(n => n.Title));

    public void Dispose() => Project.Dispose();
}
