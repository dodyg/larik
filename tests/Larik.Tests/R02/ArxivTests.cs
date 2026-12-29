using Larik.Desktop;
using Larik.Publishing;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.R02;

public sealed class ArxivTests
{
    /// <summary>A made-up paper, shaped as arXiv answers.</summary>
    private const string Answer = """
        <?xml version="1.0" encoding="UTF-8"?>
        <feed xmlns="http://www.w3.org/2005/Atom" xmlns:arxiv="http://arxiv.org/schemas/atom">
          <title>ArXiv Query</title>
          <entry>
            <id>http://arxiv.org/abs/2001.00001v2</id>
            <published>2020-01-03T10:00:00Z</published>
            <title>Tides in
              Made-up Seas</title>
            <summary>  A synthetic abstract.
            </summary>
            <author><name>Ana Maria Lee</name></author>
            <author><name>Jan van der Berg</name></author>
            <author><name>Sam Diaz Jr.</name></author>
            <author><name>Imaginary Collaboration</name></author>
          </entry>
        </feed>
        """;

    [Test]
    public async Task Only_an_arxiv_link_or_identifier_is_looked_up()
    {
        foreach (var (given, id) in new[]
        {
            ("https://arxiv.org/abs/2001.00001", "2001.00001"),
            (" http://www.arxiv.org/pdf/2001.00001v2.pdf ", "2001.00001v2"),
            ("arxiv.org/html/2001.00001v1?x=1#s", "2001.00001v1"),
            ("arXiv:2001.00001", "2001.00001"),
            ("2001.00001", "2001.00001"),
            ("https://arxiv.org/abs/math.GT/0309136", "math.GT/0309136"),
            ("hep-th/9901001", "hep-th/9901001"),
            ("https://doi.org/10.48550/arXiv.2001.00001", "2001.00001"),
        })
        {
            await Assert.That(Arxiv.Id(given)).IsEqualTo(id);
        }

        foreach (var given in new[]
        {
            "", "Tides", "https://example.org/abs/2001.00001", "https://arxiv.org.example.org/abs/2001.00001",
            "2001.00001&max_results=100", "https://arxiv.org/abs/", "10.1000/tide",
        })
        {
            await Assert.That(Arxiv.Id(given)).IsNull();
        }
    }

    [Test]
    public async Task An_answer_from_arxiv_becomes_a_source()
    {
        var (csl, problem) = Arxiv.Read(Answer, "2001.00001");

        await Assert.That(problem).IsNull();
        var fields = References.Describe(csl!);
        await Assert.That(fields).IsEqualTo(new SourceFields(
            "lee2020", "article", "Tides in Made-up Seas",
            "Lee, Ana Maria\nvan der Berg, Jan\nDiaz, Sam\nImaginary Collaboration", "2020", "", "", "",
            "10.48550/arXiv.2001.00001", "https://arxiv.org/abs/2001.00001"));
        await Assert.That(csl).Contains("\"URL\":\"https://arxiv.org/abs/2001.00001\"").And.Contains("\"publisher\":\"arXiv\"")
            .And.Contains("\"abstract\":\"A synthetic abstract.\"").And.Contains("[[2020,1,3]]").And.Contains("\"suffix\":\"Jr.\"");
    }

    [Test]
    public async Task An_answer_without_a_paper_says_so()
    {
        foreach (var answer in new[]
        {
            "<feed xmlns=\"http://www.w3.org/2005/Atom\"/>",
            "<feed xmlns=\"http://www.w3.org/2005/Atom\"><entry><title>Error</title></entry></feed>",
            "<!DOCTYPE feed [<!ENTITY a \"a\">]><feed xmlns=\"http://www.w3.org/2005/Atom\">&a;</feed>",
            "not xml",
        })
        {
            var (csl, problem) = Arxiv.Read(answer, "2001.00001");

            await Assert.That(csl).IsNull();
            await Assert.That(problem).IsNotNull();
        }
    }

    [Test]
    [NotInParallel]
    public async Task A_pasted_arxiv_link_fills_the_form_and_nothing_is_asked_before_the_press()
    {
        var asked = new List<string>();
        using var window = new Window(arxiv: id =>
        {
            asked.Add(id);
            return Task.FromResult(Answer);
        });
        using var host = new U05.OutlinerTests.Host(window, height: 1600);
        host.Press("Library");
        host.Press("Sources");
        host.Press("All sources");
        host.Press("New source");
        host.Press("arXiv link or ID");
        host.Type("https://arxiv.org/abs/2001.00001");
        await Assert.That(asked).IsEmpty();

        host.Press("Fill from arXiv");
        await O11.Eventually.IsAsync(() => window.Desk.Message, "Filled in from arXiv. Check it, then save the source.");
        host.Frame();
        host.Press("Save source");
        await O11.Eventually.IsAsync(() => $"{window.Workspace.Sources.Count}", "1");

        await Assert.That(asked).IsEquivalentTo(new[] { "2001.00001" });
        var source = window.Workspace.Sources.Single();
        await Assert.That(source.Key).IsEqualTo("lee2020");
        await Assert.That(References.Describe(source.Csl).Title).IsEqualTo("Tides in Made-up Seas");
        await Assert.That(source.Csl).Contains("https://arxiv.org/abs/2001.00001");
    }
}
