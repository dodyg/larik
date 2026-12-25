using Larik.Contracts;

namespace Larik.Application;

/// <summary>Writes one document durably.</summary>
public interface ISaveSink
{
    Task<Rejection> SaveAsync(Guid documentId, string source);
}

/// <summary>One-shot delays whose callbacks run on the UI thread. A disposed one never runs.</summary>
public interface ITimers
{
    IDisposable After(TimeSpan due, Action callback);
}

public enum SaveStatus
{
    Saved,
    Unsaved,
    Saving,
    Failed,
}

/// <summary>
/// Tracks what each dirty buffer still owes to storage. A document is written after 750 ms without
/// an edit, or two seconds after its first unsaved edit, or at once on request. Only a durable
/// commit is acknowledged, and only for the generation it covered. UI thread only.
/// </summary>
public sealed class SaveCoordinator(
    ISaveSink sink, ITimers timers, IUiDispatcher ui, Action<Guid, long> acknowledged) : IDisposable
{
    public static readonly TimeSpan Idle = TimeSpan.FromMilliseconds(750);
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(2);

    private readonly Dictionary<Guid, Document> documents = [];
    private readonly List<TaskCompletionSource<bool>> waiting = [];
    private bool disposed;

    /// <summary>Raised after a status may have changed.</summary>
    public event Action<Guid>? Changed;

    /// <summary><paramref name="read"/> returns the buffer's current text when it is time to write it.</summary>
    public void Edited(Guid documentId, long generation, Func<string> read)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!documents.TryGetValue(documentId, out var document))
        {
            documents[documentId] = document = new Document();
        }

        (document.Latest, document.Read, document.Error) = (generation, read, null);
        document.Idle?.Dispose();
        document.Idle = timers.After(Idle, () => Flush(documentId));
        document.Deadline ??= timers.After(Longest, () => Flush(documentId));
        Changed?.Invoke(documentId);
    }

    /// <summary>Writes now: on a document switch, on close, and before a structural change.</summary>
    public void Flush(Guid documentId)
    {
        if (disposed || !documents.TryGetValue(documentId, out var document) || document.Latest <= document.Saved)
        {
            return;
        }

        document.StopTimers();
        if (document.Sending)
        {
            document.Again = true;
            return;
        }

        var generation = document.Latest;
        var text = document.Read!();
        (document.Sending, document.Again, document.Error) = (true, false, null);
        Changed?.Invoke(documentId);

        Task<Rejection> saving;
        try
        {
            saving = sink.SaveAsync(documentId, text);
        }
        catch (Exception error)
        {
            saving = Task.FromException<Rejection>(error);
        }

        saving.ContinueWith(
            done => ui.Post(() => Finished(documentId, document, generation, done)),
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>Writes everything. True only when nothing is left unsaved.</summary>
    public Task<bool> FlushAllAsync()
    {
        var done = new TaskCompletionSource<bool>();
        waiting.Add(done);
        foreach (var documentId in documents.Keys.ToList())
        {
            Flush(documentId);
        }

        Settle();
        return done.Task;
    }

    /// <summary>Sends every failed document again.</summary>
    public void Retry()
    {
        foreach (var (documentId, document) in documents.ToList())
        {
            if (document.Error is not null)
            {
                Flush(documentId);
            }
        }
    }

    public SaveStatus Status(Guid documentId) =>
        !documents.TryGetValue(documentId, out var document) ? SaveStatus.Saved
        : document.Sending ? SaveStatus.Saving
        : document.Error is not null ? SaveStatus.Failed
        : document.Latest > document.Saved ? SaveStatus.Unsaved
        : SaveStatus.Saved;

    /// <summary>Why something is not saved, whichever document it is in.</summary>
    public string? AnyFailure => documents.Values.FirstOrDefault(document => document.Error is not null)?.Error;

    public string? Failure(Guid documentId) => documents.GetValueOrDefault(documentId)?.Error;

    /// <summary>The text that is not durable yet, for saving a copy elsewhere.</summary>
    public IReadOnlyList<(Guid Document, string Text)> Unsaved() =>
        [.. documents.Where(pair => pair.Value.Latest > pair.Value.Saved).Select(pair => (pair.Key, pair.Value.Read!()))];

    public void Dispose()
    {
        disposed = true;
        foreach (var document in documents.Values)
        {
            document.StopTimers();
        }

        foreach (var done in waiting)
        {
            done.TrySetResult(Unsaved().Count == 0);
        }

        waiting.Clear();
    }

    private void Finished(Guid documentId, Document document, long generation, Task<Rejection> done)
    {
        document.Sending = false;
        var error = done.IsCompletedSuccessfully
            ? done.Result == Rejection.None ? null : $"The project refused the change: {done.Result}."
            : done.Exception?.InnerException?.Message ?? "The save was cancelled.";
        if (error is null)
        {
            document.Saved = Math.Max(document.Saved, generation);
            acknowledged(documentId, generation);
        }
        else
        {
            // Nothing is retried by itself. A later edit, Retry or closing sends it again.
            document.Error = error;
            document.Again = false;
        }

        Changed?.Invoke(documentId);
        if (document.Again)
        {
            Flush(documentId);
        }

        Settle();
    }

    /// <summary>Answers those waiting once no write is on its way.</summary>
    private void Settle()
    {
        if (documents.Values.Any(document => document.Sending))
        {
            return;
        }

        var saved = documents.Values.All(document => document.Latest <= document.Saved);
        var answered = waiting.ToList();
        waiting.Clear();
        foreach (var done in answered)
        {
            done.TrySetResult(saved);
        }
    }

    private sealed class Document
    {
        public long Latest;
        public long Saved;
        public Func<string>? Read;
        public IDisposable? Idle;
        public IDisposable? Deadline;
        public bool Sending;
        public bool Again;
        public string? Error;

        public void StopTimers()
        {
            Idle?.Dispose();
            Deadline?.Dispose();
            Idle = null;
            Deadline = null;
        }
    }
}
