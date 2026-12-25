using Goo;
using Goo.Widgets;
using Larik.Editor;

namespace Larik.Desktop;

/// <summary>A text area that owns its document, so that its caret can be kept in the right place.</summary>
internal sealed class AreaBox : Cell<TextArea>, IDisposable
{
    private TextEditorController? controller;
    private LinePlaces? places;

    protected override Blob Build()
    {
        controller ??= new TextEditorController(new TextDocument(Props.Value ?? ""));
        places ??= new LinePlaces(controller.Document);

        // Dispatched, so that whoever drew this box is built again and hands the new text back.
        return Props with
        {
            Key = null!,
            Controller = controller,
            Layers = [places.Layer],
            OnChange = text => Dispatch(Props.OnChange, text),
        };
    }

    public void Dispose()
    {
        places?.Dispose();
        controller?.Dispose();
    }
}
