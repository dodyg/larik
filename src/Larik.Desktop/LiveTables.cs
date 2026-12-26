using Goo;
using Goo.Widgets;
using Larik.Contracts;
using Larik.Plugin.Abstractions;
using Larik.Scripting.Editor;

namespace Larik.Desktop;

/// <summary>Shows the query blocks of a note as tables. It adds nothing through the plugin host.</summary>
internal sealed class TablesModule() : BundledModule(Id, Help)
{
    public const string Id = "dev.larik.live-tables";

    private const string Help = """
        Shows lists of your manuscript as tables. Write a block like this in a research note, and the table appears in the side panel under Modules, Live tables:

        ~~~
        ```query
        FROM manuscript
        WHERE status = "Draft"
        ORDER BY wordCount ASC
        SELECT title, wordCount
        ```
        ~~~

        - The fields are `title`, `status`, `wordCount` and `target`.
        - `WHERE` and `ORDER BY` can be left out. Put `AND` between several conditions.
        - Compare with `=`, `!=`, `<`, `>`, `<=` or `>=`. Texts can also use `contains`.

        The table follows the project as it changes. It is never written into your note or an export.
        """;

    protected override void Register(IPluginContext context)
    {
    }
}

internal sealed partial class Workspace
{
    private ResearchQueries? queries;

    /// <summary>The tables of a note as saved, or null when something newer came in between.</summary>
    public Task<IReadOnlyList<LiveTable>?> TablesAsync(Guid note)
    {
        var asked = queries ??= new(session);
        return AwayAsync(() => asked.RunAsync(note));
    }
}

/// <summary>
/// The tables of the open document's query blocks. They follow the project and are written nowhere, so
/// neither the note nor an export ever holds a result.
/// </summary>
internal sealed class TablesView(Desk desk)
{
    private const int Shown = 200;

    private const string Example = "```query\nFROM manuscript\nWHERE status = \"Draft\"\nORDER BY wordCount ASC\nSELECT title, wordCount\n```";

    private (Guid Document, long Version)? asked;
    private (Guid Document, IReadOnlyList<LiveTable> Tables)? made;

    /// <summary>The tables of the open document, the older ones while newer are made, or null before the first.</summary>
    public IReadOnlyList<LiveTable>? Current => made is { } done && done.Document == desk.Document ? done.Tables : null;

    /// <summary>Asks for the tables again when the project has moved on.</summary>
    public void Follow()
    {
        if (desk.Document is not { } document || asked == (document, desk.Workspace.Version))
        {
            return;
        }

        asked = (document, desk.Workspace.Version);
        _ = Kit.Run(desk, async () =>
        {
            if (await desk.Workspace.TablesAsync(document) is { } tables)
            {
                made = (document, tables);
            }

            // Overtaken: the redraw asks for the newer one.
            desk.Say(desk.Message);
        });
    }

    public IEnumerable<Blob> Items()
    {
        Follow();
        if (Current is not { } tables)
        {
            yield return Kit.Muted(desk.Document is null ? "Open a document first." : "Working\u2026");
            yield break;
        }

        if (tables.Count == 0)
        {
            yield return Kit.Muted("Write a block like this in a research note, and its table is shown here:");
            yield return Kit.Card(Kit.Label(Example));
            yield break;
        }

        foreach (var table in tables)
        {
            yield return Kit.Muted($"Line {table.Block.Line}");
            if (table.Table.Error is { } error)
            {
                yield return Kit.Label($"Not shown. Line {table.Block.Line + table.Table.Line}: {error}");
                continue;
            }

            yield return Draw(table.Table);
        }
    }

    private Blob Draw(QueryTable table)
    {
        var rows = new List<Blob> { Grid(table.Columns, heading: true) };
        foreach (var (index, row) in table.Rows.Take(Shown).Index())
        {
            var id = index < table.Ids.Count ? table.Ids[index] : Guid.Empty;
            rows.Add(id == Guid.Empty
                ? Grid(row, heading: false)
                : new Button(() => desk.Select(id), Grid(row, heading: false))
                {
                    AlignItems = AlignItems.Stretch, FlexShrink = 0, BackgroundColor = Color.Transparent,
                    HoverStyle = new Style { BackgroundColor = Look.Border },
                });
        }

        if (table.Rows.Count == 0)
        {
            rows.Add(Kit.Muted("Nothing matches."));
        }

        if (table.Truncated || table.Rows.Count > Shown)
        {
            rows.Add(Kit.Muted("The rest is not shown."));
        }

        return new Column([.. rows]) { FlexShrink = 0, BorderWidth = 1, BorderColor = Look.Border, BorderRadius = 6 };
    }

    /// <summary>One row of cells of the same width.</summary>
    public static Blob Grid(IReadOnlyList<string> cells, bool heading) => new Row(
        [.. cells.Select(cell => new Column(heading ? Kit.Strong(cell) : Kit.Label(cell)) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0 })])
    {
        Gap = 8, Padding = new Edges(5, 8), FlexShrink = 0,
        BorderWidth = new Edges(0, 0, heading ? 1 : 0, 0), BorderColor = Look.Border,
    };
}
