using System.Text.Json;
using System.Text.Json.Serialization;
using Goo;
using Goo.Widgets;
using Larik.Contracts;
using Larik.Markdown;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Desktop;

/// <summary>A key with its modifiers, written as "Ctrl+Shift+P".</summary>
internal readonly record struct Chord(Goo.Key Key, bool Ctrl, bool Shift, bool Alt)
{
    public static Chord? Parse(string text)
    {
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = parts[..^1].Select(p => p.ToUpperInvariant()).ToHashSet();
        // A digit is written as itself.
        var name = parts[^1] is [>= '0' and <= '9'] digit ? $"Number{digit}" : parts[^1];
        return modifiers.IsSubsetOf(["CTRL", "SHIFT", "ALT"]) && !int.TryParse(name, out _)
            && Enum.TryParse<Goo.Key>(name, ignoreCase: true, out var key) && key != Goo.Key.Unknown
            ? new(key, modifiers.Contains("CTRL"), modifiers.Contains("SHIFT"), modifiers.Contains("ALT"))
            : null;
    }

    public override string ToString() => (Ctrl ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Shift ? "Shift+" : "")
        + (Key is >= Goo.Key.Number0 and <= Goo.Key.Number9 ? ((int)(Key - Goo.Key.Number0)).ToString(System.Globalization.CultureInfo.InvariantCulture) : Key);
}

/// <summary>
/// The shortcuts a writer can change. The ones the editor and the project tree own are reserved, so
/// that a new choice cannot take them over.
/// </summary>
internal sealed class Keymap
{
    private static readonly (string Command, string Chord)[] Defaults =
    [
        ("quickOpen", "Ctrl+P"), ("findText", "Ctrl+F"), ("commandSearch", "Ctrl+Shift+P"), ("gotoLine", "Ctrl+G"), ("headings", "Ctrl+H"),
        ("bookmark", "Ctrl+D"), ("back", "Ctrl+Alt+Left"), ("forward", "Ctrl+Alt+Right"), ("lastEdit", "Ctrl+E"),
        ("recent", "Ctrl+R"), ("pin", "Ctrl+Shift+D"), ("focusMode", "F11"), ("typewriter", "F12"), ("paragraphFocus", "F4"),
        ("preview", "Ctrl+Shift+M"), ("binder", "Ctrl+Shift+B"), ("help", "F1"), ("emoji", "Ctrl+Space"),
        ("modules", "Ctrl+Shift+U"), ("newDocument", "Ctrl+N"),
        ("bold", "Ctrl+B"), ("italic", "Ctrl+I"), ("code", "Ctrl+Shift+K"), ("link", "Ctrl+K"), ("strike", "Ctrl+Shift+5"),
        ("heading1", "Ctrl+1"), ("heading2", "Ctrl+2"), ("heading3", "Ctrl+3"),
        ("bullets", "Ctrl+Shift+8"), ("numbers", "Ctrl+Shift+7"), ("quote", "Ctrl+Shift+9"),
    ];

    private static readonly Dictionary<string, string> Reserved = new()
    {
        ["Ctrl+Z"] = "Undo", ["Ctrl+Y"] = "Redo", ["Ctrl+X"] = "Cut", ["Ctrl+C"] = "Copy", ["Ctrl+V"] = "Paste",
        ["Ctrl+A"] = "Select all", ["F7"] = "Split", ["F8"] = "Merge", ["F9"] = "Comment", ["Delete"] = "Move to Trash",
        ["Alt+Up"] = "Move up", ["Alt+Down"] = "Move down", ["Alt+Left"] = "Move out", ["Alt+Right"] = "Move in",
    };

    private readonly Dictionary<string, Chord> chords = [];

    public Keymap(IReadOnlyDictionary<string, string>? overrides = null)
    {
        foreach (var (command, chord) in Defaults)
        {
            chords[command] = Chord.Parse(chord)!.Value;
        }

        // A stored choice that no longer parses or collides is passed over.
        foreach (var (command, chord) in overrides ?? new Dictionary<string, string>())
        {
            Bind(command, chord);
        }
    }

