using System.Text;
using Larik.Markdown;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Tests.D09;

public sealed class ParserTests
{
    private const string Secret = "PRIVATE-SENTINEL";
    private static readonly string[] Endings = ["\n", "\r\n", "\r"];

    private static string Lines(string ending, params string[] lines) => string.Join(ending, lines) + ending;

    [Test]
    [Arguments("\n")]
    [Arguments("\r\n")]
    [Arguments("\r")]
    public async Task Header_and_directives_are_removed_and_every_public_character_maps_to_its_source(string ending)
    {
        var source = "\uFEFF" + Lines(ending,
            "---", $"note: {Secret}", "---", "# Título 𝄞", "", ":::metadata {scope=next}", $"note: {Secret}", ":::", "",
            "Bound paragraph [@key].");

        var result = LarikMarkdown.Analyze(source);

        await Assert.That(result.Blocked).IsFalse();
        await Assert.That(result.PublicSource).DoesNotContain(Secret);
        await Assert.That(result.PublicSource).StartsWith("# Título");
        for (var i = 0; i < result.PublicSource.Length; i++)
        {
            await Assert.That(source[result.Map.ToSource(i)]).IsEqualTo(result.PublicSource[i]);
        }

        var citation = result.Citations.Single();
        await Assert.That(source.Substring(result.Map.ToSource(citation.Start), citation.Length)).IsEqualTo("[@key]");
    }

    [Test]
    public async Task Utf8_offsets_map_to_utf16_offsets()
    {
        var source = "é 𝄞 [@k]";

        var result = LarikMarkdown.Analyze(Encoding.UTF8.GetBytes(source));

        var at = source.IndexOf('[');
        await Assert.That(result.Map.ToByte(at)).IsEqualTo(Encoding.UTF8.GetByteCount(source[..at]));
        await Assert.That(result.Map.ToByte(source.Length)).IsEqualTo(Encoding.UTF8.GetByteCount(source));
    }

    [Test]
    public async Task Bytes_that_are_not_utf8_block_and_publish_nothing()
    {
        var result = LarikMarkdown.Analyze([(byte)'a', 0xC3, 0x28]);

        await Assert.That(result.Blocked).IsTrue();
        await Assert.That(result.PublicSource).IsEqualTo("");
    }

    [Test]
    public async Task A_byte_order_mark_does_not_hide_the_first_heading()
    {
        var document = LarikMarkdown.Parse(LarikMarkdown.Analyze("\uFEFF# Title\n").PublicSource);

        await Assert.That(document[0]).IsTypeOf<HeadingBlock>();
    }

    [Test]
    public async Task A_directive_swallowed_by_an_unclosed_fence_blocks()
    {
        var source = Lines("\n", "```", "code", "", ":::metadata {scope=next}", $"note: {Secret}", ":::", "Paragraph.");

        var result = LarikMarkdown.Analyze(source);

        await Assert.That(result.Blocked).IsTrue();
        await Assert.That(result.Diagnostics.Select(d => d.Code)).Contains("directive-in-unclosed-code");
    }

    [Test]
    [Arguments("\n")]
    [Arguments("\r")]
    public async Task A_directive_quoted_in_closed_code_stays_literal(string ending)
    {
        var source = Lines(ending, "```", ":::metadata {scope=next}", ":::", "```", "", "    :::metadata {scope=next}");

        var result = LarikMarkdown.Analyze(source);

        await Assert.That(result.Blocked).IsFalse();
        await Assert.That(result.PublicSource).IsEqualTo(source);
    }

    [Test]
    [Arguments("{{")]
    [Arguments("{x|{")]
    [Arguments("{[")]
    [Arguments("k: v\n{x\n{y")]
    [Arguments("--- {{")]
    [Arguments("\uFEFF{x")]
    [Arguments("\"k\":{{")]
    public async Task Unclosed_flow_collections_are_refused_and_do_not_hang(string yaml)
    {
        var analysis = Task.Run(() => LarikMarkdown.Analyze($":::metadata {{scope=next}}\n{yaml}\n:::\ntext\n"));

        var finished = await Task.WhenAny(analysis, Task.Delay(TimeSpan.FromSeconds(10)));

        await Assert.That(finished).IsSameReferenceAs(analysis);
        await Assert.That((await analysis).Diagnostics.Select(d => d.Code)).Contains("invalid-directive");
    }

    [Test]
    public async Task Brackets_inside_quoted_and_plain_values_and_flat_lists_are_accepted()
    {
        var result = LarikMarkdown.Analyze("---\ntitle: \"A: {draft} [1]\"\nnote: see [1]\nother: \"{this}\"\ntags: [research, \"a]b\"] # two\n---\ntext\n");

        await Assert.That(result.Diagnostics).IsEmpty();
        await Assert.That(result.Header["tags"]).IsEquivalentTo(new[] { "research", "a]b" });
    }

