using Goo;
using Goo.Widgets;

namespace Larik.Desktop;

/// <summary>The area under the toolbar: one editor, or two side by side.</summary>
internal static class EditorLayout
{
    /// <summary><paramref name="split"/> is the first pane's share, from 0 to 1.</summary>
    public static Column Body(Blob first, Blob? second, double split = 0.5, Action<double>? resized = null) =>
        new(second is null
            ? first
            : new SplitPane { First = first, Second = second, Value = split, OnChange = resized })
        {
            FlexGrow = 1,
            FlexBasis = 0,
            MinHeight = 0,
            MinWidth = 0,
        };
}