    public static IReadOnlyList<string> Commands { get; } = [.. Defaults.Select(d => d.Command)];

    /// <summary>The shortcuts that cannot be changed, with what they do.</summary>
    public static IReadOnlyDictionary<string, string> Fixed => Reserved;

    public Chord this[string command] => chords[command];

    public IReadOnlyDictionary<string, string> Changed => Defaults
        .Where(d => chords[d.Command].ToString() != Chord.Parse(d.Chord)!.Value.ToString())
        .ToDictionary(d => d.Command, d => chords[d.Command].ToString());

    /// <summary>Gives a command a shortcut, or says why it cannot have it.</summary>
    public string? Bind(string command, string text)
    {
        if (!chords.ContainsKey(command))
        {
            return "There is no such command.";
        }

        if (Chord.Parse(text) is not { } chord)
        {
            return "Write a shortcut like Ctrl+Shift+K or F6.";
        }

        if (Reserved.TryGetValue(chord.ToString(), out var owner))
        {
            return $"{chord} already does: {owner}.";
        }

        if (chords.FirstOrDefault(c => c.Key != command && c.Value == chord).Key is { } other)
        {
            return $"{chord} already does: {UiText.Get("en", other)}.";
        }

        if (!chord.Ctrl && !chord.Alt && chord.Key is < Goo.Key.F1 or > Goo.Key.F25)
        {
            return "Without Ctrl or Alt only function keys are taken, so that typing stays typing.";
        }

        chords[command] = chord;
        return null;
    }

    /// <summary>Whether a module may use it: nothing here does, and it does not get in the way of typing.</summary>
    public bool Free(Chord chord) => !Reserved.ContainsKey(chord.ToString()) && !chords.ContainsValue(chord)
        && (chord.Ctrl || chord.Alt || chord.Key is >= Goo.Key.F1 and <= Goo.Key.F25);

    public string? Match(Goo.Key key, bool ctrl, bool shift, bool alt)
    {
        var pressed = new Chord(key, ctrl, shift, alt);
        return chords.FirstOrDefault(c => c.Value == pressed).Key;
    }
}

internal sealed record Place(Guid Document, int Offset);

/// <summary>Where the writer has been. Going back and forward moves along it.</summary>
internal sealed class History
{
    private readonly List<Place> places = [];
    private int at = -1;

    public Place? LastEdit { get; private set; }

    public void Visit(Place place)
    {
        if (at >= 0 && places[at] == place)
        {
            return;
        }

        places.RemoveRange(at + 1, places.Count - at - 1);
        places.Add(place);
        if (places.Count > 100)
        {
            places.RemoveAt(0);
        }

        at = places.Count - 1;
    }

    public void Edited(Place place) => LastEdit = place;

    public int? LastPlace(Guid document) => places.LastOrDefault(p => p.Document == document)?.Offset;

    public Place? Back() => at > 0 ? places[--at] : null;

    public Place? Forward() => at + 1 < places.Count ? places[++at] : null;

    public IReadOnlyList<Guid> Recent => [.. places.AsEnumerable().Reverse().Select(p => p.Document).Distinct().Take(10)];
}

/// <summary>Device preferences for getting around: locale, shortcuts and each project's marked places.</summary>
internal sealed record NavigationPreferences(
    string Locale, Dictionary<string, string> Shortcuts, Dictionary<string, List<Place>> Bookmarks,
    Dictionary<string, List<Guid>>? Pinned = null, bool Private = false)
{
    public static NavigationPreferences Default => new("en", [], []);
}

[JsonSerializable(typeof(NavigationPreferences))]
internal sealed partial class NavigationJson : JsonSerializerContext;

/// <summary>One choice: its name, what tells it apart, its shortcut and the heading it stands under.</summary>
internal sealed record Entry(string Label, Action Run, string Note = "", string Keys = "", string Group = "", int Level = 0);

