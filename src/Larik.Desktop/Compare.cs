using System.Text.RegularExpressions;
using Larik.Markdown;

namespace Larik.Desktop;

/// <summary>One stretch of the current text and what the other draft has in its place.</summary>
public sealed record Change(int Start, string Current, string Other);

public enum DiffKind
{
    Same,
    Removed,
    Added,
}

public sealed record DiffPart(DiffKind Kind, string Text);

/// <summary>A metadata field that differs; line 0 of a paragraph means the document header.</summary>
public sealed record FieldChange(string Scope, string Key, string? Current, string? Other);

/// <summary>
/// The current text beside another draft, by paragraph, word and metadata. It holds the digest of the
/// text it was made from, so chosen changes are applied only to that text.
/// </summary>
internal sealed partial record Comparison(string Base, IReadOnlyList<Change> Paragraphs, IReadOnlyList<FieldChange> Fields)
{
    public static Comparison Of(string current, string other)
    {
        var changes = new List<Change>();
        int at = 0, start = 0;
        string mine = "", theirs = "";

        void Close()
        {
            if (mine.Length + theirs.Length > 0)
            {
                changes.Add(new(start, mine, theirs));
                (mine, theirs) = ("", "");
            }
        }

        foreach (var part in Diff(Blocks(current), Blocks(other)))
        {
            if (part.Kind == DiffKind.Same)
            {
                Close();
                at += part.Text.Length;
                continue;
            }

            if (mine.Length + theirs.Length == 0)
            {
                start = at;
            }

            if (part.Kind == DiffKind.Removed)
            {
                mine += part.Text;
                at += part.Text.Length;
            }
            else
            {
                theirs += part.Text;
            }
        }

        Close();
        return new(Larik.Search.Corpus.Digest(current), changes, FieldChanges(current, other));
    }

    public static IReadOnlyList<DiffPart> Words(Change change) =>
        Diff(Tokens().Matches(change.Current).Select(m => m.Value).ToList(), Tokens().Matches(change.Other).Select(m => m.Value).ToList());

    /// <summary>The current text with the chosen changes taken from the other draft, or null when it has moved on.</summary>
    public string? Apply(string current, IReadOnlyCollection<int> chosen)
    {
        if (Larik.Search.Corpus.Digest(current) != Base)
        {
            return null;
        }

        var text = current;
        foreach (var change in chosen.Distinct().OrderDescending().Select(i => Paragraphs[i]))
        {
            text = string.Concat(text.AsSpan(0, change.Start), change.Other, text.AsSpan(change.Start + change.Current.Length));
        }

        return text;
    }

    /// <summary>Paragraphs with the blank lines after them, so that they join back to the exact text.</summary>
    private static List<string> Blocks(string text) =>
        BlockEnd().Split(text).Where(block => block.Length > 0).ToList();

    private static IReadOnlyList<FieldChange> FieldChanges(string current, string other)
    {
        static Dictionary<(string, string), string> Of(string source)
        {
            var paragraph = 0;
            return Metadata.Read(source)
                .SelectMany(block =>
                {
                    var scope = block.Scope == MetadataScope.Document ? "document" : $"paragraph {++paragraph}";
                    return block.Fields.Select(f => (Key: (scope, f.Key), Value: string.Join(", ", f.Values)));
                })
                .GroupBy(f => f.Key)
                .ToDictionary(g => g.Key, g => g.Last().Value);
        }

        var (mine, theirs) = (Of(current), Of(other));
        return
        [
            .. mine.Keys.Union(theirs.Keys)
                .Where(key => mine.GetValueOrDefault(key) != theirs.GetValueOrDefault(key))
                .Select(key => new FieldChange(key.Item1, key.Item2, mine.GetValueOrDefault(key), theirs.GetValueOrDefault(key))),
        ];
    }

    /// <summary>Longest common subsequence. Removals of a difference come before its additions.</summary>
    private static List<DiffPart> Diff(IReadOnlyList<string> from, IReadOnlyList<string> to)
    {
        var head = 0;
        while (head < from.Count && head < to.Count && from[head] == to[head])
        {
            head++;
        }

        var tail = 0;
        while (tail < from.Count - head && tail < to.Count - head && from[^(tail + 1)] == to[^(tail + 1)])
        {
            tail++;
        }

        var parts = from.Take(head).Select(t => new DiffPart(DiffKind.Same, t)).ToList();
        int n = from.Count - head - tail, m = to.Count - head - tail;
        // Very large differences are shown as one replacement, to bound time and memory.
        if ((long)n * m > 4_000_000)
        {
            parts.AddRange(from.Skip(head).Take(n).Select(t => new DiffPart(DiffKind.Removed, t)));
            parts.AddRange(to.Skip(head).Take(m).Select(t => new DiffPart(DiffKind.Added, t)));
        }
        else
        {
            var length = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
            {
                for (var j = m - 1; j >= 0; j--)
                {
                    length[i, j] = from[head + i] == to[head + j]
                        ? length[i + 1, j + 1] + 1
                        : Math.Max(length[i + 1, j], length[i, j + 1]);
                }
            }

            for (int i = 0, j = 0; i < n || j < m;)
            {
                if (i < n && j < m && from[head + i] == to[head + j])
                {
                    parts.Add(new(DiffKind.Same, from[head + i]));
                    i++;
                    j++;
                }
                else if (i < n && (j == m || length[i + 1, j] >= length[i, j + 1]))
                {
                    parts.Add(new(DiffKind.Removed, from[head + i++]));
                }
                else
                {
                    parts.Add(new(DiffKind.Added, to[head + j++]));
                }
            }
        }

        parts.AddRange(from.Skip(from.Count - tail).Select(t => new DiffPart(DiffKind.Same, t)));
        return parts;
    }

    [GeneratedRegex(@"(?<=\n[ \t\r]*\n)(?![ \t\r]*\n)")]
    private static partial Regex BlockEnd();

    [GeneratedRegex(@"\s+|\w+|[^\w\s]")]
    private static partial Regex Tokens();
}
