using Larik.Contracts;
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

    /// <summary>Keeps carets and clicks in the right place after an edit. Null while evicted.</summary>
    internal LinePlaces? Places { get; private set; }

    internal int Panes { get; set; }

    /// <summary>Dims every paragraph but the one at the caret. Created when first asked for.</summary>
    internal TextPresentationLayer? Dimming { get; set; }

    /// <summary>A place pointed at from outside the editor. Created when first asked for.</summary>
    internal TextPresentationLayer? Marking { get; set; }

    /// <summary>Creates what the mounted views need, unless it is there.</summary>
    internal void Prepare()
    {
        Layer ??= new TextPresentationLayer(Document);
        Places ??= new LinePlaces(Document, late: true);
    }

    /// <summary>
    /// Puts the lines below the last edit in their places, when they still have the old ones. Call it when
    /// typing pauses; a click and a move of the caret do it themselves.
    /// </summary>
    public void Settle() => Places?.Settle();

    /// <summary>Whether <see cref="Settle"/> has something to do.</summary>
    public bool NeedsSettling => Places?.Stale == true;

    /// <summary>Drops everything derived from the text.</summary>
    internal void Release()
    {
        Layer?.Dispose();
        Places?.Dispose();
        Dimming?.Dispose();
        Marking?.Dispose();
        (Layer, Places, Dimming, Marking) = (null, null, null, null);
    }

    public string Text => Document.GetText();

    /// <summary>At most <paramref name="most"/> characters before a place, without reading the whole text.</summary>
    public string Before(int place, int most) => Document.GetText(new TextRange(Math.Max(0, place - most), Math.Min(place, most)));

    public long Version => Document.Version;

    public bool CanUndo => Document.CanUndo;

    public bool CanRedo => Document.CanRedo;

    public bool IsDirty => Document.Version != savedVersion;

    public int StyleCount => Layer?.GetStyles().Count ?? 0;

    /// <summary>Replaces a range as one edit of its own in the typing history.</summary>
    public void Patch(int start, int length, string inserted)
    {
        // An edit here would be saved later as the writer's own.
        Origin.Demand("edit the open text");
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
