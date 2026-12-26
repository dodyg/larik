using System.Runtime.Versioning;
using Larik.AI;
using Larik.Desktop;
using Larik.Protocol;
using Larik.Scripting;
using Larik.Server;
using Larik.Sync;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.O11;

/// <summary>
/// The modules that register nothing are switches for code of the app, so the host cannot take anything
/// back when one is turned off. Each has to do that itself.
/// </summary>
[NotInParallel]
public sealed class ModuleOffTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private static async Task<bool> ShowsGroupAsync(Window window, string title)
    {
        // A desk of its own, because a desk remembers every group it has shown.
        await window.ReopenAsync();
        using var library = new LibraryView(window.Desk);
        library.ModuleSections();
        return window.Desk.Folds.Titles.Contains(title);
    }

    [Test]
    [Arguments("dev.larik.live-tables", "Live tables")]
    [Arguments("dev.larik.research-assistant", "Research assistant")]
    [Arguments("dev.larik.desks", "Assignment desks")]
    [Arguments("dev.larik.websites", "Websites")]
    [Arguments("dev.larik.websites", "Image libraries")]
    [Arguments("dev.larik.sync", "Synchronization")]
    public async Task A_panel_goes_with_its_module(string moduleId, string title)
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(moduleId);
        await Assert.That(await ShowsGroupAsync(window, title)).IsTrue();

        await window.Workspace.DisableModuleAsync(moduleId);

        await Assert.That(await ShowsGroupAsync(window, title)).IsFalse();
    }

    [Test]
    public async Task Review_tools_go_with_the_module()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(ReviewModule.Id);
        var view = new ReviseView(window.Desk);
        view.View();
        await Assert.That(view.Reviewing).IsTrue();
        await Assert.That(window.Desk.Folds.Titles).Contains("Review");

        await window.Workspace.DisableModuleAsync(ReviewModule.Id);
        await window.ReopenAsync();
        view = new ReviseView(window.Desk);
        view.View();

        await Assert.That(view.Reviewing).IsFalse();
        await Assert.That(window.Desk.Folds.Titles).DoesNotContain("Review");
    }

    private const string Script = """
        // @name Loop
        // @access selection
        // @command loop "Loop for ever" loop
        function loop() { while (true) {} }
        """;

    [SupportedOSPlatform("windows")]
    private static async Task<ScriptsView> AllowedScriptAsync(Window window)
    {
        await window.Workspace.EnableModuleAsync(ScriptsModule.Id);
        var path = Path.Combine(window.Root, "tool.js");
        await File.WriteAllTextAsync(path, Script);
        var view = new ScriptsView(window.Desk);
        window.Choices.Answers.Enqueue(path);
        await view.PickAsync();
        view.Set(ScriptAccess.Selection, true);
        view.Allow();
        return view;
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task The_page_and_commands_of_scripts_go_with_the_module()
    {
        using var window = new Window();
        await AllowedScriptAsync(window);
        await Assert.That(window.Desk.Actions.Entries().Select(e => e.Label)).Contains("Loop for ever");
        using (var host = new U05.HelpTests.Host(window.Launcher))
        {
            await Assert.That(host.Shows("Scripts")).IsTrue();
        }

        await window.Workspace.DisableModuleAsync(ScriptsModule.Id);

        await Assert.That(window.Desk.Actions.Entries().Select(e => e.Label)).DoesNotContain("Loop for ever");
        using var after = new U05.HelpTests.Host(window.Launcher);
        await Assert.That(after.Shows("Scripts")).IsFalse();
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task A_running_script_stops_with_its_module()
    {
        using var window = new Window();
        var view = await AllowedScriptAsync(window);
        var running = view.RunAsync("loop");
        await Assert.That(window.Workspace.Scripting.Open.Running).IsTrue();

        await window.Workspace.DisableModuleAsync(ScriptsModule.Id);
        await running.WaitAsync(Soon);

        await Assert.That(window.Workspace.Scripting.Open.History[^1].Outcome).IsEqualTo("stopped");
    }

    [Test]
    public async Task A_question_on_its_way_to_a_model_stops_with_the_assistant()
    {
        var model = new L16.FakeModel(_ => "Too late.") { Hold = new() };
        using var window = new Window(connections: new() { Models = [new("fake", "https://model.invalid", false, model)] });
        await window.Workspace.EnableModuleAsync(AssistantModule.Id);
        window.Type("The bridge opened in 1894.");
        window.Desk.Left!.Controller.Selection = new(new Goo.TextPosition(0), new Goo.TextPosition(10));
        var view = new AssistantView(window.Desk);
        await view.AddSelectionAsync();
        view.Question = "When?";
        view.Review();
        var sending = view.SendAsync();
        await Eventually.TrueAsync(() => model.Requests.Count == 1);

        await window.Workspace.DisableModuleAsync(AssistantModule.Id);

        await sending.WaitAsync(Soon);
        await Assert.That(view.Answer?.Completed ?? false).IsFalse();
    }

    /// <summary>A server that can be made to stop answering.</summary>
    private sealed class Silent(ISyncTransport inner) : ISyncTransport
    {
        public bool Hold { get; set; }

        public int Held { get; private set; }

        public async Task<PushResponse> PushAsync(PushRequest request, CancellationToken cancellation)
        {
            await WaitAsync(cancellation);
            return await inner.PushAsync(request, cancellation);
        }

        public async Task<PullResponse> PullAsync(PullRequest request, CancellationToken cancellation)
        {
            await WaitAsync(cancellation);
            return await inner.PullAsync(request, cancellation);
        }

        public Task<long> UploadOffsetAsync(string digest, CancellationToken cancellation) => inner.UploadOffsetAsync(digest, cancellation);

        public Task<bool> UploadAsync(string digest, long offset, ReadOnlyMemory<byte> part, bool last, CancellationToken cancellation) =>
            inner.UploadAsync(digest, offset, part, last, cancellation);

        public Task<byte[]?> DownloadAsync(string digest, CancellationToken cancellation) => inner.DownloadAsync(digest, cancellation);

        private async Task WaitAsync(CancellationToken cancellation)
        {
            if (Hold)
            {
                Held++;
                await Task.Delay(Timeout.Infinite, cancellation);
            }
        }
    }

    [Test]
    public async Task Synchronization_disconnects_and_stops_with_its_module()
    {
        var backends = new List<(string, ISyncTransport)>();
        using var window = new Window(connections: new() { Backends = backends });
        var who = new Principal(Guid.NewGuid());
        var server = new Silent(new L03.Wire(new ProjectHub(window.Workspace.ProjectId, who), who));
        backends.Add(("https://sync.invalid", server));
        await window.Workspace.EnableModuleAsync(SyncModule.Id);
        window.Type("One.");
        var view = new SyncView(window.Desk);
        await view.PreviewAsync();
        await view.ConnectAsync();
        await Assert.That(view.Connected).IsTrue();
        server.Hold = true;
        var synchronizing = view.SynchronizeAsync();
        await Eventually.TrueAsync(() => server.Held == 1);

        await window.Workspace.DisableModuleAsync(SyncModule.Id);

        await synchronizing.WaitAsync(Soon);
        await Assert.That((view.Connected, view.Status)).IsEqualTo((false, SyncStatus.Off));
    }
}
