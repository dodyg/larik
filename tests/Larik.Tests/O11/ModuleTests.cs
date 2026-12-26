using System.Text;
using Goo;
using Larik.Contracts;
using Larik.Desktop;
using Larik.Plugin.Abstractions;
using Larik.Tests.P05;

namespace Larik.Tests.O11;

public sealed class ModuleTests
{
    private sealed class Writing : IDisposable
    {
        public readonly string Root = ProjectFixture.NewRoot();
        public readonly WorkspaceServices Services;
        public Workspace Workspace;
        public readonly Guid Scene;

        public Writing()
        {
            Services = new(new O06.OutlineTests.Immediate(), TimeProvider.System, Path.Combine(Root, "device"), Guid.NewGuid());
            Workspace = Workspace.Create(Path.Combine(Root, "p.larik"), ProjectTemplate.Novel, "Name", Services);
            Scene = Workspace.Nodes.Single(n => n.Title == "Scene 1").NodeId;
        }

        public void Reopen()
        {
            Workspace.Dispose();
            Workspace = Workspace.Open(Path.Combine(Root, "p.larik"), Services);
        }

        public void Type(Guid document, string text) =>
            Workspace.Show(0, document).Controller.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = text });

        public void Dispose()
        {
            Workspace.Dispose();
            ProjectFixture.Delete(Root);
        }
    }

    private sealed class Watching(Action<string> saw) : ILarikPlugin
    {
        public PluginDescriptor Descriptor { get; } = new("dev.larik.tests.watching", new Version(1, 0), 1, 1);

        public ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation)
        {
            context.AddExporter(new(Descriptor.Id, "Watch", markdown =>
            {
                saw(markdown);
                return [];
            }));
            return ValueTask.CompletedTask;
        }

        public ValueTask DeactivateAsync() => ValueTask.CompletedTask;
    }

    [Test]
    public async Task Reading_time_follows_the_current_scene_and_goes_when_disabled()
    {
        using var writing = new Writing();
        var second = writing.Workspace.CreateDocument("Second");
        writing.Type(writing.Scene, string.Join(' ', Enumerable.Repeat("word", 500)));
        writing.Type(second, "short");

        await Assert.That(writing.Workspace.ModuleStatus(writing.Scene)).IsEmpty();
        await Assert.That(await writing.Workspace.Modules.ActivateAsync(new ReadingTimeModule())).IsTrue();
        await Eventually.IsAsync(() => writing.Workspace.ModuleStatus(writing.Scene).SingleOrDefault(), "3 min");
        await Eventually.IsAsync(() => writing.Workspace.ModuleStatus(second).SingleOrDefault(), "1 min");
        await writing.Workspace.Modules.DisableAsync(ReadingTimeModule.Id);

        await Assert.That(writing.Workspace.ModuleStatus(writing.Scene)).IsEmpty();
        await Assert.That(writing.Workspace.Outline().Manuscript.Body).IsEqualTo(501);
    }

    [Test]
    public async Task A_disabled_view_leaves_editable_Markdown_and_module_data_stays()
    {
        using var writing = new Writing();
        const string source = "- [ ] Buy rope\n- [x] Check tides\n\n:::unknown {keep=me}\ninside\n:::\n";
        const string plain = "- [ ] Buy rope\n- [x] Check tides\n\n";
        writing.Type(writing.Scene, plain);
        var modules = writing.Workspace.Modules;
        await modules.ActivateAsync(new ChecklistViewModule());
        await Eventually.TrueAsync(() => writing.Workspace.ViewOf(writing.Scene, ChecklistViewModule.Id)?.Contains("\u2610 Buy rope") == true);
        writing.Type(writing.Scene, source[plain.Length..]);
        await Eventually.TrueAsync(() => writing.Workspace.ViewOf(writing.Scene, ChecklistViewModule.Id)?.Contains("line 4") == true);
        await Assert.That(writing.Workspace.Current(writing.Scene)).IsEqualTo(source);

        await modules.DisableAsync(ChecklistViewModule.Id);
        await Assert.That(writing.Workspace.ViewOf(writing.Scene, ChecklistViewModule.Id)).IsEqualTo(source);
        writing.Type(writing.Scene, "Added.\n");
        var edited = writing.Workspace.Current(writing.Scene);
        await writing.Workspace.FlushAsync();
        writing.Reopen();

        await Assert.That(writing.Workspace.Current(writing.Scene)).IsEqualTo(edited);
        await Assert.That(edited).Contains(":::unknown {keep=me}");
    }

    [Test]
    public async Task An_exporter_gets_only_what_may_be_published()
    {
        using var writing = new Writing();
        var excluded = writing.Workspace.CreateDocument("Cut");
        writing.Type(excluded, "EXCLUDED chapter");
        writing.Type(writing.Scene, "---\nnotes: PRIVATE header\n---\n:::metadata {scope=next}\nsource: PRIVATE paragraph\n:::\nPublic words.\n");
        await Assert.That(writing.Workspace.SetDetails(excluded, new NodeDetails("PRIVATE synopsis", "", 0, true)))
            .IsEqualTo(Rejection.None);
        var seen = new List<string>();
        await writing.Workspace.Modules.ActivateAsync(new Watching(seen.Add));

        var (output, problem) = await writing.Workspace.ExportWithAsync("dev.larik.tests.watching", new HashSet<Guid>());

        await Assert.That(problem).IsNull();
        await Assert.That(output).IsNotNull();
        await Assert.That(seen.Single()).Contains("Public words.")
            .And.DoesNotContain("PRIVATE").And.DoesNotContain("EXCLUDED").And.DoesNotContain("asset://");
    }

    [Test]
    [Arguments("Text.\n\n![map](asset://11111111111111111111111111111111)\n")]
    [Arguments("Text.\n\n:::secret\nPRIVATE\n:::\n")]
    [Arguments("See [the note][n].\n\n[n]: larik://document/11111111-1111-1111-1111-111111111111\n")]
    public async Task Syntax_without_support_stops_before_the_exporter(string source)
    {
        using var writing = new Writing();
        writing.Type(writing.Scene, source);
        var seen = new List<string>();
        await writing.Workspace.Modules.ActivateAsync(new Watching(seen.Add));

        var (output, problem) = await writing.Workspace.ExportWithAsync("dev.larik.tests.watching", new HashSet<Guid>());

        await Assert.That(output).IsNull();
        await Assert.That(problem).IsNotNull();
        await Assert.That(seen).IsEmpty();
    }

    [Test]
    public async Task A_cancelled_import_changes_nothing_and_an_accepted_one_adds_documents()
    {
        using var writing = new Writing();
        await writing.Workspace.Modules.ActivateAsync(new TextExchangeModule());
        var file = Encoding.UTF8.GetBytes("# One\nfirst body\n# Two\nsecond body\n");
        var before = writing.Workspace.Nodes.Count;

        var cancelled = await writing.Workspace.StageImportAsync(TextExchangeModule.Id, file);
        await Assert.That(cancelled.Documents.Select(d => d.Title)).IsEquivalentTo(new[] { "One", "Two" });
        await Assert.That(writing.Workspace.Nodes.Count).IsEqualTo(before);
        await Assert.That((await writing.Workspace.StageImportAsync(TextExchangeModule.Id, [0xFF, 0xFE, 0x00])).Problem).IsNotNull();

        var staged = await writing.Workspace.StageImportAsync(TextExchangeModule.Id, file);
        await Assert.That(await writing.Workspace.ApplyImportAsync(staged)).IsEqualTo(Rejection.None);
        await Assert.That(writing.Workspace.Nodes.Count).IsEqualTo(before + 2);
        var one = writing.Workspace.Nodes.Single(n => n.Title == "One").NodeId;
        await Assert.That(writing.Workspace.Current(one)).IsEqualTo("first body");

        await writing.Workspace.Modules.DisableAsync(TextExchangeModule.Id);
        await Assert.That(await writing.Workspace.ApplyImportAsync(staged)).IsEqualTo(Rejection.NotConfirmed);
        await Assert.That(writing.Workspace.Nodes.Count).IsEqualTo(before + 2);
    }
}
