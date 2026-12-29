using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Goo;
using Larik.Application;
using Larik.Assets;
using Larik.Contracts;
using Larik.Core;
using Larik.Editor;
using Larik.Markdown;
using Larik.Plugin.Abstractions;
using Larik.Plugin.Hosting;
using Larik.Publishing;
using Larik.Search;
using Larik.Reactive;
using Larik.Storage;

namespace Larik.Desktop;

public enum ProjectTemplate
{
    Blank,
    Novel,
    ResearchPaper,
}

/// <summary>What a workspace needs from the machine. Preferences stay on this device.</summary>
internal sealed record WorkspaceServices(
    IUiDispatcher Ui, TimeProvider Time, string PreferencesDirectory, Guid ActorId, Action<string>? Reached = null,
    bool SafeMode = false, ISoundPlayer? Sounds = null)
{
    /// <summary>What this build can reach outside the device.</summary>
    public Connections Connections { get; init; } = new();

    /// <summary>Hands a link the writer pressed to the browser or mail program.</summary>
    public Action<Uri> Browse { get; init; } = uri => _ = Goo.Application.OpenUriAsync(uri);

    /// <summary>Asks arXiv about one paper. Only a press by the writer calls it.</summary>
    public Func<string, Task<string>> Arxiv { get; init; } = Larik.RemoteContent.ArxivClient.FetchAsync;
}

internal sealed record Preferences(
    Guid CopyId, Guid ReplicaId, Guid? LastDocument, Dictionary<Guid, int> Carets, List<string>? Modules = null,
    string? Style = null);

[JsonSerializable(typeof(Preferences))]
internal sealed partial class PreferencesJson : JsonSerializerContext;

/// <summary>
/// One open project: its binder, two panes, typing buffers and saving. UI thread only.
/// </summary>
internal sealed partial class Workspace : IDisposable
{
    private readonly string directory;
    private readonly WorkspaceServices services;

    public Action<Uri> Browse => services.Browse;
    private readonly Project project;
    private readonly ProjectSession session;
    private readonly SaveCoordinator saves;
    private readonly BufferWorkspace buffers = new();
    private readonly EditorPane?[] panes = new EditorPane?[2];
    private readonly Guid?[] shown = new Guid?[2];
    private readonly HashSet<EditorBuffer> watched = [];
    private readonly Counts counts = new();
    /// <summary>Save generations outlive buffers, so a replaced buffer cannot fall behind what was saved.</summary>
    private readonly Dictionary<Guid, long> generations = [];
    private readonly Dictionary<Guid, (long Generation, EditorBuffer Buffer, long Version)> latest = [];
    private Preferences preferences;
    private bool closed;

    private Workspace(string directory, WorkspaceServices services, Project project)
    {
        (this.directory, this.services, this.project) = (directory, services, project);
        var (rejection, state) = ProjectSession.Replay(project, project.ProjectId, project.RootId);
        if (rejection != Rejection.None)
        {
            throw new InvalidDataException($"The project does not replay: {rejection}.");
        }

        session = new ProjectSession(project, state, ActorRole.Owner);
        preferences = LoadPreferences();
        var identity = new SaveIdentity(services.ActorId, preferences.ReplicaId, Guid.NewGuid, services.Time);
        saves = new SaveCoordinator(
            new SessionSaveSink(session, identity), new Timers(services.Time, services.Ui), services.Ui,
            Acknowledge);
        saves.Changed += _ => SaveStateChanged?.Invoke();
        buffers.Invalidated += (_, reason) => Notice?.Invoke(reason);
    }

    public event Action<string>? Notice;

    /// <summary>A save of the given generation of a document was committed.</summary>
    public event Action<Guid, long>? Saved;

    public IReadOnlyList<NodeSnapshot> Nodes => Engine.Snapshot(session.State).Nodes;

    public Guid? LastDocument => preferences.LastDocument;

    /// <param name="projectId">The identity to give the project, for one that was asked for elsewhere.</param>
    public static Workspace Create(
        string directory, ProjectTemplate template, string name, WorkspaceServices services, Guid? projectId = null)
    {
        var manuscript = Guid.NewGuid();
        var research = Guid.NewGuid();
        var command = new CreateProjectCommand(
            ContractVersion.Current, Guid.NewGuid(), projectId ?? Guid.NewGuid(), services.ActorId, services.ActorId,
            services.Time.GetUtcNow(), 0, name, manuscript, research, Guid.NewGuid());
        Project.Create(directory, command, ActorRole.Owner, services.Reached).Dispose();
        var workspace = Open(directory, services);
        switch (template)
        {
            case ProjectTemplate.Novel:
                var chapter = workspace.Add(manuscript, NodeKinds.Folder, "Chapter 1");
                workspace.Add(chapter, NodeKinds.Document, "Scene 1");
                break;
            case ProjectTemplate.ResearchPaper:
                foreach (var title in new[] { "Introduction", "Method", "Results", "Discussion" })
                {
                    workspace.Add(manuscript, NodeKinds.Document, title);
                }

                workspace.Add(research, NodeKinds.Document, "Notes");
                break;
        }

        return workspace;
    }

    /// <summary>Throws <see cref="ProjectLockedException"/> while another writer has the project.</summary>
    public static Workspace Open(string directory, WorkspaceServices services)
    {
        var project = Project.Open(directory, services.Reached);
        try
        {
            return new Workspace(directory, services, project);
        }
        catch
        {
            project.Dispose();
            throw;
        }
    }

    public string PreferencesDirectory => services.PreferencesDirectory;

    public Guid CreateDocument(string title) => Add(session.State.RootId, NodeKinds.Document, title);

