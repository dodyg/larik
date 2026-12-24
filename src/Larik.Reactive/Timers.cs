using Larik.Application;
using R3;

namespace Larik.Reactive;

/// <summary>One-shot delays on the injected clock, delivered on the UI dispatcher.</summary>
public sealed class Timers(TimeProvider time, IUiDispatcher ui) : ITimers
{
    public IDisposable After(TimeSpan due, Action callback) => new Delay(time, ui, due, callback);

    private sealed class Delay : IDisposable
    {
        private readonly IDisposable subscription;
        private bool disposed;

        public Delay(TimeProvider time, IUiDispatcher ui, TimeSpan due, Action callback) =>
            subscription = Observable.Timer(due, time).Subscribe(_ => ui.Post(() =>
            {
                // A callback already queued when the owner lets go must not run.
                if (!disposed)
                {
                    callback();
                }
            }));

        public void Dispose()
        {
            disposed = true;
            subscription.Dispose();
        }
    }
}
