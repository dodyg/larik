using Goo;
using Larik.Contracts;
using Larik.Publishing;

namespace Larik.Desktop;

internal sealed partial class Workspace
{
    public IReadOnlyList<BibliographySource> Sources => Larik.Core.Engine.Sources(session.State);

    /// <summary>The CSL file chosen for this copy. Larik ships no style of its own.</summary>
    public string? Style
    {
        get => preferences.Style;
        set
        {
            preferences = preferences with { Style = value };
            SavePreferences();
        }
    }

    public async Task<Rejection> SaveSourcesAsync(IReadOnlyList<BibliographySource> sources)
    {
        if (!await saves.FlushAllAsync())
        {
            return Rejection.StaleRevision;
        }

        return session.BetweenSaves(() => session.Execute(new SaveSourcesCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, sources)));
    }

    public async Task<Rejection> RemoveSourceAsync(Guid sourceId)
    {
        if (!await saves.FlushAllAsync())
        {
            return Rejection.StaleRevision;
        }

        return session.BetweenSaves(() => session.Execute(new RemoveSourceCommand(
            ContractVersion.Current, Guid.NewGuid(), session.State.ProjectId, services.ActorId, preferences.ReplicaId,
            services.Time.GetUtcNow(), session.State.Version, sourceId)));
    }

    /// <summary>Adds a CSL-JSON file. A key already there is updated and keeps its identity.</summary>
    public async Task<string> ImportSourcesAsync(string path)
    {
        var (entries, problem) = References.Read(await File.ReadAllTextAsync(path));
        if (problem is not null)
        {
            return problem;
        }

        var known = Sources.ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);
        var sources = entries.Select(e => known.TryGetValue(e.Key, out var source)
            ? source with { Key = e.Key, Csl = e.Csl }
            : new BibliographySource(Guid.NewGuid(), e.Key, e.Csl)).ToList();
        if (sources.Count == 0)
        {
            return "The file holds no sources.";
        }

        var rejection = await SaveSourcesAsync(sources);
        return rejection == Rejection.None ? $"Imported {sources.Count} sources." : $"Not imported: {rejection}.";
    }

    public string SourcesJson() => References.Array(Sources.Select(s => s.Csl));

    public bool InsertCitation(Guid documentId, int offset, string key, string? locator)
    {
        if (offset < 0 || offset > Current(documentId).Length || References.Citation(key, locator) is not { } citation)
        {
            return false;
        }

        Splice(documentId, offset, 0, citation);
        return true;
    }

    private string ReadStyle() => Style is { } path && File.Exists(path) ? File.ReadAllText(path) : "";
}

/// <summary>Bibliography sources: kept in the project, cited by key, formatted at export.</summary>
internal sealed class ReferenceView(Desk desk)
{
    private Guid? editing;
    private SourceFields fields = new("", "", "", "", "");

    public string Locator { get; set; } = "";

    public void Edit(BibliographySource? source)
    {
        editing = source?.SourceId ?? Guid.Empty;
        fields = source is null ? new("", "", "", "", "") : References.Describe(source.Csl);
        desk.Say(desk.Message);
    }

    public async Task SaveAsync(SourceFields changed)
    {
        var known = desk.Workspace.Sources.FirstOrDefault(s => s.SourceId == editing);
        if (References.With(known?.Csl, changed) is not { } csl)
        {
            desk.Say("A key holds letters, digits and _ : . - / only.");
            return;
        }

        var rejection = await desk.Workspace.SaveSourcesAsync(
            [new(known?.SourceId ?? Guid.NewGuid(), changed.Key, csl, known?.NoteId ?? Guid.Empty)]);
        if (rejection == Rejection.None)
        {
            editing = null;
        }

        desk.Report(rejection, $"Saved {changed.Key}.");
    }

    public void Cite(string key)
    {
        if (desk.Document is not { } document)
        {
            desk.Say("Open a document first.");
            return;
        }

        var done = desk.Workspace.InsertCitation(
            document, desk.Left!.Controller.Selection.Active.Offset, key, Locator);
        desk.Say(done ? $"Cited {key}." : "Not cited. A page is a number or a range.");
    }

    public async Task ImportAsync()
    {
        if (await desk.Picker.OpenFileAsync("Import CSL-JSON sources", "CSL-JSON", "json") is { } path)
        {
            desk.Say(await desk.Workspace.ImportSourcesAsync(path));
        }
    }

    public async Task ExportAsync()
    {
        if (await desk.Picker.SaveFileAsync("Export sources as CSL-JSON", "sources.json") is { } path)
        {
            // The system dialog has already asked before an existing file is replaced.
            await File.WriteAllTextAsync(path, desk.Workspace.SourcesJson());
            desk.Say($"Exported to {path}.");
        }
    }

    public async Task StyleAsync()
    {
        if (await desk.Picker.OpenFileAsync("Choose a citation style", "CSL style", "csl") is { } path)
        {
            desk.Workspace.Style = path;
            desk.Say($"Citations will use {Path.GetFileName(path)}.");
        }
    }

    public IEnumerable<Blob> Items()
    {
        var items = new List<Blob>
        {
            Kit.Line(
                Kit.Press(desk, "New source", () => Edit(null)), Kit.Press(desk, "Import…", ImportAsync),
                Kit.Press(desk, "Export…", ExportAsync, Goo.Widgets.ButtonVariant.Ghost)),
        };
        if (editing is { } id)
        {
            items.Add(Kit.Field(fields.Key, value => fields = fields with { Key = value }, "Key", "smith2020"));
            items.Add(Kit.Field(fields.Title, value => fields = fields with { Title = value }, "Title", ""));
            items.Add(Kit.Field(fields.Family, value => fields = fields with { Family = value }, "Family name", ""));
            items.Add(Kit.Field(fields.Given, value => fields = fields with { Given = value }, "Given name", ""));
            items.Add(Kit.Field(fields.Year, value => fields = fields with { Year = value }, "Year", ""));
            var buttons = new List<Blob>
            {
                Kit.Press(desk, "Save source", () => SaveAsync(fields), Goo.Widgets.ButtonVariant.Primary),
                Kit.Press(desk, "Close", () =>
                {
                    editing = null;
                    desk.Say(desk.Message);
                }),
            };
            if (id != Guid.Empty)
            {
                buttons.Add(Kit.Press(desk, "Remove", async () =>
                {
                    var rejection = await desk.Workspace.RemoveSourceAsync(id);
                    editing = null;
                    desk.Report(rejection, "Removed.");
                }));
            }

            items.Add(Kit.Line([.. buttons]));
        }

        var sources = desk.Workspace.Sources;
        if (sources.Count > 0)
        {
            items.Add(Kit.Field(Locator, value => Locator = value, "Page", "14 or 14-16"));
        }

        foreach (var source in sources.Take(100))
        {
            var about = References.Describe(source.Csl);
            items.Add(Kit.Setting(
                $"{about.Family} {about.Year} {about.Title}".Trim() is { Length: > 0 } words ? words : source.Key,
                Kit.Press(desk, "Cite", () => Cite(source.Key)),
                Kit.Press(desk, "Edit", () => Edit(source), Goo.Widgets.ButtonVariant.Ghost)));
        }

        items.Add(Kit.Setting(
            desk.Workspace.Style is { } style ? $"Style: {Path.GetFileName(style)}" : "No citation style, needed to export citations",
            Kit.Press(desk, "Choose…", StyleAsync)));

        return [Kit.Muted("Offline. Cited by key, formatted when exporting."), .. items];
    }
}
