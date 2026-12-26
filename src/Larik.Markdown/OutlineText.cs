using System.Text;
using System.Text.RegularExpressions;

namespace Larik.Markdown;

/// <summary>Where an item lands next to another: beside it, or as its first or last child.</summary>
public enum OutlinePlace
{
    Before,
    After,
    Into,
    First,
}

/// <summary>
/// A Markdown list read as a tree that can be rearranged. Every line is kept as it was written: only the
/// lines of an item that is changed or moved are written differently.
/// </summary>
public sealed partial class OutlineText
{
    public sealed class Item
    {
        internal Item(int id) => Id = id;

        /// <summary>Stays the same while this outline is edited. It is not written to the text.</summary>
        public int Id { get; }

        public string Title { get; internal set; } = "";

        internal string Lead { get; set; } = "";

        internal string Mark { get; set; } = "- ";

        internal string End { get; set; } = "";

        /// <summary>The lines under the title that are not items, each with its line ending.</summary>
        internal List<string> Rest { get; } = [];

        internal int Column => Width(Lead) + Math.Max(2, Mark.Length);
    }

    [GeneratedRegex(@"^(?<lead>[ \t]*)(?<mark>(?:[-*+]|\d{1,9}[.)])(?:[ \t]+|$))(?<title>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    private readonly List<Item> items = [];
    private string before = "";
    private string newline = "\n";
    private int made;

    public IReadOnlyList<Item> Items => items;

    /// <summary>Whether there is text before the list other than the header of private fields.</summary>
    public bool HasOtherText { get; private set; }

    /// <summary>Whether the header of a document asks for it to be edited as an outline: <c>view: outline</c>.</summary>
    public static bool IsMarked(string text)
    {
        // Asked at every redraw, so only the header is read.
        var from = text.StartsWith('\uFEFF') ? 1 : 0;
        if (string.CompareOrdinal(text, from, "---", 0, 3) != 0)
        {
            return false;
        }

        var close = text.IndexOf("\n---", from + 3, StringComparison.Ordinal);
        return close >= 0
            && LarikMarkdown.Analyze(text[..(close + 4)] + "\n").Header.TryGetValue("view", out var view)
            && view is ["outline"];
    }

    public static OutlineText Parse(string text)
    {
        var outline = new OutlineText { newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n" };
        var preamble = new StringBuilder();
        string? fence = null;
        var header = false;
        var at = 0;
        for (var number = 0; at < text.Length; number++)
        {
            var next = text.IndexOf('\n', at) is >= 0 and var found ? found + 1 : text.Length;
            var whole = text[at..next];
            var line = whole.TrimEnd('\r', '\n');
            line = number == 0 ? line.TrimStart('\uFEFF') : line;
            var trimmed = line.TrimStart();
            at = next;

            var plain = header || fence is not null;
            if (number == 0 && line == "---")
            {
                (header, plain) = (true, true);
            }
            else if (header)
            {
                header = line is not ("---" or "...");
            }
            else if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                fence = fence is null ? trimmed[..3] : trimmed.StartsWith(fence, StringComparison.Ordinal) ? null : fence;
                plain = true;
            }

            // "- - -" and "* * *" are rules, not items.
            if (!plain && Line().Match(line) is { Success: true } match && !IsRule(trimmed))
            {
                var item = new Item(++outline.made)
                {
                    Lead = match.Groups["lead"].Value,
                    Mark = match.Groups["mark"].Value,
                    Title = match.Groups["title"].Value,
                    End = whole[whole.TrimEnd('\r', '\n').Length..],
                };
                outline.items.Add(item);
            }
            else if (outline.items.Count > 0)
            {
                outline.items[^1].Rest.Add(whole);
            }
            else
            {
                preamble.Append(whole);
            }
        }

        outline.before = preamble.ToString();
        outline.HasOtherText = !string.IsNullOrWhiteSpace(LarikMarkdown.Analyze(outline.before).PublicSource);
        return outline;
    }

    public override string ToString()
    {
        var text = new StringBuilder(before);
        void Add(string part)
        {
            // A line that had no ending needs one once something follows it.
            if (part.Length > 0 && text.Length > 0 && text[^1] != '\n')
            {
                text.Append(newline);
            }

            text.Append(part);
        }

        foreach (var item in items)
        {
            Add(item.Lead + item.Mark + item.Title + item.End);
            item.Rest.ForEach(Add);
        }

        return text.ToString();
    }

    /// <summary>How many items hold this one.</summary>
    public int Depth(int id)
    {
        var open = new Stack<int>();
        foreach (var item in items)
        {
            var width = Width(item.Lead);
            while (open.Count > 0 && open.Peek() >= width)
            {
                open.Pop();
            }

            if (item.Id == id)
            {
                break;
            }

            open.Push(width);
        }

        return open.Count;
    }

    public bool HasChildren(int id)
    {
        var at = At(id);
        return Stop(at) > at + 1;
    }

    public void SetTitle(int id, string title)
    {
        var item = items[At(id)];
        item.Title = title.ReplaceLineEndings(" ");
        if (item.Title.Length > 0 && !char.IsWhiteSpace(item.Mark[^1]))
        {
            item.Mark += " ";
        }
    }

    /// <summary>The words under an item, without the space that sets them under it.</summary>
    public string Note(int id)
    {
        var item = items[At(id)];
        var lines = item.Rest.Select(line => Strip(line.TrimEnd('\r', '\n'), item.Column)).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return string.Join('\n', lines);
    }

    public void SetNote(int id, string note)
    {
        var item = items[At(id)];
        // The blank lines that part the item from the next one stay.
        var blank = item.Rest.AsEnumerable().Reverse().TakeWhile(string.IsNullOrWhiteSpace).Reverse().ToList();
        item.Rest.Clear();
        if (note.Length > 0)
        {
            if (item.End.Length == 0)
            {
                item.End = newline;
            }

            var space = new string(' ', item.Column);
            item.Rest.AddRange(note.ReplaceLineEndings("\n").Split('\n')
                .Select(line => (line.Length == 0 ? "" : space + line) + newline));
        }

        item.Rest.AddRange(blank);
    }

    /// <summary>
    /// A new item with no title: the first child of one that shows its children, otherwise the next sibling.
    /// With no item to follow it goes to the end.
    /// </summary>
    public int Insert(int? after, bool folded)
    {
        var item = new Item(++made) { End = newline };
        if (after is not { } id)
        {
            if (items.Count == 0 && before.Length > 0)
            {
                before = before.TrimEnd('\r', '\n') + newline + newline;
            }

            items.Add(item);
            return item.Id;
        }

        var at = At(id);
        var child = !folded && Stop(at) > at + 1;
        var like = items[child ? at + 1 : at];
        (item.Lead, item.Mark) = (like.Lead, Next(like.Mark));
        items.Insert(child ? at + 1 : Stop(at), item);
        return item.Id;
    }

    /// <summary>Takes away an item that holds no others.</summary>
    public bool Remove(int id)
    {
        if (HasChildren(id))
        {
            return false;
        }

        items.RemoveAt(At(id));
        return true;
    }

    /// <summary>Makes the item the last child of the sibling before it.</summary>
    public bool Indent(int id)
    {
        var at = At(id);
        if (Before(at) is not { } sibling)
        {
            return false;
        }

        Shift(at, Stop(at), items[sibling].Column - Width(items[at].Lead));
        return true;
    }

    /// <summary>Puts the item after its parent. The siblings that followed it stay where they were.</summary>
    public bool Outdent(int id)
    {
        var at = At(id);
        var parent = at - 1;
        while (parent >= 0 && Width(items[parent].Lead) >= Width(items[at].Lead))
        {
            parent--;
        }

        if (parent < 0)
        {
            return false;
        }

        var block = items.GetRange(at, Stop(at) - at);
        Shift(at, Stop(at), Width(items[parent].Lead) - Width(items[at].Lead));
        items.RemoveRange(at, block.Count);
        items.InsertRange(Stop(parent), block);
        return true;
    }

    /// <summary>Changes places with the sibling before (-1) or after (1), each with what is under it.</summary>
    public bool Move(int id, int by)
    {
        var at = At(id);
        var stop = Stop(at);
        var other = by < 0 ? Before(at)
            : stop < items.Count && Width(items[stop].Lead) == Width(items[at].Lead) ? stop : null;
        if (other is not { } found)
        {
            return false;
        }

        var (first, second) = by < 0 ? (found, at) : (at, found);
        var end = Stop(second);
        var block = items.GetRange(second, end - second);
        items.RemoveRange(second, block.Count);
        items.InsertRange(first, block);
        return true;
    }

    /// <summary>Takes the item, with what is under it, to another one. Not to itself or into what it holds.</summary>
    public bool Place(int id, int target, OutlinePlace where)
    {
        var (from, to) = (At(id), At(target));
        var stop = Stop(from);
        if (to >= from && to < stop)
        {
            return false;
        }

        var other = items[to];
        var held = Stop(to) > to + 1;
        var lead = where is OutlinePlace.Before or OutlinePlace.After ? Width(other.Lead)
            : held && items[to + 1] != items[from] ? Width(items[to + 1].Lead)
            : other.Column;
        var block = items.GetRange(from, stop - from);
        Shift(from, stop, lead - Width(items[from].Lead));
        items.RemoveRange(from, block.Count);
        to = items.IndexOf(other);
        items.InsertRange(
            where switch { OutlinePlace.Before => to, OutlinePlace.First => to + 1, _ => Stop(to) },
            block);
        return true;
    }

    private int At(int id) => items.FindIndex(item => item.Id == id);

    /// <summary>The place after the item and everything under it.</summary>
    private int Stop(int at)
    {
        var next = at + 1;
        while (next < items.Count && Width(items[next].Lead) > Width(items[at].Lead))
        {
            next++;
        }

        return next;
    }

    private int? Before(int at)
    {
        var width = Width(items[at].Lead);
        for (var other = at - 1; other >= 0; other--)
        {
            if (Width(items[other].Lead) <= width)
            {
                return Width(items[other].Lead) == width ? other : null;
            }
        }

        return null;
    }

    private void Shift(int from, int to, int by)
    {
        foreach (var item in items.GetRange(from, to - from))
        {
            item.Lead = new string(' ', Math.Max(0, Width(item.Lead) + by));
            for (var line = 0; line < item.Rest.Count; line++)
            {
                var rest = item.Rest[line];
                if (!string.IsNullOrWhiteSpace(rest))
                {
                    var space = rest.Length - rest.TrimStart(' ', '\t').Length;
                    item.Rest[line] = new string(' ', Math.Max(0, Width(rest[..space]) + by)) + rest[space..];
                }
            }
        }
    }

    /// <summary>A numbered item is followed by the next number.</summary>
    private static string Next(string mark)
    {
        var digits = mark.TakeWhile(char.IsAsciiDigit).Count();
        var space = mark.TrimEnd().Length;
        var next = digits == 0 ? mark[..space] : $"{int.Parse(mark.AsSpan(0, digits)) + 1}{mark[digits..space]}";
        return next + " ";
    }

    private static bool IsRule(string trimmed)
    {
        var marks = trimmed.Where(c => !char.IsWhiteSpace(c)).ToList();
        return marks.Count >= 3 && marks[0] is '-' or '*' && marks.TrueForAll(c => c == marks[0]);
    }

    /// <summary>Columns of leading space, with a tab going to the next multiple of four.</summary>
    private static int Width(string lead) => lead.Aggregate(0, (width, c) => c == '\t' ? width + 4 - (width % 4) : width + 1);

    private static string Strip(string line, int column)
    {
        var at = 0;
        var width = 0;
        while (at < line.Length && width < column && line[at] is ' ' or '\t')
        {
            width = line[at] == '\t' ? width + 4 - (width % 4) : width + 1;
            at++;
        }

        return line[at..];
    }
}
