using System.IO.Compression;
using System.Text;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Larik.Publishing;

namespace Larik.Tests.P06;

public class PublishingTests
{
    private const string Marker = "PRIVATE-MARKER";

    private static string Style => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "third-party", "chicago-author-date.csl"));

    private static PublicationRequest Sample => SampleManuscript.Request(Style);

    private static string Body(byte[] docx) => Part(docx, "word/document.xml");

    private static string Part(byte[] docx, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry(name)!.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    [Test]
    public async Task Both_outputs_hold_formatted_citations_native_notes_and_no_private_text()
    {
        var result = Publisher.Publish(Sample);
        await Assert.That(result.Diagnostics.Where(d => d.Blocks)).IsEmpty();
        var (markdown, docx, sidecar) = result.Publication!;

        await Assert.That(markdown).DoesNotContain("[@").And.DoesNotContain(Marker).And.DoesNotContain("larik://");
        await Assert.That(markdown).Contains("(Hassan 2025b, 2025a, 14)").And.Contains("2025a. *Alpha*").And.Contains("2025b. *Beta*").And.Contains("n.d.")
            .And.Contains("الخوارزمي").And.Contains("## References").And.Contains("```mermaid")
            .And.Contains("[^1]:").And.Contains("[^2]:");

        using var stream = new MemoryStream(docx);
        using var word = WordprocessingDocument.Open(stream, false);
        await Assert.That(new OpenXmlValidator().Validate(word).Select(e => $"{e.Part?.Uri} {e.Path?.XPath} {e.Description}")).IsEmpty();
        var main = word.MainDocumentPart!;
        await Assert.That(main.FootnotesPart!.Footnotes!.ChildElements.Count).IsEqualTo(4);
        await Assert.That(Body(docx)).Contains("footnoteReference").And.Contains("Hassan 2025a").And.Contains("bookmarkStart");
        await Assert.That(main.ImageParts.Count()).IsEqualTo(1);

        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            await Assert.That(await reader.ReadToEndAsync()).DoesNotContain(Marker);
        }

        await Assert.That(sidecar).DoesNotContain("uncited");
    }

    [Test]
    public async Task The_sidecar_alone_reproduces_the_publication()
    {
        var first = Publisher.Publish(Sample).Publication!;
        var second = Publisher.Publish(Sample with { Sources = first.Sources }).Publication!;
        await Assert.That(second.Markdown).IsEqualTo(first.Markdown);
        await Assert.That(second.Sources).IsEqualTo(first.Sources);
        await Assert.That(Publisher.DocxDigest(second.Docx)).IsEqualTo(Publisher.DocxDigest(first.Docx));
        using var parsed = JsonDocument.Parse(first.Sources);
        await Assert.That(parsed.RootElement.EnumerateArray().All(e => e.GetProperty("custom").GetString() == "kept")).IsTrue();
    }

    [Test]
    [Arguments("[@nobody]\n", "unknown-source")]
    [Arguments("![photo](assets/a.png)\n", "unsupported-content")]
    [Arguments(":::note\nx\n:::\n", "ambiguous-directive")]
    [Arguments("```mermaid\nflowchart TD\n  A -->\n```\n", "diagram")]
    public async Task Anything_that_would_be_lost_or_disclosed_stops_the_export(string source, string code)
    {
        var request = Sample with { Sections = [new Section(Guid.NewGuid(), "Chapter", 1, source)] };
        var result = Publisher.Publish(request);
        await Assert.That(result.Publication).IsNull();
        await Assert.That(result.Diagnostics.Select(d => d.Code)).Contains(code);
    }

    [Test]
    [Arguments("not json", 1, "invalid-sources")]
    [Arguments("[{\"title\":\"no key\"}]", 1, "invalid-sources")]
    [Arguments("[]", 7, "invalid-heading")]
    public async Task Bad_input_is_reported_rather_than_thrown(string sources, int level, string code)
    {
        var request = Sample with { Sources = sources, Sections = [new Section(Guid.NewGuid(), "Chapter", level, "text\n")] };
        var result = Publisher.Publish(request);
        await Assert.That(result.Publication).IsNull();
        await Assert.That(result.Diagnostics.Select(d => d.Code)).Contains(code);
    }

    [Test]
    public async Task A_diagram_renders_offline_to_an_image_with_visible_content()
    {
        var svg = DiagramRenderer.RenderSvg("flowchart TD\n  A[Start] --> B[مرحبا]\n");
        await Assert.That(svg).DoesNotContain("<script").And.DoesNotContain("foreignObject").And.DoesNotContain("var(");
        var image = DiagramRenderer.RenderPng(svg);
        await Assert.That(image.Width).IsBetween(50, 4096);
        await Assert.That(image.Height).IsBetween(50, 4096);
        await Assert.That(image.DistinctColours).IsGreaterThan(2);
    }

    [Test]
    [Arguments("<svg xmlns='http://www.w3.org/2000/svg'><script/></svg>")]
    [Arguments("<svg xmlns='http://www.w3.org/2000/svg'><image href='file:///c:/x.png'/></svg>")]
    [Arguments("<svg xmlns='http://www.w3.org/2000/svg'><rect fill='url(http://example.test/a)'/></svg>")]
    [Arguments("<!DOCTYPE svg SYSTEM 'http://example.test/a.dtd'><svg xmlns='http://www.w3.org/2000/svg'/>")]
    [Arguments("<svg xmlns='http://www.w3.org/2000/svg' width='100000' height='10'/>")]
    public async Task Hostile_or_oversized_images_are_refused(string svg)
    {
        await Assert.That(() => DiagramRenderer.RenderPng(svg)).Throws<DiagramException>();
    }
}
