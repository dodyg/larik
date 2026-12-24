namespace Larik.Plugin.Abstractions;

/// <summary>The extension API of this build. A module states the range it was made for.</summary>
public static class PluginApi
{
    public const int Current = 1;
}

/// <param name="Id">A reverse-domain name such as <c>dev.larik.reading-time</c>.</param>
/// <param name="Optional">Optional modules are left out in safe mode.</param>
public sealed record PluginDescriptor(string Id, Version Version, int MinApi, int MaxApi, bool Optional = true);

/// <summary>One action, the same from the palette, a menu or a shortcut.</summary>
/// <param name="Unavailable">Why the command cannot run now, or null when it can.</param>
public sealed record CommandContribution(
    string Id, string Title, Action Execute, string? Shortcut = null, Func<string?>? Unavailable = null);

/// <summary>Something that happened in the project. Modules observe it and cannot veto it.</summary>
public sealed record PluginEvent(string Kind, Guid? DocumentId = null);

/// <summary>A status value for the document in front. It is given its word count, not its text.</summary>
public sealed record StatusContribution(string Id, Func<int, string> Text);

/// <summary>Another way to look at a document. The source stays what is edited and saved.</summary>
public sealed record ViewContribution(string Id, string Title, Func<string, string> Render);

/// <summary>Turns an already compiled publication into another format. It sees nothing else.</summary>
public sealed record ExporterContribution(string Id, string Title, Func<string, byte[]> Export);

/// <summary>A document an importer proposes. Nothing changes until the writer accepts it.</summary>
public sealed record ImportedDocument(string Title, string Markdown);

public sealed record ImporterContribution(string Id, string Title, Func<byte[], IReadOnlyList<ImportedDocument>> Read);

/// <summary>A module's own values inside the project. They travel with it, its settings do not.</summary>
public sealed record ExtensionValue(string Scope, Guid OwnerId, string Key, int SchemaVersion, string Json);

public interface IPluginData
{
    ExtensionValue? Read(string scope, Guid ownerId, string key);

    void Write(ExtensionValue value);
}

public interface IPluginContext
{
    /// <summary>Cancelled when the module is disabled or the project closes.</summary>
    CancellationToken Lifetime { get; }

    IPluginData Data { get; }

    void AddCommand(CommandContribution command);

    void AddStatus(StatusContribution status);

    void AddView(ViewContribution view);

    void AddExporter(ExporterContribution exporter);

    void AddImporter(ImporterContribution importer);

    void Subscribe(Action<PluginEvent> listener);
}

public interface ILarikPlugin
{
    PluginDescriptor Descriptor { get; }

    ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation);

    ValueTask DeactivateAsync();
}
