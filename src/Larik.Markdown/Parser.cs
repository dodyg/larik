using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Markdown;

/// <summary>Larik Markdown v1: one parser configuration and the private-input rules.</summary>
public static partial class LarikMarkdown
{
    public const string DialectVersion = "larik-md-1";

    private const string DirectiveOpen = ":::metadata {scope=next}";

    public static MarkdownPipeline Pipeline { get; } = Build();

    public static MarkdownDocument Parse(string source) => Markdig.Markdown.Parse(source, Pipeline);

    /// <summary>Reads stored bytes. Text that is not UTF-8 publishes nothing.</summary>
    public static MarkdownAnalysis Analyze(ReadOnlySpan<byte> utf8)
    {
        if (System.Text.Unicode.Utf8.IsValid(utf8))
        {
            return Analyze(System.Text.Encoding.UTF8.GetString(utf8));
        }

        return new MarkdownAnalysis(
            new Dictionary<string, IReadOnlyList<string>>(), [], "", [],
            [new("invalid-encoding", 1, "The text is not UTF-8.")], new SourceMap("", []));
    }

    public static MarkdownAnalysis Analyze(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var diagnostics = new List<Diagnostic>();
        // Marks at the front would hide a header or a directive on the first line.
        var marks = source.Length - source.TrimStart('\uFEFF').Length;
        var lines = Lines(source[marks..]);
        var removed = new bool[lines.Count];
        var header = ReadHeader(lines, removed, diagnostics);
        var directives = ReadDirectives(lines, removed, diagnostics);
        var (publicSource, map) = Publish(source, marks, lines, removed);
        var citations = new List<Citation>();
        CheckSyntax(publicSource, citations, diagnostics);
        return new MarkdownAnalysis(header, directives, publicSource, citations, diagnostics, map);
    }

    /// <summary>The kept lines, and where each run of them came from.</summary>
    private static (string, SourceMap) Publish(string source, int offset, List<string> lines, bool[] removed)
    {
        var text = new System.Text.StringBuilder();
        var segments = new List<(int Public, int Source)>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (!removed[i])
            {
                segments.Add((text.Length, offset));
                text.Append(lines[i]);
            }

            offset += lines[i].Length;
        }

