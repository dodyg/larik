using Goo;

namespace Larik.Editor;

/// <summary>The open buffers of one project session.</summary>
public sealed class BufferWorkspace : IDisposable
{
    private readonly Dictionary<string, EditorBuffer> buffers = new(StringComparer.Ordinal);
    private readonly List<EditorPane> panes = [];

    /// <summary>Says why a document's typing history is gone.</summary>
    public event Action<string, string>? Invalidated;

    /// <summary>
    /// Puts a buffer with new text in place of the old one. Its panes are closed and its typing
    /// history cannot apply to the new text, so it goes with them.
    /// </summary>
    public void Replace(string documentId, string text)
    {
        if (!buffers.TryGetValue(documentId, out var old))
        {
            return;
        }

        foreach (var pane in panes.Where(pane => pane.Buffer == old).ToList())
        {
            Close(pane);
        }

        old.Layer?.Dispose();
            old.Dimming?.Dispose();
        buffers[documentId] = new EditorBuffer(text);
        if (old.CanUndo || old.CanRedo)
        {
            Invalidated?.Invoke(documentId, "Typing undo ended because the text was replaced.");
        }
    }

    /// <summary>The buffer of an opened document, evicted or not.</summary>
    public EditorBuffer? Find(string documentId) => buffers.GetValueOrDefault(documentId);

    public void Close(EditorPane pane)
    {
        pane.Dispose();
        panes.Remove(pane);
    }

    /// <summary><paramref name="text"/> is used only the first time the document is opened.</summary>
    public EditorPane OpenPane(string documentId, string text)
    {
        if (!buffers.TryGetValue(documentId, out var buffer))
        {
            buffers[documentId] = buffer = new EditorBuffer(text);
        }

        buffer.Layer ??= new TextPresentationLayer(buffer.Document);
        var pane = new EditorPane(buffer);
        panes.Add(pane);
        return pane;
    }

    /// <summary>
    /// Releases the derived state of a clean buffer with no panes. The document stays, because Goo
    /// keeps undo history inside it and offers no way to export it.
    /// </summary>
    public bool TryEvict(string documentId)
    {
        if (!buffers.TryGetValue(documentId, out var buffer) || buffer.IsDirty || buffer.Panes > 0)
        {
            return false;
        }

        buffer.Layer?.Dispose();
            buffer.Dimming?.Dispose();
            buffer.Dimming = null;
        buffer.Layer = null;
        return true;
    }

    public void Dispose()
    {
        foreach (var pane in panes)
        {
            pane.Dispose();
        }

        foreach (var (documentId, buffer) in buffers)
        {
            if (buffer.CanUndo || buffer.CanRedo)
            {
                Invalidated?.Invoke(documentId, "Typing undo ended because the project was closed.");
            }

            buffer.Layer?.Dispose();
            buffer.Dimming?.Dispose();
            buffer.Dimming = null;
            buffer.Layer = null;
        }

        panes.Clear();
        buffers.Clear();
    }
}
