using System.Text;
using System.Text.Json;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Microsoft.Data.Sqlite;

namespace Larik.Storage;

/// <summary>When a checkpoint is due: after this many batches or this much new log, whichever is first.</summary>
public sealed record CheckpointPolicy(int Batches = 1000, long Bytes = 64L << 20);

/// <summary>
/// Verified checkpoints of the complete state, and the pruning they allow. The newest two are kept.
/// History older than thirty days that the older of them covers loses its payload; its row stays as
/// the receipt of its operation.
/// </summary>
public sealed partial class Project
{
    private const int Retained = 2;
    private static readonly TimeSpan UndoFloor = TimeSpan.FromDays(30);

    public CheckpointPolicy CheckpointPolicy { get; set; } = new();

    /// <summary>Only retention reads the time. It never decides a conflict.</summary>
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>Hears why a checkpoint was not made. The commit before it stands.</summary>
    public Action<Exception>? CheckpointFailed { get; set; }

    /// <summary>The sequences of the stored checkpoints, oldest first.</summary>
    public IReadOnlyList<long> Checkpoints
    {
        get
        {
            lock (gate)
            {
                return CheckpointSequences();
            }
        }
    }

    public CheckpointState? ReadCheckpoint()
    {
        lock (gate)
        {
            foreach (var sequence in CheckpointSequences().Reverse())
            {
                if (Load(sequence) is { } verified)
                {
                    return verified;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Makes a checkpoint of the committed state and prunes what it allows. False when the newest one
    /// is already current, or when it could not be made and verified.
    /// </summary>
    public bool Checkpoint()
    {
        lock (gate)
        {
            try
            {
                var head = Count("SELECT COALESCE(MAX(sequence), 0) FROM operations");
                if (head == 0 || (CheckpointSequences().LastOrDefault() == head && ReadCheckpoint()?.Version == head))
                {
                    return false;
                }

                var state = Replayed();
                Save(state);
                Prune(state);
                return true;
            }
            catch (Exception error) when (error is InvalidDataException or SqliteException or JsonException)
            {
                CheckpointFailed?.Invoke(error);
                return false;
            }
        }
    }

    /// <summary>
    /// Finishes a permanent deletion: a checkpoint of the state without the deleted content becomes
    /// the only one, and the history that mentions it loses its payload. Safe to run again. A
    /// failure is reported and retried at the next commit or open.
    /// </summary>
    private void BaselineWhenDue()
    {
        try
        {
            using var note = Command("SELECT value FROM meta WHERE key = 'baseline_due'");
            if (note.ExecuteScalar() is not string ids)
            {
                return;
            }

            reached?.Invoke("baseline:before");
            var state = Replayed();
            Save(state);
            Transact(transaction =>
            {
                Execute(transaction, "DELETE FROM checkpoints WHERE sequence < $head", ("$head", state.Version));
                Retire(transaction);
                foreach (var id in ids.Split(','))
                {
                    Execute(transaction,
                        "UPDATE operations SET payload = x'' WHERE sequence <= $head AND instr(CAST(payload AS TEXT), $id) > 0",
                        ("$head", state.Version), ("$id", id));
                }
            });
            // Earlier writes left copies in free pages, so rewrite the file and empty the log.
            Run(store.Connection, "VACUUM");
            Run(store.Connection, "PRAGMA wal_checkpoint(TRUNCATE)");
            Transact(transaction => Execute(transaction, "DELETE FROM meta WHERE key = 'baseline_due'"));
        }
        catch (Exception error)
        {
            CheckpointFailed?.Invoke(error);
        }
    }

    /// <summary>Runs after a commit, so nothing it throws may reach the sender of that commit.</summary>
    private void CheckpointWhenDue()
    {
        try
        {
            lock (gate)
            {
                CheckpointIfDue();
            }
        }
        catch (Exception error)
        {
            CheckpointFailed?.Invoke(error);
        }
    }

    private void CheckpointIfDue()
    {
        var last = Count("SELECT COALESCE(MAX(sequence), 0) FROM checkpoints");
        var batches = Count("SELECT COUNT(*) FROM operations WHERE sequence > $last", ("$last", last));
        var bytes = Count("SELECT COALESCE(SUM(length(payload)), 0) FROM operations WHERE sequence > $last", ("$last", last));
        if (batches >= CheckpointPolicy.Batches || bytes >= CheckpointPolicy.Bytes)
        {
            Checkpoint();
        }
    }

    /// <summary>The committed state, which must agree with the current-state tables.</summary>
    private ProjectState Replayed()
    {
        var (rejection, state) = ProjectSession.Replay(this, ProjectId, RootId);
        if (rejection != Rejection.None || state.Version != Count("SELECT MAX(sequence) FROM operations"))
        {
            throw new InvalidDataException($"The log does not replay to its end: {rejection}.");
        }

        if (ReadDocuments().Any(document => Engine.Source(state, document.NodeId) != document.Body))
        {
            throw new InvalidDataException("The replayed state and the stored sources differ.");
        }

        return state;
    }

    private static byte[] Canonical(CheckpointState state) =>
        JsonSerializer.SerializeToUtf8Bytes(state, LarikJson.Default.CheckpointState);

    private IReadOnlyList<long> CheckpointSequences()
    {
        using var command = Command("SELECT sequence FROM checkpoints ORDER BY sequence");
        using var reader = command.ExecuteReader();
        var sequences = new List<long>();
        while (reader.Read())
        {
            sequences.Add(reader.GetInt64(0));
        }

        return sequences;
    }

    /// <summary>A stored checkpoint with its bodies put back, or null when it does not verify.</summary>
    private CheckpointState? Load(long sequence, SqliteTransaction? transaction = null)
    {
        try
        {
            using var command = Command("SELECT sha256, state FROM checkpoints WHERE sequence = $sequence", ("$sequence", sequence));
            command.Transaction = transaction;
            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            var sha = reader.GetString(0);
            var stored = JsonSerializer.Deserialize(reader.GetFieldValue<byte[]>(1), LarikJson.Default.CheckpointState)!;
            var bodies = stored.Bodies.Select(body => body with { Source = Encoding.UTF8.GetString(ReadBody(body.Source, transaction)) });
            var state = stored with { Bodies = [.. bodies] };
            return state.SchemaVersion <= ContractVersion.Current && state.Version == sequence
                && StorageFiles.Digest(Canonical(state)) == sha
                ? state
                : null;
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or InvalidOperationException)
        {
            return null;
        }
    }

    private byte[] ReadBody(string sha, SqliteTransaction? transaction)
    {
        using var command = Command("SELECT body FROM bodies WHERE sha256 = $sha", ("$sha", sha));
        command.Transaction = transaction;
        return command.ExecuteScalar() as byte[] ?? throw new InvalidDataException("A checkpoint body is missing.");
    }

    private void Save(ProjectState state)
    {
        var complete = Engine.Export(state);
        var canonical = Canonical(complete);
        Transact(transaction =>
        {
            var references = new List<CheckpointBody>();
            foreach (var body in complete.Bodies)
            {
                var bytes = Encoding.UTF8.GetBytes(body.Source);
                var sha = StorageFiles.Digest(bytes);
                Execute(transaction, "INSERT OR IGNORE INTO bodies VALUES ($sha, $body)", ("$sha", sha), ("$body", bytes));
                if (!ReadBody(sha, transaction).AsSpan().SequenceEqual(bytes))
                {
                    throw new InvalidDataException("A stored body differs from another with the same digest.");
                }

                references.Add(body with { Source = sha });
            }

            Execute(transaction, "INSERT OR REPLACE INTO checkpoints VALUES ($sequence, $sha, $state)",
                ("$sequence", complete.Version), ("$sha", StorageFiles.Digest(canonical)),
                ("$state", Canonical(complete with { Bodies = references })));
            if (Load(complete.Version, transaction) is not { } read || !Canonical(Engine.Export(Engine.Restore(read))).AsSpan().SequenceEqual(canonical))
            {
                throw new InvalidDataException("The checkpoint does not read back.");
            }

            Retire(transaction, read);
            reached?.Invoke("checkpoint:before");
        });
        reached?.Invoke("checkpoint:after");
    }

    /// <summary>Keeps the newest verified checkpoints and the bodies they use.</summary>
    /// <param name="verified">One just read back, which need not be read again.</param>
    private void Retire(SqliteTransaction transaction, CheckpointState? verified = null)
    {
        var sequences = new List<long>();
        using (var command = Command("SELECT sequence FROM checkpoints ORDER BY sequence DESC"))
        {
            command.Transaction = transaction;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                sequences.Add(reader.GetInt64(0));
            }
        }

        var used = new HashSet<string>(StringComparer.Ordinal);
        var kept = 0;
        foreach (var sequence in sequences)
        {
            if (kept < Retained && (sequence == verified?.Version ? verified : Load(sequence, transaction)) is { } state)
            {
                kept++;
                used.UnionWith(state.Bodies.Select(body => StorageFiles.Digest(Encoding.UTF8.GetBytes(body.Source))));
            }
            else
            {
                Execute(transaction, "DELETE FROM checkpoints WHERE sequence = $sequence", ("$sequence", sequence));
            }
        }

        var stored = new List<string>();
        using (var command = Command("SELECT sha256 FROM bodies"))
        {
            command.Transaction = transaction;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                stored.Add(reader.GetString(0));
            }
        }

        foreach (var sha in stored.Where(sha => !used.Contains(sha)))
        {
            Execute(transaction, "DELETE FROM bodies WHERE sha256 = $sha", ("$sha", sha));
        }
    }

    /// <summary>
    /// Empties old payloads that the oldest checkpoint covers, after replaying from it to the current
    /// state. Needs two checkpoints, so that damage to one does not lose the project.
    /// </summary>
    private void Prune(ProjectState current)
    {
        var sequences = CheckpointSequences();
        if (sequences.Count < Retained || Load(sequences[0]) is not { } oldest)
        {
            return;
        }

        var replayed = Replaying.Run(Engine.Restore(oldest), store.ReadPayloads(oldest.Version));
        if (!replayed.Accepted || !Canonical(Engine.Export(replayed.State)).AsSpan().SequenceEqual(Canonical(Engine.Export(current))))
        {
            throw new InvalidDataException("Replay from the oldest checkpoint does not reach the current state.");
        }

        var limit = Clock.GetUtcNow() - UndoFloor;
        var expired = new List<long>();
        using (var command = Command(
                   "SELECT sequence, payload FROM operations WHERE sequence <= $oldest AND length(payload) > 0 ORDER BY sequence",
                   ("$oldest", oldest.Version)))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var batch = JsonSerializer.Deserialize(reader.GetFieldValue<byte[]>(1), LarikJson.Default.EventBatch)!;
                if (batch.Timestamp > limit)
                {
                    break;
                }

                expired.Add(reader.GetInt64(0));
            }
        }

        Transact(transaction =>
        {
            foreach (var sequence in expired)
            {
                Execute(transaction, "UPDATE operations SET payload = x'' WHERE sequence = $sequence", ("$sequence", sequence));
            }
        });
    }
}
