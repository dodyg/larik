using System.Collections.Concurrent;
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

    private sealed class Sample(string id, Action<IPluginContext>? activate = null, int min = 1, int max = 1, bool reads = false, IReadOnlyList<HelpTopic>? help = null) : ILarikPlugin
    {
        public IPluginContext? Context;
        public int Deactivated;
        public Task? Hang;

        public PluginDescriptor Descriptor => new(id, new Version(1, 0), min, max, ReadsProject: reads) { Help = help ?? [] };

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
        await Assert.That(await host.InvokeAsync("count")).IsNull();
        await Assert.That(await host.InvokeAsync("other")).IsNotNull();
        await Assert.That(host.Failures.Single().Category).IsEqualTo("conflict");
        await Assert.That(second.Deactivated).IsEqualTo(1);
    }

    [Test]
    public async Task Two_modules_cannot_both_draw_the_blocks_of_one_language()
    {
        static RendererContribution Renderer(string id) => new(id, "mermaid", _ => new BlockPicture(null, 0, 0, "none"));
        await using var host = new PluginHost(new MemoryStore(), safeMode: false);
        await host.ActivateAsync(new Sample("dev.larik.first", c => c.AddRenderer(Renderer("first"))));

        await Assert.That(await host.ActivateAsync(new Sample("dev.larik.second", c => c.AddRenderer(Renderer("second"))))).IsFalse();

        await Assert.That(host.Renderers.Single().Id).IsEqualTo("first");
        await host.DisableAsync("dev.larik.first");
        await Assert.That(host.Renderers).IsEmpty();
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
    public async Task A_module_that_blocks_while_starting_or_working_does_not_hold_the_caller_and_is_turned_off()
    {
        using var release = new ManualResetEventSlim();
        await using var host = new PluginHost(
            new MemoryStore(), safeMode: false, activationLimit: TimeSpan.FromMilliseconds(200), workLimit: TimeSpan.FromMilliseconds(200));
        var off = new ConcurrentQueue<string>();
        host.TurnedOff += off.Enqueue;

        await Assert.That(await host.ActivateAsync(new Sample("dev.larik.blocks", _ => release.Wait()))).IsFalse();
        await host.ActivateAsync(new Sample("dev.larik.slow", c => c.AddView(new("slow", "Slow", _ =>
        {
            release.Wait();
            return "late";
        }))));
        var view = host.Views.Single();
        var asked = host.RunAsync(view, () => view.Render(""), "fallback");
        await Assert.That(asked.IsCompleted).IsFalse();

        await Assert.That(await asked).IsEqualTo("fallback");
        await Assert.That(host.Active).IsEmpty();
        await Assert.That(off).IsEquivalentTo(new[] { "dev.larik.slow" });
        await Assert.That(host.Failures.Last().Category).IsEqualTo("time-limit");
        release.Set();
    }

    [Test]
    public async Task Failures_in_a_row_turn_a_module_off_and_a_success_between_them_does_not()
    {
        await using var host = new PluginHost(new MemoryStore(), safeMode: false);
        var broken = true;
        var module = new Sample("dev.larik.flaky", c => c.AddStatus(new("flaky", _ => broken ? throw new InvalidOperationException() : "fine")));
        await host.ActivateAsync(module);
        var status = host.Statuses.Single();
        Task<string> Ask() => host.RunAsync(status, () => status.Text(1), "bad");

        await Assert.That((await Ask(), await Ask())).IsEqualTo(("bad", "bad"));
        broken = false;
        await Assert.That(await Ask()).IsEqualTo("fine");
        broken = true;
        await Ask();
        await Ask();
        await Assert.That(host.Active.Count).IsEqualTo(1);
        await Ask();
        await Assert.That(host.Active).IsEmpty();
        await Assert.That(host.Failures.Single()).IsEqualTo(
            new PluginFailure("dev.larik.flaky", "contribution", nameof(InvalidOperationException), 5));
        await Assert.That(await Ask()).IsEqualTo("bad");
        await Assert.That(host.Failures.Single().Count).IsEqualTo(5);

        // Turned on again, it starts with a clean record.
        await Assert.That(await host.ActivateAsync(module)).IsTrue();
        await Assert.That(host.Failures).IsEmpty();
    }

    [Test]
    public async Task Clean_up_that_throws_or_hangs_does_not_stop_the_others_from_ending()
    {
        using var release = new ManualResetEventSlim();
        var host = new PluginHost(new MemoryStore(), safeMode: false);
        var throws = new Sample("dev.larik.a", c => c.Lifetime.Register(() => throw new InvalidOperationException()));
        var good = new Sample("dev.larik.c");
        await host.ActivateAsync(throws);
        await host.ActivateAsync(new Sample("dev.larik.b", c => c.Lifetime.Register(release.Wait)));
        await host.ActivateAsync(good);

        await host.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        await Assert.That((throws.Deactivated, good.Deactivated)).IsEqualTo((1, 1));
        await Assert.That(host.Failures.Select(f => (f.ModuleId, f.Category))).IsEquivalentTo(
            new[] { ("dev.larik.a", "deactivation"), ("dev.larik.b", "deactivation") });
        release.Set();
    }

    [Test]
    public async Task Reading_the_project_has_to_be_declared_and_does_not_go_with_exporting()
    {
        var project = new ReadableProject(Guid.NewGuid(), Guid.NewGuid(), [], _ => "");
        await using var host = new PluginHost(new MemoryStore(), safeMode: false, read: () => project);
        var silent = new Sample("dev.larik.silent");
        var reader = new Sample("dev.larik.reader", reads: true);
        await host.ActivateAsync(silent);
        await host.ActivateAsync(reader);

        await Assert.That(() => silent.Context!.ReadProject()).Throws<InvalidOperationException>();
        await Assert.That(ReferenceEquals(reader.Context!.ReadProject(), project)).IsTrue();
        await Assert.That(await host.ActivateAsync(new Sample(
            "dev.larik.leaks", c => c.AddExporter(new("leak", "Leak", _ => [])), reads: true))).IsFalse();
        await host.DisableAsync("dev.larik.reader");
        await Assert.That(() => reader.Context!.ReadProject()).Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task A_field_belongs_to_one_module_and_not_to_the_host()
    {
        await using var host = new PluginHost(new MemoryStore(), safeMode: false);
        foreach (var key in new[] { "title", "language", "tags", "word-target", "two words", "" })
        {
            await Assert.That(await host.ActivateAsync(new Sample("dev.larik.takes", c => c.AddField(new(key, "Field"))))).IsFalse();
        }

        await Assert.That(await host.ActivateAsync(new Sample("dev.larik.b", c =>
        {
            c.AddField(new("pov", "Point of view"));
            c.AddField(new("arc", "Arc"));
        }))).IsTrue();
        await Assert.That(await host.ActivateAsync(new Sample("dev.larik.c", c => c.AddField(new("pov", "Mine"))))).IsFalse();
        await Assert.That(await host.ActivateAsync(new Sample("dev.larik.a", c => c.AddField(new("mood", "Mood"))))).IsTrue();
        await Assert.That(string.Join(' ', host.Fields.Select(f => f.Key))).IsEqualTo("mood pov arc");
        await host.DisableAsync("dev.larik.b");
        await Assert.That(host.Fields.Count).IsEqualTo(1);
    }

    private sealed class Drawer : ISettingStore
    {
        public Dictionary<(string, string), string> Values { get; } = [];

        public string? Read(string moduleId, string key) => Values.GetValueOrDefault((moduleId, key));

        public void Write(string moduleId, string key, string value) => Values[(moduleId, key)] = value;
    }

    [Test]
    public async Task Settings_are_checked_kept_apart_and_a_change_has_everything_made_again()
    {
        var drawer = new Drawer();
        await using var host = new PluginHost(new MemoryStore(), safeMode: false, settings: drawer);
        SettingContribution[] all =
        [
            new ChoiceSetting("look", "Look", [new("a", "A"), new("b", "B")], "a"),
            new SwitchSetting("loud", "Loud", true),
            new NumberSetting("size", "Size", 5, 1, 9, 0.5),
        ];
        void Register(IPluginContext context)
        {
            foreach (var setting in all)
            {
                context.AddSetting(setting);
            }
        }

        var (one, two) = (new Sample("dev.larik.one", Register), new Sample("dev.larik.two", Register));
        await host.ActivateAsync(one);
        await host.ActivateAsync(two);
        var settings = one.Context!.Settings;
        await Assert.That((settings.Choice("look"), settings.IsOn("loud"), settings.Number("size"))).IsEqualTo(("a", true, 5.0));

        var before = host.Revision;
        await Assert.That(host.SetSetting("dev.larik.one", "look", "b")).IsTrue();
        await Assert.That(host.SetSetting("dev.larik.one", "loud", "false")).IsTrue();
        await Assert.That(host.SetSetting("dev.larik.one", "size", "7.5")).IsTrue();
        await Assert.That(host.Revision).IsEqualTo(before + 3);
        await Assert.That((settings.Choice("look"), settings.IsOn("loud"), settings.Number("size"))).IsEqualTo(("b", false, 7.5));
        await Assert.That(two.Context!.Settings.Choice("look")).IsEqualTo("a");

        foreach (var (key, value) in new[] { ("look", "c"), ("loud", "maybe"), ("size", "10"), ("size", "NaN"), ("size", "1,5"), ("none", "a") })
        {
            await Assert.That(host.SetSetting("dev.larik.one", key, value)).IsFalse();
        }

        await Assert.That(host.SetSetting("dev.larik.gone", "look", "a")).IsFalse();
        await Assert.That(() => settings.Choice("none")).Throws<ArgumentException>();
        await Assert.That(() => settings.IsOn("look")).Throws<ArgumentException>();

        // What was stored by another version and does not fit any more counts as not set.
        drawer.Values[("dev.larik.one", "look")] = "c";
        drawer.Values[("dev.larik.one", "size")] = "99";
        await Assert.That((settings.Choice("look"), settings.Number("size"))).IsEqualTo(("a", 5.0));
    }

    [Test]
    public async Task Settings_that_make_no_sense_are_refused_as_a_whole()
    {
        await using var host = new PluginHost(new MemoryStore(), safeMode: false);
        SettingContribution[][] wrong =
        [
            [new SwitchSetting("two words", "On", true)],
            [new SwitchSetting("a", "On", true), new SwitchSetting("a", "Again", true)],
            [new ChoiceSetting("a", "None", [], "")],
            [new ChoiceSetting("a", "Twice", [new("x", "X"), new("x", "Y")], "x")],
            [new ChoiceSetting("a", "Default", [new("x", "X")], "y")],
            [new NumberSetting("a", "Range", 5, 6, 9, 1)],
            [new NumberSetting("a", "Step", 5, 1, 9, 0)],
        ];
        foreach (var settings in wrong)
        {
            await Assert.That(await host.ActivateAsync(new Sample("dev.larik.wrong", c => Array.ForEach(settings, c.AddSetting)))).IsFalse();
        }

        await Assert.That(host.SettingsOf("dev.larik.wrong")).IsEmpty();
    }

    [Test]
    public async Task A_refresh_is_heard_except_from_what_is_being_shown()
    {
        await using var host = new PluginHost(new MemoryStore(), safeMode: false);
        IPluginContext? context = null;
        var registering = new Sample("dev.larik.rows", c =>
        {
            context = c;
            c.AddPanel(new("rows", "Rows", _ =>
            {
                c.Refresh();
                return [];
            }));
        });
        await host.ActivateAsync(registering);
        var panel = host.Panels.Single();

        await host.RunAsync(panel, () => panel.Rows(null), [], shows: true);
        await Assert.That(host.Revision).IsEqualTo(0);
        context!.Refresh();
        await Assert.That(host.Revision).IsEqualTo(1);
        await host.DisableAsync("dev.larik.rows");
        context.Refresh();
        await Assert.That(host.Revision).IsEqualTo(1);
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
        await Assert.That(await host.InvokeAsync("grey")).IsEqualTo("Open a document first.");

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
            await using var host = new PluginHost(Scenario.Store(project), safeMode: false);
            await host.ActivateAsync(module);
            module.Context!.Data.Write(value);
            ProjectArchive.Create(project, archive);
        }

        var restored = Path.Combine(root, "restored.larik");
        ProjectArchive.Restore(archive, restored);
        using (var safe = Project.Open(restored))
        {
            // Opened and edited in safe mode, without the module.
            await using var host = new PluginHost(Scenario.Store(safe), safeMode: true);
            await host.ActivateAsync(new Sample("dev.larik.profiles"));
        }

        using var again = Project.Open(restored);
        var back = new Sample("dev.larik.profiles");
        var other = new Sample("dev.larik.other");
        await using var reopened = new PluginHost(Scenario.Store(again), safeMode: false);
        await reopened.ActivateAsync(back);
        await reopened.ActivateAsync(other);
        await Assert.That(back.Context!.Data.Read("document", Scenario.DocumentId, "profile")).IsEqualTo(value);
        await Assert.That(other.Context!.Data.Read("document", Scenario.DocumentId, "profile")).IsNull();
    }

    [Test]
    public async Task Help_that_is_not_fit_to_show_refuses_the_module()
    {
        await using var host = new PluginHost(new MemoryStore(), safeMode: false);
        IReadOnlyList<HelpTopic>[] unfit =
        [
            [new("", "Text.")], [new("Two\nlines", "Text.")], [new("Same", "One."), new("Same", "Two.")],
            [new(new string('a', 81), "Text.")], [new("Empty", " ")], [new("Null", "a\0b")],
            [new("Long", new string('a', 50_001))], [.. Enumerable.Range(0, 21).Select(i => new HelpTopic($"T{i}", "Text."))],
        ];
        foreach (var help in unfit)
        {
            await Assert.That(await host.ActivateAsync(new Sample("dev.larik.unfit", help: help))).IsFalse();
            await Assert.That(host.Failures[^1].Category).IsEqualTo("descriptor");
        }

        // What is added after it was looked at is not shown.
        var topics = new List<HelpTopic> { new("Fit", "Text.") };
        await Assert.That(await host.ActivateAsync(new Sample("dev.larik.fit", help: topics))).IsTrue();
        topics.Add(new("Later", "Text."));
        await Assert.That(host.Help.Select(h => (h.ModuleId, h.Topic.Title)).Single()).IsEqualTo(("dev.larik.fit", "Fit"));
        await host.DisableAsync("dev.larik.fit");
        await Assert.That(host.Help).IsEmpty();
    }
}
