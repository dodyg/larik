using System.Text.RegularExpressions;
using System.Xml;
using Mermaider;
using Mermaider.Models;
using SkiaSharp;
using Svg.Skia;

namespace Larik.Publishing;

public sealed class DiagramException(string message, Exception? inner = null, int? line = null) : Exception(message, inner)
{
    /// <summary>The line within the diagram, when the parser names one.</summary>
    public int? Line { get; } = line;
}

public sealed record DiagramImage(byte[] Png, int Width, int Height, int DistinctColours);

/// <summary>Offline Mermaid to SVG to PNG with a fixed light theme. SVG is treated as untrusted.</summary>
public static partial class DiagramRenderer
{
    private const int MaxSource = 20_000;
    private const int MaxSvg = 2_000_000;
    private const int MaxSide = 4096;
    private const float Scale = 2;

    public static string RenderSvg(string source)
    {
        if (source.Length > MaxSource)
        {
            throw new DiagramException("The diagram source is too large.");
        }

        try
        {
            return MermaidRenderer.RenderSvg(source, new RenderOptions
            {
                Bg = "#ffffff",
                Fg = "#1a1a1a",
                Font = "Segoe UI",
                ResolveColors = true,
                ParseMode = ParseMode.Strict,
                SanitizeMode = SanitizeMode.Block,
            });
        }
        catch (MermaidParseException error)
        {
            throw new DiagramException($"Diagram line {error.Line}: {error.Problem}", error, error.Line);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            throw new DiagramException("The diagram could not be rendered.", error);
        }
    }

    /// <summary>A block for preview: its picture, or why there is none.</summary>
    public static Larik.Markdown.DiagramDrawing Draw(string code)
    {
        try
        {
            var image = RenderPng(RenderSvg(code));
            return new(image.Png, image.Width, image.Height, null);
        }
        catch (DiagramException error)
        {
            return new(null, 0, 0, error.Message, error.Line);
        }
    }

    public static DiagramImage RenderPng(string svg)
    {
        Check(svg);
        using var document = new SKSvg();
        var picture = document.FromSvg(svg) ?? throw new DiagramException("The image could not be read.");
        var bounds = picture.CullRect;
        var width = (int)Math.Ceiling(bounds.Width * Scale);
        var height = (int)Math.Ceiling(bounds.Height * Scale);
        if (width is <= 0 or > MaxSide || height is <= 0 or > MaxSide)
        {
            throw new DiagramException("The image dimensions are out of range.");
        }

        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            canvas.Scale(Scale);
            canvas.Translate(-bounds.Left, -bounds.Top);
            canvas.DrawPicture(picture);
        }

        var colours = new HashSet<SKColor>(bitmap.Pixels);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return new DiagramImage(data.ToArray(), width, height, colours.Count);
    }

    /// <summary>Refuses anything that could run, or reach outside the document.</summary>
    private static void Check(string svg)
    {
        if (svg.Length > MaxSvg)
        {
            throw new DiagramException("The image is too large.");
        }

        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(svg), settings);
            var inStyle = false;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.ProcessingInstruction)
                {
                    throw new DiagramException("The image has processing instructions.");
                }

                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA && inStyle)
                {
                    CheckStyle(reader.Value);
                }

                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    inStyle = false;
                }

                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                if (reader.LocalName is "script" or "foreignObject" or "image" or "iframe" or "a")
                {
                    throw new DiagramException($"The image holds a forbidden element: {reader.LocalName}.");
                }

                inStyle = reader.LocalName == "style" && !reader.IsEmptyElement;
                var root = reader.Depth == 0;
                while (reader.MoveToNextAttribute())
                {
                    if (reader.LocalName == "href" && !reader.Value.StartsWith('#'))
                    {
                        throw new DiagramException("The image refers outside itself.");
                    }

                    if (reader.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new DiagramException("The image has an event handler.");
                    }

                    CheckStyle(reader.Value);
                    if (root && reader.LocalName is "width" or "height"
                        && double.TryParse(reader.Value, System.Globalization.CultureInfo.InvariantCulture, out var side)
                        && side * Scale > MaxSide)
                    {
                        throw new DiagramException("The image dimensions are out of range.");
                    }
                }

                reader.MoveToElement();
            }
        }
        catch (XmlException error)
        {
            throw new DiagramException("The image is not safe XML.", error);
        }
    }

    private static void CheckStyle(string value)
    {
        if (ExternalReference().IsMatch(value))
        {
            throw new DiagramException("The image refers outside itself.");
        }
    }

    [GeneratedRegex("@import|url\\(\\s*['\"]?(?!#)", RegexOptions.IgnoreCase)]
    private static partial Regex ExternalReference();
}
