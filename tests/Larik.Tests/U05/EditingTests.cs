using Goo;
using Larik.Contracts;
using Larik.Desktop;
using Larik.Editor;
using Larik.Markdown;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

public sealed class EditingTests
{
    private static string Text(Window window) => window.Workspace.Current(window.Desk.Document!.Value);

    private static void Select(Window window, string part)
    {
        var at = Text(window).IndexOf(part, StringComparison.Ordinal);
        window.Desk.Left!.Controller.Selection = new(new TextPosition(at), new TextPosition(at + part.Length));
    }

    [Test]
    public async Task Formatting_is_one_undo_step_and_is_saved()
    {
        using var window = new Window();
        window.Type("one two");
        Select(window, "two");

        await Assert.That(window.Desk.Format(FormatKind.Bold)).IsTrue();
        await Assert.That(Text(window)).IsEqualTo("one **two**");
        await window.Workspace.FlushAsync();
        await Assert.That(window.Workspace.Stored(window.Desk.Document!.Value)).IsEqualTo("one **two**");
        window.Desk.Left!.Controller.Execute(new TextCommand(TextCommandKind.Undo, false));
        await Assert.That(Text(window)).IsEqualTo("one two");
    }

    [Test]
    public async Task Formatting_that_would_change_or_detach_private_metadata_is_refused()
    {
        using var window = new Window();
        const string text = "---\ntags: [sea]\n---\n:::metadata {scope=next}\nnote: x\n:::\nbound\n";
        window.Type(text);

        foreach (var (part, kind) in new[] { ("sea", FormatKind.Bold), ("---", FormatKind.Bullets), ("bound", FormatKind.Heading1) })
        {
            Select(window, part);
            await Assert.That(window.Desk.Format(kind)).IsFalse();
            await Assert.That(Text(window)).IsEqualTo(text);
            await Assert.That(window.Desk.Message).Contains("metadata");
        }
    }

    [Test]
    public async Task Fields_are_added_to_the_document_and_to_the_paragraph_at_the_cursor()
    {
        using var window = new Window();
        window.Type("# Head\n\nfirst\n\nsecond\n");
        var inspector = window.Desk.Inspector!;

        await Assert.That(inspector.Add(MetadataScope.Document, 0, "tags", "sea, salt")).IsTrue();
        await Assert.That(inspector.Add(MetadataScope.Document, 0, "language", "en-GB")).IsTrue();
        await Assert.That(inspector.Add(MetadataScope.Document, 0, "language", "id")).IsFalse();
        await Assert.That(inspector.Message).Contains("already");
        await Assert.That(inspector.Add(MetadataScope.Paragraph, Text(window).IndexOf("cond", StringComparison.Ordinal), "note", "check: this")).IsTrue();
        await Assert.That(inspector.Add(MetadataScope.Paragraph, Text(window).IndexOf("cond", StringComparison.Ordinal), "by", "me")).IsTrue();

        await Assert.That(Text(window)).IsEqualTo(
            "---\ntags: [sea, salt]\nlanguage: en-GB\n---\n# Head\n\nfirst\n\n:::metadata {scope=next}\nnote: \"check: this\"\nby: me\n:::\nsecond\n");
        await Assert.That(LarikMarkdown.Analyze(Text(window)).PublicSource).IsEqualTo("# Head\n\nfirst\n\nsecond\n");
        await Assert.That(inspector.Add(MetadataScope.Paragraph, Text(window).IndexOf("Head", StringComparison.Ordinal), "note", "x")).IsFalse();
        await Assert.That(inspector.Message).Contains("paragraph");
    }

    [Test]
    public async Task The_inspector_follows_a_rename()
    {
        using var window = new Window();
        var binder = new BinderPanel(window.Desk) { Title = "Harbour" };
        binder.Rename();
        await Assert.That(window.Desk.Inspector!.Effective("title").Values.Single()).IsEqualTo("Harbour");
    }