    /// <summary>Shows a document in pane 0 or 1, saving what the pane leaves behind.</summary>
    public EditorPane Show(int pane, Guid documentId)
    {
        if (panes[pane] is { } current && shown[pane] is { } leaving)
        {
            if (leaving == documentId)
            {
                preferences = preferences with { LastDocument = documentId };
                return current;
            }

            preferences.Carets[leaving] = current.Controller.Selection.Active.Offset;
            buffers.Close(current);
            saves.Flush(leaving);
            buffers.TryEvict(Key(leaving));
        }

        var opened = buffers.OpenPane(Key(documentId), Engine.Source(session.State, documentId));
        Watch(documentId, opened.Buffer);
        var caret = new TextPosition(Math.Clamp(preferences.Carets.GetValueOrDefault(documentId), 0, opened.Buffer.Text.Length));
        opened.Controller.Selection = new TextSelection(caret, caret);
        if (!shown.Contains(documentId))
        {
            Tell(PluginEvents.DocumentOpened, documentId);
        }

        (panes[pane], shown[pane]) = (opened, documentId);
        preferences = preferences with { LastDocument = documentId };
        return opened;
    }

    private readonly Links links = new();
    private PluginHost? modules;

    /// <summary>The modules of this opening of the project. Their data stays in it when they are off.</summary>
    public PluginHost Modules => modules ??= StartHost();

    /// <summary>Whether the project was opened with every module off.</summary>
    public bool SafeMode => services.SafeMode;

    /// <summary>What modules show changed, or one was turned off.</summary>
    public event Action? ModulesChanged;

    /// <summary>What modules keep on this device, for all projects.</summary>
    private ModuleSettings Device => field ??= new(Path.Combine(services.PreferencesDirectory, "modules.json"));

    /// <summary>What modules keep in this project. For the UI thread.</summary>
    private ModuleStore Kept => field ??= new(project, session, services.ActorId, preferences.ReplicaId, services.Time);

    /// <summary>Lets modules, which run on threads of their own, write on the UI thread, where all changes are made.</summary>
    private sealed class FromModules(IUiDispatcher ui, ModuleStore kept) : IExtensionStore
    {
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

        public ExtensionValue? ReadExtension(string moduleId, string scope, Guid ownerId, string key) =>
            kept.ReadExtension(moduleId, scope, ownerId, key);

        public void WriteExtension(string moduleId, ExtensionValue value)
        {
            // Asked here, because the UI thread does not know who is asking.
            Origin.Demand("change project data");
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var taken = 0;
            ui.Post(() =>
            {
                if (Interlocked.Exchange(ref taken, 1) != 0)
                {
                    return;
                }

                try
                {
                    kept.WriteExtension(moduleId, value);
                    done.SetResult();
                }
                catch (Exception error)
                {
                    done.SetException(error);
                }
            });

            // Given up only while it has not begun, so that what is said is what happened.
            if (Task.WaitAny([done.Task], Limit) < 0 && Interlocked.Exchange(ref taken, 1) == 0)
            {
                throw new TimeoutException("The window is busy, so the value was not kept.");
            }

            done.Task.GetAwaiter().GetResult();
        }
    }

    private PluginHost StartHost()
    {
        var host = new PluginHost(
            new FromModules(services.Ui, Kept), services.SafeMode, read: Snapshot, settings: Device);
        host.Refreshed += () => services.Ui.Post(ShowModules);
        host.TurnedOff += id => services.Ui.Post(() =>
        {
            Notice?.Invoke($"{BundledModule.NameOf(id)} stopped working and was turned off. The Modules page says why.");
            ModulesChanged?.Invoke();
        });
        outputs = new(host, services.Ui, ShowModules);
        return host;
    }

    private void ShowModules()
    {
        PrepareSounds();
        ModulesChanged?.Invoke();
    }

    private ModuleOutputs? outputs;

    /// <summary>Everything outside Trash as last saved, in binder order.</summary>
    private static IReadOnlyList<ProjectItem> Items(ProjectState state)
    {
        var gone = new HashSet<Guid> { Engine.Trash(state) };
        var items = new List<ProjectItem>();
        foreach (var node in Engine.Snapshot(state).Nodes)
        {
            // A folder comes before what it holds.
            if (gone.Contains(node.ParentId))
            {
                gone.Add(node.NodeId);
            }
            else
            {
                items.Add(new(node.NodeId, node.ParentId, node.Position, node.Kind == NodeKinds.Folder, node.Title));
            }
        }

        return items;
    }

    /// <summary>For modules, on any thread: the state it reads is never changed, only replaced.</summary>
    private ReadableProject Snapshot()
    {
        var state = session.State;
        var items = Items(state);
        var documents = items.Where(item => !item.IsFolder).Select(item => item.Id).ToHashSet();
        return new(ManuscriptId, ResearchId, items, id => documents.Contains(id) ? Engine.Source(state, id) : "");
    }

    /// <summary>Why a module is off or what it did wrong since it was turned on, or null.</summary>
    public string? ModuleProblem(string moduleId)
    {
        var failures = Modules.Failures.Where(f => f.ModuleId == moduleId && f.Category != "safe-mode").ToList();
        if (failures.Count == 0)
        {
            return null;
        }

        var last = failures[^1];
        var what = last.Category switch
        {
            "time-limit" => "It took too long.",
            "activation" => $"It did not start: {last.Detail.TrimEnd('.')}.",
            "conflict" or "incompatible" or "descriptor" => last.Detail,
            _ => $"It failed {(last.Count == 1 ? "once" : $"{last.Count} times")}: {last.Detail}.",
        };
        return Modules.Active.Contains(moduleId) ? what : $"{what} It is off until you turn it on again.";
    }

    /// <summary>The key under which a choice for every project is kept. No setting of a module can have it.</summary>
    private const string OnKey = "@on";

    /// <summary>The choices for every project as this window last read or wrote them.</summary>
    private readonly ConcurrentDictionary<string, bool> seen = [];

