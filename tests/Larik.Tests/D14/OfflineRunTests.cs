using System.Collections.Concurrent;
using System.Diagnostics;
using Larik.Application;
using Larik.Desktop;
using Larik.Publishing;
using Larik.Storage;
using Larik.Tests.P05;

namespace Larik.Tests.D14;

public sealed class OfflineRunTests
{
    private sealed class Queue : IUiDispatcher
    {
        private readonly ConcurrentQueue<Action> actions = new();

        public void Post(Action action) => actions.Enqueue(action);

        public async Task<T> Await<T>(Task<T> task)
        {
            while (!task.IsCompleted)
            {
                while (actions.TryDequeue(out var action))
                {
                    action();
                }

                await Task.Delay(5);
            }

            return await task;
        }
    }

    private sealed record Typed(string Document, long Number, long At);

    private static string Words(long count) => string.Concat(Enumerable.Range(1, (int)count).Select(n => $"w{n};"));

    /// <summary>TCP and UDP endpoints of one process, as Windows lists them now.</summary>
    private static async Task<IReadOnlyList<string>> Endpoints(int process)
    {
        using var netstat = Process.Start(new ProcessStartInfo("netstat", "-ano") { RedirectStandardOutput = true })!;
        var output = await netstat.StandardOutput.ReadToEndAsync();
        await netstat.WaitForExitAsync();
        return [.. output.Split('\n').Select(line => line.Trim()).Where(line => line.EndsWith($" {process}", StringComparison.Ordinal))];
    }

    [Test]
    public async Task Typing_is_killed_then_reopened_exported_and_restored_with_nothing_lost_beyond_five_seconds()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "p.larik");
        var host = ProjectFixture.StartHost("type", directory);
        var lines = new ConcurrentQueue<string>();
        host.OutputDataReceived += (_, e) =>
        {
            if (e.Data is { } line)
            {
                lines.Enqueue(line);
            }
        };
        host.BeginOutputReadLine();

        // Long enough for several deadline flushes and switches between the two documents. A slow machine
        // types less in the same time, so it gets longer.
        var endpoints = new List<string>();
        var running = Stopwatch.StartNew();
        while (running.Elapsed < TimeSpan.FromSeconds(12)
            || (lines.Count(l => l.StartsWith("typed ", StringComparison.Ordinal)) <= 60 && running.Elapsed < TimeSpan.FromSeconds(40)))
        {
            await Task.Delay(1000);
            endpoints.AddRange(await Endpoints(host.Id));
        }

        await Assert.That(host.HasExited).IsFalse();
        await Assert.That(() => Project.Open(directory)).Throws<ProjectLockedException>();
        host.Kill(entireProcessTree: true);
        await host.WaitForExitAsync();
        host.Dispose();

        var output = lines.ToList();
        var typed = output.Where(l => l.StartsWith("typed ", StringComparison.Ordinal)).Select(l => l.Split(' '))
            .Select(p => new Typed(p[1], long.Parse(p[2]), long.Parse(p[3]))).ToList();
        var acknowledged = output.Where(l => l.StartsWith("ack ", StringComparison.Ordinal)).Select(l => l.Split(' '))
            .GroupBy(p => p[1]).ToDictionary(g => g.Key, g => g.Max(p => long.Parse(p[2])));
        await Assert.That(endpoints).IsEmpty();
        await Assert.That(typed.Count).IsGreaterThan(60);
        await Assert.That(acknowledged.Count).IsEqualTo(2);

        var queue = new Queue();
        var here = new WorkspaceServices(queue, TimeProvider.System, directory + ".device", Guid.NewGuid());
        var recovered = new Dictionary<string, string>();
        var markdown = Path.Combine(root, "book.md");
        string backup;
        using (var workspace = Workspace.Open(directory, here))
        {
            var killedAt = typed[^1].At;
            foreach (var document in typed.GroupBy(t => t.Document))
            {
                var stored = workspace.Stored(Guid.ParseExact(document.Key, "N"));
                var words = stored.Count(c => c == ';');
                recovered[document.Key] = stored;
                await Assert.That(stored).IsEqualTo(Words(words));
                await Assert.That((long)words).IsGreaterThanOrEqualTo(acknowledged[document.Key]);
                if (document.FirstOrDefault(t => t.Number > words) is { } lost)
                {
                    await Assert.That(killedAt - lost.At).IsLessThanOrEqualTo(5000);
                }
            }

            var exported = await queue.Await(workspace.ExportMarkdownAsync(markdown, new HashSet<Guid>(), false));
            await Assert.That(exported.Outcome).IsEqualTo(ExportOutcome.Written);
            backup = await queue.Await(workspace.BackupAsync(new Backups(Path.Combine(root, "backups"), TimeProvider.System)));
        }

        var book = await File.ReadAllTextAsync(markdown);
        foreach (var text in recovered.Values)
        {
            await Assert.That(book).Contains(text);
        }

        // Another folder with its own device preferences stands in for a second machine.
        var copy = Path.Combine(root, "elsewhere", "p.larik");
        ProjectArchive.Restore(backup, copy);
        var there = here with { PreferencesDirectory = Path.Combine(root, "elsewhere", "device") };
        using var restored = Workspace.Open(copy, there);
        foreach (var (document, text) in recovered)
        {
            await Assert.That(restored.Stored(Guid.ParseExact(document, "N"))).IsEqualTo(text);
        }
    }
}
