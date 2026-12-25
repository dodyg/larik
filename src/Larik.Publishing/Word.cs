using Larik.Contracts;
using SkiaSharp;

namespace Larik.Publishing;

/// <summary>Images as Word takes them.</summary>
internal static class WordImages
{
    private const long EmusPerPixel = 9525;

    public static (byte[] Png, int Width, int Height, long EmusPerPixel) Png(string name, byte[] bytes)
    {
        if (name.EndsWith(".svg", StringComparison.Ordinal))
        {
            // Drawn at twice the size for print, so each pixel is half as large.
            var drawn = DiagramRenderer.RenderPng(System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
            return (drawn.Png, drawn.Width, drawn.Height, EmusPerPixel / 2);
        }

        using var bitmap = SKBitmap.Decode(bytes)
            ?? throw new PublicationException("unsupported-content", "An image could not be read.");
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return (data.ToArray(), bitmap.Width, bitmap.Height, EmusPerPixel);
    }
}

/// <summary>Writes the Word document to a file the writer chose, the same way as Markdown.</summary>
public static class WordExport
{
    public static ExportResult Write(string path, byte[] docx, bool confirmedReplace)
    {
        Origin.Demand("export");
        return path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)
            ? MarkdownExport.Write(path, docx, confirmedReplace, File.Replace)
            : new(ExportOutcome.Failed, "Choose a file name that ends in .docx.", Elsewhere: true);
    }
}
