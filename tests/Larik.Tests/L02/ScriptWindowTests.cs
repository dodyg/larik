using System.Runtime.Versioning;
using Larik.Desktop;
using Larik.Scripting;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.L02;

[SupportedOSPlatform("windows")]
public sealed class ScriptWindowTests
{
    private const string Upper = """
        // @name Upper
        // @access selection, edits
        // @command upper "Upper case" upper
        // @command fail "Fail" fail
        // @command loop "Loop" loop
        function upper() { editor.replaceSelection(editor.selection().toUpperCase()); ui.table(["a"], [["b"]]); }
        function fail() {
          missing.call();
        }
        function loop() { while (true) {} }
        """;

    private static async Task<(ScriptsView View, string Path)> Open(Window window, string code)
    {
        await window.Workspace.EnableModuleAsync(ScriptsModule.Id);
        window.Type("one two");
        window.Desk.Left!.Controller.Selection = new(new Goo.TextPosition(0), new Goo.TextPosition(3));
        var path = Path.Combine(window.Root, "tool.js");
        File.WriteAllText(path, code);
        var view = new ScriptsView(window.Desk);
        window.Choices.Answers.Enqueue(path);
        await view.PickAsync();
        return (view, path);
    }

    private static string Now(Window window) => window.Workspace.Current(window.Desk.Document!.Value);

    [Test]
    public async Task SCR_02_a_script_runs_only_when_allowed_and_a_change_of_it_asks_again()
    {
        using var window = new Window();
        var (view, path) = await Open(window, Upper);
        var shelf = window.Workspace.Scripting;
        await view.RunAsync("upper");
        await Assert.That(shelf.Open.Console.Single().Text).Contains("not enabled");

        view.Set(ScriptAccess.Selection, true);
        view.Allow();
        await view.RunAsync("upper");
        await Assert.That(shelf.Open.Proposal).IsNull();
        view.Set(ScriptAccess.Edits, true);
        await view.RunAsync("upper");
        await Assert.That((shelf.Open.Proposal!.Preview.Single().After, shelf.Open.Tables.Count, Now(window))).IsEqualTo(("ONE two", 1, "one two"));
        view.View();
        await view.ApplyAsync();
        await Assert.That(Now(window)).IsEqualTo("ONE two");
        await new CommandBar(window.Desk, window.Launcher).UndoAsync();
        await Assert.That(Now(window)).IsEqualTo("one two");

        await window.ReopenAsync();
        view = new ScriptsView(window.Desk);
        view.Open(window.Workspace.Scripting.Paths.Single());
        await Assert.That(window.Workspace.Scripting.Enabled(window.Workspace.Scripting.Open.Package!)).IsTrue();
        await Assert.That(window.Desk.Actions.Entries().Select(e => e.Label)).Contains("Upper case");

        view.Pane!.Buffer.Patch(0, 0, "// changed\n");
        await view.RunAsync("upper");
        await Assert.That(window.Desk.Message).IsEqualTo("Save the script first.");
        view.Save();
        await Assert.That(File.ReadAllText(path)).StartsWith("// changed");
        await Assert.That(window.Workspace.Scripting.Enabled(window.Workspace.Scripting.Open.Package!)).IsFalse();
        view.View();
    }

    [Test]
    public async Task SCR_05_an_error_leads_to_its_line_and_a_loop_is_stopped()
    {
        using var window = new Window();
        var (view, _) = await Open(window, Upper);
        view.Allow();
        await view.RunAsync("fail");
        var line = window.Workspace.Scripting.Open.Console.Single(l => l.Error).Line!.Value;
        view.GoTo(line);
        await Assert.That(view.Pane!.Buffer.Text[view.Pane.Range.Start..].TrimStart()).StartsWith("missing.call()");

        var running = view.RunAsync("loop");
        await Assert.That(window.Workspace.Scripting.Open.Running).IsTrue();
        view.Stop();
        await running;
        await Assert.That(window.Workspace.Scripting.Open.History[^1].Outcome).IsEqualTo("stopped");
        await Assert.That(Now(window)).IsEqualTo("one two");
    }

    [Test]
    public async Task SCR_03_a_save_handler_reports_and_a_rewrite_changes_only_the_exported_copy()
    {
        using var window = new Window();
        var (view, _) = await Open(window, """
            // @access document, events, publishing
            // @on documentSaved saved
            // @transform shout
            function saved(id) { diagnostics.report("saw " + documents.current().text.length, id); }
            function shout(text) { return text.toUpperCase(); }
            """);
        foreach (var access in (ScriptAccess[])[ScriptAccess.Document, ScriptAccess.Events, ScriptAccess.Publishing])
        {
            view.Set(access, true);
        }

        view.Allow();
        window.Workspace.Replace(window.Desk.Document!.Value, "abcde");
        window.Desk.Refresh();
        await O11.Eventually.TrueAsync(() => window.Workspace.Scripting.Open.Console.Any(l => l.Text == "saw 5"));

        var output = Path.Combine(window.Root, "out.md");
        window.Choices.Answers.Enqueue(output);
        await view.ExportAsync(window.Workspace.Scripting.Open.Package!);
        await Assert.That(File.ReadAllText(output)).Contains("ABCDE");
        await Assert.That(Now(window)).IsEqualTo("abcde");
        view.View();
    }

    [Test]
    public async Task SCR_07_completion_writes_the_name_at_the_caret()
    {
        using var window = new Window();
        var (view, _) = await Open(window, "x = manu");
        view.Pane!.Controller.Selection = new(new Goo.TextPosition(8), new Goo.TextPosition(8));
        view.Complete(view.Completions.Single(e => e.Name == "manuscript.list"));
        await Assert.That(view.Pane.Buffer.Text).IsEqualTo("x = manuscript.list");
        window.Desk.Folds.Set("What scripts can call", true);
        view.View();
    }

    [Test]
    public async Task SCR_06_a_live_table_follows_the_project_and_says_what_is_wrong()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(TablesModule.Id);
        window.Type("~~~query\nFROM manuscript\nSELECT title\n~~~\n\n~~~query\nDELETE FROM manuscript\n~~~");
        await window.Workspace.FlushAsync();
        var view = new TablesView(window.Desk);
        _ = view.Items().ToList();
        await O11.Eventually.TrueAsync(() => view.Current is { Count: 2 });
        await Assert.That(view.Current![1].Table.Error).IsNotNull();
        var before = view.Current[0].Table.Rows.Count;

        window.Workspace.CreateDocument("Another");
        _ = view.Items().ToList();
        await O11.Eventually.TrueAsync(() => view.Current is [{ Table.Rows: var rows }, _] && rows.Count == before + 1);
        await Assert.That(view.Items().Count()).IsEqualTo(4);
    }
}
