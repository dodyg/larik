using Goo;
using Goo.Widgets;
using Larik.Editor;
using Larik.Markdown;
using Larik.Reactive;

namespace Larik.Desktop;

/// <summary>
/// The open document as it reads, without Markdown marks and private fields, beside the text it is
/// made from. It follows typing after a short pause and is made apart from the window.
/// </summary>
internal sealed class TextPreview : IDisposable
{
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(150);

    private readonly Desk desk;
    private readonly LibraryView library;
    private readonly LatestWork<(Guid Document, string Text, Flavor Flavor), (Guid Document, IReadOnlyList<ReaderLine> Lines)> work;
    private readonly ElementHandle list = new();
    private (Guid Document, EditorBuffer Buffer, string Flavor)? followed;
    private (Guid Document, IReadOnlyList<ReaderLine> Lines)? made;
    private int near = -1;

    public TextPreview(Desk desk, LibraryView library, Action changed)
    {
        (this.desk, this.library) = (desk, library);
        work = new(
            (input, _) => (input.Document, Build(input.Document, input.Text, input.Flavor)),
            result =>
            {
                made = result;
                changed();
                desk.Workspace.Ui.Post(FollowCaret);
            },
            desk.Workspace.Ui, Pause, desk.Workspace.Time);
        desk.Owned.Add(this);
    }

    /// <summary>The lines of the open document, or null until they have come.</summary>
    public IReadOnlyList<ReaderLine>? Lines => made is { } done && done.Document == desk.Document ? done.Lines : null;

    private static IReadOnlyList<ReaderLine> Build(Guid document, string text, Flavor flavor)
    {
        var analysis = LarikMarkdown.Analyze(text);
        return [.. ReaderText.Lines(document, analysis.PublicSource, analysis.Map, flavor)];
    }

    /// <summary>Keeps to the document in front. Does nothing while that stays the same.</summary>
    public void Follow()
    {
        if (desk.Document is not { } document || desk.Left?.Buffer is not { } buffer)
        {
            Stop();
            return;
        }

        var flavor = desk.Workspace.Flavor.Key;
        if (followed is { } now && now.Document == document && ReferenceEquals(now.Buffer, buffer) && now.Flavor == flavor)
        {
            return;
        }

        Stop();
        followed = (document, buffer, flavor);
        buffer.Changed += Submit;
        Submit();
    }

    public void Stop()
    {
        if (followed is { } before)
        {
            before.Buffer.Changed -= Submit;
        }

        (followed, near) = (null, -1);
    }

    private void Submit()
    {
        if (followed is { } now)
        {
            work.Submit((now.Document, now.Buffer.Text, desk.Workspace.Flavor));
        }
    }

    /// <summary>The line of the caret: the last one that starts at or before it, or -1.</summary>
    public int Near(int caret)
    {
        var found = -1;
        for (var i = 0; i < (Lines?.Count ?? 0); i++)
        {
            // Notes are read at the end, wherever they are written.
            if (Lines![i].Start <= caret && (found < 0 || Lines[i].Start >= Lines[found].Start))
            {
                found = i;
            }
        }

        return found;
    }

    /// <summary>Shows the line of the caret when the caret comes to another one.</summary>
    public void FollowCaret()
    {
        if (followed is null || desk.Pane is not { } pane || Near(pane.Range.Start) is var line && (line < 0 || line == near))
        {
            return;
        }

        if (list.IsMounted)
        {
            near = line;
            list.ScrollToItem(Key(line), ScrollAlignment.Nearest, true);
        }
    }

    /// <summary>Puts the caret where a line is written.</summary>
    public void Go(ReaderLine line)
    {
        if (desk.Document != line.NodeId || desk.Pane is not { } pane)
        {
            return;
        }

        var at = new TextPosition(Math.Min(line.Start, pane.Buffer.Text.Length));
        pane.Controller.Selection = new TextSelection(at, at);
        pane.Handle.Focus();
    }

    private static string Key(int index) => index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public Blob View(Profile profile, string font)
    {
        Follow();
        if (Lines is not { Count: > 0 } lines)
        {
            return new Column(Kit.Muted(Lines is null ? "Working\u2026" : "Nothing to preview yet."))
            {
                FlexGrow = 1, Padding = new Edges(28, 32),
            };
        }

        var size = Look.Size(profile.Size);
        var picture = library.Pictures(lines, (size * profile.Width * 0.5) - 16, small: true);
        Blob Picture(ReaderLine line) => ReaderText.Draw(line, profile, font, picture(line), link => desk.Open(link), explain: desk.Say);

        return new VirtualRows<(ReaderLine Line, int Index)>(
            [.. lines.Select((line, index) => (line, index))], size * profile.LineHeight * 3, row => Key(row.Index),
            row => new Row(new Button(() => Go(row.Line), new Column(Picture(row.Line)) { Width = Length.Percent(100) })
            {
                Width = Length.Percent(100),
                MaxWidth = size * profile.Width * 0.5,
                AlignItems = AlignItems.Stretch,
                Padding = new Edges(6, 8),
                BackgroundColor = Color.Transparent,
                AccessibilityName = line(row.Line),
            })
            {
                Padding = new Edges(0, 24), JustifyContent = JustifyContent.Center,
            })
        {
            Handle = list,
            Style = new Style { FlexGrow = 1, FlexBasis = 0, MinWidth = 0, MinHeight = 0, Padding = new Edges(22, 0) },
        };

        static string line(ReaderLine at) => at.Text.Length > 0 ? at.Text : "Go to this place in the text";
    }

    public void Dispose()
    {
        Stop();
        work.Dispose();
    }
}
