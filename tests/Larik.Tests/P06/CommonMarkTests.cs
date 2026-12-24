using System.Text.Json;
using Larik.Markdown;
using Markdig;

namespace Larik.Tests.P06;

/// <summary>Holds the parser and the Larik dialect to CommonMark 0.31.2.</summary>
public class CommonMarkTests
{
    private static List<(int Id, string Source, string Html)> Cases()
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "third-party", "commonmark-0.31.2.json")));
        return [.. json.RootElement.EnumerateArray().Select(e =>
            (e.GetProperty("example").GetInt32(), e.GetProperty("markdown").GetString()!, e.GetProperty("html").GetString()!))];
    }

    /// <summary>Markdig starts list item content on the same line, which changes no meaning.</summary>
    private static string Layout(string html) => html.Replace("<li>\n", "<li>", StringComparison.Ordinal);

    private static string Failing(MarkdownPipeline pipeline) => string.Join(
        ",", Cases().Where(c => Layout(Markdig.Markdown.ToHtml(c.Source, pipeline)) != Layout(c.Html)).Select(c => c.Id));

    [Test]
    public async Task The_parser_passes_every_case_and_the_dialect_differs_only_because_raw_HTML_is_inert()
    {
        await Assert.That(Cases()).Count().IsEqualTo(652);
        await Assert.That(Failing(new MarkdownPipelineBuilder().Build())).IsEqualTo("");
        var inert = Failing(new MarkdownPipelineBuilder().DisableHtml().Build());
        await Assert.That(Failing(LarikMarkdown.Pipeline)).IsEqualTo(inert);
    }
}
