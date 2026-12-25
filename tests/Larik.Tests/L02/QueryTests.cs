using System.Runtime.Versioning;
using Larik.Contracts;
using Larik.Core;
using Larik.Scripting;
using Larik.Scripting.Editor;
using Larik.Tests.L01;
using Larik.Tests.O01;

namespace Larik.Tests.L02;

[SupportedOSPlatform("windows")]
public sealed class QueryTests
{
    private const string Note = """
        Chapters still in draft.

        ~~~query
        FROM manuscript
        WHERE status = "Draft"
        ORDER BY wordCount ASC
        SELECT title, wordCount
        ~~~
        """;

    private static void Status(Binder binder, Guid id, string status) => binder.Session.Execute(new SetDetailsCommand(
        ContractVersion.Current, Guid.NewGuid(), binder.Project.ProjectId, binder.Actor, Guid.NewGuid(),
        DateTimeOffset.UnixEpoch, binder.Session.State.Version, id, new("", status, 0, false)));

    [Test]
    public async Task SCR_06_a_query_lists_drafts_by_length_follows_changes_and_writes_nothing()
    {
        using var binder = new Binder();
        var longer = binder.Add(binder.Manuscript, "Long");
        var shorter = binder.Add(binder.Manuscript, "Short");
        var discarded = binder.Add(binder.Manuscript, "Gone");
        var note = binder.Add(binder.Research, "Note");
        binder.Write(longer, "one two three four");
        binder.Write(shorter, "one two");
        binder.Write(note, Note);
        foreach (var id in (Guid[])[longer, shorter, discarded, note])
        {
            Status(binder, id, "Draft");
        }

        binder.Discard(discarded);
        var queries = new ResearchQueries(binder.Session);
        var table = (await queries.RunAsync(note))!.Single().Table;

        await Assert.That(table.Columns).IsEquivalentTo(new[] { "title", "wordCount" });
        await Assert.That(string.Join(';', table.Rows.Select(r => string.Join(',', r)))).IsEqualTo("Short,2;Long,4");
        Status(binder, shorter, "Done");
        await Assert.That((await queries.RunAsync(note))!.Single().Table.Rows.Count).IsEqualTo(1);
        await Assert.That(binder.Text(note)).IsEqualTo(Note);

        var older = queries.RunAsync(note);
        var newer = queries.RunAsync(note);
        await Assert.That(await newer).IsNotNull();
        // The older request is dropped unless it had already finished.
        var overtaken = await older;
        await Assert.That(overtaken is null || overtaken.Count == 1).IsTrue();
    }

    [Test]
    [Arguments("DELETE FROM manuscript", 1)]
    [Arguments("FROM manuscript\nSELECT title; DROP", 2)]
    [Arguments("FROM manuscript\nWHERE wordCount = \"x\"\nSELECT title", 2)]
    [Arguments("FROM research SELECT title", 1)]
    [Arguments("FROM manuscript\nSELECT markdown", 2)]
    public async Task SCR_06_writes_and_invalid_queries_are_refused_with_a_line(string text, int line)
    {
        var table = Queries.Run(text, []);
        await Assert.That(table.Error).IsNotNull();
        await Assert.That(table.Line).IsEqualTo(line);
    }

    [Test]
    public async Task SCR_07_the_workspace_completes_runs_points_to_the_error_and_shows_grants()
    {
        using var scripts = new Scripts();
        var path = Path.Combine(Path.GetTempPath(), $"larik-l02-{Guid.NewGuid():N}.js");
        const string code = """
            // @access selection, manuscript
            // @command go "Go" go
            function go() {
              ui.notify(editor.selection());
              missing.call();
            }
            """;
        File.WriteAllText(path, code);
        try
        {
            var host = scripts.Host();
            var workspace = new ScriptWorkspace(host, scripts.Grants, scripts.Binder.Project.ProjectId);
            workspace.Open(path);
            scripts.Grants.Grant(workspace.Package!, scripts.Binder.Project.ProjectId, ScriptAccess.Selection);

            await workspace.RunAsync("go", scripts.Selecting("one two two"));

            await Assert.That(workspace.Console[0].Text).IsEqualTo("one two two");
            var error = workspace.Console[1];
            await Assert.That(error.Error).IsTrue();
            await Assert.That(workspace.Code[workspace.Offset(error.Line!.Value)..].TrimStart()).StartsWith("missing.call()");
            await Assert.That(workspace.Permissions().Where(p => p.Requested).Select(p => (p.Access, p.Granted)))
                .IsEquivalentTo(new[] { (ScriptAccess.Selection, true), (ScriptAccess.Manuscript, false) });
            await Assert.That(workspace.History.Single().ToString()).DoesNotContain("one two");
            await Assert.That(ScriptWorkspace.Complete("x = manu", 8).Select(e => e.Name)).Contains("manuscript.list");
            await Assert.That(ScriptWorkspace.HighlightCode(code).Any(h => h.Kind == TokenKind.Api)).IsTrue();
            await Assert.That(ScriptCatalog.Declarations()).Contains("declare const editor");
        }
        finally
        {
            File.Delete(path);
        }
    }
}
