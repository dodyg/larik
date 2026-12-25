using System.Text.RegularExpressions;
using Goo;
using Larik.Editor;
using Larik.Markdown;

namespace Larik.Desktop;

/// <summary>
/// The names of emoji that fit what is being typed after a colon, in a list at the caret. The keyboard stays
/// with the text: the list only takes the keys that choose from it while it is open.
/// </summary>
internal sealed partial class EmojiList(Action changed)
{
    /// <summary>How many rows are seen at once. The arrows lead to the rest.</summary>
    public const int Shown = 8;

    /// <summary>More than the longest name.</summary>
    private const int Longest = 80;

    private EditorPane? pane;
    private int start;
    private string typed = "";
    private IReadOnlyList<(string Name, string Emoji)> found = [];
    private int marked;

    /// <summary>Where the change that comes next is typed. Two views of a document both hear of it.</summary>
    private EditorPane? typing;

    /// <summary>Where the colon is for which the writer sent the list away.</summary>
    private (EditorPane Pane, int Start)? refused;

    /// <summary>Where the colon is for which the writer asked for the list. It stays open there for less than two letters.</summary>
    private (EditorPane Pane, int Start)? wanted;

    // A name is not read as an emoji directly after a letter or digit, and a backslash keeps the colon as it is.
    // Two characters, the first no digit, so that :p and 9:30 stay what they are.
    [GeneratedRegex(@"(?<![\p{L}\p{N}\\]):(?<name>[a-z+-][a-z0-9_+-]+)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Beginning();

    // When the writer asks for the list, whatever a name can begin with is enough, also nothing.
    [GeneratedRegex(@"(?<![\p{L}\p{N}\\]):(?<name>[a-z0-9_+-]*)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Any();

    /// <summary>The place of the colon and what follows it up to the caret, or null when no name is being typed.</summary>
    /// <param name="byHand">Whether the writer asked for the list, so that a colon alone is enough.</param>
    public static (int Start, string Typed)? Asked(string text, int caret, bool byHand = false)
    {
        var from = Math.Max(0, caret - Longest);
        var match = (byHand ? Any() : Beginning()).Match(text[from..caret]);
        if (!match.Success)
        {
            return null;
        }

        // Names in code stay as they are written.
        var colon = from + match.Index;
        var line = colon == 0 ? 0 : text.LastIndexOf('\n', colon - 1) + 1;
        var fences = 0;
        for (var at = 0; at < line; at = text.IndexOf('\n', at) + 1)
        {
            var rest = text.AsSpan(at).TrimStart(' ');
            fences += rest.StartsWith("```") || rest.StartsWith("~~~") ? 1 : 0;
        }

        return fences % 2 == 1 || text.AsSpan(line, colon - line).Count('`') % 2 == 1 ? null : (colon, match.Groups["name"].Value);
    }

    /// <summary>Before a command of the editor. Whatever does not type on closes the list.</summary>
    public void Before(EditorPane at, TextCommandKind command)
    {
        typing = command is TextCommandKind.Insert or TextCommandKind.DeleteBackward ? at : null;
        if (typing is null)
        {
            (refused, wanted) = (null, null);
            Close();
        }
    }

    /// <summary>After the text changed: opens, narrows or closes the list.</summary>
    public void Follow(EditorPane at, TextDocumentChange change)
    {
        if (typing is not null && !ReferenceEquals(typing, at))
        {
            return;
        }

        // The caret has not moved yet, but it goes where the change ends.
        var to = change.Changes is [var edit] ? edit.Range.Start + edit.InsertedText.Length : 0;
        var asked = typing is not null && at.Controller.Composition is null
            // Most of what is typed is no name, and the whole text is only read for one.
            && (wanted is null ? Beginning() : Any()).IsMatch(at.Buffer.Before(to, Longest))
            ? Asked(at.Buffer.Text, to, wanted is not null)
            : null;
        if (wanted is not null && wanted != (at, asked?.Start ?? -1))
        {
            // Another colon, or none: from here on the list opens by itself again.
            wanted = null;
            asked = asked is null ? null : Asked(at.Buffer.Text, to);
        }

        if (asked is not { } name)
        {
            refused = null;
            Close();
            return;
        }

        if (refused == (at, name.Start))
        {
            return;
        }

        Show(at, name.Start, name.Typed);
    }

    /// <summary>Opens the list for the name at the caret because the writer asks for it. False when there is none.</summary>
    public bool Open(EditorPane at)
    {
        var (from, to) = at.Range;
        if (from != to || at.Controller.Composition is not null || Asked(at.Buffer.Text, to, byHand: true) is not { } name
            || !Show(at, name.Start, name.Typed))
        {
            return false;
        }

        (refused, wanted) = (null, (at, name.Start));
        return true;
    }

    private bool Show(EditorPane at, int colon, string name)
    {
        var names = EmojiNames.Find(name);
        if (names.Count == 0)
        {
            Close();
            return false;
        }

        (pane, start, typed, found, marked) = (at, colon, name, names, 0);
        changed();
        return true;
    }

    public void Close()
    {
        if (pane is not null)
        {
            (pane, found) = (null, []);
            changed();
        }
    }

    /// <summary>A key pressed in the text, before the text has it.</summary>
    public bool Key(KeyEvent key)
    {
        if (pane is null || key.IsComposing || key.Modifiers != KeyModifiers.None)
        {
            return false;
        }

        switch (key.Key)
        {
            case Goo.Key.Down or Goo.Key.Up:
                marked = (marked + (key.Key == Goo.Key.Down ? 1 : found.Count - 1)) % found.Count;
                changed();
                return true;
            case Goo.Key.PageDown or Goo.Key.PageUp:
                marked = Math.Clamp(marked + (key.Key == Goo.Key.PageDown ? Shown : -Shown), 0, found.Count - 1);
                changed();
                return true;
            case Goo.Key.Enter or Goo.Key.Tab:
                Take(marked);
                return true;
            case Goo.Key.Escape:
                (refused, wanted) = ((pane, start), null);
                Close();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Puts a name in the place of what was typed. The text keeps the name and not the picture.</summary>
    private void Take(int index)
    {
        var (at, name) = (pane!, $":{found[index].Name}:");
        var length = typed.Length + 1;
        var text = at.Buffer.Text;
        // The text may have been changed from elsewhere since.
        if (string.CompareOrdinal(text, start, $":{typed}", 0, length) == 0)
        {
            at.Buffer.Patch(start, length, name);
            var end = new TextPosition(start + name.Length);
            at.Controller.Selection = new(end, end);
        }

        Close();
        at.Handle.Focus();
    }

    /// <summary>
    /// The list over the window. It is no portal, because one takes the focus from the text when it opens.
    /// </summary>
    /// <param name="page">What the list is laid over, under the title bar of the window.</param>
    public Blob View(ElementHandle page)
    {
        var colon = new TextPosition(start);
        if (pane is not { } at
            || at.Handle.GetTextCaretRect(colon, TextCoordinateSpace.Element) is not { } inside
            || at.Handle.GetTextCaretRect(colon, TextCoordinateSpace.Window) is not { } place)
        {
            return new Column();
        }

        // Under the line, or above it where there is more room, and never over the line itself.
        var (text, over) = (at.Handle.BorderBox, page.BorderBox);
        var (above, below) = (inside.Y - Distance, text.Height - inside.Bottom - Distance);
        var under = below >= HeightOf(Math.Min(Shown, found.Count)) || below >= above;
        var fits = (int)(((under ? below : above) - HeightOf(0)) / (RowHeight + 1));
        var count = Math.Clamp(Math.Min(fits, found.Count), 1, Shown);
        var first = Math.Clamp(marked - (count / 2), 0, found.Count - count);
        var rows = found.Skip(first).Take(count).Select((item, i) => Line(item, first + i));
        var (width, height) = (Math.Min(Look.Size(300), text.Width), HeightOf(count));
        var left = Math.Max(0, Math.Min(inside.X, text.Width - width));
        return new Column([.. rows])
        {
            Position = PositionType.Absolute,
            Left = place.X - inside.X + left - over.X,
            Top = (under ? place.Bottom + Distance : place.Y - height - Distance) - over.Y,
            Width = width,
            Gap = 1,
            Padding = 4,
            BorderWidth = 1,
            BorderRadius = 8,
            BorderColor = Look.Border,
            BackgroundColor = Look.Canvas,
            BoxShadow = new BoxShadow(0, 4, 16, Color.Rgba(0, 0, 0, 60)),
            Accessibility = new Accessibility { Role = AccessibilityRole.List, Name = "Emoji names", SizeOfSet = found.Count },
        };
    }

    /// <summary>Between the line and the list.</summary>
    private const double Distance = 4;

    private static double RowHeight => Look.Size(28);

    /// <summary>With what is around the rows and between them.</summary>
    private static double HeightOf(int rows) => (rows * (RowHeight + 1)) + 9;

    private Blob Line((string Name, string Emoji) item, int index) => new Row(
        new Text(item.Emoji) { FontFamily = "Segoe UI Emoji", FontSize = Look.Size(16), Width = Look.Size(26), FlexShrink = 0, Color = Look.Body },
        new Column(Kit.Label($":{item.Name}:")) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0 })
    {
        Gap = 6,
        Height = RowHeight,
        Padding = new Edges(0, 8),
        AlignItems = AlignItems.Center,
        FlexShrink = 0,
        BorderRadius = 6,
        BackgroundColor = index == marked ? Look.Border : Color.Transparent,
        HoverStyle = new Style { BackgroundColor = Look.Border },
        OnPointerDown = press =>
        {
            if (press.Button == PointerButton.Primary)
            {
                // The text keeps the focus.
                press.PreventDefault();
                press.StopPropagation();
                Take(index);
            }
        },
        Accessibility = new Accessibility
        {
            Role = AccessibilityRole.ListItem, Name = $":{item.Name}:", Selected = index == marked, PositionInSet = index,
        },
    };
}
