using System.Text;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Storage;

namespace Larik.FaultHost;

/// <summary>
/// Fixed synthetic operations with fixed identities, shared by the process that gets killed and by
/// the uninterrupted control. Every step is safe to repeat after recovery.
/// </summary>
public static class Scenario
{
    public static readonly Guid ProjectId = new("5a1d0000-0000-4000-8000-000000000001");
    public static readonly Guid RootId = new("5a1d0000-0000-4000-8000-000000000002");
    public static readonly Guid DocumentId = new("5a1d0000-0000-4000-8000-000000000003");
    private static readonly Guid Actor = new("5a1d0000-0000-4000-8000-000000000004");
    private static readonly Guid Replica = new("5a1d0000-0000-4000-8000-000000000005");
    private static readonly Guid ImportIntent = new("5a1d0000-0000-4000-8000-000000000006");
    private static readonly Guid UpgradeIntent = new("5a1d0000-0000-4000-8000-000000000007");
    private static readonly Guid Revision = new("5a1d0000-0000-4000-8000-000000000008");
    private static readonly DateTimeOffset Time = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);

    // CRLF, trailing spaces, unclosed markup, Arabic, a combining mark and a non-BMP character.
    public const string Source = "# Title  \r\n\r\n**unclosed é مرحبا 𝄞\t\n";

    public static readonly byte[] Original = Encoding.UTF8.GetBytes("synthetic original bytes\n");

    public static Guid Operation(int number) => new($"5a1d0000-0000-4000-8000-0000000001{number:x2}");

    public static void Run(string directory, Action<string>? reached = null)
    {
        if (!Directory.Exists(directory))
        {
            Project.Create(directory, ProjectId, RootId, reached).Dispose();
        }

        using var project = Project.Open(directory, reached);
        var state = Replayed(project);
        var session = new ProjectSession(project, state, ActorRole.Owner);
        if (project.Receipt(Operation(1)) is null)
        {
            Require(session.Execute(new CreateNodeCommand(
                ContractVersion.Current, Operation(1), ProjectId, Actor, Replica, Time,
                session.State.Version, DocumentId, RootId, NodeKinds.Document, "Scene")));
        }

        if (project.Receipt(Operation(2)) is null)
        {
            Require(session.Execute(new ReplaceBodyCommand(
                ContractVersion.Current, Operation(2), ProjectId, Actor, Replica, Time,
                session.State.Version, DocumentId, Source, Revision, Guid.Empty)));
        }

        project.ImportOriginal(ImportIntent, Original, "txt");
        project.Upgrade(UpgradeIntent);
    }

    /// <summary>A further body change on top of the current state.</summary>
    public static ReplaceBodyCommand Replace(ProjectState state, Guid revision, string source) => new(
        ContractVersion.Current, Guid.NewGuid(), ProjectId, Actor, Replica, Time, state.Version, DocumentId, source,
        revision, Engine.Revision(state, DocumentId));

    public static readonly Guid LaterRevision = new("5a1d0000-0000-4000-8000-000000000009");

    /// <summary>One more commit on a finished scenario, for killing around it.</summary>
    public static void Commit(string directory, Action<string> reached)
    {
        using var project = Project.Open(directory, reached);
        var session = new ProjectSession(project, Replayed(project), ActorRole.Owner);
        Require(session.Execute(Replace(session.State, LaterRevision, "later draft\n")));
    }

    /// <summary>What modules keep in the project, over a session of its own.</summary>
    public static ModuleStore Store(Project project) =>
        new(project, new ProjectSession(project, Replayed(project), ActorRole.Owner), Actor, Replica, TimeProvider.System);

    public static ProjectState Replayed(Project project)
    {
        var (rejection, state) = ProjectSession.Replay(project, project.ProjectId, project.RootId);
        Require(rejection);
        return state;
    }

    private static void Require(Rejection rejection)
    {
        if (rejection != Rejection.None)
        {
            throw new InvalidOperationException($"Rejected: {rejection}");
        }
    }
}
