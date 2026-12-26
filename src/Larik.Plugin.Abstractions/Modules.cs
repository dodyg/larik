namespace Larik.Plugin.Abstractions;

/// <summary>The extension API of this build. A module states the range it was made for.</summary>
public static class PluginApi
{
    public const int Current = 1;
}

/// <summary>How far the writer's choice to turn a module on reaches.</summary>
public enum ModuleScope
{
    /// <summary>The project it was made in, on this computer.</summary>
    Project,

    /// <summary>Every project on this computer. Such a module cannot read a whole project or keep data in one.</summary>
    Device,
}

/// <param name="Id">A reverse-domain name such as <c>dev.larik.reading-time</c>.</param>
/// <param name="Optional">Optional modules are left out in safe mode.</param>
/// <param name="ReadsProject">
/// Whether it reads the whole project, private metadata and notes included. Such a module cannot export.
/// </param>
public sealed record PluginDescriptor(
    string Id, Version Version, int MinApi, int MaxApi, bool Optional = true, bool ReadsProject = false)
{
    /// <summary>
    /// What the module adds to the help of the app. It stands here and is not registered, so that it
    /// can be read before the module is turned on and without running it.
    /// </summary>
    public IReadOnlyList<HelpTopic> Help { get; init; } = [];

    /// <summary>
    /// Whether it works on the whole text of a document, private lines included, as a button or a proposer
    /// does. A proposer is told the titles of all items too. Such a module cannot export either, and cannot
    /// be for every project. One that reads the project may do this without saying so here.
    /// </summary>
    public bool ReadsSource { get; init; }

    /// <summary>It stands here so that it can be said before the module is turned on.</summary>
    public ModuleScope Scope { get; init; } = ModuleScope.Project;
}

/// <summary>
/// A page of help. The host lists it, searches it and draws it. HTML stays text, nothing is fetched and
/// links are not followed.
/// </summary>
/// <param name="Title">One short line, different from the module's other titles.</param>
/// <param name="Markdown">At most <see cref="MostText"/> characters. The title is not repeated in it.</param>
public sealed record HelpTopic(string Title, string Markdown)
{
    public const int MostTitle = 80;
    public const int MostText = 50_000;
    public const int MostTopics = 20;
}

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

/// <summary>
/// Another way to look at a document. It is given the text without its private lines, and is not asked
/// when these cannot be told apart. The source stays what is edited and saved.
/// </summary>
/// <param name="Icon">The path of an SVG picture drawn with lines in a square of 24. Without one the host has its own.</param>
public sealed record ViewContribution(string Id, string Title, Func<string, string> Render, string Icon = "");

/// <summary>The picture of a fenced block, or why there is none.</summary>
/// <param name="Line">The line within the block that the error is on, when it is known.</param>
public sealed record BlockPicture(byte[]? Png, int Width, int Height, string? Error = null, int? Line = null);

/// <summary>
/// Draws the fenced code blocks of one language, such as <c>mermaid</c>. It is given the code alone.
/// The host shows the picture while writing, when reading and in a Word export; the text stays code.
/// </summary>
public sealed record RendererContribution(string Id, string Language, Func<string, BlockPicture> Draw);

/// <summary>One replacement in UTF-16 units and the selection that belongs after it.</summary>
public sealed record TextEdit(int Start, int Length, string Inserted, int SelectionStart, int SelectionLength);

/// <summary>
/// A button above the Markdown editor. It is given the text of the document and what is selected, and
/// answers with one change, which the host makes as an edit of the writer's own. Its module has to say
/// that it <see cref="PluginDescriptor.ReadsSource"/>.
/// </summary>
/// <param name="Icon">The path of an SVG picture drawn with lines in a square of 24.</param>
/// <param name="Menu">Tools of a module with the same name here share one button, which lists them.</param>
public sealed record ToolContribution(
    string Id, string Title, string Icon, Func<string, int, int, TextEdit> Apply, string Menu = "");

/// <summary>A quote that begins with <c>[!MARKER]</c> and is shown under a title.</summary>
public sealed record AlertKind(string Marker, string Title);

/// <summary>Markdown that the preview and the Read page draw only while the module is on.</summary>
public sealed record MarkdownContribution(string Id, IReadOnlyList<AlertKind> Alerts, bool AlignsTables);

/// <summary>Turns an already compiled publication into another format. It sees nothing else.</summary>
public sealed record ExporterContribution(string Id, string Title, Func<string, byte[]> Export);

/// <summary>A document an importer proposes. Nothing changes until the writer accepts it.</summary>
public sealed record ImportedDocument(string Title, string Markdown);

public sealed record ImporterContribution(string Id, string Title, Func<byte[], IReadOnlyList<ImportedDocument>> Read);

/// <summary>A document or folder outside Trash. The three areas of the project are parents only.</summary>
public sealed record ProjectItem(Guid Id, Guid ParentId, int Position, bool IsFolder, string Title);

/// <summary>
/// The project as last saved, without Trash. It never changes, so it can be read at any pace.
/// </summary>
/// <param name="Items">In binder order, each folder before what it holds.</param>
public sealed record ReadableProject(
    Guid ManuscriptId, Guid ResearchId, IReadOnlyList<ProjectItem> Items, Func<Guid, string> Markdown);

/// <summary>One line of a list in the side panel.</summary>
/// <param name="Opens">The document that choosing the row opens, or null for a heading or a remark.</param>
/// <param name="Start">With <paramref name="Length"/>, the text to select there, as offsets in its Markdown.</param>
/// <param name="Level">How far it is indented.</param>
public sealed record PanelRow(string Title, string Note = "", Guid? Opens = null, int Start = 0, int Length = 0, int Level = 0);

