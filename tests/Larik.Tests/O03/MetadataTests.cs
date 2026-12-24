using Goo;
using Larik.Desktop;
using Larik.Markdown;
using Larik.Tests.P05;

namespace Larik.Tests.O03;

public sealed class MetadataTests
{
    // A header with unknown keys and comments, then a mixed Arabic and English paragraph.
    private const string Source =
        "---\r\ntitle: \"The Survey\"  # working title\r\nmood: calm\r\ntags: [research, astronomy]\r\n---\r\n\r\n"
        + ":::metadata {scope=next}\r\n# checked by hand\r\nlanguage: ar\r\nverification: 'not yet' # مراجعة\r\n:::\r\n"
        + "بُني المرصد في The observatory opened in 1895.\r\n\r\nPlain paragraph.  \r\n";

    private static int DirectiveLine(string source) =>
        Metadata.Read(source).Single(b => b.Scope == MetadataScope.Paragraph).Line;

    private static string Changed(string source, int line, string key, params string[]? values)
    {
        var edit = Metadata.Change(source, line, key, values);
        return edit.Patch?.Apply(source) ?? throw new InvalidOperationException(edit.Problem);
    }

    [Test]
    public async Task A_change_touches_only_the_value()
    {
        var line = DirectiveLine(Source);

        await Assert.That(Changed(Source, line, "verification", "done, twice"))
            .IsEqualTo(Source.Replace("'not yet'", "'done, twice'"));
        await Assert.That(Changed(Source, line, "language", "en-GB")).IsEqualTo(Source.Replace("language: ar", "language: en-GB"));
        await Assert.That(Changed(Source, 1, "title", "A \"new\" name"))
            .IsEqualTo(Source.Replace("\"The Survey\"", "\"A \\\"new\\\" name\""));
        await Assert.That(Changed(Source, 1, "tags", "sky")).IsEqualTo(Source.Replace("[research, astronomy]", "[sky]"));
    }

    [Test]
    [Arguments("null")]
    [Arguments("a: b")]
    [Arguments("# not a comment")]
    [Arguments("{braces}")]
    [Arguments("trailing ")]
    [Arguments("back\\slash and 'quote'")]
    [Arguments("مرحبا 𝄞")]
    public async Task Any_one_line_value_is_written_so_that_it_reads_back(string value)
    {
        var after = Changed(Source, DirectiveLine(Source), "language", value);

        var field = Metadata.Read(after)[1].Fields.Single(f => f.Key == "language");
        await Assert.That(field.Values.Single()).IsEqualTo(value);
        await Assert.That(LarikMarkdown.Analyze(after).PublicSource).IsEqualTo(LarikMarkdown.Analyze(Source).PublicSource);
    }

    [Test]
    public async Task A_field_is_added_and_removed_as_one_line()
    {
        var line = DirectiveLine(Source);

        var added = Changed(Source, line, "reviewer", "Sam");
        await Assert.That(added).IsEqualTo(Source.Replace("# مراجعة\r\n", "# مراجعة\r\nreviewer: Sam\r\n"));
        await Assert.That(Changed(added, line, "reviewer", null)).IsEqualTo(Source);
        await Assert.That(Changed("Body\n", 0, "title", "New")).IsEqualTo("---\ntitle: New\n---\nBody\n");
        await Assert.That(Changed("---\ntitle: New\n---\nBody\n", 1, "title", null)).IsEqualTo("Body\n");
    }

    [Test]
    public async Task Removing_a_key_shows_what_applies_instead()
    {
        var defaults = new MetadataDefaults("Binder name", "en");
        var line = DirectiveLine(Source);

        await Assert.That(Metadata.Effective(Source, "title", defaults).Origin).IsEqualTo(ValueOrigin.Document);
        await Assert.That(Metadata.Effective(Changed(Source, 1, "title", null), "title", defaults).Values.Single())
            .IsEqualTo("Binder name");
        await Assert.That(Metadata.Effective(Source, "language", defaults, line).Origin).IsEqualTo(ValueOrigin.Paragraph);
        await Assert.That(Metadata.Effective(Source, "language", defaults).Origin).IsEqualTo(ValueOrigin.Default);
    }

