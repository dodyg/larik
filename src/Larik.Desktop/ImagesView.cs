using System.Globalization;
using Goo;
using Goo.Widgets;
using Larik.Assets;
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
        if (cropping is not null)
        {
            return CropView();
        }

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

        if (Cropping.Takes(asset.Format))
        {
            rows.Add(Kit.Line(Kit.Press(desk, "Crop", () => Crop(asset))));
        }

        rows.Add(Kit.Line(Kit.Press(desk, "Remove", () => library.RequestRemove(asset), ButtonVariant.Ghost)));
        rows.Add(Kit.Muted(usage.Uses.Count == 0 ? "Not used" : "Used in " + string.Join(", ", usage.Uses)));
        return rows;
    }

    /// <summary>The image a part is chosen on.</summary>
    private sealed record Cropped(AssetRecord Source, ImageSource Picture, int Width, int Height);

    private Cropped? cropping;

    /// <summary>The left, top, width and height of the part, as typed or dragged.</summary>
    private readonly string[] part = new string[4];

    private string shape = "free";

    /// <summary>Where a drag began, in pixels of the image, and the part as it was then when it is moved.</summary>
    private (double X, double Y, CropArea? Moving)? drag;

    /// <summary>Opens an image to take a part of it. A cropped copy opens what it was cut from, so that it is not saved twice.</summary>
    private void Crop(AssetRecord asset)
    {
        var (source, area) = (asset, (CropArea?)null);
        if (Cropping.Origin(asset.Tags) is { } origin
            && desk.Workspace.Assets.FirstOrDefault(a => a.AssetId == origin.Original) is { } original)
        {
            (source, area) = (original, origin.Area);
        }

        if (desk.Workspace.Original(source) is not { } bytes || Cropping.Preview(bytes) is not { } preview)
        {
            desk.Say("The original is missing or cannot be read.");
            return;
        }

        Close();
        (cropping, shape) = (new(source, ImageSource.FromBytes(preview.Png, default, default), preview.Width, preview.Height), "free");
        Set(area ?? new(0, 0, preview.Width, preview.Height));
        changed();
    }

    private void Close()
    {
        cropping?.Picture.Dispose();
        (cropping, drag) = (null, null);
    }

    private void Set(CropArea area)
    {
        int[] values = [area.X, area.Y, area.Width, area.Height];
        for (var i = 0; i < values.Length; i++)
        {
            part[i] = values[i].ToString(CultureInfo.CurrentCulture);
        }
    }

    /// <summary>The part, kept inside the image.</summary>
    private CropArea Area(Cropped image)
    {
        int Read(int i) => int.TryParse(part[i], CultureInfo.CurrentCulture, out var value) ? value : 0;
        var (x, y) = (Math.Clamp(Read(0), 0, image.Width - 1), Math.Clamp(Read(1), 0, image.Height - 1));
        return new(x, y, Math.Clamp(Read(2), 1, image.Width - x), Math.Clamp(Read(3), 1, image.Height - y));
    }

    /// <summary>Width over height, or null when any shape is taken.</summary>
    private double? Ratio(Cropped image) => shape switch
    {
        "original" => (double)image.Width / image.Height,
        "square" => 1,
        "4:3" => 4.0 / 3,
        "16:9" => 16.0 / 9,
        _ => null,
    };

    /// <summary>The largest part of the chosen shape, in the middle.</summary>
    private void Shape(Cropped image, string chosenShape)
    {
        shape = chosenShape;
        if (Ratio(image) is { } ratio)
        {
            var width = (int)Math.Round(Math.Min(image.Width, image.Height * ratio));
            var height = Math.Clamp((int)Math.Round(width / ratio), 1, image.Height);
            Set(new((image.Width - width) / 2, (image.Height - height) / 2, width, height));
        }

        changed();
    }

    private void Drag(Cropped image, double x, double y)
    {
        if (drag is not { } from)
        {
            return;
        }

        (x, y) = (Math.Clamp(x, 0, image.Width), Math.Clamp(y, 0, image.Height));
        if (from.Moving is { } was)
        {
            Set(was with
            {
                X = (int)Math.Round(Math.Clamp(was.X + x - from.X, 0, image.Width - was.Width)),
                Y = (int)Math.Round(Math.Clamp(was.Y + y - from.Y, 0, image.Height - was.Height)),
            });
        }
        else
        {
            var (width, height) = (Math.Abs(x - from.X), Math.Abs(y - from.Y));
            if (Ratio(image) is { } ratio)
            {
                // The smaller of the two, so that the part stays inside the image.
                (width, height) = width > height * ratio ? (height * ratio, height) : (width, width / ratio);
            }

            if (width < 1 || height < 1)
            {
                return;
            }

            Set(new(
                (int)Math.Round(x < from.X ? from.X - width : from.X), (int)Math.Round(y < from.Y ? from.Y - height : from.Y),
                (int)Math.Round(width), (int)Math.Round(height)));
        }

        changed();
    }

    private async Task SaveCropAsync(Cropped image)
    {
        var area = Area(image);
        if (area.Width == image.Width && area.Height == image.Height)
        {
            desk.Say("Choose a part smaller than the whole image.");
            return;
        }

        var result = await desk.Workspace.CropImageAsync(image.Source, area);
        if (result.Asset is not { } asset)
        {
            desk.Say(result.Problem ?? "The image could not be cropped.");
            return;
        }

        Close();
        (chosen, query, which) = (asset.AssetId, "", "all");
        desk.Say(result.Duplicate ? $"That part is in the library already, as {asset.Title}." : $"Added {asset.Title}.");
        changed();
    }

    private Blob CropView()
    {
        var image = cropping!;
        var area = Area(image);
        var scale = Math.Min(1.0, Math.Min(Look.Size(760) / image.Width, Look.Size(460) / image.Height));
        var (width, height) = (image.Width * scale, image.Height * scale);
        var (left, top) = (area.X * scale, area.Y * scale);
        var (right, bottom) = (left + (area.Width * scale), top + (area.Height * scale));

        Blob Shade(double x, double y, double w, double h) => new Column
        {
            Position = PositionType.Absolute, Left = x, Top = y, Width = w, Height = h, BackgroundColor = Color.Rgba(0, 0, 0, 140),
        };

        var canvas = new Column(
            new Image(image.Picture, ContentFit.Contain) { Width = width, Height = height, FlexShrink = 0 },
            Shade(0, 0, width, top),
            Shade(0, bottom, width, height - bottom),
            Shade(0, top, left, bottom - top),
            Shade(right, top, width - right, bottom - top),
            new Column
            {
                Position = PositionType.Absolute, Left = left, Top = top, Width = right - left, Height = bottom - top,
                BorderWidth = 2, BorderColor = Color.Rgba(255, 255, 255, 230),
            })
        {
            Width = width,
            Height = height,
            FlexShrink = 0,
            OnPointerDown = press =>
            {
                if (press.Button != PointerButton.Primary)
                {
                    return;
                }

                var (x, y) = (press.Position.X / scale, press.Position.Y / scale);
                var now = Area(image);
                // Inside a chosen part it is moved; elsewhere a new one is drawn.
                var inside = (now.Width < image.Width || now.Height < image.Height)
                    && x >= now.X && x <= now.X + now.Width && y >= now.Y && y <= now.Y + now.Height;
                drag = (x, y, inside ? now : null);
                press.Capture();
                press.PreventDefault();
            },
            OnPointerMove = move => Drag(image, move.Position.X / scale, move.Position.Y / scale),
            OnPointerUp = release =>
            {
                drag = null;
                release.ReleaseCapture();
            },
            OnPointerCancel = _ => drag = null,
            Accessibility = new Accessibility
            {
                Role = AccessibilityRole.Image, Name = "Part to keep. Drag to choose it, or type its size below.",
            },
        };

        Blob Number(int i, string name) => new Column(Kit.Field(part[i], value =>
        {
            part[i] = value;
            changed();
        }, name))
        {
            Width = Look.Size(110), FlexShrink = 0,
        };

        var page = Kit.Scroll(
            Kit.Line(
                Kit.Strong($"Crop {image.Source.Title}", 20),
                new Column { FlexGrow = 1 },
                Kit.Press(desk, "Save as a new image", () => SaveCropAsync(image), ButtonVariant.Primary),
                Kit.Press(desk, "Cancel", () =>
                {
                    Close();
                    changed();
                }, ButtonVariant.Ghost)),
            new ToggleGroup(
                [
                    new ToggleOption("free", "Any shape", null!, false), new ToggleOption("original", "As the original", null!, false),
                    new ToggleOption("square", "Square", null!, false), new ToggleOption("4:3", "4:3", null!, false),
                    new ToggleOption("16:9", "16:9", null!, false),
                ], shape,
                chosenShape => Shape(image, chosenShape))
            {
                Density = Density.Compact, AccessibilityName = "Shape of the part",
            },
            canvas,
            Kit.Line(Number(0, "Left"), Number(1, "Top"), Number(2, "Width"), Number(3, "Height")),
            Kit.Muted($"{area.Width} \u00d7 {area.Height} of {image.Width} \u00d7 {image.Height}. The original stays as it is."));
        (page.Padding, page.Gap, page.MinWidth, page.Key) = (new Edges(14, 14), 10, 0, "crop");
        return page;
    }
}
