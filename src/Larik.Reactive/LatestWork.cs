using Larik.Application;
using R3;

namespace Larik.Reactive;

/// <summary>
/// Waits for a pause in submissions, works the newest input in the background and publishes its
/// result only if nothing newer was submitted and the owner is still alive.
/// </summary>
public sealed class LatestWork<TInput, TResult> : ILatestWork<TInput>
{
    private readonly Subject<(long Sequence, TInput Input)> submissions = new();
    private readonly IDisposable subscription;
    private readonly Lock gate = new();
    private CancellationTokenSource current = new();
    private long latest;
    private bool disposed;

    public LatestWork(
        Func<TInput, CancellationToken, TResult> work,
        Action<TResult> publish,
        IUiDispatcher ui,
        TimeSpan pause,
        TimeProvider time,
        Action<Exception>? failed = null)
    {
        subscription = submissions
            .Debounce(pause, time)
            .SubscribeAwait(
                async (item, switched) =>
                {
                    CancellationToken superseded;
                    lock (gate)
                    {
                        if (disposed || item.Sequence != latest)
                        {
                            return;
                        }

                        superseded = current.Token;
                    }

                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(switched, superseded);
                    try
                    {
                        var result = await Task.Run(() => work(item.Input, superseded), linked.Token)
                            .ConfigureAwait(false);
                        ui.Post(() =>
                        {
                            if (IsCurrent(item.Sequence))
                            {
                                publish(result);
                            }
                        });
                    }
                    catch (OperationCanceledException) when (linked.IsCancellationRequested)
                    {
                    }
                    catch (Exception error)
                    {
                        // Analysis is optional. Report it and keep the stream alive.
                        failed?.Invoke(error);
                    }
                },
                AwaitOperation.Switch);
    }

    public void Submit(TInput input)
    {
        long sequence;
        CancellationTokenSource superseded;
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            sequence = ++latest;
            superseded = current;
            current = new CancellationTokenSource();
        }

        superseded.Cancel();
        submissions.OnNext((sequence, input));
    }

    public void Dispose()
    {
        CancellationTokenSource running;
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            running = current;
        }

        running.Cancel();
        subscription.Dispose();
        submissions.Dispose();
    }

    private bool IsCurrent(long sequence)
    {
        lock (gate)
        {
            return !disposed && sequence == latest;
        }
    }
}
