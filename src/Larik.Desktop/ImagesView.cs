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

        var search = new Column(Kit.Search(query, value => Narrow(value, which), () => { }, _ => false, Field, "Title, file name or tag", "Find an image"))
        {
            FlexGrow = 1, FlexBasis = 0, MinWidth = Look.Size(200),
        };
        var head = new Column(
            Kit.Line(
                Kit.Strong("Images", 20),
                Kit.Muted(found.Count == usages.Count ? $"{usages.Count}" : $"{found.Count} of {usages.Count}"),
                new Column { FlexGrow = 1 },
                Kit.Picture(Icon.Plus, "Add from file\u2026", () => _ = Kit.Run(desk, library.PickAsync)),
                Kit.Picture(Icon.Clipboard, "Paste an image", () => _ = Kit.Run(desk, () => window is null ? Task.CompletedTask : library.PasteAsync(window))),
                Kit.Picture(Icon.Close, "Back to the text", Back)),
            Kit.Line(
                search,
                new ToggleGroup(
                    [
                        new ToggleOption("all", "All", null!, false), new ToggleOption("here", "In this document", null!, false),
                        new ToggleOption("unused", "Not used", null!, false),
                    ], which,
                    kind => Narrow(query, kind))
                {
                    Density = Density.Compact, AccessibilityName = "Which images",
                }))
        {
            Gap = 8, Padding = new Edges(14, 14, 6, 14), FlexShrink = 0,
        };

        var aside = Kit.Scroll(Detail(usages));
        (aside.Width, aside.FlexShrink, aside.Padding, aside.Gap) = (Look.Size(380), 0, new Edges(14, 16), 10);
        (aside.BorderWidth, aside.BorderColor) = (new Edges(0, 0, 0, 1), Look.Border);

        return new Column(head, new Row(list, aside) { FlexGrow = 1, FlexBasis = 0, MinHeight = 0 })
        {
            FlexGrow = 1, FlexBasis = 0, MinWidth = 0, MinHeight = 0, Key = "images",
            DropTarget = library.Drop(),
        };
    }

    /// <summary>A title cut in the middle, so that what tells a copy from its original stays.</summary>
    private static string Short(string title, int most)
    {
        if (title.Length <= most)
        {
            return title;
        }

        var tail = (most - 1) * 3 / 5;
        return $"{title[..(most - 1 - tail)]}\u2026{title[^tail..]}";
    }

    private static string Used(int documents) => documents == 0 ? "Not used" : documents == 1 ? "1 document" : $"{documents} documents";

    private Blob Card(AssetRecord asset, int uses) => new Tooltip(asset.Title, new Button(
        () =>
        {
            chosen = asset.AssetId;
            changed();
        },
        new Column(
            new Row(library.Thumbnail(asset, 160, 110))
            {
                Height = 118, JustifyContent = JustifyContent.Center, AlignItems = AlignItems.Center,
                BorderRadius = 4, BackgroundColor = Look.Canvas,
            },
            new Column(Kit.Label(Short(asset.Title, 20))) { Height = Look.Size(20), Overflow = Overflow.Hidden },
            Kit.Muted(Used(uses)))
        {
            Gap = 4, Width = 168,
        })
    {
        Padding = 8,
        BorderWidth = 1,
        BorderRadius = 8,
        BorderColor = asset.AssetId == chosen ? Look.Accent : Look.Border,
        BackgroundColor = asset.AssetId == chosen ? Look.Border : Color.Transparent,
        HoverStyle = new Style { BackgroundColor = Look.Border },
        FlexShrink = 0,
        AccessibilityName = $"Image {asset.Title}",
    });

    private List<Blob> Detail(IReadOnlyList<(AssetRecord Asset, IReadOnlyList<string> Uses)> usages)
    {
        if (usages.FirstOrDefault(u => u.Asset.AssetId == chosen) is not { Asset: { } asset } usage)
        {
            return [Kit.Muted("Choose an image to place, crop or remove it.")];
        }

        var placing = library.Describing == (asset.AssetId, null);
        var size = asset.Width > 0 ? $"{asset.Width} \u00d7 {asset.Height} \u00b7 " : "";
        var rows = new List<Blob>
        {
            new Tooltip(asset.FileName, Kit.Strong(Short(asset.Title, 40), 15)),
            Kit.Muted($"{size}{asset.Format.ToUpperInvariant()} \u00b7 {Math.Max(1, asset.Length / 1024)} KB"),
            new Row(library.Illustration(asset.AssetId, Look.Size(330)) ?? Kit.Muted("(missing)"))
            {
                JustifyContent = JustifyContent.Center, Padding = 8, FlexShrink = 0,
                BorderRadius = 8, BackgroundColor = Look.Canvas,
            },
            new Row(
                placing ? new Column() : Kit.Press("Place", () => library.Describe(asset.AssetId), ButtonVariant.Primary),
                Cropping.Takes(asset.Format) ? Kit.Picture(Icon.Crop, "Crop", () => Kit.Run(desk, () => Crop(asset))) : new Column(),
                new Column { FlexGrow = 1 },
                Kit.Picture(Icon.Trash, $"Remove {asset.Title}", () => library.RequestRemove(asset)))
            {
                Gap = 6, AlignItems = AlignItems.Center, FlexShrink = 0,
            },
        };
        if (placing)
        {
            rows.Add(library.DescriptionForm("Place at the cursor", () =>
            {
                library.Insert(asset);
                Back();
            }));
        }

        rows.Add(Kit.Muted(usage.Uses.Count == 0 ? "Not used" : "Used in " + string.Join(", ", usage.Uses)));
        return rows;
    }

    /// <summary>The image a part is chosen on.</summary>
    private sealed record Cropped(AssetRecord Source, ImageSource Picture, int Width, int Height);

    private Cropped? cropping;

    /// <summary>The left, top, width and height of the part, as typed or dragged.</summary>
    private readonly string[] part = new string[4];

    private string shape = "free";

    /// <summary>What a drag does to the part.</summary>
    /// <param name="X">The corner that stays when one is drawn, or where the part was taken when it is moved.</param>
    /// <param name="Was">The part as it was, when it is moved or one of its sides is dragged.</param>
    /// <param name="Across">The side dragged: -1 the left, 1 the right.</param>
    /// <param name="Down">The side dragged: -1 the top, 1 the bottom.</param>
    /// <param name="OffX">From the pointer to the corner it holds, so that the corner does not jump to it.</param>
    private sealed record Dragging(
        double X, double Y, CropArea? Was = null, int Across = 0, int Down = 0, double OffX = 0, double OffY = 0);

    private Dragging? drag;

    /// <summary>How near, on the screen, a press has to be to a side or a corner to take hold of it.</summary>
    private const double Reach = 10;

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

    /// <summary>
    /// A corner or a side of the part is taken to adjust it, the inside to move it, and elsewhere a new
    /// part is drawn.
    /// </summary>
    private Dragging Take(Cropped image, double x, double y, double reach)
    {
        var now = Area(image);
        // A small part keeps an inside to move it by.
        var (nearX, nearY) = (Math.Min(reach, now.Width / 4.0), Math.Min(reach, now.Height / 4.0));
        var on = x >= now.X - reach && x <= now.X + now.Width + reach && y >= now.Y - reach && y <= now.Y + now.Height + reach;
        var across = !on ? 0 : x <= now.X + nearX ? -1 : x >= now.X + now.Width - nearX ? 1 : 0;
        var down = !on ? 0 : y <= now.Y + nearY ? -1 : y >= now.Y + now.Height - nearY ? 1 : 0;
        if (across != 0 && down != 0)
        {
            var (cornerX, cornerY) = (across < 0 ? now.X : now.X + now.Width, down < 0 ? now.Y : now.Y + now.Height);
            return new(
                across < 0 ? now.X + now.Width : now.X, down < 0 ? now.Y + now.Height : now.Y,
                OffX: cornerX - x, OffY: cornerY - y);
        }

        if (across != 0 || down != 0)
        {
            var offX = across == 0 ? 0 : (across < 0 ? now.X : now.X + now.Width) - x;
            var offY = down == 0 ? 0 : (down < 0 ? now.Y : now.Y + now.Height) - y;
            return new(x, y, now, across, down, offX, offY);
        }

        var inside = (now.Width < image.Width || now.Height < image.Height)
            && x >= now.X && x <= now.X + now.Width && y >= now.Y && y <= now.Y + now.Height;
        return new(x, y, inside ? now : null);
    }

    private void Drag(Cropped image, double x, double y)
    {
        if (drag is not { } from)
        {
            return;
        }

        (x, y) = (Math.Clamp(x + from.OffX, 0, image.Width), Math.Clamp(y + from.OffY, 0, image.Height));
        if (from.Was is { } was)
        {
            Set(from.Across != 0 || from.Down != 0 ? Side(image, was, from, x, y) : was with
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

    /// <summary>
    /// The part with one side moved. With a chosen shape the other measure follows, about the middle of
    /// the part.
    /// </summary>
    private CropArea Side(Cropped image, CropArea was, Dragging from, double x, double y)
    {
        var sideways = from.Across != 0;
        // Along the dragged measure, and across it.
        var (start, length, other, otherLength) = sideways ? (was.X, was.Width, was.Y, was.Height) : (was.Y, was.Height, was.X, was.Width);
        var (room, otherRoom) = sideways ? (image.Width, image.Height) : (image.Height, image.Width);
        var first = (sideways ? from.Across : from.Down) < 0;
        var fixedAt = first ? start + length : start;
        var size = Math.Max(1, (int)Math.Round(first ? fixedAt - (sideways ? x : y) : (sideways ? x : y) - fixedAt));
        size = Math.Min(size, first ? fixedAt : room - fixedAt);
        if (Ratio(image) is { } ratio)
        {
            var follows = sideways ? 1 / ratio : ratio;
            var wanted = size * follows;
            if (wanted > otherRoom)
            {
                (size, wanted) = (Math.Max(1, (int)Math.Round(otherRoom / follows)), otherRoom);
            }

            var across = Math.Clamp((int)Math.Round(wanted), 1, otherRoom);
            other = Math.Clamp((int)Math.Round(other + ((otherLength - across) / 2.0)), 0, otherRoom - across);
            otherLength = across;
        }

        var at = first ? fixedAt - size : fixedAt;
        return sideways ? new(at, other, size, otherLength) : new(other, at, otherLength, size);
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

        var whole = area.Width == image.Width && area.Height == image.Height;

        // Shows where the part can be taken hold of, and with which pointer. The canvas hears the press.
        Blob Hold(double x, double y, double w, double h, Cursor cursor, bool knob) => new Column(
            knob ? new Column { Width = 10, Height = 10, FlexShrink = 0, BackgroundColor = Color.Rgba(255, 255, 255, 230) } : new Column())
        {
            Position = PositionType.Absolute, Left = x, Top = y, Width = w, Height = h, Cursor = cursor,
            AlignItems = AlignItems.Center, JustifyContent = JustifyContent.Center,
        };

        const double Grip = Reach * 2;
        var (middle, centre) = ((left + right) / 2, (top + bottom) / 2);
        Blob[] holds =
        [
            Hold(left, top - Reach, right - left, Grip, Cursor.ResizeVertical, false),
            Hold(left, bottom - Reach, right - left, Grip, Cursor.ResizeVertical, false),
            Hold(left - Reach, top, Grip, bottom - top, Cursor.ResizeHorizontal, false),
            Hold(right - Reach, top, Grip, bottom - top, Cursor.ResizeHorizontal, false),
            Hold(middle - Reach, top - Reach, Grip, Grip, Cursor.ResizeVertical, true),
            Hold(middle - Reach, bottom - Reach, Grip, Grip, Cursor.ResizeVertical, true),
            Hold(left - Reach, centre - Reach, Grip, Grip, Cursor.ResizeHorizontal, true),
            Hold(right - Reach, centre - Reach, Grip, Grip, Cursor.ResizeHorizontal, true),
            Hold(left - Reach, top - Reach, Grip, Grip, Cursor.ResizeNorthwestSoutheast, true),
            Hold(right - Reach, bottom - Reach, Grip, Grip, Cursor.ResizeNorthwestSoutheast, true),
            Hold(right - Reach, top - Reach, Grip, Grip, Cursor.ResizeNortheastSouthwest, true),
            Hold(left - Reach, bottom - Reach, Grip, Grip, Cursor.ResizeNortheastSouthwest, true),
        ];

        var canvas = new Column([
            new Image(image.Picture, ContentFit.Contain) { Width = width, Height = height, FlexShrink = 0 },
            Shade(0, 0, width, top),
            Shade(0, bottom, width, height - bottom),
            Shade(0, top, left, bottom - top),
            Shade(right, top, width - right, bottom - top),
            new Column
            {
                Position = PositionType.Absolute, Left = left, Top = top, Width = right - left, Height = bottom - top,
                BorderWidth = 2, BorderColor = Color.Rgba(255, 255, 255, 230),
                Cursor = whole ? Cursor.Crosshair : Cursor.Move,
            },
            .. holds])
        {
            Cursor = Cursor.Crosshair,
            Width = width,
            Height = height,
            FlexShrink = 0,
            OnPointerDown = press =>
            {
                if (press.Button != PointerButton.Primary)
                {
                    return;
                }

                drag = Take(image, press.Position.X / scale, press.Position.Y / scale, Reach / scale);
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
                Role = AccessibilityRole.Image, Name = "Part to keep. Drag to choose it, drag its sides and corners to adjust it, or type its size below.",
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
