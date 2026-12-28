using System.Globalization;
using SkiaSharp;

namespace Larik.Assets;

/// <summary>A part of an image, in the pixels of the image as it is seen.</summary>
public readonly record struct CropArea(int X, int Y, int Width, int Height);

/// <summary>A picture to choose a part on, and the size of the image it stands for.</summary>
public sealed record CropPreview(byte[] Png, int Width, int Height);

/// <summary>
/// Cuts a part out of a raster image as new bytes. The original is not touched, nothing outside the part
/// is in the result, and neither is what the camera wrote about the picture.
/// </summary>
public static class Cropping
{
    /// <summary>Begins the tag of a cropped copy, which names the image it was cut from and where.</summary>
    private const string Mark = "crop:";

    public static bool Takes(string format) => format is "png" or "jpg" or "webp";

    public static CropPreview? Preview(byte[] original, int longest = 1600)
    {
        using var upright = Upright(original);
        if (upright is null)
        {
            return null;
        }

        var scale = Math.Min(1.0, (double)longest / Math.Max(upright.Width, upright.Height));
        using var small = upright.Resize(
            upright.Info.WithSize(Math.Max(1, (int)(upright.Width * scale)), Math.Max(1, (int)(upright.Height * scale))),
            new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var encoded = small.Encode(SKEncodedImageFormat.Png, 100);
        return new(encoded.ToArray(), upright.Width, upright.Height);
    }

    /// <summary>The part in the format of the original, or null when there is no such part.</summary>
    public static byte[]? Cut(byte[] original, string format, CropArea area)
    {
        using var upright = Takes(format) ? Upright(original) : null;
        if (upright is null || area.X < 0 || area.Y < 0 || area.Width < 1 || area.Height < 1
            || area.Width > upright.Width - area.X || area.Height > upright.Height - area.Y)
        {
            return null;
        }

        using var part = new SKBitmap();
        if (!upright.ExtractSubset(part, SKRectI.Create(area.X, area.Y, area.Width, area.Height)))
        {
            return null;
        }

        using var encoded = format switch
        {
            "jpg" => part.Encode(SKEncodedImageFormat.Jpeg, 95),
            "webp" => part.Encode(SKEncodedImageFormat.Webp, 100),
            _ => part.Encode(SKEncodedImageFormat.Png, 100),
        };
        return encoded?.ToArray();
    }

    public static string Tag(Guid original, CropArea area) =>
        string.Create(CultureInfo.InvariantCulture, $"{Mark}{original:N}:{area.X},{area.Y},{area.Width},{area.Height}");

    /// <summary>What a cropped copy was cut from, or null for an image that is none.</summary>
    public static (Guid Original, CropArea Area)? Origin(IEnumerable<string> tags)
    {
        foreach (var tag in tags.Where(t => t.StartsWith(Mark, StringComparison.Ordinal)))
        {
            var parts = tag[Mark.Length..].Split(':', ',');
            var at = new int[4];
            if (parts.Length == 5 && Guid.TryParseExact(parts[0], "N", out var original)
                && Enumerable.Range(0, 4).All(i => int.TryParse(parts[i + 1], CultureInfo.InvariantCulture, out at[i])))
            {
                return (original, new(at[0], at[1], at[2], at[3]));
            }
        }

        return null;
    }

    /// <summary>The pixels turned as the file says the picture is to be seen.</summary>
    private static SKBitmap? Upright(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            return null;
        }

        var origin = codec.EncodedOrigin;
        var stored = SKBitmap.Decode(codec);
        if (stored is null || origin == SKEncodedOrigin.TopLeft)
        {
            return stored;
        }

        using (stored)
        {
            float w = stored.Width, h = stored.Height;
            var turn = origin switch
            {
                SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
                SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
                SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
                SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
                SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
                SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
                _ => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            };
            var sideways = origin >= SKEncodedOrigin.LeftTop;
            var upright = new SKBitmap(stored.Info.WithSize(sideways ? stored.Height : stored.Width, sideways ? stored.Width : stored.Height));
            using var canvas = new SKCanvas(upright);
            canvas.Clear();
            canvas.SetMatrix(turn);
            using var pixels = SKImage.FromBitmap(stored);
            canvas.DrawImage(pixels, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
            return upright;
        }
    }
}
