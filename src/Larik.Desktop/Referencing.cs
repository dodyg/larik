using Goo;
using Goo.Widgets;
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

    /// <summary>Adds a CSL-JSON or BibTeX file. A key already there is updated and keeps its identity.</summary>
    public async Task<string> ImportSourcesAsync(string path)
    {
        var text = await File.ReadAllTextAsync(path);
        if (path.EndsWith(".bib", StringComparison.OrdinalIgnoreCase))
        {
            return await AddBibTexAsync(text);
        }

        var (entries, problem) = References.Read(text);
        return problem ?? await AddSourcesAsync(entries);
    }

    /// <summary>Adds what a .bib text holds, one entry or many, and says what was left out.</summary>
    public async Task<string> AddBibTexAsync(string bib)
    {
        var read = BibTex.Read(bib);
        if (read.Problem is { } problem)
        {
            return problem;
        }

        var said = await AddSourcesAsync(read.Entries);
        return string.Join(' ', read.Notes.Prepend(said));
    }

    private async Task<string> AddSourcesAsync(IReadOnlyList<SourceEntry> entries)
    {
        var known = Sources.ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);
        var sources = entries.Select(e => known.TryGetValue(e.Key, out var source)
            ? source with { Key = e.Key, Csl = e.Csl }
            : new BibliographySource(Guid.NewGuid(), e.Key, e.Csl)).ToList();
        if (sources.Count == 0)
        {
            return "There are no sources in this.";
        }

        var rejection = await SaveSourcesAsync(sources);
        return rejection != Rejection.None ? $"Not imported: {rejection}."
            : $"Imported {sources.Count} {(sources.Count == 1 ? "source" : "sources")}.";
    }

    /// <summary>What arXiv holds on one paper, as a source, or why there is none.</summary>
    public async Task<(string? Csl, string? Problem)> LookUpArxivAsync(string id) =>
        Arxiv.Read(await AwayAsync(() => services.Arxiv(id)), id);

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

    /// <summary>The documents outside the trash that cite a key.</summary>
    public IReadOnlyList<Larik.Application.LinkTarget> Citing(string key) =>
        [.. CompleteLink("").Where(target => !target.InTrash && Current(target.NodeId) is var text
            && text.Contains($"@{key}", StringComparison.Ordinal)
            && Markdig.Syntax.MarkdownObjectExtensions.Descendants(Larik.Markdown.LarikMarkdown.Parse(text))
                .OfType<Larik.Markdown.CitationInline>().Any(c => c.Items.Any(item => item.Id == key)))];

    private string ReadStyle() => Style is { } path && File.Exists(path) ? File.ReadAllText(path) : "";
}

/// <summary>Bibliography sources: kept in the project, cited by key, formatted at export.</summary>
internal sealed class ReferenceView(Desk desk)
{
    private Guid? editing;
    private SourceFields fields = Empty;

    /// <summary>Each form opened has boxes of its own, so that none shows what another held.</summary>
    private int forms;

    /// <summary>What is in the box for an arXiv link, and what arXiv said about it until the form is closed.</summary>
    private string link = "";
    private string? found;
    private bool looking;

    private static SourceFields Empty => new("", "article-journal", "", "", "", "", "", "", "");

    private static readonly (string Value, string Title)[] Types =
    [
        ("article-journal", "Journal article"), ("book", "Book"), ("chapter", "Book chapter"),
        ("paper-conference", "Conference paper"), ("thesis", "Thesis"), ("report", "Report"), ("webpage", "Web page"),
        ("article", "Preprint"),
    ];

    public string Locator { get; set; } = "";

    /// <summary>Whether a source is being changed or made.</summary>
    public bool Editing => editing is not null || pasted is not null;

    /// <summary>What is in the box for BibTeX, or null while it is closed.</summary>
    private string? pasted;

    public void Paste()
    {
        (editing, pasted) = (null, "");
        forms++;
        desk.Say(desk.Message);
    }

    public async Task AddPastedAsync()
    {
        var said = await desk.Workspace.AddBibTexAsync(pasted ?? "");
        // What could not be read stays in the box, to be put right.
        if (said.StartsWith("Imported", StringComparison.Ordinal))
        {
            pasted = null;
        }

        desk.Say(said);
    }

    /// <summary>Whether every word is in what is known of a source.</summary>
    public static bool Fits(BibliographySource source, SourceFields about, string[] words)
    {
        var all = $"{source.Key} {about.Authors} {about.Year} {about.Title} {about.Journal}";
        return words.All(word => all.Contains(word, StringComparison.CurrentCultureIgnoreCase));
    }

