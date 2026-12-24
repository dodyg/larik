using System.Threading.Channels;
using Larik.Application;
using Larik.Contracts;
using Microsoft.Data.Sqlite;

namespace Larik.Storage;

/// <summary>
/// The one writer of a project. Accepted writes are applied one at a time, in the order they were
/// sent. Source, generation, revisions, the batch with its receipt and the pending index work commit
/// together, and observers are told only afterwards.
/// </summary>
public sealed partial class Project : ICommitSource
{
    private const int QueueLength = 64;

    /// <summary>Guards the connection. Readers, the writer and the file operations all take it.</summary>
    private readonly Lock gate = new();

    private readonly Channel<PendingWrite> writes = Channel.CreateBounded<PendingWrite>(
        new BoundedChannelOptions(QueueLength) { SingleReader = true });

    private readonly List<Action<EventBatch>> observers = [];
    private Task writing = Task.CompletedTask;
    private int notifyingThread;

    /// <summary>Hears of an observer that threw. The commit it was told about stands.</summary>
    public Action<Exception>? ObserverFailed { get; set; }

    public (string JournalMode, long Synchronous) Durability
    {
        get
        {
            lock (gate)
            {
                return (Scalar<string>("PRAGMA journal_mode"), Scalar<long>("PRAGMA synchronous"));
            }
        }
    }

    /// <summary>The sequence of the last commit that changed content.</summary>
    public long ContentGeneration
    {
        get
        {
            lock (gate)
            {
                return long.Parse(
                    Scalar<string>("SELECT value FROM meta WHERE key = 'content_generation'"),
                    System.Globalization.CultureInfo.InvariantCulture);
            }
        }
    }

    /// <summary>The current revision of a document; empty when it has none.</summary>
    public Guid Revision(Guid nodeId)
    {
        lock (gate)
        {
            return CurrentRevision(store.Connection, null, nodeId);
        }
    }

    public IDisposable Subscribe(Action<EventBatch> committed)
    {
        lock (observers)
        {
            observers.Add(committed);
        }

        return new Unsubscribe(this, committed);
    }

    /// <summary>
    /// Queues the batch and completes once it is durably committed or refused. Waits for room when
    /// the queue is full, so that no write is dropped.
    /// </summary>
    public async Task<Rejection> AppendAsync(EventBatch batch)
    {
        if (notifyingThread == Environment.CurrentManagedThreadId)
        {
            throw new InvalidOperationException("An observer must not write from its notification.");
        }

        var write = new PendingWrite(batch);
        try
        {
            await writes.Writer.WriteAsync(write).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            throw new ObjectDisposedException(nameof(Project));
        }

        return await write.Done.Task.ConfigureAwait(false);
    }

    /// <summary>Like <see cref="AppendAsync"/>, waiting for the result. Not for a UI thread.</summary>
    public Rejection Append(EventBatch batch) => AppendAsync(batch).GetAwaiter().GetResult();

    private void StartWriting() => writing = Task.Run(WriteQueued);

    /// <summary>Finishes what was accepted and accepts nothing more.</summary>
    private void StopWriting()
    {
        // The writer would wait for itself.
        if (notifyingThread == Environment.CurrentManagedThreadId)
        {
            throw new InvalidOperationException("An observer must not close the project from its notification.");
        }

        writes.Writer.TryComplete();
        writing.GetAwaiter().GetResult();
    }

