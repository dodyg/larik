using System.Runtime.Versioning;
using System.Text.Json;
using Goo;
using Goo.Widgets;
using Larik.Contracts;
using Larik.Core;
using Larik.Editor;
using Larik.Plugin.Abstractions;
using Larik.Publishing;
using Larik.Reactive;
using Larik.Scripting;
using Larik.Scripting.Editor;
using Larik.Scripting.Hosting;

namespace Larik.Desktop;

/// <summary>Lets the page for scripts be shown and scripts be run. It adds nothing through the plugin host.</summary>
internal sealed class ScriptsModule() : BundledModule(Id, Help)
{
    public const string Id = "dev.larik.scripts";

    private const string Help = """
        Adds a **Scripts** page where you write and run small programs in JavaScript.

        1. Press **Add a file…** or **Add a package…**, or make a new script.
        2. Look at what it asks to use, such as the selected text or the whole manuscript.
        3. Press **Let it run in this project**.

        A script can only propose changes. You see them first, and nothing changes until you press **Make these changes**. One press of undo takes them back.

        Permission holds for one project and for the script exactly as it is. After any change to its code you have to allow it again. Scripts stay on this computer and are never part of a project.

        Everything a script can call is listed on the page itself, under **What scripts can call**.
        """;

    protected override void Register(IPluginContext context)
    {
    }
}

/// <summary>
/// The scripts the writer chose on this device. A project never brings one: only their paths are kept,
/// in the settings of this device, and each has to be allowed for every project and every change of it.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class ScriptShelf(ModuleSettings settings, Grants grants, ScriptHost host, ScriptWorkspace open, Guid projectId)
{
    private const string PathsKey = "paths";

    private readonly Dictionary<string, LoadedScript> loaded = [];
    private List<string>? paths;

    public Grants Grants => grants;

    public ScriptHost Host => host;

    public ScriptWorkspace Open => open;

    public IReadOnlyList<string> Paths
    {
        get
        {
            try
            {
                return paths ??= settings.Read(ScriptsModule.Id, PathsKey) is { } json
                    ? JsonSerializer.Deserialize(json, PreferencesJson.Default.ListString) ?? []
                    : [];
            }
            catch (JsonException)
            {
                return paths = [];
            }
        }
    }

    public void Add(string path) => Keep([.. Paths.Where(p => !p.Equals(path, StringComparison.OrdinalIgnoreCase)), path]);

    public void Remove(string path) => Keep([.. Paths.Where(p => p != path)]);

    private void Keep(List<string> next)
    {
        settings.Write(ScriptsModule.Id, PathsKey, JsonSerializer.Serialize(next, PreferencesJson.Default.ListString));
        paths = next;
    }

    public LoadedScript Script(string path) => loaded.TryGetValue(path, out var known) ? known : Reload(path);

    public LoadedScript Reload(string path) => loaded[path] =
        Directory.Exists(path) ? ScriptPackages.LoadPackage(path) : ScriptPackages.LoadFile(path);

    public bool Enabled(ScriptPackage package) => grants.Enabled(package, projectId);

    public ScriptAccess Allowed(ScriptPackage package) => grants.Of(package, projectId);

    public IEnumerable<(string Path, ScriptPackage Package)> Running() => Paths
        .Select(path => (path, Script(path).Package)).Where(s => s.Package is not null && Enabled(s.Package)).Select(s => (s.path, s.Package!));

    public void Raise(string kind, Guid documentId) => host.Raise(Running().Select(s => s.Package), kind, documentId);
}

internal sealed partial class Workspace
{
    /// <summary>The program scripts run in, apart from this one.</summary>
    private static string ScriptWorker =>
        new[] { Path.Combine("scripts", "Larik.Scripting.Worker.exe"), "Larik.Scripting.Worker.exe" }
            .Select(name => Path.Combine(AppContext.BaseDirectory, name)) is var places && places.FirstOrDefault(File.Exists) is { } found
            ? found
            : places.First();