        return (text.ToString(), new SourceMap(source, segments));
    }

    private static MarkdownPipeline Build()
    {
        var builder = new MarkdownPipelineBuilder()
            .UsePreciseSourceLocation()
            .UsePipeTables()
            .UseTaskLists()
            .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
            .UseFootnotes()
            .DisableHtml();
        builder.InlineParsers.Insert(0, new CitationParser());
        return builder.Build();
    }

    /// <summary>Splits into lines that keep their terminators, so joining them restores the source.</summary>
    internal static List<string> Lines(string source)
    {
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i] == '\n' || (source[i] == '\r' && (i + 1 == source.Length || source[i + 1] != '\n')))
            {
                lines.Add(source[start..(i + 1)]);
                start = i + 1;
            }
        }

        if (start < source.Length)
        {
            lines.Add(source[start..]);
        }

        return lines;
    }

    private static string Text(string line) => line.TrimEnd('\r', '\n');

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> ReadHeader(
        List<string> lines, bool[] removed, List<Diagnostic> diagnostics)
    {
        var none = new Dictionary<string, IReadOnlyList<string>>();
        var first = lines.FindIndex(l => !string.IsNullOrWhiteSpace(l));
        if (first < 0 || Text(lines[first]).TrimEnd() != "---")
        {
            return none;
        }

        // A header needs a key after optional comments and blanks, otherwise this is a rule.
        var next = first + 1;
        while (next < lines.Count && (string.IsNullOrWhiteSpace(lines[next]) || lines[next].StartsWith('#')))
        {
            next++;
        }

        if (next >= lines.Count || !HeaderKey().IsMatch(lines[next]))
        {
            return none;
        }

        if (first != 0 || Text(lines[0]) != "---")
        {
            diagnostics.Add(new("ambiguous-header", first + 1, "This looks like a header that does not start the document exactly."));
            return none;
        }

        var close = lines.FindIndex(1, l => Text(l) == "---");
        if (close < 0)
        {
            diagnostics.Add(new("unclosed-header", 1, "The header has no closing line."));
            return none;
        }

        var lists = new HashSet<string>(StringComparer.Ordinal);
        var fields = RestrictedYaml.Read(string.Concat(lines.Skip(1).Take(close - 1)), out var problem, lists);
        if (fields is null)
        {
            diagnostics.Add(new("invalid-header", 1, problem));
            return none;
        }

        Array.Fill(removed, true, 0, close + 1);
        CheckFields(fields, lists, diagnostics);
        return fields;
    }

    /// <summary>The fields Larik reads. Others are kept as they are and stay private.</summary>
    private static void CheckFields(
        IReadOnlyDictionary<string, IReadOnlyList<string>> fields, HashSet<string> lists, List<Diagnostic> diagnostics)
    {
        foreach (var (key, values) in fields)
        {
            var problem = key switch
            {
                "title" or "language" when values.Count != 1 || lists.Contains(key) => "takes one value",
                // An empty value counts as no tags.
                "tags" when !lists.Contains(key) && values is not [""] => "takes a list",
                "word-target" when values.Count != 1 || !int.TryParse(
                    values[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _)
                    => "takes a whole number that is not negative",
                _ => null,
            };
            if (problem is not null)
            {
                diagnostics.Add(new("invalid-field", 1, $"The header field '{key}' {problem}.", Blocks: false));
            }
        }
    }

    private static List<ParagraphMetadata> ReadDirectives(List<string> lines, bool[] removed, List<Diagnostic> diagnostics)
    {
        var found = new List<(int Open, int Close, IReadOnlyDictionary<string, IReadOnlyList<string>> Fields)>();
        var from = 0;
        CheckUnclosedCode([.. lines.Select((l, i) => removed[i] ? l[Text(l).Length..] : l)], diagnostics);
        while (true)
        {
            // Parse again after each directive, so that its YAML cannot open or close a code block.
            var visible = lines.Select((l, i) => removed[i] ? l[Text(l).Length..] : l).ToList();
            var code = CodeLines(string.Concat(visible), lines.Count);
            var open = -1;
            for (var i = from; i < lines.Count && open < 0; i++)
            {
                if (!removed[i] && !code[i] && DirectiveMarker().IsMatch(visible[i]))
                {
                    open = i;
                }
            }

            if (open < 0)
            {
                break;
            }

            var close = Text(lines[open]) == DirectiveOpen ? lines.FindIndex(open + 1, l => Text(l) == ":::") : -1;
            if (close < 0)
            {
                diagnostics.Add(new("ambiguous-directive", open + 1, "A private directive is malformed or not closed."));
                break;
            }

            var fields = RestrictedYaml.Read(string.Concat(lines.Skip(open + 1).Take(close - open - 1)), out var problem);
            if (fields is null)
            {
                diagnostics.Add(new("invalid-directive", open + 1, problem));
                fields = new Dictionary<string, IReadOnlyList<string>>();
            }

            Array.Fill(removed, true, open, close - open + 1);
            found.Add((open, close, fields));
            from = close + 1;
        }

        CheckTargets(lines, removed, found.Select(f => (f.Open, f.Close)), diagnostics);
        return [.. found.Select(f => new ParagraphMetadata(f.Open + 1, f.Fields))];
    }

    private static void CheckTargets(
        List<string> lines, bool[] removed, IEnumerable<(int Open, int Close)> directives, List<Diagnostic> diagnostics)
    {
        foreach (var (open, close) in directives)
        {
            var next = close + 1;
            while (next < lines.Count && string.IsNullOrWhiteSpace(lines[next]))
            {
                next++;
            }

            var rest = next < lines.Count && !removed[next] ? Parse(string.Concat(lines.Skip(next))).FirstOrDefault() : null;
            if (rest is not ParagraphBlock)
            {
                diagnostics.Add(new("unbound-directive", open + 1, "The directive is not followed by an ordinary paragraph."));
            }
        }
    }

    /// <summary>
    /// A fence that is never closed swallows the rest of the document. A directive in there was most
    /// likely meant to be private, so nothing is certain about where the code ends.
    /// </summary>
    private static void CheckUnclosedCode(List<string> visible, List<Diagnostic> diagnostics)
    {
        var source = string.Concat(visible);
        foreach (var block in Parse(source).Descendants<FencedCodeBlock>().Where(b => b.ClosingFencedCharCount == 0))
        {
            if (SwallowedDirective().IsMatch(block.Lines.ToString()))
            {
                diagnostics.Add(new(
                    "directive-in-unclosed-code", block.Line + 1, "A code fence that is never closed holds a private directive."));
            }
        }
    }

    private static bool[] CodeLines(string source, int count)
    {
        var code = new bool[count];
        foreach (var block in Parse(source).Descendants<CodeBlock>())
        {
            var last = block.Line;
            for (var i = block.Span.Start; i <= block.Span.End && i < source.Length; i++)
            {
                last += source[i] == '\n' || (source[i] == '\r' && (i + 1 == source.Length || source[i + 1] != '\n')) ? 1 : 0;
            }

            for (var line = block.Line; line <= last && line < count; line++)
            {
                code[line] = true;
            }
        }

        return code;
    }

    private static void CheckSyntax(string source, List<Citation> citations, List<Diagnostic> diagnostics)
    {
        var document = Parse(source);
        foreach (var link in document.Descendants<LinkInline>())
        {
            if (link.FirstChild is LiteralInline label && label.Content.ToString().StartsWith('@'))
            {
                diagnostics.Add(Collision(link.Line));
            }
        }

        foreach (var definition in document.Descendants<LinkReferenceDefinition>())
        {
            if (definition.Label?.StartsWith('@') == true)
            {
                diagnostics.Add(Collision(definition.Line));
            }
        }

        foreach (var citation in document.Descendants<CitationInline>())
        {
            citations.Add(new(citation.Items, citation.Span.Start, citation.Span.Length));
        }

        // What still reads as a footnote or citation after parsing would be published literally.
        foreach (var block in document.Descendants<LeafBlock>().Where(b => b.Inline is not null))
        {
            var literal = string.Concat(block.Inline!.Descendants().Select(i => i switch
            {
                LiteralInline text => text.Content.ToString(),
                LinkDelimiterInline => "[",
                _ => " ",
            }));
            if (literal.Contains("[^", StringComparison.Ordinal))
            {
                diagnostics.Add(new("missing-footnote", block.Line + 1, "A footnote has no definition."));
            }

            if (UnsupportedCitation().IsMatch(literal))
            {
                diagnostics.Add(new("unsupported-citation", block.Line + 1, "A citation uses syntax that is not supported."));
            }
        }
    }

    private static Diagnostic Collision(int line) =>
        new("citation-link-collision", line + 1, "This reads both as a citation and as a link.", Blocks: false);

    [GeneratedRegex(@"(?m)(^|\r)[\s>\uFEFF]*(?:[-+*]\s+|\d+[.)]\s+)?:::")]
    private static partial Regex SwallowedDirective();

    [GeneratedRegex(@"^[\p{L}\p{N}_""'][^:]*:(\s|$)")]
    private static partial Regex HeaderKey();

    [GeneratedRegex(@"^[\s>\uFEFF]*(?:[-+*]\s+|\d+[.)]\s+)?:::")]
    private static partial Regex DirectiveMarker();

    [GeneratedRegex(@"\[[^\]]*(?<![\p{L}\p{N}])@[\p{L}\p{N}_]")]
    private static partial Regex UnsupportedCitation();
}
