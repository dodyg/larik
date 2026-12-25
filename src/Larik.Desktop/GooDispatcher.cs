using System.Collections.Concurrent;
using System.Diagnostics;
using Goo;
using Larik.Application;

namespace Larik.Desktop;

/// <summary>
/// Runs actions on the thread of the window, in the order they came. Goo stops doing so once the window
/// is gone, and then <see cref="Finish"/> does, so that the last saves can still be made.
/// </summary>
internal sealed class GooDispatcher : IUiDispatcher
{
    private readonly BlockingCollection<Action> waiting = [];

    public void Post(Action action)
    {
        waiting.Add(action);
        Goo.Application.Post(() =>
        {
            if (waiting.TryTake(out var next))
            {
                next();
            }
        });
    }

    /// <summary>After the window: runs what is posted until the work is done. False when that takes too long.</summary>
    public bool Finish(Task work, TimeSpan patience)
    {
        // What follows an await must not wait for the window either.
        SynchronizationContext.SetSynchronizationContext(null);
        var began = Stopwatch.GetTimestamp();
        while (!work.IsCompleted && Stopwatch.GetElapsedTime(began) < patience)
        {
            if (waiting.TryTake(out var next, TimeSpan.FromMilliseconds(20)))
            {
                next();
            }
        }

        return work.IsCompleted;
    }
}