/// <summary>Quick open, command search, headings, lines, bookmarks and history, by keyboard.</summary>
internal sealed class Navigator
{
    private readonly Desk desk;
    private readonly string path;
    private NavigationPreferences preferences;
    private readonly Dictionary<Guid, string> seen = [];

    public Navigator(Desk desk, string preferencesDirectory)
    {
        this.desk = desk;
        path = Path.Combine(preferencesDirectory, "navigation.json");
        preferences = Load(path);
        written = Places();
        Keys = new(preferences.Shortcuts);
    }

    public Keymap Keys { get; private set; }

    public History Visits { get; private set; } = new();

    /// <summary>A private session keeps no history and writes no places down.</summary>
    public bool Private => preferences.Private;

    public string Locale => preferences.Locale;

    public string Mode { get; private set; } = "quickOpen";

    public string Query
    {
        get;
        set
        {
            // A box also reports what it already held, which must not move the mark.
            if (field != value)
            {
                (field, Marked) = (value, 0);
            }
        }
    } = "";

    /// <summary>The choice that Enter takes.</summary>
    public int Marked { get; private set; }

    /// <summary>Looks for words in the text.</summary>
    public LibraryView? Library { get; set; }

    private readonly Dictionary<string, string> typedShortcuts = [];
    private readonly ElementHandle marked = new();

    /// <summary>What a command not handled here does, such as focus mode.</summary>
    public Func<string, bool> Elsewhere { get; set; } = _ => false;

    /// <summary>Opens the calendar of writing days, offered while its module is on. Set by the window.</summary>
    public Action WritingDays { get; set; } = () => { };

    /// <summary>What is done to the project as a whole, offered by the command search. Set by the window.</summary>
    public Func<IEnumerable<Entry>> Project { get; set; } = () => [];

    public ElementHandle Field { get; } = new();

    /// <summary>Looks for the words given, or for those looked for before.</summary>
    public void Find(string words)
    {
        if (Library is { } library)
        {
            Query = words.Length > 0 ? words : library.Find;
            library.Seek(Query);
        }
    }

    private Workspace Workspace => desk.Workspace;

    private string ProjectKey => Workspace.ProjectId.ToString("N");

    public IReadOnlyList<Place> Bookmarks => preferences.Bookmarks.GetValueOrDefault(ProjectKey, []);

    private Place? Here => desk.Document is { } document && desk.Pane is { } pane
        ? new(document, pane.Controller.Selection.Active.Offset)
        : null;

    private Place? last;

    public IReadOnlyList<Guid> Pinned => preferences.Pinned?.GetValueOrDefault(ProjectKey) ?? [];

    /// <summary>The documents kept at hand: the pinned ones, then those visited last.</summary>
    public IReadOnlyList<Guid> Tabs
    {
        get
        {
            var documents = Workspace.Nodes.Where(n => n.Kind == NodeKinds.Document).Select(n => n.NodeId).ToHashSet();
            return [.. Pinned.Concat(Visits.Recent).Distinct().Where(documents.Contains).Take(8)];
        }
    }

    public void TogglePin()
    {
        if (Here is not { } here)
        {
            return;
        }

        var pins = Pinned.ToList();
        if (!pins.Remove(here.Document))
        {
            pins.Add(here.Document);
        }

        preferences = preferences with { Pinned = preferences.Pinned ?? [] };
        preferences.Pinned![ProjectKey] = pins;
        Save();
        desk.Say(pins.Contains(here.Document) ? "Pinned." : "Unpinned.");
    }

    /// <summary>Opens a tab where the writer left it.</summary>
    public void Open(Guid document) => Jump(new(document, Visits.LastPlace(document) ?? 0));

    public string Title(Guid document) => Workspace.Nodes.First(n => n.NodeId == document).Title;

    /// <summary>Notes where the writer is, where the text last changed, and each change of document.</summary>
    public void Observe()
    {
        if (Here is not { } here)
        {
            return;
        }

        var text = Workspace.Current(here.Document);
        if (seen.TryGetValue(here.Document, out var before) && before != text)
        {
            Visits.Edited(here);
        }

        seen[here.Document] = text;
        if (!Private && last is { } from && from.Document != here.Document)
        {
            Visits.Visit(from);
            Visits.Visit(here);
        }

        last = here;
    }

