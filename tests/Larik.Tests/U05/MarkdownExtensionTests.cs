using System.IO.Compression;
using Larik.Desktop;
using Larik.Markdown;
using Larik.Publishing;

namespace Larik.Tests.U05;

/// <summary>Abbreviations, citations, figures, footers and footnotes, as Markdig reads them.</summary>
public sealed class MarkdownExtensionTests
{
    private static List<ReaderLine> Read(string source)
    {
        var analysis = LarikMarkdown.Analyze(source);
        return [.. ReaderText.Lines(Guid.Empty, analysis.PublicSource, analysis.Map)];
    }

    [Test]
    public async Task An_abbreviation_shows_its_word_and_knows_its_meaning()
    {
        const string source = "The HTML page.\n\n*[HTML]: Hyper Text Markup Language\n";
        var lines = Read(source);

        await Assert.That(string.Join('|', lines.Select(l => l.Text))).IsEqualTo("The HTML page.");
        var run = lines[0].Runs.Single(r => r.Style == ReaderStyle.Abbreviation);
        await Assert.That(run.Text).IsEqualTo("HTML");
        await Assert.That(run.Meaning).IsEqualTo("Hyper Text Markup Language");
        await Assert.That(WordCounter.CountSource(source).Body).IsEqualTo(3);
    }

    [Test]
    public async Task An_abbreviation_stays_among_the_words_of_captions_and_link_labels()
    {
        const string definition = "\n*[HTML]: Hyper Text Markup Language\n";
        var placed = Placements.Find("![An HTML page](x.png)\n: The HTML source\n" + definition).Single();
        var heading = LarikMarkdown.Parse("# About HTML\n" + definition)
            .OfType<Markdig.Syntax.HeadingBlock>().Single();

        await Assert.That(placed.Alt).IsEqualTo("An HTML page");
        await Assert.That(placed.Caption).IsEqualTo("The HTML source");
        await Assert.That(LarikMarkdown.Letters(heading.Inline!)).IsEqualTo("About HTML");
    }

    [Test]
    public async Task A_cited_title_is_italic_and_not_bold()
    {
        var line = Read("I read \"\"Walls\"\" today.\n").Single();

        await Assert.That(line.Text).IsEqualTo("I read Walls today.");
        await Assert.That(line.Runs.Single(r => r.Text == "Walls").Style).IsEqualTo(ReaderStyle.Emphasis);
    }

    [Test]
    public async Task A_figure_has_its_content_and_caption_and_a_footer_is_set_apart()
    {
        var lines = Read("^^^\nSome art\n^^^ A *caption*\n\n^^ Set in Garamond\n");

        await Assert.That(string.Join('|', lines.Select(l => $"{l.Kind}:{l.Text}")))
            .IsEqualTo("Text:Some art|Caption:A caption|Footer:Set in Garamond");
    }

    [Test]
    public async Task A_footnote_is_marked_and_listed()
    {
        var lines = Read("Claim.[^a]\n\n[^a]: The proof.\n");

        await Assert.That(string.Join('|', lines.Select(l => $"{l.Mark}{l.Text}"))).IsEqualTo("Claim.[1]|1.The proof.");
    }

    [Test]
    public async Task All_of_them_go_into_Word_and_Markdown()
    {
        const string source = "The HTML of \"\"Walls\"\".[^a]\n\n^^^\nArt\n^^^ A caption\n\n^^ Set in Garamond\n\n"
            + "*[HTML]: Hyper Text Markup Language\n\n[^a]: The proof.\n";

        var result = Publisher.Publish(new PublicationRequest([new(Guid.NewGuid(), null, 1, source)], "", "[]"));

        await Assert.That(string.Join(' ', result.Diagnostics.Select(d => d.Message))).IsEmpty();
        using var zip = new ZipArchive(new MemoryStream(result.Publication!.Docx));
        using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
        var xml = await reader.ReadToEndAsync();
        await Assert.That(xml).Contains(">HTML<").And.Contains(">Walls<").And.Contains("Caption")
            .And.Contains("FooterText").And.Contains("Set in Garamond").And.DoesNotContain("Hyper Text");
        await Assert.That(result.Publication.Markdown).Contains("*[HTML]: Hyper Text Markup Language").And.Contains("^^^ A caption");
    }
}
