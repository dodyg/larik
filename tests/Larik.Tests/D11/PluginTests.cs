using Larik.FaultHost;
using Larik.Plugin.Abstractions;
using Larik.Plugin.Hosting;
using Larik.Storage;
using Larik.Tests.P05;

namespace Larik.Tests.D11;

public sealed class PluginTests
{
    private sealed class MemoryStore : IExtensionStore
    {
        private readonly Dictionary<(string, string, Guid, string), ExtensionValue> values = [];

        public ExtensionValue? ReadExtension(string moduleId, string scope, Guid ownerId, string key) =>
            values.GetValueOrDefault((moduleId, scope, ownerId, key));

        public void WriteExtension(string moduleId, ExtensionValue value) =>
            values[(moduleId, value.Scope, value.OwnerId, value.Key)] = value;
    }

    private sealed class Sample(string id, Action<IPluginContext>? activate = null, int min = 1, int max = 1) : ILarikPlugin
    {
        public IPluginContext? Context;
        public int Deactivated;
        public Task? Hang;

        public PluginDescriptor Descriptor => new(id, new Version(1, 0), min, max);

        public async ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation)
        {
            Context = context;
            activate?.Invoke(context);
            if (Hang is not null)
            {
                await Hang;
            }
        }

        public ValueTask DeactivateAsync()
        {
            Deactivated++;
            return ValueTask.CompletedTask;
        }
    }

    private static CommandContribution Command(string id, List<string> ran, string? shortcut = null) =>
        new(id, id, () => ran.Add(id), shortcut);

    [Test]
    public async Task A_conflicting_registration_leaves_the_first_intact_and_takes_nothing_from_the_second()
    {
        var ran = new List<string>();
        await using var host = new PluginHost(new MemoryStore(), safeMode: false);
        await host.ActivateAsync(new Sample("dev.larik.first", c => c.AddCommand(Command("count", ran, "Ctrl+K"))));
        var second = new Sample("dev.larik.second", c =>
        {
            c.AddCommand(Command("other", ran));
            c.AddCommand(Command("mine", ran, "ctrl+k"));
        });

        await Assert.That(await host.ActivateAsync(second)).IsFalse();

        await Assert.That(string.Join(',', host.Commands.Select(c => c.Id))).IsEqualTo("count");
        await Assert.That(host.Invoke("count")).IsNull();
        await Assert.That(host.Invoke("other")).IsNotNull();
        await Assert.That(host.Failures.Single().Category).IsEqualTo("conflict");
        await Assert.That(second.Deactivated).IsEqualTo(1);
    }

    [Test]
    public async Task A_failed_activation_registers_nothing_and_is_reported_without_its_message()
    {
        await using var host = new PluginHost(new MemoryStore(), safeMode: false);
        var broken = new Sample("dev.larik.broken", c =>
        {
            c.AddCommand(new CommandContribution("half", "half", () => { }));
            throw new InvalidOperationException("private text must not be logged");
        });

        await Assert.That(await host.ActivateAsync(broken)).IsFalse();

        await Assert.That(host.Commands).IsEmpty();
        await Assert.That(host.Failures.Single().Detail).IsEqualTo(nameof(InvalidOperationException));
        await Assert.That(broken.Context!.Lifetime.IsCancellationRequested).IsTrue();
        await Assert.That(broken.Deactivated).IsEqualTo(1);
    }

    [Test]
    public async Task A_module_that_does_not_start_in_time_is_dropped()
    {
        await using var host = new PluginHost(
            new MemoryStore(), safeMode: false, activationLimit: TimeSpan.FromMilliseconds(100));
        var never = new TaskCompletionSource();

        await Assert.That(await host.ActivateAsync(new Sample("dev.larik.hangs") { Hang = never.Task })).IsFalse();

        await Assert.That(host.Active).IsEmpty();
        never.SetResult();
    }

    [Test]
    [Arguments("dev.larik.old", 0, 0)]
    [Arguments("dev.larik.future", 2, 3)]
    [Arguments("NotReverseDomain", 1, 1)]
    public async Task An_incompatible_module_is_rejected(string id, int min, int max)
    {
        await using var host = new PluginHost(new MemoryStore(), safeMode: false);

        await Assert.That(await host.ActivateAsync(new Sample(id, min: min, max: max))).IsFalse();
        await Assert.That(host.Failures.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Safe_mode_leaves_optional_modules_off()
    {
        await using var host = new PluginHost(new MemoryStore(), safeMode: true);
        var optional = new Sample("dev.larik.extra");

        await Assert.That(await host.ActivateAsync(optional)).IsFalse();

        await Assert.That(optional.Context).IsNull();
        await Assert.That(host.Failures.Single().Category).IsEqualTo("safe-mode");
    }

    [Test]
    public async Task A_slow_or_throwing_listener_does_not_hold_up_the_publisher_or_others()
    {
        using var release = new ManualResetEventSlim();
        var heard = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = new PluginHost(new MemoryStore(), safeMode: false);
        await host.ActivateAsync(new Sample("dev.larik.slow", c => c.Subscribe(_ => release.Wait())));
        await host.ActivateAsync(new Sample("dev.larik.bad", c => c.Subscribe(_ => throw new InvalidOperationException())));
        await host.ActivateAsync(new Sample("dev.larik.good", c => c.Subscribe(_ => heard.TrySetResult())));

        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++)
        {
            host.Publish(new PluginEvent("edited"));
        }

        await Assert.That(clock.Elapsed).IsLessThan(TimeSpan.FromSeconds(2));
        await heard.Task.WaitAsync(TimeSpan.FromSeconds(5));
        release.Set();

        // Each module listens on its own task, so the good one can hear before the bad one has thrown.
        var recorded = () => host.Failures.Any(f => f.ModuleId == "dev.larik.bad" && f.Category == "listener");
        SpinWait.SpinUntil(recorded, TimeSpan.FromSeconds(5));
        await Assert.That(recorded()).IsTrue();
    }

    [Test]
    public async Task A_disabled_module_loses_its_commands_and_can_no_longer_write()
    {
        var store = new MemoryStore();
        await using var host = new PluginHost(store, safeMode: false);
        var module = new Sample("dev.larik.notes", c => c.AddCommand(new CommandContribution(
            "grey", "Grey", () => { }, Unavailable: () => "Open a document first.")));
        await host.ActivateAsync(module);
        await Assert.That(host.Invoke("grey")).IsEqualTo("Open a document first.");

        await host.DisableAsync("dev.larik.notes");

        await Assert.That(host.Commands).IsEmpty();
        await Assert.That(module.Context!.Lifetime.IsCancellationRequested).IsTrue();
        await Assert.That(() => module.Context!.Data.Write(new ExtensionValue("project", Guid.Empty, "k", 1, "{}")))
            .Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task Module_data_survives_a_restore_without_the_module_and_stays_in_its_namespace()
    {
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "p.larik");
        var archive = Path.Combine(root, "p.larik.zip");
        const string json = """{"unknown":{"future":[1,2]},"note":"é"}""";
        var value = new ExtensionValue("document", Scenario.DocumentId, "profile", 3, json);
        Scenario.Run(directory);
        using (var project = Project.Open(directory))
        {
            var module = new Sample("dev.larik.profiles");
            await using var host = new PluginHost(project, safeMode: false);
            await host.ActivateAsync(module);
            module.Context!.Data.Write(value);
            ProjectArchive.Create(project, archive);
        }

        var restored = Path.Combine(root, "restored.larik");
        ProjectArchive.Restore(archive, restored);
        using (var safe = Project.Open(restored))
        {
            // Opened and edited in safe mode, without the module.
            await using var host = new PluginHost(safe, safeMode: true);
            await host.ActivateAsync(new Sample("dev.larik.profiles"));
        }

        using var again = Project.Open(restored);
        var back = new Sample("dev.larik.profiles");
        var other = new Sample("dev.larik.other");
        await using var reopened = new PluginHost(again, safeMode: false);
        await reopened.ActivateAsync(back);
        await reopened.ActivateAsync(other);
        await Assert.That(back.Context!.Data.Read("document", Scenario.DocumentId, "profile")).IsEqualTo(value);
        await Assert.That(other.Context!.Data.Read("document", Scenario.DocumentId, "profile")).IsNull();
    }
}
