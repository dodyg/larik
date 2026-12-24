using Goo;
using Goo.Widgets;
using Larik.Contracts;
using Larik.Markdown;

namespace Larik.Desktop;

/// <summary>One item as the binder, the cards, the outline and the inspector all show it.</summary>
/// <param name="Compiled">In the manuscript and not excluded by itself or a folder above it.</param>
/// <param name="Total">The item's words and, for a folder, those of everything compiled under it.</param>
internal sealed record OutlineRow(
    Guid NodeId,
    Guid ParentId,
    int Position,
    int Level,
    string Kind,
    string Title,
    NodeDetails Details,
    bool Compiled,
    Tally Own,
    Tally Total);

/// <summary>The one ordered model. Words of excluded and Research items are shown but not totalled.</summary>
internal sealed record Outline(IReadOnlyList<OutlineRow> Rows, Tally Manuscript, int Target)
{
    public static Outline Build(
        IReadOnlyList<NodeSnapshot> nodes, Guid manuscript, Guid research, Func<Guid, string> source, Counts counts, int target = 0)
    {
        var children = nodes.ToLookup(node => node.ParentId);
        var rows = new List<OutlineRow>();

        Tally Visit(Guid parent, int level, bool compiled)
        {
            var sum = Tally.None;
            foreach (var node in children[parent].OrderBy(node => node.Position))
            {
                var details = node.Details ?? NodeDetails.None;
                var included = compiled && !details.Excluded;
                var own = node.Kind == NodeKinds.Document ? counts.Of(node.NodeId, source(node.NodeId)) : Tally.None;
                var at = rows.Count;
                rows.Add(new(node.NodeId, parent, node.Position, level, node.Kind, node.Title, details, included, own, own));
                var total = own + Visit(node.NodeId, level + 1, included);
                rows[at] = rows[at] with { Total = total };

                // A folder that is left out still shows what it holds, and adds nothing above.
                if (included == compiled || !compiled)
                {
                    sum += total;
                }
            }

            return sum;
        }

        var written = Visit(manuscript, 1, compiled: true);
        Visit(research, 1, compiled: false);
        return new(rows, written, target);
    }

    public IReadOnlyList<OutlineRow> Cards(Guid folder) => [.. Rows.Where(row => row.ParentId == folder)];

    public OutlineRow Row(Guid id) => Rows.Single(row => row.NodeId == id);
}

/// <summary>The outline as a table with keyboard reachable reorder and inclusion controls.</summary>
internal static class OutlineView
{
    public static Blob Build(Workspace workspace, Action changed)
    {
        Action Then(Action action) => () =>
        {
            action();
            changed();
        };

        Blob Cell(double width, Blob content) => new Row(content) { Width = width, FlexShrink = 0, AlignItems = AlignItems.Center };

        Row Line(Blob title, Blob status, Blob words, Blob target, Blob included, Blob order) => new(
            new Row(title) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0, AlignItems = AlignItems.Center },
            Cell(120, status), Cell(80, words), Cell(80, target), Cell(110, included), Cell(64, order))
        {
            Gap = 12,
            Padding = new Edges(6, 12),
            AlignItems = AlignItems.Center,
            FlexShrink = 0,
            BorderWidth = new Edges(0, 0, 1, 0),
            BorderColor = Look.Border,
        };

        var outline = workspace.Outline();
        var rows = new List<Blob>
        {
            new Row(
                Kit.Strong("Outline", 20),
                Kit.Muted($"{outline.Manuscript.Body:N0} words, {outline.Manuscript.Footnotes:N0} in notes"))
            {
                Gap = 12,
                Padding = new Edges(0, 12, 12, 12),
                AlignItems = AlignItems.Baseline,
                FlexShrink = 0,
            },
            Line(
                Kit.Muted("Title"), Kit.Muted("Status"), Kit.Muted("Words"), Kit.Muted("Target"),
                Kit.Muted("In manuscript"), Kit.Muted("Order")),
        };
        foreach (var row in outline.Rows)
        {
            var folder = row.Kind == NodeKinds.Folder;
            var name = new List<Blob> { folder ? Kit.Strong(row.Title) : Kit.Label(row.Title) };
            if (row.Details.Synopsis.Length > 0)
            {
                name.Add(Kit.Muted(row.Details.Synopsis));
            }

            var line = Line(
                new Row(
                    Look.Draw(folder ? Icon.Folder : Icon.Document),
                    new Column([.. name]) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0, Gap = 2 })
                {
                    Gap = 8,
                    FlexGrow = 1,
                    PaddingStart = 20 * (row.Level - 1),
                    AlignItems = AlignItems.Center,
                },
                Kit.Label(row.Details.Status),
                Kit.Label($"{row.Total.Body:N0}"),
                Kit.Label(row.Details.Target > 0 ? $"{row.Details.Target:N0}" : ""),
                new Checkbox(
                    !row.Details.Excluded,
                    on => Then(() => workspace.SetDetails(row.NodeId, row.Details with { Excluded = !on }))(),
                    null!)
                {
                    AccessibilityName = $"{row.Title} in the manuscript",
                },
                new Row(
                    Kit.Picture(Icon.Up, $"Move {row.Title} up", Then(() => workspace.MoveBy(row.NodeId, -1))),
                    Kit.Picture(Icon.Down, $"Move {row.Title} down", Then(() => workspace.MoveBy(row.NodeId, 1)))));
            line.HoverStyle = new Style { BackgroundColor = Look.Panel };
            line.Key = row.NodeId.ToString("N");
            rows.Add(line);
        }

        var page = Kit.Scroll(rows);
        page.Padding = new Edges(24, 28);
        return page;
    }
}
