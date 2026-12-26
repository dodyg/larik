using Goo;
using Goo.Widgets;
using Larik.Contracts;
using Larik.Markdown;
using Larik.Plugin.Abstractions;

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
    /// <param name="open">Opens a scene to write in it.</param>
    public static Blob Build(Workspace workspace, Action changed, OutlineChoice choice, Action<Guid> open)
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
        var (chosen, some) = (choice.Apply(workspace), choice.Applies(workspace));
        var shown = chosen.Where(row => row.Kind == NodeKinds.Document).ToList();
        var words = shown.Sum(row => row.Own.Body);
        var fields = workspace.Modules.Fields;
        var rows = new List<Blob>
        {
            new Row(
                Kit.Strong("Overview", 20),
                Kit.Muted(some
                    ? $"{(shown.Count == 1 ? "1 scene" : $"{shown.Count:N0} scenes")}, {(words == 1 ? "1 word" : $"{words:N0} words")}"
                    : $"{outline.Manuscript.Body:N0} words, {outline.Manuscript.Footnotes:N0} in notes"))
            {
                Gap = 12,
                Padding = new Edges(0, 12, 12, 12),
                AlignItems = AlignItems.Baseline,
                FlexShrink = 0,
            },
            fields.Count > 0 ? Choices(workspace, changed, choice, some) : new Column(),
            Line(
                Kit.Muted("Title"), Kit.Muted("Status"), Kit.Muted("Words"), Kit.Muted("Target"),
                Kit.Muted("In manuscript"), Kit.Muted("Order")),
        };
        foreach (var row in chosen)
        {
            var folder = row.Kind == NodeKinds.Folder;
            var name = new List<Blob> { folder ? Kit.Strong(row.Title) : Kit.Label(row.Title) };
            if (row.Details.Synopsis.Length > 0)
            {
                name.Add(Kit.Muted(row.Details.Synopsis));
            }

            var plan = folder ? "" : string.Join(" \u00B7 ", fields
                .Select(field => string.Join(", ", workspace.FieldValues(row.NodeId, field))).Where(said => said.Length > 0));
            if (plan.Length > 0)
            {
                name.Add(Kit.Muted(plan));
            }

            Blob text = new Column([.. name]) { FlexGrow = 1, FlexBasis = 0, MinWidth = 0, Gap = 2 };
            var line = Line(
                new Row(
                    Look.Draw(folder ? Icon.Folder : Icon.Document),
                    folder ? text : new Button(() => open(row.NodeId), new Row(text))
                    {
                        FlexGrow = 1, FlexBasis = 0, MinWidth = 0, AlignItems = AlignItems.Stretch, BackgroundColor = Color.Transparent,
                    })
                {
                    Gap = 8,
                    FlexGrow = 1,
                    PaddingStart = 20 * (row.Level - 1),
                    AlignItems = AlignItems.Center,
                },
                Kit.Label(row.Details.Status),
                Kit.Label(some && folder ? "" : $"{row.Total.Body:N0}"),
                Kit.Label(row.Details.Target > 0 ? $"{row.Details.Target:N0}" : ""),
                new Checkbox(
                    !row.Details.Excluded,
                    on => Then(() => workspace.SetDetails(row.NodeId, row.Details with { Excluded = !on }))(),
                    null!)
                {
                    AccessibilityName = $"{row.Title} in the manuscript",
                },
                // Next to scenes that are not shown, a move would seem to do nothing.
                some ? new Row() : new Row(
                    Kit.Picture(Icon.Up, $"Move {row.Title} up", Then(() => workspace.MoveBy(row.NodeId, -1))),
                    Kit.Picture(Icon.Down, $"Move {row.Title} down", Then(() => workspace.MoveBy(row.NodeId, 1)))));
            line.HoverStyle = new Style { BackgroundColor = Look.Panel };
            line.Key = row.NodeId.ToString("N");
            rows.Add(line);
        }

        if (some && shown.Count == 0)
        {
            rows.Add(new Column(Kit.Muted("No scene fits this choice.")) { Padding = 12, FlexShrink = 0 });
        }

        var page = Kit.Scroll(rows);
        page.Padding = new Edges(24, 28);
        return page;
    }

    private const string All = "\0all";

    /// <summary>What to show by the fields of modules, and the order to show it in.</summary>
    private static Blob Choices(Workspace workspace, Action changed, OutlineChoice choice, bool some)
    {
        Blob Filter(FieldContribution field)
        {
            var now = choice.Chosen(field.Key);
            var known = workspace.KnownValues(field).ToList();
            if (now is not null and not OutlineChoice.Missing && !known.Contains(now))
            {
                known.Add(now);
            }

            SelectionItem[] items =
            [
                new(All, "All", null!, false),
                .. known.Select(value => new SelectionItem(value, value, null!, false)),
                new(OutlineChoice.Missing, "Not set", null!, false),
            ];
            return new Column(new ComboBox(items, now ?? All, id =>
            {
                choice.Choose(field.Key, id is null or All ? null : id);
                changed();
            })
            {
                Label = field.Title, Density = Density.Compact, Searchable = known.Count > 8,
            })
            {
                Width = 210, FlexShrink = 0,
            };
        }

        var fields = workspace.Modules.Fields;
        var controls = fields.Where(f => f.Kind != FieldKind.Order).Select(Filter).ToList();
        var orders = fields.Where(f => f.Kind == FieldKind.Order).ToList();
        if (orders.Count > 0)
        {
            controls.Add(new Column(
                Kit.Muted("Order"),
                new ToggleGroup(
                    [new ToggleOption(All, "Binder", null!, false), .. orders.Select(f => new ToggleOption(f.Key, f.Title, null!, false))],
                    orders.Exists(f => f.Key == choice.OrderBy) ? choice.OrderBy! : All,
                    id =>
                    {
                        choice.OrderBy = id == All ? null : id;
                        changed();
                    })
                {
                    Density = Density.Compact, AccessibilityName = "Order of the overview",
                })
            {
                Gap = 6, FlexShrink = 0,
            });
        }

        if (some)
        {
            controls.Add(Kit.Press("Show all", () =>
            {
                choice.Clear();
                changed();
            }, ButtonVariant.Ghost));
        }

        return new Row([.. controls])
        {
            Gap = 12, Padding = new Edges(0, 12, 12, 12), AlignItems = AlignItems.End, FlexWrap = FlexWrap.Wrap, FlexShrink = 0,
        };
    }
}