    public void Go(Place place)
    {
        if (!Workspace.Nodes.Any(n => n.NodeId == place.Document && n.Kind == NodeKinds.Document))
        {
            desk.Say("That document is gone.");
            return;
        }

        desk.Select(place.Document);
        if (desk.Document == place.Document)
        {
            var at = new TextPosition(Math.Clamp(place.Offset, 0, Workspace.Current(place.Document).Length));
            desk.Pane!.Controller.Selection = new TextSelection(at, at);
        }

        // Arriving this way is not a new visit, so that forward still works after back.
        last = Here;
        Observe();
    }

    /// <summary>Goes somewhere new and remembers both ends.</summary>
    private void Jump(Place place)
    {
        if (!Private && Here is { } from)
        {
            Visits.Visit(from);
        }

        Go(place);
        if (!Private)
        {
            Visits.Visit(place);
        }
    }

    public bool Run(string command)
    {
        Observe();
        switch (command)
        {
            case "quickOpen" or "commandSearch" or "gotoLine" or "headings" or "recent" or "findText":
                (Mode, Query, Marked) = (command, "", 0);
                desk.Say("");
                break;
            case "back" or "forward":
                if ((command == "back" ? Visits.Back() : Visits.Forward()) is { } place)
                {
                    Go(place);
                }

                break;
            case "lastEdit":
                if (Visits.LastEdit is { } edited)
                {
                    Jump(edited);
                }
                else
                {
                    desk.Say("Nothing has been edited yet.");
                }

                break;
            case "pin":
                TogglePin();
                break;
            case "bookmark":
                ToggleBookmark();
                break;
            default:
                if (Formats.Find(command) is { } format)
                {
                    desk.Format(format);
                    Workspace.Ui.Post(() => desk.Pane?.Handle.Focus());
                    break;
                }

                return Elsewhere(command);
        }

        return true;
    }

    public void ToggleBookmark()
    {
        if (Here is not { } here)
        {
            return;
        }

        var marks = Bookmarks.ToList();
        if (!marks.Remove(here))
        {
            marks.Add(here);
        }

        preferences.Bookmarks[ProjectKey] = marks;
        Save();
        desk.Say(marks.Contains(here) ? "Bookmarked." : "Bookmark removed.");
    }

    public string? Rebind(string command, string chord)
    {
        var problem = Keys.Bind(command, chord);
        if (problem is null)
        {
            preferences = preferences with { Shortcuts = new(Keys.Changed) };
            Save();
        }

        return problem;
    }

    public void SetPrivate(bool on)
    {
        // What was marked in the private session goes with it.
        var (bookmarks, pinned) = on ? (preferences.Bookmarks, preferences.Pinned) : written;
        preferences = preferences with { Private = on, Bookmarks = bookmarks, Pinned = pinned };
        Visits = new();
        Save();
        desk.Say(on ? "Private session: no history or bookmarks are written." : "History is kept again.");
    }

    public void RequestForget() => desk.Ask(new(
        "Clear the history of every project?",
        "Visited places, bookmarks and pinned documents are forgotten in all your projects. The text is not touched. This cannot be undone.",
        () =>
        {
            Forget();
            return Task.CompletedTask;
        },
        Destructive: true));

    /// <summary>Forgets visited places, bookmarks, pins and what was searched for, in every project.</summary>
    public void Forget()
    {
        preferences.Bookmarks.Clear();
        preferences.Pinned?.Clear();
        Visits = new();
        (Query, last, forgotten) = ("", null, true);
        Save();
        desk.Say("History cleared.");
    }

    public void SetLocale(string locale)
    {
        preferences = preferences with { Locale = UiText.Locales.Contains(locale) ? locale : "en" };
        Save();
        desk.Say("");
    }

