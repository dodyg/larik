using Goo;
using Larik.Contracts;
using Larik.Editor;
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

/// <summary>The outline as a list with keyboard reachable reorder and inclusion buttons.</summary>
internal static class OutlineView
{
    public static Blob Build(Workspace workspace, EditorTheme theme, Action changed)
    {
        Blob Label(string text) => new Text(text) { Color = theme.Body };

        Blob Press(string text, Action action) => new Button(
            () =>
            {
                action();
                changed();
            },
            Label(text))
        {
            Padding = 4,
            BorderRadius = 4,
        };

        var outline = workspace.Outline();
        var rows = new List<Blob> { Label($"{outline.Manuscript.Body} words, {outline.Manuscript.Footnotes} in notes") };
        foreach (var row in outline.Rows)
        {
            rows.Add(new Row(
                Label($"{new string(' ', 4 * (row.Level - 1))}{row.Title}  {row.Details.Status}  {row.Total.Body}"),
                Press("Up", () => workspace.MoveBy(row.NodeId, -1)),
                Press("Down", () => workspace.MoveBy(row.NodeId, 1)),
                Press(row.Details.Excluded ? "Include" : "Exclude",
                    () => workspace.SetDetails(row.NodeId, row.Details with { Excluded = !row.Details.Excluded })))
            {
                Gap = 8,
            });
        }

        return new Column([.. rows]) { Gap = 2, Padding = 8, FlexGrow = 1 };
    }
}
