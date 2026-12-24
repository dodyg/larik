using System.Security.Cryptography;
using Larik.Markdown;
using Markdig.Syntax.Inlines;

namespace Larik.Publishing;

/// <summary>An image use in included text and where its destination is written.</summary>
internal sealed record PlannedImage(int Start, int Length, string Name, LinkInline Link);

/// <summary>
/// Checks every image that included text places, and names the file each one becomes. Images only in
/// text that is left out are not looked at.
/// </summary>
internal static class Preflight
{
    public static List<PlannedImage> Images(
        PublicationRequest request, Part part, Dictionary<string, byte[]> assets, List<Diagnostic> diagnostics)
    {
        var planned = new List<PlannedImage>();
        foreach (var link in Plan.Nodes(part.Document).OfType<LinkInline>().Where(l => l.IsImage))
        {
            var url = link.Url ?? "";
            var line = link.Line + 1;
            var where = $"{(part.Section.Title.Length > 0 ? part.Section.Title : "Untitled")}, line {line}";
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(new("remote-image", line, $"{where}: a web image is not copied: {url}", Blocks: false));
                continue;
            }

            var placement = new Placement(url, "", null, 0, 0, line);
            if (placement.AssetId is not { } id)
            {
                diagnostics.Add(new("unsupported-content", line, $"{where}: {url} is not in the image library."));
                continue;
            }

            if (request.Images(id) is not { } image)
            {
                diagnostics.Add(new("missing-image", line, $"{where}: the image file is missing or damaged."));
                continue;
            }

            var name = Convert.ToHexStringLower(SHA256.HashData(image.Bytes))[..16] + "." + image.Extension;
            assets[name] = image.Bytes;
            var span = link.Reference is { } definition ? definition.UrlSpan : link.UrlSpan;
            planned.Add(new(span.Start, span.Length, name, link));
        }

        return planned;
    }
}
