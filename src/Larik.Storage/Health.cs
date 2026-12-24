using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Microsoft.Data.Sqlite;

namespace Larik.Storage;

/// <param name="Code">What kind of fault, stable across versions.</param>
public sealed record HealthFinding(string Code, string Subject, string Detail);

/// <summary>
/// What is wrong with an open project, and a repaired copy of it. Checking writes nothing, and repair
/// only ever makes a new project: the one that was found faulty stays as it is.
/// </summary>
public sealed partial class Project
{
    public IReadOnlyList<HealthFinding> Health()
    {
        lock (gate)
        {
            var found = new List<HealthFinding>();
            if (Scalar<string>("PRAGMA integrity_check") != "ok")
            {
                found.Add(new("integrity", "project.sqlite", "The database failed its integrity check."));
            }

            CheckJournal(found);
            found.AddRange(DamagedCheckpoints().Select(sequence => new HealthFinding(
                "checkpoint-damaged", $"{sequence}", "The checkpoint does not match its digest or cannot be read.")));
            CheckState(found);
            CheckOriginals(found);
            return found;
        }
    }

    /// <summary>
    /// Copies the project into a new folder and repairs what can be repaired from what is there:
    /// damaged checkpoints are left out and the current tables are rewritten from the log. A missing
    /// original stays missing. Returns what the copy still lacks.
    /// </summary>
    public IReadOnlyList<HealthFinding> RepairCopy(string destination)
    {
        lock (gate)
        {
            if (Directory.Exists(destination))
            {
                throw new IOException("The destination already exists.");
            }

            var damaged = DamagedCheckpoints();
            var (rejection, state) = ProjectSession.Replay(this, ProjectId, RootId);
            var replayed = rejection == Rejection.None && state.Version == Count("SELECT COALESCE(MAX(sequence), 0) FROM operations")
                ? Engine.Export(state)
                : null;

            DirectoryInstall.Run(destination, Guid.NewGuid(), "repair", staging =>
            {
                var originals = Path.Combine(staging, "assets", "originals");
                Directory.CreateDirectory(originals);
                File.Copy(Path.Combine(directory, "manifest.json"), Path.Combine(staging, "manifest.json"));
                foreach (var (digest, extension) in ReadAssets())
                {
                    var source = OriginalPath(digest, extension);
                    if (File.Exists(source) && StorageFiles.DigestFile(source) == digest)
                    {
                        File.Copy(source, Path.Combine(originals, Path.GetFileName(source)));
                    }
                }

                var database = Path.Combine(staging, "project.sqlite");
                BackupDatabase(database);
                using (var copy = Connect(database, SqliteOpenMode.ReadWrite))
                {
                    Run(copy, "BEGIN");
                    foreach (var sequence in damaged)
                    {
                        Run(copy, "DELETE FROM checkpoints WHERE sequence = $sequence", ("$sequence", sequence));
                    }

                    if (replayed is not null)
                    {
                        Rewrite(copy, replayed);
                    }

                    Run(copy, "COMMIT");
                    Run(copy, "PRAGMA journal_mode=DELETE");
                }

                MarkCopy(staging, Guid.NewGuid());
            }, reached);

            var left = new List<HealthFinding>();
            using var repaired = Open(destination);
            left.AddRange(repaired.Health());
            return left;
        }
    }

    private static void Rewrite(SqliteConnection copy, CheckpointState state)
    {
        var bodies = state.Bodies.ToDictionary(body => body.NodeId, body => body.Source);
        foreach (var node in state.Nodes)
        {
            var body = node.Kind == NodeKinds.Document ? bodies.GetValueOrDefault(node.NodeId, "") : null;
            Run(copy,
                "INSERT INTO nodes (node_id, parent_id, position, kind, title, markdown) VALUES ($id, $parent, $position, $kind, $title, $body) "
                + "ON CONFLICT (node_id) DO UPDATE SET parent_id = $parent, position = $position, kind = $kind, title = $title, markdown = $body",
                ("$id", node.NodeId.ToString("D")), ("$parent", node.ParentId.ToString("D")), ("$position", node.Position),
                ("$kind", node.Kind), ("$title", node.Title), ("$body", (object?)body ?? DBNull.Value));
        }

        var known = state.Nodes.Select(node => node.NodeId).Concat(state.Roots).ToHashSet();
        var extra = new List<string>();
        using (var command = Command(copy, "SELECT node_id FROM nodes"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (!known.Contains(Guid.Parse(reader.GetString(0))))
                {
                    extra.Add(reader.GetString(0));
                }
            }
        }

        foreach (var id in extra)
        {
            Run(copy, "DELETE FROM nodes WHERE node_id = $id", ("$id", id));
        }
    }

    private void CheckJournal(List<HealthFinding> found)
    {
        var sequences = new List<long>();
        using (var command = Command("SELECT sequence FROM operations ORDER BY sequence"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                sequences.Add(reader.GetInt64(0));
            }
        }

        for (var i = 1; i < sequences.Count; i++)
        {
            if (sequences[i] != sequences[i - 1] + 1)
            {
                found.Add(new("journal-gap", $"{sequences[i - 1] + 1}", "Commits are missing from the log."));
            }
        }

        if (sequences is [> 1 and var first, ..] && !CheckpointSequences().Any(sequence => sequence >= first - 1))
        {
            found.Add(new("journal-gap", "1", "The start of the log is missing and no checkpoint covers it."));
        }
    }

    private List<long> DamagedCheckpoints() => [.. CheckpointSequences().Where(sequence => Load(sequence) is null)];

    private void CheckState(List<HealthFinding> found)
    {
        var (rejection, state) = ProjectSession.Replay(this, ProjectId, RootId);
        if (rejection != Rejection.None || state.Version != Count("SELECT COALESCE(MAX(sequence), 0) FROM operations"))
        {
            found.Add(new("replay-failed", $"{state.Version}", $"The log does not replay to its end: {rejection}."));
            return;
        }

        var rows = new Dictionary<Guid, (string Parent, long Position, string Title, string Body)>();
        using (var command = Command("SELECT node_id, parent_id, position, title, COALESCE(markdown, '') FROM nodes"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                rows[Guid.Parse(reader.GetString(0))] =
                    (reader.GetString(1), reader.GetInt64(2), reader.GetString(3), reader.GetString(4));
            }
        }

        var complete = Engine.Export(state);
        foreach (var root in complete.Roots)
        {
            rows.Remove(root);
        }

        foreach (var node in complete.Nodes)
        {
            if (!rows.Remove(node.NodeId, out var row))
            {
                found.Add(new("missing-record", node.NodeId.ToString("D"), "The log has this item and the tables do not."));
            }
            else if (row != (node.ParentId.ToString("D"), node.Position, node.Title, Engine.Source(state, node.NodeId)))
            {
                found.Add(new("state-mismatch", node.NodeId.ToString("D"), "The tables differ from the log."));
            }
        }

        found.AddRange(rows.Keys.Select(id => new HealthFinding(
            "extra-record", id.ToString("D"), "The tables have this item and the log does not.")));
    }

    private void CheckOriginals(List<HealthFinding> found)
    {
        foreach (var (digest, extension) in ReadAssets())
        {
            var path = OriginalPath(digest, extension);
            if (!File.Exists(path))
            {
                found.Add(new("missing-original", digest, "The original file is gone. It cannot be made again."));
            }
            else if (StorageFiles.DigestFile(path) != digest)
            {
                found.Add(new("damaged-original", digest, "The original file does not match its digest."));
            }
        }
    }
}
