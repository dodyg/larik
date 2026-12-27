using Goo;
using Goo.Widgets;
using Larik.Application;
using Larik.Assets;
using Larik.Contracts;
using Larik.Core;
using Larik.Markdown;
using Larik.Plugin.Abstractions;
using Larik.Publishing;
using Larik.Search;

namespace Larik.Desktop;

internal sealed partial class Workspace
{
    public Application.IUiDispatcher Ui => services.Ui;

    public TimeProvider Time => services.Time;

    /// <summary>Thumbnails and the search index. Deleting it loses nothing.</summary>
    public string CacheDirectory => Path.Combine(services.PreferencesDirectory, "cache", session.State.ProjectId.ToString("N"));

    public IReadOnlyList<AssetRecord> Assets => Engine.Assets(session.State);

    public Task<ImportResult> AddImageAsync(byte[] bytes, string fileName) => Importer.ImportAsync(
        project, session, new AssetIdentity(services.ActorId, preferences.ReplicaId, Guid.NewGuid, services.Time),
        Guid.NewGuid(), bytes, fileName, around: session.BetweenSaves);

    public byte[]? Original(AssetRecord asset) => project.ReadOriginal(asset.Digest);

    /// <summary>
    /// Adds the part of an image as an image of its own, which keeps who made the original and under what
    /// license.
    /// </summary>
    public async Task<ImportResult> CropImageAsync(AssetRecord source, CropArea area)
    {
        if (Original(source) is not { } bytes || await Task.Run(() => Cropping.Cut(bytes, source.Format, area)) is not { } part)
        {
            return new(null, false, "The image could not be cropped.");
        }

        var taken = Assets.Select(a => a.Title).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var title = $"{source.Title} (cropped)";
        for (var n = 2; taken.Contains(title); n++)
        {
            title = $"{source.Title} (cropped {n})";
        }

        return await Importer.ImportAsync(
            project, session, new AssetIdentity(services.ActorId, preferences.ReplicaId, Guid.NewGuid, services.Time),
            Guid.NewGuid(), part, $"{title}.{source.Format}", source.FolderId, session.BetweenSaves,
            cut => cut with
            {
                Description = source.Description, Author = source.Author, Source = source.Source, License = source.License,
                Tags = [Cropping.Tag(source.AssetId, area)],
            });
    }

    public string? Thumbnail(AssetRecord asset, int longest = 256) => Importer.Preview(project, asset, Path.Combine(CacheDirectory, "previews"), longest);

    /// <summary>Deletes an image that nothing can need. The answer says why not.</summary>
    public async Task<string?> RemoveImageAsync(AssetRecord asset)
    {
        if (!await saves.FlushAllAsync())
        {
            return "Some changes are not saved, so its uses cannot be checked.";
        }

        var identity = new AssetIdentity(services.ActorId, preferences.ReplicaId, Guid.NewGuid, services.Time);
        string? problem = null;
        session.BetweenSaves(() =>
        {
            problem = Usage.Remove(project, session, identity, Guid.NewGuid(), asset, Typed());
            return Rejection.None;
        });
        return problem;
    }
}

/// <summary>
/// The image library, where each image is used, search and replace, links and the optional modules.
/// Only bytes the writer hands over are taken; nothing is fetched.
/// </summary>
internal sealed class LibraryView(Desk desk) : IDisposable
{
    private static readonly string[] ImageTypes = ["image/png", "image/jpeg", "image/webp", "image/svg+xml"];

    private readonly Dictionary<(string, int), ImageSource?> thumbnails = [];
    private Finding? finding;
    private ImportView? imports;
    private ReferenceView? references;
    private DiagramPreview? diagrams;
    private DiagramPreview? illustrations;
    private PreviewView? publication;
    private EditableView? editable;
    private SpellView? spelling;
    private HealthView? health;

    public HealthView Health => health ??= new HealthView(desk);

    public SpellView Spelling => spelling ??= new SpellView(desk, WindowsSpelling.For);

    public EditableView Editable => editable ??= new EditableView(desk);

    public PreviewView Publication => publication ??= new PreviewView(desk);

    private DiagramDrawing Draw(DiagramBlock block) => Workspace.Drawn(block.Language, block.Code);

    public DiagramPreview Preview => diagrams ??= new DiagramPreview(
        Path.Combine(Workspace.CacheDirectory, "diagrams"), Workspace.Ui, Workspace.Time, () => desk.Say(desk.Message), Draw);

    public ReferenceView References => references ??= new ReferenceView(desk);

    public ImportView Imports => imports ??= new ImportView(desk);

    public string Alt { get; set; } = "";

    public string Caption { get; set; } = "";

    public string Query { get; set; } = "";

    public SearchScope Scope { get; set; } = SearchScope.Project;

    public string Find { get; set; } = "";

