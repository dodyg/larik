using System.Text.RegularExpressions;
using Goo;
using Larik.Editor;
using Larik.Markdown;

namespace Larik.Desktop;

/// <summary>What the list offers: emoji after a colon, documents after <c>[[</c>, sources after <c>[@</c> and images after <c>![</c>.</summary>
internal enum Offer
{
    Emoji,
    Link,
    Source,
    Image,
}

/// <summary>A row of the list: what it says and what it puts in the place of what was typed.</summary>
/// <param name="Picture">A small picture that stands where the icon would.</param>
/// <param name="Run">What is done after the words are put in.</param>
internal sealed record Choice(string Label, string Insert, string Icon = "", Func<Blob>? Picture = null, Action? Run = null);

/// <summary>A text the list can be opened in. Two of the same box are equal.</summary>
internal interface ICaretText
{
    string Text { get; }

    /// <summary>The box that holds the text.</summary>
    ElementHandle Handle { get; }

    /// <summary>Whether the list has to stay inside that box, which a box of one line cannot hold.</summary>
    bool Holds { get; }

    /// <summary>Puts words in the place of others and leaves the caret after them, in this box.</summary>
    void Replace(int start, int length, string inserted);
}

/// <summary>A view of the Markdown editor.</summary>
internal sealed record PaneText(EditorPane Pane) : ICaretText
{
    public string Text => Pane.Buffer.Text;

    public ElementHandle Handle => Pane.Handle;

    public bool Holds => true;

    public void Replace(int start, int length, string inserted)
    {
        Pane.Buffer.Patch(start, length, inserted);
        var end = new TextPosition(start + inserted.Length);
        Pane.Controller.Selection = new(end, end);
        Pane.Handle.Focus();
    }
}

/// <summary>
/// What fits the words being typed, in a list at the caret. The keyboard stays with the text: the list only
/// takes the keys that choose from it while it is open.
/// </summary>
internal sealed partial class CaretList(Action changed)
{
    /// <summary>How many rows are seen at once. The arrows lead to the rest.</summary>
    public const int Shown = 8;

    /// <summary>More than the longest name, and than a few keys cited together.</summary>
    private const int Longest = 200;

    /// <summary>More documents or sources than this are found by typing on.</summary>
    private const int Most = 100;

    private ICaretText? pane;
    private int start;

    /// <summary>What stands from <see cref="start"/> to the caret: the mark and what was typed after it.</summary>
    private string typed = "";

    private Offer offer;
    private IReadOnlyList<Choice> found = [];
    private int marked;

    /// <summary>Where the change that comes next is typed. Two views of a document both hear of it.</summary>
    private EditorPane? typing;

    /// <summary>Where the colon is for which the writer sent the list away.</summary>
    private (ICaretText At, int Start)? refused;

    /// <summary>Where the colon is for which the writer asked for the list. It stays open there for less than two letters.</summary>
    private (ICaretText At, int Start)? wanted;

    /// <summary>The documents and sources that fit what was typed.</summary>
    public Func<Offer, string, IReadOnlyList<Choice>> Offered { get; set; } = (_, _) => [];

