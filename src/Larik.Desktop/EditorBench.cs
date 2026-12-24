using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Goo;

namespace Larik.Desktop;

/// <summary>
/// Drives the real window: times each edit until Goo accepts the next frame for presentation. This
/// leaves out OS input delivery and display scan-out, so it is not a key-to-visible measurement.
/// </summary>
internal sealed class EditorBench(Window window, EditorShell shell)
{
    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(60);

    private static readonly int[] Sizes = Setting("LARIK_BENCH_WORDS", "1000,20000,100000");
    private static readonly bool[] Styling = [.. Setting("LARIK_BENCH_STYLED", "0,1").Select(value => value != 0)];
    private static readonly int Panes = Setting("LARIK_BENCH_PANES", "2")[0];

    private readonly List<double> calls = [];
    private int executed;
    private bool softwareFallback;
    private TaskCompletionSource<double>? frame;
    private long started;

    private static int[] Setting(string name, string fallback) =>
        [.. (Environment.GetEnvironmentVariable(name) ?? fallback).Split(',').Select(value => int.Parse(value, CultureInfo.InvariantCulture))];

    public async Task<int> RunAsync(string reportPath)
    {
        var report = new StringBuilder("words\tstyled\tchars\toperation\tsamples\tp50_ms\tp95_ms\tmax_ms\tbytes_per_op\tno_frame\tcall_p50_ms\n");
        var failures = 0;
        try
        {
            window.FramePresented += OnFrame;
            Goo.Application.GraphicsUnavailable += _ => Volatile.Write(ref softwareFallback, true);
            await Task.Delay(1000);

            foreach (var words in Sizes)
            {
                foreach (var styled in Styling)
                {
                    failures += await ScenarioAsync(report, reportPath, words, styled);
                    await File.WriteAllTextAsync(reportPath, report.ToString());
                }
            }
        }
        catch (Exception error)
        {
            report.Append("# stopped: ").Append(error.GetType().Name).Append(": ").AppendLine(error.Message);
            failures++;
        }

        report.Append("# architecture=").Append(RuntimeInformation.ProcessArchitecture)
            .Append(" panes=").Append(Panes).Append(" accessibility=").Append(Goo.Application.IsAccessibilityAvailable)
            .Append(" seed=").Append(SyntheticText.Seed)
            .Append(" renderer=").Append(Goo.Application.Renderer)
            .Append(" softwareFallback=").Append(Volatile.Read(ref softwareFallback))
            .Append(" failures=").Append(failures).AppendLine();
        await File.WriteAllTextAsync(reportPath, report.ToString());
        Console.Write(report);
        Goo.Application.Post(window.Close);
        return failures == 0 ? 0 : 1;
    }

    private async Task<int> ScenarioAsync(StringBuilder report, string reportPath, int words, bool styled)
    {
        var text = SyntheticText.Words(words);
        void Row(string operation, (List<double> Times, long Bytes, int NoFrame) measured)
        {
            var times = measured.Times;
            times.Sort();
            string At(double fraction) => times.Count == 0
                ? "-"
                : times[(int)Math.Ceiling(fraction * times.Count) - 1].ToString("F1", CultureInfo.InvariantCulture);
            report.Append(CultureInfo.InvariantCulture,
                $"{words}\t{styled}\t{text.Length}\t{operation}\t{times.Count}\t{At(0.5)}\t{At(0.95)}\t{At(1)}\t{measured.Bytes / (times.Count + measured.NoFrame)}\t{measured.NoFrame}\t{Median(calls)}\n");
            File.WriteAllText(reportPath, report.ToString());
        }

        static string Median(List<double> values) => values.Count == 0
            ? "-"
            : values.Order().ElementAt(values.Count / 2).ToString("F2", CultureInfo.InvariantCulture);

        var open = await MeasureAsync(1, _ =>
        {
            shell.Panes = Panes;
            shell.Load(text, styled);
            shell.Refresh();
        });
        Row("open", open);
        await Task.Delay(600);

        var middle = 0;
        await Goo.Application.InvokeAsync(() =>
        {
            middle = text.IndexOf(' ', text.Length / 2);
            var caret = new TextPosition(middle);
            shell.Pane.Controller.Selection = new TextSelection(caret, caret);
        });
        await Task.Delay(300);

        var keys = words >= 100_000 ? 20 : 100;
        var typing = await MeasureAsync(keys, _ =>
            shell.Pane.Controller.Execute(new TextCommand(TextCommandKind.Insert, false) { Text = "a" }));
        Row("type", typing);
        // The loop stops early after three missing frames, so expect only the keystrokes that ran.
        var typed = executed;
        var expected = text.Insert(middle, new string('a', typed));

        var scroll = await MeasureAsync(40, i => shell.Pane.Controller.ScrollTo(0, i % 2 == 0 ? 600 : 0));
        Row("scroll", scroll);

        var paste = SyntheticText.Words(Setting("LARIK_BENCH_PASTE", words >= 100_000 ? "170000" : "2000")[0], SyntheticText.Seed + 1);
        var pasted = await MeasureAsync(1, _ =>
        {
            var end = new TextPosition(shell.Pane.Buffer.Text.Length);
            shell.Pane.Controller.Selection = new TextSelection(end, end);
            shell.Pane.Controller.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = paste });
        });
        Row($"paste_{paste.Length}_chars", pasted);

        // Input loss check: every keystroke and the paste must be in the source, then undo exactly.
        var lost = 0;
        await Goo.Application.InvokeAsync(() =>
        {
            if (shell.Pane.Buffer.Text != expected + paste)
            {
                lost = 1;
            }
        });
        var undo = await MeasureAsync(1, _ =>
            shell.Pane.Controller.Execute(new TextCommand(TextCommandKind.Undo, false)));
        Row("undo_paste", undo);

        await Task.Delay(1500);
        await Goo.Application.InvokeAsync(() =>
        {
            if (shell.Pane.Buffer.Text != expected || shell.Pane.Buffer.IsDirty)
            {
                lost = 1;
            }

            report.Append(CultureInfo.InvariantCulture,
                $"# {words}/{styled}: saves={shell.Saves} stylePasses={shell.StylePasses} styleSpans={shell.Pane.Buffer.StyleCount} inputIntact={lost == 0}\n");
        });
        return lost;
    }

    private async Task<(List<double> Times, long Bytes, int NoFrame)> MeasureAsync(int count, Action<int> operation)
    {
        var times = new List<double>(count);
        calls.Clear();
        executed = 0;
        var noFrame = 0;
        var before = GC.GetTotalAllocatedBytes(precise: true);
        for (var i = 0; i < count; i++)
        {
            var next = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
            var index = i;
            await Goo.Application.InvokeAsync(() =>
            {
                frame = next;
                started = Stopwatch.GetTimestamp();
                operation(index);
                calls.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                executed++;
            });
            try
            {
                times.Add(await next.Task.WaitAsync(FrameTimeout));
            }
            catch (TimeoutException)
            {
                // Nothing changed on screen, or the frame never arrived. Reported, not hidden.
                noFrame++;
                if (noFrame == 3)
                {
                    break;
                }
            }
        }

        return (times, GC.GetTotalAllocatedBytes(precise: true) - before, noFrame);
    }

    private void OnFrame()
    {
        frame?.TrySetResult(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        frame = null;
    }
}
