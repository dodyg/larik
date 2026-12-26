using Markdig.Syntax;
using Markdig.Extensions.TaskLists;
using System.Text;
using Larik.Markdown;
using Larik.Plugin.Abstractions;
using Larik.Publishing;

namespace Larik.Desktop;

/// <summary>A module that only adds to the host; each bundled one is off until it is turned on.</summary>
/// <param name="help">What it does and how to use it, in Markdown, for the help under its name.</param>
internal abstract class BundledModule(
    string id, string help, bool readsProject = false, ModuleScope scope = ModuleScope.Project, bool readsSource = false) : ILarikPlugin
{
    public PluginDescriptor Descriptor { get; } =
        new(id, new Version(1, 0), PluginApi.Current, PluginApi.Current, ReadsProject: readsProject)
        {
            Help = [new(NameOf(id), help)], Scope = scope, ReadsSource = readsSource,
        };

    public ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation)
    {
        Register(context);
        return ValueTask.CompletedTask;
    }

    public ValueTask DeactivateAsync() => ValueTask.CompletedTask;

    public static bool Knows(string id) => All.Any(module => module.Id == id);

    public static IReadOnlyList<(string Id, string Name)> All { get; } =
    [
        (ReadingTimeModule.Id, "Reading time"),
        (MermaidModule.Id, "Mermaid diagrams"),
        (GitHubMarkdownModule.Id, "GitHub Markdown"),
        (TableOfContentsModule.Id, "Table of contents"),
        (ChecklistViewModule.Id, "Checklist view"),
        (TextExchangeModule.Id, "Text exchange"),
        (HeadingSplitModule.Id, "Split by headings"),
        (CharactersModule.Id, "Characters"),
        (ScenePlanModule.Id, "Scene planning"),
        (TypewriterModule.Id, "Typewriter sounds"),
        (WritingDaysModule.Id, "Writing days"),
        (ReviewModule.Id, "Review suggestions"),
        (TablesModule.Id, "Live tables"),
        (ScriptsModule.Id, "Scripts"),
        (AssistantModule.Id, "Research assistant"),
        (DesksModule.Id, "Assignment desks"),
        (SitesModule.Id, "Websites"),
        (SyncModule.Id, "Synchronization"),
    ];

    /// <summary>What a module is for, in a sentence, to choose it by.</summary>
    public static string About(string id) => id switch
    {
        ReadingTimeModule.Id => "Shows how long the open document takes to read.",
        MermaidModule.Id => "Draws Mermaid code blocks as diagrams.",
        TableOfContentsModule.Id => "Lists the headings of a document, to the depth you choose.",
        GitHubMarkdownModule.Id => "Adds GitHub's task lists, tables and alerts to the editor and to reading.",
        ChecklistViewModule.Id => "Lists the tasks of the open document and how many are done.",
        TextExchangeModule.Id => "Exports the manuscript as plain text and imports text files by their headings.",
        HeadingSplitModule.Id => "Cuts one long document into chapters and scenes at its headings.",
        CharactersModule.Id => "Keeps a page for each character and shows which scenes name them.",
        ScenePlanModule.Id => "Adds planning fields to every scene of the manuscript.",
        TypewriterModule.Id => "Plays the sound of a typewriter while you write.",
        WritingDaysModule.Id => "Shows a calendar of the days you wrote, from all your projects.",
        ReviewModule.Id => "Adds suggestions and reviews to the Revise panel.",
        TablesModule.Id => "Shows lists of your manuscript as tables that keep themselves up to date.",
        ScriptsModule.Id => "Adds a page where you write and run small programs in JavaScript.",
        AssistantModule.Id => "Asks a language model about passages that you choose.",
        DesksModule.Id => "Shows assignments from an editorial desk and submits finished work to it.",
        SitesModule.Id => "Keeps documents as drafts on a website and takes in images from outside libraries.",
        SyncModule.Id => "Keeps this project the same as a copy on a server.",
        _ => "",
    };

    /// <summary>The bundled module that draws the fenced blocks of a language, or null.</summary>
    public static string? DrawerOf(string language) => language == "mermaid" ? MermaidModule.Id : null;

    /// <summary>The help of every bundled module, whether it is on or not.</summary>
    public static IReadOnlyList<(string ModuleId, HelpTopic Topic)> Topics => field ??=
        [.. All.SelectMany(module => Create(module.Id).Descriptor.Help.Select(topic => (module.Id, topic)))];

    public static ModuleScope ScopeOf(string id) => Create(id).Descriptor.Scope;

    public static string NameOf(string id) => All.FirstOrDefault(module => module.Id == id).Name ?? id;

    public static ILarikPlugin Create(string id) => id switch
    {
        ReadingTimeModule.Id => new ReadingTimeModule(),
        MermaidModule.Id => new MermaidModule(),
        GitHubMarkdownModule.Id => new GitHubMarkdownModule(),
        TableOfContentsModule.Id => new TableOfContentsModule(),
        ChecklistViewModule.Id => new ChecklistViewModule(),
        TextExchangeModule.Id => new TextExchangeModule(),
        HeadingSplitModule.Id => new HeadingSplitModule(),
        CharactersModule.Id => new CharactersModule(),
        ScenePlanModule.Id => new ScenePlanModule(),
        TypewriterModule.Id => new TypewriterModule(),
        WritingDaysModule.Id => new WritingDaysModule(),
        ReviewModule.Id => new ReviewModule(),
        TablesModule.Id => new TablesModule(),
        ScriptsModule.Id => new ScriptsModule(),
        AssistantModule.Id => new AssistantModule(),
        DesksModule.Id => new DesksModule(),
        SitesModule.Id => new SitesModule(),
        SyncModule.Id => new SyncModule(),
        _ => throw new ArgumentException($"There is no bundled module {id}."),
    };

    protected abstract void Register(IPluginContext context);
}

