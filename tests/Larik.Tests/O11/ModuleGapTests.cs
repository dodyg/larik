using System.Text;
using Larik.Contracts;
using Larik.Core;
using Larik.Desktop;
using Larik.Plugin.Abstractions;
using Larik.Plugin.Hosting;
using Larik.Publishing;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.O11;

/// <summary>What a module is given only when it says so, and what it cannot leave half done or stuck.</summary>
public sealed class ModuleGapTests
{
    private const string Id = "dev.larik.tests.gaps";
    private const string Private = "---\nnotes: PRIVATE header\n---\nPublic words.\n";

    private sealed class Sample(
        Action<IPluginContext> register, bool source = false, ModuleScope scope = ModuleScope.Project) : ILarikPlugin
    {
        public PluginDescriptor Descriptor { get; } =
            new(Id, new Version(1, 0), 1, 1) { ReadsSource = source, Scope = scope };

        public ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation)
        {
            register(context);
            return ValueTask.CompletedTask;
        }

        public ValueTask DeactivateAsync() => ValueTask.CompletedTask;
    }

    private static readonly ToolContribution Tool = new("t", "Tool", "M1 1", (_, _, _) => new(0, 0, "", 0, 0));

    private static readonly ProposerContribution Proposer = new("p", "Propose", _ => new("", []));

    [Test]
    public async Task A_view_is_given_the_text_without_its_private_lines()
    {
        using var window = new Window();
        window.Type(Private);
        var scene = window.Desk.Document!.Value;
        var seen = new List<string>();
        await window.Workspace.Modules.ActivateAsync(new Sample(c => c.AddView(new("v", "View", text =>
        {
            lock (seen)
            {
                seen.Add(text);
            }

            return "shown";
        }))));

        await Eventually.TrueAsync(() => window.Workspace.ViewOf(scene, "v") == "shown");
        window.Type(":::secret\nPRIVATE too\n:::\n");
        // What is private cannot be told here, so the module is not asked.
        await Eventually.TrueAsync(() => window.Workspace.ViewOf(scene, "v")?.Contains("line 5.", StringComparison.Ordinal) == true);

        await Assert.That(seen).IsEquivalentTo(new[] { "Public words.\n" });
    }

    [Test]
    public async Task Private_text_has_to_be_declared_and_does_not_go_with_exporting_or_every_project()
    {
        using var window = new Window();
        var modules = window.Workspace.Modules;

        await Assert.That(await modules.ActivateAsync(new Sample(c => c.AddTool(Tool)))).IsFalse();
        await Assert.That(await modules.ActivateAsync(new Sample(c => c.AddProposer(Proposer)))).IsFalse();
        await Assert.That(modules.Failures.Single().Detail).Contains("private");
        await Assert.That(await modules.ActivateAsync(new Sample(
            c =>
            {
                c.AddTool(Tool);
                c.AddExporter(new("e", "Export", _ => []));
            },
            source: true))).IsFalse();
        await Assert.That(await modules.ActivateAsync(new Sample(c => c.AddTool(Tool), source: true, ModuleScope.Device))).IsFalse();

        await Assert.That(await modules.ActivateAsync(new Sample(
            c =>
            {
                c.AddTool(Tool);
                c.AddProposer(Proposer);
            },
            source: true))).IsTrue();
    }

    [Test]
    public async Task An_import_is_one_step_that_undo_takes_back()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(TextExchangeModule.Id);
        var (nodes, steps) = (window.Workspace.Nodes.Count, window.Workspace.Undoable.Count);
        var staged = await window.Workspace.StageImportAsync(
            TextExchangeModule.Id, Encoding.UTF8.GetBytes("# One\n---\nstatus: draft\n---\na\n# Two\n# Three\nc\n"));

        await Assert.That(await window.Workspace.ApplyImportAsync(staged)).IsEqualTo(Rejection.None);

        await Assert.That(window.Workspace.Nodes.Count).IsEqualTo(nodes + 3);
        await Assert.That(window.Workspace.Current(window.Node("One"))).IsEqualTo("---\nstatus: draft\n---\na");
        await Assert.That(window.Workspace.Undoable.Count).IsEqualTo(steps + 1);
        await Assert.That(window.Workspace.Undoable[0].Name).IsEqualTo("Import 3 documents");
        await Assert.That(await window.Workspace.UndoAsync(window.Workspace.Undoable[0].ActionId)).IsEqualTo(Rejection.None);
        await Assert.That(window.Workspace.Nodes.Count(n => n.ParentId != window.Workspace.TrashId)).IsEqualTo(nodes);
    }

    [Test]
    public async Task An_import_that_cannot_be_saved_leaves_nothing_behind()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(TextExchangeModule.Id);
        var nodes = window.Workspace.Nodes.Count;
        var staged = await window.Workspace.StageImportAsync(TextExchangeModule.Id, Encoding.UTF8.GetBytes("# One\na\n# Two\nb\n"));

        window.DiskFull = true;
        await Assert.That(async () => await window.Workspace.ApplyImportAsync(staged)).Throws<IOException>();
        window.DiskFull = false;

        await Assert.That(window.Workspace.Nodes.Count).IsEqualTo(nodes);
        await window.ReopenAsync();
        await Assert.That(window.Workspace.Nodes.Count).IsEqualTo(nodes);
    }

    private sealed class NoStore : IExtensionStore
    {
        public ExtensionValue? ReadExtension(string moduleId, string scope, Guid ownerId, string key) => null;

        public void WriteExtension(string moduleId, ExtensionValue value)
        {
        }
    }

    [Test]
    public async Task A_listener_that_does_not_come_back_turns_its_module_off()
    {
        using var release = new ManualResetEventSlim();
        await using var host = new PluginHost(new NoStore(), safeMode: false, workLimit: TimeSpan.FromMilliseconds(200));
        await host.ActivateAsync(new Sample(c => c.Subscribe(_ => release.Wait())));

        host.Publish(new(PluginEvents.DocumentSaved, Guid.NewGuid()));

        await Eventually.TrueAsync(() => host.Active.Count == 0);
        release.Set();
        await Assert.That(host.Failures.Single().Category).IsEqualTo("time-limit");
    }

    [Test]
    public async Task Files_have_a_longer_limit_than_what_is_shown()
    {
        await using var host = new PluginHost(
            new NoStore(), safeMode: false, workLimit: TimeSpan.FromMilliseconds(200), fileLimit: TimeSpan.FromSeconds(30));
        var exporter = new ExporterContribution("e", "Export", _ => []);
        await host.ActivateAsync(new Sample(c => c.AddExporter(exporter)));

        var made = await host.RunAsync(
            exporter,
            () =>
            {
                Thread.Sleep(1000);
                return "made";
            },
            "failed", file: true);

        await Assert.That(made).IsEqualTo("made");
        await Assert.That(host.Active.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Two_windows_that_change_module_settings_at_once_lose_nothing()
    {
        var file = Path.Combine(Path.GetTempPath(), "larik-tests", Guid.NewGuid().ToString("N"), "modules.json");

        await Task.WhenAll(Enumerable.Range(0, 4).Select(window => Task.Run(() =>
        {
            var settings = new ModuleSettings(file);
            for (var i = 0; i < 15; i++)
            {
                settings.Write($"dev.larik.w{window}", $"k{i}", "true");
            }
        })));

        var after = new ModuleSettings(file);
        var kept = Enumerable.Range(0, 4).Sum(window => Enumerable.Range(0, 15).Count(i => after.Read($"dev.larik.w{window}", $"k{i}") == "true"));
        await Assert.That(kept).IsEqualTo(60);
        await Assert.That(Directory.GetFiles(Path.GetDirectoryName(file)!).Length).IsEqualTo(1);
    }

    [Test]
    public async Task Word_does_not_turn_diagrams_into_code_without_asking()
    {
        using var window = new Window();
        window.Type("Before.\n\n```mermaid\nflowchart TD\n  A --> B\n```\n");
        var path = Path.Combine(window.Root, "book.docx");

        var refused = await window.Workspace.ExportWordAsync(path, new HashSet<Guid>(), false);
        await Assert.That(refused.Outcome).IsEqualTo(ExportOutcome.Failed);
        await Assert.That(refused.Reason!).Contains("Mermaid diagrams").And.Contains("line 3");
        await Assert.That(File.Exists(path)).IsFalse();

        await new PreviewView(window.Desk).ExportWordAsync();
        await Assert.That(window.Desk.Question?.Confirm).IsEqualTo("Export as code");
        window.Choices.Answers.Enqueue(path);
        await window.Desk.AnswerAsync(true);
        await Assert.That(File.Exists(path)).IsTrue();
    }
}
