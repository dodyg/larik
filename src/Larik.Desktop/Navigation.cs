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
        ("quickOpen", "Ctrl+P"), ("commandSearch", "Ctrl+Shift+P"), ("gotoLine", "Ctrl+G"), ("headings", "Ctrl+H"),
        ("bookmark", "Ctrl+D"), ("back", "Ctrl+Alt+Left"), ("forward", "Ctrl+Alt+Right"), ("lastEdit", "Ctrl+E"),
        ("recent", "Ctrl+R"), ("pin", "Ctrl+Shift+D"), ("focusMode", "F11"), ("typewriter", "F12"), ("paragraphFocus", "F4"),
        ("bold", "Ctrl+B"), ("italic", "Ctrl+I"), ("code", "Ctrl+Shift+K"), ("link", "Ctrl+K"),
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

internal sealed record Entry(string Label, Action Run);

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
        preferences = Load();
        Keys = new(preferences.Shortcuts);
    }

    public Keymap Keys { get; private set; }

    public History Visits { get; private set; } = new();

    /// <summary>A private session keeps no history and writes no places down.</summary>
    public bool Private => preferences.Private;

    public string Locale => preferences.Locale;

    public string Mode { get; private set; } = "commandSearch";

    public string Query { get; set; } = "";

    /// <summary>What a command not handled here does, such as focus mode.</summary>
    public Func<string, bool> Elsewhere { get; set; } = _ => false;

    public ElementHandle Field { get; } = new();

    private Workspace Workspace => desk.Workspace;

    private string ProjectKey => Workspace.ProjectId.ToString("N");

    public IReadOnlyList<Place> Bookmarks => preferences.Bookmarks.GetValueOrDefault(ProjectKey, []);

    private Place? Here => desk.Document is { } document && desk.Left is { } pane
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
            desk.Left!.Controller.Selection = new TextSelection(at, at);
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
            case "quickOpen" or "commandSearch" or "gotoLine" or "headings" or "recent":
                (Mode, Query) = (command, "");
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
        preferences = preferences with { Private = on };
        Visits = new();
        Save();
        desk.Say(on ? "Private session: no history or bookmarks are written." : "History is kept again.");
    }

    /// <summary>Forgets visited places, bookmarks, pins and what was searched for, in every project.</summary>
    public void Forget()
    {
        preferences.Bookmarks.Clear();
        preferences.Pinned?.Clear();
        Visits = new();
        (Query, last) = ("", null);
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

    private string Path_(Guid id)
    {
        var nodes = Workspace.Nodes.ToDictionary(n => n.NodeId);
        var parts = new List<string>();
        for (var at = id; nodes.TryGetValue(at, out var node); at = node.ParentId)
        {
            parts.Insert(0, node.Title);
        }

        return string.Join(" / ", parts);
    }

    /// <summary>The choices for what is typed, in the order a press of Enter would take the first.</summary>
    public IReadOnlyList<Entry> Entries()
    {
        var folded = UiText.Fold(Query.Trim());
        IEnumerable<Entry> all = Mode switch
        {
            "quickOpen" => Workspace.Nodes.Where(n => n.Kind == NodeKinds.Document)
                .Select(n => new Entry(Path_(n.NodeId), () => Jump(new(n.NodeId, 0)))),
            "recent" => Tabs.Select(id => new Entry(Path_(id), () => Open(id))),
            "headings" => Headings(),
            "gotoLine" => int.TryParse(Query, out var line)
                ? [new Entry($"{UiText.Get(Locale, "gotoLine")} {line}", () => GoToLine(line))]
                : [],
            _ => Keymap.Commands.Select(c => new Entry(
                $"{UiText.Get(Locale, c)}  ({Keys[c]})", () => Run(c))),
        };
        return
        [
            .. all.Where(e => Mode == "gotoLine" || UiText.Fold(e.Label).Contains(folded, StringComparison.Ordinal)).Take(30),
        ];
    }

    private IEnumerable<Entry> Headings()
    {
        if (Here is not { } here)
        {
            return [];
        }

        var text = Workspace.Current(here.Document);
        return LarikMarkdown.Parse(text).Descendants<HeadingBlock>().Select(heading => new Entry(
            new string(' ', 2 * (heading.Level - 1))
            + string.Concat(heading.Inline!.Descendants<LiteralInline>().Select(l => l.Content.ToString())),
            () => Jump(here with { Offset = heading.Span.Start })));
    }

    private void Save()
    {
        // A private session still keeps the choices, and writes no places.
        var kept = Private ? preferences with { Bookmarks = [], Pinned = null } : preferences;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(kept, NavigationJson.Default.NavigationPreferences));
    }

    private NavigationPreferences Load()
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

    public Blob View()
    {
        var entries = Entries();
        var find = new List<Blob>
        {
            new TextField(Query, value =>
            {
                Query = value;
                desk.Say("");
            }, UiText.Get(Locale, Mode))
            {
                Label = UiText.Get(Locale, Mode),
                Density = Density.Compact,
                Handle = Field,
                OnSubmit = _ => Entries().FirstOrDefault()?.Run(),
            },
        };
        find.AddRange(entries.Select(e => Kit.Line(Kit.Press(e.Label, e.Run))));
        if (Bookmarks.Count > 0)
        {
            find.Add(Kit.Strong(UiText.Get(Locale, "bookmarks")));
            find.AddRange(Bookmarks.Select(b => Kit.Line(Kit.Press(
                $"{Path_(b.Document)} · {UiText.Number(Locale, b.Offset)}", () => Jump(b)))));
        }

        var settings = new List<Blob>
        {
            Kit.Line(
                Kit.Press("Clear history", Forget),
                Kit.Press(Private ? "Keep history again" : "Private session", () => SetPrivate(!Private))),
            Kit.Line([.. UiText.Locales.Select(l => Kit.Press(l, () => SetLocale(l)))]),
        };
        settings.AddRange(Keymap.Commands.Select(c => Kit.Field(
            Keys[c].ToString(),
            value =>
            {
                if (Rebind(c, value) is { } problem)
                {
                    desk.Say(problem);
                }
            },
            UiText.Get(Locale, c))));
        return Kit.Scroll(
            Kit.Section(UiText.Get(Locale, Mode), null, find),
            Kit.Section(UiText.Get(Locale, "shortcut"), null, settings));
    }
}