    public string With { get; set; } = "";

    /// <summary>Whether words are looked for in the open document rather than across the project.</summary>
    public bool InDocument { get; set; } = true;

    /// <summary>The image or the use in the text that is being described.</summary>
    public (Guid Asset, int? Occurrence)? Describing { get; private set; }

    private Workspace Workspace => desk.Workspace;

    public IReadOnlyList<SearchHit> Results => finding?.Results ?? [];

    public async Task PickAsync()
    {
        if (await desk.Picker.OpenFileAsync("Add an image", "Images", "png;jpg;jpeg;webp;svg") is { } path)
        {
            await AddFilesAsync([path]);
        }
    }

    public async Task AddFilesAsync(IReadOnlyList<string> paths)
    {
        var said = new List<string>();
        foreach (var path in paths)
        {
            // The size is checked before anything is read into memory.
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > Importer.MaximumBytes)
            {
                said.Add($"{file.Name}: missing or larger than 20 MB.");
                continue;
            }

            said.Add(await AddAsync(await File.ReadAllBytesAsync(path), file.Name));
        }

        desk.Report(Rejection.None, string.Join(" ", said));
    }

    /// <summary>Adds an image from a file and places it at the cursor, described by its title.</summary>
    public async Task PlaceFromFileAsync()
    {
        if (await desk.Picker.OpenFileAsync("Place an image", "Images", "png;jpg;jpeg;webp;svg") is not { } path)
        {
            return;
        }

        var file = new FileInfo(path);
        if (!file.Exists || file.Length > Importer.MaximumBytes)
        {
            desk.Say($"{file.Name}: missing or larger than 20 MB.");
            return;
        }

        var result = await Workspace.AddImageAsync(await File.ReadAllBytesAsync(path), file.Name);
        if (result.Asset is not { } asset)
        {
            desk.Say($"{file.Name}: {result.Problem}");
            return;
        }

        (Alt, Caption) = ("", "");
        Insert(asset);
    }

    private async Task<string> AddAsync(byte[] bytes, string name)
    {
        var result = await Workspace.AddImageAsync(bytes, name);
        return result.Asset is not { } asset ? $"{name}: {result.Problem}"
            : result.Duplicate ? $"{name} is in the library already."
            : $"Added {asset.Title}.";
    }

    /// <summary>What was dropped or pasted: local image files, or a copied image.</summary>
    public async Task TakeAsync(TransferData? data)
    {
        var files = data?.Uris.Where(uri => uri.IsAbsoluteUri && uri.IsFile).Select(uri => uri.LocalPath).ToList() ?? [];
        if (files.Count > 0)
        {
            await AddFilesAsync(files);
            return;
        }

        // A representation is a value, so a missing one has to be told apart from an empty one.
        if (data?.Representations.Where(r => ImageTypes.Contains(r.ContentType)).ToList() is [var image, ..])
        {
            var suffix = image.ContentType switch
            {
                "image/jpeg" => "jpg",
                "image/webp" => "webp",
                "image/svg+xml" => "svg",
                _ => "png",
            };
            var said = await AddAsync(image.Bytes.ToArray(), "pasted." + suffix);
            desk.Report(Rejection.None, said);
            return;
        }

        desk.Say("Only image files and copied images are taken. Nothing is fetched.");
    }

    public void Insert(AssetRecord asset)
    {
        if (desk.Document is not { } document)
        {
            desk.Say("Open a document first.");
            return;
        }

        var alt = Alt.Trim().Length > 0 ? Alt.Trim() : asset.Title;
        var done = Workspace.InsertImage(
            document, desk.Pane!.Controller.Selection.Active.Offset, asset.AssetId, alt,
            Caption.Trim().Length > 0 ? Caption.Trim() : null);
        desk.Report(Rejection.None, done ? $"Placed {asset.Title}." : "Not placed.");
    }

    /// <summary>The library images placed in the open document, in order, with their place among all images.</summary>
    public IReadOnlyList<(int Occurrence, Placement Placement)> Placed =>
        desk.Document is { } open
            ? [.. Placements.Find(Workspace.Current(open)).Select((p, i) => (i, p)).Where(p => p.p.AssetId is not null)]
            : [];

    /// <summary>Changes this one use to the description and caption in the boxes.</summary>
    public void EditPlacement(int occurrence)
    {
        if (desk.Document is not { } document || Alt.Trim().Length == 0)
        {
            desk.Say("Type a description first.");
            return;
        }

        var done = Workspace.EditImage(document, occurrence, Alt.Trim(), Caption.Trim().Length > 0 ? Caption.Trim() : null);
        desk.Report(Rejection.None, done ? "Changed this use." : "Not changed.");
    }

    /// <summary>Each image with the titles of the documents and drafts that use it.</summary>
    public IReadOnlyList<(AssetRecord Asset, IReadOnlyList<string> Uses)> Usages()
    {
        if (Workspace.Assets is not { Count: > 0 } assets)
        {
            return [];
        }

        var titles = Workspace.Nodes.ToDictionary(n => n.NodeId, n => n.Title);
        var uses = Workspace.ImageUses();
        return
        [
            .. assets.Select(asset => (asset, (IReadOnlyList<string>)
                [.. uses[asset.AssetId].Select(u => u.DocumentId).Distinct().Select(id => titles.GetValueOrDefault(id, "?"))])),
        ];
    }

    public void Search()
    {
        if (finding is null)
        {
            finding = new Finding(() => Workspace.Index, Workspace.CaptureSearchable, Workspace.Ui, Workspace.Time, () => desk.Say(desk.Message));
        }

        finding.Query(Query, Scope);
    }

    /// <summary>Looks for the same words in the document or the project.</summary>
    public void Seek(string words)
    {
        (Find, Query) = (words, words);
        desk.Pane?.Unmark();
        if (!InDocument)
        {
            Search();
        }
    }

    public IReadOnlyList<Match> Matches =>
        desk.Document is { } open && Find.Length > 0 ? Workspace.Occurrences(open, Find) : [];

    /// <summary>Selects the match after the cursor, or the first one again.</summary>
    public void Next()
    {
        var at = desk.Pane?.Controller.Selection is { } now ? Math.Max(now.Anchor.Offset, now.Active.Offset) : 0;
        if (InDocument && (Matches.FirstOrDefault(m => m.Start >= at) ?? Matches.FirstOrDefault()) is { } match)
        {
            Point(match.Start, match.Length, keepFocus: true);
        }
    }

    /// <summary>The line around a place, cut to what a row can show.</summary>
    public static string Line(string text, int at)
    {
        var from = at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;
        var end = text.IndexOf('\n', at);
        var start = Math.Max(from, at - 40);
        var line = text[start..Math.Min(end < 0 ? text.Length : end, start + 120)].Trim();
        return start > from ? "\u2026" + line : line;
    }

    /// <summary>What was found for the words in the box, and what to put in their place.</summary>
    public IEnumerable<Blob> Words()
    {
        const string Here = "This document";
        yield return new Column(new ToggleGroup(
            [new ToggleOption(Here, Here, null!, false), .. Enum.GetNames<SearchScope>().Select(n => new ToggleOption(n, n, null!, false))],
            InDocument ? Here : Scope.ToString(),
            id =>
            {
                (InDocument, Scope) = id == Here ? (true, Scope) : (false, Enum.Parse<SearchScope>(id));
                Seek(Find);
                desk.Say("");
            })
        {
            Variant = ToggleGroupVariant.Chips,
            Density = Density.Compact,
            AccessibilityName = "Where to look",
            Style = new Style { FlexWrap = FlexWrap.Wrap },
        })
        {
            Padding = new Edges(0, 6, 8, 6), FlexShrink = 0,
        };
        if (Find.Length == 0)
        {
            yield break;
        }

        if (!InDocument)
        {
            if (Results.Count == 0 && finding is { } search)
            {
                yield return new Column(Kit.Muted(search.Problem is { } problem ? $"The search did not work: {problem}"
                    : search.Searching ? "Searching\u2026" : "Nothing matches.")) { Padding = new Edges(2, 8), FlexShrink = 0 };
                yield break;
            }

            yield return Kit.List(Results.Take(50).Select(hit => Kit.Pick(hit.Path, $"{hit.Field}: {hit.Excerpt}", () => Open(hit))));
            yield break;
        }

        var matches = Matches;
        if (matches.Count > 0)
        {
            yield return new Column(
                Kit.Field(With, text => With = text, "Replace with"),
                Kit.Line(
                    Kit.Press(desk, "Replace next", () => Replace(all: false)),
                    Kit.Press(desk, "Replace all", () => Replace(all: true))))
            {
                Gap = 8, Padding = new Edges(0, 6, 10, 6), FlexShrink = 0,
            };
        }

        yield return new Column(Kit.Muted(matches.Count switch
        {
            0 => "Nothing matches.",
            1 => "1 place",
            > 50 => $"{matches.Count} places, the first 50 shown",
            _ => $"{matches.Count} places",
        }))
        {
            Padding = new Edges(2, 8), FlexShrink = 0,
        };
        var text = Workspace.Current(desk.Document!.Value);
        yield return Kit.List(matches.Take(50).Select(m => Kit.Pick(Line(text, m.Start), null, () => Point(m.Start, m.Length))));
    }

    /// <summary>Opens the boxes for an image to place, or for one use of it in the text.</summary>
    public void Describe(Guid asset, int? occurrence = null)
    {
        var use = occurrence is { } n ? Placed.First(p => p.Occurrence == n).Placement : null;
        (Describing, Alt, Caption) = ((asset, occurrence), use?.Alt ?? "", use?.Caption ?? "");
        desk.Say("");
    }

    public Blob DescriptionForm(string confirm, Action done) => Kit.Card(
        Kit.Field(Alt, text => Alt = text, "Description, for who cannot see it"),
        Kit.Field(Caption, text => Caption = text, "Caption"),
        Kit.Line(
            Kit.Press(desk, confirm, () =>
            {
                Describing = null;
                done();
            }, ButtonVariant.Primary),
            Kit.Press("Cancel", () =>
            {
                Describing = null;
                desk.Say("");
            }, ButtonVariant.Ghost)));

    /// <summary>Opens the very item the result was found in, at the place it was found.</summary>
    public void Open(SearchHit hit)
    {
        if (hit.Area == SearchArea.Assets)
        {
            desk.Say($"An image in the library: {hit.Path}.");
            return;
        }

        desk.Select(hit.OwnerId);
        if (hit.Field != "body" || desk.Document != hit.OwnerId)
        {
            return;
        }

        if (hit.IsCurrent(Workspace.Current(hit.OwnerId)))
        {
            Point(hit.Start, hit.Length);
        }
        else
        {
            desk.Say("The text changed since. Search again.");
        }
    }

    /// <summary>Selects a place and brings it into view.</summary>
    /// <param name="keepFocus">True while the writer is still in a box, where Enter must not reach the text.</param>
    private void Point(int start, int length, bool keepFocus = false)
    {
        var pane = desk.Pane!;
        pane.Controller.Selection = new TextSelection(new TextPosition(start), new TextPosition(start + length));
        // Goo draws a selection only in the editor that has focus, so a place shown without it is painted.
        if (keepFocus)
        {
            pane.Mark(Color.Lerp(desk.Theme.Canvas, desk.Theme.Accent, 0.3));
        }
        else
        {
            pane.Unmark();
        }

        desk.Say("");
        Workspace.Ui.Post(() =>
        {
            if (!keepFocus)
            {
                pane.Handle.Focus();
            }

            pane.CenterCaret(0.4);
        });
    }

    public void Replace(bool all)
    {
        if (desk.Document is not { } document || Find.Length == 0)
        {
            desk.Say("Open a document and type what to find.");
            return;
        }

        int? occurrence = null;
        if (!all)
        {
            var at = desk.Pane!.Controller.Selection.Active.Offset;
            var matches = Workspace.Occurrences(document, Find);
            occurrence = matches.TakeWhile(m => m.Start + m.Length < at).Count();
            if (occurrence >= matches.Count)
            {
                occurrence = 0;
            }
        }

        var count = Workspace.ReplaceText(document, Find, With, occurrence: occurrence);
        desk.Report(Rejection.None, count == 0 ? "Nothing matches." : $"Replaced {count} in this document.");
    }

    public IReadOnlyList<InternalLink> Backlinks =>
        desk.Document is { } open ? Workspace.Backlinks(open) : [];

    public void Follow(InternalLink link)
    {
        desk.Select(link.SourceId);
        if (desk.Document == link.SourceId)
        {
            Point(link.Start, link.Length);
        }
    }

    public static IReadOnlyList<(string Id, string Name)> Bundled => BundledModule.All;

    public bool IsOn(string moduleId) => Workspace.Modules.Active.Contains(moduleId);

    public async Task ToggleAsync(string moduleId)
    {
        var name = Bundled.Single(m => m.Id == moduleId).Name;
        if (IsOn(moduleId))
        {
            await Workspace.DisableModuleAsync(moduleId);
            desk.Say($"{name} is off.");
            return;
        }

        desk.Say(await Workspace.EnableModuleAsync(moduleId) ? $"{name} is on."
            : Workspace.SafeMode ? SafeModeNote
            : $"{name} could not be turned on. {Workspace.ModuleProblem(moduleId)}");
    }

    /// <summary>Opens the help on a module. Set by the window.</summary>
    public Action<string> Explain { get; set; } = _ => { };

    /// <summary>Opens the page of the modules. Set by the window.</summary>
    public Action ChooseModules { get; set; } = () => { };

    /// <summary>Opens the calendar of writing days. Set by the window.</summary>
    public Action ShowWritingDays { get; set; } = () => { };

    internal const string SafeModeNote =
        "Safe mode: modules stay off. To use them, close the project, turn safe mode off on the start screen and open it again.";

    /// <summary>Opens what a row of a module's list stands for, with the text it points at selected.</summary>
    public void OpenRow(PanelRow row)
    {
        if (row.Opens is not { } id)
        {
            return;
        }

        if (Workspace.Nodes.All(n => n.NodeId != id))
        {
            desk.Say("The item is not there any more.");
            return;
        }

        desk.Select(id);
        if (row.Length <= 0 || desk.Document != id)
        {
            return;
        }

        // The text may have changed since the list was made, and a module can be wrong.
        var text = desk.Pane!.Buffer.Text;
        bool Between(int at) => at == text.Length || !char.IsLowSurrogate(text[at]);
        if (row.Start >= 0 && row.Start <= text.Length && row.Length <= text.Length - row.Start
            && Between(row.Start) && Between(row.Start + row.Length))
        {
            Point(row.Start, row.Length);
        }
    }

    /// <summary>The lists of the modules that are on, each in its own group.</summary>
    private IEnumerable<Blob> Panels() => Workspace.Modules.Panels.Select(panel => desk.Folds.Show(panel.Title, null, true, () =>
    [
        .. panel.Actions is { Count: > 0 } actions && desk.Actions.Buttons(actions) is { Count: > 0 } buttons ? [Kit.Line([.. buttons])] : Array.Empty<Blob>(),
        Workspace.RowsOf(panel, desk.Document) switch
        {
            null => Kit.Muted("Working\u2026"),
            { Count: 0 } => Kit.Muted("Nothing to list."),
            var rows => Kit.List(rows.Select(Line)),
        },
    ]));

    public TablesView Tables => field ??= new(desk);

    public AssistantView Assistant => field ??= new(desk);

    public DesksView Desks => field ??= new(desk);

    public SitesView Sites => field ??= new(desk);

    public SyncView Sync => field ??= new(desk);

    /// <summary>The panels of modules that need more than rows to show themselves.</summary>
    private IEnumerable<Blob> Connected()
    {
        (string Id, string Title, Func<IEnumerable<Blob>> Items)[] all =
        [
            (TablesModule.Id, "Live tables", () => Tables.Items()),
            (AssistantModule.Id, "Research assistant", () => Assistant.Items()),
            (DesksModule.Id, "Assignment desks", () => Desks.Items()),
            (SitesModule.Id, "Websites", () => Sites.Items()),
            (SitesModule.Id, "Image libraries", () => Sites.Libraries.Items()),
            (SyncModule.Id, "Synchronization", () => Sync.Items()),
        ];
        return all.Where(panel => Workspace.IsOn(panel.Id)).Select(panel => desk.Folds.Show(panel.Title, null, false, panel.Items));
    }

    private Blob Line(PanelRow row)
    {
        var level = Math.Clamp(row.Level, 0, 6);
        return row.Opens is { } id
            ? Kit.Pick(row.Title, row.Note, () => OpenRow(row), marked: id == desk.Document && row.Length == 0, level: level)
            : new Column(string.IsNullOrEmpty(row.Note) ? [Kit.Label(row.Title)] : [Kit.Label(row.Title), Kit.Muted(row.Note)])
            {
                Gap = 1, Padding = new Edges(5, 8, 5, 8 + (12 * level)), FlexShrink = 0,
            };
    }

    /// <summary>The module view being read beside the editor.</summary>
    public string? ViewShown { get; private set; }

    public void ToggleView(string viewId)
    {
        ViewShown = ViewShown == viewId ? null : viewId;
        desk.Say("");
    }

    public Task ExportAsync(string exporterId) => Exporting.ToFileAsync(
        desk, "Export the manuscript", Workspace.Name + ".txt", ".txt", (path, replace) => WriteAsync(exporterId, path, replace));

    private async Task<ExportResult> WriteAsync(string exporterId, string path, bool replace)
    {
        // A mistyped destination must not be able to replace a project database.
        if (!path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
        {
            return new(ExportOutcome.Failed, "Choose a file name that ends in .txt.", Elsewhere: true);
        }

        if (File.Exists(path) && !replace)
        {
            return new(ExportOutcome.ConfirmReplace);
        }

        var (output, problem) = await Workspace.ExportWithAsync(exporterId, desk.LeftOut);
        if (output is null)
        {
            return new(ExportOutcome.Failed, problem);
        }

        var staged = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(staged, output);
            File.Move(staged, path, replace);
            return new(ExportOutcome.Written);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new(ExportOutcome.Failed, error.Message, Elsewhere: true);
        }
        finally
        {
            File.Delete(staged);
        }
    }

    /// <summary>Reads a file and says what it holds. Nothing is added until that is confirmed.</summary>
    public async Task ImportAsync(string importerId)
    {
        if (await desk.Picker.OpenFileAsync("Import documents", "Text", "txt;md") is not { } path)
        {
            return;
        }

        var file = new FileInfo(path);
        if (!file.Exists || file.Length > ImportLimits.Bytes)
        {
            desk.Say("Not imported: the file is missing or too large.");
            return;
        }

        var staged = await Workspace.StageImportAsync(importerId, await File.ReadAllBytesAsync(path));
        if (staged.Problem is { } problem)
        {
            desk.Say($"Not imported: {problem}");
            return;
        }

        var titles = string.Join(", ", staged.Documents.Take(10).Select(d => d.Title));
        desk.Ask(new(
            $"Import {staged.Documents.Count} documents?",
            $"They are added to the end of Manuscript: {titles}{(staged.Documents.Count > 10 ? ", and more" : "")}.",
            async () => desk.Report(await Workspace.ApplyImportAsync(staged), $"Imported {staged.Documents.Count} documents.")));
    }

    public void RequestRemove(AssetRecord asset) => desk.Ask(new(
        $"Remove {asset.Title} from the library?",
        "The image is deleted from this project. An image that a document or an earlier draft uses stays.",
        async () => desk.Report(
            Rejection.None, await Workspace.RemoveImageAsync(asset) ?? $"Removed {asset.Title}."),
        Destructive: true));

    public void Dispose()
    {
        finding?.Dispose();
        diagrams?.Dispose();
        illustrations?.Dispose();
        foreach (var image in thumbnails.Values)
        {
            image?.Dispose();
        }

        (finding, diagrams, illustrations) = (null, null, null);
        thumbnails.Clear();
    }

    /// <summary>What the modules that are on add: exporters, importers and views.</summary>
    /// <summary>What the modules that are on add, each under its own name. A module with only a button has no section.</summary>
    public IReadOnlyList<Blob> ModuleSections()
    {
        // A view opened from its picture is read under the pictures, and closed there too.
        IEnumerable<Blob> shown = Workspace.Modules.Views.FirstOrDefault(v => v.Id == ViewShown) is { } view && Tools().Single(m => m.Any(t => t.Shows == view)).Count() == 1
            ? [Kit.Section(view.Title, null, Read(view))] : [];
        return
        [
            .. shown,
            .. Panels(),
            .. Connected(),
            .. Workspace.Modules.Renderers.Count > 0 ? [desk.Folds.Show("Diagrams", null, false, Diagrams)] : Array.Empty<Blob>(),
            .. Tools().Where(module => module.Count() > 1).Select(module => desk.Folds.Show(module.Key, null, true, () => module.SelectMany(tool =>
                (Blob[])[Kit.Line(Kit.Press(tool.Name, tool.Press)), .. tool.Shows is { } own && own.Id == ViewShown ? [Read(own)] : Array.Empty<Blob>()]))),
        ];
    }

    /// <summary>The buttons of the modules that have only one, as pictures.</summary>
    private IReadOnlyList<Blob> ModulePictures() =>
    [
        .. Workspace.IsOn(WritingDaysModule.Id)
            ? [Kit.Picture(Icon.Calendar, BundledModule.NameOf(WritingDaysModule.Id), ShowWritingDays)] : Array.Empty<Blob>(),
        .. Tools().Where(module => module.Count() == 1).Select(module => module.Single())
            .Select(tool => Kit.Picture(tool.Drawn, tool.Name, tool.Press, tool.Shows is { } view && view.Id == ViewShown)),
    ];

    /// <summary>The tab of the side panel that belongs to the modules.</summary>
    public Blob ModulesTab()
    {
        var on = Bundled.Count(m => IsOn(m.Id));
        var (pictures, sections) = (ModulePictures(), ModuleSections());
        var note = on == 0 ? "No modules are on. They add features that not everyone needs."
            : sections.Count + pictures.Count == 0 ? "The modules that are on have nothing to show here. They work elsewhere in the window."
            : null;
        return Kit.Scroll(
        [
            new Column(
            [
                new Row(
                    new Row([.. pictures]) { Gap = 4, FlexWrap = FlexWrap.Wrap, FlexGrow = 1, FlexBasis = 0, MinWidth = 0 },
                    Kit.Muted($"{on} on"),
                    Kit.Picture(Icon.Switches, "Choose modules", ChooseModules)) { Gap = 8, AlignItems = AlignItems.Center, FlexShrink = 0 },
                .. note is null ? Array.Empty<Blob>() : [Kit.Muted(note)],
            ])
            {
                Gap = 8, Padding = new Edges(4, 10, 10, 14), FlexShrink = 0,
            },
            .. sections,
        ]);
    }

    /// <summary>A button of a module, and the view it shows and hides if it is for one.</summary>
    private sealed record Tool(string Name, Blob Drawn, Action Press, ViewContribution? Shows = null);

    /// <summary>The buttons for the exporters, importers and views of modules, by the name of what they belong to.</summary>
    private IEnumerable<IGrouping<string, Tool>> Tools()
    {
        static string Named(string id, string title) => BundledModule.Knows(id) ? BundledModule.NameOf(id) : title;

        return Workspace.Modules.Exporters.Select(e => (Named(e.Id, e.Title), new Tool(
                $"Export as {e.Title}", Look.Draw(Icon.Send), () => _ = Kit.Run(desk, () => ExportAsync(e.Id)))))
            .Concat(Workspace.Modules.Importers.Select(i => (Named(i.Id, i.Title), new Tool(
                $"Import {i.Title}", Look.Draw(Icon.Fetch), () => _ = Kit.Run(desk, () => ImportAsync(i.Id))))))
            .Concat(Workspace.Modules.Views.Select(v => (Named(v.Id, v.Title), new Tool(
                ViewShown == v.Id ? $"Hide {v.Title}" : $"Show {v.Title}", v.Icon.Length > 0 ? Look.Glyph(v.Icon) : Look.Draw(Icon.Eye),
                () => Kit.Run(desk, () => ToggleView(v.Id)), v))))
            .GroupBy(tool => tool.Item1, tool => tool.Item2);
    }

    private Blob Read(ViewContribution view)
    {
        if (desk.Document is not { } open)
        {
            return Kit.Muted("Open a document to see this.");
        }

        // The column is for reading a little, not for laying out a whole book.
        var text = Workspace.ViewOf(open, view.Id) ?? "Working\u2026";
        return Kit.Card(Kit.Label(text.Length > 20_000 ? text[..20_000] + "\n(cut short)" : text));
    }

    private IEnumerable<Blob> Diagrams()
    {
        Preview.Follow(desk.Document is { } open ? Larik.Markdown.Diagrams.Find(Workspace.Current(open), Workspace.Draws) : []);
        var items = new List<Blob>();
        foreach (var (block, result) in Preview.Current)
        {
            if (result is null)
            {
                items.Add(Kit.Muted($"Line {block.Line}: drawing…"));
            }
            else if (result.Drawing.Error is { } error)
            {
                items.Add(Kit.Muted($"Line {result.ErrorLine}: {error}"));
            }
            else
            {
                var width = Math.Min(result.Drawing.Width / 2, 260);
                items.Add(new Image(Preview.Image(result), ContentFit.Contain)
                {
                    Width = width, Height = width * result.Drawing.Height / result.Drawing.Width, FlexShrink = 0,
                });
            }
        }

        return items.Count > 0 ? items : [Kit.Muted("Mermaid blocks of the open document are drawn here. It has none.")];
    }

    /// <summary>A small picture of a library image for reading, or null when there is none.</summary>
    public Blob? Picture(Guid assetId)
    {
        if (Workspace.Assets.FirstOrDefault(a => a.AssetId == assetId) is not { Width: > 0, Height: > 0 } asset || Small(asset) is not { } image)
        {
            return null;
        }

        var scale = Math.Min(1.0, 256.0 / Math.Max(asset.Width, asset.Height));
        return new Image(image, ContentFit.Contain) { Width = asset.Width * scale, Height = asset.Height * scale, FlexShrink = 0 };
    }

    /// <summary>A library image as large as the reading column lets it be, or null when there is none.</summary>
    public Blob? Illustration(Guid assetId, double widest)
    {
        if (Workspace.Assets.FirstOrDefault(a => a.AssetId == assetId) is not { Width: > 0, Height: > 0 } asset
            || Cached(asset, 1600) is not { } image)
        {
            return null;
        }

        // A tall picture is kept short enough to be seen whole.
        var scale = Math.Min(1.0, Math.Min(widest / asset.Width, 640.0 / asset.Height));
        return new Image(image, ContentFit.Contain)
        {
            Width = asset.Width * scale, Height = asset.Height * scale, MaxWidth = Length.Percent(100), FlexShrink = 0,
        };
    }

    /// <summary>
    /// What stands for a line of the preview or the Read page: a library image or a drawn diagram.
    /// Diagrams of the lines given are drawn in the background, and the window is built again when they are ready.
    /// </summary>
    /// <param name="small">Whether an image is shown as a small picture.</param>
    public Func<ReaderLine, Blob?> Pictures(IReadOnlyList<ReaderLine> shown, double widest, bool small)
    {
        var drawings = illustrations ??= new DiagramPreview(
            Path.Combine(Workspace.CacheDirectory, "diagrams"), Workspace.Ui, Workspace.Time, () => desk.Say(desk.Message), Draw);
        drawings.Follow(
        [
            .. shown.Select(line => line.Diagram).OfType<DiagramBlock>().Where(block => Workspace.Draws(block.Language))
                .DistinctBy(block => block.Version),
        ]);
        var ready = drawings.Current.Where(c => c.Result is not null).ToDictionary(c => c.Block.Version, c => c.Result!);
        return line =>
        {
            if (line.Diagram is not { } diagram)
            {
                return line.Image is not { } id ? null : small ? Picture(id) : Illustration(id, widest);
            }

            // Until it is drawn, the code is read.
            if (!ready.TryGetValue(diagram.Version, out var result))
            {
                return null;
            }

            if (result.Drawing.Error is { } error)
            {
                return new Column(Kit.Muted($"This diagram cannot be drawn: {error}"), Kit.Muted(diagram.Code)) { Gap = 6 };
            }

            return new Image(drawings.Image(result), ContentFit.Contain)
            {
                Width = Math.Min(result.Drawing.Width / 2.0, widest), MaxWidth = Length.Percent(100),
                AspectRatio = (double)result.Drawing.Width / result.Drawing.Height, FlexShrink = 0,
            };
        };
    }

    public Blob Thumbnail(AssetRecord asset, double width, double height) => Small(asset) is { } image
        ? new Image(image, ContentFit.Contain) { Width = width, Height = height, FlexShrink = 0 }
        : Kit.Muted("(missing)");

    private ImageSource? Small(AssetRecord asset) => Cached(asset, 256);

    private ImageSource? Cached(AssetRecord asset, int longest)
    {
        if (!thumbnails.TryGetValue((asset.Digest, longest), out var image))
        {
            thumbnails[(asset.Digest, longest)] = image =
                Workspace.Thumbnail(asset, longest) is { } path ? ImageSource.FromFile(path, default, default) : null;
        }

        return image;
    }

    public async Task PasteAsync(Window window) => await TakeAsync(await window.Clipboard.ReadAsync(
        [.. ImageTypes, "text/uri-list"], default));

    /// <summary>Set by the window: opens the page that shows every image.</summary>
    public Action ShowImages { get; set; } = () => { };

    /// <summary>Takes image files that are dropped.</summary>
    public DropTarget Drop() => new(
        drag => drag.Data.Value is TransferData ? DragEffect.Copy : DragEffect.None,
        drag =>
        {
            if (drag.Kind == DragEventKind.Drop && drag.Data.Value is TransferData data)
            {
                _ = Kit.Run(desk, () => TakeAsync(data));
            }
        })
    { AcceptFiles = true };

    public Blob View(Window? window)
    {
        var titles = Workspace.Nodes.ToDictionary(n => n.NodeId, n => n.Title);
        var folds = desk.Folds;
        Blob Heading(string text) => new Column(Kit.Muted(text)) { Padding = new Edges(16, 14, 2, 14), FlexShrink = 0 };
        string? Count(int count) => count > 0 ? $"{count}" : null;

        var backlinks = new Lazy<IReadOnlyList<InternalLink>>(() => Backlinks);
        List<Blob> sections =
        [
            folds.Show("Images", Count(Workspace.Assets.Count), true, () => Images(window)),
            folds.Show("Sources", Count(Workspace.Sources.Count), false, References.Items),
            folds.Show("Links", null, false, () =>
            [
                Kit.Muted(backlinks.Value.Count == 0 ? "Nothing links to this document. Type [[ in your text to link to another." : "Linked from"),
                Kit.List(backlinks.Value.Select(link => Kit.Pick(titles.GetValueOrDefault(link.SourceId, "?"), null, () => Follow(link)))),
            ]),
            Heading("In and out"),
            folds.Show("Import Markdown", null, false, Imports.Items),
            folds.Show("Preview and Word export", null, false, Publication.Items),
            folds.Show("Editable copy", null, false, Editable.Items),
            Heading("Project"),
            folds.Show("Backups", null, false, () => BackupLines.Of(Workspace)),
            folds.Show("Check the project", null, false, Health.Items),
        ];

        var column = Kit.Scroll(sections);
        column.DropTarget = Drop();
        return column;
    }

    private IEnumerable<Blob> Images(Window? window)
    {
        yield return Kit.Line(
            Kit.Press(desk, "All images", ShowImages),
            Kit.Press(desk, "Add from file\u2026", PickAsync),
            Kit.Press(desk, "Paste", () => window is null ? Task.CompletedTask : PasteAsync(window)));
        var placed = Placed;
        yield return Kit.Muted(placed.Count == 0 ? "This document has no image. Type ![ in your text to place one." : "In this document");
        var assets = Workspace.Assets.ToDictionary(a => a.AssetId);
        foreach (var (occurrence, placement) in placed)
        {
            var id = placement.AssetId!.Value;
            var row = Kit.Pick(placement.Alt, placement.Caption, () => Describe(id, occurrence), "Edit");
            (row.FlexGrow, row.FlexBasis, row.MinWidth) = (1, 0, 0);
            yield return new Row(assets.TryGetValue(id, out var asset) ? Thumbnail(asset, 44, 32) : Kit.Muted("(missing)"), row)
            {
                Gap = 6, AlignItems = AlignItems.Center, FlexShrink = 0,
            };
            if (Describing == (id, occurrence))
            {
                yield return DescriptionForm("Save", () => EditPlacement(occurrence));
            }
        }
    }
}