/// <summary>
/// A list in the side panel. It is given the document in front, if any, and is made again when that
/// changes, after a save and when the module asks with <see cref="IPluginContext.Refresh"/>.
/// </summary>
/// <param name="Actions">IDs of commands, proposers and makers shown as buttons above the rows.</param>
public sealed record PanelContribution(
    string Id, string Title, Func<Guid?, IReadOnlyList<PanelRow>> Rows, IReadOnlyList<string>? Actions = null);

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
/// the writer accepts, and undoes them as one step. Its module has to say that it
/// <see cref="PluginDescriptor.ReadsSource"/>.
/// </summary>
public sealed record ProposerContribution(
    string Id, string Title, Func<ProposalRequest, Proposal> Propose, string? Shortcut = null);

/// <summary>
/// Adds something new under a name the writer types, such as a character. It can only add items and
/// fill them, which the host checks, so there is no preview. The first new document is opened, and
/// all of it is undone as one step. A proposal without changes says why in its note.
/// </summary>
/// <param name="Label">What is asked for, such as "Name".</param>
public sealed record MakerContribution(
    string Id, string Title, string Label, Func<string, Proposal> Make, string? Shortcut = null);

/// <summary>How the values of a field are filled in and used.</summary>
public enum FieldKind
{
    /// <summary>One value, chosen or typed. The outline can show the scenes that have it.</summary>
    One,

    /// <summary>Several such values. None of them can hold a comma.</summary>
    Many,

    /// <summary>One typed value the outline can be ordered by, with its numbers taken as numbers.</summary>
    Order,
}

/// <summary>
/// A private field of scenes, kept at the top of their own text and never published. The host shows a
/// box for it, writes what the writer enters as any other edit, and filters or orders the outline by it.
/// </summary>
/// <param name="Key">Its name in the text, of letters, digits, hyphens and underscores.</param>
/// <param name="Hint">An example of what can be typed.</param>
/// <param name="Suggest">Values to choose from besides those already in use.</param>
public sealed record FieldContribution(
    string Key, string Title, FieldKind Kind = FieldKind.One, string Hint = "", Func<IReadOnlyList<string>>? Suggest = null);

/// <summary>
/// Something about a module that the writer can change. The host shows a control for it under the
/// module's switch and keeps the value on this device, for all projects. It is not part of a project.
/// </summary>
/// <param name="Key">Its name in the settings file, of letters, digits, hyphens and underscores.</param>
public abstract record SettingContribution(string Key, string Title);

public sealed record SettingOption(string Value, string Title);

public sealed record ChoiceSetting(string Key, string Title, IReadOnlyList<SettingOption> Options, string Default)
    : SettingContribution(Key, Title);

public sealed record SwitchSetting(string Key, string Title, bool Default) : SettingContribution(Key, Title);

public sealed record NumberSetting(string Key, string Title, double Default, double Least, double Most, double Step)
    : SettingContribution(Key, Title);

/// <summary>How the value of a setting is written, the same in every language.</summary>
public static class SettingValue
{
    public static string Of(bool on) => on ? "true" : "false";

    public static string Of(double number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static double Number(string value) => double.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// The settings of the module as they are now, or their defaults. After a change what the module shows
/// and sounds is made again, so it is enough to read them there.
/// </summary>
public interface IPluginSettings
{
    string Choice(string key);

    bool IsOn(string key);

    double Number(string key);
}

/// <summary>What kind of key was pressed in the text. Which letter it was is not told.</summary>
public enum TypingKey
{
    Letter,
    Space,
    Return,
    Delete,
}

/// <summary>
/// Sounds for typing. They are asked for ahead, several for each kind of key, and the host plays one of
/// them at each key press, so the module does not learn when or what the writer types.
/// </summary>
/// <param name="Make">Samples of one channel, <see cref="Rate"/> a second. No sounds means silence.</param>
public sealed record SoundContribution(string Id, Func<TypingKey, IReadOnlyList<short[]>> Make)
{
    public const int Rate = 44100;
}

/// <summary>A module's own values inside the project. They travel with it, its settings do not.</summary>
public sealed record ExtensionValue(string Scope, Guid OwnerId, string Key, int SchemaVersion, string Json);

public interface IPluginData
{
    ExtensionValue? Read(string scope, Guid ownerId, string key);

    void Write(ExtensionValue value);
}

/// <summary>
/// What a module works with. Everything it registers is called away from the window and within a time
/// limit. A module that keeps failing, or does not come back, is turned off.
/// </summary>
public interface IPluginContext
{
    /// <summary>Cancelled when the module is disabled or the project closes.</summary>
    CancellationToken Lifetime { get; }

    IPluginData Data { get; }

    IPluginSettings Settings { get; }

    /// <summary>The project as saved now. Only for a module that says it reads the project.</summary>
    ReadableProject ReadProject();

    /// <summary>Has what the module shows made again. Ignored while it is being made.</summary>
    void Refresh();

    void AddCommand(CommandContribution command);

    void AddStatus(StatusContribution status);

    void AddView(ViewContribution view);

    void AddPanel(PanelContribution panel);

    void AddExporter(ExporterContribution exporter);

    void AddImporter(ImporterContribution importer);

    void AddProposer(ProposerContribution proposer);

    void AddMaker(MakerContribution maker);

    void AddField(FieldContribution field);

    void AddSetting(SettingContribution setting);

    void AddSound(SoundContribution sound);

    void AddRenderer(RendererContribution renderer);

    void AddTool(ToolContribution tool);

    void AddMarkdown(MarkdownContribution markdown);

    void Subscribe(Action<PluginEvent> listener);
}

public interface ILarikPlugin
{
    PluginDescriptor Descriptor { get; }

    ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation);

    ValueTask DeactivateAsync();
}
