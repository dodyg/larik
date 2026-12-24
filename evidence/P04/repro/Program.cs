// Minimal Goo 0.34.2 reproductions. Uses only Goo and synthetic ASCII text.
//   open=N      characters in the document        line=N    characters per paragraph
//   paste=N     characters pasted at the end      type=N    keystrokes in the middle
//   views=1|2   editors on screen                 second=same|other  what the second one shows
using System.Diagnostics;
using System.Text;
using Goo;

var options = args.Select(a => a.Split('=')).ToDictionary(a => a[0], a => a[1]);
int Number(string name, int fallback) => options.TryGetValue(name, out var v) ? int.Parse(v) : fallback;

var line = Number("line", 400);
var arabic = options.GetValueOrDefault("content") == "arabic";
string Text(int chars)
{
    var text = new StringBuilder(chars);
    while (text.Length < chars)
    {
        for (var i = 0; i < line && text.Length < chars; i++) text.Append(i % 6 == 5 ? ' ' : arabic && text.Length / line % 7 == 3 ? '\u0646' : 'a');
        if (text.Length + 2 <= chars) text.Append("\n\n");
    }
    return text.ToString();
}

var document = new TextDocument(Text(Number("open", 1_000)));
var first = new TextEditorController(document);
var other = options.GetValueOrDefault("second") == "other";
var second = Number("views", 1) == 2
    ? new TextEditorController(other ? new TextDocument("A short note.") : document)
    : null;

var window = new Window { Title = "Goo repro", Size = new LayoutSize(1100, 750), Root = new Root(first, second, options.GetValueOrDefault("size", "grow")) };
TaskCompletionSource<double>? frame = null;
long started = 0;
window.FramePresented += () =>
{
    frame?.TrySetResult(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    frame = null;
};

async Task<double> Frame(Action action)
{
    var next = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
    await Application.InvokeAsync(() => { frame = next; started = Stopwatch.GetTimestamp(); action(); });
    return await next.Task.WaitAsync(TimeSpan.FromSeconds(30));
}

void Caret(int offset) =>
    first.Selection = new TextSelection(new TextPosition(offset), new TextPosition(offset));

_ = Task.Run(async () =>
{
    try
    {
        await Task.Delay(1500);
        Console.WriteLine($"opened {document.Length} chars, views={Number("views", 1)}{(second is null ? "" : other ? " other" : " same")}");
        var keys = Number("type", 0);
        if (keys > 0)
        {
            await Frame(() => Caret(document.Length / 2));
            var times = new List<double>();
            var before = GC.GetTotalAllocatedBytes(true);
            var cpu = Process.GetCurrentProcess().TotalProcessorTime;
            for (var i = 0; i < keys; i++, await Task.Delay(100))
                times.Add(await Frame(() => first.Execute(new TextCommand(TextCommandKind.Insert, false) { Text = "a" })));
            var cpuPerKey = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds / keys;
            times.Sort();
            Console.WriteLine($"type p50={times[keys / 2]:F1}ms p95={times[(int)Math.Ceiling(keys * 0.95) - 1]:F1}ms cpu/key={cpuPerKey:F0}ms bytes/key={(GC.GetTotalAllocatedBytes(true) - before) / keys}");
        }
        if (Number("paste", 0) > 0)
        {
            var paste = Text(Number("paste", 0));
            var ms = await Frame(() =>
            {
                Caret(document.Length);
                first.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = paste });
            });
            Console.WriteLine($"pasted, frame after {ms:F0}ms, length={document.Length}");
            await Task.Delay(2000);
        }
        if (options.TryGetValue("shot", out var path))
        {
            Task<WindowCapture?>? capture = null;
            await Application.InvokeAsync(() => capture = window.CaptureAsync());
            var image = await capture!;
            await File.WriteAllBytesAsync(path, image!.EncodePng());
            Console.WriteLine($"captured {image.Width}x{image.Height}");
        }
        Console.WriteLine("survived");
    }
    catch (Exception e)
    {
        Console.WriteLine($"stopped: {e.GetType().Name}: {e.Message}");
    }
    Application.Post(window.Close);
});

Application.Run(window);

sealed class Root(TextEditorController first, TextEditorController? second, string size) : Cell
{
    protected override Blob Build()
    {
        // grow: only FlexGrow. percent: also Height=100%. basis: FlexGrow with a zero basis.
        TextEditor View(TextEditorController c)
        {
            var view = new TextEditor(c) { FlexGrow = 1, FontSize = 19 };
            if (size == "percent") view.Height = Length.Percent(100);
            if (size == "zerobasis") view.FlexBasis = 0;
            if (size == "minheight") view.MinHeight = 0;
            if (size == "basis") { view.FlexBasis = 0; view.MinHeight = 0; view.MinWidth = 0; }
            return view;
        }
        Blob content = second is null ? View(first) : new Row(View(first), View(second));
        return new Column(content) { Width = Length.Percent(100), Height = Length.Percent(100) };
    }
}
