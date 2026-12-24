using Goo;
using Larik.Editor;

namespace Larik.Tests.P04;

public sealed class EditorBufferTests
{
    // CRLF, trailing spaces, incomplete markup, Arabic, a combining mark and a non-BMP character.
    private const string Source = "# Title  \r\n\r\n**unclosed é مرحبا 𝄞\t\n";

    private static TextCommand Insert(string text) => new(TextCommandKind.Insert, false) { Text = text };

    private static TextCommand Command(TextCommandKind kind) => new(kind, false);

    private static TextSelection Caret(int offset) => new(new TextPosition(offset), new TextPosition(offset));

    [Test]
    public async Task Two_panes_share_one_document_with_independent_selections()
    {
        using var workspace = new BufferWorkspace();
        using var first = workspace.OpenPane("scene", "one two");
        using var second = workspace.OpenPane("scene", "ignored because the buffer is already open");

        first.Controller.Selection = Caret(0);
        second.Controller.Selection = Caret(7);
        first.Controller.Execute(Insert("zero "));

        await Assert.That(second.Buffer).IsSameReferenceAs(first.Buffer);
        await Assert.That(second.Buffer.Text).IsEqualTo("zero one two");
        await Assert.That(first.Controller.Selection.Active.Offset).IsEqualTo(5);
        await Assert.That(second.Controller.Selection.Active.Offset).IsEqualTo(12);
    }

    [Test]
    public async Task Typing_undo_is_shared_and_a_new_edit_clears_redo()
    {
        using var workspace = new BufferWorkspace();
        using var first = workspace.OpenPane("scene", "a");
        using var second = workspace.OpenPane("scene", "a");

        first.Controller.Selection = Caret(1);
        first.Controller.Execute(Insert("b"));
        second.Controller.Execute(Command(TextCommandKind.Undo));
        await Assert.That(first.Buffer.Text).IsEqualTo("a");
        await Assert.That(first.Buffer.CanRedo).IsTrue();

        first.Controller.Execute(Insert("c"));
        await Assert.That(first.Buffer.CanRedo).IsFalse();
    }

    [Test]
    public async Task Edits_paste_and_undo_keep_the_exact_source()
    {
        using var workspace = new BufferWorkspace();
        using var pane = workspace.OpenPane("scene", Source);
        pane.Controller.Selection = Caret(Source.Length);

        const string pasted = "- item  \r\n  - nested ⁠é\r";
        pane.Controller.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = pasted });
        await Assert.That(pane.Buffer.Text).IsEqualTo(Source + pasted);

        pane.Controller.Execute(Command(TextCommandKind.Undo));
        await Assert.That(pane.Buffer.Text).IsEqualTo(Source);
        pane.Controller.Execute(Command(TextCommandKind.Redo));
        await Assert.That(pane.Buffer.Text).IsEqualTo(Source + pasted);
    }

    [Test]
    [Arguments("é")]
    [Arguments("𝄞")]
    [Arguments("\r\n")]
    public async Task Backspace_removes_a_whole_grapheme(string grapheme)
    {
        using var workspace = new BufferWorkspace();
        using var pane = workspace.OpenPane("scene", "a" + grapheme);
        pane.Controller.Selection = Caret(1 + grapheme.Length);

        pane.Controller.Execute(Command(TextCommandKind.DeleteBackward));

        await Assert.That(pane.Buffer.Text).IsEqualTo("a");
    }

    [Test]
    public async Task Undo_survives_eviction_of_a_clean_buffer()
    {
        using var workspace = new BufferWorkspace();
        var pane = workspace.OpenPane("scene", "draft");
        pane.Controller.Selection = Caret(5);
        pane.Controller.Execute(Insert(" two"));
        var buffer = pane.Buffer;
        buffer.Acknowledge(buffer.Version);
        pane.Dispose();

        await Assert.That(workspace.TryEvict("scene")).IsTrue();
        using var reopened = workspace.OpenPane("scene", "draft two");
        reopened.Controller.Execute(Command(TextCommandKind.Undo));

        await Assert.That(reopened.Buffer.Text).IsEqualTo("draft");
        await Assert.That(reopened.Buffer.IsDirty).IsTrue();
    }

    [Test]
    public async Task Dirty_or_visible_buffers_are_not_evicted()
    {
        using var workspace = new BufferWorkspace();
        var pane = workspace.OpenPane("scene", "draft");
        await Assert.That(workspace.TryEvict("scene")).IsFalse();

        pane.Controller.Execute(Insert("x"));
        pane.Dispose();
        await Assert.That(workspace.TryEvict("scene")).IsFalse();
    }

    [Test]
    public async Task An_older_save_acknowledgement_leaves_the_buffer_dirty()
    {
        using var workspace = new BufferWorkspace();
        using var pane = workspace.OpenPane("scene", "");
        pane.Controller.Execute(Insert("a"));
        var older = pane.Buffer.Version;
        pane.Controller.Execute(Insert("b"));

        pane.Buffer.Acknowledge(older);

        await Assert.That(pane.Buffer.IsDirty).IsTrue();
        pane.Buffer.Acknowledge(pane.Buffer.Version);
        await Assert.That(pane.Buffer.IsDirty).IsFalse();
    }

    [Test]
    public async Task Late_styles_for_an_older_version_are_dropped()
    {
        using var workspace = new BufferWorkspace();
        using var pane = workspace.OpenPane("scene", "# Heading");
        var version = pane.Buffer.Version;
        var spans = MarkdownStyler.Analyze(pane.Buffer.Text);
        pane.Controller.Selection = Caret(0);
        pane.Controller.Execute(Insert("x"));

        await Assert.That(pane.Buffer.ApplyStyles(version, spans)).IsFalse();
        await Assert.That(pane.Buffer.StyleCount).IsEqualTo(0);
        await Assert.That(pane.Buffer.ApplyStyles(pane.Buffer.Version, MarkdownStyler.Analyze("# H"))).IsTrue();
    }

    [Test]
    public async Task Styler_spans_use_source_offsets_and_do_not_change_text()
    {
        const string text = "# عنوان 𝄞\r\nplain **bold é** and *it* `co*de`\n";
        var spans = MarkdownStyler.Analyze(text);

        var covered = spans.Select(s => (s.Kind, text.Substring(s.Start, s.Length))).ToArray();
        await Assert.That(covered).IsEquivalentTo(new[]
        {
            (StyleKind.Heading, "# عنوان 𝄞"),
            (StyleKind.Strong, "**bold é**"),
            (StyleKind.Emphasis, "*it*"),
            (StyleKind.Code, "`co*de`"),
        });
    }
}