    /// <summary>A handler finished, on the UI thread.</summary>
    public event Action? ScriptReported;

    [SupportedOSPlatform("windows")]
    public ScriptShelf Scripting => field ??= StartScripting();

    [SupportedOSPlatform("windows")]
    private ScriptShelf StartScripting()
    {
        var grants = new Grants(Path.Combine(services.PreferencesDirectory, "script-grants.txt"));
        var host = new ScriptHost(
            session, grants, new(services.ActorId, preferences.ReplicaId), ScriptWorker, services.Time, services.SafeMode);
        var open = new ScriptWorkspace(host, grants, ProjectId, running => AwayAsync(() => running));
        host.EventHandled += (package, result) => services.Ui.Post(() =>
        {
            open.Report(package, result);
            ScriptReported?.Invoke();
        });
        return new(Device, grants, host, open, ProjectId);
    }

    /// <summary>Makes what a script proposed, as one step, unless the project has moved on.</summary>
    [SupportedOSPlatform("windows")]
    public Task<Rejection> ApplyScriptAsync(ScriptProposal proposal) =>
        ChangeTextAsync(() => Scripting.Host.Apply(proposal, confirmed: true));

    /// <summary>The publication copy as a script rewrites it. The project itself stays as it is.</summary>
    [SupportedOSPlatform("windows")]
    public async Task<(Publication? Publication, string? Problem)> RewriteAsync(
        ScriptPackage package, string path, IReadOnlySet<Guid> excluded, IReadOnlySet<Guid> retitled)
    {
        if (!await saves.FlushAllAsync())
        {
            return (null, "Some changes are not saved, so the export would miss them.");
        }

        var compiled = Publisher.CompileMarkdown(
            Publication(excluded, retitled) with { AssetsFolder = MarkdownExport.AssetsFolderOf(path) });
        if (compiled.Publication is not { } publication)
        {
            return (null, string.Join(" ", compiled.Diagnostics.Where(d => d.Blocks).Select(d => d.Message)));
        }

        var (output, error) = await AwayAsync(() => Scripting.Host.Transform(package, publication.Markdown));
        return output is null ? (null, error) : (publication with { Markdown = output }, null);
    }
}