    /// <summary>
    /// Turns a bundled module on, and remembers that for the next time, for this copy of the project or
    /// for every project as the module says. One that does not start is not tried again by itself.
    /// </summary>
    public async Task<bool> EnableModuleAsync(string moduleId)
    {
        if (SafeMode)
        {
            return false;
        }

        var on = await Modules.ActivateAsync(BundledModule.Create(moduleId));
        // One that does not start in this project is not thereby turned off for the others.
        if (on || BundledModule.ScopeOf(moduleId) == ModuleScope.Project)
        {
            Remember(moduleId, on);
        }

        PrepareSounds();
        return on;
    }

    public async Task DisableModuleAsync(string moduleId)
    {
        await Modules.DisableAsync(moduleId);
        // A module that is only a switch has nothing for the host to take back: the app stops its work on this.
        services.Ui.Post(ShowModules);
        if (BundledModule.Knows(moduleId))
        {
            Remember(moduleId, on: false);
        }
    }

    /// <summary>Turns on what was chosen for every project, and what was on when this copy was last used here.</summary>
    public async Task RestoreModulesAsync()
    {
        if (SafeMode)
        {
            return;
        }

        var ids = BundledModule.All.Select(module => module.Id).Where(Chosen).ToList();
        await Task.WhenAll(ids.Select(id => Modules.ActivateAsync(BundledModule.Create(id)))).ConfigureAwait(false);
        services.Ui.Post(ShowModules);
    }

    /// <summary>
    /// Whether a module may write something down now. A module that records asks before each write, and
    /// on false writes nothing and drops what it holds, since another window may have turned it off.
    /// </summary>
    public bool MayRecord(string moduleId)
    {
        if (SafeMode || !IsOn(moduleId))
        {
            return false;
        }

        if (BundledModule.ScopeOf(moduleId) == ModuleScope.Project)
        {
            return Chosen(moduleId);
        }

        // Read past what was seen, so that reconciling still finds the change and turns the module off here.
        if (Device.ReadNow(moduleId, OnKey) == "true")
        {
            return true;
        }

        _ = ReconcileModulesAsync();
        return false;
    }

    /// <summary>Takes up what another window chose for every project since this one looked.</summary>
    public async Task ReconcileModulesAsync()
    {
        if (SafeMode)
        {
            return;
        }

        var changed = false;
        foreach (var id in BundledModule.All.Select(module => module.Id)
            .Where(id => BundledModule.ScopeOf(id) == ModuleScope.Device))
        {
            var before = seen.GetValueOrDefault(id);
            var chosen = Chosen(id);
            // Only what changed elsewhere: a switch being turned here is on before it is written, and a
            // module that failed here stays off until the writer turns it on again.
            if (chosen == before || chosen == IsOn(id))
            {
                continue;
            }

            if (chosen)
            {
                await Modules.ActivateAsync(BundledModule.Create(id)).ConfigureAwait(false);
            }
            else
            {
                await Modules.DisableAsync(id).ConfigureAwait(false);
            }

            changed = true;
        }

        if (changed)
        {
            services.Ui.Post(ShowModules);
        }
    }

    private bool Chosen(string moduleId) => BundledModule.ScopeOf(moduleId) == ModuleScope.Device
        ? seen[moduleId] = Device.ReadNow(moduleId, OnKey) == "true"
        : preferences.Modules?.Contains(moduleId) == true;

    private void Remember(string moduleId, bool on)
    {
        if (BundledModule.ScopeOf(moduleId) == ModuleScope.Device)
        {
            Device.Write(moduleId, OnKey, SettingValue.Of(on));
            seen[moduleId] = on;
            return;
        }

        var rest = (preferences.Modules ?? []).Where(id => id != moduleId);
        preferences = preferences with { Modules = [.. on ? rest.Append(moduleId) : rest] };
        SavePreferences();
    }

    /// <summary>What the active modules say about a document, in ID order. New values follow with <see cref="ModulesChanged"/>.</summary>
    public IReadOnlyList<string> ModuleStatus(Guid documentId)
    {
        var words = counts.Of(documentId, Current(documentId)).Body;
        return [.. Modules.Statuses
            .Select(status => outputs!.Latest(status, documentId, words, () => status.Text(words), "unavailable"))
            .OfType<string>()];
    }

    /// <summary>
    /// The document as a view shows it, its Markdown when the view is off or fails, or null until it has
    /// come. The view gets the text without private lines, and nothing when these cannot be told apart.
    /// </summary>
    public string? ViewOf(Guid documentId, string viewId)
    {
        var source = Current(documentId);
        return Modules.Views.FirstOrDefault(v => v.Id == viewId) is { } view
            ? outputs!.Latest(view, documentId, source, () =>
            {
                var analysis = LarikMarkdown.Analyze(source);
                return analysis.Diagnostics.FirstOrDefault(d => d.Blocks) is { } unsafely
                    ? $"Not shown because of line {unsafely.Line}. {unsafely.Message}"
                    : view.Render(analysis.PublicSource);
            }, source)
            : source;
    }

    public const int PanelRows = 500;

    private static readonly IReadOnlyList<PanelRow> NoRows = [new("The module could not make this list.")];

    /// <summary>The rows of a module's list, or null until they have come. Older rows stay while newer ones are made.</summary>
    public IReadOnlyList<PanelRow>? RowsOf(PanelContribution panel, Guid? documentId) => outputs!.Latest(
        panel, "", (documentId, session.State.Version),
        () =>
        {
            // Looked at here, so that a list that is broken counts as the module's failure.
            var rows = panel.Rows(documentId).Take(PanelRows + 1).ToList();
            return rows.TrueForAll(row => row.Title is not null)
                ? rows.Count > PanelRows ? [.. rows.Take(PanelRows), new PanelRow("The rest is not shown.")] : rows
                : throw new InvalidDataException();
        },
        NoRows);

