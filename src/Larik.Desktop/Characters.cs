using Larik.Markdown;
using Larik.Plugin.Abstractions;

namespace Larik.Desktop;

/// <summary>
/// Characters are the documents in a folder named Characters, so writing, undo, drafts and backups work
/// on them as on any other. The module adds new ones and lists where in the manuscript each is named.
/// </summary>
internal sealed class CharactersModule() : BundledModule(Id, Help, readsProject: true)
{
    public const string Id = "dev.larik.characters";

    private const string Help = """
        Keeps a page for each character and shows which scenes name them.

        ## Add a character

        Press **New character…** in the side panel under Modules, Characters, and type a name. It is a document in a folder named Characters, with headings for role, appearance, background and notes. You can also put any document into that folder yourself.

        ## See where someone appears

        Modules, Characters lists every character with the scenes that name them. Choose a scene to go to the name in the text.

        ## Other names

        Names are found as whole words, the way they are written. If someone is also called something else, add those names to the `aliases` field of the character, in the Metadata panel, with commas between them.
        """;
    public const string New = Id + ".new";
    public const string Folder = "Characters";

    /// <summary>The private field of a character that holds its other names, with commas between them.</summary>
    public const string Aliases = "aliases";

    private const string Sheet = "## Role\n\n\n## Appearance\n\n\n## Background\n\n\n## Notes\n\n";

    protected override void Register(IPluginContext context)
    {
        context.AddMaker(new(New, "New character\u2026", "Name", name => Make(context.ReadProject(), name)));
        context.AddPanel(new(Id, "Characters", front => Rows(context.ReadProject(), front), [New]));
    }

    private static bool IsFolder(ProjectItem item) =>
        item.IsFolder && string.Equals(item.Title.Trim(), Folder, StringComparison.OrdinalIgnoreCase);

    /// <summary>The names of all characters, in binder order.</summary>
    public static IReadOnlyList<string> Everyone(ReadableProject project) => [.. Below(project, IsFolder).Select(item => item.Title.Trim())];

    /// <summary>The documents anywhere below what is chosen, in binder order.</summary>
    private static List<ProjectItem> Below(ReadableProject project, Func<ProjectItem, bool> top, Guid? root = null)
    {
        var inside = new HashSet<Guid>();
        if (root is { } id)
        {
            inside.Add(id);
        }

        var found = new List<ProjectItem>();
        foreach (var item in project.Items)
        {
            if (!inside.Contains(item.ParentId))
            {
                if (top(item))
                {
                    inside.Add(item.Id);
                }
            }
            else if (item.IsFolder)
            {
                inside.Add(item.Id);
            }
            else
            {
                found.Add(item);
            }
        }

        return found;
    }

    private static Proposal Make(ReadableProject project, string name)
    {
        if (Below(project, IsFolder).Any(item => string.Equals(item.Title, name, StringComparison.OrdinalIgnoreCase)))
        {
            return new("", [], "There is a character with that name already.");
        }

        var steps = new List<ProposalStep>();
        var folders = project.Items.Where(IsFolder).ToList();
        var folder = (folders.FirstOrDefault(item => item.ParentId == project.ResearchId) ?? folders.FirstOrDefault())?.Id;
        if (folder is null)
        {
            folder = Guid.NewGuid();
            steps.Add(new AddItem(folder.Value, project.ResearchId, IsFolder: true, Folder));
        }

        var character = Guid.NewGuid();
        steps.Add(new AddItem(character, folder.Value, IsFolder: false, name));
        steps.Add(new ReplaceText(character, ShortName(name) is { } alias && Metadata.Change(Sheet, 0, Aliases, [alias]).Patch is { } patch
            ? patch.Apply(Sheet)! : Sheet));
        return new($"New character {name}"[..Math.Min(name.Length + 14, ProposalLimits.Title)], steps);
    }

