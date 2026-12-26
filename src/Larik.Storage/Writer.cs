using System.Threading.Channels;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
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
    public Task<Rejection> AppendAsync(EventBatch batch) => SendAsync(batch, settled: false);

    /// <param name="settled">Also waits for a checkpoint that the write made due.</param>
    private async Task<Rejection> SendAsync(EventBatch batch, bool settled)
    {
        if (notifyingThread == Environment.CurrentManagedThreadId)
        {
            throw new InvalidOperationException("An observer must not write from its notification.");
        }

        // Checked here, on the caller's flow, before the writer's own thread takes over.
        if (Origin.Current != OriginKind.Human)
        {
            return Rejection.NotPermitted;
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

        var rejection = await write.Done.Task.ConfigureAwait(false);
        if (settled)
        {
            await write.Settled.Task.ConfigureAwait(false);
        }

        return rejection;
    }

    /// <summary>Like <see cref="AppendAsync"/>, waiting for the result. Not for a UI thread.</summary>
    public Rejection Append(EventBatch batch) => SendAsync(batch, settled: true).GetAwaiter().GetResult();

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
                if (rejection == Rejection.None)
                {
                    // The write is durable. A checkpoint can take long, so whoever saved does not wait for it.
                    CheckpointWhenDue();
                }
            }
            catch (Exception error)
            {
                // The transaction rolled back. The sender hears why, and later writes still run.
                write.Done.TrySetException(error);
            }
            finally
            {
                write.Settled.SetResult();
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
                BaselineWhenDue();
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

        void Remember(string text)
        {
            foreach (System.Text.RegularExpressions.Match match in Digests().Matches(text))
            {
                Write("INSERT OR IGNORE INTO history_refs VALUES ($digest)", ("$digest", match.Value));
            }
        }

        // Body changes and their revisions are numbered in event order, to match the base revisions.
        var bodies = 0;
        Rejection Revise(Guid nodeId, Guid revisionId, string source)
        {
            var node = ("$id", (object)nodeId.ToString("D"));
            if (Write("UPDATE nodes SET markdown = $markdown, generation = $generation WHERE node_id = $id AND kind = 'document'",
                    ("$markdown", source), ("$generation", batch.Sequence), node) != 1)
            {
                return Rejection.NotADocument;
            }

            Remember(source);

            // Version 1 events carry no revision.
            if (revisionId != Guid.Empty)
            {
                var revision = ("$revision", (object)revisionId.ToString("D"));
                if (Exists("SELECT 1 FROM revisions WHERE revision_id = $revision", revision))
                {
                    return Rejection.DuplicateRevision;
                }

                var current = CurrentRevision(connection, transaction, nodeId);
                if (batch.BaseRevisionIds is not { } bases || bodies >= bases.Count || bases[bodies] != current)
                {
                    return Rejection.StaleRevision;
                }

                Write("INSERT INTO revisions VALUES ($revision, $id, $base, $sequence)",
                    revision, node, ("$base", current.ToString("D")), ("$sequence", batch.Sequence));
                bodies++;
            }

            Pending(nodeId);
            return Rejection.None;
        }

        // Moves a node between sibling lists, keeping both numbered from zero.
        bool Place(Guid node, Guid from, int fromPosition, Guid to, int position)
        {
            var id = ("$id", (object)node.ToString("D"));
            Write("UPDATE nodes SET position = position - 1 WHERE parent_id = $from AND position > $position AND node_id <> $id",
                ("$from", from.ToString("D")), ("$position", fromPosition), id);
            Write("UPDATE nodes SET position = position + 1 WHERE parent_id = $to AND position >= $position AND node_id <> $id",
                ("$to", to.ToString("D")), ("$position", position), id);
            Pending(node);
            return Write("UPDATE nodes SET parent_id = $to, position = $position, generation = $generation WHERE node_id = $id",
                ("$to", to.ToString("D")), ("$position", position), ("$generation", batch.Sequence), id) == 1;
        }

        void Purge(NodePurged purged)
        {
            Write("UPDATE nodes SET position = position - 1 WHERE parent_id = $trash AND position > $position",
                ("$trash", purged.TrashId.ToString("D")), ("$position", purged.FromPosition));
            var extensions = Exists("SELECT 1 FROM sqlite_master WHERE name = 'extension_state'");
            foreach (var removed in purged.Removed)
            {
                var id = ("$id", (object)removed.ToString("D"));
                Write("DELETE FROM nodes WHERE node_id = $id", id);
                Write("DELETE FROM revisions WHERE node_id = $id", id);
                if (extensions)
                {
                    Write("DELETE FROM extension_state WHERE owner_id = $id", id);
                }

                // The index drops what it no longer finds.
                Pending(removed);
            }

            // Older history and checkpoints still hold the content. The note survives a crash.
            Write("INSERT INTO meta VALUES ('baseline_due', $ids) ON CONFLICT(key) DO UPDATE SET value = value || ',' || $ids",
                ("$ids", string.Join(',', purged.Removed.Concat(purged.Threads ?? []).Select(removed => removed.ToString("D")))));
        }

        string? Body(Guid nodeId)
        {
            using var command = Prepare("SELECT COALESCE(markdown, '') FROM nodes WHERE node_id = $id", [("$id", nodeId.ToString("D"))]);
            return command.ExecuteScalar() as string;
        }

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
                    if (Revise(replaced.NodeId, replaced.RevisionId, replaced.Source) is var full and not Rejection.None)
                    {
                        return full;
                    }

                    break;
                case RevisionNamed:
                    break;
                case TextReplacedKeeping replaced:
                    // The kept draft may name images that the new text no longer does.
                    Remember(replaced.Kept.Source);
                    if (Revise(replaced.NodeId, replaced.RevisionId, replaced.Source) is var unkept and not Rejection.None)
                    {
                        return unkept;
                    }

                    break;
                case BodyEdited edited:
                    if (Body(edited.NodeId) is not { } current)
                    {
                        return Rejection.NotADocument;
                    }

                    if (Engine.TryEdit(current, edited.Replacements) is not { } result || Engine.TextDigest(result) != edited.Sha256)
                    {
                        return Rejection.StaleRevision;
                    }

                    if (Revise(edited.NodeId, edited.RevisionId, result) is var changed and not Rejection.None)
                    {
                        return changed;
                    }

                    break;
                case NodeRenamed renamed:
                    if (Write("UPDATE nodes SET title = $title, generation = $generation WHERE node_id = $id",
                            ("$title", renamed.Title), ("$generation", batch.Sequence), ("$id", renamed.NodeId.ToString("D"))) != 1)
                    {
                        return Rejection.UnknownNode;
                    }

                    Pending(renamed.NodeId);
                    break;
                case NodeMoved moved:
                    if (!Place(moved.NodeId, moved.FromParentId, moved.FromPosition, moved.ParentId, moved.Position))
                    {
                        return Rejection.UnknownNode;
                    }

                    break;
                case NodeTrashed trashed:
                    if (!Place(trashed.NodeId, trashed.FromParentId, trashed.FromPosition, trashed.TrashId, trashed.Position))
                    {
                        return Rejection.UnknownNode;
                    }

                    break;
                case NodeRestored restored:
                    if (!Place(restored.NodeId, restored.TrashId, restored.FromPosition, restored.ParentId, restored.Position))
                    {
                        return Rejection.UnknownNode;
                    }

                    break;
                case DocumentSplit split:
                    if (Body(split.NodeId) is not { } whole || split.Offset <= 0 || split.Offset >= whole.Length)
                    {
                        return Rejection.InvalidBoundary;
                    }

                    Write("UPDATE nodes SET position = position + 1 WHERE parent_id = $parent AND position >= $position",
                        ("$parent", split.ParentId.ToString("D")), ("$position", split.Position));
                    if (!Insert(split.NewNodeId, split.ParentId, split.Position, NodeKinds.Document, split.Title))
                    {
                        return Rejection.DuplicateNode;
                    }

                    if (Revise(split.NodeId, split.RevisionId, whole[..split.Offset]) is var kept and not Rejection.None)
                    {
                        return kept;
                    }

                    if (Revise(split.NewNodeId, split.NewRevisionId, whole[split.Offset..]) is var cut and not Rejection.None)
                    {
                        return cut;
                    }

                    break;
                case DocumentsMerged merged:
                    if (Body(merged.NodeId) is not { } head || Body(merged.SecondId) is not { } tail
                        || Engine.TextDigest(head + tail) != merged.Sha256)
                    {
                        return Rejection.StaleRevision;
                    }

                    if (!Place(merged.SecondId, merged.ParentId, merged.Position, merged.TrashId, merged.TrashPosition))
                    {
                        return Rejection.UnknownNode;
                    }

                    if (Revise(merged.NodeId, merged.RevisionId, head + tail) is var joined and not Rejection.None)
                    {
                        return joined;
                    }

                    break;
                case DocumentsUnmerged parted:
                    if (Body(parted.NodeId) is not { } both || parted.Offset <= 0 || parted.Offset >= both.Length
                        || Engine.TextDigest(both[..parted.Offset]) != parted.Sha256)
                    {
                        return Rejection.StaleRevision;
                    }

                    if (!Place(parted.SecondId, parted.TrashId, parted.TrashPosition, parted.ParentId, parted.Position))
                    {
                        return Rejection.UnknownNode;
                    }

                    if (Revise(parted.NodeId, parted.RevisionId, both[..parted.Offset]) is var first and not Rejection.None)
                    {
                        return first;
                    }

                    break;
                // The event after it writes the change.
                // Details and the asset catalog are kept in the log and checkpoints.
                case NodeDetailsChanged or AssetFolderAdded or AssetAdded or AssetDescribed or AssetRemoved or SourceSaved or SourceRemoved or SpellingSet:
                    break;
                // Kept in the log and checkpoints too. What an earlier version kept in a table is out of date now.
                case ModuleDataStored { Data: var data }:
                    if (Exists("SELECT 1 FROM sqlite_master WHERE name = 'extension_state'"))
                    {
                        Write("DELETE FROM extension_state WHERE module_id = $module AND scope = $scope AND owner_id = $owner AND key = $key",
                            ("$module", data.ModuleId), ("$scope", data.Scope), ("$owner", data.OwnerId.ToString("D")), ("$key", data.Key));
                    }

                    break;
                case ActionUndone or ActionRedone or ChangesApplied:
                    break;
                // Threads are kept only in the log and checkpoints, apart from the text tables.
                case ThreadOpened or ThreadReplied or ThreadResolved or ThreadAssigned or ThreadReattached
                    or ThreadTraitsSet or SuggestionMade or SuggestionDecided:
                    break;
                case NodePurged purged:
                    Purge(purged);
                    break;
                default:
                    throw new InvalidDataException("An event has no storage projection.");
            }
        }

        Write("UPDATE meta SET value = $generation WHERE key = 'content_generation'",
            ("$generation", batch.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return Rejection.None;
    }

    /// <summary>A delimited SHA-256 in hexadecimal, as an asset reference holds.</summary>
    [System.Text.RegularExpressions.GeneratedRegex("asset://[0-9a-f]{32}|(?<![0-9a-f])[0-9a-f]{64}(?![0-9a-f])")]
    private static partial System.Text.RegularExpressions.Regex Digests();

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

        /// <summary>The upkeep after the write is over too.</summary>
        public TaskCompletionSource Settled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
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
