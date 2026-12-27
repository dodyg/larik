using Goo;
using Goo.Widgets;
using Larik.Contracts;

namespace Larik.Desktop;

/// <summary>Every image of the project on one page: looked through as pictures, narrowed, placed and removed.</summary>
internal sealed class ImagesView(Desk desk, LibraryView library, Action changed)
{
    /// <summary>How many pictures are added at a time, so that a large library opens quickly.</summary>
    public const int Step = 60;

    private string query = "";
    private string which = "all";
    private int shown = Step;
    private Guid? chosen;

    /// <summary>The box the pictures are narrowed with.</summary>
    public ElementHandle Field { get; } = new();

    /// <summary>Set by the window: leaves the page for the text.</summary>
    public Action Back { get; set; } = () => { };

    private void Narrow(string words, string kind)
    {
        (query, which, shown) = (words, kind, Step);
        changed();
    }

    public Blob View(Window? window)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var here = library.Placed.Select(p => p.Placement.AssetId!.Value).ToHashSet();
        var usages = library.Usages();
        var found = usages
            .Where(u => which switch { "here" => here.Contains(u.Asset.AssetId), "unused" => u.Uses.Count == 0, _ => true })
            .Where(u => words.All(w => $"{u.Asset.Title} {u.Asset.FileName} {u.Asset.Description} {string.Join(' ', u.Asset.Tags)}"
                .Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(u => u.Asset.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var cards = new Row([.. found.Take(shown).Select(u => Card(u.Asset, u.Uses.Count))])
        {
            FlexWrap = FlexWrap.Wrap, Gap = 10, FlexShrink = 0,
        };
        List<Blob> rows = [cards];
        if (found.Count > shown)
        {
            rows.Add(Kit.Line(
                Kit.Press($"Show more ({found.Count - shown})", () =>
                {
                    shown += Step;
                    changed();
                })));
        }
        else if (found.Count == 0)
        {
            rows.Add(Kit.Muted(usages.Count == 0 ? "This project has no image yet. Add one, paste it or drop files here." : "No image fits."));
        }

        var list = Kit.Scroll(rows);
        (list.FlexGrow, list.FlexBasis, list.MinWidth, list.Padding, list.Gap) = (1, 0, 0, new Edges(14, 14), 10);

        var head = new Column(
            Kit.Line(
                Kit.Strong("Images", 20),
                Kit.Muted(found.Count == usages.Count ? $"{usages.Count}" : $"{found.Count} of {usages.Count}"),
                new Column { FlexGrow = 1 },
                Kit.Press(desk, "Add from file\u2026", library.PickAsync),
                Kit.Press(desk, "Paste", () => window is null ? Task.CompletedTask : library.PasteAsync(window)),
                Kit.Press(desk, "Back to the text", Back, ButtonVariant.Ghost)),
            Kit.Search(query, value => Narrow(value, which), () => { }, _ => false, Field, "Title, file name or tag", "Find an image"),
            new ToggleGroup(
                [
                    new ToggleOption("all", "All", null!, false), new ToggleOption("here", "In this document", null!, false),
                    new ToggleOption("unused", "Not used", null!, false),
                ], which,
                kind => Narrow(query, kind))
            {
                Density = Density.Compact, AccessibilityName = "Which images",
            })
        {
            Gap = 8, Padding = new Edges(14, 14), FlexShrink = 0,
        };

        var aside = Kit.Scroll(Detail(usages));
        (aside.Width, aside.FlexShrink, aside.Padding, aside.Gap) = (Look.Size(380), 0, new Edges(14, 14), 6);

        return new Column(head, new Row(list, aside) { FlexGrow = 1, FlexBasis = 0, MinHeight = 0 })
        {
            FlexGrow = 1, FlexBasis = 0, MinWidth = 0, MinHeight = 0, Key = "images",
            DropTarget = library.Drop(),
        };
    }

    private Blob Card(AssetRecord asset, int uses) => new Button(
        () =>
        {
            chosen = asset.AssetId;
            library.Describe(asset.AssetId);
        },
        new Column(
            new Row(library.Thumbnail(asset, 160, 110)) { Height = 110, JustifyContent = JustifyContent.Center, AlignItems = AlignItems.Center },
            new Column(Kit.Label(asset.Title)) { Height = Look.Size(20), Overflow = Overflow.Hidden },
            Kit.Muted(uses == 0 ? "Not used" : uses == 1 ? "1 document" : $"{uses} documents"))
        {
            Gap = 4, Width = 160,
        })
    {
        Padding = 8,
        BorderWidth = 1,
        BorderRadius = 8,
        BorderColor = asset.AssetId == chosen ? Look.Body : Look.Border,
        BackgroundColor = asset.AssetId == chosen ? Look.Border : Color.Transparent,
        HoverStyle = new Style { BackgroundColor = Look.Border },
        FlexShrink = 0,
        AccessibilityName = $"Image {asset.Title}",
    };

    private List<Blob> Detail(IReadOnlyList<(AssetRecord Asset, IReadOnlyList<string> Uses)> usages)
    {
        if (usages.FirstOrDefault(u => u.Asset.AssetId == chosen) is not { Asset: { } asset } usage)
        {
            return [Kit.Muted("Choose an image to place or remove it.")];
        }

        var rows = new List<Blob> { Kit.Strong(asset.Title) };
        rows.Add(library.Illustration(asset.AssetId, Look.Size(350)) ?? Kit.Muted("(missing)"));
        rows.Add(Kit.Muted(asset.Width > 0 ? $"{asset.FileName}, {asset.Width} \u00d7 {asset.Height}" : asset.FileName));
        if (library.Describing == (asset.AssetId, null))
        {
            rows.Add(library.DescriptionForm("Place at the cursor", () =>
            {
                library.Insert(asset);
                Back();
            }));
        }
        else
        {
            rows.Add(Kit.Line(Kit.Press("Place", () => library.Describe(asset.AssetId), ButtonVariant.Primary)));
        }

        rows.Add(Kit.Line(Kit.Press(desk, "Remove", () => library.RequestRemove(asset), ButtonVariant.Ghost)));
        rows.Add(Kit.Muted(usage.Uses.Count == 0 ? "Not used" : "Used in " + string.Join(", ", usage.Uses)));
        return rows;
    }
}
