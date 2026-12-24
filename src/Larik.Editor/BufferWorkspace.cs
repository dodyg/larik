using Goo;

namespace Larik.Editor;

/// <summary>The open buffers of one project session.</summary>
public sealed class BufferWorkspace : IDisposable
{
    private readonly Dictionary<string, EditorBuffer> buffers = new(StringComparer.Ordinal);
    private readonly List<EditorPane> panes = [];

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
        buffer.Layer = null;
        return true;
    }

    public void Dispose()
    {
        foreach (var pane in panes)
        {
            pane.Dispose();
        }

        foreach (var buffer in buffers.Values)
        {
            buffer.Layer?.Dispose();
            buffer.Layer = null;
        }

        panes.Clear();
        buffers.Clear();
    }
}
