using System.Text.RegularExpressions;
using Larik.Markdown;
using Markdig.Extensions.Emoji;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Editor;

/// <summary>One offline dictionary.</summary>
public interface IWordChecker
{
    bool Knows(string word);

    IReadOnlyList<string> Suggest(string word);
}

/// <summary>A word of prose where it is written, and the language its paragraph is in.</summary>
public sealed record SpellWord(int Start, int Length, string Text, string Language);

/// <param name="Unavailable">Languages the text uses that there is no dictionary for.</param>
public sealed record SpellReport(IReadOnlyList<SpellWord> Unknown, IReadOnlyList<string> Unavailable);

/// <summary>
/// Checks prose only. Code, addresses, citations, headers and directives are not words. The language
/// is the paragraph's, then the document's, then the project's. The text is never changed.
/// </summary>
public static partial class Spelling
{
    public static IReadOnlyList<SpellWord> Words(string source, string projectLanguage)
    {
        var analysis = LarikMarkdown.Analyze(source);
        var text = analysis.PublicSource;
        var document = analysis.Header.TryGetValue("language", out var declared) && declared is [var first, ..] && first.Length > 0
            ? first
            : projectLanguage;

        // A directive's language belongs to the first block after it.
        var lines = LineStarts(source);
        var blocks = LarikMarkdown.Parse(text).Descendants<LeafBlock>().Where(b => b.Inline is not null).ToList();
        var languages = new Dictionary<LeafBlock, string>();
        foreach (var metadata in analysis.Metadata)
        {
            if (metadata.Fields.TryGetValue("language", out var values) && values is [var language, ..]
                && metadata.Line - 1 < lines.Count
                && blocks.FirstOrDefault(b => analysis.Map.ToSource(b.Span.Start) > lines[metadata.Line - 1]) is { } block)
            {
                languages[block] = language;
            }
        }

        var words = new List<SpellWord>();
        foreach (var block in blocks)
        {
            var language = languages.GetValueOrDefault(block, document);
            foreach (var literal in block.Inline!.Descendants<LiteralInline>())
            {
                if (literal is EmojiInline || literal.Span.IsEmpty || literal.Parent is LinkInline { IsAutoLink: true })
                {
                    continue;
                }

                var written = text.Substring(literal.Span.Start, literal.Span.Length);
                foreach (var chunk in Chunks().Matches(written).Cast<Match>())
                {
                    if (chunk.Value.Contains("://", StringComparison.Ordinal) || chunk.Value.Contains('@')
                        || chunk.Value.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    foreach (var word in Letters().Matches(chunk.Value).Cast<Match>())
                    {
                        if (!word.Value.Any(char.IsDigit))
                        {
                            var at = literal.Span.Start + chunk.Index + word.Index;
                            words.Add(new(analysis.Map.ToSource(at), word.Length, word.Value, language));
                        }
                    }
                }
            }
        }

        return words;
    }

    /// <param name="ignored">Occurrences the writer passed over once: a word and which of its uses.</param>
    /// <param name="accepted">Words ignored everywhere, personal words and project words.</param>
    public static SpellReport Check(
        string source, string projectLanguage, Func<string, IWordChecker?> dictionaries,
        IReadOnlySet<(string Word, int Occurrence)> ignored, IReadOnlySet<string> accepted)
    {
        var unknown = new List<SpellWord>();
        var unavailable = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var word in Words(source, projectLanguage))
        {
            var occurrence = seen[word.Text] = seen.GetValueOrDefault(word.Text) + 1;
            if (dictionaries(word.Language) is not { } dictionary)
            {
                unavailable.Add(word.Language);
            }
            else if (!accepted.Contains(word.Text) && !ignored.Contains((word.Text, occurrence)) && !dictionary.Knows(word.Text))
            {
                unknown.Add(word);
            }
        }

        return new(unknown, [.. unavailable]);
    }

    private static List<int> LineStarts(string source)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        return starts;
    }

    [GeneratedRegex(@"\S+")]
    private static partial Regex Chunks();

    [GeneratedRegex(@"[\p{L}\p{M}\p{N}]+(?:['’][\p{L}\p{M}]+)*")]
    private static partial Regex Letters();
}
