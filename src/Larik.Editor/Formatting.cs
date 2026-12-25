using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Larik.Editor;

public enum FormatKind
{
    Bold,
    Italic,
    Code,
    Link,
    Heading1,
    Heading2,
    Heading3,
    Bullets,
    Numbers,
    Quote,
    Strike,
}

/// <summary>One replacement in UTF-16 units and the selection that belongs after it.</summary>
public readonly record struct FormatEdit(int Start, int Length, string Inserted, int SelectionStart, int SelectionLength);

/// <summary>
/// Writes and takes away Markdown marks. Every command is a toggle, and everything it does is one
/// replacement, so that one undo takes it back.
/// </summary>
public static partial class Formatting
{
    private const string MissingText = "link text";
    private const string MissingAddress = "https://";

    public static FormatEdit Edit(string text, int start, int length, FormatKind kind)
    {
        start = Math.Clamp(start, 0, text.Length);
        length = Math.Clamp(length, 0, text.Length - start);
        return kind switch
        {
            FormatKind.Link => Link(text, start, length),
            FormatKind.Bold or FormatKind.Italic or FormatKind.Code or FormatKind.Strike => Inline(text, start, length, kind),
            _ => Lines(text, start, length, kind),
        };
    }

    /// <summary>A stretch on one line without its marks, and how many marks stand on each side.</summary>
    private readonly record struct Piece(int Start, int End, int Marks);

    private static FormatEdit Inline(string text, int start, int length, FormatKind kind)
    {
        var mark = kind switch { FormatKind.Code => '`', FormatKind.Strike => '~', _ => '*' };
        var pieces = Pieces(text, start, length).Select(p => Measure(text, p.Start, p.End, mark)).ToList();
        if (pieces.Count == 0)
        {
            return new(start, 0, "", start, length);
        }

        bool Has(Piece piece) => kind switch
        {
            FormatKind.Bold or FormatKind.Strike => piece.Marks >= 2,
            FormatKind.Italic => piece.Marks is 1 or 3,
            _ => piece.Marks > 0,
        };

        var remove = pieces.All(Has);
        var from = pieces[0].Start - pieces[0].Marks;
        var to = pieces[^1].End + pieces[^1].Marks;
        var written = new StringBuilder();
        var at = from;
        var inner = 0;
        foreach (var piece in pieces)
        {
            written.Append(text, at, piece.Start - piece.Marks - at);
            var content = text[piece.Start..piece.End];
            var marks = Has(piece) != remove ? piece.Marks : kind switch
            {
                FormatKind.Bold or FormatKind.Strike => piece.Marks + (remove ? -2 : 2),
                FormatKind.Italic => piece.Marks + (remove ? -1 : 1),
                _ => remove ? 0 : LongestRun(content, mark) + 1,
            };
            // A code span cannot begin or end with a backtick of its own.
            var pad = mark == '`' && marks > 0 && (content.StartsWith(mark) || content.EndsWith(mark)) ? " " : "";
            written.Append(mark, marks).Append(pad);
            inner = from + written.Length;
            written.Append(content).Append(pad).Append(mark, marks);
            at = piece.End + piece.Marks;
        }

        if (pieces.Count == 1)
        {
            return new(from, to - from, written.ToString(), inner, pieces[0].End - pieces[0].Start);
        }

        var first = Math.Min(start, from);
        var last = Math.Max(start + length, to) + written.Length - (to - from);
        return new(from, to - from, written.ToString(), first, last - first);
    }

    /// <summary>What is chosen on each line, without its list or quote marks. With no selection, the word at the caret.</summary>
    private static List<(int Start, int End)> Pieces(string text, int start, int length)
    {
        if (length == 0)
        {
            var (from, to) = (start, start);
            while (from > 0 && InWord(text, from - 1))
            {
                from--;
            }

            while (to < text.Length && InWord(text, to))
            {
                to++;
            }

            return [(from, to)];
        }

        var found = new List<(int, int)>();
        foreach (var (lineStart, lineEnd) in LinesOf(text, start, start + length))
        {
            var prefix = Line().Match(text[lineStart..lineEnd]).Groups["rest"].Index;
            var from = Math.Max(start, lineStart + prefix);
            var to = Math.Min(start + length, lineEnd);
            while (from < to && char.IsWhiteSpace(text[from]))
            {
                from++;
            }

            while (to > from && char.IsWhiteSpace(text[to - 1]))
            {
                to--;
            }

            if (from < to)
            {
                found.Add((from, to));
            }
        }

        return found;
    }

    /// <summary>Finds the marks inside the ends of a piece and those just outside it.</summary>
    private static Piece Measure(string text, int start, int end, char mark)
    {
        var most = mark == '*' ? 3 : int.MaxValue;
        int Before(int at)
        {
            var count = 0;
            while (at - count > 0 && text[at - count - 1] == mark)
            {
                count++;
            }

            return count;
        }

        int After(int at)
        {
            var count = 0;
            while (at + count < text.Length && text[at + count] == mark)
            {
                count++;
            }

            return count;
        }

        var inside = Math.Min(most, Math.Min(After(start), Before(end)));
        if (inside > 0 && end - start > 2 * inside
            && LongestRun(text[(start + inside)..(end - inside)], mark) < inside)
        {
            (start, end) = (start + inside, end - inside);
        }

        return new(start, end, Math.Min(most, Math.Min(Before(start), After(end))));
    }

