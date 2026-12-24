using System.Globalization;
using Goo;
using Goo.Widgets;
using Larik.Contracts;
using Larik.Markdown;
using Larik.Plugin.Abstractions;

namespace Larik.Desktop;

internal sealed partial class Workspace
{
    private const int KnownValueLimit = 500;

    private readonly Dictionary<Guid, (string Text, IReadOnlyList<MetadataField> Fields)> headers = [];

    /// <summary>The fields modules add to a document. Only scenes have them: Research has no point of view.</summary>
    public IReadOnlyList<FieldContribution> SceneFields(Guid documentId) =>
        Modules.Fields is { Count: > 0 } fields && InManuscript().Any(n => n.NodeId == documentId) ? fields : [];

    private IEnumerable<NodeSnapshot> InManuscript()
    {
        var inside = new HashSet<Guid> { ManuscriptId };
        // A folder comes before what it holds.
        return Nodes.Where(n => inside.Contains(n.ParentId) && (n.Kind == NodeKinds.Document || inside.Add(n.NodeId)))
            .Where(n => n.Kind == NodeKinds.Document);
    }

    /// <summary>What a document says in a field now, saved or not.</summary>
    public IReadOnlyList<string> FieldValues(Guid documentId, FieldContribution field)
    {
        var text = Current(documentId);
        if (!headers.TryGetValue(documentId, out var known) || known.Text != text)
        {
            headers[documentId] = known = (text, Header(text));
        }

        var values = known.Fields.FirstOrDefault(f => f.Key == field.Key)?.Values ?? [];
        return Clean(field, values);
    }

    /// <summary>Values as they are written and compared: several can also stand with commas between them.</summary>
    public static IReadOnlyList<string> Clean(FieldContribution field, IEnumerable<string> values) =>
    [
        .. values.SelectMany(v => field.Kind == FieldKind.Many ? v.Split(',') : [v])
            .Select(v => v.Trim()).Where(v => v.Length > 0).Distinct(StringComparer.Ordinal),
    ];

    /// <summary>The fields at the top. Only that part is read, so that a long text costs nothing.</summary>
    private static IReadOnlyList<MetadataField> Header(string text)
    {
        var start = text.StartsWith('\uFEFF') ? 1 : 0;
        if (string.CompareOrdinal(text, start, "---", 0, 3) != 0)
        {
            return [];
        }

        for (var line = text.IndexOf('\n', start) + 1; line > 0; line = text.IndexOf('\n', line) + 1)
        {
            var end = text.IndexOf('\n', line);
            if (text.AsSpan(line, (end < 0 ? text.Length : end) - line).TrimEnd('\r') is "---")
            {
                return Metadata.Read(text[..(end < 0 ? text.Length : end + 1)])
                    .FirstOrDefault(b => b.Scope == MetadataScope.Document && b.Problem is null)?.Fields ?? [];
            }
        }

        return [];
    }

    /// <summary>What can be chosen for a field: what scenes say already and what its module suggests.</summary>
    public IReadOnlyList<string> KnownValues(FieldContribution field)
    {
        if (field.Kind == FieldKind.Order)
        {
            return [];
        }

        var suggested = field.Suggest is { } suggest
            ? outputs!.Latest<IReadOnlyList<string>>(field, "", session.State.Version, () => [.. suggest().Take(KnownValueLimit).Where(ProposalLimits.IsTitle)], [])
            : null;
        return
        [
            .. InManuscript().SelectMany(n => FieldValues(n.NodeId, field)).Concat(Clean(field, suggested ?? []))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.CurrentCultureIgnoreCase),
        ];
    }
}

/// <summary>Which scenes the outline shows, and in which order.</summary>
internal sealed class OutlineChoice
{
    /// <summary>Chooses the scenes that say nothing. No value can be this.</summary>
    public const string Missing = "\0missing";

    private readonly Dictionary<string, string> chosen = [];

    /// <summary>The field whose order is used, or null for the order of the binder.</summary>
    public string? OrderBy { get; set; }

    public string? Chosen(string key) => chosen.GetValueOrDefault(key);

    public void Choose(string key, string? value)
    {
        chosen.Remove(key);
        if (value is not null)
        {
            chosen[key] = value;
        }
    }

    public void Clear()
    {
        chosen.Clear();
        OrderBy = null;
    }

    /// <summary>Whether anything is chosen that a module still offers.</summary>
    public bool Applies(Workspace workspace) => Filters(workspace).Count > 0 || Order(workspace) is not null;

    private List<(FieldContribution Field, string Value)> Filters(Workspace workspace) =>
        [.. workspace.Modules.Fields.Where(f => f.Kind != FieldKind.Order && chosen.ContainsKey(f.Key)).Select(f => (f, chosen[f.Key]))];

    private FieldContribution? Order(Workspace workspace) =>
        workspace.Modules.Fields.FirstOrDefault(f => f.Kind == FieldKind.Order && f.Key == OrderBy);

