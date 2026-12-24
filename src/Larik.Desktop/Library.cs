using Goo;
using Goo.Widgets;
using Larik.Application;
using Larik.Assets;
using Larik.Contracts;
using Larik.Core;
using Larik.Markdown;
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

    public string? Thumbnail(AssetRecord asset) => Importer.Preview(project, asset, Path.Combine(CacheDirectory, "previews"));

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

    public bool InsertLink(Guid documentId, int offset, Guid target, string label)
    {
        if (offset < 0 || offset > Current(documentId).Length)
        {
            return false;
        }

        Splice(documentId, offset, 0, Links.Markdown(target, label));
        return true;
    }
}

/// <summary>
/// The image library, where each image is used, search and replace, links and the optional modules.
/// Only bytes the writer hands over are taken; nothing is fetched.
/// </summary>
internal sealed class LibraryView(Desk desk) : IDisposable
{
    private static readonly string[] ImageTypes = ["image/png", "image/jpeg", "image/webp", "image/svg+xml"];

    private readonly Dictionary<string, ImageSource?> thumbnails = [];
    private SearchIndex? index;
    private Finding? finding;
    private ImportView? imports;
    private ReferenceView? references;
    private DiagramPreview? diagrams;
    private PreviewView? publication;
    private EditableView? editable;
    private SpellView? spelling;
    private HealthView? health;

    public HealthView Health => health ??= new HealthView(desk);

    public SpellView Spelling => spelling ??= new SpellView(desk, WindowsSpelling.For);

    public EditableView Editable => editable ??= new EditableView(desk);

    public PreviewView Publication => publication ??= new PreviewView(desk);

    public DiagramPreview Preview => diagrams ??= new DiagramPreview(
        Path.Combine(Workspace.CacheDirectory, "diagrams"), Workspace.Ui, Workspace.Time, () => desk.Say(desk.Message));

    public ReferenceView References => references ??= new ReferenceView(desk);

    public ImportView Imports => imports ??= new ImportView(desk);

    public string Alt { get; set; } = "";

    public string Caption { get; set; } = "";

    public string Query { get; set; } = "";

    public SearchScope Scope { get; set; } = SearchScope.Project;

    public string Find { get; set; } = "";

    public string With { get; set; } = "";

