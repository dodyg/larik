using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Larik.Markdown;

public enum MetadataScope
{
    Document,
    Paragraph,
}

public sealed record MetadataField(string Key, IReadOnlyList<string> Values);

/// <summary>
/// The header or one paragraph directive, as the inspector sees it. <see cref="Line"/> counts from 1.
/// A block with a <see cref="Problem"/> is edited in the source only.
/// </summary>
public sealed record MetadataBlock(MetadataScope Scope, int Line, IReadOnlyList<MetadataField> Fields, string? Problem);

/// <summary>One replacement, in UTF-16 units, against the source with the digest <see cref="Base"/>.</summary>
public sealed record MetadataPatch(string Base, int Start, int Length, string Inserted)
{
    /// <summary>The patched source, or null when the source is not the one the patch was made for.</summary>
    public string? Apply(string source) =>
        Metadata.Digest(source) == Base ? string.Concat(source.AsSpan(0, Start), Inserted, source.AsSpan(Start + Length)) : null;
}

/// <summary>Either a patch or why there is none.</summary>
public sealed record MetadataEdit(MetadataPatch? Patch, string? Problem);

/// <summary>Where the value of a field comes from, strongest first.</summary>
public enum ValueOrigin
{
    Paragraph,
    Document,
    Default,
    None,
}

public sealed record EffectiveValue(IReadOnlyList<string> Values, ValueOrigin Origin);

/// <summary>What applies when the Markdown says nothing: the binder's title and the project's language.</summary>
public sealed record MetadataDefaults(string Title, string? Language = null);

/// <summary>
/// Reads and patches private metadata without regenerating it. A patch touches one value or one
/// line, and is returned only after the result has been parsed again and compared.
/// </summary>
public static partial class Metadata
{
    private const string Edit = "Edit this in the source.";

    public static IReadOnlyList<MetadataBlock> Read(string source) => [.. Locate(source).Select(found => found.Block)];

    /// <summary>The value in force. Only a paragraph's language overrides the document's.</summary>
    public static EffectiveValue Effective(string source, string key, MetadataDefaults defaults, int? paragraphLine = null) =>
        Effective(Read(source), key, defaults, paragraphLine);

    public static EffectiveValue Effective(
        IReadOnlyList<MetadataBlock> blocks, string key, MetadataDefaults defaults, int? paragraphLine = null)
    {
        if (paragraphLine is { } line && key == "language"
            && blocks.FirstOrDefault(b => b.Scope == MetadataScope.Paragraph && b.Line == line) is { } paragraph
            && paragraph.Fields.FirstOrDefault(f => f.Key == key) is { } local)
        {
            return new(local.Values, ValueOrigin.Paragraph);
        }

        if (blocks.FirstOrDefault(b => b.Scope == MetadataScope.Document)?.Fields.FirstOrDefault(f => f.Key == key) is { } own)
        {
            return new(own.Values, ValueOrigin.Document);
        }

        var fallback = key switch { "title" => defaults.Title, "language" => defaults.Language, _ => null };
        return fallback is null ? new([], ValueOrigin.None) : new([fallback], ValueOrigin.Default);
    }

