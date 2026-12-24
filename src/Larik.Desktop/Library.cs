using Goo;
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
            await Workspace.Modules.DisableAsync(moduleId);
            desk.Say($"{name} is off.");
            return;
        }

        Plugin.Abstractions.ILarikPlugin module = moduleId == ReadingTimeModule.Id ? new ReadingTimeModule()
            : moduleId == ChecklistViewModule.Id ? new ChecklistViewModule()
            : new TextExchangeModule();
        desk.Say(await Workspace.Modules.ActivateAsync(module) ? $"{name} is on." : $"{name} could not be turned on.");
    }

    public void Dispose()
    {
        finding?.Dispose();
        index?.Dispose();
        foreach (var image in thumbnails.Values)
        {
            image?.Dispose();
        }

        (finding, index) = (null, null);
        thumbnails.Clear();
    }

    private Blob Thumbnail(AssetRecord asset)
    {
        if (!thumbnails.TryGetValue(asset.Digest, out var image))
        {
            thumbnails[asset.Digest] = image = Workspace.Thumbnail(asset) is { } path ? ImageSource.FromFile(path, default, default) : null;
        }

        return image is null
            ? Kit.Label(desk, "(missing)")
            : new Image(image, ContentFit.Contain) { Width = 64, Height = 64 };
    }

    private async Task PasteAsync(Window window) => await TakeAsync(await window.Clipboard.ReadAsync(
        [.. ImageTypes, "text/uri-list"], default));

    public Blob View(Window? window)
    {
        Blob Heading(string text) => Kit.Label(desk, text);
        var rows = new List<Blob>
        {
            Heading("Images. Drop files here."),
            Kit.Line(
                Kit.Press(desk, "Add from file", PickAsync),
                Kit.Press(desk, "Paste", () => window is null ? Task.CompletedTask : PasteAsync(window))),
            Kit.Field(Alt, text => Alt = text, "Description of the image"),
            Kit.Field(Caption, text => Caption = text, "Caption"),
        };
        foreach (var (asset, uses) in Usages())
        {
            rows.Add(Kit.Line(Thumbnail(asset), Heading(asset.Title), Kit.Press(desk, "Place", () => Insert(asset))));
            rows.Add(Heading(uses.Count == 0 ? "Not used." : "Used in " + string.Join(", ", uses)));
        }

        foreach (var (occurrence, placement) in Placed)
        {
            rows.Add(Kit.Line(Heading($"Here: {placement.Alt}"), Kit.Press(desk, "Change this use", () => EditPlacement(occurrence))));
        }

        rows.Add(Heading("Search the project"));
        rows.Add(Kit.Field(Query, text =>
        {
            Query = text;
            Search();
        }, "Words to find"));
        rows.Add(Kit.Line([.. Enum.GetValues<SearchScope>().Select(scope => Kit.Press(desk, (scope == Scope ? "● " : "○ ") + scope, () =>
        {
            Scope = scope;
            Search();
        }))]));
        rows.AddRange(Results.Take(50).Select(hit => Kit.Press(desk, $"{hit.Path} — {hit.Field}: {hit.Excerpt}", () => Open(hit))));

        rows.Add(Heading("Replace in this document"));
        rows.Add(Kit.Field(Find, text => Find = text, "Find"));
        rows.Add(Kit.Field(With, text => With = text, "Replace with"));
        rows.Add(Kit.Line(
            Kit.Press(desk, "Replace next", () => Replace(all: false)),
            Kit.Press(desk, "Replace all", () => Replace(all: true))));

        rows.Add(Heading("Link to"));
        rows.Add(Kit.Field(LinkText, text =>
        {
            LinkText = text;
            desk.Say(desk.Message);
        }, "Title"));
        rows.AddRange(Targets().Take(20).Select(target => Kit.Press(desk, target.Path, () => Link(target))));

        rows.Add(Heading("Linked from"));
        var titles = Workspace.Nodes.ToDictionary(n => n.NodeId, n => n.Title);
        rows.AddRange(Backlinks.Select(link => Kit.Press(desk, titles.GetValueOrDefault(link.SourceId, "?"), () => Follow(link))));

        rows.Add(Heading("Modules, off until turned on"));
        rows.AddRange(Bundled.Select(module => Kit.Press(desk, $"{(IsOn(module.Id) ? "On" : "Off")}: {module.Name}", () => ToggleAsync(module.Id))));

        return new Column([.. rows])
        {
            Width = 320,
            Gap = 4,
            Padding = 8,
            MinHeight = 0,
            OverflowY = Overflow.Scroll,
            DropTarget = new DropTarget(
                drag => drag.Data.Value is TransferData ? DragEffect.Copy : DragEffect.None,
                drag =>
                {
                    if (drag.Kind == DragEventKind.Drop && drag.Data.Value is TransferData data)
                    {
                        _ = Kit.Run(desk, () => TakeAsync(data));
                    }
                })
            { AcceptFiles = true },
        };
    }
}
