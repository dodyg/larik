using System.Collections.Concurrent;
using Larik.Contracts;
using Larik.Desktop;
using Larik.Plugin.Abstractions;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.O11;

/// <summary>Commands, events and proposed changes of modules, as the window uses them.</summary>
public sealed class ProposalTests
{
    private const string Draft =
        "A verse.\n\n# Prologue\n\n## April 7\nAmanda rushed.\n\nLate.\n\n## April 8\nRain.\n\n# Later\nYears on.\n";

    private sealed class Sample(string id, Action<IPluginContext> register) : ILarikPlugin
    {
        public PluginDescriptor Descriptor { get; } = new(id, new Version(1, 0), 1, 1) { ReadsSource = true };

        public ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation)
        {
            register(context);
            return ValueTask.CompletedTask;
        }

        public ValueTask DeactivateAsync() => ValueTask.CompletedTask;
    }

    private static string Children(Window window, Guid parent) =>
        string.Join(',', window.Workspace.Nodes.Where(n => n.ParentId == parent).OrderBy(n => n.Position).Select(n => n.Title));

    private static string Text(Window window, string title) => window.Workspace.Current(window.Node(title));

    [Test]
    public async Task A_command_runs_from_the_menu_the_palette_and_its_shortcut_and_goes_with_its_module()
    {
        using var window = new Window();
        var (ran, able) = (0, true);
        Task Ran(int times) => Eventually.IsAsync(() => ran, times);
        await window.Workspace.Modules.ActivateAsync(new Sample("dev.larik.tests.count", c =>
        {
            c.AddCommand(new("dev.larik.tests.count.run", "Count it", () => ran++, "Ctrl+Shift+J", () => able ? null : "Not now."));
            c.AddCommand(new("dev.larik.tests.count.taken", "Taken", () => ran += 100, "Ctrl+P"));
            c.AddCommand(new("dev.larik.tests.count.bad", "Bad", () => throw new InvalidOperationException()));
        }));
        var navigator = new Navigator(window.Desk, window.Workspace.PreferencesDirectory);
        var actions = window.Desk.Actions;
        actions.Keys = navigator.Keys;

        var menu = actions.Menu();
        await Assert.That(menu.Select(i => i.Label)).Contains("Count it");
        menu.Single(i => i.Label == "Count it").OnClick!();
        await Ran(1);
        navigator.Run("commandSearch");
        navigator.Query = "count it";
        await Assert.That(navigator.Entries().Single().Keys).IsEqualTo("Ctrl+Shift+J");
        navigator.Choose();
        await Assert.That(actions.Press(Goo.Key.J, ctrl: true, shift: true, alt: false)).IsTrue();
        await Ran(3);

        // A shortcut of the app stays its own.
        await Assert.That(actions.Press(Goo.Key.P, ctrl: true, shift: false, alt: false)).IsFalse();
        able = false;
        actions.Press(Goo.Key.J, ctrl: true, shift: true, alt: false);
        await Eventually.IsAsync(() => window.Desk.Message, "Not now.");
        await Ran(3);
        menu.Single(i => i.Label == "Bad").OnClick!();
        await Eventually.TrueAsync(() => window.Desk.Message.Contains("failed", StringComparison.Ordinal));

        await window.Workspace.Modules.DisableAsync("dev.larik.tests.count");
        await Assert.That(actions.Menu()).IsEmpty();
        await Assert.That(actions.Press(Goo.Key.J, ctrl: true, shift: true, alt: false)).IsFalse();
    }

    [Test]
    public async Task A_module_hears_what_happens_to_documents()
    {
        using var window = new Window();
        var heard = new ConcurrentQueue<PluginEvent>();
        await window.Workspace.Modules.ActivateAsync(new Sample("dev.larik.tests.hears", c => c.Subscribe(heard.Enqueue)));
        var scene = window.Desk.Document!.Value;
        window.Type("Words.");
        await window.Workspace.FlushAsync();
        var second = window.Workspace.CreateDocument("Second");
        window.Desk.Select(second);

        PluginEvent[] expected =
        [
            new(PluginEvents.DocumentChanged, scene), new(PluginEvents.DocumentSaved, scene),
            new(PluginEvents.DocumentOpened, second), new(PluginEvents.DocumentSelected, second),
        ];
        SpinWait.SpinUntil(() => expected.All(heard.Contains), TimeSpan.FromSeconds(5));
        await Assert.That(expected.All(heard.Contains)).IsTrue();
    }

    [Test]
    public async Task Headings_become_chapters_and_scenes_only_when_accepted_and_one_undo_takes_it_back()
    {
        using var window = new Window();
        window.Type(Draft);
        var scene = window.Desk.Document!.Value;
        var container = window.Workspace.Nodes.Single(n => n.NodeId == scene).ParentId;
        await window.Workspace.EnableModuleAsync(HeadingSplitModule.Id);
        var actions = window.Desk.Actions;
        var before = window.Workspace.Nodes.Count;

        await actions.ProposeAsync(HeadingSplitModule.Id);
        await Assert.That(actions.Staged!.Rows.Select(r => r.Title)).Contains("Prologue").And.Contains("April 7");
        await Assert.That(window.Workspace.Nodes.Count).IsEqualTo(before);
        actions.Cancel();
        await Assert.That((actions.Staged is null, window.Workspace.Nodes.Count, window.Workspace.Current(scene))).IsEqualTo((true, before, Draft));

        await actions.ProposeAsync(HeadingSplitModule.Id);
        await actions.ApplyAsync();
        // The chapters follow the one that held the draft, whose text before the first heading stays.
        await Assert.That(Children(window, window.Workspace.ManuscriptId)).IsEqualTo("Chapter 1,Prologue,Later");
        await Assert.That(Children(window, container)).IsEqualTo("Scene 1");
        await Assert.That(Children(window, window.Workspace.Nodes.Single(n => n.Title == "Prologue").NodeId)).IsEqualTo("April 7,April 8");
        await Assert.That(window.Workspace.Current(scene)).IsEqualTo("A verse.\n\n");
        await Assert.That(Text(window, "April 7")).IsEqualTo("Amanda rushed.\n\nLate.\n\n");
        await Assert.That(window.Workspace.Nodes.Where(n => n.Title == "Later").Any(n => window.Workspace.Current(n.NodeId) == "Years on.\n")).IsTrue();

        var bar = new CommandBar(window.Desk, window.Launcher);
        await bar.UndoAsync();
        await Assert.That(window.Workspace.Current(scene)).IsEqualTo(Draft);
        await Assert.That(Children(window, window.Workspace.ManuscriptId)).IsEqualTo("Chapter 1");
        await bar.RedoAsync();
        await Assert.That(Children(window, window.Workspace.ManuscriptId)).IsEqualTo("Chapter 1,Prologue,Later");
    }

    [Test]
    public async Task A_draft_that_starts_with_a_heading_becomes_the_first_scene_and_comments_follow_the_text()
    {
        using var window = new Window();
        const string text = "```\n# not a heading\n```\n";
        window.Type("# One\n## A\nFirst words.\n## B\nSecond words.\n" + text);
        var scene = window.Desk.Document!.Value;
        await window.Workspace.FlushAsync();
        var source = window.Workspace.Current(scene);
        await window.Workspace.CommentAsync(scene, source.IndexOf("Second", StringComparison.Ordinal), 6, "check");
        await window.Workspace.EnableModuleAsync(HeadingSplitModule.Id);

        await window.Desk.Actions.ProposeAsync(HeadingSplitModule.Id);
        await window.Desk.Actions.ApplyAsync();

        await Assert.That(Children(window, window.Node("One"))).IsEqualTo("A,B");
        await Assert.That(window.Node("A")).IsEqualTo(scene);
        await Assert.That(Text(window, "A")).IsEqualTo("First words.\n");
        await Assert.That(Text(window, "B")).IsEqualTo("Second words.\n" + text);
        var thread = window.Workspace.Threads.Single();
        await Assert.That((thread.DocumentId, thread.Start, thread.Detached)).IsEqualTo((window.Node("B"), 0, false));
    }

    [Test]
    public async Task A_proposal_that_is_stale_unsafe_or_from_a_module_that_is_off_changes_nothing()
    {
        using var window = new Window();
        window.Type("# One\nText.\n# Two\nMore.\n");
        var scene = window.Desk.Document!.Value;
        var propose = (ProposalRequest _) => new Proposal("Change", []);
        await window.Workspace.Modules.ActivateAsync(new Sample(
            "dev.larik.tests.proposes", c => c.AddProposer(new("dev.larik.tests.proposes", "Propose", request => propose(request)))));
        var actions = window.Desk.Actions;
        var before = window.Workspace.Nodes.Count;

        propose = _ => new("Change", [new RenameItem(scene, "Renamed")]);
        await actions.ProposeAsync("dev.larik.tests.proposes");
        window.Type("newer ");
        await actions.ApplyAsync();
        await Assert.That(window.Desk.Message).Contains("changed");
        await Assert.That(window.Workspace.Nodes.Any(n => n.Title == "Renamed")).IsFalse();

        foreach (var (change, why) in new (Func<ProposalRequest, Proposal>, string)[]
        {
            (_ => throw new InvalidOperationException(), "failed"),
            (_ => new("Change", [], "Nothing to do."), "Nothing to do."),
            (_ => new("Change", [new RenameItem(scene, "two\nlines")]), "title"),
            (_ => new("Change", [new RenameItem(Guid.NewGuid(), "Nobody")]), "not there"),
            (r => new("Change", [new SplitDocument(scene, [new(r.Markdown.Length + 5, Guid.NewGuid(), "Far")])]), "Not proposed"),
        })
        {
            propose = change;
            await actions.ProposeAsync("dev.larik.tests.proposes");
            await Assert.That(actions.Staged).IsNull();
            await Assert.That(window.Desk.Message).Contains(why);
        }

        propose = _ => new("Change", [new TrashItem(scene)]);
        await actions.ProposeAsync("dev.larik.tests.proposes");
        await window.Workspace.Modules.DisableAsync("dev.larik.tests.proposes");
        await actions.ApplyAsync();
        await Assert.That(window.Workspace.Nodes.Count).IsEqualTo(before);
        await Assert.That(window.Workspace.Nodes.Single(n => n.NodeId == scene).ParentId).IsNotEqualTo(window.Workspace.TrashId);
    }

    [Test]
    public async Task Private_metadata_is_not_lost_or_exposed_by_a_proposal()
    {
        using var window = new Window();
        var scene = window.Desk.Document!.Value;
        window.Type("---\nstatus: secret\n---\n# One\nText.\n# Two\nMore.\n");
        await window.Workspace.EnableModuleAsync(HeadingSplitModule.Id);
        await window.Workspace.Modules.ActivateAsync(new Sample("dev.larik.tests.strips", c => c.AddProposer(new(
            "dev.larik.tests.strips", "Strip", r => new("Strip", [new ReplaceText(scene, r.Markdown.Replace("---", "", StringComparison.Ordinal))])))));

        await window.Desk.Actions.ProposeAsync("dev.larik.tests.strips");
        await Assert.That(window.Desk.Actions.Staged).IsNull();
        await window.Desk.Actions.ProposeAsync(HeadingSplitModule.Id);
        await window.Desk.Actions.ApplyAsync();

        await Assert.That(window.Workspace.Current(scene)).IsEqualTo("---\nstatus: secret\n---\nText.\n");
        await Assert.That(window.Workspace.Nodes.Count(n => window.Workspace.Current(n.NodeId).Contains("secret", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    public async Task Scenes_without_chapters_stay_together_and_other_ways_to_write_a_heading_count()
    {
        using var window = new Window();
        window.Type("April\n-----\nOne.\n\n## *May* `x` ##\n\n### Not a scene\nTwo.\n\n##\n");
        var folder = window.Workspace.Nodes.Single(n => n.NodeId == window.Desk.Document).ParentId;
        await window.Workspace.EnableModuleAsync(HeadingSplitModule.Id);
        await window.Desk.Actions.ProposeAsync(HeadingSplitModule.Id);
        await window.Desk.Actions.ApplyAsync();

        await Assert.That(Children(window, folder)).IsEqualTo("April,May x,Untitled");
        await Assert.That((Text(window, "April"), Text(window, "May x"), Text(window, "Untitled")))
            .IsEqualTo(("One.\n\n", "### Not a scene\nTwo.\n\n", ""));
        await Assert.That(window.Desk.Message).Contains("undo arrow");
    }

    [Test]
    public async Task A_whole_novel_splits_and_undoes_without_a_long_wait()
    {
        using var window = new Window();
        var scene = string.Concat(Enumerable.Repeat("Rain fell on the unpaved road all day. ", 100)) + "\n\n";
        var novel = string.Concat(Enumerable.Range(1, 40).Select(c => $"# Chapter {c}\n\n" + string.Concat(Enumerable.Range(1, 3).Select(s => $"## Scene {c}.{s}\n{scene}"))));
        window.Type(novel);
        var draft = window.Desk.Document!.Value;
        await window.Workspace.EnableModuleAsync(HeadingSplitModule.Id);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await window.Desk.Actions.ProposeAsync(HeadingSplitModule.Id);
        var proposed = clock.Elapsed;
        await window.Desk.Actions.ApplyAsync();
        var applied = clock.Elapsed;
        await Assert.That(window.Workspace.Nodes.Count(n => n.Title.StartsWith("Scene 4", StringComparison.Ordinal))).IsEqualTo(6);
        await new CommandBar(window.Desk, window.Launcher).UndoAsync();
        await Assert.That(window.Workspace.Current(draft)).IsEqualTo(novel);
        Console.WriteLine($"novel {novel.Length} characters: proposed {proposed}, applied {applied}, undone {clock.Elapsed}");
        await Assert.That(clock.Elapsed).IsLessThan(TimeSpan.FromSeconds(20));
    }
}
