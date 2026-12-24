using System.Collections.Concurrent;
using Larik.Application;
using Larik.Contracts;
using Larik.FaultHost;
using Larik.Reactive;
using Larik.Storage;
using Larik.Tests.P05;
using Microsoft.Extensions.Time.Testing;

namespace Larik.Tests.D06;

public sealed class SaveTests
{
    private static readonly Guid A = new("d0600000-0000-4000-8000-00000000000a");
    private static readonly Guid B = new("d0600000-0000-4000-8000-00000000000b");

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
    }

    /// <summary>A save that completes only when the test says so.</summary>
    private sealed class Sink : ISaveSink
    {
        public readonly List<(Guid Document, string Text)> Sent = [];
        private readonly Queue<TaskCompletionSource<Rejection>> open = new();

        public Task<Rejection> SaveAsync(Guid documentId, string source)
        {
            Sent.Add((documentId, source));
            var done = new TaskCompletionSource<Rejection>();
            open.Enqueue(done);
            return done.Task;
        }

        public void Succeed() => open.Dequeue().SetResult(Rejection.None);

        public void Refuse() => open.Dequeue().SetResult(Rejection.StaleVersion);

        public void Fail() => open.Dequeue().SetException(new IOException("synthetic full disk"));
    }

    private sealed class Rig : IDisposable
    {
        public readonly FakeTimeProvider Time = new();
        public readonly QueuedUi Ui = new();
        public readonly Sink Sink = new();
        public readonly List<(Guid Document, long Generation)> Acknowledged = [];
        public readonly SaveCoordinator Saves;

        public Rig() => Saves = new SaveCoordinator(
            Sink, new Timers(Time, Ui), Ui, (document, generation) => Acknowledged.Add((document, generation)));

        public void Pass(int milliseconds)
        {
            // In small steps, so that each timer posts before later ones are due.
            for (var passed = 0; passed < milliseconds; passed += 50)
            {
                Time.Advance(TimeSpan.FromMilliseconds(50));
                Ui.Drain();
            }
        }

        public void Complete(Action how)
        {
            how();
            Ui.Drain();
        }

        public void Dispose() => Saves.Dispose();
    }

    [Test]
    public async Task A_pause_of_750_milliseconds_saves_the_latest_text_once()
    {
        using var rig = new Rig();

        rig.Saves.Edited(A, 1, () => "a");
        rig.Pass(500);
        rig.Saves.Edited(A, 2, () => "ab");
        rig.Pass(700);
        await Assert.That(rig.Sink.Sent).IsEmpty();
        rig.Pass(100);

        await Assert.That(rig.Sink.Sent.Single()).IsEqualTo((A, "ab"));
        await Assert.That(rig.Saves.Status(A)).IsEqualTo(SaveStatus.Saving);
        rig.Complete(rig.Sink.Succeed);
        await Assert.That(rig.Saves.Status(A)).IsEqualTo(SaveStatus.Saved);
        await Assert.That(rig.Acknowledged.Single()).IsEqualTo((A, 2L));
    }

    [Test]
    public async Task Continuous_typing_is_saved_within_two_seconds_of_the_first_unsaved_edit()
    {
        using var rig = new Rig();
        var sentAt = new List<int>();
        for (var step = 0; step < 100; step++)
        {
            var generation = step + 1;
            rig.Saves.Edited(A, generation, () => new string('x', generation));
            rig.Pass(100);
            if (rig.Sink.Sent.Count > sentAt.Count)
            {
                sentAt.Add(step * 100);
                rig.Complete(rig.Sink.Succeed);
            }
        }

        await Assert.That(sentAt.Count).IsGreaterThanOrEqualTo(4);
        await Assert.That(sentAt.Zip(sentAt.Skip(1), (a, b) => b - a).Max()).IsLessThanOrEqualTo(2100);
    }

    [Test]
    public async Task An_older_acknowledgement_leaves_newer_text_dirty()
    {
        using var rig = new Rig();
        rig.Saves.Edited(A, 1, () => "one");
        rig.Saves.Flush(A);
        rig.Saves.Edited(A, 2, () => "two");

        rig.Complete(rig.Sink.Succeed);

        await Assert.That(rig.Acknowledged.Single()).IsEqualTo((A, 1L));
        await Assert.That(rig.Saves.Status(A)).IsEqualTo(SaveStatus.Unsaved);
        rig.Pass(800);
        await Assert.That(rig.Sink.Sent.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_flush_during_a_save_sends_the_newer_text_when_it_finishes()
    {
        using var rig = new Rig();
        rig.Saves.Edited(A, 1, () => "one");
        rig.Saves.Flush(A);
        rig.Saves.Edited(A, 2, () => "two");
        rig.Saves.Flush(A);
        await Assert.That(rig.Sink.Sent.Count).IsEqualTo(1);

        rig.Complete(rig.Sink.Succeed);

        await Assert.That(rig.Sink.Sent[1]).IsEqualTo((A, "two"));
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_failed_save_keeps_the_text_shows_the_failure_and_can_be_retried(bool threw)
    {
        using var rig = new Rig();
        rig.Saves.Edited(A, 1, () => "kept");
        rig.Saves.Flush(A);

        rig.Complete(threw ? rig.Sink.Fail : rig.Sink.Refuse);

        await Assert.That(rig.Saves.Status(A)).IsEqualTo(SaveStatus.Failed);
        await Assert.That(rig.Saves.Failure(A)).IsNotNull();
        await Assert.That(rig.Saves.Unsaved().Single()).IsEqualTo((A, "kept"));
        await Assert.That(rig.Acknowledged).IsEmpty();
        rig.Pass(5000);
        await Assert.That(rig.Sink.Sent.Count).IsEqualTo(1);
        rig.Saves.Retry();
        rig.Complete(rig.Sink.Succeed);
        await Assert.That(rig.Saves.Status(A)).IsEqualTo(SaveStatus.Saved);
    }

    [Test]
    public async Task Closing_waits_for_every_save_and_reports_what_could_not_be_saved()
    {
        using var rig = new Rig();
        rig.Saves.Edited(A, 1, () => "a");
        rig.Saves.Edited(B, 1, () => "b");

        var closing = rig.Saves.FlushAllAsync();
        await Assert.That(rig.Sink.Sent.Count).IsEqualTo(2);
        await Assert.That(closing.IsCompleted).IsFalse();
        rig.Complete(rig.Sink.Succeed);
        rig.Complete(rig.Sink.Fail);

        await Assert.That(await closing).IsFalse();
        await Assert.That(rig.Saves.Unsaved().Single()).IsEqualTo((B, "b"));
        var again = rig.Saves.FlushAllAsync();
        rig.Complete(rig.Sink.Succeed);
        await Assert.That(await again).IsTrue();
    }

    [Test]
    public async Task A_disposed_coordinator_sends_nothing_more()
    {
        var rig = new Rig();
        rig.Saves.Edited(A, 1, () => "a");
        rig.Dispose();

        rig.Pass(5000);

        await Assert.That(rig.Sink.Sent).IsEmpty();
    }

    [Test]
    public async Task Saves_reach_the_project_and_a_full_disk_keeps_the_edit()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "p.larik");
        Scenario.Run(directory);
        var full = true;
        using var project = Project.Open(directory, phase =>
        {
            if (full && phase == "commit:before")
            {
                throw new IOException("synthetic full disk");
            }
        });
        var session = new ProjectSession(project, Scenario.Replayed(project), ActorRole.Owner);
        var identity = new SaveIdentity(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid, TimeProvider.System);
        var ui = new QueuedUi();
        using var saves = new SaveCoordinator(new SessionSaveSink(session, identity), new Timers(TimeProvider.System, ui), ui, (_, _) => { });

        async Task<bool> Flush()
        {
            var flushing = saves.FlushAllAsync();
            while (!flushing.IsCompleted)
            {
                ui.Drain();
                await Task.Delay(5);
            }

            return await flushing;
        }

        saves.Edited(Scenario.DocumentId, 1, () => "typed while the disk is full");
        await Assert.That(await Flush()).IsFalse();
        await Assert.That(project.ReadSources()[Scenario.DocumentId]).IsEqualTo(Scenario.Source);
        full = false;
        await Assert.That(await Flush()).IsTrue();
        await Assert.That(project.ReadSources()[Scenario.DocumentId]).IsEqualTo("typed while the disk is full");
    }
}