    private async Task WriteQueued()
    {
        await foreach (var write in writes.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                var rejection = Commit(write.Batch);
                if (rejection == Rejection.None)
                {
                    Notify(write.Batch);
                }

                write.Done.SetResult(rejection);
            }
            catch (Exception error)
            {
                // The transaction rolled back. The sender hears why, and later writes still run.
                write.Done.SetException(error);
            }
        }
    }

    private Rejection Commit(EventBatch batch)
    {
        lock (gate)
        {
            var rejection = store.Append(
                batch, transaction => Apply(store.Connection, transaction, batch), () => reached?.Invoke("commit:before"));
            if (rejection == Rejection.None)
            {
                reached?.Invoke("commit:after");
            }

            return rejection;
        }
    }

    private void Notify(EventBatch batch)
    {
        Action<EventBatch>[] current;
        lock (observers)
        {
            current = [.. observers];
        }

        notifyingThread = Environment.CurrentManagedThreadId;
        try
        {
            foreach (var observer in current)
            {
                try
                {
                    observer(batch);
                }
                catch (Exception error)
                {
                    ObserverFailed?.Invoke(error);
                }
            }
        }
        finally
        {
            notifyingThread = 0;
        }
    }

    /// <summary>Writes the current-state tables for a batch, or says why it does not fit them.</summary>
    private static Rejection Apply(SqliteConnection connection, SqliteTransaction transaction, EventBatch batch)
    {
        SqliteCommand Prepare(string sql, (string Name, object Value)[] parameters)
        {
            var command = Command(connection, sql, parameters);
            command.Transaction = transaction;
            return command;
        }

        int Write(string sql, params (string Name, object Value)[] parameters)
        {
            using var command = Prepare(sql, parameters);
            return command.ExecuteNonQuery();
        }

        bool Exists(string sql, params (string Name, object Value)[] parameters)
        {
            using var command = Prepare(sql, parameters);
            return command.ExecuteScalar() is not null;
        }

        bool Insert(Guid node, Guid parent, int position, string kind, string title) => Write(
            "INSERT OR IGNORE INTO nodes (node_id, parent_id, position, kind, title, generation) VALUES ($id, $parent, $position, $kind, $title, $generation)",
            ("$id", node.ToString("D")), ("$parent", parent.ToString("D")),
            ("$position", position), ("$kind", kind), ("$title", title), ("$generation", batch.Sequence)) == 1;

        void Pending(Guid node) => Write(
            "INSERT INTO search_pending VALUES ($id, $generation) ON CONFLICT(node_id) DO UPDATE SET generation = $generation",
            ("$id", node.ToString("D")), ("$generation", batch.Sequence));

        var bodies = 0;
        foreach (var change in batch.Events)
        {
            switch (change)
            {
                case ProjectCreated project:
                    // System roots are folders with the zero parent.
                    (Guid Id, string Title)[] roots =
                        [(project.ManuscriptId, "Manuscript"), (project.ResearchId, "Research"), (project.TrashId, "Trash")];
                    for (var position = 0; position < roots.Length; position++)
                    {
                        if (!Insert(roots[position].Id, Guid.Empty, position, NodeKinds.Folder, roots[position].Title))
                        {
                            return Rejection.DuplicateNode;
                        }

                        Pending(roots[position].Id);
                    }

                    Write("INSERT INTO meta VALUES ('name', $name)", ("$name", project.Name));
                    break;
                case NodeCreated created:
                    if (!Insert(created.NodeId, created.ParentId, created.Position, created.NodeKind, created.Title))
                    {
                        return Rejection.DuplicateNode;
                    }

                    Pending(created.NodeId);
                    break;
                case BodyReplaced replaced:
                    var node = ("$id", (object)replaced.NodeId.ToString("D"));
                    if (Write("UPDATE nodes SET markdown = $markdown, generation = $generation WHERE node_id = $id AND kind = 'document'",
                            ("$markdown", replaced.Source), ("$generation", batch.Sequence), node) != 1)
                    {
                        return Rejection.NotADocument;
                    }

                    // Version 1 events carry no revision.
                    if (replaced.RevisionId != Guid.Empty)
                    {
                        var revision = ("$revision", (object)replaced.RevisionId.ToString("D"));
                        if (Exists("SELECT 1 FROM revisions WHERE revision_id = $revision", revision))
                        {
                            return Rejection.DuplicateRevision;
                        }

                        var current = CurrentRevision(connection, transaction, replaced.NodeId);
                        if (batch.BaseRevisionIds is not { } bases || bodies >= bases.Count || bases[bodies] != current)
                        {
                            return Rejection.StaleRevision;
                        }

                        Write("INSERT INTO revisions VALUES ($revision, $id, $base, $sequence)",
                            revision, node, ("$base", current.ToString("D")), ("$sequence", batch.Sequence));
                        bodies++;
                    }

                    Pending(replaced.NodeId);
                    break;
                default:
                    throw new InvalidDataException("An event has no storage projection.");
            }
        }

        Write("UPDATE meta SET value = $generation WHERE key = 'content_generation'",
            ("$generation", batch.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return Rejection.None;
    }

    private static Guid CurrentRevision(SqliteConnection connection, SqliteTransaction? transaction, Guid nodeId)
    {
        using var command = Command(
            connection, "SELECT revision_id FROM revisions WHERE node_id = $id ORDER BY rowid DESC LIMIT 1", ("$id", nodeId.ToString("D")));
        command.Transaction = transaction;
        return command.ExecuteScalar() is string found ? Guid.Parse(found) : Guid.Empty;
    }

    private sealed class PendingWrite(EventBatch batch)
    {
        public EventBatch Batch { get; } = batch;

        public TaskCompletionSource<Rejection> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Unsubscribe(Project project, Action<EventBatch> observer) : IDisposable
    {
        private bool done;

        public void Dispose()
        {
            lock (project.observers)
            {
                if (!done)
                {
                    done = true;
                    project.observers.Remove(observer);
                }
            }
        }
    }
}
