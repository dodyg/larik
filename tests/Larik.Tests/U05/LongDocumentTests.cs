using System.Diagnostics;
using System.Text.RegularExpressions;
using FsCheck;
using FsCheck.Fluent;
using Larik.Desktop;
using Larik.Markdown;
using Larik.Tests.U01;
using Markdig.Syntax;

namespace Larik.Tests.U05;

/// <summary>Private directives are found in one pass, exactly where parsing again after each one finds them.</summary>
public sealed class LongDocumentTests
{
    private static readonly string[] Pieces =
    [
        ":::metadata {scope=next}\nnote: x\n:::\n", ":::metadata {scope=next}\nnote: x\n:::\n",
        ":::metadata {scope=next}\n```\n:::\n", ":::metadata {scope=next}\n~~~~\nnote: x\n:::\n", ":::metadata {scope=next}\n- a\n:::\n",
        ":::metadata {scope=next}\r\nnote: x\r\n:::\r\n", ":::metadata {scope=next}\nnote: x\n", "::: other\n", ":::\n", "    :::metadata {scope=next}\n",
        "\t:::metadata {scope=next}\n", "- :::metadata {scope=next}\n", "> :::metadata {scope=next}\n", "```\n", "```\n", "```text\n", "~~~\n", "````\n",
        "  ```\n", "> ```\n", "- ```\n", "- item\n", "1. one\n", "  more\n", "    four\n", "\tcode\n", "      six\n", "> quote\n", "\n", "\n", "\n", " \n", "\r",
        "words here\n", "words here\n", "Ünder\n", "# Head\n", "text\n---\n", "***\n", "a|b\n-|-\n1|2\n", "[x]: http://a\n", "[x]:\n", "[^1]: note\n",
        "[^1]: note\n\n    :::metadata {scope=next}\n", "see [^1] and [x]\n", "<div>\n", "`open\n", "\uFEFFword\n",
    ];

    [Test]
    public void Directives_are_found_where_parsing_again_after_each_one_finds_them() =>
        Prop.ForAll(Gen.Elements(Pieces).ListOf().Select(list => string.Concat(list)).ToArbitrary(), source =>
        {
            var first = Lines(source).FirstOrDefault(l => !string.IsNullOrWhiteSpace(l));
            if (first?.TrimStart('\uFEFF').StartsWith("---", StringComparison.Ordinal) == true)
            {
                return true;
            }

            var actual = LarikMarkdown.Analyze(source);
            return Reference(source) == Show(actual.PublicSource, actual.Metadata.Select(m => m.Line), actual.Diagnostics.Select(d => (d.Code, d.Line)));
        }).Check(Config.QuickThrowOnFailure.WithMaxTest(20_000).WithEndSize(24));

    [Test]
    public async Task A_note_before_a_fence_that_holds_a_directive_does_not_hide_an_open_fence_below()
    {
        const string Private = ":::metadata {scope=next}\nnote: x\n:::\n";
        var source = $"{Private}Under\n\tcode\n[^1]: note\n```\nsee [^1] and [x]\n{Private}words here\n```\n{Private}<div>\n{Private}\tcode\n````\n{Private}";
        var found = LarikMarkdown.Analyze(source);
        await Assert.That(Show(found.PublicSource, found.Metadata.Select(m => m.Line), found.Diagnostics.Select(d => (d.Code, d.Line))))
            .IsEqualTo(Reference(source));
        await Assert.That(found.Blocked).IsTrue();
    }

    [Test]
    public async Task A_lone_carriage_return_before_a_directive_does_not_hide_a_later_marker()
    {
        var found = LarikMarkdown.Analyze("word\n\r:::metadata {scope=next}\nnote: x\n:::\n:::\n- ```\n");
        await Assert.That(found.Diagnostics.Any(d => d is { Code: "ambiguous-directive", Line: 6 })).IsTrue();
        await Assert.That(found.Blocked).IsTrue();
    }

    [Test]
    public async Task Checking_and_reading_metadata_do_not_slow_down_with_each_directive()
    {
        var part = ":::metadata {scope=next}\nnote: n\n:::\nSome words.\n\n" + string.Concat(Enumerable.Repeat("Some **bold** words that go on for a line.\n\n- one\n- two\n\n", 200));
        var source = string.Concat(Enumerable.Repeat(part, 40));
        var after = source.Insert(source.IndexOf("words", StringComparison.Ordinal), "**");

        // Parsing again for every directive takes tens of seconds here.
        var clock = Stopwatch.StartNew();
        await Assert.That(Metadata.Kept(source, after)).IsTrue();
        await Assert.That(Metadata.Read(source).Count).IsEqualTo(40);
        await Assert.That(clock.Elapsed).IsLessThan(TimeSpan.FromSeconds(4));
    }