/// <summary>Reading time of the scene in front, from its word count alone.</summary>
internal sealed class ReadingTimeModule() : BundledModule(Id, Help, scope: ModuleScope.Device)
{
    public const string Id = "dev.larik.reading-time";

    private const string Help = """
        Adds a reading time to the line at the bottom of the window. It is for the document you have open and counts 230 words a minute, rounded up.

        It sees the number of words and not the text.
        """;

    protected override void Register(IPluginContext context) =>
        context.AddStatus(new(Id, words => words == 0 ? "0 min" : $"{(words + 229) / 230} min"));
}

/// <summary>Draws Mermaid blocks, here on the device.</summary>
internal sealed class MermaidModule() : BundledModule(Id, Help)
{
    public const string Id = "dev.larik.mermaid";

    private const string Help = """"
        Write a diagram in Mermaid, in a block like this:

        ~~~
        ```mermaid
        flowchart TD
          Plan --> Write --> Revise
        ```
        ~~~

        With the module on, the diagram takes the place of the code in the preview and on the Read page. It is also shown in the side panel under **Modules**, Diagrams, together with any mistake and its line, and a Word export has the picture. A Markdown export keeps the block.

        With the module off, the block is shown as code, and a Word export asks before it writes diagrams as code.
        """";

    protected override void Register(IPluginContext context) =>
        context.AddRenderer(new(Id, "mermaid", code =>
        {
            var drawn = DiagramRenderer.Draw(code);
            return new(drawn.Png, drawn.Width, drawn.Height, drawn.Error, drawn.Line);
        }));
}

/// <summary>Shows task list lines as boxes. The Markdown stays as it is written.</summary>
internal sealed class ChecklistViewModule() : BundledModule(Id, Help)
{
    public const string Id = "dev.larik.checklist-view";

    private const string Help = """
        Lists the tasks of the open document with how many are done, so that you do not have to look for them in the text.

        1. Write tasks as `- [ ] Buy rope`, and `- [x] Buy rope` once they are done.
        2. Press the checklist picture on the Modules tab of the side panel, and again to hide it.

        The list follows what you write. Your text stays as it is: tick a task by typing the `x` there yourself.
        """;

    protected override void Register(IPluginContext context) => context.AddView(new(
        Id, "Checklist", List, "M3 6 L5 8 L9 4 M12 6 H21 M3 13 L5 15 L9 11 M12 13 H21 M12 20 H21 M4 20 H7"));

    private static string List(string text)
    {
        // As the text is read: an example in a block of code is not a task.
        var tasks = LarikMarkdown.Parse(text).Descendants<TaskList>().ToList();
        if (tasks.Count == 0)
        {
            return "No tasks in this document. Write one as - [ ] Buy rope.";
        }

        var lines = tasks.Select(task =>
        {
            var from = task.Span.End + 1;
            var end = text.IndexOf('\n', from);
            var depth = 0;
            for (var at = task.Parent?.ParentBlock as Block; at is not null; at = at.Parent)
            {
                depth += at is ListItemBlock ? 1 : 0;
            }

            return new string(' ', 4 * Math.Max(0, depth - 1)) + (task.Checked ? "\u2611 " : "\u2610 ")
                + text[from..(end < 0 ? text.Length : end)].Trim();
        });
        return $"{tasks.Count(t => t.Checked)} of {tasks.Count} done\n\n{string.Join('\n', lines)}";
    }
}

/// <summary>The sample exporter and importer: plain text out, one document per level one heading in.</summary>
internal sealed class TextExchangeModule() : BundledModule(Id, Help)
{
    public const string Id = "dev.larik.text-exchange";

    private const string Help = """
        Adds two buttons to the side panel, under Modules, Text exchange.

        - **Export as Text** writes the manuscript to a `.txt` file. Private fields, notes and whatever is left out of the manuscript do not go along. Markdown marks stay in it.
        - **Import Text by heading** reads a `.txt` or `.md` file and makes a document of every line that starts with `# `. You see the titles before anything is added, and they go to the end of the Manuscript.
        """;

    protected override void Register(IPluginContext context)
    {
        context.AddExporter(new(Id, "Text", markdown => Encoding.UTF8.GetBytes(markdown)));
        context.AddImporter(new(Id, "Text by heading", bytes =>
            new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes)
                .Split("\n# ", StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.StartsWith("# ", StringComparison.Ordinal) ? part[2..] : part)
                .Select(part => part.Split('\n', 2))
                .Select(lines => new ImportedDocument(lines[0].Trim(), lines.Length > 1 ? lines[1] : ""))
                .ToList()));
    }
}

/// <summary>An import that has been read and not yet applied.</summary>
internal sealed record StagedImport(string ImporterId, IReadOnlyList<ImportedDocument> Documents, string? Problem);

internal static class ImportLimits
{
    public const int Bytes = 10 << 20;
    public const int Documents = 500;

    /// <summary>Imported text is untrusted, so it is checked as a whole before any of it is shown.</summary>
    public static string? Refusal(IReadOnlyList<ImportedDocument> documents) =>
        documents.Count is 0 or > Documents ? "The file holds no documents or too many."
        : documents.Any(d => string.IsNullOrWhiteSpace(d.Title) || d.Title.Length > 200 || d.Title.Any(char.IsControl))
            ? "A title is empty or not one short line."
        : documents.Any(d => d.Markdown.Contains('\0') || LarikMarkdown.Analyze(d.Markdown).Blocked)
            ? "A document has Markdown that cannot be read safely."
        : null;
}
