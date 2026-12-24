using System.Collections.Concurrent;
using Larik.Application;
using Larik.Reactive;
using Microsoft.Extensions.Time.Testing;

namespace Larik.Tests.P04;

public sealed class LatestWorkTests
{
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

    private sealed class QueuedUi : IUiDispatcher
    {
        private readonly ConcurrentQueue<Action> queue = new();

        public void Post(Action action) => queue.Enqueue(action);

        public void Drain()
        {
            while (queue.TryDequeue(out var action))
            {
                action();
            }
        }

        public int Count => queue.Count;
    }

    private sealed class Gate
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<string> Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token;
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The expected result did not arrive.");
            }

            await Task.Delay(5);
        }
    }

    [Test]
    public async Task Only_the_input_after_the_pause_is_worked()
    {
        var time = new FakeTimeProvider();
        var ui = new QueuedUi();
        var worked = new ConcurrentQueue<string>();
        var published = new List<string>();
        using var work = new LatestWork<string, string>(
            (input, _) => { worked.Enqueue(input); return input; }, published.Add, ui, Pause, time);

        work.Submit("a");
        time.Advance(Pause / 2);
        work.Submit("ab");
        time.Advance(Pause);
        await Until(() => ui.Count == 1);
        ui.Drain();

        await Assert.That(worked).IsEquivalentTo(new[] { "ab" });
        await Assert.That(published).IsEquivalentTo(new[] { "ab" });
    }

    [Test]
    public async Task A_late_result_that_ignores_cancellation_is_not_published()
    {
        var time = new FakeTimeProvider();
        var ui = new QueuedUi();
        var gates = new ConcurrentDictionary<string, Gate> { ["old"] = new(), ["new"] = new() };
        var published = new List<string>();
        using var work = new LatestWork<string, string>(
            (input, token) =>
            {
                var gate = gates[input];
                gate.Token = token;
                gate.Started.SetResult();
                return gate.Release.Task.GetAwaiter().GetResult();
            },
            published.Add, ui, Pause, time);

        work.Submit("old");
        time.Advance(Pause);
        await gates["old"].Started.Task;
        work.Submit("new");
        gates["old"].Release.SetResult("old result");
        time.Advance(Pause);
        await gates["new"].Started.Task;
        gates["new"].Release.SetResult("new result");
        await Until(() => ui.Count >= 1);
        await Task.Delay(50);
        ui.Drain();

        await Assert.That(published).IsEquivalentTo(new[] { "new result" });
        await Assert.That(gates["old"].Token.IsCancellationRequested).IsTrue();
    }

    [Test]
    public async Task Disposing_cancels_running_work_and_drops_queued_publication()
    {
        var time = new FakeTimeProvider();
        var ui = new QueuedUi();
        var published = new List<string>();
        var work = new LatestWork<string, string>((input, _) => input, published.Add, ui, Pause, time);
        work.Submit("queued");
        time.Advance(Pause);
        await Until(() => ui.Count == 1);

        work.Dispose();
        ui.Drain();
        work.Submit("after close");
        time.Advance(Pause);

        await Assert.That(published).IsEmpty();
    }

    [Test]
    public async Task A_failed_analysis_does_not_end_the_stream()
    {
        var time = new FakeTimeProvider();
        var ui = new QueuedUi();
        var published = new List<string>();
        var failures = new ConcurrentQueue<Exception>();
        using var work = new LatestWork<string, string>(
            (input, _) => input == "bad" ? throw new InvalidOperationException("synthetic") : input,
            published.Add, ui, Pause, time, failures.Enqueue);

        work.Submit("bad");
        time.Advance(Pause);
        await Until(() => failures.Count == 1);
        work.Submit("good");
        time.Advance(Pause);
        await Until(() => ui.Count == 1);
        ui.Drain();

        await Assert.That(published).IsEquivalentTo(new[] { "good" });
    }
}