    /// <summary>
    /// Sets one field of the block that starts at <paramref name="line"/>, or removes it when
    /// <paramref name="values"/> is null. Line 0 means a document header that does not exist yet.
    /// </summary>
    public static MetadataEdit Change(string source, int line, string key, IReadOnlyList<string>? values)
    {
        if (!PlainKey().IsMatch(key))
        {
            return Refuse("A field name has only letters, digits, hyphens and underscores.");
        }

        if (values is not null && (values.Count == 0 && key != "tags" || values.Any(v => v.Any(char.IsControl))))
        {
            return Refuse("A value is one line of text.");
        }

        var blocks = Locate(source);
        if (line == 0)
        {
            return values is null || blocks.Any(b => b.Block.Scope == MetadataScope.Document)
                ? Refuse(Edit)
                : AddHeader(source, key, values);
        }

        if (blocks.FirstOrDefault(b => b.Block.Line == line) is not { } target)
        {
            return Refuse("There is no metadata on that line any more.");
        }

        if (target.Block.Problem is { } problem)
        {
            return Refuse(problem);
        }

        var lines = LarikMarkdown.Lines(source);
        var existing = target.Block.Fields.FirstOrDefault(f => f.Key == key);
        if (existing is null)
        {
            if (values is null)
            {
                return Refuse("The field is not there.");
            }

            var newline = Terminator(lines[target.Close - 1]);
            return Verified(source, new(Digest(source), Offset(lines, target.Close), 0, ""), target, key, values,
                quoted => $"{key}: {Token(values, key == "tags" || values.Count != 1, quoted ? '"' : null)}{newline}");
        }

        // Only a whole field on one line can be changed without touching anything else.
        var row = -1;
        Match match = Match.Empty;
        for (var i = target.Open + 1; i < target.Close; i++)
        {
            var found = FieldLine().Match(lines[i].TrimEnd('\r', '\n'));
            if (found.Success && found.Groups["key"].Value.Trim('"', '\'') == key)
            {
                (row, match) = (i, found);
            }
        }

        if (row < 0 || (row + 1 < target.Close && lines[row + 1] is [' ' or '\t', ..] next && !string.IsNullOrWhiteSpace(next)))
        {
            return Refuse(Edit);
        }

        var start = Offset(lines, row);
        if (values is null)
        {
            if (target.Block.Fields.Count > 1)
            {
                return Verified(source, new(Digest(source), start, lines[row].Length, ""), target, key, null, write: null);
            }

            // A header cannot be empty, so the last field takes a header that holds nothing else with it.
            if (target.Block.Scope == MetadataScope.Document && target.Close == target.Open + 2)
            {
                var length = Offset(lines, target.Close) + lines[target.Close].Length - Offset(lines, target.Open);
                return Verified(source, new(Digest(source), Offset(lines, target.Open), length, ""), target, key, null, write: null);
            }

            return Refuse(Edit);
        }

        var value = match.Groups["value"];
        var listed = value.Value.StartsWith('[');
        var quote = value.Value is ['"' or '\'', ..] ? value.Value[0] : (char?)null;
        return Verified(source, new(Digest(source), start + value.Index, value.Length, ""), target, key, values,
            quoted => Token(values, listed || values.Count > 1, quoted ? quote ?? '"' : quote));
    }

    /// <summary>Whether an edit of the text left every private field as it was, and bound as it was.</summary>
    public static bool Kept(string before, string after)
    {
        static IEnumerable<(MetadataScope, string)> Fields(string source, MarkdownAnalysis found) => Locate(source, found).Select(l => l.Block)
            .Select(b => (b.Scope, Describe(b.Fields.ToDictionary(f => f.Key, f => f.Values))));
        var (was, now) = (LarikMarkdown.Private(before), LarikMarkdown.Private(after));
        return NothingNew(was, now) && Fields(before, was).SequenceEqual(Fields(after, now));
    }

    /// <summary>
    /// Adds a field to the ordinary paragraph at a place in the source, in the directive it has or in a new one.
    /// </summary>
    public static MetadataEdit AddToParagraph(string source, int offset, string key, IReadOnlyList<string> values)
    {
        if (!PlainKey().IsMatch(key))
        {
            return Refuse("A field name has only letters, digits, hyphens and underscores.");
        }

        if (values.Count == 0 || values.Any(v => v.Any(char.IsControl)))
        {
            return Refuse("A value is one line of text.");
        }

        var before = LarikMarkdown.Analyze(source);
        var lines = LarikMarkdown.Lines(source);
        var target = LarikMarkdown.Parse(before.PublicSource).OfType<Markdig.Syntax.ParagraphBlock>()
            .Where(p => !p.Span.IsEmpty)
            .Select(p => (Start: before.Map.ToSource(p.Span.Start), End: before.Map.ToSource(p.Span.End) + 1))
            .FirstOrDefault(p => p.Start <= offset && offset <= p.End, (Start: -1, End: -1));
        if (target.Start < 0)
        {
            return Refuse("Put the cursor in an ordinary paragraph first. Headings, lists and quotes cannot have fields.");
        }

        var line = 0;
        var start = 0;
        while (start + lines[line].Length <= target.Start)
        {
            start += lines[line++].Length;
        }

        var above = line - 1;
        while (above >= 0 && string.IsNullOrWhiteSpace(lines[above]))
        {
            above--;
        }

        if (Locate(source).FirstOrDefault(b => b.Block.Scope == MetadataScope.Paragraph && b.Close == above) is { } bound)
        {
            return Change(source, bound.Block.Line, key, values);
        }

        var newline = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        foreach (var quoted in (bool[])[false, true])
        {
            var token = Token(values, key == "tags" || values.Count != 1, quoted ? '"' : null);
            var patch = new MetadataPatch(
                Digest(source), start, 0, $":::metadata {{scope=next}}{newline}{key}: {token}{newline}:::{newline}");
            var after = LarikMarkdown.Analyze(patch.Apply(source)!);
            if (after.PublicSource == before.PublicSource && NothingNew(before, after)
                && after.Metadata.Count == before.Metadata.Count + 1
                && after.Metadata.FirstOrDefault(m => m.Line == line + 1) is { } added
                && added.Fields.Count == 1 && added.Fields.TryGetValue(key, out var read) && read.SequenceEqual(values))
            {
                return new(patch, null);
            }
        }

        return Refuse(Edit);
    }

    internal static string Digest(string source) => Convert.ToHexStringLower(SHA256.HashData(Encoding.Unicode.GetBytes(source)));

    private sealed record Located(MetadataBlock Block, int Open, int Close);

    private static List<Located> Locate(string source) => Locate(source, LarikMarkdown.Private(source));

    private static List<Located> Locate(string source, MarkdownAnalysis analysis)
    {
        var lines = LarikMarkdown.Lines(source);
        var bare = lines.Select((l, i) => (i == 0 ? l.TrimStart('\uFEFF') : l).TrimEnd('\r', '\n')).ToList();
        var found = new List<Located>();

        var invalidHeader = analysis.Diagnostics.FirstOrDefault(d => d.Code == "invalid-header");
        if (analysis.Header.Count > 0 || invalidHeader is not null)
        {
            var close = bare.FindIndex(1, l => l == "---");
            found.Add(new(new(MetadataScope.Document, 1, Fields(analysis.Header), invalidHeader?.Message), 0, close));
        }

        foreach (var directive in analysis.Metadata)
        {
            var open = directive.Line - 1;
            var problem = analysis.Diagnostics
                .FirstOrDefault(d => d.Line == directive.Line && d.Code is "invalid-directive" or "unbound-directive")?.Message;
            found.Add(new(
                new(MetadataScope.Paragraph, directive.Line, Fields(directive.Fields), problem),
                open, bare.FindIndex(open + 1, l => l == ":::")));
        }

        return found;
    }

    private static IReadOnlyList<MetadataField> Fields(IReadOnlyDictionary<string, IReadOnlyList<string>> fields) =>
        [.. fields.Select(f => new MetadataField(f.Key, f.Value))];

    private static MetadataEdit AddHeader(string source, string key, IReadOnlyList<string> values)
    {
        var marks = source.Length - source.TrimStart('\uFEFF').Length;
        var newline = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var before = LarikMarkdown.Analyze(source);
        foreach (var quoted in (bool[])[false, true])
        {
            var token = Token(values, key == "tags" || values.Count != 1, quoted ? '"' : null);
            var patch = new MetadataPatch(Digest(source), marks, 0, $"---{newline}{key}: {token}{newline}---{newline}");
            var after = LarikMarkdown.Analyze(patch.Apply(source)!);
            if (after.PublicSource == before.PublicSource && NothingNew(before, after)
                && after.Header.Count == 1 && after.Header.TryGetValue(key, out var read) && read.SequenceEqual(values))
            {
                return new(patch, null);
            }
        }

        return Refuse(Edit);
    }

    /// <summary>
    /// Tries the replacement as written and then with quotes. It is accepted when the public text is
    /// unchanged, no finding is new and the only difference in any block is the intended one.
    /// </summary>
    private static MetadataEdit Verified(
        string source,
        MetadataPatch patch,
        Located target,
        string key,
        IReadOnlyList<string>? values,
        Func<bool, string>? write)
    {
        var before = LarikMarkdown.Analyze(source);
        var blocks = Read(source);
        var expected = new List<(MetadataScope, string)>();
        foreach (var block in blocks)
        {
            var fields = block.Fields.ToDictionary(f => f.Key, f => f.Values);
            if (block.Line == target.Block.Line)
            {
                if (values is null)
                {
                    fields.Remove(key);
                }
                else
                {
                    fields[key] = values;
                }
            }

            if (block.Scope == MetadataScope.Paragraph || fields.Count > 0)
            {
                expected.Add((block.Scope, Describe(fields)));
            }
        }

        foreach (var quoted in (bool[])[false, true])
        {
            var candidate = write is null ? patch : patch with { Inserted = write(quoted) };
            var after = LarikMarkdown.Analyze(candidate.Apply(source)!);
            var actual = Read(candidate.Apply(source)!)
                .Select(b => (b.Scope, Describe(b.Fields.ToDictionary(f => f.Key, f => f.Values))));
            if (after.PublicSource == before.PublicSource && NothingNew(before, after) && actual.SequenceEqual(expected))
            {
                return new(candidate, null);
            }
        }

        return Refuse("The value cannot be written there without changing something else. " + Edit);
    }

    private static string Describe(Dictionary<string, IReadOnlyList<string>> fields) => string.Join(
        '\n', fields.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key}\r{string.Join('\r', f.Value)}"));

    private static bool NothingNew(MarkdownAnalysis before, MarkdownAnalysis after) =>
        after.Diagnostics.GroupBy(d => d.Code).All(g => g.Count() <= before.Diagnostics.Count(d => d.Code == g.Key));

    private static string Token(IReadOnlyList<string> values, bool list, char? quote) =>
        list ? "[" + string.Join(", ", values.Select(v => Scalar(v, quote))) + "]" : Scalar(values[0], quote);

    private static string Scalar(string value, char? quote) => quote switch
    {
        '\'' => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'",
        null when PlainValue().IsMatch(value) => value,
        _ => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"",
    };

    private static int Offset(List<string> lines, int index) => lines.Take(index).Sum(l => l.Length);

    private static string Terminator(string line) => line[line.TrimEnd('\r', '\n').Length..];

    private static MetadataEdit Refuse(string problem) => new(null, problem);

    [GeneratedRegex(@"\A[A-Za-z0-9_-]+\z")]
    private static partial Regex PlainKey();

    [GeneratedRegex(@"\A[\p{L}\p{N}](?:[\p{L}\p{M}\p{N} ._()/-]*[\p{L}\p{M}\p{N}._)/])?\z")]
    private static partial Regex PlainValue();

    // A key, its value as one token and whatever follows it, on one line.
    [GeneratedRegex("""\A(?<key>"[^"\\]*"|'[^']*'|[\p{L}\p{N}_-]+):[ \t]+(?<value>"(?:[^"\\]|\\.)*"|'(?:[^']|'')*'|\[(?:"(?:[^"\\]|\\.)*"|'(?:[^']|'')*'|[^\]"'#])*\]|[^ \t"'\[|>#](?:[^#]|(?<![ \t])#)*?)(?<rest>[ \t]*|[ \t]+#.*)\z""")]
    private static partial Regex FieldLine();
}