/// <summary>
/// The page for scripts: the code with its colors, what it may use, its commands, the console, what it
/// would change, and the help for what it can call.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class ScriptsView : IDisposable
{
    private const string Starter = """
        // @name New script
        // @version 1.0.0
        // @access selection
        // @command count "Count words" count
        function count() {
          ui.notify(String(editor.selection().split(/\s+/).filter(Boolean).length));
        }

        """;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(120);

    private readonly Desk desk;
    private readonly BufferWorkspace buffers = new();
    private readonly LatestWork<(EditorBuffer Buffer, long Version, string Code), (EditorBuffer Buffer, long Version, IReadOnlyList<StyleSpan> Spans)> colors;
    private readonly Dictionary<string, string> onDisk = [];
    private EditorPane? pane;
    private EditorTheme? colored;
    private bool disposed;

    public ScriptsView(Desk desk)
    {
        this.desk = desk;
        colors = new(
            (input, _) => (input.Buffer, input.Version, Spans(input.Code)),
            result =>
            {
                result.Buffer.ApplyStyles(result.Version, result.Spans, desk.Theme);
                desk.Say(desk.Message);
            },
            desk.Workspace.Ui, Pause, desk.Workspace.Time);
        desk.Owned.Add(this);
        desk.Actions.More = Entries;
        desk.Workspace.ScriptReported += Redraw;
        desk.Workspace.ModulesChanged += StopWhenOff;
    }

    /// <summary>Brings this page to the front. Set by the window.</summary>
    public Action Show { get; set; } = () => { };

    public string? Path { get; private set; }

    /// <summary>What to allow, chosen before the script is allowed to run at all.</summary>
    public ScriptAccess Chosen { get; set; }

    private ScriptShelf Shelf => desk.Workspace.Scripting;

    private ScriptWorkspace Script => Shelf.Open;

    public EditorPane? Pane => pane;

    private void Redraw() => desk.Say(desk.Message);

    private void StopWhenOff()
    {
        if (!desk.Workspace.IsOn(ScriptsModule.Id))
        {
            Script.Stop();
        }
    }

    private static IReadOnlyList<StyleSpan> Spans(string code) =>
    [
        .. ScriptWorkspace.HighlightCode(code).Select(h => new StyleSpan(h.Start, h.Length, h.Kind switch
        {
            TokenKind.Comment => StyleKind.Comment,
            TokenKind.Keyword => StyleKind.Keyword,
            TokenKind.Api => StyleKind.Api,
            _ => StyleKind.Literal,
        })),
    ];

    /// <summary>The commands of allowed scripts, for the command search.</summary>
    private IEnumerable<Entry> Entries() => desk.Workspace.IsOn(ScriptsModule.Id)
        ? Shelf.Running().SelectMany(s => s.Package.Manifest.Commands.Select(command => new Entry(
            command.Title, () =>
            {
                Show();
                Open(s.Path);
                _ = Kit.Run(desk, () => RunAsync(command.Id));
            }, s.Package.Manifest.Name, "", "Scripts")))
        : [];

    public async Task PickAsync()
    {
        if (await desk.Picker.OpenFileAsync("Add a script", "Scripts", "js") is { } path)
        {
            Add(path);
        }
    }

    public async Task PickFolderAsync()
    {
        if (await desk.Picker.FolderAsync("Add a script package") is { } path)
        {
            Add(path);
        }
    }

    public async Task CreateAsync()
    {
        if (await desk.Picker.SaveFileAsync("New script", "script.js") is not { } path)
        {
            return;
        }

        if (!path.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || File.Exists(path))
        {
            desk.Say("Choose a new file name that ends in .js.");
            return;
        }

        File.WriteAllText(path, Starter);
        Add(path);
    }

    public void Add(string path)
    {
        Shelf.Add(path);
        Shelf.Reload(path);
        Open(path);
        desk.Say("It is only listed. Look at what it asks for before you allow it.");
    }

    /// <summary>Takes a script off the list and its permission with it. The file stays.</summary>
    public void Remove(string path)
    {
        if (Shelf.Script(path).Package is { } package)
        {
            Shelf.Grants.Disable(package, desk.Workspace.ProjectId);
        }

        Shelf.Remove(path);
        if (Path == path)
        {
            Path = null;
            ClosePane();
        }

        desk.Say("Taken off the list. The file is where it was.");
    }

    public void Open(string path)
    {
        if (Path != path)
        {
            Script.Stop();
        }

        Script.Open(path);
        Shelf.Reload(path);
        (Path, Chosen) = (path, ScriptAccess.None);
        var known = buffers.Find(path);
        if (known is null || (!known.IsDirty && known.Text != Script.Code))
        {
            buffers.Replace(path, Script.Code);
            onDisk[path] = Script.Code;
        }

        ClosePane();
        pane = buffers.OpenPane(path, Script.Code);
        pane.Buffer.Changed += Typed;
        pane.OnCommand(_ => desk.Workspace.Ui.Post(Redraw));
        Typed();
        Redraw();
    }

    private void ClosePane()
    {
        if (pane is { } open)
        {
            open.Buffer.Changed -= Typed;
            buffers.Close(open);
            pane = null;
        }
    }

    private void Typed()
    {
        if (pane is { Buffer: var buffer })
        {
            colored = desk.Theme;
            colors.Submit((buffer, buffer.Version, buffer.Text));
        }
    }

    /// <summary>The file the code of a script is in: itself, or the entry of its package.</summary>
    private string? CodeFile(string path) => !Directory.Exists(path) ? path
        : Shelf.Script(path).Package is { } package ? System.IO.Path.Combine(path, package.FileName) : null;

    public void Save()
    {
        if (Path is not { } path || pane is not { Buffer: { IsDirty: true } buffer })
        {
            return;
        }

        if (CodeFile(path) is not { } file)
        {
            desk.Say("Not saved: the package cannot be read, so its code has no place.");
            return;
        }

        if (File.Exists(file) && File.ReadAllText(file) != onDisk.GetValueOrDefault(path))
        {
            desk.Ask(new(
                "Replace the changed file?", $"{file} was changed by something else since it was opened here.",
                () =>
                {
                    Write(path, file, buffer);
                    return Task.CompletedTask;
                },
                Destructive: true));
            return;
        }

        Write(path, file, buffer);
    }

    private void Write(string path, string file, EditorBuffer buffer)
    {
        var (text, version) = (buffer.Text, buffer.Version);
        File.WriteAllText(file + ".tmp", text);
        File.Move(file + ".tmp", file, overwrite: true);
        buffer.Acknowledge(version);
        onDisk[path] = text;
        Script.Open(path);
        Shelf.Reload(path);
        Chosen = ScriptAccess.None;
        desk.Say(Script.Package is { } package && !Shelf.Enabled(package)
            ? "Saved. It is not the script you allowed before, so allow it again before it runs."
            : "Saved.");
    }

    public void Allow()
    {
        if (Script.Package is { } package)
        {
            Shelf.Grants.Grant(package, desk.Workspace.ProjectId, Chosen);
            desk.Say($"{package.Manifest.Name} may run in this project.");
        }
    }

    public void TakeBack()
    {
        if (Script.Package is { } package)
        {
            Shelf.Grants.Disable(package, desk.Workspace.ProjectId);
            Script.Dismiss();
            desk.Say($"{package.Manifest.Name} may not run any more.");
        }
    }

    public void Set(ScriptAccess access, bool on)
    {
        if (Script.Package is not { } package)
        {
            return;
        }

        if (!Shelf.Enabled(package))
        {
            Chosen = on ? Chosen | access : Chosen & ~access;
        }
        else if (on)
        {
            Shelf.Grants.Grant(package, desk.Workspace.ProjectId, Shelf.Allowed(package) | access);
        }
        else
        {
            Shelf.Grants.Revoke(package, desk.Workspace.ProjectId, access);
        }

        desk.Say("");
    }

    public async Task RunAsync(string commandId)
    {
        if (pane?.Buffer.IsDirty == true)
        {
            desk.Say("Save the script first.");
            return;
        }

        if (!await desk.Workspace.FlushAsync())
        {
            desk.Say("Some changes are not saved, so the script would not see them.");
            return;
        }

        var (start, end) = desk.Pane?.Range ?? (0, 0);
        var running = Script.RunAsync(commandId, new(desk.Document, start, end - start));
        desk.Say("Running\u2026");
        await running;
        desk.Say(Script.Running ? desk.Message : Script.Proposal is null ? "The run ended." : "The script proposes changes. Nothing is changed yet.");
    }

    public void Stop()
    {
        Script.Stop();
        desk.Say("Stopping\u2026");
    }

    public async Task ApplyAsync()
    {
        if (Script.Proposal is not { } proposal)
        {
            return;
        }

        var rejection = await desk.Workspace.ApplyScriptAsync(proposal);
        if (rejection == Rejection.None)
        {
            Script.Dismiss();
        }

        desk.Report(rejection, $"Done: {proposal.Title}. The undo arrow at the top takes all of it back.");
    }

    public void Drop()
    {
        Script.Dismiss();
        desk.Say("Nothing changed.");
    }

    /// <summary>Puts the caret where a console line points.</summary>
    public void GoTo(int line)
    {
        if (pane is { } open)
        {
            var at = Math.Min(Script.Offset(line), open.Buffer.Text.Length);
            open.Controller.Selection = new(new Goo.TextPosition(at), new Goo.TextPosition(at));
            open.Handle.Focus();
            desk.Workspace.Ui.Post(() => open.CenterCaret(0.4));
            desk.Say("");
        }
    }

    /// <summary>What could be written at the caret.</summary>
    public IReadOnlyList<ApiEntry> Completions => pane is { } open
        ? ScriptWorkspace.Complete(open.Buffer.Text, Math.Min(open.Range.Start, open.Buffer.Text.Length))
        : [];

    public void Complete(ApiEntry entry)
    {
        if (pane is not { } open)
        {
            return;
        }

        var (start, end) = open.Range;
        var text = open.Buffer.Text;
        var from = start;
        while (from > 0 && (char.IsAsciiLetter(text[from - 1]) || text[from - 1] == '.'))
        {
            from--;
        }

        open.Buffer.Patch(from, end - from, entry.Name);
        var at = new Goo.TextPosition(from + entry.Name.Length);
        open.Controller.Selection = new(at, at);
        open.Handle.Focus();
    }

    public Task ExportAsync(ScriptPackage package) => Exporting.ToFileAsync(
        desk, "Export the rewritten manuscript", desk.Workspace.Name + ".md", ".md",
        async (path, replace) =>
        {
            var (publication, problem) = await desk.Workspace.RewriteAsync(package, path, desk.LeftOut, desk.Retitled);
            return publication is null ? new(ExportOutcome.Failed, problem) : MarkdownExport.Write(path, publication, replace);
        });

    public Blob View()
    {
        if (pane is not null && !ReferenceEquals(colored, desk.Theme))
        {
            Typed();
        }

        return new Row(Code(), Beside()) { FlexGrow = 1, MinHeight = 0 };
    }

    private Blob Code()
    {
        var bar = new List<Blob>();
        if (Shelf.Paths is { Count: > 0 } paths)
        {
            bar.Add(new Column(Kit.Choose(
                "Script", [("", "Choose a script"), .. paths.Select(p => (p, Shelf.Script(p).Package?.Manifest.Name ?? System.IO.Path.GetFileName(p)))],
                Path ?? "", path =>
                {
                    if (path.Length > 0)
                    {
                        Kit.Run(desk, () => Open(path));
                    }
                }))
            {
                Width = 240, FlexShrink = 0,
            });
        }

        bar.Add(Kit.Press(desk, "New\u2026", CreateAsync));
        bar.Add(Kit.Press(desk, "Add a file\u2026", PickAsync));
        bar.Add(Kit.Press(desk, "Add a package\u2026", PickFolderAsync));
        if (Path is { } open)
        {
            bar.Add(Kit.Press(desk, pane?.Buffer.IsDirty == true ? "Save the script" : "Saved", Save));
            bar.Add(Kit.Press(desk, "Take off the list", () => Remove(open), ButtonVariant.Ghost));
        }

        var top = (Row)Kit.Line([.. bar]);
        (top.Padding, top.AlignItems) = (new Edges(8, 14), AlignItems.End);
        Blob below = new Column(new EmptyState("No script is open", "Scripts stay on this computer. One runs only after you allow it for this project."))
        {
            FlexGrow = 1, JustifyContent = JustifyContent.Center,
        };
        if (pane is { } shown)
        {
            var view = shown.CreateView(desk.Theme, styled: true);
            (view.Handle, view.FontFamily, view.FontSize) = (shown.Handle, "IBM Plex Mono", Look.Size(14));
            (view.LineHeight, view.Padding) = (1.5, new Edges(16, 20));
            view.AccessibilityName = "Code of the script";
            below = new Row(view) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0, MinHeight = 0 };
        }

        return new Column(top, below) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0, MinHeight = 0 };
    }

    private Blob Beside()
    {
        var folds = desk.Folds;
        var sections = new List<Blob>();
        if (Path is not null)
        {
            if (Script.Proposal is { } proposal)
            {
                sections.Add(folds.Show("What would change", $"{proposal.Preview.Count}", true, () => Proposed(proposal)));
            }

            sections.Add(folds.Show("Permission", null, true, Permission));
            sections.Add(folds.Show("Run", null, true, Commands));
            sections.Add(folds.Show("Console", Script.Console.Count > 0 ? $"{Script.Console.Count}" : null, true, Console));
            sections.Add(folds.Show("Runs so far", null, false, History));
        }

        sections.Add(folds.Show("What scripts can call", null, false, Help));
        var column = Kit.Scroll(sections);
        return new Column(column)
        {
            Width = 380, FlexShrink = 0, MinHeight = 0, BackgroundColor = Look.Panel,
            BorderWidth = new Edges(0, 0, 0, 1), BorderColor = Look.Border,
        };
    }

    private static string Said(ScriptAccess access) => access switch
    {
        ScriptAccess.Selection => "The selected text",
        ScriptAccess.Document => "The document in front",
        ScriptAccess.Manuscript => "The whole manuscript",
        ScriptAccess.Assets => "The list of images",
        ScriptAccess.Edits => "Proposing changes",
        ScriptAccess.Events => "Running when documents are opened, chosen or saved",
        _ => "Rewriting the copy that is published",
    };

    private IEnumerable<Blob> Permission()
    {
        if (Script.Package is not { } package)
        {
            yield return Kit.Label($"It cannot be used: {Script.LoadError}");
            yield break;
        }

        var enabled = Shelf.Enabled(package);
        yield return Kit.Strong(package.Manifest.Name);
        yield return Kit.Muted($"Version {package.Manifest.Version}, {package.Manifest.Id}. The name is what its author wrote.");
        if (desk.Workspace.SafeMode)
        {
            yield return Kit.Label("Scripts are off in safe mode.");
        }

        foreach (var permission in Script.Permissions().Where(p => p.Requested))
        {
            yield return Kit.Toggle(
                Said(permission.Access), enabled ? permission.Granted : Chosen.HasFlag(permission.Access),
                on => Kit.Run(desk, () => Set(permission.Access, on)));
        }

        if (package.Manifest.Access == ScriptAccess.None)
        {
            yield return Kit.Muted("It asks for nothing.");
        }

        yield return Kit.Line(enabled
            ? Kit.Press(desk, "Do not let it run", TakeBack)
            : Kit.Press(desk, "Let it run in this project", Allow, ButtonVariant.Primary));
        yield return Kit.Muted("This holds for this project and for the script exactly as it is now.");
    }

    private IEnumerable<Blob> Commands()
    {
        if (Script.Package is not { } package)
        {
            yield break;
        }

        var enabled = Shelf.Enabled(package);
        foreach (var command in package.Manifest.Commands)
        {
            yield return enabled
                ? Kit.Line(Kit.Press(desk, command.Title, () => RunAsync(command.Id)))
                : Kit.Muted($"{command.Title} (not allowed yet)");
        }

        foreach (var handler in package.Manifest.Events)
        {
            yield return Kit.Muted($"{handler.Function} runs on {handler.Event}.");
        }

        if (package.Manifest.Transform is not null)
        {
            yield return Shelf.Allowed(package).HasFlag(ScriptAccess.Publishing)
                ? Kit.Line(Kit.Press(desk, "Export the manuscript through it\u2026", () => ExportAsync(package)))
                : Kit.Muted("It can rewrite the published copy once that is allowed.");
        }

        if (Script.Running)
        {
            yield return Kit.Line(Kit.Press(desk, "Stop", Stop, ButtonVariant.Primary));
        }
    }

    private IEnumerable<Blob> Console()
    {
        foreach (var table in Script.Tables)
        {
            yield return new Column([TablesView.Grid(table.Columns, heading: true), .. table.Rows.Take(200).Select(row => TablesView.Grid(row, heading: false))])
            {
                FlexShrink = 0, BorderWidth = 1, BorderColor = Look.Border, BorderRadius = 6,
            };
            if (table.Rows.Count > 200)
            {
                yield return Kit.Muted("The rest is not shown.");
            }
        }

        foreach (var line in Script.Console.Reverse().Take(100))
        {
            var here = line.File == Script.Package?.FileName;
            var note = (line.Line, here) switch
            {
                ({ } at, true) => $"Line {at}",
                ({ } at, false) => $"{line.File}, line {at}",
                (null, false) => line.File,
                _ => null,
            };
            yield return line.Line is { } row && here
                ? Kit.Pick(line.Text, note, () => GoTo(row))
                : new Column(
                [
                    new Text(line.Text) { Color = line.Error ? Look.Bad : Look.Body },
                    .. note is null ? Array.Empty<Blob>() : [Kit.Muted(note)],
                ])
                { Padding = new Edges(4, 8), FlexShrink = 0 };
        }

        yield return Script.Console.Count == 0 && Script.Tables.Count == 0
            ? Kit.Muted("What a run says is shown here, the newest first.")
            : Kit.Line(Kit.Press(desk, "Clear", () =>
            {
                Script.ClearConsole();
                desk.Say("");
            }, ButtonVariant.Ghost));
    }

    private IEnumerable<Blob> Proposed(ScriptProposal proposal)
    {
        var titles = desk.Workspace.Nodes.ToDictionary(n => n.NodeId, n => n.Title);
        foreach (var change in proposal.Preview.Take(100))
        {
            yield return Kit.Card(change.Kind == "rename"
                ? [Kit.Muted("New title"), Kit.Label($"{change.Before} \u2192 {change.After}")]
                : [Kit.Strong(titles.GetValueOrDefault(change.NodeId, "?")), .. Kit.Difference(change.Before, change.After)]);
        }

        if (proposal.Preview.Count > 100)
        {
            yield return Kit.Muted($"{proposal.Preview.Count - 100} more are not shown.");
        }

        yield return Kit.Line(
            Kit.Press(desk, "Make these changes", ApplyAsync, ButtonVariant.Primary),
            Kit.Press(desk, "Drop them", Drop, ButtonVariant.Ghost));
    }

    private IEnumerable<Blob> History()
    {
        foreach (var run in Script.History.Reverse().Take(50))
        {
            yield return Kit.Muted(
                $"{TimeZoneInfo.ConvertTime(run.At, desk.Workspace.Time.LocalTimeZone):HH:mm:ss}  {run.ScriptId}, {run.Function}: {run.Outcome}, {run.Duration.TotalMilliseconds:N0} ms");
        }

        if (Script.History.Count == 0)
        {
            yield return Kit.Muted("Nothing ran since the project was opened.");
        }
    }

    private IEnumerable<Blob> Help()
    {
        var matching = Completions;
        yield return Kit.Muted(matching.Count > 0 ? "Fits what is at the caret. Press one to write it." : "Press one to write it at the caret.");
        foreach (var entry in matching.Count > 0 ? matching : ScriptCatalog.Entries)
        {
            var needs = entry.Access == ScriptAccess.None ? "" : $" Needs: {entry.Access.ToString().ToLowerInvariant()}.";
            yield return Kit.Pick(entry.Name, $"{entry.Signature}\n{entry.Help}{needs}", () => Complete(entry));
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Script.Stop();
        desk.Workspace.ScriptReported -= Redraw;
        desk.Workspace.ModulesChanged -= StopWhenOff;
        colors.Dispose();
        ClosePane();
        foreach (var (path, text) in onDisk)
        {
            // What was typed is kept, unless something else changed the file meanwhile.
            if (buffers.Find(path) is { IsDirty: true } buffer && CodeFile(path) is { } file)
            {
                try
                {
                    var same = File.Exists(file) && File.ReadAllText(file) == text;
                    File.WriteAllText(same ? file : file + ".unsaved", buffer.Text);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        buffers.Dispose();
    }
}