    public string LinkText { get; set; } = "";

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
            document, desk.Left!.Controller.Selection.Active.Offset, asset.AssetId, alt,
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
        var titles = Workspace.Nodes.ToDictionary(n => n.NodeId, n => n.Title);
        return
        [
            .. Workspace.AssetUses().Assets.Select(a => (a.Asset, (IReadOnlyList<string>)
                [.. a.Uses.Select(u => u.DocumentId).Distinct().Select(id => titles.GetValueOrDefault(id, "?"))])),
        ];
    }

    public void Search()
    {
        if (finding is null)
        {
            index = new SearchIndex(Path.Combine(Workspace.CacheDirectory, "search"));
            finding = new Finding(index, Workspace.Searchable, Workspace.Ui, Workspace.Time, () => desk.Say(desk.Message));
            desk.Owned.Add(this);
        }

        finding.Query(Query, Scope);
    }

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

    private void Point(int start, int length)
    {
        desk.Left!.Controller.Selection = new TextSelection(new TextPosition(start), new TextPosition(start + length));
        desk.Say("");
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
            var at = desk.Left!.Controller.Selection.Active.Offset;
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

    public IReadOnlyList<LinkTarget> Targets() =>
        LinkText.Trim().Length == 0 ? [] : Workspace.CompleteLink(LinkText.Trim());

    public void Link(LinkTarget target)
    {
        if (desk.Document is not { } document)
        {
            desk.Say("Open a document first.");
            return;
        }

        Workspace.InsertLink(document, desk.Left!.Controller.Selection.Active.Offset, target.NodeId, target.Title);
        LinkText = "";
        desk.Report(Rejection.None, $"Linked to {target.Path}.");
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

    public static IReadOnlyList<(string Id, string Name)> Bundled { get; } =
    [
        (ReadingTimeModule.Id, "Reading time"),
        (ChecklistViewModule.Id, "Checklist view"),
        (TextExchangeModule.Id, "Text exchange"),
    ];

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

        desk.Say(await Workspace.EnableModuleAsync(moduleId) ? $"{name} is on." : $"{name} could not be turned on.");
    }

    /// <summary>The module view being read beside the editor.</summary>
    public string? ViewShown { get; private set; }

    public void ToggleView(string viewId)
    {
        ViewShown = ViewShown == viewId ? null : viewId;
        desk.Say("");
    }

    public async Task ExportAsync(string exporterId)
    {
        if (await desk.Picker.SaveFileAsync("Export the manuscript", Workspace.Name + ".txt") is { } path)
        {
            await ExportAsync(exporterId, path, confirmedReplace: false);
        }
    }

    private async Task ExportAsync(string exporterId, string path, bool confirmedReplace)
    {
        // A mistyped destination must not be able to replace a project database.
        if (!path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
        {
            desk.Say("Not exported: choose a file name that ends in .txt.");
            return;
        }

        if (File.Exists(path) && !confirmedReplace)
        {
            desk.Ask(new(
                $"Replace {Path.GetFileName(path)}?",
                $"{path} exists already.",
                () => ExportAsync(exporterId, path, confirmedReplace: true)));
            return;
        }

        var (output, problem) = await Workspace.ExportWithAsync(exporterId, desk.LeftOut);
        if (output is null)
        {
            desk.Say($"Not exported: {problem}");
            return;
        }

        var staged = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(staged, output);
            File.Move(staged, path, confirmedReplace);
        }
        finally
        {
            File.Delete(staged);
        }

        desk.Say($"Exported to {path}.");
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

        var staged = Workspace.StageImport(importerId, await File.ReadAllBytesAsync(path));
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
        index?.Dispose();
        foreach (var image in thumbnails.Values)
        {
            image?.Dispose();
        }

        (finding, index, diagrams) = (null, null, null);
        thumbnails.Clear();
    }

    /// <summary>What the modules that are on add: exporters, importers and views.</summary>
    private IEnumerable<Blob> ModuleControls()
    {
        foreach (var exporter in Workspace.Modules.Exporters)
        {
            yield return Kit.Line(Kit.Press(desk, $"Export as {exporter.Title}", () => ExportAsync(exporter.Id)));
        }

        foreach (var importer in Workspace.Modules.Importers)
        {
            yield return Kit.Line(Kit.Press(desk, $"Import {importer.Title}", () => ImportAsync(importer.Id)));
        }

        foreach (var view in Workspace.Modules.Views)
        {
            yield return Kit.Line(Kit.Press(
                desk, ViewShown == view.Id ? $"Hide {view.Title}" : $"Show {view.Title}", () => ToggleView(view.Id)));
            if (ViewShown == view.Id && desk.Document is { } shown)
            {
                // The column is for reading a little, not for laying out a whole book.
                var text = Workspace.ViewOf(shown, view.Id);
                yield return Kit.Card(Kit.Label(text.Length > 20_000 ? text[..20_000] + "\n(cut short)" : text));
            }
        }
    }

    private Blob DiagramSection()
    {
        Preview.Follow(desk.Document is { } open ? Workspace.Current(open) : "");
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

        return Kit.Section("Diagrams", "Mermaid blocks of the open document.", items);
    }

    private Blob Thumbnail(AssetRecord asset)
    {
        if (!thumbnails.TryGetValue(asset.Digest, out var image))
        {
            thumbnails[asset.Digest] = image = Workspace.Thumbnail(asset) is { } path ? ImageSource.FromFile(path, default, default) : null;
        }

        return image is null
            ? Kit.Muted("(missing)")
            : new Image(image, ContentFit.Contain) { Width = 56, Height = 56, FlexShrink = 0 };
    }

    private async Task PasteAsync(Window window) => await TakeAsync(await window.Clipboard.ReadAsync(
        [.. ImageTypes, "text/uri-list"], default));

    public Blob View(Window? window)
    {
        // A result or target is a whole row to press, so that long paths wrap instead of being cut.
        Blob Pick(string title, string? detail, Action action) => new Button(
            action, new Column(detail is null ? [Kit.Label(title)] : [Kit.Label(title), Kit.Muted(detail)]) { Gap = 2, FlexGrow = 1, FlexBasis = 0, MinWidth = 0 })
        {
            Padding = new Edges(6, 8),
            BorderRadius = 6,
            FlexShrink = 0,
            HoverStyle = new Style { BackgroundColor = Look.Border },
        };

        var titles = Workspace.Nodes.ToDictionary(n => n.NodeId, n => n.Title);
        var sections = new List<Blob>
        {
            Kit.Section(
                "Images", "Drop files here, paste, or add from a file.",
                [
                    Kit.Line(
                        Kit.Press(desk, "Add from file", PickAsync),
                        Kit.Press(desk, "Paste", () => window is null ? Task.CompletedTask : PasteAsync(window))),
                    Kit.Field(Alt, text => Alt = text, "Description of the image"),
                    Kit.Field(Caption, text => Caption = text, "Caption"),
                    .. Usages().Select(used => Kit.Card(new Row(
                        Thumbnail(used.Asset),
                        new Column(
                            Kit.Strong(used.Asset.Title),
                            Kit.Muted(used.Uses.Count == 0 ? "Not used." : "Used in " + string.Join(", ", used.Uses)),
                            Kit.Line(
                                Kit.Press(desk, "Place", () => Insert(used.Asset)),
                                Kit.Press(desk, "Remove", () => RequestRemove(used.Asset))))
                        {
                            Gap = 4,
                            FlexGrow = 1,
                            FlexBasis = 0,
                            MinWidth = 0,
                        })
                    {
                        Gap = 10,
                    })),
                    .. Placed.Select(placed => Kit.Line(
                        Kit.Label($"Here: {placed.Placement.Alt}"),
                        Kit.Press(desk, "Change this use", () => EditPlacement(placed.Occurrence)))),
                ]),
            Imports.Section(),
            References.Section(),
            DiagramSection(),
            Publication.Section(),
            Editable.Section(),
            Spelling.Section(),
            Health.Section(),
            Kit.Section(
                "Search the project", null,
                [
                    new TextField(
                        Query,
                        text =>
                        {
                            Query = text;
                            Search();
                        },
                        "Words to find")
                    {
                        Leading = Look.Draw(Icon.Search),
                        Density = Density.Compact,
                        AccessibilityName = "Words to find",
                    },
                    new ToggleGroup(
                        [.. Enum.GetValues<SearchScope>().Select(scope => new ToggleOption(scope.ToString(), scope.ToString(), null!, false))],
                        Scope.ToString(),
                        id =>
                        {
                            Scope = Enum.Parse<SearchScope>(id);
                            Search();
                            desk.Say(desk.Message);
                        })
                    {
                        Variant = ToggleGroupVariant.Chips,
                        Density = Density.Compact,
                        AccessibilityName = "Where to search",
                        Style = new Style { FlexWrap = FlexWrap.Wrap },
                    },
                    .. Results.Take(50).Select(hit => Pick(hit.Path, $"{hit.Field}: {hit.Excerpt}", () => Open(hit))),
                ]),
            Kit.Section(
                "Replace in this document", null,
                Kit.Field(Find, text => Find = text, "Find"),
                Kit.Field(With, text => With = text, "Replace with"),
                Kit.Line(
                    Kit.Press(desk, "Replace next", () => Replace(all: false)),
                    Kit.Press(desk, "Replace all", () => Replace(all: true)))),
            Kit.Section(
                "Links", "Type a title to link to it at the cursor.",
                [
                    Kit.Field(
                        LinkText,
                        text =>
                        {
                            LinkText = text;
                            desk.Say(desk.Message);
                        },
                        "Link to"),
                    .. Targets().Take(20).Select(target => Pick(target.Path, null, () => Link(target))),
                    Kit.Muted(Backlinks.Count == 0 ? "Nothing links to this document." : "Linked from"),
                    .. Backlinks.Select(link => Pick(titles.GetValueOrDefault(link.SourceId, "?"), null, () => Follow(link))),
                ]),
            Kit.Section(
                "Modules", "Off until turned on.",
                [
                    .. Bundled.Select(module => (Blob)new ToggleSwitch(
                        IsOn(module.Id), turned => { _ = Kit.Run(desk, () => ToggleAsync(module.Id)); }, module.Name)
                    {
                        Density = Density.Compact,
                    }),
                    .. ModuleControls(),
                ]),
        };

        var column = Kit.Scroll(sections);
        column.DropTarget = new DropTarget(
            drag => drag.Data.Value is TransferData ? DragEffect.Copy : DragEffect.None,
            drag =>
            {
                if (drag.Kind == DragEventKind.Drop && drag.Data.Value is TransferData data)
                {
                    _ = Kit.Run(desk, () => TakeAsync(data));
                }
            })
        { AcceptFiles = true };
        return column;
    }
}
