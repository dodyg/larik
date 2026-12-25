using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using Larik.Contracts;
using Larik.Core;
using Larik.Scripting;
using Larik.Scripting.Hosting;
using Larik.Tests.O01;

namespace Larik.Tests.L01;

[SupportedOSPlatform("windows")]
internal sealed class Scripts : IDisposable
{
    public static readonly string Worker = Path.Combine(AppContext.BaseDirectory, "Larik.Scripting.Worker.exe");

    private readonly string folder = Directory.CreateTempSubdirectory("larik-l01-").FullName;

    public Binder Binder { get; } = new();

    public Grants Grants { get; } = new();

    public Guid Scene { get; }

    public Guid Other { get; }

    public const string Text = "First paragraph, one two two.\n\nSecond paragraph is secret.";

    public Scripts()
    {
        Scene = Binder.Add(Binder.Manuscript, "Scene");
        Other = Binder.Add(Binder.Manuscript, "Other");
        Binder.Write(Scene, Text);
        Binder.Write(Other, "Elsewhere secret words.");
    }

    public ScriptHost Host(bool safeMode = false, ScriptLimits? limits = null) => new(
        Binder.Session, Grants, new(Binder.Actor, Guid.NewGuid()), Worker, safeMode: safeMode, limits: limits);

    public ScriptPackage Load(string code, string name = "tool")
    {
        var path = Path.Combine(folder, name + ".js");
        File.WriteAllText(path, code);
        var loaded = ScriptPackages.LoadFile(path);
        return loaded.Package ?? throw new InvalidOperationException(loaded.Error);
    }

    public ScriptPackage Enable(string code, string name = "tool")
    {
        var package = Load(code, name);
        Grants.Grant(package, Binder.Project.ProjectId, package.Manifest.Access);
        return package;
    }

    public ScriptContext Selecting(string passage) => new(Scene, Text.IndexOf(passage, StringComparison.Ordinal), passage.Length);

    public void Dispose()
    {
        Binder.Dispose();
        Directory.Delete(folder, recursive: true);
    }
}

[SupportedOSPlatform("windows")]
public sealed class ScriptTests
{
    private const string Frequency = """
        // @name Word frequency
        // @version 1.0.0
        // @access selection
        // @command count "Count words" count
        function count() {
          const seen = {};
          for (const word of editor.selection().toLowerCase().match(/[a-z]+/g)) { seen[word] = (seen[word] || 0) + 1; }
          ui.table(["word", "count"], Object.entries(seen).filter(([, n]) => n > 1));
        }
        """;

    [Test]
    public async Task SCR_01_a_script_shows_what_it_asks_for_and_runs_only_once_enabled()
    {
        using var scripts = new Scripts();
        var package = scripts.Load(Frequency);
        await Assert.That((package.Manifest.Name, package.Manifest.Version, package.Manifest.Access))
            .IsEqualTo(("Word frequency", "1.0.0", ScriptAccess.Selection));
        await Assert.That(package.Manifest.Commands.Single().Title).IsEqualTo("Count words");

        // Loaded and in an open project, but not enabled: nothing runs.
        var host = scripts.Host();
        var refused = await host.RunAsync(package, "count", scripts.Selecting("one two two"));
        await Assert.That(refused.Completed).IsFalse();

        scripts.Grants.Grant(package, scripts.Binder.Project.ProjectId, package.Manifest.Access);
        var run = await host.RunAsync(package, "count", scripts.Selecting("one two two"));
        await Assert.That(run.Error).IsNull();
        await Assert.That(string.Join(',', run.Tables.Single().Rows.Single())).IsEqualTo("two,2");

        await Assert.That(scripts.Grants.Enabled(package, Guid.NewGuid())).IsFalse();
        var incompatible = Path.Combine(Path.GetTempPath(), $"larik-l01-{Guid.NewGuid():N}.js");
        File.WriteAllText(incompatible, "// @api 99\nfunction f() {}");
        await Assert.That(ScriptPackages.LoadFile(incompatible).Package).IsNull();
        File.Delete(incompatible);
    }

