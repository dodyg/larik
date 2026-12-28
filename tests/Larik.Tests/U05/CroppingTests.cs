using Larik.Assets;
using SkiaSharp;

namespace Larik.Tests.U05;

public sealed class CroppingTests
{
    /// <summary>Four wide and two high: the left half red, the right half blue.</summary>
    private static byte[] Halves(SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(16, 8);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Blue);
        using var paint = new SKPaint { Color = SKColors.Red };
        canvas.DrawRect(0, 0, 8, 8, paint);
        using var data = bitmap.Encode(format, 100);
        return data.ToArray();
    }

    /// <summary>Says in a JPEG that the camera was held so that it is to be turned a quarter clockwise.</summary>
    private static byte[] Turned(byte[] jpeg) =>
    [
        .. jpeg[..2], 0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8, .. "MM"u8, 0, 42, 0, 0, 0, 8,
        0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 6, 0, 0, 0, 0, 0, 0, .. jpeg[2..],
    ];

    [Test]
    public async Task Only_the_chosen_part_is_in_the_new_bytes()
    {
        var cut = Cropping.Cut(Halves(SKEncodedImageFormat.Png), "png", new(8, 2, 4, 3))!;
        using var result = SKBitmap.Decode(cut);

        await Assert.That((result.Width, result.Height)).IsEqualTo((4, 3));
        await Assert.That(result.Pixels.All(p => p == SKColors.Blue)).IsTrue();
        await Assert.That(Cropping.Cut(Halves(SKEncodedImageFormat.Png), "png", new(10, 0, 7, 8))).IsNull();
        await Assert.That(Cropping.Cut(Halves(SKEncodedImageFormat.Png), "svg", new(0, 0, 1, 1))).IsNull();
    }

    [Test]
    public async Task A_turned_photograph_is_cut_as_it_is_seen_and_loses_what_the_camera_wrote()
    {
        var photo = Turned(Halves(SKEncodedImageFormat.Jpeg));
        var preview = Cropping.Preview(photo)!;
        // Turned, the red half is on top.
        var cut = Cropping.Cut(photo, "jpg", new(0, 0, 8, 8))!;
        using var result = SKBitmap.Decode(cut);

        await Assert.That((preview.Width, preview.Height)).IsEqualTo((8, 16));
        await Assert.That(result.GetPixel(4, 4).Red).IsGreaterThan((byte)200);
        await Assert.That(result.GetPixel(4, 4).Blue).IsLessThan((byte)60);
        await Assert.That(System.Text.Encoding.Latin1.GetString(cut)).DoesNotContain("Exif");
    }

    [Test]
    public async Task The_tag_of_a_copy_names_its_original_and_part()
    {
        var id = Guid.NewGuid();

        await Assert.That(Cropping.Origin(["mine", Cropping.Tag(id, new(1, 2, 3, 4))])).IsEqualTo((id, new CropArea(1, 2, 3, 4)));
        await Assert.That(Cropping.Origin(["crop:nothing", "mine"])).IsNull();
    }
}
