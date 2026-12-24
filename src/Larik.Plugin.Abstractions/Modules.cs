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

/// <summary>What <see cref="PluginEvent.Kind"/> can be. A document that keeps changing is told of once until it is heard.</summary>
public static class PluginEvents
{
    public const string DocumentOpened = "documentOpened";
    public const string DocumentSelected = "documentSelected";
    public const string DocumentChanged = "documentChanged";
    public const string DocumentSaved = "documentSaved";
}

/// <summary>A status value for the document in front. It is given its word count, not its text.</summary>
public sealed record StatusContribution(string Id, Func<int, string> Text);

/// <summary>Another way to look at a document. The source stays what is edited and saved.</summary>
public sealed record ViewContribution(string Id, string Title, Func<string, string> Render);

/// <summary>Turns an already compiled publication into another format. It sees nothing else.</summary>
public sealed record ExporterContribution(string Id, string Title, Func<string, byte[]> Export);

/// <summary>A document an importer proposes. Nothing changes until the writer accepts it.</summary>
public sealed record ImportedDocument(string Title, string Markdown);

public sealed record ImporterContribution(string Id, string Title, Func<byte[], IReadOnlyList<ImportedDocument>> Read);

/// <summary>A document or folder outside Trash. The three areas of the project are parents only.</summary>
public sealed record ProjectItem(Guid Id, Guid ParentId, int Position, bool IsFolder, string Title);

/// <summary>What a proposer is given: the document in front, its Markdown as saved, and where everything is.</summary>
public sealed record ProposalRequest(ProjectItem Document, string Markdown, IReadOnlyList<ProjectItem> Items);

/// <summary>One step of a proposal. Each sees what the ones before it did. New items bring their own IDs.</summary>
public abstract record ProposalStep;

/// <summary>A new, empty item at the end of a folder.</summary>
public sealed record AddItem(Guid Id, Guid ParentId, bool IsFolder, string Title) : ProposalStep;

/// <summary>Where a new document begins, as an offset in the text before it is cut.</summary>
public sealed record NewPart(int Offset, Guid Id, string Title);

/// <summary>Cuts a document at rising offsets. Comments and private fields go with their text.</summary>
public sealed record SplitDocument(Guid Id, IReadOnlyList<NewPart> Parts) : ProposalStep;

public sealed record ReplaceText(Guid Id, string Markdown) : ProposalStep;

public sealed record RenameItem(Guid Id, string Title) : ProposalStep;

public sealed record MoveItem(Guid Id, Guid ParentId, int Position) : ProposalStep;

public sealed record TrashItem(Guid Id) : ProposalStep;

/// <param name="Title">What it does, as the name of the undo step.</param>
/// <param name="Note">What the writer should know before accepting, or why nothing is proposed.</param>
public sealed record Proposal(string Title, IReadOnlyList<ProposalStep> Changes, string Note = "");

/// <summary>
/// Proposes changes to the project. The host shows what they come to, makes all of them or none when
/// the writer accepts, and undoes them as one step.
/// </summary>
public sealed record ProposerContribution(
    string Id, string Title, Func<ProposalRequest, Proposal> Propose, string? Shortcut = null);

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

    void AddProposer(ProposerContribution proposer);

    void Subscribe(Action<PluginEvent> listener);
}

public interface ILarikPlugin
{
    PluginDescriptor Descriptor { get; }

    ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation);

    ValueTask DeactivateAsync();
}
