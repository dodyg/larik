using System.Security.Cryptography;
using System.Text;
using Larik.Publishing;

namespace Larik.Desktop;

/// <summary>
/// P06 published smoke path: publishes the synthetic manuscript with the given style and prints
/// digests that can be compared across targets.
/// </summary>
internal static class PublishProbe
{
    public static int Run(string root, string stylePath)
    {
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            Console.Error.WriteLine("The probe directory must be new or empty.");
            return 2;
        }

        Directory.CreateDirectory(root);
        var result = Publisher.Publish(SampleManuscript.Request(File.ReadAllText(stylePath)));
        if (result.Publication is not { } publication)
        {
            foreach (var diagnostic in result.Diagnostics)
            {
                Console.Error.WriteLine($"{diagnostic.Code} line {diagnostic.Line}: {diagnostic.Message}");
            }

            return 1;
        }

        var image = DiagramRenderer.RenderPng(DiagramRenderer.RenderSvg("flowchart TD\n  A[Measure] --> B[مرحبا]\n"));
        File.WriteAllText(Path.Combine(root, "publication.md"), publication.Markdown);
        File.WriteAllBytes(Path.Combine(root, "publication.docx"), publication.Docx);
        File.WriteAllText(Path.Combine(root, "sources.json"), publication.Sources);
        File.WriteAllBytes(Path.Combine(root, "diagram.png"), image.Png);

        Console.WriteLine($"markdown {Digest(Encoding.UTF8.GetBytes(publication.Markdown))}");
        Console.WriteLine($"sources  {Digest(Encoding.UTF8.GetBytes(publication.Sources))}");
        Console.WriteLine($"docx     {Publisher.DocxDigest(publication.Docx)}");
        Console.WriteLine($"diagram  {Digest(image.Png)} {image.Width}x{image.Height}");
        return 0;
    }

    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
