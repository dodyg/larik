using Larik.Markdown;

namespace Larik.Tests.P06;

public class AnalysisTests
{
    private const string Marker = "PRIVATE-MARKER";

    [Test]
    public async Task Private_header_and_directive_are_removed_and_everything_else_is_byte_exact()
    {
        var source = $"---\r\ntitle: The Survey\r\nsecret: {Marker}\r\ntags: [research, astronomy]\r\n---\r\n\r\n"
            + $":::metadata {{scope=next}}\r\nstatus: {Marker}\r\n:::\r\n\r\nKept  \r\nline é مرحبا 𝄞\r\n\r\n---\r\nafter rule\r\n";
        var result = LarikMarkdown.Analyze(source);

        await Assert.That(result.Blocked).IsFalse();
        await Assert.That(result.PublicSource).IsEqualTo("\r\n\r\nKept  \r\nline é مرحبا 𝄞\r\n\r\n---\r\nafter rule\r\n");
        await Assert.That(result.Header["title"].Single()).IsEqualTo("The Survey");
        await Assert.That(result.Header["tags"]).Count().IsEqualTo(2);
        await Assert.That(result.Metadata.Single().Fields["status"].Single()).IsEqualTo(Marker);
    }

    [Test]
    [Arguments("---\ntitle: x\n")]
    [Arguments("---\ntitle: x\ntitle: y\n---\n")]
    [Arguments("---\na: &x 1\nb: *x\n---\n")]
    [Arguments("---\na: !custom 1\n---\n")]
    [Arguments("---\na:\n  b:\n    c: 1\n---\n")]
    [Arguments("--- \ntitle: x\n---\n")]
    [Arguments("\n---\ntitle: x\n---\n")]
    [Arguments(":::metadata {scope=next}\nstatus: x\n\ntext\n")]
    [Arguments(":::metadata {scope=all}\nstatus: x\n:::\n\ntext\n")]
    [Arguments(":::note\nx\n:::\n")]
    [Arguments("> :::metadata {scope=next}\n> status: x\n> :::\n")]
    [Arguments("- item\n\n  :::metadata {scope=next}\n  status: x\n  :::\n")]
    [Arguments("- item\n\n  ```\n  code\n:::metadata {scope=next}\nstatus: x\n")]
    [Arguments(":::metadata {scope=next}\nstatus: x\n:::\n\n# heading, not a paragraph\n")]
    public async Task An_uncertain_private_boundary_blocks_disclosure(string source)
    {
        var result = LarikMarkdown.Analyze(source);
        await Assert.That(result.Blocked).IsTrue();
        await Assert.That(result.Diagnostics.Where(d => d.Blocks).All(d => d.Line >= 1)).IsTrue();
    }

    [Test]
    public async Task Literal_code_keeps_directive_text_and_an_opening_rule_stays_markdown()
    {
        var source = "---\n\nplain rule above\n\n```\n:::metadata {scope=next}\n```\n\n    :::note\n";
        var result = LarikMarkdown.Analyze(source);
        await Assert.That(result.Blocked).IsFalse();
        await Assert.That(result.PublicSource).IsEqualTo(source);
    }

    [Test]
    public async Task Citations_are_found_outside_code_and_link_destinations_only()
    {
        var source = "See [@hassan2025, p. 14] and [@a; @b, pp. 2-3].[^m] `[@code]` [x](http://e.test/[@dest])\n\n"
            + "```\n[@fenced]\n```\n\n[^m]: note [@c]\n";
        var citations = LarikMarkdown.Analyze(source).Citations;

        await Assert.That(string.Join(",", citations.SelectMany(c => c.Items).Select(i => $"{i.Id}:{i.Label}:{i.Locator}")))
            .IsEqualTo("hassan2025:page:14,a::,b:page:2-3,c::");
    }

    [Test]
    [Arguments("text [^missing] here\n", "missing-footnote")]
    [Arguments("[see @a]\n", "unsupported-citation")]
    [Arguments("[@a, somewhere]\n", "unsupported-citation")]
    public async Task Syntax_that_would_be_lost_is_reported(string source, string code)
    {
        var result = LarikMarkdown.Analyze(source);
        await Assert.That(result.Diagnostics.Any(d => d.Code == code && d.Blocks)).IsTrue();
    }
}
