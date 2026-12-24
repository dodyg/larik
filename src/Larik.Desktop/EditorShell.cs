using Goo;
using Larik.Editor;
using Larik.Reactive;

namespace Larik.Desktop;

/// <summary>
/// P04 prototype window: two panes over one buffer, theme, font and styling switches, background
/// styling and simulated saves. Nothing is written to disk.
/// </summary>
internal sealed class EditorShell : Cell
{
    private static readonly string[] Fonts = ["Segoe UI", "Georgia", "Consolas"];

    private readonly string initialText;
    private BufferWorkspace? workspace;
    private EditorPane? left;
    private EditorPane? right;
    private LatestWork<(long Version, string Text), (long Version, IReadOnlyList<StyleSpan> Spans)>? styling;
    private LatestWork<(long Version, string Text), long>? saving;
    private EditorTheme theme = EditorTheme.Light;
    private int font;
    private double split = 0.5;

    public EditorShell(string text, bool styled)
    {
        initialText = text;
        Styled = styled;
        Load(text);
    }

    public bool Styled { get; private set; }

    /// <summary>1, 2 (both on one buffer) or 3 (two views, the second on another buffer).</summary>
    public int Panes { get; set; } = 2;

    public EditorPane Pane => left!;

    public int StylePasses { get; private set; }

    public int Saves { get; private set; }

    /// <summary>Replaces the buffer and cancels all work for the old one.</summary>
    public void Load(string text, bool? styled = null)
    {
        Close();
        Styled = styled ?? Styled;
        workspace = new BufferWorkspace();
        left = workspace.OpenPane("scene", text);
        // Three panes is a diagnostic layout: two views, the second on an unrelated short document.
        right = Panes == 3 ? workspace.OpenPane("other", "A short reference note.") : workspace.OpenPane("scene", text);

        var ui = new GooDispatcher();
        var buffer = left.Buffer;
        styling = new LatestWork<(long, string), (long, IReadOnlyList<StyleSpan>)>(
            (input, cancellation) => (input.Item1, MarkdownStyler.Analyze(input.Item2, cancellation)),
            result =>
            {
                if (buffer.ApplyStyles(result.Item1, result.Item2, theme))
                {
                    StylePasses++;
                    Rebuild();
                }
            },
            ui, TimeSpan.FromMilliseconds(150), TimeProvider.System,
            error => Console.Error.WriteLine($"styling failed: {error.GetType().Name}"));

        saving = new LatestWork<(long, string), long>(
            (input, cancellation) =>
            {
                // Simulated durable write: the cost of copying the source, then a fixed latency.
                _ = System.Text.Encoding.UTF8.GetByteCount(input.Item2);
                cancellation.WaitHandle.WaitOne(20);
                return input.Item1;
            },
            version =>
            {
                buffer.Acknowledge(version);
                Saves++;
            },
            ui, TimeSpan.FromMilliseconds(750), TimeProvider.System);

        buffer.Changed += Schedule;
        Schedule();
    }

    public void Refresh() => Rebuild();

    public void Close()
    {
        if (left is not null)
        {
            left.Buffer.Changed -= Schedule;
        }

        styling?.Dispose();
        saving?.Dispose();
        workspace?.Dispose();
    }

    protected override Blob Build()
    {
        var first = left!.CreateView(theme, Styled);
        var second = right!.CreateView(theme, Styled);
        first.FontFamily = second.FontFamily = Fonts[font];
        first.FontSize = second.FontSize = 19;

        return new Column(
            new Row(
                Action($"Theme: {theme.Name}", () => theme = theme == EditorTheme.Light ? EditorTheme.Dark : EditorTheme.Light),
                Action($"Font: {Fonts[font]}", () => font = (font + 1) % Fonts.Length),
                Action(Styled ? "Styling: on" : "Styling: off", () => Styled = !Styled))
            {
                Gap = 8,
                Padding = 8,
            },
            EditorLayout.Body(first, Panes == 1 ? null : second, split, value =>
            {
                split = value;
                Rebuild();
            }))
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
            BackgroundColor = theme.Canvas,
        };
    }

    protected override void Unmounting() => Close();

    private Button Action(string label, Action run) =>
        new(() =>
        {
            run();
            Schedule();
        }, new Text(label) { Color = theme.Body })
        {
            Padding = 8,
            BorderRadius = 6,
        };

    private void Schedule()
    {
        var snapshot = (left!.Buffer.Version, left.Buffer.Text);
        if (Styled)
        {
            styling!.Submit(snapshot);
        }

        if (left.Buffer.IsDirty)
        {
            saving!.Submit(snapshot);
        }
    }
}
