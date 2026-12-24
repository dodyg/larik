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
        buffer.Panes++;
    }

    public EditorBuffer Buffer { get; }

    public TextEditorController Controller { get; }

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
        };
        if (styled && Buffer.Layer is { } layer)
        {
            view.Layers = [layer];
        }

        return view;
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