    // A name is not read as an emoji directly after a letter or digit, and a backslash keeps the colon as it is.
    // Two characters, the first no digit, so that :p and 9:30 stay what they are.
    [GeneratedRegex(@"(?<![\p{L}\p{N}\\]):(?<name>[a-z+-][a-z0-9_+-]+)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Beginning();

    // When the writer asks for the list, whatever a name can begin with is enough, also nothing.
    [GeneratedRegex(@"(?<![\p{L}\p{N}\\]):(?<name>[a-z0-9_+-]*)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Any();

    [GeneratedRegex(@"(?<!\\)\[\[(?<name>[^\[\]\r\n]{0,60})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Linking();

    // Also after keys already cited in the same brackets.
    [GeneratedRegex(@"(?<!\\)\[(?:@[^\[\]\r\n;]*;[ \t]*)*(?<at>@)(?<name>[^\[\]\r\n;@]{0,40})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Citing();

    [GeneratedRegex(@"(?<!\\)!\[(?<name>[^\[\]\r\n]{0,60})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Imaging();

    /// <summary>Where the mark of a link, a citation or an image is and what follows it up to the caret, if either is being typed.</summary>
    public static (Offer Offer, int Start, string Typed)? Referring(string text, int caret)
    {
        var from = Math.Max(0, caret - Longest);
        var before = text[from..caret];
        var (match, kind) = (Linking().Match(before), Offer.Link);
        if (!match.Success)
        {
            (match, kind) = (Citing().Match(before), Offer.Source);
        }

        if (!match.Success)
        {
            (match, kind) = (Imaging().Match(before), Offer.Image);
        }

        if (!match.Success)
        {
            return null;
        }

        var at = from + (kind == Offer.Source ? match.Groups["at"].Index : match.Index);
        return InCode(text, at) ? null : (kind, at, match.Groups["name"].Value);
    }

    private static bool InCode(string text, int at)
    {
        var line = at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;
        var fences = 0;
        for (var next = 0; next < line; next = text.IndexOf('\n', next) + 1)
        {
            var rest = text.AsSpan(next).TrimStart(' ');
            fences += rest.StartsWith("```") || rest.StartsWith("~~~") ? 1 : 0;
        }

        return fences % 2 == 1 || text.AsSpan(line, at - line).Count('`') % 2 == 1;
    }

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
        return InCode(text, colon) ? null : (colon, match.Groups["name"].Value);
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

    /// <summary>After the text of the editor changed: opens, narrows or closes the list.</summary>
    public void Follow(EditorPane at, TextDocumentChange change)
    {
        if (typing is not null && !ReferenceEquals(typing, at))
        {
            return;
        }

        // The caret has not moved yet, but it goes where the change ends.
        var to = change.Changes is [var edit] ? edit.Range.Start + edit.InsertedText.Length : 0;
        if (typing is null || at.Controller.Composition is not null)
        {
            refused = null;
            wanted = null;
            Close();
            return;
        }

        // Most of what is typed asks for nothing, and the whole text is only read when something does.
        var tail = at.Buffer.Before(to, Longest);
        var asks = Linking().IsMatch(tail) || Citing().IsMatch(tail) || Imaging().IsMatch(tail) || (wanted is null ? Beginning() : Any()).IsMatch(tail);
        Follow(new PaneText(at), asks ? at.Buffer.Text : null, to);
    }

    /// <summary>After typing in a box that ends at <paramref name="to"/>.</summary>
    /// <param name="text">The whole text, or null when what was typed asks for nothing.</param>
    public void Follow(ICaretText at, string? text, int to)
    {
        var referring = text is null ? null : Referring(text, to);
        var asked = referring is { } reference ? reference
            : text is not null && Asked(text, to, wanted is not null) is { } colon ? (Offer.Emoji, colon.Start, colon.Typed)
            : ((Offer Offer, int Start, string Typed)?)null;
        if (wanted is { } mark && !Same(mark, at, asked?.Start ?? -1))
        {
            // Another colon, or none: from here on the list opens by itself again.
            wanted = null;
            if (asked is { Offer: Offer.Emoji })
            {
                asked = Asked(text!, to) is { } own ? (Offer.Emoji, own.Start, own.Typed) : null;
            }
        }

        if (asked is not { } now)
        {
            refused = null;
            Close();
            return;
        }

        if (refused is { } away && Same(away, at, now.Start))
        {
            return;
        }

        Show(at, now.Offer, now.Start, now.Typed);
    }

    private static bool Same((ICaretText At, int Start) mark, ICaretText at, int start) => mark.At.Equals(at) && mark.Start == start;

    /// <summary>Opens the list for the name at the caret because the writer asks for it. False when there is none.</summary>
    public bool Open(EditorPane at)
    {
        var (from, to) = at.Range;
        var box = new PaneText(at);
        if (from != to || at.Controller.Composition is not null || Asked(at.Buffer.Text, to, byHand: true) is not { } name
            || !Show(box, Offer.Emoji, name.Start, name.Typed))
        {
            return false;
        }

        (refused, wanted) = (null, (box, name.Start));
        return true;
    }

    private bool Show(ICaretText at, Offer kind, int mark, string name)
    {
        IReadOnlyList<Choice> choices = kind == Offer.Emoji
            ? [.. EmojiNames.Find(name).Select(e => new Choice($":{e.Name}:", $":{e.Name}:", e.Emoji))]
            : [.. Offered(kind, name).Take(Most)];
        if (choices.Count == 0)
        {
            Close();
            return false;
        }

        var before = kind switch { Offer.Link => "[[", Offer.Source => "@", Offer.Image => "![", _ => ":" };
        (pane, offer, start, typed, found, marked) = (at, kind, mark, before + name, choices, 0);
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

    /// <summary>Whether the list is open in this box.</summary>
    public bool IsIn(ICaretText at) => at.Equals(pane);

    /// <summary>
    /// The same choosing for a box that hands on its commands and not its keys: the arrows,
    /// Enter and Tab.
    /// </summary>
    public bool Command(TextCommand command)
    {
        if (pane is null)
        {
            return false;
        }

        switch (command.Kind)
        {
            case TextCommandKind.MoveUp or TextCommandKind.MoveDown:
                Step(command.Kind == TextCommandKind.MoveDown ? 1 : -1);
                return true;
            case TextCommandKind.InsertTab:
            case TextCommandKind.Insert when command.Text == "\n":
                Take(marked);
                return true;
            default:
                return false;
        }
    }

    private void Step(int by)
    {
        marked = (marked + by + found.Count) % found.Count;
        changed();
    }

    /// <summary>Sends the list away until another mark is typed.</summary>
    public void Dismiss()
    {
        if (pane is { } at)
        {
            (refused, wanted) = ((at, start), null);
            Close();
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
                Step(key.Key == Goo.Key.Down ? 1 : -1);
                return true;
            case Goo.Key.PageDown or Goo.Key.PageUp:
                marked = Math.Clamp(marked + (key.Key == Goo.Key.PageDown ? Shown : -Shown), 0, found.Count - 1);
                changed();
                return true;
            case Goo.Key.Enter or Goo.Key.Tab:
                Take(marked);
                return true;
            case Goo.Key.Escape:
                Dismiss();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Puts a row in the place of what was typed. The text keeps names and keys, not what they show.</summary>
    private void Take(int index)
    {
        var (at, inserted, length, run) = (pane!, found[index].Insert, typed.Length, found[index].Run);
        var text = at.Text;
        // The text may have been changed from elsewhere since.
        if (string.CompareOrdinal(text, start, typed, 0, length) == 0)
        {
            // A citation is closed, unless it goes on or has its bracket already.
            if (offer == Offer.Source && (start + length >= text.Length || text[start + length] is not (']' or ';' or ',')))
            {
                inserted += "]";
            }

            // What is put in asks for nothing more.
            typing = null;
            // The caret may stay before a bracket that was there, which must not ask again.
            refused = (at, start);
            Close();
            at.Replace(start, length, inserted);
            run?.Invoke();
            return;
        }

        Close();
    }

    /// <summary>
    /// The list over the window. It is no portal, because one takes the focus from the text when it opens.
    /// </summary>
    /// <param name="page">What the list is laid over, under the title bar of the window.</param>
    public Blob View(ElementHandle page)
    {
        var colon = new TextPosition(start);
        if (pane is not { } at
            || at.Handle.GetTextCaretRect(colon, TextCoordinateSpace.Element) is not { } own
            || at.Handle.GetTextCaretRect(colon, TextCoordinateSpace.Window) is not { } place)
        {
            return new Column();
        }

        // Under the line, or above it where there is more room, and never over the line itself.
        var over = page.BorderBox;
        var (text, inside) = at.Holds
            ? (at.Handle.BorderBox, new Point(own.X, own.Y))
            : (over, new Point(place.X - over.X, place.Y - over.Y));
        var (above, below) = (inside.Y - Distance, text.Height - inside.Y - own.Height - Distance);
        var under = below >= HeightOf(Math.Min(Shown, found.Count)) || below >= above;
        var fits = (int)(((under ? below : above) - HeightOf(0)) / (RowHeight + 1));
        var count = Math.Clamp(Math.Min(fits, found.Count), 1, Shown);
        var first = Math.Clamp(marked - (count / 2), 0, found.Count - count);
        var rows = found.Skip(first).Take(count).Select((item, i) => Line(item, first + i));
        var (width, height) = (Math.Min(Look.Size(offer == Offer.Emoji ? 300 : 420), text.Width), HeightOf(count));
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
            Accessibility = new Accessibility
            {
                Role = AccessibilityRole.List, SizeOfSet = found.Count,
                Name = offer switch { Offer.Link => "Documents", Offer.Source => "Sources", Offer.Image => "Images", _ => "Emoji names" },
            },
        };
    }

    /// <summary>Between the line and the list.</summary>
    private const double Distance = 4;

    private static double RowHeight => Look.Size(28);

    /// <summary>With what is around the rows and between them.</summary>
    private static double HeightOf(int rows) => (rows * (RowHeight + 1)) + 9;

    private Blob Line(Choice item, int index) => new Row([
        .. item.Picture is { } picture ? new[] { picture() } : [],
        .. item.Icon.Length == 0 ? [] : new Blob[] { new Text(item.Icon) { FontFamily = "Segoe UI Emoji", FontSize = Look.Size(16), Width = Look.Size(26), FlexShrink = 0, Color = Look.Body } },
        new Column(Kit.Label(item.Label)) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0 }])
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
            Role = AccessibilityRole.ListItem, Name = item.Label, Selected = index == marked, PositionInSet = index,
        },
    };
}