    [Test]
    public async Task Undo_takes_back_the_newest_change_whether_typed_or_structural()
    {
        using var window = new Window();
        var bar = new CommandBar(window.Desk, window.Launcher);
        var binder = new BinderPanel(window.Desk) { Title = "Harbour" };
        binder.Rename();
        window.Type("words");
        string Title() => window.Workspace.Nodes.Single(n => n.NodeId == window.Desk.Document).Title;

        await Assert.That(bar.UndoName).IsEqualTo("Undo typing");
        await bar.UndoAsync();
        await Assert.That(Text(window)).IsEqualTo("");
        await Assert.That(Title()).IsEqualTo("Harbour");
        await bar.RedoAsync();
        await Assert.That(Text(window)).IsEqualTo("words");

        binder.Title = "Quay";
        binder.Rename();
        await Assert.That(bar.UndoName).Contains("Quay");
        await bar.UndoAsync();
        await Assert.That(Title()).IsEqualTo("Harbour");
        await Assert.That(Text(window)).IsEqualTo("words");
        await bar.RedoAsync();
        await Assert.That(Title()).IsEqualTo("Quay");
    }

    [Test]
    public async Task A_right_click_chooses_its_row_and_offers_what_applies_there()
    {
        using var window = new Window();
        var binder = new BinderPanel(window.Desk);
        binder.View();

        // Manuscript, Chapter 1, Scene 1, Research, Trash.
        binder.OpenMenu(2.5 * BinderPanel.RowHeight, new Point(40, 90));
        await Assert.That(window.Desk.Selected).IsEqualTo(window.Node("Scene 1"));
        await Assert.That(binder.MenuAt).IsNotNull();
        await Assert.That(binder.Actions().Single(a => a.Id == "rename").Disabled).IsFalse();

        binder.CloseMenu();
        binder.OpenMenu(4.5 * BinderPanel.RowHeight, new Point(40, 150));
        await Assert.That(window.Desk.Selected).IsEqualTo(window.Workspace.TrashId);
        await Assert.That(binder.Actions().Single(a => a.Id == "rename").Disabled).IsTrue();
        await Assert.That(binder.Actions().Single(a => a.Id == "document").Disabled).IsTrue();

        await window.Workspace.TrashAsync(window.Node("Scene 1"));
        window.Desk.Select(window.Node("Scene 1"));
        await Assert.That(binder.Actions().Where(a => !a.Separator).Select(a => a.Id)).IsEquivalentTo(["restore", "manuscript", "purge"]);

        binder.CloseMenu();
        binder.OpenMenu(40 * BinderPanel.RowHeight, new Point(40, 900));
        await Assert.That(binder.MenuAt).IsNull();
    }

    [Test]
    public async Task A_menu_opened_near_an_edge_stays_in_the_window()
    {
        using var window = new Window();
        var items = new BinderPanel(window.Desk).Actions();
        var size = new LayoutSize(1200, 800);
        await Assert.That(Kit.Within(new Point(100, 90), items, size)).IsEqualTo(new Point(100, 90));
        var corner = Kit.Within(new Point(1190, 790), items, size);
        await Assert.That(corner.X).IsLessThanOrEqualTo(1200 - Look.Size(280));
        await Assert.That(corner.Y).IsLessThanOrEqualTo(800 - (items.Count(i => !i.Separator) * Look.Size(34)));
        await Assert.That(Kit.Within(new Point(50, 50), items, new LayoutSize(200, 100))).IsEqualTo(new Point(0, 0));
    }

    [Test]
    public async Task A_new_document_is_named_at_once()
    {
        using var window = new Window();
        var binder = new BinderPanel(window.Desk);
        binder.AddAndName(NodeKinds.Document);
        await Assert.That(binder.Renaming).IsTrue();
        binder.Title = "Arrival";
        binder.FinishRename(keep: true);
        await Assert.That(window.Workspace.Nodes.Any(n => n.Title == "Arrival")).IsTrue();
    }

    [Test]
    public async Task Formatting_commands_have_shortcuts_and_are_found_by_name()
    {
        using var window = new Window();
        var navigator = new Navigator(window.Desk, window.Workspace.PreferencesDirectory);
        await Assert.That(navigator.Keys.Match(Key.B, true, false, false)).IsEqualTo("bold");
        await Assert.That(navigator.Keys.Match(Key.Number2, true, false, false)).IsEqualTo("heading2");
        await Assert.That(navigator.Keys["heading2"].ToString()).IsEqualTo("Ctrl+2");
        await Assert.That(Chord.Parse("Ctrl+2")).IsEqualTo(navigator.Keys["heading2"]);
        window.Type("word");
        navigator.Run("commandSearch");
        navigator.Query = "bold";
        navigator.Entries().Single().Run();
        await Assert.That(Text(window)).IsEqualTo("**word**");
    }
}
