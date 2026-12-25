using Larik.Markdown;

namespace Larik.Tests.U05;

public sealed class OutlineTextTests
{
    private const string Story =
        "---\ntags:\n- sea\n---\n\n# Story\n\n- One\n  What happens.\n\n  - Inner\n- Two\n* Three\n";

    private static OutlineText.Item Item(OutlineText outline, string title) => outline.Items.Single(i => i.Title == title);

    private static string Shape(OutlineText outline) =>
        string.Join(" ", outline.Items.Select(i => new string('>', outline.Depth(i.Id)) + i.Title));

    [Test]
    [Arguments(Story)]
    [Arguments("")]
    [Arguments("Words only.\n")]
    [Arguments("- a\r\n\tmore\r\n\t- b\r\n\r\nloose words\r\n- c")]
    [Arguments("```\n- not an item\n```\n1. a\n-\n")]
    public async Task What_is_read_is_written_back_exactly(string text) =>
        await Assert.That(OutlineText.Parse(text).ToString()).IsEqualTo(text);

    [Test]
    public async Task Front_matter_and_code_hold_no_items()
    {
        await Assert.That(Shape(OutlineText.Parse(Story))).IsEqualTo("One >Inner Two Three");
        await Assert.That(Shape(OutlineText.Parse("```\n- x\n```\n- a\n"))).IsEqualTo("a");
    }

    [Test]
    public async Task Titles_and_notes_change_only_their_own_lines()
    {
        var outline = OutlineText.Parse(Story);
        await Assert.That(outline.Note(Item(outline, "One").Id)).IsEqualTo("What happens.");
        outline.SetTitle(Item(outline, "Two").Id, "Second");
        outline.SetNote(Item(outline, "Inner").Id, "Deeper.\nAnd more.");
        await Assert.That(outline.ToString()).IsEqualTo(Story
            .Replace("- Two\n", "- Second\n")
            .Replace("  - Inner\n", "  - Inner\n    Deeper.\n    And more.\n"));
        outline.SetNote(Item(outline, "One").Id, "");
        await Assert.That(outline.Note(Item(outline, "One").Id)).IsEqualTo("");
    }

    [Test]
    public async Task Items_are_added_nested_and_moved_with_what_is_under_them()
    {
        var outline = OutlineText.Parse("- a\n- b\n  - c\n- d");
        var b = Item(outline, "b").Id;

        await Assert.That(outline.Indent(Item(outline, "a").Id)).IsFalse();
        await Assert.That(outline.Indent(b)).IsTrue();
        await Assert.That(outline.ToString()).IsEqualTo("- a\n  - b\n    - c\n- d");
        await Assert.That(outline.Outdent(b)).IsTrue();
        await Assert.That(outline.Outdent(b)).IsFalse();

        await Assert.That(outline.Move(b, 1)).IsTrue();
        await Assert.That(outline.ToString()).IsEqualTo("- a\n- d\n- b\n  - c\n");
        await Assert.That(outline.Move(b, 1)).IsFalse();
        await Assert.That(outline.Move(b, -1)).IsTrue();
        await Assert.That(Shape(outline)).IsEqualTo("a b >c d");

        // Under an open item with children the new one is its first child, else its next sibling.
        outline.SetTitle(outline.Insert(b, folded: false), "first");
        outline.SetTitle(outline.Insert(b, folded: true), "after");
        await Assert.That(Shape(outline)).IsEqualTo("a b >first >c after d");

        await Assert.That(outline.Remove(b)).IsFalse();
        await Assert.That(outline.Remove(Item(outline, "after").Id)).IsTrue();
        await Assert.That(Shape(outline)).IsEqualTo("a b >first >c d");
    }

    [Test]
    public async Task Outdenting_leaves_the_following_siblings_with_their_parent()
    {
        var outline = OutlineText.Parse("- p\n  - x\n  - y\n- q\n");
        outline.Outdent(Item(outline, "x").Id);
        await Assert.That(outline.ToString()).IsEqualTo("- p\n  - y\n- x\n- q\n");
    }

    [Test]
    public async Task A_line_is_put_before_after_or_into_another_with_what_is_under_it()
    {
        const string text = "- a\n  - a1\n- b\n  note\n  - b1\n- c";
        var outline = OutlineText.Parse(text);
        int Id(string title) => Item(outline, title).Id;

        // Not onto itself or into what it holds.
        await Assert.That(outline.Place(Id("b"), Id("b"), OutlinePlace.After)).IsFalse();
        await Assert.That(outline.Place(Id("b"), Id("b1"), OutlinePlace.Into)).IsFalse();
        await Assert.That(outline.ToString()).IsEqualTo(text);

        outline.Place(Id("b"), Id("a1"), OutlinePlace.Before);
        await Assert.That(outline.ToString()).IsEqualTo("- a\n  - b\n    note\n    - b1\n  - a1\n- c");
        outline.Place(Id("b"), Id("c"), OutlinePlace.After);
        await Assert.That(outline.ToString()).IsEqualTo("- a\n  - a1\n- c\n- b\n  note\n  - b1\n");
        outline.Place(Id("c"), Id("a"), OutlinePlace.Into);
        await Assert.That(Shape(outline)).IsEqualTo("a >a1 >c b >b1");
        outline.Place(Id("c"), Id("a"), OutlinePlace.First);
        await Assert.That(Shape(outline)).IsEqualTo("a >c >a1 b >b1");
    }

    [Test]
    public async Task The_first_item_follows_what_is_already_written()
    {
        var outline = OutlineText.Parse("Premise.");
        outline.SetTitle(outline.Insert(null, folded: false), "a");
        await Assert.That(outline.ToString()).IsEqualTo("Premise.\n\n- a\n");
    }
}
