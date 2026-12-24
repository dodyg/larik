using Larik.Contracts;

namespace Larik.Application;

/// <summary>Announces batches once they are durable.</summary>
public interface ICommitSource
{
    /// <summary>
    /// Calls back once for each later commit, in commit order, until disposed. The callback must be
    /// short and must not write.
    /// </summary>
    IDisposable Subscribe(Action<EventBatch> committed);
}
