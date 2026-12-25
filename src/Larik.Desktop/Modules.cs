using System.Text;
using Larik.Markdown;
using Larik.Plugin.Abstractions;

namespace Larik.Desktop;

/// <summary>A module that only adds to the host; each bundled one is off until it is turned on.</summary>
internal abstract class BundledModule(string id, bool readsProject = false) : ILarikPlugin
{
    public PluginDescriptor Descriptor { get; } = new(id, new Version(1, 0), PluginApi.Current, PluginApi.Current, ReadsProject: readsProject);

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
        (ChecklistViewModule.Id, "Checklist view"),
        (TextExchangeModule.Id, "Text exchange"),
        (HeadingSplitModule.Id, "Split by headings"),
        (CharactersModule.Id, "Characters"),
        (ScenePlanModule.Id, "Scene planning"),
        (TypewriterModule.Id, "Typewriter sounds"),
        (ReviewModule.Id, "Review suggestions"),
        (TablesModule.Id, "Live tables"),
        (ScriptsModule.Id, "Scripts"),
        (AssistantModule.Id, "Research assistant"),
        (DesksModule.Id, "Assignment desks"),
        (SitesModule.Id, "Websites"),
        (SyncModule.Id, "Synchronization"),
    ];

    public static string NameOf(string id) => All.FirstOrDefault(module => module.Id == id).Name ?? id;

    public static ILarikPlugin Create(string id) => id switch
    {
        ReadingTimeModule.Id => new ReadingTimeModule(),
        ChecklistViewModule.Id => new ChecklistViewModule(),
        TextExchangeModule.Id => new TextExchangeModule(),
        HeadingSplitModule.Id => new HeadingSplitModule(),
        CharactersModule.Id => new CharactersModule(),
        ScenePlanModule.Id => new ScenePlanModule(),
        TypewriterModule.Id => new TypewriterModule(),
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
internal sealed class ReadingTimeModule() : BundledModule(Id)
{
    public const string Id = "dev.larik.reading-time";

    protected override void Register(IPluginContext context) =>
        context.AddStatus(new(Id, words => words == 0 ? "0 min" : $"{(words + 229) / 230} min"));
}

/// <summary>Shows task list lines as boxes. The Markdown stays as it is written.</summary>
internal sealed class ChecklistViewModule() : BundledModule(Id)
{
    public const string Id = "dev.larik.checklist-view";

    protected override void Register(IPluginContext context) =>
        context.AddView(new(Id, "Checklist", source => source
            .Replace("- [ ] ", "\u2610 ", StringComparison.Ordinal)
            .Replace("- [x] ", "\u2611 ", StringComparison.Ordinal)));
}

/// <summary>The sample exporter and importer: plain text out, one document per level one heading in.</summary>
internal sealed class TextExchangeModule() : BundledModule(Id)
{
    public const string Id = "dev.larik.text-exchange";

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