    [Test]
    public async Task A_field_s_box_follows_the_text_and_keeps_what_is_being_typed()
    {
        using var window = new Window();
        window.Type("---\nlanguage: en\n---\nfirst\n\n:::metadata {scope=next}\nnote: sea\n:::\nsecond\n");
        var inspector = window.Desk.Inspector!;
        string Box(int block) => inspector.Box(block, inspector.Blocks[block].Fields[0]).Document.GetText();
        await Assert.That(Box(1)).IsEqualTo("sea");

        await Assert.That(inspector.Propose(inspector.Blocks[1].Line, "note", ["salt"]) && inspector.Commit()).IsTrue();
        await Assert.That(Box(1)).IsEqualTo("salt");
        window.Desk.Left!.Controller.Execute(new Goo.TextCommand(Goo.TextCommandKind.Undo, false));
        await Assert.That(Box(1)).IsEqualTo("sea");

        // Typing above moves the block, and what is typed in its box stays with it.
        inspector.Box(1, inspector.Blocks[1].Fields[0]).Document.Apply(new Goo.TextChange(new Goo.TextRange(3, 0), "weed"));
        window.Desk.Left!.Buffer.Patch(window.Desk.Left.Buffer.Text.IndexOf("first", StringComparison.Ordinal), 0, "new\n\n");
        await Assert.That(Box(1)).IsEqualTo("seaweed");
        await Assert.That(Box(0)).IsEqualTo("en");
    }

    private static string Show(string text, IEnumerable<int> directives, IEnumerable<(string Code, int Line)> found) =>
        $"{text}|{string.Join(',', directives)}|" + string.Join(',', found
            .Where(d => d.Code is "ambiguous-directive" or "unbound-directive" or "directive-in-unclosed-code").Order());

    /// <summary>The rule as first written: the whole text is parsed again after each directive.</summary>
    private static string Reference(string source)
    {
        var lines = Lines(source.TrimStart('\uFEFF'));
        var removed = new bool[lines.Count];
        var problems = new List<(string, int)>();
        var found = new List<(int Open, int Close)>();
        string Visible() => string.Concat(lines.Select((l, i) => removed[i] ? " " + l[l.TrimEnd('\r', '\n').Length..] : l));
        foreach (var block in LarikMarkdown.Parse(Visible()).Descendants<FencedCodeBlock>().Where(b => b.ClosingFencedCharCount == 0))
        {
            if (Regex.IsMatch(block.Lines.ToString(), @"(?m)(^|\r)[\s>\uFEFF]*(?:[-+*]\s+|\d+[.)]\s+)?:::"))
            {
                problems.Add(("directive-in-unclosed-code", block.Line + 1));
            }
        }

        for (var from = 0; ;)
        {
            var code = new bool[lines.Count];
            var visible = Visible();
            foreach (var block in LarikMarkdown.Parse(visible).Descendants<CodeBlock>())
            {
                var last = block.Line + Lines(visible[block.Span.Start..Math.Min(visible.Length, block.Span.End + 1)] + ".").Count - 1;
                for (var line = block.Line; line <= last && line < code.Length; line++)
                {
                    code[line] = true;
                }
            }

            var open = Enumerable.Range(from, lines.Count - from).FirstOrDefault(
                i => !removed[i] && !code[i] && Regex.IsMatch(lines[i], @"^[\s>\uFEFF]*(?:[-+*]\s+|\d+[.)]\s+)?:::"), -1);
            if (open < 0)
            {
                break;
            }

            var close = lines[open].TrimEnd('\r', '\n') == ":::metadata {scope=next}"
                ? lines.FindIndex(open + 1, l => l.TrimEnd('\r', '\n') == ":::") : -1;
            if (close < 0)
            {
                problems.Add(("ambiguous-directive", open + 1));
                break;
            }

            Array.Fill(removed, true, open, close - open + 1);
            found.Add((open, close));
            from = close + 1;
        }

        foreach (var (open, close) in found)
        {
            var next = close + 1;
            while (next < lines.Count && string.IsNullOrWhiteSpace(lines[next]))
            {
                next++;
            }

            if (next >= lines.Count || removed[next] || LarikMarkdown.Parse(string.Concat(lines.Skip(next))).FirstOrDefault() is not ParagraphBlock)
            {
                problems.Add(("unbound-directive", open + 1));
            }
        }

        return Show(string.Concat(lines.Where((_, i) => !removed[i])), found.Select(f => f.Open + 1), problems);
    }

    private static List<string> Lines(string source) =>
        [.. Regex.Matches(source, @"[^\r\n]*(?:\r\n|\r|\n)|[^\r\n]+\z").Select(m => m.Value)];
}
