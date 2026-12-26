using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using DocumentFormat.OpenXml.Wordprocessing;
using Larik.Desktop;
using Larik.Publishing;
using SkiaSharp;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.R05;

public sealed class WordTests
{
    private const string Chapter = """
        Opening *emphasis*, **strong** and [a link](https://example.invalid/x).[^a]

        - first
        - second

        > quoted 城壁 and مرحبا

        ![North wall](asset://ASSET)
        : Before the repair

        ```mermaid
        flowchart TD
          A[Start] --> B[End]
        ```

        Cited [@smith].

        [^a]: A note.
        """;

    private static async Task<Guid> Scene(Window window, string title, string text)
    {
        var id = window.Workspace.CreateDocument(title);
        window.Workspace.Replace(id, text);
        await window.Workspace.FlushAsync();
        return id;
    }

    private static async Task<(Window Window, string Path, HashSet<Guid> Left)> Book()
    {
        var window = new Window();
        using var bitmap = new SKBitmap(8, 8);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        var jpeg = data.ToArray();
        // A JPEG comment segment stands for whatever a camera or editor leaves in a file.
        var comment = Encoding.ASCII.GetBytes("MARKER-EXIF");
        byte[] marked = [.. jpeg[..2], 0xFF, 0xFE, 0, (byte)(comment.Length + 2), .. comment, .. jpeg[2..]];
        var asset = (await window.Workspace.AddImageAsync(marked, "MARKER-FILENAME.jpg")).Asset!.AssetId;

        var sources = System.IO.Path.Combine(window.Root, "sources.json");
        await File.WriteAllTextAsync(sources, """
            [{"id":"smith","type":"book","title":"Walls","author":[{"family":"Smith"}],"note":"MARKER-SOURCENOTE"},
             {"id":"other","type":"book","title":"MARKER-UNCITED"}]
            """);
        await window.Workspace.ImportSourcesAsync(sources);
        window.Workspace.Style = System.IO.Path.Combine(AppContext.BaseDirectory, "third-party", "chicago-author-date.csl");

        await Scene(window, "Shown", Chapter.Replace("ASSET", asset.ToString("N"), StringComparison.Ordinal));
        var excluded = await Scene(window, "MARKER-EXCLUDEDTITLE", "MARKER-EXCLUDED\n");
        var trashed = await Scene(window, "gone", "MARKER-TRASH\n");
        await window.Workspace.TrashAsync(trashed);
        window.Workspace.CreateDocument("note");
        var research = window.Workspace.CreateDocument("MARKER-RESEARCHTITLE");
        window.Workspace.Move(research, window.Workspace.ResearchId, 0);
        window.Workspace.Replace(research, "MARKER-RESEARCH\n");
        var snapshot = await Scene(window, "Kept", "MARKER-SNAPSHOT\n");
        await window.Workspace.NameRevisionAsync(snapshot, "MARKER-DRAFTNAME");
        window.Workspace.Replace(snapshot, "Replaced.\n");
        await window.Workspace.FlushAsync();
        return (window, System.IO.Path.Combine(window.Root, "book.docx"), [excluded]);
    }

    private static string Everything(string docx)
    {
        using var zip = ZipFile.OpenRead(docx);
        var text = new StringBuilder();
        foreach (var entry in zip.Entries)
        {
            using var copy = new MemoryStream();
            using (var stream = entry.Open())
            {
                stream.CopyTo(copy);
            }

            text.Append(entry.FullName).Append(' ').Append(Encoding.Latin1.GetString(copy.ToArray()))
                .Append(Encoding.UTF8.GetString(copy.ToArray()));
        }

        return text.ToString();
    }

    [Test]
    public async Task Word_gets_native_parts_for_each_kind_of_content()
    {
        var (window, path, left) = await Book();
        using var opened = window;
        // Diagrams are drawn by their module, which is off until it is turned on.
        await window.Workspace.EnableModuleAsync(MermaidModule.Id);

        var result = await window.Workspace.ExportWordAsync(path, left, false);

        await Assert.That(result.Outcome).IsEqualTo(ExportOutcome.Written);
        if (Environment.GetEnvironmentVariable("LARIK_KEEP_DOCX") is { Length: > 0 } keep)
        {
            File.Copy(path, keep, overwrite: true);
        }

        using var document = WordprocessingDocument.Open(path, false);
        var main = document.MainDocumentPart!;
        var body = main.Document!.Body!;
        var styles = body.Descendants<ParagraphStyleId>().Select(s => s.Val!.Value).ToList();
        await Assert.That(styles).Contains("Quote").And.Contains("Caption").And.Contains("Bibliography");
        await Assert.That(body.Descendants<NumberingProperties>().Count()).IsEqualTo(2);
        await Assert.That(body.Descendants<Italic>().Any() && body.Descendants<Bold>().Any()).IsTrue();
        await Assert.That(main.HyperlinkRelationships.Single().Uri.ToString()).IsEqualTo("https://example.invalid/x");
        await Assert.That(main.FootnotesPart!.Footnotes!.InnerText).Contains("A note.");
        await Assert.That(main.ImageParts.Count()).IsEqualTo(2);
        await Assert.That(body.Descendants<DocumentFormat.OpenXml.Drawing.Wordprocessing.DocProperties>()
            .Select(p => p.Description!.Value)).Contains("North wall");
        await Assert.That(body.InnerText).Contains("城壁").And.Contains("مرحبا").And.Contains("Before the repair")
            .And.Contains("Smith");
        await Assert.That(new OpenXmlValidator().Validate(document).Select(e => e.Description)).IsEmpty();
    }

    [Test]
    public async Task Nothing_private_is_in_any_part_and_a_file_is_replaced_only_when_confirmed()
    {
        var (window, path, left) = await Book();
        using var opened = window;
        await window.Workspace.ExportWordAsync(path, left, false, diagramsAsCode: true);
        var markdown = System.IO.Path.Combine(window.Root, "book.md");
        await window.Workspace.ExportMarkdownAsync(markdown, left, false);

        var text = Everything(path);
        await Assert.That(text).DoesNotContain("MARKER-");
        await Assert.That(await File.ReadAllTextAsync(markdown)).DoesNotContain("MARKER-");

        var again = await window.Workspace.ExportWordAsync(path, left, false, diagramsAsCode: true);
        await Assert.That(again.Outcome).IsEqualTo(ExportOutcome.ConfirmReplace);
    }

    [Test]
    public async Task A_diagram_that_cannot_be_drawn_is_located_and_the_old_document_stays()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(MermaidModule.Id);
        var good = "```mermaid\nflowchart TD\n  A --> B\n```\n";
        var scene = await Scene(window, "Plans", good);
        var path = System.IO.Path.Combine(window.Root, "book.docx");
        await window.Workspace.ExportWordAsync(path, new HashSet<Guid>(), false);
        var before = await File.ReadAllBytesAsync(path);
        window.Workspace.Replace(scene, "Text.\n\n```mermaid\nflowchart TD\n  A --> \n```\n");

        var failed = await window.Workspace.ExportWordAsync(path, new HashSet<Guid>(), true);

        await Assert.That(failed.Outcome).IsEqualTo(ExportOutcome.Failed);
        await Assert.That(failed.Reason!).Contains("Plans, line 3");
        await Assert.That(await File.ReadAllBytesAsync(path)).IsEquivalentTo(before);
        var markdown = System.IO.Path.Combine(window.Root, "book.md");
        await window.Workspace.ExportMarkdownAsync(markdown, new HashSet<Guid>(), false);
        await Assert.That(await File.ReadAllTextAsync(markdown)).Contains("A --> ");
    }
}