    /// <summary>
    /// The whole outline when nothing is chosen. Else the scenes that fit, inside their folders or, in
    /// the order of a field, one after the other with those that say nothing last.
    /// </summary>
    public IReadOnlyList<OutlineRow> Apply(Workspace workspace)
    {
        var rows = workspace.Outline().Rows;
        var (filters, order) = (Filters(workspace), Order(workspace));
        if (filters.Count == 0 && order is null)
        {
            return rows;
        }

        var parents = new Dictionary<Guid, Guid>();
        var scenes = new List<OutlineRow>();
        foreach (var row in rows.Where(row => row.ParentId == workspace.ManuscriptId || parents.ContainsKey(row.ParentId)))
        {
            parents[row.NodeId] = row.ParentId;
            if (row.Kind == NodeKinds.Document && filters.TrueForAll(filter => Fits(workspace.FieldValues(row.NodeId, filter.Field), filter.Value)))
            {
                scenes.Add(row);
            }
        }

        if (order is not null)
        {
            // Sorting keeps the order of the binder among equals.
            return
            [
                .. scenes.Select(row => (Row: row with { Level = 1 }, When: workspace.FieldValues(row.NodeId, order).FirstOrDefault()))
                    .OrderBy(scene => scene.When is null).ThenBy(scene => scene.When ?? "", Comparer<string>.Create(StoryOrder.Compare))
                    .Select(scene => scene.Row),
            ];
        }

        var kept = new HashSet<Guid>();
        foreach (var scene in scenes)
        {
            for (var id = scene.NodeId; parents.TryGetValue(id, out var parent) && kept.Add(id); id = parent)
            {
            }
        }

        return [.. rows.Where(row => kept.Contains(row.NodeId))];
    }

    private static bool Fits(IReadOnlyList<string> values, string wanted) =>
        wanted == Missing ? values.Count == 0 : values.Contains(wanted, StringComparer.Ordinal);
}

/// <summary>
/// Orders story dates without knowing a calendar: text as text and numbers as numbers, so that Day 3
/// comes before Day 12 and years, months and days sort when they are written in that order.
/// </summary>
internal static class StoryOrder
{
    public static int Compare(string first, string second)
    {
        var (i, j) = (0, 0);
        while (i < first.Length && j < second.Length)
        {
            var order = (char.IsDigit(first[i]), char.IsDigit(second[j])) switch
            {
                (true, true) => Numbers(Number(first, ref i), Number(second, ref j)),
                (true, false) => -1,
                (false, true) => 1,
                _ => char.ToUpperInvariant(first[i++]).CompareTo(char.ToUpperInvariant(second[j++])),
            };
            if (order != 0)
            {
                return order;
            }
        }

        return (first.Length - i).CompareTo(second.Length - j);
    }

    private static int Numbers(string first, string second) =>
        first.Length != second.Length ? first.Length.CompareTo(second.Length) : string.CompareOrdinal(first, second);

    /// <summary>The digits from here on, of any script and however many, without zeros in front.</summary>
    private static string Number(string text, ref int at)
    {
        var start = at;
        while (at < text.Length && char.IsDigit(text[at]))
        {
            at++;
        }

        return string.Concat(text[start..at].Select(c => (char)('0' + CharUnicodeInfo.GetDecimalDigitValue(c)))).TrimStart('0');
    }
}

/// <summary>The boxes for what modules want to know about a scene.</summary>
internal static class PlannedFields
{
    public static IReadOnlyList<Blob> For(Desk desk)
    {
        if (desk.Document is not { } open || desk.Inspector is not { } inspector
            || desk.Workspace.SceneFields(open) is not { Count: > 0 } fields)
        {
            return [];
        }

        return [new Column(desk.Folds.Show("Scene plan", null, true, () => [.. fields.Select(field => Box(desk, inspector, open, field))])) { FlexShrink = 0 }];
    }

    private static Blob Box(Desk desk, Inspector inspector, Guid document, FieldContribution field)
    {
        var values = desk.Workspace.FieldValues(document, field);
        void Set(IEnumerable<string> chosen)
        {
            inspector.SetField(field.Key, [.. chosen]);
            desk.Say(inspector.Message);
        }

        if (field.Kind == FieldKind.Order)
        {
            void Keep()
            {
                if (inspector.Typed.Remove(field.Key, out var typed))
                {
                    Set([typed]);
                }
            }

            return new Column(new TextField(
                inspector.Typed.GetValueOrDefault(field.Key) ?? values.FirstOrDefault() ?? "", text => inspector.Typed[field.Key] = text, field.Hint)
            {
                Label = field.Title, Density = Density.Compact, OnSubmit = _ => Keep(),
            })
            {
                // After the click that left the box, which would lose its focus to a redraw.
                FlexShrink = 0, OnBlur = _ => desk.Workspace.Ui.Post(Keep),
            };
        }

        SelectionItem[] items = [.. desk.Workspace.KnownValues(field).Union(values).Select(value => new SelectionItem(value, value, null!, false))];
        return field.Kind == FieldKind.Many
            ? new ComboBox(items, values, Set, "None")
            {
                Label = field.Title, Density = Density.Compact, Searchable = true, SearchPlaceholder = "Find or type a new one",
                AllowFreeText = true, OnCreate = made => Set([.. values, made]), Clearable = true,
            }
            : new ComboBox(items, values.FirstOrDefault()!, value => Set([value ?? ""]), "None")
            {
                Label = field.Title, Density = Density.Compact, Searchable = true, SearchPlaceholder = "Find or type a new one",
                AllowFreeText = true, OnCreate = made => Set([made]), Clearable = true,
            };
    }
}
