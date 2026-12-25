using Goo;

namespace Larik.Editor;

/// <summary>
/// Goo 0.34.2 keeps the lines below an edit but not their new offsets, so the caret is drawn, and a
/// click lands, as many characters off as were typed. Any change to a layer drops those lines, which
/// then have to be laid out again. That takes far longer than drawing a letter, so with
/// <paramref name="late"/> it waits until something could tell: the caret comes to where the next line
/// is thought to begin, or the owner says so with <see cref="Settle"/>. Remove this once Goo moves the
/// offsets itself.
/// </summary>
public sealed class LinePlaces : IDisposable
{
    private readonly TextDocument document;
    private readonly bool late;

    /// <summary>Where the edited line is thought to end, while the lines below it have their old places.</summary>
    private int? below;

    /// <summary>Where the edited line begins.</summary>
    private int line;

    private string text;

    public LinePlaces(TextDocument document, bool late = false)
    {
        (this.document, this.late) = (document, late);
        text = late ? document.GetText() : "";
        Layer = new TextPresentationLayer(document);
        document.Changed += Refresh;
    }

    /// <summary>Styles nothing. Every view of the document needs it.</summary>
    public TextPresentationLayer Layer { get; }

    /// <summary>Whether the lines below the last edit still have their old places.</summary>
    public bool Stale => below is not null;

    /// <summary>Puts the lines in their places: before a click or a move of the caret, and when typing pauses.</summary>
    public void Settle()
    {
        if (Stale)
        {
            Drop();
        }
    }

    public void Dispose()
    {
        document.Changed -= Refresh;
        Layer.Dispose();
    }

    private void Refresh(TextDocumentChange change)
    {
        if (!late || !CanWait(change))
        {
            Drop();
        }
    }

    private void Drop()
    {
        below = null;
        Layer.ReplaceStyles([new TextStyleRange("places", 0, 0, new Style())]);
    }

    /// <summary>Whether the caret after this edit is still before every line that has its old place.</summary>
    private bool CanWait(TextDocumentChange change)
    {
        var (before, now) = (text, document.GetText());
        text = now;
        if (change.Changes is not [var edit] || edit.Range.End > before.Length
            || HasBreak(edit.InsertedText) || HasBreak(before.AsSpan(edit.Range.Start, edit.Range.Length)))
        {
            return false;
        }

        var caret = edit.Range.Start + edit.InsertedText.Length;
        var end = now.AsSpan(caret).IndexOfAny('\r', '\n');
        if (end < 0)
        {
            // Nothing is below.
            return true;
        }

        var began = now.AsSpan(0, caret).LastIndexOfAny('\r', '\n') + 1;
        if (below is null)
        {
            (below, line) = (caret + end - edit.InsertedText.Length + edit.Range.Length, began);
        }

        // Once another line is written in, more than one place is out of date.
        return line == began && caret <= below;
    }

    private static bool HasBreak(ReadOnlySpan<char> part) => part.ContainsAny('\r', '\n');
}
