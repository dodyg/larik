using Larik.Desktop;
using Larik.Plugin.Abstractions;
using Larik.Plugin.Hosting;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.O11;

/// <summary>Whether a module is chosen for one project or for every project on this computer.</summary>
public sealed class ModuleScopeTests
{
    private static async Task<Workspace> SecondProjectAsync(Window window, WorkspaceServices? services = null)
    {
        var directory = Path.Combine(window.Root, "Second.larik");
        var second = Directory.Exists(directory)
            ? Workspace.Open(directory, services ?? window.Services)
            : Workspace.Create(directory, ProjectTemplate.Blank, "Second", services ?? window.Services);
        await second.RestoreModulesAsync();
        return second;
    }

    [Test]
    public async Task An_app_wide_module_is_on_and_off_in_every_project()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(TypewriterModule.Id);
        await window.Workspace.EnableModuleAsync(ReadingTimeModule.Id);

        using (var second = await SecondProjectAsync(window))
        {
            await Assert.That(second.Modules.Active).IsEquivalentTo(new[] { TypewriterModule.Id, ReadingTimeModule.Id });
            await second.DisableModuleAsync(TypewriterModule.Id);
        }

        await window.ReopenAsync();
        await Assert.That(window.Workspace.Modules.Active).IsEquivalentTo(new[] { ReadingTimeModule.Id });
    }

    [Test]
    public async Task Another_module_stays_with_its_project()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(MermaidModule.Id);

        using var second = await SecondProjectAsync(window);

        await Assert.That(second.Modules.Active).IsEmpty();
    }

    [Test]
    public async Task An_old_choice_for_one_project_is_not_widened_to_all()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(MermaidModule.Id);
        await window.Launcher.CloseAsync();

        // As an earlier version kept it: in the preferences of the one project.
        var preferences = Directory.GetFiles(window.Services.PreferencesDirectory, "*.json")
            .Single(file => File.ReadAllText(file).Contains(MermaidModule.Id, StringComparison.Ordinal));
        await File.WriteAllTextAsync(
            preferences, (await File.ReadAllTextAsync(preferences)).Replace(MermaidModule.Id, ReadingTimeModule.Id));
        window.Choices.Answers.Enqueue(window.Directory);
        await window.Launcher.OpenAsync();

        await Assert.That(window.Workspace.Modules.Active).IsEmpty();
    }

    [Test]
    public async Task Safe_mode_leaves_the_app_wide_choice_as_it_was()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(ReadingTimeModule.Id);

        using (var safe = await SecondProjectAsync(window, window.Services with { SafeMode = true }))
        {
            await safe.ReconcileModulesAsync();
            await Assert.That(await safe.EnableModuleAsync(TypewriterModule.Id)).IsFalse();
            await Assert.That(safe.Modules.Active).IsEmpty();
        }

        using var second = await SecondProjectAsync(window);
        await Assert.That(second.Modules.Active).IsEquivalentTo(new[] { ReadingTimeModule.Id });
    }

    [Test]
    public async Task A_window_takes_up_what_another_chose_for_all_projects()
    {
        using var window = new Window();
        using var second = await SecondProjectAsync(window);

        await window.Workspace.EnableModuleAsync(ReadingTimeModule.Id);
        await second.ReconcileModulesAsync();
        await Assert.That(second.Modules.Active).IsEquivalentTo(new[] { ReadingTimeModule.Id });

        await second.DisableModuleAsync(ReadingTimeModule.Id);
        await window.Workspace.ReconcileModulesAsync();
        await Assert.That(window.Workspace.Modules.Active).IsEmpty();
    }

    [Test]
    public async Task A_module_on_before_its_choice_is_written_is_left_on()
    {
        using var window = new Window();
        // As it is for a moment while a switch is being turned on.
        await window.Workspace.Modules.ActivateAsync(new TypewriterModule());

        await window.Workspace.ReconcileModulesAsync();

        await Assert.That(window.Workspace.Modules.Active).IsEquivalentTo(new[] { TypewriterModule.Id });
    }

    [Test]
    public async Task Nothing_may_be_recorded_once_another_window_turned_the_module_off()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(ReadingTimeModule.Id);
        using var second = await SecondProjectAsync(window);
        await Assert.That(window.Workspace.MayRecord(ReadingTimeModule.Id)).IsTrue();

        await second.DisableModuleAsync(ReadingTimeModule.Id);

        await Assert.That(window.Workspace.MayRecord(ReadingTimeModule.Id)).IsFalse();
        await Eventually.TrueAsync(() => !window.Workspace.IsOn(ReadingTimeModule.Id));
    }

    [Test]
    public async Task Nothing_may_be_recorded_while_a_module_is_off_or_not_yet_chosen()
    {
        using var window = new Window();
        await Assert.That(window.Workspace.MayRecord(TypewriterModule.Id)).IsFalse();
        await window.Workspace.Modules.ActivateAsync(new TypewriterModule());

        // Running, but the choice is not written yet: nothing is recorded and the module is left on.
        await Assert.That(window.Workspace.MayRecord(TypewriterModule.Id)).IsFalse();
        await Assert.That(window.Workspace.IsOn(TypewriterModule.Id)).IsTrue();
    }

    [Test]
    public async Task The_modules_page_and_help_say_how_far_a_choice_reaches()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(ReadingTimeModule.Id);
        await window.Workspace.EnableModuleAsync(MermaidModule.Id);

        var help = HelpTopics.All(new Keymap(), window.Workspace).ToDictionary(page => page.Title, page => page.State);

        await Assert.That(help["Reading time"]).IsEqualTo("On for every project on this computer.");
        await Assert.That(help["Mermaid diagrams"]).IsEqualTo("On in this project.");
        await Assert.That(BundledModule.All.Where(m => BundledModule.ScopeOf(m.Id) == ModuleScope.Device).Select(m => m.Id))
            .IsEquivalentTo(new[] { ReadingTimeModule.Id, TypewriterModule.Id, WritingDaysModule.Id });

        using var host = new U05.HelpTests.Host(window.Launcher);
        window.Desk.Pane!.Handle.Focus();
        host.Frame();
        host.Key(Goo.Key.U, Goo.KeyModifiers.Ctrl | Goo.KeyModifiers.Shift);
        // One label on every row, whether the module is on or off.
        await Assert.That((host.Count("Every project"), host.Count("This project")))
            .IsEqualTo((3, BundledModule.All.Count - 3));
    }

    [Test]
    public async Task An_app_wide_module_gets_no_access_to_a_project()
    {
        await using var host = new PluginHost(new NoStore(), safeMode: false);
        var reader = new Wide("test.larik.reader", readsProject: true);
        var writer = new Wide("test.larik.writer", readsProject: false);

        await Assert.That(await host.ActivateAsync(reader)).IsFalse();
        await Assert.That(await host.ActivateAsync(writer)).IsTrue();
        await Assert.That(() => writer.Context!.Data.Read("project", Guid.Empty, "key")).Throws<InvalidOperationException>();
        await Assert.That(() => writer.Context!.Data.Write(new("project", Guid.Empty, "key", 1, "{}")))
            .Throws<InvalidOperationException>();
    }

    private sealed class NoStore : IExtensionStore
    {
        public ExtensionValue? ReadExtension(string moduleId, string scope, Guid ownerId, string key) => null;

        public void WriteExtension(string moduleId, ExtensionValue value) => throw new InvalidOperationException("Reached.");
    }

    private sealed class Wide(string id, bool readsProject) : ILarikPlugin
    {
        public IPluginContext? Context { get; private set; }

        public PluginDescriptor Descriptor { get; } =
            new(id, new Version(1, 0), PluginApi.Current, PluginApi.Current, ReadsProject: readsProject) { Scope = ModuleScope.Device };

        public ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation)
        {
            Context = context;
            return ValueTask.CompletedTask;
        }

        public ValueTask DeactivateAsync() => ValueTask.CompletedTask;
    }
}