    /// <summary>
    /// Gives an exporter the compiled manuscript and nothing else: no excluded items, Research, Trash,
    /// private metadata or comments. Stops, without calling it, when the compiler cannot vouch for
    /// everything in the text.
    /// </summary>
    public async Task<(byte[]? Output, string? Problem)> ExportWithAsync(string exporterId, IReadOnlySet<Guid> excluded)
    {
        if (Modules.Exporters.FirstOrDefault(e => e.Id == exporterId) is not { } exporter)
        {
            return (null, "The exporter is not available. Its module may be turned off.");
        }

        if (!await saves.FlushAllAsync())
        {
            return (null, "Some changes are not saved, so the export would miss them.");
        }

        var compiled = Publisher.CompileMarkdown(Publication(excluded));
        if (compiled.Publication is not { } publication)
        {
            return (null, string.Join(" ", compiled.Diagnostics.Where(d => d.Blocks).Select(d => d.Message)));
        }

        if (Placements.Find(publication.Markdown).Any(p => p.AssetId is not null || p.Url.StartsWith(Placement.Scheme, StringComparison.OrdinalIgnoreCase)))
        {
            return (null, "The manuscript has images from the library, which an exporter cannot be given yet.");
        }

        var output = await Modules.RunAsync<byte[]?>(exporter, () => exporter.Export(publication.Markdown), null, file: true);
        return output is null ? (null, "The exporter failed.") : (output, null);
    }

    /// <summary>Reads a file with an importer. Nothing changes; drop the result to cancel.</summary>
    public async Task<StagedImport> StageImportAsync(string importerId, byte[] bytes)
    {
        if (Modules.Importers.FirstOrDefault(i => i.Id == importerId) is not { } importer)
        {
            return new(importerId, [], "The importer is not available. Its module may be turned off.");
        }

        var documents = bytes.Length > ImportLimits.Bytes
            ? null
            : await Modules.RunAsync<IReadOnlyList<ImportedDocument>?>(importer, () => importer.Read(bytes), null, file: true);
        var problem = documents is null ? "The file could not be read." : ImportLimits.Refusal(documents);
        return new(importerId, problem is null ? [.. documents!] : [], problem);
    }

    /// <summary>Adds all the staged documents or none, as one step of undo.</summary>
    public async Task<Rejection> ApplyImportAsync(StagedImport staged)
    {
        if (staged.Problem is not null || Modules.Importers.All(i => i.Id != staged.ImporterId))
        {
            return Rejection.NotConfirmed;
        }

        var changes = new List<ProjectChange>();
        foreach (var document in staged.Documents)
        {
            var id = Guid.NewGuid();
            changes.Add(new AddItemChange(id, ManuscriptId, NodeKinds.Document, document.Title));
            if (document.Markdown.Length > 0)
            {
                changes.Add(new ReplaceTextChange(id, document.Markdown));
            }
        }

        var title = staged.Documents.Count == 1 ? "Import 1 document" : $"Import {staged.Documents.Count} documents";
        return await ChangeTextAsync(() => session.Execute(Command(title, changes, confirmed: false)));
    }

    /// <summary>Freezes what an export would hold: order, headings and text as they are now.</summary>
    /// <param name="retitled">Folders whose title is left out and documents whose title is added.</param>
    public PublicationRequest Publication(IReadOnlySet<Guid> excluded, IReadOnlySet<Guid>? retitled = null)
    {
        var left = Nodes.Where(node => node.Details?.Excluded == true).Select(node => node.NodeId).Concat(excluded).ToHashSet();
        var sections = Compiling.Order(Nodes, session.State.RootId, left)
            .Select(item => new Section(
                item.NodeId,
                (item.Kind == NodeKinds.Folder) != (retitled?.Contains(item.NodeId) == true) ? item.Title : null,
                Math.Min(item.Level, 6),
                Engine.Source(session.State, item.NodeId),
                item.Title))
            .Where(section => section.Heading is not null || !string.IsNullOrWhiteSpace(section.Source))
            .ToList();
        var assets = Assets.ToDictionary(a => a.AssetId);
        return new(sections, ReadStyle(), References.Array(Sources.Select(s => References.Public(s.Csl))))
        {
            Images = id => assets.TryGetValue(id, out var asset) && project.ReadOriginal(asset.Digest) is { } bytes
                ? new PublicationImage(bytes, asset.Format)
                : null,
            Titles = Nodes.ToDictionary(n => n.NodeId, n => n.Title),
            Draw = (language, code) => Draws(language) ? Drawn(language, code) : null,
        };
    }

    /// <summary>The Markdown beyond the ordinary that the modules that are on have the reader draw.</summary>
    public Flavor Flavor => Flavor.Of(Modules.Markdown);

    /// <summary>Whether a module that is on draws the fenced blocks of a language.</summary>
    public bool Draws(string language) => Modules.Renderers.Any(renderer => renderer.Language == language);

    /// <summary>Has the module draw a block. Waits for it, so it is not for the window's thread.</summary>
    public DiagramDrawing Drawn(string language, string code)
    {
        var failed = new BlockPicture(null, 0, 0, "The module could not draw it.");
        var picture = Modules.Renderers.FirstOrDefault(renderer => renderer.Language == language) is { } renderer
            ? Modules.RunAsync(renderer, () => renderer.Draw(code), failed).GetAwaiter().GetResult()
            : failed;
        return new(picture.Png, picture.Width, picture.Height, picture.Error, picture.Line);
    }

    private Dictionary<Guid, string> Typed() => Nodes
        .Where(n => n.Kind == NodeKinds.Document)
        .ToDictionary(n => n.NodeId, n => Current(n.NodeId));

