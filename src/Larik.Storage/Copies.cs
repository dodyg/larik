using System.Text;
using System.Text.Json;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Microsoft.Data.Sqlite;

namespace Larik.Storage;

/// <summary>What tells one physical copy of a project from another.</summary>
public sealed partial class Project
{
    private const string CopyFile = "copy.id";

    /// <summary>
    /// Empty for the copy a project was created in. A restore sets a new one, so that the device
    /// gives that copy its own replica identity. It is a file of its own, which no archive holds, so
    /// that the restored files stay exactly those of the inventory.
    /// </summary>
    public Guid CopyId
    {
        get
        {
            var path = Path.Combine(directory, CopyFile);
            return File.Exists(path) && Guid.TryParse(File.ReadAllText(path), out var id) ? id : Guid.Empty;
        }
    }

    /// <summary>The sequence of the newest commit.</summary>
    public long Head
    {
        get
        {
            lock (gate)
            {
                return Count("SELECT COALESCE(MAX(sequence), 0) FROM operations");
            }
        }
    }

    internal static void MarkCopy(string directory, Guid copyId) => StorageFiles.WriteDurably(
        Path.Combine(directory, CopyFile), Encoding.ASCII.GetBytes(copyId.ToString("D")));

    /// <summary>
    /// Turns a staged copy into another project: the same documents and IDs within it, one checkpoint
    /// as its baseline, and no operation of the old project.
    /// </summary>
    internal static void Fork(string directory, Guid projectId, LocationFacts? location)
    {
        CheckpointState baseline;
        using (var source = Open(directory, reached: null, location))
        {
            var (rejection, state) = ProjectSession.Replay(source, source.ProjectId, source.RootId);
            if (rejection != Rejection.None || state.Version != source.Head)
            {
                throw new InvalidDataException($"The archived project does not replay: {rejection}.");
            }

            baseline = Engine.Export(state) with { ProjectId = projectId, Operations = [], Replicas = [] };
        }

        var manifestPath = Path.Combine(directory, "manifest.json");
        var manifest = JsonSerializer.Deserialize(File.ReadAllBytes(manifestPath), StorageJson.Default.Manifest)!;
        StorageFiles.WriteDurably(manifestPath, JsonSerializer.SerializeToUtf8Bytes(
            manifest with { ProjectId = projectId }, StorageJson.Default.Manifest));

        using var connection = Connect(Path.Combine(directory, "project.sqlite"), SqliteOpenMode.ReadWrite);
        using var transaction = connection.BeginTransaction(deferred: false);
        void Write(string sql, params (string Name, object Value)[] parameters)
        {
            using var command = Command(connection, sql, parameters);
            command.Transaction = transaction;
            command.ExecuteNonQuery();
        }

        Write("DELETE FROM operations");
        Write("DELETE FROM checkpoints");
        Write("DELETE FROM bodies");
        Write("UPDATE meta SET value = $id WHERE key = 'project_id'", ("$id", projectId.ToString("D")));
        var references = new List<CheckpointBody>();
        foreach (var body in baseline.Bodies)
        {
            var bytes = Encoding.UTF8.GetBytes(body.Source);
            var sha = StorageFiles.Digest(bytes);
            Write("INSERT OR IGNORE INTO bodies VALUES ($sha, $body)", ("$sha", sha), ("$body", bytes));
            references.Add(body with { Source = sha });
        }

        Write("INSERT INTO checkpoints VALUES ($sequence, $sha, $state)",
            ("$sequence", baseline.Version), ("$sha", StorageFiles.Digest(Canonical(baseline))),
            ("$state", Canonical(baseline with { Bodies = references })));
        // An emptied row, like a pruned one, keeps the next commit's sequence after the baseline.
        Write("INSERT INTO operations VALUES ($sequence, $operation, $project, $replica, NULL, x'')",
            ("$sequence", baseline.Version), ("$operation", Guid.NewGuid().ToString("D")),
            ("$project", projectId.ToString("D")), ("$replica", Guid.Empty.ToString("D")));
        transaction.Commit();
    }
}
