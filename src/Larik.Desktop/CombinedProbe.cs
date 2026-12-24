using System.Diagnostics;
using Goo;
using Larik.Application;
using Larik.Editor;
using Larik.Markdown;
using Larik.Reactive;

namespace Larik.Desktop;

/// <summary>
/// P07 published smoke path: every prototype adapter in one process, on synthetic data, with time
/// and allocation per stage. The editor stage draws offscreen with the software renderer.
/// </summary>
internal static class CombinedProbe
{
    public static int Run(string root, string stylePath, string expectedDigest)
    {
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            Console.Error.WriteLine("The probe directory must be new or empty.");
            return 2;
        }

        Directory.CreateDirectory(root);
        var stages = new (string Name, Func<int> Run)[]
        {
            ("engine", () => CreateProbe.Run(Path.Combine(root, "engine"), expectedDigest)),
            ("data", () => DataProbe.Run(Path.Combine(root, "data"))),
            ("publication", () => PublishProbe.Run(Path.Combine(root, "publication"), stylePath)),
            ("cancellation", Cancellation),
            ("words", Words),
            ("editor", Editor),
        };
        var failed = 0;
        foreach (var (name, run) in stages)
        {
            var allocated = GC.GetTotalAllocatedBytes(precise: true);
            var clock = Stopwatch.StartNew();
            int exit;
            try
            {
                exit = run();
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"{name}: {error.GetType().Name}: {error.Message}");
                exit = 1;
            }

            failed += exit == 0 ? 0 : 1;
            Console.WriteLine(
                $"stage {name} {(exit == 0 ? "passed" : "FAILED")} ms={clock.ElapsedMilliseconds} "
                + $"allocated={GC.GetTotalAllocatedBytes(precise: true) - allocated}");
        }

        Console.WriteLine($"peak working set {Process.GetCurrentProcess().PeakWorkingSet64}; failed stages {failed}");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>A superseded and a disposed submission publish nothing.</summary>
    private static int Cancellation()
    {
        var published = new List<string>();
        using var done = new ManualResetEventSlim();
        using var latest = new LatestWork<string, string>(
            (input, cancel) =>
            {
                cancel.ThrowIfCancellationRequested();
                return input;
            },
            result =>
            {
                lock (published)
                {
                    published.Add(result);
                }

                done.Set();
            },
            new Inline(),
            TimeSpan.FromMilliseconds(50),
            TimeProvider.System);
        latest.Submit("stale");
        latest.Submit("newest");
        if (!done.Wait(TimeSpan.FromSeconds(10)))
        {
            return 1;
        }

        latest.Submit("after close");
        latest.Dispose();
        Thread.Sleep(200);
        lock (published)
        {
            return published is ["newest"] ? 0 : 1;
        }
    }

    private static int Words()
    {
        var english = WordCounter.Count("don't count a well-known e.g. 1,000");
        var mixed = WordCounter.Count("محمد كتب 我喜欢 anak-anak");
        Console.WriteLine($"words english={english.Words} mixed={mixed.Words}");
        return english.Words == 6 && mixed.Words == 6 ? 0 : 1;
    }

    private static int Editor()
    {
        const int width = 800, height = 600;
        Goo.Application.Renderer = RendererPreference.Software;
        using var workspace = new BufferWorkspace();
        const string text = "# Synthetic heading\n\nsynthetic **words** مرحبا بالعالم anak-anak 我喜欢\n";
        var first = workspace.OpenPane("scene", text).CreateView(EditorTheme.Light, styled: true);
        var second = workspace.OpenPane("scene", text).CreateView(EditorTheme.Light, styled: false);
        using var session = OffscreenRenderSession.Create()!;
        var capture = session.RenderAsync(
            new Page(first, second),
            OffscreenRenderOptions.FromPixels(width, height, background: Color.Rgb(255, 255, 255)))
            .GetAwaiter().GetResult()!;
        var (left, right) = (Ink(capture, 10, 300), Ink(capture, 500, 790));
        Console.WriteLine($"editor ink left={left} right={right}");
        return left > 100 && right > 100 ? 0 : 1;
    }

    private static int Ink(WindowCapture capture, int fromX, int toX)
    {
        var inked = 0;
        for (var y = 0; y < capture.Height; y++)
        {
            for (var x = fromX; x < toX; x++)
            {
                inked += capture.Pixels[(y * capture.RowBytes) + (x * 4)] < 128 ? 1 : 0;
            }
        }

        return inked;
    }

    private sealed class Inline : IUiDispatcher
    {
        public void Post(Action action) => action();
    }

    private sealed class Page(Blob first, Blob second) : Cell
    {
        protected override Blob Build() => new Column(EditorLayout.Body(first, second))
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
        };
    }
}