    public void Edit(BibliographySource? source)
    {
        (editing, pasted) = (source?.SourceId ?? Guid.Empty, null);
        fields = source is null ? Empty : References.Describe(source.Csl);
        (link, found) = ("", null);
        forms++;
        desk.Say(desk.Message);
    }

    public async Task SaveAsync(SourceFields changed)
    {
        var known = desk.Workspace.Sources.FirstOrDefault(s => s.SourceId == editing);
        if (!References.IsDate(changed.Accessed.Trim()))
        {
            desk.Say("Write the day accessed as 2026-03-05, or only a month or a year.");
            return;
        }

        if (References.With(found ?? known?.Csl, changed) is not { } csl)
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

    /// <summary>Fills the form from arXiv. Nothing is saved until the writer saves it.</summary>
    public async Task FillFromArxivAsync()
    {
        if (looking)
        {
            return;
        }

        if (Arxiv.Id(link) is not { } id)
        {
            desk.Say("Give an arXiv link, such as https://arxiv.org/abs/2101.00001, or its identifier.");
            return;
        }

        var (form, source) = (forms, editing);
        looking = true;
        desk.Say("Asking arXiv\u2026");
        try
        {
            var (csl, problem) = await desk.Workspace.LookUpArxivAsync(id);
            // An answer for a form that has been closed or replaced is dropped.
            if (form != forms || source != editing)
            {
                return;
            }

            if (csl is null)
            {
                desk.Say(problem!);
                return;
            }

            var known = desk.Workspace.Sources.FirstOrDefault(s => s.SourceId == editing);
            var about = References.Describe(csl);
            var key = fields.Key.Length > 0 ? fields.Key : Free(about.Key);
            // What a source already holds stays, unless arXiv says otherwise.
            found = Arxiv.Over(known?.Csl, csl);
            fields = References.Describe(found) with { Key = key };
            forms++;
            desk.Say("Filled in from arXiv. Check it, then save the source.");
        }
        finally
        {
            looking = false;
        }
    }

    /// <summary>A key no other source has: a letter is added until it is free.</summary>
    private string Free(string key)
    {
        var taken = desk.Workspace.Sources.Select(s => s.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var free = key;
        for (var letter = 'a'; taken.Contains(free); letter++)
        {
            free = letter <= 'z' ? $"{key}{letter}" : $"{key}-{taken.Count}{letter}";
        }

        return free;
    }

    /// <summary>Set by the window: whether the open document is edited as an outline.</summary>
    public Func<bool> Outlined { get; set; } = () => false;

    public void Cite(string key)
    {
        // The caret of the Markdown editor is hidden there, so the citation would land where nobody looks.
        if (Outlined())
        {
            desk.Say("In an outline, type [@ where the citation goes.");
            return;
        }

        if (desk.Document is not { } document)
        {
            desk.Say("Open a document first.");
            return;
        }

        var done = desk.Workspace.InsertCitation(
            document, desk.Pane!.Controller.Selection.Active.Offset, key, Locator);
        desk.Say(done ? $"Cited {key}." : "Not cited. A page is a number or a range.");
    }

    public async Task ImportAsync()
    {
        if (await desk.Picker.OpenFileAsync("Import sources", "BibTeX or CSL-JSON", "bib;json") is { } path)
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

    /// <summary>The boxes of the source being changed, or nothing when none is.</summary>
    public IEnumerable<Blob> Form()
    {
        var items = new List<Blob>();
        if (pasted is not null)
        {
            items.Add(Kit.Area(new TextArea(pasted, value => pasted = value, "@article{key, \u2026}")
            {
                Key = $"bibtex {forms}", Label = "BibTeX", MinimumRows = 6, MaximumRows = 16,
            }));
            items.Add(Kit.Line(
                Kit.Press(desk, "Add sources", AddPastedAsync, Goo.Widgets.ButtonVariant.Primary),
                Kit.Press(desk, "Cancel", () =>
                {
                    pasted = null;
                    desk.Say(desk.Message);
                })));
        }

        if (editing is not { } id)
        {
            return items;
        }

        items.Add(Kit.Field(link, value => link = value, "arXiv link or ID", "https://arxiv.org/abs/2101.00001"));
        items.Add(Kit.Line(Kit.Press(desk, "Fill from arXiv", FillFromArxivAsync)));
        items.Add(Kit.Muted("Sends only the identifier to arxiv.org, and only when you press."));
        items.Add(Kit.Field(fields.Key, value => fields = fields with { Key = value }, "Key", "smith2020"));
        // A type from an imported file that is not listed stays choosable.
        var types = Types.Any(t => t.Value == fields.Type) ? Types : [.. Types, (fields.Type, fields.Type)];
        items.Add(Kit.Choose("Type", types, fields.Type, value =>
        {
            fields = fields with { Type = value };
            desk.Say(desk.Message);
        }));
        items.Add(Kit.Field(fields.Title, value => fields = fields with { Title = value }, "Title", ""));
        items.Add(Kit.Area(new TextArea(fields.Authors, value => fields = fields with { Authors = value }, "Family, Given")
        {
            Key = $"authors {forms}", Label = "Authors", MinimumRows = 2, MaximumRows = 8,
        }));
        items.Add(Kit.Muted("One to a line, as Family, Given."));
        items.Add(Kit.Field(fields.Year, value => fields = fields with { Year = value }, "Year", ""));
        items.Add(Kit.Field(fields.Journal, value => fields = fields with { Journal = value }, "Journal or book title", ""));
        items.Add(Kit.Field(fields.Volume, value => fields = fields with { Volume = value }, "Volume", ""));
        items.Add(Kit.Field(fields.Pages, value => fields = fields with { Pages = value }, "Pages", "101-118"));
        items.Add(Kit.Field(fields.Doi, value => fields = fields with { Doi = value }, "DOI", "10.1000/xyz"));
        items.Add(Kit.Field(fields.Url, value => fields = fields with { Url = value }, "Address", "https://example.org/post"));
        items.Add(Kit.Field(fields.Accessed, value => fields = fields with { Accessed = value }, "Accessed", "2026-03-05"));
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

        return items;
    }

    /// <summary>Set by the window: opens the page that lists every source, with one of them chosen or none.</summary>
    public Action<Guid?> ShowAll { get; set; } = _ => { };

    private (string Text, IReadOnlyList<string> Keys) cited = ("", []);

    /// <summary>The keys the open document cites, in the order they first appear.</summary>
    private IReadOnlyList<string> CitedHere()
    {
        var text = desk.Document is { } open ? desk.Workspace.Current(open) : "";
        // The panel is built often, and the text is read only when it has changed.
        if (!ReferenceEquals(text, cited.Text))
        {
            cited = (text, !text.Contains('@') ? [] : [.. Markdig.Syntax.MarkdownObjectExtensions.Descendants(Larik.Markdown.LarikMarkdown.Parse(text))
                .OfType<Larik.Markdown.CitationInline>().SelectMany(c => c.Items).Select(item => item.Id).Distinct(StringComparer.Ordinal)]);
        }

        return cited.Keys;
    }

    public IEnumerable<Blob> Items()
    {
        var items = new List<Blob>
        {
            Kit.Line(
                Kit.Press(desk, "All sources", () => ShowAll(null)),
                Kit.Press(desk, "Paste BibTeX", Paste), Kit.Press(desk, "Import…", ImportAsync)),
        };
        items.AddRange(Form());

        var keys = CitedHere();
        items.Add(Kit.Muted(keys.Count == 0 ? "This document cites no source." : "Cited in this document"));
        var known = desk.Workspace.Sources.ToDictionary(s => s.Key, StringComparer.Ordinal);
        foreach (var key in keys)
        {
            if (!known.TryGetValue(key, out var source))
            {
                items.Add(Kit.Muted($"{key}: there is no source with this key."));
                continue;
            }

            var about = References.Describe(source.Csl);
            var authors = about.Authors.Split('\n');
            var by = authors[0].Split(',')[0] + (authors.Length > 1 ? " et al." : "");
            var row = Kit.Pick($"{by} {about.Year} {about.Title}".Trim() is { Length: > 0 } words ? words : key, key, () => ShowAll(source.SourceId));
            row.AccessibilityName = $"Open source {key}";
            items.Add(row);
        }

        items.Add(Kit.Setting(
            desk.Workspace.Style is { } style ? $"Style: {Path.GetFileName(style)}" : "No citation style, needed to export citations",
            Kit.Press(desk, "Choose…", StyleAsync)));

        return [Kit.Muted("Cited by key, formatted when exporting."), .. items];
    }
}