    /// <summary>Jumps to a line of the open document, counting from one.</summary>
    public bool GoToLine(int line)
    {
        if (Here is not { } here || line < 1)
        {
            return false;
        }

        var text = Workspace.Current(here.Document);
        var offset = 0;
        for (var i = 1; i < line; i++)
        {
            var next = text.IndexOf('\n', offset);
            if (next < 0)
            {
                return false;
            }

            offset = next + 1;
        }

        Jump(here with { Offset = offset });
        return true;
    }

    /// <summary>The folders a document is in.</summary>
    private string Folders(Guid id)
    {
        var nodes = Workspace.Nodes.ToDictionary(n => n.NodeId);
        var parts = new List<string>();
        for (var at = nodes[id].ParentId; nodes.TryGetValue(at, out var node); at = node.ParentId)
        {
            parts.Insert(0, node.Title);
        }

        return string.Join(" / ", parts);
    }

    private const int Shown = 50;

    /// <summary>The choices for what is typed, in the order a press of Enter would take the first.</summary>
    public IReadOnlyList<Entry> Entries()
    {
        var folded = UiText.Fold(Query.Trim());
        IEnumerable<Entry> all = Mode switch
        {
            "quickOpen" => Documents(folded.Length == 0),
            "recent" => Tabs.Select(id => Document(id, "recent")),
            "headings" => Headings(),
            "gotoLine" => int.TryParse(Query, out var line)
                ? [new Entry($"{UiText.Get(Locale, "gotoLine")} {line}", () => GoToLine(line))]
                : [],
            "findText" => [],
            _ => Keymap.Commands.Where(c => c != "commandSearch")
                .Select(c => new Entry(UiText.Get(Locale, c), () => Run(c), "", Keys[c].ToString(), UiText.Get(Locale, Group(c))))
                .GroupBy(e => e.Group).SelectMany(g => g)
                .Concat(Project())
                .Concat(Workspace.IsOn(WritingDaysModule.Id) ? [new Entry("Writing days", WritingDays)] : Array.Empty<Entry>())
                .Concat(desk.Actions.Entries()),
        };
        return
        [
            .. all.Where(e => Mode == "gotoLine" || UiText.Fold($"{e.Label} {e.Note} {e.Keys}").Contains(folded, StringComparison.Ordinal)).Take(Shown),
        ];
    }

    private static string Group(string command) => command is "newDocument" ? "project" : command is "focusMode" or "typewriter" or "paragraphFocus" or "preview" or "binder" or "help" or "modules" ? "view"
        : Formats.Find(command) is null && command != "emoji" ? "goTo" : "format";

    private Entry Document(Guid id, string group) =>
        new(Title(id), () => Open(id), Folders(id), "", UiText.Get(Locale, group));

    /// <summary>Every document, after those at hand and the bookmarks while nothing is typed.</summary>
    private IEnumerable<Entry> Documents(bool untyped)
    {
        var tabs = untyped ? Tabs : [];
        var nodes = Workspace.Nodes.Where(n => n.Kind == NodeKinds.Document).Select(n => n.NodeId).ToHashSet();
        return
        [
            .. tabs.Select(id => Document(id, "recent")),
            .. untyped ? Bookmarks.Where(b => nodes.Contains(b.Document)).Select(Bookmark) : [],
            .. nodes.Except(tabs).Select(id => Document(id, "allDocuments")),
        ];
    }

    /// <summary>A bookmark is known by the line it stands in.</summary>
    private Entry Bookmark(Place place)
    {
        var text = Workspace.Current(place.Document);
        var line = LibraryView.Line(text, Math.Min(place.Offset, text.Length));
        return new(
            line.Length > 0 ? line : Title(place.Document), () => Jump(place), line.Length > 0 ? Title(place.Document) : "", "",
            UiText.Get(Locale, "bookmarks"));
    }

    public void Move(int by) => Marked = Math.Clamp(Marked + by, 0, Math.Max(0, Entries().Count - 1));

    /// <summary>Takes the marked choice and leads back to the text, unless the choice asks for more.</summary>
    public void Choose()
    {
        if (Mode == "findText")
        {
            Library?.Next();
            return;
        }

        if (Entries().ElementAtOrDefault(Marked) is { } entry)
        {
            Take(entry);
        }
    }

