using Goo;

namespace Larik.Editor;

/// <summary>One view onto a buffer, with its own selection and scroll position.</summary>
public sealed class EditorPane : IDisposable
{
    private bool disposed;

    internal EditorPane(EditorBuffer buffer)
    {
        Buffer = buffer;
        Controller = new TextEditorController(buffer.Document);
        OnCommand(_ => { });
        buffer.Panes++;
    }

    public EditorBuffer Buffer { get; }

    public TextEditorController Controller { get; }

    /// <summary>The selection in reading order.</summary>
    public (int Start, int End) Range
    {
        get
        {
            var (a, b) = (Controller.Selection.Anchor.Offset, Controller.Selection.Active.Offset);
            return (Math.Min(a, b), Math.Max(a, b));
        }
    }

    /// <summary>A Goo element bound to this pane. Styling is optional.</summary>
    public TextEditor CreateView(EditorTheme theme, bool styled)
    {
        var view = new TextEditor(Controller)
        {
            Color = theme.Body,
            CaretColor = theme.Accent,
            BackgroundColor = theme.Canvas,
            // The size must come from the parent, never from the content. A content-sized editor lays
            // out the whole document, and past about a million glyphs Goo's Vulkan renderer throws.
            FlexGrow = 1,
            FlexBasis = 0,
            MinHeight = 0,
            MinWidth = 0,
            // Before the click is taken, so that it lands where it is seen.
            OnPointerDown = _ =>
            {
                Unmark();
                Buffer.Settle();
            },
        };
        var layers = new List<TextPresentationLayer>();
        if (styled && Buffer.Layer is { } layer)
        {
            layers.Add(layer);
        }

        if (Buffer.Dimming is { } dimming)
        {
            layers.Add(dimming);
        }

        if (Buffer.Marking is { } marking)
        {
            layers.Add(marking);
        }

        if (Buffer.Places is { } places)
        {
            layers.Add(places.Layer);
        }

        view.Layers = [.. layers];
        return view;
    }

    /// <summary>Where the mounted view is, for scrolling to the caret.</summary>
    public ElementHandle Handle { get; } = new();

    /// <summary>Called before each editor command, so work that follows the caret can be posted.</summary>
    public void OnCommand(Action<TextCommand> command) => Controller.OnCommand = given =>
    {
        // Everything but typing on may look at the lines below.
        if (given.Kind is not (TextCommandKind.Insert or TextCommandKind.DeleteBackward or TextCommandKind.DeleteForward))
        {
            Buffer.Settle();
        }

        Unmark();
        Buffer.Expect(given.Kind, Controller.Selection.Anchor.Offset, Controller.Selection.Active.Offset);
        command(given);
        return false;
    };

    /// <summary>Scrolls so the caret line sits at <paramref name="height"/> of the view, where the mounted view can tell.</summary>
    public void CenterCaret(double height)
    {
        if (Handle.IsMounted
            && Handle.GetTextCaretRect(Controller.Selection.Active, TextCoordinateSpace.Element) is { } caret)
        {
            var target = Typewriter.Target(Controller.ScrollTargetY, caret.Y, caret.Height, Handle.BorderBox.Height, height);
            Controller.ScrollTo(Controller.ScrollTargetX, target);
        }
    }

    /// <summary>
    /// Paints behind the selection, for when focus stays outside the editor, where Goo draws no selection.
    /// Gone at the next command or click in the editor.
    /// </summary>
    public void Mark(Color color)
    {
        var (start, end) = Range;
        Buffer.Marking ??= new TextPresentationLayer(Buffer.Document);
        Buffer.Marking.ReplaceStyles([new TextStyleRange("mark", start, end - start, new Style { BackgroundColor = color })]);
    }

    public void Unmark() => Buffer.Marking?.Clear();

    /// <summary>Draws the paragraphs away from the caret in <paramref name="faded"/>, or none when null.</summary>
    public void DimOthers(Color? faded)
    {
        if (faded is not { } color)
        {
            Buffer.Dimming?.Dispose();
            Buffer.Dimming = null;
            return;
        }

        Buffer.Dimming ??= new TextPresentationLayer(Buffer.Document);
        var spans = Paragraphs.Others(Buffer.Text, Controller.Selection.Active.Offset);
        var style = new Style { Color = color };
        Buffer.Dimming.ReplaceStyles([.. spans.Select((s, i) => new TextStyleRange($"d{i}", s.Start, s.Length, style))]);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Controller.Dispose();
        Buffer.Panes--;
    }
}