    [Test]
    [Arguments(":::metadata {scope=next}\na: 1\n:::\n\n# Heading\n")]
    [Arguments(":::metadata {scope=next}\na: 1\n:::\n")]
    [Arguments(":::metadata {scope=next}\na: 1\na: 2\n:::\nText\n")]
    [Arguments(":::metadata {scope=next}\na: &x 1\nb: *x\n:::\nText\n")]
    [Arguments(":::metadata {scope=next}\na: {b: 1}\n:::\nText\n")]
    public async Task A_detached_or_unsafe_directive_is_left_to_the_source(string source)
    {
        var block = Metadata.Read(source).Single();

        await Assert.That(block.Problem).IsNotNull();
        await Assert.That(Metadata.Change(source, block.Line, "a", ["2"]).Patch).IsNull();
    }

    [Test]
    [Arguments("a:\n  - x\n  - y")]
    [Arguments("a: one\n  two")]
    [Arguments("a: |\n  x")]
    public async Task A_value_over_several_lines_is_left_to_the_source(string yaml)
    {
        var source = $":::metadata {{scope=next}}\n{yaml}\n:::\nText\n";

        await Assert.That(Metadata.Change(source, 1, "a", ["z"]).Patch).IsNull();
    }

    [Test]
    public async Task A_patch_does_not_apply_to_text_that_has_changed()
    {
        var patch = Metadata.Change(Source, DirectiveLine(Source), "language", ["en"]).Patch!;

        await Assert.That(patch.Apply(Source + "more")).IsNull();
        await Assert.That(patch.Apply(Source)).IsNotNull();
    }

    [Test]
    public async Task The_inspector_saves_a_change_as_one_undo_step_that_survives_reopening()
    {
        var root = ProjectFixture.NewRoot();
        var services = new WorkspaceServices(new Immediate(), TimeProvider.System, Path.Combine(root, "device"), Guid.NewGuid());
        var directory = Path.Combine(root, "p.larik");
        try
        {
            var workspace = Workspace.Create(directory, ProjectTemplate.Blank, "Name", services);
            var document = workspace.CreateDocument("Binder name");
            var pane = workspace.Show(0, document);
            pane.Controller.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = Source });
            var inspector = new Inspector(workspace, document, "Binder name");
            var line = DirectiveLine(Source);

            await Assert.That(inspector.Propose(line, "verification", null)).IsTrue();
            await Assert.That(inspector.Proposed!.Summary).IsEqualTo("Remove verification. Nothing applies instead.");
            await Assert.That(inspector.Propose(1, "title", null)).IsTrue();
            await Assert.That(inspector.Proposed!.Summary).Contains("Binder name");
            await Assert.That(inspector.Propose(line, "verification", ["done"])).IsTrue();
            pane.Controller.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = "x" });
            await Assert.That(inspector.Commit()).IsFalse();

            var typed = workspace.Current(document);
            inspector.Propose(line, "verification", ["done"]);
            await Assert.That(inspector.Commit()).IsTrue();
            var patched = typed.Replace("'not yet'", "'done'");
            await Assert.That(workspace.Current(document)).IsEqualTo(patched);
            pane.Controller.Execute(new TextCommand(TextCommandKind.Undo, false));
            await Assert.That(workspace.Current(document)).IsEqualTo(typed);
            pane.Controller.Execute(new TextCommand(TextCommandKind.Redo, false));

            await Assert.That(await workspace.CloseAsync()).IsTrue();
            using var reopened = Workspace.Open(directory, services);
            await Assert.That(reopened.Current(document)).IsEqualTo(patched);
        }
        finally
        {
            ProjectFixture.Delete(root);
        }
    }

    private sealed class Immediate : Larik.Application.IUiDispatcher
    {
        public void Post(Action action) => action();
    }
}
