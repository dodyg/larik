using Goo;

namespace Larik.Editor;

/// <summary>
/// The one live document for an open manuscript item. It outlives its panes and eviction, so the
/// typing history survives navigation. UI thread only.
/// </summary>
public sealed class EditorBuffer
{
    private long savedVersion;

    internal EditorBuffer(string text)
    {
        Document = new TextDocument(text);
        savedVersion = Document.Version;
        Document.Changed += _ => Changed?.Invoke();
    }

    /// <summary>Raised on the UI thread after every committed edit, including undo and redo.</summary>
    public event Action? Changed;

    internal TextDocument Document { get; }

    /// <summary>Styles for the mounted views. Null while evicted.</summary>
    internal TextPresentationLayer? Layer { get; set; }

    internal int Panes { get; set; }

    /// <summary>Dims every paragraph but the one at the caret. Created when first asked for.</summary>
    internal TextPresentationLayer? Dimming { get; set; }

    public string Text => Document.GetText();

    public long Version => Document.Version;

    public bool CanUndo => Document.CanUndo;

    public bool CanRedo => Document.CanRedo;

    public bool IsDirty => Document.Version != savedVersion;

    public int StyleCount => Layer?.GetStyles().Count ?? 0;

    /// <summary>Replaces a range as one edit of its own in the typing history.</summary>
    public void Patch(int start, int length, string inserted)
    {
        Document.BreakUndoGroup();
        Document.Apply(new TextChange(new TextRange(start, length), inserted));
        Document.BreakUndoGroup();
    }

    /// <summary>Records that <paramref name="version"/> is durably saved. Newer edits stay dirty.</summary>
    public void Acknowledge(long version)
    {
        if (version > savedVersion && version <= Document.Version)
        {
            savedVersion = version;
        }
    }

    /// <summary>Applies background styles only if they describe the current text.</summary>
    public bool ApplyStyles(long version, IReadOnlyList<StyleSpan> spans, EditorTheme? theme = null)
    {
        if (Layer is null || version != Document.Version)
        {
            return false;
        }

        theme ??= EditorTheme.Light;
        var ranges = new TextStyleRange[spans.Count];
        for (var i = 0; i < spans.Count; i++)
        {
            var span = spans[i];
            ranges[i] = new TextStyleRange($"s{i}", span.Start, span.Length, theme.StyleFor(span.Kind));
        }

        Layer.ReplaceStyles(ranges);
        return true;
    }
}
