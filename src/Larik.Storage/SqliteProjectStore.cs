using System.Text.Json;
using Larik.Application;
using Larik.Contracts;
using Microsoft.Data.Sqlite;

namespace Larik.Storage;

/// <summary>
/// P02 feasibility store for disposable directories only. The project format, writer lock and
/// migrations belong to D02 to D04.
/// </summary>
public sealed class SqliteProjectStore : IProjectStore, IDisposable
{
    private readonly SqliteConnection connection;
    private readonly Guid projectId;

    private SqliteProjectStore(SqliteConnection connection, Guid projectId)
    {
        this.connection = connection;
        this.projectId = projectId;
    }

    public static SqliteProjectStore Open(string databasePath, Guid projectId)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = Project.Openable(databasePath), Pooling = false };
        var connection = new SqliteConnection(builder.ToString());
        try
        {
            connection.Open();
            Run(connection, "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL;");
            Run(connection, """
                CREATE TABLE IF NOT EXISTS operations (
                    sequence INTEGER PRIMARY KEY,
                    operation_id TEXT NOT NULL UNIQUE,
                    project_id TEXT NOT NULL,
                    replica_id TEXT NOT NULL,
                    replica_sequence INTEGER,
                    payload BLOB NOT NULL,
                    UNIQUE (project_id, replica_id, replica_sequence)
                ) STRICT;
                """);
            return new SqliteProjectStore(connection, projectId);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public Rejection Append(EventBatch batch) => Append(batch, project: null, beforeCommit: null);

    /// <summary>
    /// <paramref name="project"/> writes the current-state tables in the same transaction. A rejection
    /// from it rolls everything back.
    /// </summary>
    internal Rejection Append(EventBatch batch, Func<SqliteTransaction, Rejection>? project, Action? beforeCommit)
    {
        if (Origin.Current != OriginKind.Human)
        {
            return Rejection.NotPermitted;
        }

        if (batch.ProjectId != projectId)
        {
            return Rejection.WrongProject;
        }

        var payload = JsonSerializer.SerializeToUtf8Bytes(batch, LarikJson.Default.EventBatch);

        // An immediate transaction takes the write lock before the version check.
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM operations WHERE operation_id = $id)";
        command.Parameters.AddWithValue("$id", batch.OperationId.ToString("D"));
        if ((long)command.ExecuteScalar()! != 0)
        {
            return Rejection.DuplicateOperation;
        }

        command.CommandText = "SELECT COALESCE(MAX(sequence), 0) FROM operations";
        var version = (long)command.ExecuteScalar()!;
        if (batch.BaseVersion != version)
        {
            return Rejection.StaleVersion;
        }

        if (batch.Sequence - 1 != version)
        {
            return Rejection.SequenceGap;
        }

        command.Parameters.AddWithValue("$project", batch.ProjectId.ToString("D"));
        command.Parameters.AddWithValue("$replica", batch.ReplicaId.ToString("D"));
        var numbered = batch.SchemaVersion > 1;
        if (numbered)
        {
            command.CommandText =
                "SELECT COALESCE(MAX(replica_sequence), 0) FROM operations WHERE project_id = $project AND replica_id = $replica";
            if (batch.ReplicaSequence - 1 != (long)command.ExecuteScalar()!)
            {
                return Rejection.SequenceGap;
            }
        }

        command.CommandText = "INSERT INTO operations (sequence, operation_id, project_id, replica_id, replica_sequence, payload) "
            + "VALUES ($sequence, $id, $project, $replica, $replicaSequence, $payload)";
        command.Parameters.AddWithValue("$sequence", batch.Sequence);
        command.Parameters.AddWithValue("$replicaSequence", numbered ? batch.ReplicaSequence : DBNull.Value);
        command.Parameters.AddWithValue("$payload", payload);
        command.ExecuteNonQuery();
        if (project?.Invoke(transaction) is { } rejection && rejection != Rejection.None)
        {
            return rejection;
        }

        beforeCommit?.Invoke();
        transaction.Commit();
        return Rejection.None;
    }

    public IReadOnlyList<EventBatch> ReadBatches()
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT payload FROM operations WHERE project_id = $project AND length(payload) > 0 ORDER BY sequence";
        command.Parameters.AddWithValue("$project", projectId.ToString("D"));
        using var reader = command.ExecuteReader();
        var batches = new List<EventBatch>();
        while (reader.Read())
        {
            var payload = reader.GetFieldValue<byte[]>(0);
            batches.Add(JsonSerializer.Deserialize(payload, LarikJson.Default.EventBatch)
                ?? throw new InvalidDataException("A committed batch is empty."));
        }

        return batches;
    }

    public CheckpointState? ReadCheckpoint() => null;

    public IReadOnlyList<byte[]> ReadPayloads(long afterSequence)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT payload FROM operations WHERE project_id = $project AND sequence > $after ORDER BY sequence";
        command.Parameters.AddWithValue("$project", projectId.ToString("D"));
        command.Parameters.AddWithValue("$after", afterSequence);
        using var reader = command.ExecuteReader();
        var payloads = new List<byte[]>();
        while (reader.Read())
        {
            payloads.Add(reader.GetFieldValue<byte[]>(0));
        }

        return payloads;
    }

    internal SqliteConnection Connection => connection;

    public void Dispose() => connection.Dispose();

    private static void Run(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