    [Test]
    public async Task SCR_01_a_package_cannot_point_outside_itself()
    {
        var folder = Directory.CreateTempSubdirectory("larik-l01-package-").FullName;
        try
        {
            var manifest = """
                {"id":"dev.example.tool","name":"Tool","version":"1.0","api":1,"access":"selection","commands":[],"events":[],"entry":"ENTRY"}
                """;
            Directory.CreateDirectory(Path.Combine(folder, "pack"));
            File.WriteAllText(Path.Combine(folder, "outside.js"), "function f() {}");
            File.WriteAllText(Path.Combine(folder, "pack", "main.js"), "function f() {}");
            File.WriteAllText(Path.Combine(folder, "pack", "manifest.json"), manifest.Replace("ENTRY", "../outside.js"));
            await Assert.That(ScriptPackages.LoadPackage(Path.Combine(folder, "pack")).Package).IsNull();
            File.WriteAllText(Path.Combine(folder, "pack", "manifest.json"), manifest.Replace("ENTRY", "main.js"));
            await Assert.That(ScriptPackages.LoadPackage(Path.Combine(folder, "pack")).Error).IsNull();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private const string Prying = """
        // @access selection, events
        // @command pry "Pry" pry
        function pry() {
          const attempts = [
            () => documents.current(), () => manuscript.list(), () => manuscript.search("secret"),
            () => documents.history(args), () => assets.list(), () => editor.replaceSelection("x"),
            () => System.IO.File, () => require("fs"), () => fetch("http://example.invalid")];
          let denied = 0;
          for (const attempt of attempts) { try { attempt(); } catch (e) { denied++; } }
          ui.notify(denied + " of " + attempts.length);
          ui.notify(editor.selection());
        }
        """;

    [Test]
    public async Task SCR_02_a_selection_grant_reaches_nothing_else()
    {
        using var scripts = new Scripts();
        var run = await scripts.Host().RunAsync(scripts.Enable(Prying), "pry", scripts.Selecting("one two"));

        await Assert.That(run.Error).IsNull();
        await Assert.That(run.Output).IsEquivalentTo(new[] { "9 of 9", "one two" });
        await Assert.That(run.Proposal).IsNull();
    }

    private const string Editing = """
        // @access manuscript, edits
        // @command rename "Rename chapters" rename
        // @command loop "Loop" loop
        // @command fail "Fail" fail
        function rename() { for (const d of manuscript.list()) { documents.rename(d.id, "Chapter " + d.title); } }
        function loop() { rename(); while (true) {} }
        function fail() {
          rename();
          throw new Error("broke");
        }
        """;

    [Test]
    public async Task SCR_02_revoking_during_a_run_discards_its_changes_and_safe_mode_runs_nothing()
    {
        using var scripts = new Scripts();
        var package = scripts.Enable(Editing);
        var run = scripts.Host(limits: new(TimeSpan.FromSeconds(30), Statements: int.MaxValue))
            .RunAsync(package, "loop", new(scripts.Scene));
        await Task.Delay(1500);
        scripts.Grants.Revoke(package, scripts.Binder.Project.ProjectId, ScriptAccess.Edits);
        var result = await run;

        await Assert.That(result.Completed).IsFalse();
        await Assert.That(result.Proposal).IsNull();
        await Assert.That(result.Error!).Contains("revoked");
        await Assert.That(scripts.Binder.Children(scripts.Binder.Manuscript)).IsEqualTo("Scene,Other");
        var safe = await scripts.Host(safeMode: true).RunAsync(package, "rename", new(scripts.Scene));
        await Assert.That(safe.Error!).Contains("safe mode");
    }

    [Test]
    public async Task SCR_03_a_save_handler_does_not_hold_up_the_save_and_a_transform_sees_only_the_copy()
    {
        using var scripts = new Scripts();
        var checker = scripts.Enable("""
            // @access document, events, publishing
            // @on documentSaved saved
            // @transform shout
            function saved(id) {
              const d = documents.current();
              if (d.text.length > 10) { diagnostics.report("Long scene", id); }
            }
            function shout(text) {
              let denied = "open";
              try { documents.current(); } catch (e) { denied = "denied"; }
              return text.toUpperCase() + denied;
            }
            """);
        var host = scripts.Host();
        List<RunResult> handled = [];
        host.EventHandled += (_, result) => handled.Add(result);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        host.Raise([checker], "documentSaved", scripts.Scene);
        await Assert.That(watch.ElapsedMilliseconds).IsLessThan(100);
        await host.Events;
        await Assert.That(handled.Single().Diagnostics.Single().DocumentId).IsEqualTo(scripts.Scene);

        await Assert.That(host.Transform(checker, "public text ")).IsEqualTo(("PUBLIC TEXT denied", null));
        var leaking = scripts.Enable("""
            // @access publishing
            // @transform add
            function add(text) { return text + "\n\n![x](secret.png)"; }
            """, "leak");
        await Assert.That(host.Transform(leaking, "text").Output).IsNull();
    }

    [Test]
    public async Task SCR_04_a_batch_is_previewed_applied_once_and_undone_as_one_step()
    {
        using var scripts = new Scripts();
        var host = scripts.Host();
        var package = scripts.Enable(Editing);
        var run = await host.RunAsync(package, "rename", new(scripts.Scene));
        await Assert.That(run.Proposal!.Preview.Select(p => p.After))
            .IsEquivalentTo(new[] { "Chapter Scene", "Chapter Other" });

        // Cancelling is not applying.
        await Assert.That(host.Apply(run.Proposal, confirmed: false)).IsEqualTo(Rejection.NotConfirmed);
        await Assert.That(scripts.Binder.Children(scripts.Binder.Manuscript)).IsEqualTo("Scene,Other");

        await Assert.That(host.Apply(run.Proposal, confirmed: true)).IsEqualTo(Rejection.None);
        await Assert.That(host.Apply(run.Proposal, confirmed: true)).IsEqualTo(Rejection.DuplicateOperation);
        await Assert.That(scripts.Binder.Children(scripts.Binder.Manuscript)).IsEqualTo("Chapter Scene,Chapter Other");
        await Assert.That(scripts.Binder.Undo(scripts.Binder.Last)).IsEqualTo(Rejection.None);
        await Assert.That(scripts.Binder.Children(scripts.Binder.Manuscript)).IsEqualTo("Scene,Other");

        var stale = (await host.RunAsync(package, "rename", new(scripts.Scene))).Proposal!;
        scripts.Binder.Write(scripts.Scene, "Changed meanwhile.");
        await Assert.That(host.Apply(stale, confirmed: true)).IsEqualTo(Rejection.StaleVersion);
        await Assert.That(scripts.Binder.Children(scripts.Binder.Manuscript)).IsEqualTo("Scene,Other");
    }

    [Test]
    public async Task SCR_05_a_runaway_run_is_killed_with_nothing_kept_and_an_error_names_its_line()
    {
        using var scripts = new Scripts();
        var host = scripts.Host(limits: new(TimeSpan.FromSeconds(3), Statements: int.MaxValue));
        var package = scripts.Enable(Editing);

        var running = host.RunAsync(package, "loop", new(scripts.Scene));
        await Assert.That(running.IsCompleted).IsFalse();
        var killed = await running.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(killed.Completed).IsFalse();
        await Assert.That(killed.Proposal).IsNull();

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var stopped = await scripts.Host(limits: new(TimeSpan.FromSeconds(60), Statements: int.MaxValue))
            .RunAsync(package, "loop", new(scripts.Scene), stop.Token);
        await Assert.That(stopped.Error!).Contains("stopped");

        var failed = await host.RunAsync(package, "fail", new(scripts.Scene));
        await Assert.That((failed.Error, failed.Line)).IsEqualTo(("broke", (int?)9));
        await Assert.That(failed.Proposal).IsNull();
        await Assert.That(host.History.Select(r => r.Outcome)).IsEquivalentTo(new[] { "failed", "failed" });
        await Assert.That(scripts.Binder.Children(scripts.Binder.Manuscript)).IsEqualTo("Scene,Other");
    }

    [Test]
    public async Task The_worker_cannot_read_write_connect_or_start_processes()
    {
        var file = Path.Combine(Path.GetTempPath(), $"larik-l01-{Guid.NewGuid():N}.txt");
        File.WriteAllText(file, "secret");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var worker = SandboxedProcess.Start(
                Scripts.Worker, ["--probe", file, ((IPEndPoint)listener.LocalEndpoint).Port.ToString()], 512L << 20);
            var report = (await worker.Output.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(30)))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries);
            await Assert.That(report).IsEquivalentTo(new[] { "read denied", "write denied", "network denied", "process denied" });
        }
        finally
        {
            File.Delete(file);
        }
    }
}
