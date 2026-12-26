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

    /// <summary>The words of a heading or a label, without its marks.</summary>
    public static string Letters(ContainerInline inlines) => string.Concat(inlines.Descendants().Select(inline => inline switch
    {
        LiteralInline literal => literal.Content.ToString(),
        Markdig.Extensions.Abbreviations.AbbreviationInline abbreviation => abbreviation.Abbreviation.Label,
        _ => "",
    }));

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
        var (header, directives, publicSource, map) = Separate(source, diagnostics);
        var citations = new List<Citation>();
        CheckSyntax(publicSource, citations, diagnostics);
        return new MarkdownAnalysis(header, directives, publicSource, citations, diagnostics, map);
    }

    /// <summary>The private blocks and the findings about them, without a look at the public text.</summary>
    public static MarkdownAnalysis Private(string source)
    {
        var diagnostics = new List<Diagnostic>();
        var (header, directives, publicSource, map) = Separate(source, diagnostics);
        return new MarkdownAnalysis(header, directives, publicSource, [], diagnostics, map);
    }

    private static (IReadOnlyDictionary<string, IReadOnlyList<string>>, List<ParagraphMetadata>, string, SourceMap) Separate(
        string source, List<Diagnostic> diagnostics)
    {
        // Marks at the front would hide a header or a directive on the first line.
        var marks = source.Length - source.TrimStart('\uFEFF').Length;
        var lines = Lines(source[marks..]);
        var removed = new bool[lines.Count];
        var header = ReadHeader(lines, removed, diagnostics);
        var directives = ReadDirectives(lines, removed, diagnostics);
        var (publicSource, map) = Publish(source, marks, lines, removed);
        return (header, directives, publicSource, map);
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
                // Lines that follow each other are one run, so that looking a place up stays short.
                if (segments.Count == 0 || removed[i - 1])
                {
                    segments.Add((text.Length, offset));
                }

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
            .UseAbbreviations()
            .UseCitations()
            .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
            .UseFigures()
            .UseFooters()
            .UseFootnotes()
            .UseEmojiAndSmiley(EmojiNames.Mapping())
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

    /// <summary>A blank line in place of this one. The space keeps its ending apart from a lone carriage return before it.</summary>
    private static string Blank(string line) => " " + line[Text(line).Length..];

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
        if (!lines.Any(l => l.Contains(":::", StringComparison.Ordinal)))
        {
            return [];
        }

        var visible = lines.Select((l, i) => removed[i] ? Blank(l) : l).ToList();
        CheckUnclosedCode(visible, diagnostics);
        // Text before the anchor cannot change what is code after it.
        var anchor = 0;
        // What is code in the whole text, once that had to be read.
        bool[]? code = null;
        var fenceOpen = false;
        bool Note(string line) => line.Contains("[^", StringComparison.Ordinal) && line.Contains("]:", StringComparison.Ordinal);
        while (true)
        {
            var open = -1;
            for (var i = from; i < lines.Count; i++)
            {
                if (removed[i] || !DirectiveMarker().IsMatch(visible[i]))
                {
                    continue;
                }

                // The lines up to this one tell whether it is code, except in two cases. A fence counts as code
                // only when it is closed further down, and a note only when something refers to it.
                if (code is null && (visible.Take(anchor..i).Any(Note)
                    || CodeLines(visible, anchor, i + 1, out fenceOpen)[i - anchor] || fenceOpen))
                {
                    code = CodeLines(visible, 0, lines.Count, out fenceOpen);
                }

                if (code?[i] != true)
                {
                    open = i;
                    break;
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

            // Parse again after each directive, so that its YAML cannot open or close a code block.
            for (var i = open; i <= close; i++)
            {
                visible[i] = Blank(lines[i]);
            }

            // With no fence open, a letter at the margin after a blank line ends every block before it. After a
            // look at the whole text it is not known whether one was open just here, so there must be none.
            var next = visible.FindIndex(from, l => !string.IsNullOrWhiteSpace(l));
            var certain = !fenceOpen && (code is null || !visible.Take(anchor..from).Any(
                l => l.Contains("```", StringComparison.Ordinal) || l.Contains("~~~", StringComparison.Ordinal)));
            if (certain && next >= 0 && char.IsLetter(visible[next][0]))
            {
                anchor = next;
            }

            code = null;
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

            // A blank line ends a paragraph, so one that is found before it needs no look at the rest.
            var blank = lines.FindIndex(Math.Min(next, lines.Count), string.IsNullOrWhiteSpace);
            var bound = next < lines.Count && !removed[next]
                && ((blank > 0 && Parse(string.Concat(lines.Take(next..blank))).FirstOrDefault() is ParagraphBlock)
                    || Parse(string.Concat(lines.Skip(next))).FirstOrDefault() is ParagraphBlock);
            if (!bound)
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
        if (!visible.Any(l => l.Contains("```", StringComparison.Ordinal) || l.Contains("~~~", StringComparison.Ordinal)))
        {
            return;
        }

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

    /// <summary>Which of the lines from one up to another are code, when they are read on their own.</summary>
    private static bool[] CodeLines(List<string> lines, int from, int to, out bool fenceOpen)
    {
        fenceOpen = false;
        var source = string.Concat(lines.Take(from..to));
        var count = to - from;
        var code = new bool[count];
        foreach (var block in Parse(source).Descendants<CodeBlock>())
        {
            fenceOpen |= block is FencedCodeBlock { ClosingFencedCharCount: 0 };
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
