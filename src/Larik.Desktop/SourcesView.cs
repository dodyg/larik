using Goo;
using Goo.Widgets;
using Larik.Contracts;
using Larik.Publishing;

namespace Larik.Desktop;

/// <summary>Every source of the project on one page: looked through, sorted and read in full.</summary>
internal sealed class SourcesView(Desk desk, ReferenceView references, Action changed)
{
    /// <summary>More than this are found by searching.</summary>
    private const int Most = 500;

    private string query = "";
    private string order = "author";
    private Guid? chosen;

    /// <summary>The box the list is narrowed with.</summary>
    public ElementHandle Field { get; } = new();

    /// <summary>Set by the window: leaves the page for the text.</summary>
    public Action Back { get; set; } = () => { };

    /// <summary>Shows all of one source.</summary>
    public void Choose(Guid source)
    {
        (query, chosen) = ("", source);
        changed();
    }

    private static string Surname(SourceFields about) => about.Authors.Split('\n')[0].Split(',')[0];

    private IEnumerable<(BibliographySource Source, SourceFields About)> Found()
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = desk.Workspace.Sources.Select(source => (Source: source, About: References.Describe(source.Csl)))
            .Where(s => ReferenceView.Fits(s.Source, s.About, words));
        var compare = StringComparer.CurrentCultureIgnoreCase;
        return order switch
        {
            "year" => found.OrderBy(s => s.About.Year, compare).ThenBy(s => Surname(s.About), compare),
            "key" => found.OrderBy(s => s.Source.Key, compare),
            _ => found.OrderBy(s => Surname(s.About), compare).ThenBy(s => s.About.Year, compare),
        };
    }

    public Blob View()
    {
        var found = Found().ToList();
        var rows = found.Take(Most).Select(s =>
        {
            var (source, about) = s;
            var by = Surname(about) + (about.Authors.Contains('\n') ? " et al." : "");
            var row = Kit.Pick($"{by} {about.Year} {about.Title}".Trim() is { Length: > 0 } words ? words : source.Key,
                source.Key, () =>
                {
                    chosen = source.SourceId;
                    changed();
                }, marked: source.SourceId == chosen);
            row.AccessibilityName = $"Source {source.Key}";
            return (Blob)row;
        }).ToList();
        if (found.Count > Most)
        {
            rows.Add(Kit.Muted($"{found.Count - Most} more. Search to narrow the list."));
        }
        else if (found.Count == 0)
        {
            rows.Add(Kit.Muted(desk.Workspace.Sources.Count == 0 ? "This project has no source yet." : "No source fits."));
        }

        var list = Kit.Scroll(rows);
        (list.FlexGrow, list.FlexBasis, list.MinWidth) = (1, 0, 0);

        var head = new Column(
            Kit.Line(
                Kit.Strong("Sources", 20),
                new Column { FlexGrow = 1 },
                Kit.Press(desk, "New source", () => references.Edit(null)),
                Kit.Press(desk, "Import\u2026", references.ImportAsync),
                Kit.Press(desk, "Paste BibTeX", references.Paste),
                Kit.Press(desk, "Export\u2026", references.ExportAsync, ButtonVariant.Ghost),
                Kit.Press(desk, "Back to the text", Back, ButtonVariant.Ghost)),
            Kit.Search(query, value =>
            {
                query = value;
                changed();
            }, () => { }, _ => false, Field, "Key, author, year or title", "Find a source"),
            new ToggleGroup(
                [
                    new ToggleOption("author", "By author", null!, false), new ToggleOption("year", "By year", null!, false),
                    new ToggleOption("key", "By key", null!, false),
                ], order,
                by =>
                {
                    order = by;
                    changed();
                })
            {
                Density = Density.Compact, AccessibilityName = "Sort by",
            })
        {
            Gap = 8, Padding = new Edges(14, 14), FlexShrink = 0,
        };

        var aside = Kit.Scroll(Detail());
        (aside.Width, aside.FlexShrink, aside.Padding, aside.Gap) = (Look.Size(380), 0, new Edges(14, 14), 6);

        return new Column(head, new Row(list, aside) { FlexGrow = 1, FlexBasis = 0, MinHeight = 0 })
        {
            FlexGrow = 1, FlexBasis = 0, MinWidth = 0, MinHeight = 0, Key = "sources",
        };
    }

    private List<Blob> Detail()
    {
        if (references.Editing)
        {
            return [.. references.Form()];
        }

        if (desk.Workspace.Sources.FirstOrDefault(s => s.SourceId == chosen) is not { } source)
        {
            return [Kit.Muted("Choose a source to see all of it.")];
        }

        var rows = new List<Blob> { Kit.Strong(source.Key) };
        foreach (var (name, value) in References.Fields(source.Csl))
        {
            rows.Add(Kit.Muted(name));
            rows.Add(Kit.Label(value));
        }

        rows.Add(Kit.Field(references.Locator, value => references.Locator = value, "Page", "14 or 14-16"));
        rows.Add(Kit.Line(
            Kit.Press(desk, "Cite", () =>
            {
                references.Cite(source.Key);
                Back();
            }, ButtonVariant.Primary),
            Kit.Press(desk, "Edit", () => references.Edit(source)),
            Kit.Press(desk, "Remove", async () => desk.Report(await desk.Workspace.RemoveSourceAsync(source.SourceId), "Removed."), ButtonVariant.Ghost)));

        var citing = desk.Workspace.Citing(source.Key);
        rows.Add(Kit.Muted(citing.Count == 0 ? "No document cites it." : "Cited in"));
        foreach (var document in citing)
        {
            var pick = Kit.Pick(document.Path, null, () =>
            {
                Back();
                desk.Select(document.NodeId);
            });
            pick.AccessibilityName = $"Cited in {document.Path}";
            rows.Add(pick);
        }

        return rows;
    }
}
