using Goo;

namespace Larik.Editor;

/// <summary>
/// Goo 0.34.2 keeps the lines below an edit but not their new offsets, so the caret is drawn, and a
/// click lands, as many characters off as were typed. Any change to a layer drops those lines, and only
/// the ones near the view are laid out again. Remove this once Goo moves the offsets itself.
/// </summary>
public sealed class LinePlaces : IDisposable
{
    private readonly TextDocument document;

    public LinePlaces(TextDocument document)
    {
        this.document = document;
        Layer = new TextPresentationLayer(document);
        document.Changed += Refresh;
    }

    /// <summary>Styles nothing. Every view of the document needs it.</summary>
    public TextPresentationLayer Layer { get; }

    public void Dispose()
    {
        document.Changed -= Refresh;
        Layer.Dispose();
    }

    private void Refresh(TextDocumentChange change) =>
        Layer.ReplaceStyles([new TextStyleRange("places", 0, 0, new Style())]);
}
