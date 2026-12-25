using System.Globalization;
using System.Text;

namespace Larik.Search;

/// <summary>A word of a text with where it is in that text, in UTF-16 units.</summary>
public sealed record Word(string Folded, int Start, int Length);

/// <summary>A found range in the text that was searched.</summary>
public sealed record Match(int Start, int Length);

/// <summary>
/// Matching without case or diacritics that still points into the original text. The index and the
/// open buffers both use it, so a result means the same from either.
/// </summary>
public static class Matching
{
    /// <summary>Runs of letters and digits; each Han or Kana character stands alone.</summary>
    public static IReadOnlyList<Word> Words(string text)
    {
        var words = new List<Word>();
        var folded = new StringBuilder();
        int start = 0, end = 0, at = 0;

        void Close()
        {
            if (folded.Length > 0)
            {
                words.Add(new(folded.ToString(), start, end - start));
                folded.Clear();
            }
        }

        foreach (var rune in text.EnumerateRunes())
        {
            var next = at + rune.Utf16SequenceLength;
            if (rune.IsAscii)
            {
                // Most text, and nothing to take apart.
                var letter = (char)rune.Value;
                if (char.IsAsciiLetterOrDigit(letter))
                {
                    start = folded.Length == 0 ? at : start;
                    end = next;
                    folded.Append(char.ToLowerInvariant(letter));
                }
                else
                {
                    Close();
                }

                at = next;
                continue;
            }

            if (IsMark(Rune.GetUnicodeCategory(rune)))
            {
                // A mark belongs to the letter before it.
                end = folded.Length > 0 ? next : end;
            }
            else if (Rune.IsLetterOrDigit(rune))
            {
                var alone = rune.Value is (>= 0x3040 and <= 0x30FF) or (>= 0x3400 and <= 0x9FFF) or (>= 0x20000 and <= 0x3FFFF);
                if (alone)
                {
                    Close();
                }

                start = folded.Length == 0 ? at : start;
                end = next;
                foreach (var part in rune.ToString().Normalize(NormalizationForm.FormD).EnumerateRunes())
                {
                    if (!IsMark(Rune.GetUnicodeCategory(part)))
                    {
                        folded.Append(Rune.ToLowerInvariant(part).ToString());
                    }
                }

                if (alone)
                {
                    Close();
                }
            }
            else
            {
                Close();
            }

            at = next;
        }

        Close();
        return words;
    }

    /// <summary>The first place the words follow each other, or else the first of them.</summary>
    public static Match? Find(string text, IReadOnlyList<string> query)
    {
        var words = Words(text);
        if (query.Count == 0 || !query.All(term => words.Any(w => w.Folded == term)))
        {
            return null;
        }

        for (var i = 0; i + query.Count <= words.Count; i++)
        {
            if (query.Select((term, j) => words[i + j].Folded == term).All(found => found))
            {
                var last = words[i + query.Count - 1];
                return new(words[i].Start, last.Start + last.Length - words[i].Start);
            }
        }

        var first = words.First(w => w.Folded == query[0]);
        return new(first.Start, first.Length);
    }

    /// <summary>Every literal occurrence, for find and replace in one document.</summary>
    public static IReadOnlyList<Match> Occurrences(string text, string find, bool matchCase = false)
    {
        var found = new List<Match>();
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        for (var at = find.Length == 0 ? -1 : text.IndexOf(find, comparison); at >= 0;
             at = text.IndexOf(find, at + find.Length, comparison))
        {
            found.Add(new(at, find.Length));
        }

        return found;
    }

    private static bool IsMark(UnicodeCategory category) => category is UnicodeCategory.NonSpacingMark
        or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
}
