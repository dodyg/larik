using Goo;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>What the GitHub Markdown module adds, and that nothing of it is there while it is off.</summary>
[NotInParallel]
public sealed class GitHubMarkdownTests
{
    private sealed class Host : HeadlessScreen
    {
        public Host(Window window) : base(new WorkspaceWindow(window.Launcher))
        {
            window.Launcher.Window = Window;
        }

        public void Press(string name)
        {
            var node = All.First(n => n.Name == name);
            Press(node);
        }
    }

    private const string Text = "> [!WARNING]\n> Mind the *gap*.\n\n> [!NOTHING]\n> Plain.\n\n| a | b | c |\n|:--|:-:|--:|\n| 1 | 2 | 3 |\n";

    private static async Task<List<ReaderLine>> Lines(Window window)
    {
        var id = window.Workspace.CreateDocument("Flavor");
        window.Workspace.Replace(id, Text);
        await window.Workspace.FlushAsync();
        return ReaderView.Build(window.Workspace, new HashSet<Guid>()).Where(l => l.NodeId == id && !l.Boundary).ToList();
    }

    [Test]
    public async Task Alerts_and_column_alignment_are_read_only_while_the_module_is_on()
    {
        using var window = new Window();
        var off = await Lines(window);
        await Assert.That(off[0].Text).IsEqualTo("[!WARNING] Mind the gap.");
        await Assert.That(off.All(l => l.Alert is null && l.Align is null)).IsTrue();

        await Assert.That(await window.Workspace.EnableModuleAsync(GitHubMarkdownModule.Id)).IsTrue();
        var on = await Lines(window);

        await Assert.That(on.Select(l => (l.Text, l.Alert))).IsEquivalentTo(
            new (string, string?)[]
            {
                ("Warning", "WARNING"), ("Mind the gap.", "WARNING"), ("[!NOTHING] Plain.", null), ("a\tb\tc", null), ("1\t2\t3", null),
            },
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(string.Join(',', on[^1].Align!)).IsEqualTo("Left,Center,Right");
    }

    [Test]
    [Arguments("Strikethrough", "a ⟦word⟧", "a ~~⟦word⟧~~")]
    [Arguments("Task list", "one⟦⟧", "- [ ] one⟦⟧")]
    [Arguments("Task list", "- [x] one⟦⟧", "one⟦⟧")]
    [Arguments("Task list", "⟦- one\n\ntwo⟧", "⟦- [ ] one\n\n- [ ] two⟧")]
    [Arguments("Note", "one⟦⟧", "> [!NOTE]\n> one⟦⟧")]
    [Arguments("Tip", "one⟦⟧", "> [!TIP]\n> one⟦⟧")]
    [Arguments("Important", "one⟦⟧", "> [!IMPORTANT]\n> one⟦⟧")]
    [Arguments("Warning", "one⟦⟧", "> [!WARNING]\n> one⟦⟧")]
    [Arguments("Caution", "one⟦⟧", "> [!CAUTION]\n> one⟦⟧")]
    // The same type takes the alert away, and another type changes it.
    [Arguments("Tip", "> [!TIP]\n> one⟦⟧\n> two\nafter", "one⟦⟧\ntwo\nafter")]
    [Arguments("Warning", "> [!NOTE]\n> one⟦⟧\nafter", "> [!WARNING]\n> one⟦⟧\nafter")]
    [Arguments("Tip", "> [!IMPORTANT]\n> ⟦one⟧", "> [!TIP]\n> ⟦one⟧")]
    [Arguments("Table", "⟦⟧", "| ⟦Column 1⟧ | Column 2 |\n| --- | --- |\n|  |  |\n")]
    [Arguments("Table", "te⟦⟧xt\nmore", "text\n\n| ⟦Column 1⟧ | Column 2 |\n| --- | --- |\n|  |  |\n\nmore")]
    public async Task The_buttons_of_the_module_write_the_marks(string button, string before, string after)
    {
        using var window = new Window();
        await Assert.That(window.Workspace.Modules.Tools).IsEmpty();
        await window.Workspace.EnableModuleAsync(GitHubMarkdownModule.Id);
        var tool = window.Workspace.Modules.Tools.Single(t => t.Title == button);
        var start = before.IndexOf('⟦');
        var length = before.IndexOf('⟧') - start - 1;
        var text = before.Replace("⟦", "", StringComparison.Ordinal).Replace("⟧", "", StringComparison.Ordinal);

        var edit = tool.Apply(text, start, length);

        var made = string.Concat(text.AsSpan(0, edit.Start), edit.Inserted, text.AsSpan(edit.Start + edit.Length));
        await Assert.That(made.Insert(edit.SelectionStart + edit.SelectionLength, "⟧").Insert(edit.SelectionStart, "⟦")).IsEqualTo(after);
    }

    [Test]
    public async Task The_five_alerts_are_chosen_from_one_button_above_the_text()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(GitHubMarkdownModule.Id);
        await Assert.That(string.Join(',', window.Workspace.Modules.Tools.Where(t => t.Menu == "Alert").Select(t => t.Title)))
            .IsEqualTo("Note,Tip,Important,Warning,Caution");
        var id = window.Workspace.CreateDocument("Alerts");
        window.Workspace.Replace(id, "one\n");
        await window.Workspace.FlushAsync();
        window.Desk.Select(id);
        using var host = new Host(window);

        host.Press("Alert");
        host.Press("Caution");

        // The module answers from another thread and its change is made with the next frame, so the window has to go on.
        await O11.Eventually.TrueAsync(() =>
        {
            host.Frame();
            return window.Workspace.Current(id).StartsWith("> [!CAUTION]\n> ", StringComparison.Ordinal);
        });
    }

    [Test]
    public async Task A_button_changes_the_open_document_as_one_edit()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(GitHubMarkdownModule.Id);
        var id = window.Workspace.CreateDocument("Tasks");
        window.Workspace.Replace(id, "one\n");
        await window.Workspace.FlushAsync();
        window.Desk.Select(id);
        window.Desk.Left!.Controller.Selection = new(new(0), new(0));

        await window.Desk.UseAsync(window.Workspace.Modules.Tools.Single(t => t.Title == "Task list"));

        await Assert.That(window.Workspace.Current(id)).IsEqualTo("- [ ] one\n");
    }
}