    private void Take(Entry entry)
    {
        var mode = Mode;
        entry.Run();
        Workspace.Ui.Post(() => (Mode == mode ? desk.Pane?.Handle : Field)?.Focus());
    }

    private IEnumerable<Entry> Headings()
    {
        if (Here is not { } here)
        {
            return [];
        }

        var text = Workspace.Current(here.Document);
        return LarikMarkdown.Parse(text).Descendants<HeadingBlock>().Select(heading => new Entry(
            LarikMarkdown.Letters(heading.Inline!),
            () => Jump(here with { Offset = heading.Span.Start }), Level: heading.Level - 1));
    }

    private void Save()
    {
        // A private session still keeps the choices. Of places it leaves what was written down before it.
        if (!Private || forgotten)
        {
            (written, forgotten) = (Places(), false);
        }

        var kept = Private ? preferences with { Bookmarks = written.Bookmarks, Pinned = written.Pinned } : preferences;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var staged = path + ".tmp";
            File.WriteAllBytes(staged, JsonSerializer.SerializeToUtf8Bytes(kept, NavigationJson.Default.NavigationPreferences));
            File.Move(staged, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // After what the caller says, which is true until the window closes.
            Workspace.Ui.Post(() => desk.Say($"This is not kept for next time: {error.Message}"));
        }
    }

    /// <summary>The places as they are in the file.</summary>
    private (Dictionary<string, List<Place>> Bookmarks, Dictionary<string, List<Guid>>? Pinned) written;

    private bool forgotten;

    private (Dictionary<string, List<Place>> Bookmarks, Dictionary<string, List<Guid>>? Pinned) Places() =>
        (preferences.Bookmarks.ToDictionary(p => p.Key, p => p.Value.ToList()),
            preferences.Pinned?.ToDictionary(p => p.Key, p => p.Value.ToList()));

    /// <summary>The shortcuts chosen on this device, for where no project is open.</summary>
    public static Keymap KeysOf(string preferencesDirectory) => new(Load(Path.Combine(preferencesDirectory, "navigation.json")).Shortcuts);

    private static NavigationPreferences Load(string path)
    {
        try
        {
            return File.Exists(path)
                && JsonSerializer.Deserialize(File.ReadAllBytes(path), NavigationJson.Default.NavigationPreferences) is
                    { Locale: not null, Shortcuts: not null, Bookmarks: not null } read
                ? read
                : NavigationPreferences.Default;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return NavigationPreferences.Default;
        }
    }

    private static readonly (string Mode, string Name)[] Modes =
        [("quickOpen", "documents"), ("headings", "headings"), ("findText", "text"), ("commandSearch", "commands")];

    private bool Key(KeyEvent key)
    {
        if (key.Key == Goo.Key.Escape && !key.IsComposing)
        {
            desk.Pane?.Handle.Focus();
            return true;
        }

        if (key.Key is not (Goo.Key.Down or Goo.Key.Up) || key.IsComposing || Mode == "findText")
        {
            return false;
        }

        Move(key.Key == Goo.Key.Down ? 1 : -1);
        desk.Say(desk.Message);
        Workspace.Ui.Post(() => marked.ScrollIntoView());
        return true;
    }

