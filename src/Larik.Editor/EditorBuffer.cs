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
    private (IDisposable Group, string Run, long Version)? typing;
    private (long Version, int First, int Last, int Lines, string Text)? expected;

    /// <summary>More than this at once in a box outside the editor is taken to have been pasted.</summary>
    private const int MostTyped = 32;

    internal EditorBuffer(string text)
    {
        Document = new TextDocument(text);
        savedVersion = Document.Version;
        Document.Changed += change =>
        {
            Measure(change.BeforeVersion);
            Changed?.Invoke();
        };
    }

    /// <summary>Raised on the UI thread after every committed edit, including undo and redo.</summary>
    public event Action? Changed;

    /// <summary>Whether anybody wants to hear what is typed now.</summary>
    public Func<bool>? Measuring { get; set; }

    /// <summary>
    /// The writer typed or deleted: the lines it touched as they were and as they are. Not raised for
    /// paste, cut, undo or a change the app makes.
    /// </summary>
    public event Action<string, string>? Typed;

    /// <summary>Called before each editor command with what is selected.</summary>
    internal void Expect(TextCommandKind kind, int anchor, int active)
    {
        expected = null;
        if (kind is TextCommandKind.Insert or TextCommandKind.InsertTab or TextCommandKind.CommitComposition
            or TextCommandKind.DeleteBackward or TextCommandKind.DeleteForward
            or TextCommandKind.DeleteWordBackward or TextCommandKind.DeleteWordForward)
        {
            Expect(Math.Min(anchor, active), Math.Max(anchor, active));
        }
    }

    private void Expect(int start, int end)
    {
        if (Typed is null || Measuring?.Invoke() == false)
        {
            return;
        }

        // To the nearest line with something on it each way, which is as far as one delete can join.
        var first = Math.Max(0, Document.GetLineIndex(start) - 1);
        while (first > 0 && string.IsNullOrWhiteSpace(Document.GetLineText(first)))
        {
            first--;
        }

        var last = Math.Min(Document.LineCount - 1, Document.GetLineIndex(end) + 1);
        while (last < Document.LineCount - 1 && string.IsNullOrWhiteSpace(Document.GetLineText(last)))
        {
            last++;
        }

        expected = (Document.Version, first, last, Document.LineCount, Lines(first, last));
    }

    private string Lines(int first, int last)
    {
        var from = Document.GetLineRange(first).Start;
        var end = Document.GetLineRange(last);
        return Document.GetText(new TextRange(from, end.Start + end.Length - from));
    }

    private void Measure(long version)
    {
        var was = expected;
        expected = null;
        if (was is { } before && before.Version == version)
        {
            var last = Math.Clamp(before.Last + Document.LineCount - before.Lines, before.First, Document.LineCount - 1);
            Typed?.Invoke(before.Text, Lines(before.First, last));
        }
    }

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
        EndTyping();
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
        EndTyping();
        expected = null;
        Document.BreakUndoGroup();
        Document.Apply(new TextChange(new TextRange(start, length), inserted));
        Document.BreakUndoGroup();
    }

    /// <summary>
    /// Replaces a range as part of what is typed in one box outside the editor. Edits of the same
    /// <paramref name="run"/> that follow each other are one step of the typing history.
    /// </summary>
    public void Type(int start, int length, string inserted, string run)
    {
        Origin.Demand("edit the open text");
        // Anything else that touched the text since, an undo too, ends the step.
        if (typing is not { } open || open.Run != run || open.Version != Document.Version)
        {
            EndTyping();
            Document.BreakUndoGroup();
            typing = (Document.UndoGroup(), run, Document.Version);
        }

        var group = typing.Value.Group;
        typing = (group, run, Document.Version + 1);
        expected = null;
        if (inserted.Length <= MostTyped)
        {
            Expect(start, start + length);
        }

        Document.Apply(new TextChange(new TextRange(start, length), inserted));
        typing = (group, run, Document.Version);
    }

    /// <summary>Closes the step that <see cref="Type"/> holds open, if any. Call it before the text is edited another way.</summary>
    public void EndTyping()
    {
        var open = typing;
        typing = null;
        open?.Group.Dispose();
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
