using System.Xml;
using System.Xml.Linq;
using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.Storage;
using SkiaSharp;
using Svg.Skia;

namespace Larik.Assets;

/// <summary>What the bytes are, or why they are not taken.</summary>
public sealed record Inspection(string? Format, int Width, int Height, string? Problem)
{
    internal static Inspection Refused(string problem) => new(null, 0, 0, problem);
}

/// <param name="Asset">The catalog entry, new or already there; null when nothing was imported.</param>
public sealed record ImportResult(AssetRecord? Asset, bool Duplicate, string? Problem);

/// <summary>Who does the import and when, so that the engine gets no clock or generated identity.</summary>
public sealed record AssetIdentity(Guid ActorId, Guid ReplicaId, Func<Guid> NewId, TimeProvider Time);

/// <summary>
/// The one way into the library for picked, dropped and pasted images. Bytes are checked off the
/// caller's thread, stored under their digest and only then catalogued.
/// </summary>
public static class Importer
{
    public const int MaximumBytes = 20 << 20;
    private const long MaximumPixels = 50_000_000;

    public static Inspection Inspect(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length is 0 or > MaximumBytes)
        {
            return Inspection.Refused("The file is empty or larger than 20 MB.");
        }

        var head = bytes.Span;
        var format = head.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "png"
            : head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "jpg"
            : head.Length > 12 && head.StartsWith("RIFF"u8) && head[8..].StartsWith("WEBP"u8) ? "webp"
            : null;
        return format is null ? InspectSvg(bytes) : InspectRaster(bytes, format);
    }

    /// <summary>
    /// Imports one image. Identical bytes give back the asset that holds them. Retrying with the same
    /// intent ID finishes an interrupted import without a second copy.
    /// </summary>
    public static async Task<ImportResult> ImportAsync(
        Project project, ProjectSession session, AssetIdentity identity, Guid intentId, byte[] bytes, string fileName,
        Guid folderId = default, Func<Func<Rejection>, Rejection>? around = null, Func<AssetRecord, AssetRecord>? describe = null)
    {
        var copy = bytes.ToArray();
        var inspection = await Task.Run(() => Inspect(copy));
        if (inspection.Format is not { } format)
        {
            return new(null, false, inspection.Problem);
        }

        var digest = project.ImportOriginal(intentId, copy, format);
        if (Engine.Assets(session.State).FirstOrDefault(a => a.Digest == digest) is { } known)
        {
            return new(known, true, null);
        }

        // Only the name is kept, never where the file came from.
        var name = Path.GetFileName(fileName);
        var asset = new AssetRecord(
            identity.NewId(), folderId, name, Path.GetFileNameWithoutExtension(name), "", [], "", "", "", digest, format,
            copy.Length, inspection.Width, inspection.Height);
        asset = describe?.Invoke(asset) ?? asset;
        Rejection Add() => session.Execute(new AddAssetCommand(
            ContractVersion.Current, identity.NewId(), session.State.ProjectId, identity.ActorId, identity.ReplicaId,
            identity.Time.GetUtcNow(), session.State.Version, asset));
        // A host that saves in the background runs this between two saves.
        var rejection = around is null ? Add() : around(Add);
        return rejection == Rejection.None
            ? new(asset, false, null)
            : new(null, false, $"The asset was not catalogued: {rejection}.");
    }

    /// <summary>
    /// A small PNG in a cache folder, made again whenever it is missing. Null when the original is
    /// missing or damaged.
    /// </summary>
    public static string? Preview(Project project, AssetRecord asset, string cacheDirectory, int longest = 256)
    {
        var path = Path.Combine(cacheDirectory, asset.Digest + (longest == 256 ? "" : $"-{longest}") + ".png");
        if (File.Exists(path))
        {
            return path;
        }

        if (project.ReadOriginal(asset.Digest) is not { } bytes)
        {
            return null;
        }

        var scale = Math.Min(1f, (float)longest / Math.Max(1, Math.Max(asset.Width, asset.Height)));
        var size = new SKSizeI(Math.Max(1, (int)(asset.Width * scale)), Math.Max(1, (int)(asset.Height * scale)));
        using var surface = SKSurface.Create(new SKImageInfo(size.Width, size.Height));
        if (asset.Format == "svg")
        {
            using var svg = new SKSvg();
            using var stream = new MemoryStream(bytes);
            if (svg.Load(stream) is not { } picture)
            {
                return null;
            }

            surface.Canvas.Scale(scale);
            surface.Canvas.DrawPicture(picture);
        }
        else
        {
            using var image = SKImage.FromEncodedData(bytes);
            surface.Canvas.DrawImage(image, new SKRect(0, 0, size.Width, size.Height), new SKSamplingOptions(SKCubicResampler.Mitchell));
        }

        Directory.CreateDirectory(cacheDirectory);
        using var encoded = surface.Snapshot().Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, encoded.ToArray());
        return path;
    }

    private static Inspection InspectRaster(ReadOnlyMemory<byte> bytes, string format)
    {
        using var data = SKData.CreateCopy(bytes.Span);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
        {
            return Inspection.Refused("The image cannot be read.");
        }

        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if ((long)width * height > MaximumPixels)
        {
            return Inspection.Refused("The image has too many pixels.");
        }

        // Decoding everything finds a truncated or damaged file now instead of at export.
        using var bitmap = new SKBitmap(new SKImageInfo(width, height));
        return codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success
            ? new(format, width, height, null)
            : Inspection.Refused("The image is incomplete or damaged.");
    }

    /// <summary>A drawing with nothing that runs, loads or reaches outside the file.</summary>
    private static Inspection InspectSvg(ReadOnlyMemory<byte> bytes)
    {
        XDocument document;
        try
        {
            using var stream = new MemoryStream(bytes.ToArray());
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaximumBytes,
            });
            document = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return Inspection.Refused("Only PNG, JPEG, WebP and SVG images are taken.");
        }

        if (document.Root is not { } root || root.Name.LocalName != "svg")
        {
            return Inspection.Refused("Only PNG, JPEG, WebP and SVG images are taken.");
        }

        if (document.DescendantNodes().OfType<XProcessingInstruction>().Any() || root.DescendantsAndSelf().Any(IsActive))
        {
            return Inspection.Refused("The drawing has scripts, events or references outside itself.");
        }

        var box = ((string?)root.Attribute("viewBox"))?.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        var width = Size((string?)root.Attribute("width")) ?? Size(box is { Length: 4 } ? box[2] : null) ?? 300;
        var height = Size((string?)root.Attribute("height")) ?? Size(box is { Length: 4 } ? box[3] : null) ?? 150;
        return (long)width * height > MaximumPixels
            ? Inspection.Refused("The drawing is too large.")
            : new("svg", width, height, null);
    }

    private static int? Size(string? text) =>
        double.TryParse(text?.Replace("px", "", StringComparison.Ordinal), System.Globalization.CultureInfo.InvariantCulture, out var value)
            && value is >= 1 and <= 100_000
            ? (int)value
            : null;

    private static bool IsActive(XElement element)
    {
        var name = element.Name.LocalName.ToLowerInvariant();
        if (name is "script" or "foreignobject" or "iframe" or "animate" or "set" or "handler" or "listener"
            || (name == "style" && Reaches(element.Value)))
        {
            return true;
        }

        return element.Attributes().Where(a => !a.IsNamespaceDeclaration).Any(attribute =>
            attribute.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase)
            || (attribute.Name.LocalName is "href" or "src" && !attribute.Value.StartsWith('#'))
            || Reaches(attribute.Value));
    }

    /// <summary>A style that imports, escapes or points anywhere but into this drawing.</summary>
    private static bool Reaches(string style)
    {
        if (style.Contains("@import", StringComparison.OrdinalIgnoreCase) || style.Contains('\\'))
        {
            return true;
        }

        for (var at = style.IndexOf("url(", StringComparison.OrdinalIgnoreCase); at >= 0;
             at = style.IndexOf("url(", at + 4, StringComparison.OrdinalIgnoreCase))
        {
            if (!style[(at + 4)..].TrimStart(' ', '"', '\'').StartsWith('#'))
            {
                return true;
            }
        }

        return false;
    }
}