    /// <summary>One box, what it looks through, and what was found.</summary>
    public Blob View()
    {
        var lit = Mode switch
        {
            "recent" => "quickOpen",
            "gotoLine" => "headings",
            _ => Mode,
        };
        var head = new Column(
            Kit.Search(Query, value =>
            {
                Query = value;
                if (Mode == "findText")
                {
                    Library?.Seek(value);
                }

                desk.Say("");
            }, Choose, Key, Field, UiText.Get(Locale, Mode switch
            {
                "headings" => "askHeading",
                "findText" => "askWords",
                "commandSearch" => "askCommand",
                "gotoLine" => "askLine",
                _ => "askDocument",
            }), UiText.Get(Locale, Mode)),
            new ToggleGroup(
                [.. Modes.Select(m => new ToggleOption(m.Mode, UiText.Get(Locale, m.Name), null!, false))], lit,
                mode =>
                {
                    // What was typed stays: the same words may be a title, a heading or a command.
                    var typed = Query;
                    Run(mode);
                    Query = typed;
                    if (mode == "findText")
                    {
                        Library?.Seek(typed);
                    }

                    desk.Say("");
                    Workspace.Ui.Post(() => Field.Focus());
                })
            {
                Stretch = true,
                Density = Density.Compact,
                AccessibilityName = "What to look through",
            })
        {
            Gap = 8, Padding = new Edges(4, 14, 10, 14), FlexShrink = 0,
        };
        var found = Mode == "findText" ? Library?.Words() ?? [] : Rows();
        var list = Kit.Scroll(found);
        (list.Padding, list.Gap) = (new Edges(0, 8, 14, 8), 1);
        return new Column(head, list) { FlexGrow = 1, FlexBasis = 0, MinHeight = 0 };
    }

    private IEnumerable<Blob> Rows()
    {
        var entries = Entries();
        if (entries.Count == 0 && (Query.Length > 0 || Mode == "headings"))
        {
            yield return new Column(Kit.Muted(UiText.Get(Locale, "nothing"))) { Padding = new Edges(6, 8), FlexShrink = 0 };
        }

        var group = "";
        foreach (var (index, entry) in entries.Index())
        {
            if (entry.Group != group)
            {
                group = entry.Group;
                yield return new Column(Kit.Muted(group)) { Padding = new Edges(index == 0 ? 2 : 14, 8, 4, 8), FlexShrink = 0 };
            }

            var row = Kit.Pick(entry.Label, entry.Note, () => Take(entry), entry.Keys, index == Marked, entry.Level);
            if (index == Marked)
            {
                row.Handle = marked;
            }

            yield return row;
        }

        if (entries.Count == Shown)
        {
            yield return new Column(Kit.Muted(UiText.Get(Locale, "more"))) { Padding = new Edges(8, 8), FlexShrink = 0 };
        }
    }

    /// <summary>The language of the window, the shortcuts and what is remembered. All of it stays on this computer.</summary>
    public IEnumerable<Blob> Settings()
    {
        var folds = desk.Folds;
        yield return folds.Show("Language", null, false, () =>
        [
            Kit.Muted("Of the menus and commands translated so far. The language of your text is set under Revise, Spelling."),
            new ToggleGroup(
                [new("en", "English", null!, false), new("ar", "العربية", null!, false), new("id", "Indonesia", null!, false)],
                Locale, SetLocale)
            {
                Stretch = true, Density = Density.Compact, AccessibilityName = "Language of the window",
            },
        ]);
        yield return folds.Show(UiText.Get("en", "shortcuts"), null, false, () =>
        [
            Kit.Muted("Type one such as Ctrl+Shift+E, then press Enter."),
            .. Keymap.Commands.Select(c => Kit.Setting(UiText.Get(Locale, c), new Column(
                new TextField(typedShortcuts.GetValueOrDefault(c, Keys[c].ToString()), value => typedShortcuts[c] = value)
                {
                    AccessibilityName = $"{UiText.Get("en", "shortcuts")}: {UiText.Get(Locale, c)}",
                    Density = Density.Compact,
                    OnCommit = value => Rebound(c, value),
                }) { Width = 140 })),
        ]);
        yield return folds.Show("History", null, false, () =>
        [
            new ToggleSwitch(Private, SetPrivate, "Private session")
            {
                Description = "Writes down no history, and no new bookmarks or pins.", Density = Density.Compact,
            },
            Kit.Line(Kit.Press("Clear history", RequestForget)),
        ]);
    }

    private void Rebound(string command, string typed)
    {
        typedShortcuts.Remove(command);
        if (typed.Trim() != Keys[command].ToString())
        {
            desk.Say(Rebind(command, typed) ?? $"{UiText.Get(Locale, command)}: {Keys[command]}.");
        }
    }
}