    private static readonly HashSet<string> Before = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "mr", "mrs", "ms", "miss", "mx", "dr", "sir", "lady", "lord", "madam", "captain", "professor",
        "aunt", "uncle", "king", "queen", "prince", "princess", "father", "mother", "sister", "brother", "old", "young",
    };

    /// <summary>
    /// What a text most likely calls someone with a longer name: Ada for Ada Lovelace, Darcy for
    /// Mr. Darcy. Only a suggestion, written where the writer sees it and can change it.
    /// </summary>
    public static string? ShortName(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var rest = words.SkipWhile(word => Before.Contains(word.TrimEnd('.'))).ToList();
        return words.Length < 2 || rest.Count == 0 || rest[0].Contains(',', StringComparison.Ordinal) ? null : rest[0];
    }

    private static List<string> Names(ReadableProject project, ProjectItem character)
    {
        var blocks = Metadata.Read(project.Markdown(character.Id));
        var others = blocks.Where(b => b.Scope == MetadataScope.Document).SelectMany(b => b.Fields)
            .Where(f => f.Key == Aliases).SelectMany(f => f.Values)
            .SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        return [.. others.Prepend(character.Title.Trim()).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>How often a character is named in a scene, and where first.</summary>
    private sealed record Named(ProjectItem Scene, int Start, int Length)
    {
        public int Count { get; set; } = 1;
    }

    private static string Times(int count) => count == 1 ? "once" : $"{count} times";

    private static string Scenes(int count) => count == 1 ? "1 scene" : $"{count} scenes";

    private static IReadOnlyList<PanelRow> Rows(ReadableProject project, Guid? front)
    {
        var characters = Below(project, IsFolder);
        if (characters.Count == 0)
        {
            return [new("No characters yet", "Documents in a folder named Characters are listed here, with the scenes that name them.")];
        }

        var names = characters.ToDictionary(c => c.Id, c => Names(project, c));
        var finder = new NameFinder(names.SelectMany(pair => pair.Value.Select(name => (name, pair.Key))));
        var found = characters.ToDictionary(c => c.Id, _ => new List<Named>());
        foreach (var scene in Below(project, _ => false, project.ManuscriptId).Where(item => !found.ContainsKey(item.Id)))
        {
            foreach (var (character, start, length) in finder.Find(project.Markdown(scene.Id)))
            {
                var places = found[character];
                if (places.Count > 0 && places[^1].Scene == scene)
                {
                    places[^1].Count++;
                }
                else
                {
                    places.Add(new(scene, start, length));
                }
            }
        }

        var rows = new List<PanelRow>();
        if (characters.FirstOrDefault(c => c.Id == front) is { } open)
        {
            var places = found[open.Id];
            rows.Add(new(
                places.Count == 0 ? $"{open.Title} is not named in the manuscript" : $"{open.Title} is in {Scenes(places.Count)}",
                $"Looked for: {string.Join(", ", names[open.Id])}. Add other names, with commas between them, to the {Aliases} field in Metadata."));
            rows.AddRange(places.Select(p => new PanelRow(p.Scene.Title, Times(p.Count), p.Scene.Id, p.Start, p.Length, 1)));
        }
        else
        {
            var here = characters.Select(c => (Character: c, Place: found[c.Id].Find(p => p.Scene.Id == front)))
                .Where(c => c.Place is not null).ToList();
            if (here.Count > 0)
            {
                rows.Add(new("In this scene"));
                rows.AddRange(here.Select(c => new PanelRow(c.Character.Title, Times(c.Place!.Count), c.Character.Id, Level: 1)));
            }
        }

        rows.Add(new("All characters"));
        rows.AddRange(characters.Select(c => new PanelRow(c.Title, Scenes(found[c.Id].Count), c.Id, Level: 1)));
        return rows;
    }
}

/// <summary>
/// Finds names as whole words, written as given. Where names overlap the longest counts, so that
/// Ada Byron is not also Ada.
/// </summary>
internal sealed class NameFinder
{
    private readonly Dictionary<char, (string Name, Guid[] Owners)[]> names;

    public NameFinder(IEnumerable<(string Name, Guid Owner)> names) => this.names = names
        .Where(n => n.Name.Length > 0)
        .GroupBy(n => n.Name, n => n.Owner, StringComparer.Ordinal)
        .Select(g => (Name: g.Key, Owners: g.Distinct().ToArray()))
        .GroupBy(n => n.Name[0])
        .ToDictionary(g => g.Key, g => g.OrderByDescending(n => n.Name.Length).ToArray());

    public IEnumerable<(Guid Owner, int Start, int Length)> Find(string text)
    {
        for (var at = 0; at < text.Length; at++)
        {
            if (!names.TryGetValue(text[at], out var possible))
            {
                continue;
            }

            foreach (var (name, owners) in possible)
            {
                if (string.CompareOrdinal(text, at, name, 0, name.Length) == 0 && Apart(text, at) && Apart(text, at + name.Length))
                {
                    foreach (var owner in owners)
                    {
                        yield return (owner, at, name.Length);
                    }

                    at += name.Length - 1;
                    break;
                }
            }
        }
    }

    /// <summary>Whether a word can begin or end here. Scripts without spaces between words have no such places.</summary>
    private static bool Apart(string text, int at) =>
        at == 0 || at == text.Length || !InWord(text[at - 1]) || !InWord(text[at]) || Unspaced(text[at - 1]) || Unspaced(text[at]);

    private static bool InWord(char c) => char.IsLetterOrDigit(c)
        || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark;

    /// <summary>Thai to Tibetan, Myanmar, Khmer, and Chinese and Japanese. Korean has spaces but adds particles to names.</summary>
    private static bool Unspaced(char c) => c is (>= '\u0E00' and <= '\u0FFF') or (>= '\u1000' and <= '\u109F')
        or (>= '\u1780' and <= '\u17FF') or (>= '\u2E80' and <= '\uD7FF') or (>= '\uF900' and <= '\uFAFF');
}