    private static int LongestRun(string text, char mark)
    {
        var (longest, run) = (0, 0);
        foreach (var c in text)
        {
            run = c == mark ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        return longest;
    }

    private static bool InWord(string text, int at)
    {
        var c = text[at];
        return char.IsLetterOrDigit(c) || char.IsSurrogate(c)
            || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
            || (c is '\'' or '\u2019' && at > 0 && at + 1 < text.Length
                && char.IsLetter(text[at - 1]) && char.IsLetter(text[at + 1]));
    }

    private static FormatEdit Link(string text, int start, int length)
    {
        var (from, to) = Pieces(text, start, length) is [var first, ..] ? first : (start, start);
        var chosen = text[from..to];
        if (Uri.TryCreate(chosen, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" or "mailto"
            && !chosen.Any(char.IsWhiteSpace))
        {
            return new(from, to - from, $"[{MissingText}]({chosen})", from + 1, MissingText.Length);
        }

        if (chosen.Length == 0)
        {
            return new(from, 0, $"[{MissingText}]({MissingAddress})", from + 1, MissingText.Length);
        }

        return new(from, to - from, $"[{chosen}]({MissingAddress})", from + chosen.Length + 3, MissingAddress.Length);
    }

    private static FormatEdit Lines(string text, int start, int length, FormatKind kind)
    {
        var lines = LinesOf(text, start, start + length);
        var parsed = lines.Select(l => Line().Match(text[l.Start..l.End])).ToList();
        bool Blank(Match line) => line.Groups["rest"].Value.Trim().Length == 0 && !line.Groups["mark"].Success;
        bool Has(Match line) => kind switch
        {
            FormatKind.Quote => line.Groups["quote"].Length > 0,
            FormatKind.Bullets => line.Groups["bullet"].Success,
            FormatKind.Numbers => line.Groups["number"].Success,
            _ => line.Groups["mark"].Value.TrimEnd() == new string('#', Level(kind)),
        };

        // Blank lines between the chosen ones have no say, unless there is nothing else.
        var counted = parsed.Where(l => !Blank(l)).ToList();
        var remove = (counted.Count > 0 ? counted : parsed).All(Has);
        var from = lines[0].Start;
        var to = lines[^1].End;
        var written = new StringBuilder();
        var number = 0;
        var (selectionStart, selectionEnd) = (from, from);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = parsed[i];
            if (i > 0)
            {
                written.Append(text, lines[i - 1].End, lines[i].Start - lines[i - 1].End);
            }

            var newStart = from + written.Length;
            var skipped = Blank(line) && counted.Count > 0;
            var prefix = kind == FormatKind.Quote ? Quoted(line, remove, skipped)
                : skipped ? line.Value[..line.Groups["rest"].Index]
                : Marked(line, kind, remove, ref number);
            written.Append(prefix).Append(line.Groups["rest"].Value);

            int Moved(int position)
            {
                var into = position - lines[i].Start;
                return into > line.Groups["rest"].Index || (length == 0 && into == line.Groups["rest"].Index)
                    ? newStart + prefix.Length + into - line.Groups["rest"].Index
                    : length == 0 ? newStart + prefix.Length : newStart;
            }

            if (start >= lines[i].Start && start <= lines[i].End)
            {
                selectionStart = Moved(start);
            }

            selectionEnd = start + length >= lines[i].Start && start + length <= lines[i].End && length > 0
                ? Moved(start + length)
                : from + written.Length;
        }

        return new(from, to - from, written.ToString(), selectionStart, length == 0 ? 0 : Math.Max(0, selectionEnd - selectionStart));
    }

    private static string Quoted(Match line, bool remove, bool blank)
    {
        var inside = line.Groups["indent"].Value + line.Groups["mark"].Value;
        var quote = line.Groups["quote"].Value;
        return !remove ? (blank && quote.Length == 0 ? ">" : "> ") + quote + inside
            : quote.Length == 0 ? inside
            : FirstQuote().Replace(quote, "", 1) + inside;
    }

    private static string Marked(Match line, FormatKind kind, bool remove, ref int number)
    {
        var quote = line.Groups["quote"].Value;
        if (remove)
        {
            return quote;
        }

        // An indent belongs to a nested item. Before anything else it could turn into code.
        var indent = line.Groups["bullet"].Success || line.Groups["number"].Success ? line.Groups["indent"].Value : "";
        return kind switch
        {
            FormatKind.Bullets => $"{quote}{indent}- ",
            FormatKind.Numbers => $"{quote}{indent}{(++number).ToString(CultureInfo.InvariantCulture)}. ",
            _ => $"{quote}{new string('#', Level(kind))} ",
        };
    }

    private static int Level(FormatKind kind) => kind - FormatKind.Heading1 + 1;

    /// <summary>The lines a selection touches, without their endings. A selection that ends at the start of a line leaves it out.</summary>
    private static List<(int Start, int End)> LinesOf(string text, int start, int end)
    {
        var found = new List<(int, int)>();
        var at = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        while (true)
        {
            var newline = text.IndexOf('\n', at);
            var stop = newline < 0 ? text.Length : newline;
            found.Add((at, stop > at && newline >= 0 && text[stop - 1] == '\r' ? stop - 1 : stop));
            if (newline < 0 || newline + 1 >= end)
            {
                return found;
            }

            at = newline + 1;
        }
    }

    [GeneratedRegex(@"\A(?<quote>(?: {0,3}>[ \t]?)*)(?<indent>[ \t]*)(?<mark>#{1,6}(?:[ \t]+|\z)|(?<bullet>[-*+](?:[ \t]+|\z))|(?<number>[0-9]{1,9}[.)](?:[ \t]+|\z)))?(?<rest>.*)\z", RegexOptions.Singleline)]
    private static partial Regex Line();

    [GeneratedRegex(@"\A {0,3}>[ \t]?")]
    private static partial Regex FirstQuote();
}