    [Test]
    public async Task Html_stays_text_and_queries_stay_code()
    {
        var source = Lines("\n", "<script>alert(1)</script>", "", "```query", "select *", "```");

        var document = LarikMarkdown.Parse(source);

        await Assert.That(document.Descendants<HtmlBlock>()).IsEmpty();
        await Assert.That(document.Descendants<HtmlInline>()).IsEmpty();
        await Assert.That(document.Descendants<FencedCodeBlock>().Single().Info).IsEqualTo("query");
    }

    [Test]
    [Arguments("See [@key](https://example.invalid/x).\n")]
    [Arguments("See [@key].\n\n[@key]: https://example.invalid/x\n")]
    public async Task A_citation_that_collides_with_a_link_is_reported_with_its_line(string source)
    {
        var result = LarikMarkdown.Analyze(source);

        var collision = result.Diagnostics.Single(d => d.Code == "citation-link-collision");
        await Assert.That(collision.Line).IsGreaterThanOrEqualTo(1);
        await Assert.That(collision.Blocks).IsFalse();
    }

    [Test]
    public async Task Tokens_in_a_link_destination_are_not_expanded()
    {
        var result = LarikMarkdown.Analyze("[a](https://example.invalid/[@key])\n");

        await Assert.That(result.Citations).IsEmpty();
    }

    [Test]
    [Arguments("word-target: -5")]
    [Arguments("word-target: many")]
    [Arguments("tags: astronomy")]
    [Arguments("title: [a, b]")]
    public async Task A_known_header_field_of_the_wrong_shape_is_reported(string line)
    {
        var result = LarikMarkdown.Analyze($"---\n{line}\n---\ntext\n");

        await Assert.That(result.Diagnostics.Single().Code).IsEqualTo("invalid-field");
        await Assert.That(result.Blocked).IsFalse();
    }

    [Test]
    public async Task No_truncation_or_mixture_of_blocks_discloses_private_text()
    {
        string[][] blocks =
        [
            ["---", $"note: {Secret}", "---"],
            [":::metadata {scope=next}", $"note: {Secret}", ":::", "Paragraph."],
            [":::metadata {scope=next}", "tags:", $"  - {Secret}", ":::", "Another."],
            ["```", "code"],
            ["```"],
            ["# Heading"],
            ["> quoted"],
            ["- item"],
            ["<!--"],
            [""],
        ];
        var random = new Random(904);
        var disclosed = new List<string>();
        var checkedCases = 0;
        for (var run = 0; run < 20_000; run++)
        {
            var ending = Endings[random.Next(Endings.Length)];
            var lines = new List<string>();
            if (random.Next(2) == 0)
            {
                lines.AddRange(blocks[0]);
            }

            for (var block = random.Next(1, 6); block > 0; block--)
            {
                lines.AddRange(blocks[random.Next(1, blocks.Length)]);
                if (random.Next(2) == 0)
                {
                    lines.Add("");
                }
            }

            var source = (random.Next(4) == 0 ? "\uFEFF" : "") + Lines(ending, [.. lines]);
            source = source[..random.Next(source.Length / 2, source.Length + 1)];

            var result = LarikMarkdown.Analyze(source);

            checkedCases++;
            // Quoted in closed code is the one place where the words are literal text of the author.
            var literal = string.Concat(LarikMarkdown.Parse(result.PublicSource).Descendants<CodeBlock>()
                .Select(code => code.Lines.ToString()));
            var prose = result.PublicSource;
            if (!result.Blocked && prose.Contains(Secret, StringComparison.Ordinal)
                && !literal.Contains(Secret, StringComparison.Ordinal))
            {
                disclosed.Add(source.ReplaceLineEndings("\\n"));
            }
        }

        await Assert.That(disclosed.Take(3)).IsEmpty();
        await Assert.That(checkedCases).IsEqualTo(20_000);
    }

    [Test]
    public async Task Arbitrary_punctuation_never_throws()
    {
        const string alphabet = "-:{}[]()@^#>`~|&*!?\"' \t\n\ra1é\uFEFF\0";
        var random = new Random(905);
        for (var run = 0; run < 20_000; run++)
        {
            var body = new string([.. Enumerable.Range(0, random.Next(60)).Select(_ => alphabet[random.Next(alphabet.Length)])]);
            var source = run % 2 == 0 ? $"---\nk: {body}\n---\n{body}" : $":::metadata {{scope=next}}\n{body}\n:::\n{body}";

            await Assert.That(() => LarikMarkdown.Analyze(source)).ThrowsNothing();
        }
    }
}
