using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Storage;

namespace Larik.Desktop;

/// <summary>
/// P02 smoke path for published binaries: fixed commands through generated JSON, the F# engine,
/// a disposable SQLite store and replay. The digest must match on every target.
/// </summary>
internal static class CreateProbe
{
    private static readonly Guid Project = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Root = new("10000000-0000-0000-0000-000000000002");
    private static readonly Guid Folder = new("10000000-0000-0000-0000-000000000003");
    private static readonly Guid Scene = new("10000000-0000-0000-0000-000000000004");

    public static int Run(string directory, string? expectedDigest)
    {
        if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
        {
            return Fail("The probe needs a new or empty directory.");
        }

        Directory.CreateDirectory(directory);
        var database = Path.Combine(directory, "project.sqlite");
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);

        string committed;
        using (var store = SqliteProjectStore.Open(database, Project))
        {
            var session = new ProjectSession(store, Engine.Empty(Project, Root), ActorRole.Owner);
            CreateNodeCommand[] commands =
            [
                Create(0, Folder, Root, NodeKinds.Folder, "Chapter é فصل 𝄞"),
                Create(1, Scene, Folder, NodeKinds.Document, "Scene one"),
            ];

            foreach (var command in commands)
            {
                var json = JsonSerializer.SerializeToUtf8Bytes(command, LarikJson.Default.CreateNodeCommand);
                var decoded = JsonSerializer.Deserialize(json, LarikJson.Default.CreateNodeCommand);
                if (decoded != command || session.Execute(decoded) != Rejection.None)
                {
                    return Fail("A create command did not commit.");
                }
            }

            var stale = Create(0, Guid.Parse("10000000-0000-0000-0000-000000000005"), Root, NodeKinds.Folder, "Stale");
            if (session.Execute(stale) != Rejection.StaleVersion || session.State.Version != 2)
            {
                return Fail("A stale base was not rejected without increment.");
            }

            committed = Canonical(session.State);
        }

        using var reopened = SqliteProjectStore.Open(database, Project);
        var (rejection, replayed) = ProjectSession.Replay(reopened, Project, Root);
        if (rejection != Rejection.None || Canonical(replayed) != committed)
        {
            return Fail($"Replay differs from committed state: {rejection}.");
        }

        var batches = reopened.ReadBatches()
            .Select(batch => JsonSerializer.Serialize(batch, LarikJson.Default.EventBatch));
        var digest = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', batches.Prepend(committed)))));

        Console.WriteLine($"architecture={RuntimeInformation.ProcessArchitecture}");
        Console.WriteLine($"nativeAot={!RuntimeFeature.IsDynamicCodeSupported}");
        Console.WriteLine($"version={replayed.Version}");
        Console.WriteLine($"allocatedBytes={GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore}");
        Console.WriteLine($"digest={digest}");

        return expectedDigest is null || expectedDigest == digest ? 0 : Fail("Digest differs from the expected value.");
    }

    private static CreateNodeCommand Create(long expectedVersion, Guid node, Guid parent, string kind, string title) =>
        new(
            ContractVersion.Current,
            node,
            Project,
            new Guid("20000000-0000-0000-0000-000000000001"),
            new Guid("30000000-0000-0000-0000-000000000001"),
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
            expectedVersion,
            node,
            parent,
            kind,
            title);

    private static string Canonical(ProjectState state) =>
        JsonSerializer.Serialize(Engine.Snapshot(state), LarikJson.Default.ProjectSnapshot);

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
