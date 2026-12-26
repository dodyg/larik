using Larik.Editor;

namespace Larik.Tests.U05;

public sealed class FormattingTests
{
    /// <summary>Text with the selection between square marks, before and after.</summary>
    private static string Run(string marked, FormatKind kind)
    {
        var start = marked.IndexOf('⟦');
        var end = marked.IndexOf('⟧') - 1;
        var text = marked.Replace("⟦", "").Replace("⟧", "");
        var edit = Formatting.Edit(text, start, end - start, kind);
        var after = string.Concat(text.AsSpan(0, edit.Start), edit.Inserted, text.AsSpan(edit.Start + edit.Length));
        return after.Insert(edit.SelectionStart + edit.SelectionLength, "⟧").Insert(edit.SelectionStart, "⟦");
    }

    [Test]
    [Arguments("a ⟦word⟧ b", FormatKind.Bold, "a **⟦word⟧** b")]
    [Arguments("a ⟦word⟧ b", FormatKind.Strike, "a ~~⟦word⟧~~ b")]
    [Arguments("a ~~⟦word⟧~~ b", FormatKind.Strike, "a ⟦word⟧ b")]
    [Arguments("a **⟦word⟧** b", FormatKind.Bold, "a ⟦word⟧ b")]
    [Arguments("a ⟦**word**⟧ b", FormatKind.Bold, "a ⟦word⟧ b")]
    [Arguments("a ⟦ word ⟧ b", FormatKind.Bold, "a  **⟦word⟧**  b")]
    [Arguments("a wo⟦⟧rd b", FormatKind.Italic, "a *⟦word⟧* b")]
    [Arguments("a **⟦word⟧** b", FormatKind.Italic, "a ***⟦word⟧*** b")]
    [Arguments("a ***⟦word⟧*** b", FormatKind.Italic, "a **⟦word⟧** b")]
    [Arguments("a ***⟦word⟧*** b", FormatKind.Bold, "a *⟦word⟧* b")]
    [Arguments("a *⟦word⟧* b", FormatKind.Bold, "a ***⟦word⟧*** b")]
    [Arguments("a ⟦⟧ b", FormatKind.Bold, "a **⟦⟧** b")]
    [Arguments("a **⟦⟧** b", FormatKind.Bold, "a ⟦⟧ b")]
    [Arguments("كلمة⟦⟧", FormatKind.Bold, "**⟦كلمة⟧**")]
    [Arguments("⟦a`b⟧", FormatKind.Code, "``⟦a`b⟧``")]
    [Arguments("⟦x⟧", FormatKind.Code, "`⟦x⟧`")]
    [Arguments("`⟦x⟧`", FormatKind.Code, "⟦x⟧")]
    public async Task Inline_marks_toggle_around_the_selection_or_the_word(string before, FormatKind kind, string after) =>
        await Assert.That(Run(before, kind)).IsEqualTo(after);

    [Test]
    public async Task Inline_marks_stay_inside_each_line_and_after_its_list_mark()
    {
        await Assert.That(Run("⟦- one\r\n\r\ntwo⟧", FormatKind.Bold)).IsEqualTo("⟦- **one**\r\n\r\n**two**⟧");
        await Assert.That(Run("⟦- **one**\r\n\r\n**two**⟧", FormatKind.Bold)).IsEqualTo("⟦- one\r\n\r\ntwo⟧");
    }

    [Test]
    [Arguments("see ⟦the map⟧", "see [the map](⟦https://⟧)")]
    [Arguments("see ⟦https://example.org⟧", "see [⟦link text⟧](https://example.org)")]
    [Arguments("see ⟦⟧", "see [⟦link text⟧](https://)")]
    public async Task A_link_leaves_what_is_still_missing_selected(string before, string after) =>
        await Assert.That(Run(before, FormatKind.Link)).IsEqualTo(after);

    [Test]
    [Arguments("x\nti⟦⟧tle\ny", FormatKind.Heading2, "x\n## ti⟦⟧tle\ny")]
    [Arguments("## ti⟦⟧tle", FormatKind.Heading2, "ti⟦⟧tle")]
    [Arguments("# ti⟦⟧tle", FormatKind.Heading3, "### ti⟦⟧tle")]
    [Arguments("⟦a\n\nb⟧", FormatKind.Bullets, "⟦- a\n\n- b⟧")]
    [Arguments("⟦- a\n- b⟧", FormatKind.Bullets, "⟦a\nb⟧")]
    [Arguments("⟦- a\r\n- b⟧", FormatKind.Numbers, "⟦1. a\r\n2. b⟧")]
    [Arguments("⟦a\n\nb⟧", FormatKind.Quote, "⟦> a\n>\n> b⟧")]
    [Arguments("⟦> a\n>\n> b⟧", FormatKind.Quote, "⟦a\n\nb⟧")]
    [Arguments("⟦⟧", FormatKind.Bullets, "- ⟦⟧")]
    public async Task Line_marks_toggle_replace_each_other_and_keep_line_endings(string before, FormatKind kind, string after) =>
        await Assert.That(Run(before, kind)).IsEqualTo(after);
}
