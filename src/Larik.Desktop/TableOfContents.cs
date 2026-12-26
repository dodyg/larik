using System.Text.RegularExpressions;
using Larik.Markdown;
using Larik.Plugin.Abstractions;

namespace Larik.Desktop;

/// <summary>Lists the headings of the open document where the writer asks, as ordinary Markdown.</summary>
internal sealed partial class TableOfContentsModule() : BundledModule(Id, Help, readsSource: true)
{
    public const string Id = "dev.larik.table-of-contents";

    private const string Name = "Table of contents";

    private const string Help = """
        Lists the headings of the open document where you ask.

        1. Put the cursor where the contents should go.
        2. Press the **Table of contents** button above the text and choose how many levels of headings to list, from 1 to 6. Levels are counted from the highest heading in the document.

        The list is ordinary Markdown under a line **Contents**, so it is read and exported like any other list. It does not follow your headings by itself: press the button again to bring it up to date, or to change its depth. This rewrites the list under **Contents** wherever it stands.

        The entries are not links. Private fields, quotes and code blocks give no entries.
        """;

    protected override void Register(IPluginContext context)
    {
        for (var levels = 1; levels <= 6; levels++)
        {
            var depth = levels;
            context.AddTool(new(
                $"contents-{depth}", depth == 1 ? "1 level" : $"{depth} levels", "M4 6 H6 M9 6 H20 M7 12 H9 M12 12 H20 M10 18 H12 M15 18 H20",
                (text, start, length) => Contents(depth, text, start, length), Menu: Name));
        }
    }

    private static TextEdit Contents(int depth, string text, int start, int length)
    {
        var none = new TextEdit(start, 0, "", start, length);
        var analysis = LarikMarkdown.Analyze(text);
        var headings = ReaderText.Lines(Guid.Empty, analysis.PublicSource, analysis.Map)
            .Where(line => line.Kind == ReaderKind.Heading && !line.Quoted)
            .ToList();
        if (headings.Count == 0)
        {
            return none;
        }

        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var top = headings.Min(line => line.Level);
        var above = new Stack<int>();
        var entries = new List<string>();
        foreach (var heading in headings.Where(line => line.Level < top + depth))
        {
            // Indented by the headings it stands under, so that a skipped level does not indent twice.
            while (above.Count > 0 && above.Peek() >= heading.Level)
            {
                above.Pop();
            }

            var title = string.Concat(heading.Runs.Where(run => !run.Style.HasFlag(ReaderStyle.Quiet)).Select(run => run.Text)).Trim();
            entries.Add($"{new string(' ', 2 * above.Count)}- {Escaped(title)}");
            above.Push(heading.Level);
        }

        var list = $"**Contents**{newline}{newline}{string.Join(newline, entries)}";
        if (Listed().Match(text) is { Success: true } old)
        {
            var kept = old.Value.TrimEnd('\r', '\n');
            return kept == list ? none : new(old.Index, kept.Length, list, old.Index + list.Length, 0);
        }

        // On lines of its own: above the line when the cursor starts it or it is empty, and else below it.
        var from = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var end = text.IndexOf('\n', from);
        var to = end < 0 ? text.Length : end + 1;
        var at = start == from || text.AsSpan(from, to - from).IsWhiteSpace() ? from : to;
        // A header of fields is one only at the very top.
        at = Math.Max(at, Header().Match(text).Length);
        var head = text[..at];
        var tail = text[at..];
        var before = head.Length == Header().Match(text).Length || head.EndsWith(newline + newline, StringComparison.Ordinal) ? ""
            : head.EndsWith('\n') ? newline : newline + newline;
        var after = tail.Length == 0 || tail.StartsWith('\n') || tail.StartsWith('\r') ? newline : newline + newline;
        return new(at, 0, before + list + after, at + before.Length + list.Length, 0);
    }

    /// <summary>A title that would be read as marks is written so that it is read as it stands.</summary>
    private static string Escaped(string title) => Opening().Replace(Marks().Replace(title, @"\$0"), @"$1\$2", 1);

    [GeneratedRegex(@"[\\`*_\[\]<~]")]
    private static partial Regex Marks();

    /// <summary>What would start a list, a heading or a quote inside the list item.</summary>
    [GeneratedRegex(@"\A(\d*)([#>+-]|(?<=\d)[.)])")]
    private static partial Regex Opening();

    [GeneratedRegex(@"\A\uFEFF?---[ \t]*\r?\n(?:[^\n]*\n)*?---[ \t]*(?:\r?\n|\z)")]
    private static partial Regex Header();

    /// <summary>A list made earlier: the line Contents and the list items under it.</summary>
    [GeneratedRegex(@"^\*\*Contents\*\*[ \t]*\r?\n(?:[ \t]*\r?\n)?(?:[ \t]*- [^\n]*(?:\n|\z))+", RegexOptions.Multiline)]
    private static partial Regex Listed();
}
