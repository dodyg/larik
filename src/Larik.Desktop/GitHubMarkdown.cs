using System.Text.RegularExpressions;
using Larik.Editor;
using Larik.Plugin.Abstractions;

namespace Larik.Desktop;

/// <summary>What GitHub writes beyond ordinary Markdown: buttons for it, and how it is read.</summary>
internal sealed partial class GitHubMarkdownModule() : BundledModule(Id, Help, readsSource: true)
{
    public const string Id = "dev.larik.github-markdown";

    private const string Help = """"
        Adds buttons above the text for what GitHub writes beyond ordinary Markdown:

        - **Strikethrough**: `~~struck~~`
        - **Task list**: `- [ ] to do` and `- [x] done`
        - **Table**: a table to fill in
        - **Alert**: a quote that begins with `[!NOTE]`, `[!TIP]`, `[!IMPORTANT]`, `[!WARNING]` or `[!CAUTION]`. Choose the type from the button. Choosing the type the alert already has takes it away, and another type changes it

        With the module on, the preview and the Read page show an alert under its name. Write `NOTE`, `TIP`, `IMPORTANT`, `WARNING` or `CAUTION`:

        ~~~
        > [!WARNING]
        > The ice is thin.
        ~~~

        A colon in the line under a table's headings sets the column: `:--` to the left, `:-:` in the middle, `--:` to the right.

        Tables, task lists, strikethrough and links are read with the module off too. A Word export keeps an alert as a quote with its marker.
        """";

    protected override void Register(IPluginContext context)
    {
        context.AddTool(new("strike", "Strikethrough", "M5 12 H19 M16 6 C13 3 7 4 8 8 M8 18 C11 21 18 20 16 15", Strike));
        context.AddTool(new("tasks", "Task list", "M4 5 H10 V11 H4 Z M5.5 8 L7 9.5 L9 6.5 M4 15 H10 V21 H4 Z M13 8 H20 M13 18 H20", Tasks));
        context.AddTool(new("table", "Table", "M4 5 H20 V19 H4 Z M4 10 H20 M12 5 V19", Table));
        foreach (var kind in Kinds)
        {
            context.AddTool(new(
                $"alert-{kind.Marker}", kind.Title, "M12 3 L22 20 H2 Z M12 10 V14 M12 17 H12.01",
                (text, start, length) => Alert(kind.Marker, text, start, length), Menu: "Alert"));
        }

        context.AddMarkdown(new(Id, Kinds, AlignsTables: true));
    }

    private static readonly AlertKind[] Kinds =
        [new("NOTE", "Note"), new("TIP", "Tip"), new("IMPORTANT", "Important"), new("WARNING", "Warning"), new("CAUTION", "Caution")];

    private static TextEdit Strike(string text, int start, int length)
    {
        var made = Formatting.Edit(text, start, length, FormatKind.Strike);
        return new(made.Start, made.Length, made.Inserted, made.SelectionStart, made.SelectionLength);
    }

    /// <summary>The whole lines that the selection touches.</summary>
    private static (int From, int To) Lines(string text, int start, int length)
    {
        var from = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var last = length > 0 && text[start + length - 1] == '\n' ? start + length - 1 : start + length;
        var to = text.IndexOf('\n', last);
        return (from, to < 0 ? text.Length : to);
    }

    /// <summary>Replaces whole lines, keeping the caret on its words or the lines selected.</summary>
    private static TextEdit Rewritten(string text, int start, int length, int from, int to, string written)
    {
        if (length > 0)
        {
            return new(from, to - from, written, from, written.Length);
        }

        var end = text.IndexOf('\n', start);
        var behind = (end < 0 ? text.Length : end) - start;
        var inside = text.AsSpan(from, start - from).Count('\n');
        var lines = written.Split('\n');
        var line = Math.Clamp(inside + lines.Length - text.AsSpan(from, to - from).Count('\n') - 1, 0, lines.Length - 1);
        var at = lines.Take(line).Sum(l => l.Length + 1) + Math.Max(0, lines[line].Length - behind);
        return new(from, to - from, written, from + at, 0);
    }

    private static TextEdit Tasks(string text, int start, int length)
    {
        var (from, to) = Lines(text, start, length);
        var lines = text[from..to].Split('\n');
        var remove = lines.Where(l => l.Trim().Length > 0).DefaultIfEmpty("").All(l => Task().IsMatch(l));
        var written = string.Join('\n', lines.Select(l =>
            remove ? Task().Replace(l, "$1")
            : l.Trim().Length == 0 && lines.Length > 1 || Task().IsMatch(l) ? l
            : Item().Replace(l, "$1- [ ] ", 1)));
        return Rewritten(text, start, length, from, to, written);
    }

    private static TextEdit Alert(string marker, string text, int start, int length)
    {
        var (from, to) = Lines(text, start, length);
        // Looking up from the selection finds the alert it stands in.
        var head = from;
        while (head > 0 && text[head] == '>' && !Head().IsMatch(text[head..]))
        {
            head = text.LastIndexOf('\n', Math.Max(0, head - 2)) + 1;
        }

        if (head < text.Length && Head().Match(text[head..]) is { Success: true } found && found.Groups[1].Value != marker)
        {
            // Another type keeps the text and takes the place of this one.
            var name = found.Groups[1];
            var at = head + name.Index;
            var grown = marker.Length - name.Length;
            var moved = start >= at + name.Length ? start + grown : start;
            return new(at, name.Length, marker, moved, length);
        }

        if (head < text.Length && Head().IsMatch(text[head..]))
        {
            var lines = text[head..].Split('\n');
            var quoted = lines.TakeWhile(l => l.StartsWith('>')).ToList();
            var end = head + quoted.Sum(l => l.Length + 1) - 1;
            var written = string.Join('\n', quoted.Skip(1).Select(l => l.Length > 1 && l[1] == ' ' ? l[2..] : l[1..]));
            var caret = Math.Max(head, start - (from - head == 0 ? 0 : quoted[0].Length + 1) - 2);
            return new(head, end - head, written, length > 0 ? head : caret, length > 0 ? written.Length : 0);
        }

        var made = $"> [!{marker}]\n" + string.Join('\n', text[from..to].Split('\n').Select(l => l.Length == 0 ? "> " : "> " + l));
        return Rewritten(text, start, length, from, to, made);
    }

    private static TextEdit Table(string text, int start, int length)
    {
        const string table = "| Column 1 | Column 2 |\n| --- | --- |\n|  |  |\n";
        var (from, to) = Lines(text, start, 0);
        // It goes on lines of its own, after the one the caret is on.
        var at = to == from ? from : to;
        var before = at == 0 ? "" : to == from ? "\n" : "\n\n";
        if (to == from && from >= 2 && text[from - 2] == '\n')
        {
            before = "";
        }

        return new(at, 0, before + table, at + before.Length + 2, "Column 1".Length);
    }

    /// <summary>A list item with a box, keeping what stood before the list mark.</summary>
    [GeneratedRegex(@"\A([ \t>]*)[-*+] \[[ xX]\] ")]
    private static partial Regex Task();

    /// <summary>The start of a line with its list mark, if it has one.</summary>
    [GeneratedRegex(@"\A([ \t>]*)(?:[-*+] )?")]
    private static partial Regex Item();

    [GeneratedRegex(@"\A> \[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\][ \t]*(?=\n|\z)")]
    private static partial Regex Head();
}