    public IReadOnlyList<LinkTarget> CompleteLink(string typed) => Links.Complete(session.State, typed);

    public IReadOnlyList<InternalLink> Backlinks(Guid target) => links.Backlinks(session.State, target, Typed());

    public IReadOnlyList<InternalLink> BrokenLinks() => [.. links.All(session.State, Typed()).Where(l => l.State != LinkState.Ok)];

    public IReadOnlyList<NamedRevision> Drafts(Guid documentId) => Engine.NamedRevisions(session.State, documentId);

    /// <summary>Keeps what is in the document now under a name, saving it first.</summary>
    public Task<Rejection> NameRevisionAsync(Guid documentId, string name) => ChangeTextAsync(() =>
        session.BetweenSaves(() => session.Execute(new NameRevisionCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, documentId, Guid.NewGuid(), name))));

    public Comparison Compare(Guid documentId, Guid draft) =>
        Comparison.Of(Current(documentId), Drafts(documentId).Single(d => d.SnapshotId == draft).Source);

    /// <summary>Brings back a draft exactly, with what modules kept for the document then, keeping the replaced text as a draft of its own.</summary>
    public Task<Rejection> RestoreDraftAsync(Guid documentId, Guid draft) => Drafts(documentId).FirstOrDefault(d => d.SnapshotId == draft) is { } found
        ? ReplaceKeepingAsync(documentId, _ => found.Source, "Before restoring " + found.Name, found.SnapshotId)
        : Task.FromResult(Rejection.UnknownRevision);

    /// <summary>Takes the chosen paragraphs of a comparison, refused when the text has changed since.</summary>
    public Task<Rejection> ApplyChangesAsync(Guid documentId, Comparison comparison, IReadOnlyCollection<int> chosen) =>
        ReplaceKeepingAsync(documentId, current => comparison.Apply(current, chosen), "Before applying changes");

    private Task<Rejection> ReplaceKeepingAsync(Guid documentId, Func<string, string?> next, string keepAs, Guid restored = default) => ChangeTextAsync(() =>
        session.BetweenSaves(() => next(Engine.Source(session.State, documentId)) is { } source
            ? session.Execute(new ReplaceKeepingCommand(
                ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
                services.Time.GetUtcNow(), session.State.Version, documentId, source, Guid.NewGuid(),
                Engine.Revision(session.State, documentId), Guid.NewGuid(), keepAs.Length > 200 ? keepAs[..200] : keepAs, restored))
            : Rejection.StaleRevision));

    /// <summary>What search looks through, with open buffers ahead of what is saved.</summary>
    public IReadOnlyList<SearchEntry> Searchable() => CaptureSearchable()();

    /// <summary>Takes the texts as they are now, on the UI thread. What it returns reads them, on any thread.</summary>
    public Func<IReadOnlyList<SearchEntry>> CaptureSearchable()
    {
        // Made here, on the UI thread, so that the workers share one.
        _ = SharedIndex;
        var (state, typed) = (session.State, Typed());
        return () => Corpus.Build(state, typed);
    }

    private string IndexDirectory => Path.Combine(CacheDirectory, "search");

    private Lazy<SearchIndex> SharedIndex => field ??= new(() => new(IndexDirectory), LazyThreadSafetyMode.PublicationOnly);

    /// <summary>The words of this project on this device. Throws when its folder cannot be used.</summary>
    public SearchIndex Index => SharedIndex.Value;

    /// <summary>Text that was deleted for good does not stay behind among the search words.</summary>
    private void EraseIndex()
    {
        var shared = SharedIndex;
        if (!Directory.Exists(IndexDirectory))
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                shared.Value.Erase();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The first search of each opening begins by deleting what is there.
            }
        });
    }

    /// <summary>Occurrences in one document, to review before replacing.</summary>
    public IReadOnlyList<Match> Occurrences(Guid documentId, string find, bool matchCase = false) =>
        Matching.Occurrences(Current(documentId), find, matchCase);

    /// <summary>
    /// Replaces one occurrence, or all of them when <paramref name="occurrence"/> is null, as one undo
    /// step in this document only. Returns how many were replaced.
    /// </summary>
    public int ReplaceText(Guid documentId, string find, string with, bool matchCase = false, int? occurrence = null)
    {
        var text = Current(documentId);
        var all = Matching.Occurrences(text, find, matchCase);
        var chosen = occurrence is { } one ? all.Skip(one).Take(one < 0 ? 0 : 1).ToList() : [.. all];
        if (chosen.Count == 0)
        {
            return 0;
        }

        var start = chosen[0].Start;
        var end = chosen[^1].Start + chosen[^1].Length;
        var replaced = new System.Text.StringBuilder();
        var at = start;
        foreach (var match in chosen)
        {
            replaced.Append(text, at, match.Start - at).Append(with);
            at = match.Start + match.Length;
        }

        Splice(documentId, start, end - start, replaced.ToString());
        return chosen.Count;
    }

    /// <summary>Where each image is used, counting what is typed and not yet saved.</summary>
    public UsageReport AssetUses() => Usage.Scan(project, session.State, Typed());

    /// <summary>The same places without reading any image file, for a view that is drawn often.</summary>
    public ILookup<Guid?, AssetUse> ImageUses() => Usage.Uses(session.State, Typed()).ToLookup(use => use.Placement.AssetId);

    /// <summary>Puts an image at an offset as a paragraph of its own, as one undoable edit.</summary>
    public bool InsertImage(Guid documentId, int offset, Guid assetId, string alt, string? caption = null)
    {
        var text = Current(documentId);
        if (offset < 0 || offset > text.Length)
        {
            return false;
        }

        var before = offset == 0 || text[..offset].EndsWith("\n\n", StringComparison.Ordinal) ? "" : text[offset - 1] == '\n' ? "\n" : "\n\n";
        var after = offset == text.Length ? "\n" : text[offset..].StartsWith("\n\n", StringComparison.Ordinal) ? "" : text[offset] == '\n' ? "\n" : "\n\n";
        Splice(documentId, offset, 0, before + Usage.Markdown(assetId, alt, caption) + after);
        return true;
    }

    /// <summary>Changes the description and caption of one use; the other uses stay as they are.</summary>
    public bool EditImage(Guid documentId, int occurrence, string alt, string? caption)
    {
        var placements = Placements.Find(Current(documentId));
        if (occurrence < 0 || occurrence >= placements.Count || placements[occurrence] is not { AssetId: { } asset } found)
        {
            return false;
        }

        Splice(documentId, found.Start, found.Length, Usage.Markdown(asset, alt, caption));
        return true;
    }

    /// <summary>The binder with details and word counts, from the text as it is being edited.</summary>
    public Outline Outline() => Desktop.Outline.Build(
        Nodes, session.State.RootId, Engine.Research(session.State), Current, counts);

    public Rejection SetDetails(Guid node, NodeDetails details) => session.BetweenSaves(() => session.Execute(new SetDetailsCommand(
        ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
        services.Time.GetUtcNow(), session.State.Version, node, details)));

    public Rejection Move(Guid node, Guid parent, int position, bool confirmed = false) => session.BetweenSaves(() => session.Execute(
        new MoveNodeCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, node, parent, position, confirmed)));

    /// <summary>Moves an item among its siblings, as the arrow buttons and keys do.</summary>
    public Rejection MoveBy(Guid node, int delta)
    {
        var item = Nodes.Single(n => n.NodeId == node);
        return Move(node, item.ParentId, item.Position + delta);
    }

    /// <summary>The private review threads. Nothing that publishes reads them.</summary>
    public IReadOnlyList<ReviewThread> Threads => Engine.Threads(session.State);

    public IReadOnlyList<ProjectAction> Undoable => Engine.Undoable(session.State);

    public IReadOnlyList<ProjectAction> Redoable => Engine.Redoable(session.State);

    /// <summary>Cuts a document in two. Typing undo ends for every document whose text changes.</summary>
    public Task<Rejection> SplitAsync(Guid documentId, int offset, string title) => ChangeTextAsync(() =>
        session.Execute(new SplitCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, documentId, offset, Guid.NewGuid(), title,
            Guid.NewGuid(), Guid.NewGuid(), Engine.Revision(session.State, documentId))));

    public MergePreview PreviewMerge(Guid first, Guid second) => Structuring.PreviewMerge(session.State, first, second);

    public Task<Rejection> MergeAsync(Guid first, Guid second, bool confirmedMetadata = false) => ChangeTextAsync(() =>
        session.Execute(new MergeCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, first, second, Guid.NewGuid(),
            Engine.Revision(session.State, first), Engine.Revision(session.State, second), confirmedMetadata)));

    public Task<Rejection> UndoAsync(Guid action, bool confirmed = false) => ChangeTextAsync(() =>
        session.Execute(new UndoCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, action, confirmed)));

    public Task<Rejection> RedoAsync(Guid action, bool confirmed = false) => ChangeTextAsync(() =>
        session.Execute(new RedoCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, action, confirmed)));

    /// <summary>
    /// Saves everything, makes the change and gives every document it rewrote a new buffer, which the
    /// caller shows again. Nothing changes while some text is not saved.
    /// </summary>
    private async Task<Rejection> ChangeTextAsync(Func<Rejection> change)
    {
        if (!await saves.FlushAllAsync())
        {
            return Rejection.StaleRevision;
        }

        // No await from here on, so no typing can slip in between the check and the change.
        return ChangeNow(change);
    }

    /// <summary>Makes a change at once, or refuses it while a buffer holds something that is not saved.</summary>
    private Rejection ChangeNow(Func<Rejection> change)
    {
        var opened = Nodes
            .Where(node => node.Kind == NodeKinds.Document && buffers.Find(Key(node.NodeId)) is not null)
            .Select(node => node.NodeId)
            .ToList();
        if (opened.Any(id => buffers.Find(Key(id))!.Text != Engine.Source(session.State, id)))
        {
            return Rejection.StaleRevision;
        }

        try
        {
            return change();
        }
        finally
        {
            // Also after a change that failed half way, or typing would go on in a text the project no longer has.
            foreach (var id in opened.Where(id => buffers.Find(Key(id))!.Text != Engine.Source(session.State, id)))
            {
                Rebind(id, Engine.Source(session.State, id));
            }
        }
    }

    private void Splice(Guid documentId, int start, int length, string inserted)
    {
        if (buffers.Find(Key(documentId)) is { } buffer)
        {
            buffer.Patch(start, length, inserted);
            saves.Flush(documentId);
        }
        else
        {
            var text = Current(documentId);
            Replace(documentId, string.Concat(text.AsSpan(0, start), inserted, text.AsSpan(start + length)));
        }
    }

    /// <summary>Takes in text from outside, which ends typing undo for the document.</summary>
    public void Replace(Guid documentId, string text)
    {
        if (Rebind(documentId, text) is { } buffer)
        {
            saves.Edited(documentId, Next(documentId), () => buffer.Text);
        }
        else
        {
            saves.Edited(documentId, Next(documentId), () => text);
        }

        saves.Flush(documentId);
    }

    /// <summary>The text of a document as it is being edited, saved or not.</summary>
    public string Current(Guid documentId) =>
        buffers.Find(Key(documentId))?.Text ?? Engine.Source(session.State, documentId);

    /// <summary>
    /// Applies a metadata patch to an opened document as one typing undo step, which saves it like
    /// any edit. False when the text has changed since the patch was made.
    /// </summary>
    public bool Patch(Guid documentId, MetadataPatch patch)
    {
        if (buffers.Find(Key(documentId)) is not { } buffer || patch.Apply(buffer.Text) is null)
        {
            return false;
        }

        buffer.Patch(patch.Start, patch.Length, patch.Inserted);
        saves.Flush(documentId);
        return true;
    }

    public SaveStatus Status(Guid documentId) => saves.Status(documentId);

    public string Stored(Guid documentId) => project.ReadSources().GetValueOrDefault(documentId, "");

    public Task<bool> FlushAsync() => saves.FlushAllAsync();

    /// <summary>
    /// Writes the manuscript as Markdown: folder titles as headings, document titles omitted. Research
    /// and Trash are never part of it.
    /// </summary>
    public async Task<ExportResult> ExportMarkdownAsync(
        string path, IReadOnlySet<Guid> excluded, bool confirmedReplace,
        IReadOnlySet<Guid>? retitled = null, PublicationRequest? frozen = null)
    {
        if (!await saves.FlushAllAsync())
        {
            return new(ExportOutcome.Failed, "Some changes are not saved, so the export would miss them.");
        }

        var request = (frozen ?? Publication(excluded, retitled)) with { AssetsFolder = MarkdownExport.AssetsFolderOf(path) };
        return await ApartAsync(() => Write(
            Publisher.CompileMarkdown(request), publication => MarkdownExport.Write(path, publication, confirmedReplace)));
    }

    private static ExportResult Write(PublishResult compiled, Func<Publication, ExportResult> write)
    {
        if (compiled.Publication is not { } publication)
        {
            return new(ExportOutcome.Failed, string.Join(" ", compiled.Diagnostics.Where(d => d.Blocks).Select(d => d.Message)));
        }

        var result = write(publication);
        var warnings = string.Join(" ", compiled.Diagnostics.Where(d => !d.Blocks).Select(d => d.Message).Take(5));
        return result.Outcome == ExportOutcome.Written && warnings.Length > 0 ? result with { Reason = warnings } : result;
    }

    /// <summary>The last slow thing done apart from the window on the files of this project.</summary>
    private Task working = Task.CompletedTask;

    /// <summary>
    /// Like <see cref="AwayAsync{T}(Func{T})"/>, for work that reads the open project. One at a time, and
    /// the project does not close under it.
    /// </summary>
    private async Task<T> ApartAsync<T>(Func<T> work)
    {
        await SettledAsync();
        var running = AwayAsync(work);
        working = running;
        return await running;
    }

    private async Task SettledAsync()
    {
        while (!working.IsCompleted)
        {
            try
            {
                await working;
            }
            catch (Exception)
            {
                // Whoever asked for it is told.
            }
        }
    }

    /// <summary>
    /// The first diagram that Word would get as code because its module is off, in words, or null.
    /// </summary>
    public string? UndrawnDiagram(PublicationRequest request)
    {
        foreach (var section in request.Sections)
        {
            var analysis = LarikMarkdown.Analyze(section.Source);
            if (Diagrams.Find(analysis.PublicSource, language => BundledModule.DrawerOf(language) is not null && !Draws(language)) is [var block, ..])
            {
                var line = section.Source.AsSpan(0, analysis.Map.ToSource(LineStart(analysis.PublicSource, block.Line))).Count('\n') + 1;
                return $"{section.Title}, line {line}, has a diagram, and the module "
                    + $"{BundledModule.NameOf(BundledModule.DrawerOf(block.Language)!)} that draws it is off.";
            }
        }

        return null;

        static int LineStart(string text, int line)
        {
            var at = 0;
            for (var i = 1; i < line; i++)
            {
                at = text.IndexOf('\n', at) + 1;
            }

            return at;
        }
    }

    /// <param name="diagramsAsCode">The writer said that diagrams may stay code. Without it they stop the export.</param>
    public async Task<ExportResult> ExportWordAsync(
        string path, IReadOnlySet<Guid> excluded, bool confirmedReplace,
        IReadOnlySet<Guid>? retitled = null, PublicationRequest? frozen = null, bool diagramsAsCode = false)
    {
        if (!await saves.FlushAllAsync())
        {
            return new(ExportOutcome.Failed, "Some changes are not saved, so the export would miss them.");
        }

        var request = frozen ?? Publication(excluded, retitled);
        if (!diagramsAsCode && UndrawnDiagram(request) is { } undrawn)
        {
            return new(ExportOutcome.Failed, undrawn);
        }

        return await ApartAsync(() => Write(
            Publisher.Publish(request), publication => WordExport.Write(path, publication.Docx, confirmedReplace)));
    }

    /// <summary>Puts a missing original back. Only the very same bytes are taken.</summary>
    public async Task<bool> RelinkImageAsync(Guid assetId, string path)
    {
        var asset = Assets.Single(a => a.AssetId == assetId);
        if (new FileInfo(path).Length != asset.Length)
        {
            return false;
        }

        var bytes = await File.ReadAllBytesAsync(path);
        if (StorageDigest(bytes) != asset.Digest)
        {
            return false;
        }

        project.RestoreOriginal(Guid.NewGuid(), bytes, asset.Format, asset.Digest);
        return true;
    }

    private static string StorageDigest(byte[] bytes) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));

    /// <summary>A manual backup of what is saved. Refuses while something cannot be saved.</summary>
    public async Task<string> BackupAsync(Backups backups)
    {
        if (!await saves.FlushAllAsync())
        {
            throw new IOException("Some changes are not saved, so a backup would miss them.");
        }

        // Two at a time would write over each other's note of how it went.
        if (!BackupRunning.IsCompleted)
        {
            var back = new TaskCompletionSource();
            _ = BackupRunning.ContinueWith(_ => services.Ui.Post(back.SetResult), TaskScheduler.Default);
            await back.Task;
        }

        try
        {
            var made = ApartAsync(() => backups.Manual(project));
            making = true;
            return await made;
        }
        finally
        {
            making = false;
            LastBackup = backups.Status(ProjectId);
        }
    }

    /// <summary>Writes every unsaved text into a folder, for when the project cannot take it.</summary>
    public void SaveCopy(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var (document, text) in saves.Unsaved())
        {
            using var stream = new FileStream(Path.Combine(folder, $"{document:N}.md"), FileMode.CreateNew);
            stream.Write(Encoding.UTF8.GetBytes(text));
        }
    }

    /// <summary>Lets a view hand over what is still in its boxes.</summary>
    public event Action? Closing;

    /// <summary>False, with everything still open, when something could not be saved.</summary>
    public async Task<bool> CloseAsync()
    {
        if (closed)
        {
            return true;
        }

        Closing?.Invoke();
        await SettledAsync();
        if (closed)
        {
            return true;
        }

        if (!await saves.FlushAllAsync())
        {
            Notice?.Invoke("Some changes are not saved. Retry, or save a copy before closing.");
            return false;
        }

        // The first view last, so that its place counts when both show the same document.
        for (var pane = panes.Length - 1; pane >= 0; pane--)
        {
            if (panes[pane] is { } open && shown[pane] is { } document)
            {
                preferences.Carets[document] = open.Controller.Selection.Active.Offset;
            }
        }

        SavePreferences();
        Dispose();
        return true;
    }

    /// <summary>Releases the project without saving. <see cref="CloseAsync"/> is the way to close.</summary>
    public void Dispose()
    {
        // While the module is still there to say that it may.
        if (!closed)
        {
            CloseWritingDays();
        }

        // Modules end before the project they read and write.
        modules?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(10));
        if (closed)
        {
            return;
        }

        closed = true;
        StopBackups();
        saves.Dispose();
        buffers.Dispose();
        project.Dispose();
    }

    private static string Key(Guid documentId) => documentId.ToString("N");

    /// <summary>Closes the panes of a document and gives it a buffer with this text, if it had one.</summary>
    private EditorBuffer? Rebind(Guid documentId, string text)
    {
        Tell(PluginEvents.DocumentChanged, documentId);
        for (var pane = 0; pane < panes.Length; pane++)
        {
            if (shown[pane] == documentId)
            {
                (panes[pane], shown[pane]) = (null, null);
            }
        }

        buffers.Replace(Key(documentId), text);
        if (buffers.Find(Key(documentId)) is not { } buffer)
        {
            return null;
        }

        Watch(documentId, buffer);
        latest.Remove(documentId);
        return buffer;
    }

    private Guid Add(Guid parent, string kind, string title)
    {
        var node = Guid.NewGuid();
        var rejection = session.BetweenSaves(() => session.Execute(new CreateNodeCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, node, parent, kind, title)));
        return rejection == Rejection.None ? node : throw new InvalidOperationException($"Not created: {rejection}.");
    }

    private void Watch(Guid documentId, EditorBuffer buffer)
    {
        if (watched.Add(buffer))
        {
            buffer.Measuring = () => IsOn(WritingDaysModule.Id);
            buffer.Typed += (before, after) => Wrote(documentId, before, after);
            buffer.Changed += () =>
            {
                var generation = Next(documentId);
                latest[documentId] = (generation, buffer, buffer.Version);
                saves.Edited(documentId, generation, () => buffer.Text);
                Tell(PluginEvents.DocumentChanged, documentId);
            };
        }
    }

    private long Next(Guid documentId) => generations[documentId] = generations.GetValueOrDefault(documentId) + 1;

    /// <summary>Marks the buffer clean only when the commit covered its newest edit.</summary>
    private void Acknowledge(Guid documentId, long generation)
    {
        if (latest.TryGetValue(documentId, out var newest) && newest.Generation <= generation)
        {
            newest.Buffer.Acknowledge(newest.Version);
        }

        Saved?.Invoke(documentId, generation);
        Tell(PluginEvents.DocumentSaved, documentId);
    }

    /// <summary>Keyed by where the project is, so a restored copy gets its own replica identity.</summary>
    private string PreferencesPath => PreferencesFor(directory, services);

    private static string PreferencesFor(string directory, WorkspaceServices services) => Path.Combine(
        services.PreferencesDirectory,
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(Path.GetFullPath(directory).ToUpperInvariant()))) + ".json");

    /// <summary>Gives a closed project's folder another name. What this device keeps about it goes along.</summary>
    public static void Move(string from, string to, WorkspaceServices services)
    {
        Directory.Move(from, to);
        var (before, after) = (PreferencesFor(from, services), PreferencesFor(to, services));
        if (before != after && File.Exists(before))
        {
            File.Move(before, after, overwrite: true);
        }
    }

    private Preferences LoadPreferences()
    {
        try
        {
            if (File.Exists(PreferencesPath))
            {
                var stored = JsonSerializer.Deserialize(File.ReadAllBytes(PreferencesPath), PreferencesJson.Default.Preferences)
                    ?? throw new JsonException();
                if (stored.CopyId == project.CopyId)
                {
                    return stored;
                }
            }
        }
        catch (JsonException)
        {
            // Preferences are only convenience. Damaged ones are replaced.
        }

        preferences = new Preferences(project.CopyId, Guid.NewGuid(), null, []);
        SavePreferences();
        return preferences;
    }

    private void SavePreferences()
    {
        Directory.CreateDirectory(services.PreferencesDirectory);
        var temporary = PreferencesPath + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(preferences, PreferencesJson.Default.Preferences));
        File.Move(temporary, PreferencesPath, overwrite: true);
    }
}
