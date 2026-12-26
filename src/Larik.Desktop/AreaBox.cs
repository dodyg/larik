using Goo;
using Goo.Widgets;
using Larik.Editor;

namespace Larik.Desktop;

/// <summary>A text area that owns its document, so that its caret can be kept in the right place.</summary>
internal sealed class AreaBox : Cell<(TextArea Area, Func<TextCommand, bool>? Takes)>, IDisposable
{
    private TextEditorController? controller;
    private LinePlaces? places;

    protected override Blob Build()
    {
        controller ??= new TextEditorController(new TextDocument(Props.Area.Value ?? ""));
        places ??= new LinePlaces(controller.Document);
        controller.OnCommand = command => Props.Takes?.Invoke(command) == true;

        // Dispatched, so that whoever drew this box is built again and hands the new text back.
        return Props.Area with
        {
            Key = null!,
            Controller = controller,
            Layers = [places.Layer],
            OnChange = text => Dispatch(Props.Area.OnChange, text),
        };
    }

    public void Dispose()
    {
        places?.Dispose();
        controller?.Dispose();
    }
}
