using System.Text;
using Larik.Application;
using Larik.Contracts;
using Larik.Search;
using Larik.Storage;

namespace Larik.Desktop;

/// <summary>
/// P05 published smoke path for storage and search on synthetic data: commit, upgrade, index,
/// archive, restore, then compare the source and receipts of the restored copy.
/// </summary>
internal static class DataProbe
{
    private const string Source = "# Title  \r\n\r\nsynthetic lighthouse é مرحبا 𝄞\t\n";

    public static int Run(string root)
    {
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            Console.Error.WriteLine("The probe directory must be new or empty.");
            return 2;
        }

        Directory.CreateDirectory(root);
        var projectId = Guid.NewGuid();
        var (documentId, operation, actor) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var rootId = Guid.NewGuid();
        var directory = Path.Combine(root, "probe.larik");
        var archive = Path.Combine(root, "probe.larik.zip");
        var restored = Path.Combine(root, "restored.larik");
        Project.Create(directory, projectId, rootId).Dispose();
        using (var project = Project.Open(directory))
        {
            var session = new ProjectSession(project, ProjectSession.Replay(project, projectId, rootId).State, ActorRole.Owner);
            var now = DateTimeOffset.UtcNow;
            Require(session.Execute(new CreateNodeCommand(
                ContractVersion.Current, Guid.NewGuid(), projectId, actor, actor, now, 0,
                documentId, rootId, NodeKinds.Document, "Scene")));
            Require(session.Execute(new ReplaceBodyCommand(
                ContractVersion.Current, operation, projectId, actor, actor, now, 1, documentId, Source, Guid.NewGuid(), Guid.Empty)));
            project.ImportOriginal(Guid.NewGuid(), Encoding.UTF8.GetBytes("synthetic original\n"), "txt");
            project.Upgrade(Guid.NewGuid());
            using var index = new ProjectIndex(Path.Combine(root, "index"));
            index.Drain(project);
            Check(index.Find("lighthouse").SequenceEqual([documentId]), "incremental search");
            index.Rebuild(project);
            Check(index.Find("lighthouse").SequenceEqual([documentId]), "rebuilt search");
            ProjectArchive.Create(project, archive);
        }

        ProjectArchive.Restore(archive, restored);
        using var copy = Project.Open(restored);
        Check(copy.ReadSources()[documentId] == Source, "restored source");
        Check(copy.Receipt(operation) == 2, "restored receipt");
        var (rejection, state) = ProjectSession.Replay(copy, projectId, rootId);
        Check(rejection == Rejection.None && Larik.Core.Engine.Source(state, documentId) == Source, "replayed source");

        // A small change is stored as a replacement; replay must reach it from a checkpoint.
        var edited = new ProjectSession(copy, state, ActorRole.Owner);
        Check(copy.Checkpoint(), "checkpoint");
        Require(edited.Execute(new ReplaceBodyCommand(
            ContractVersion.Current, Guid.NewGuid(), projectId, actor, actor, DateTimeOffset.UtcNow, 2, documentId,
            Source + "one more line\n", Guid.NewGuid(), Larik.Core.Engine.Revision(state, documentId))));
        Check(copy.ReadBatches()[^1].Events[0] is BodyEdited, "stored replacement");
        var (resumed, latest) = ProjectSession.Replay(copy, projectId, rootId);
        Check(resumed == Rejection.None && Larik.Core.Engine.Source(latest, documentId) == Source + "one more line\n", "replay from checkpoint");
        var template = Path.Combine(root, "template.larik");
        var command = new CreateProjectCommand(
            ContractVersion.Current, Guid.NewGuid(), Guid.NewGuid(), actor, actor, DateTimeOffset.UtcNow, 0,
            "Probe", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        using (var created = Project.Create(template, command, ActorRole.Owner))
        {
            Check(ProjectSession.Replay(created, command.ProjectId, command.ManuscriptId).State.Version == 1, "template replay");
        }

        using (var view = Project.OpenReadOnly(template))
        {
            Check(view.ReadSource().Count == 3, "read-only source view");
        }

        Console.WriteLine("data probe passed");
        return 0;
    }

    private static void Require(Rejection rejection) => Check(rejection == Rejection.None, rejection.ToString());

    private static void Check(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Data probe failed: {what}");
        }
    }
}
