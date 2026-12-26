using Larik.Contracts;
using Larik.Desktop;
using Larik.Plugin.Abstractions;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.O11;

/// <summary>Modules that read the project and list things beside it, safe mode, and modules that fail.</summary>
public sealed class PanelTests
{
    private const string Id = "dev.larik.tests.mentions";

    private sealed class Sample(Action<IPluginContext> register, bool reads = true) : ILarikPlugin
    {
        public PluginDescriptor Descriptor { get; } = new(Id, new Version(1, 0), 1, 1, ReadsProject: reads);

        public ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation)
        {
            register(context);
            return ValueTask.CompletedTask;
        }

        public ValueTask DeactivateAsync() => ValueTask.CompletedTask;
    }

    /// <summary>Lists every document that names Ada, as a list of characters would.</summary>
    private static Sample Mentions(Action<IPluginContext>? keep = null) => new(context =>
    {
        keep?.Invoke(context);
        context.AddPanel(new(Id, "Ada", _ =>
        {
            var project = context.ReadProject();
            return
            [
                new("Ada"),
                .. from item in project.Items
                   let at = project.Markdown(item.Id).IndexOf("Ada", StringComparison.Ordinal)
                   where at >= 0
                   select new PanelRow(item.Title, "", item.Id, at, 3, 1),
            ];
        }));
    });

    private static string Titles(Window window, PanelContribution panel) =>
        string.Join(',', (window.Workspace.RowsOf(panel, window.Desk.Document) ?? []).Select(row => row.Title));

    [Test]
    public async Task A_list_reads_every_document_outside_Trash_follows_saves_and_opens_the_place()
    {
        using var window = new Window();
        window.Type("Then Ada came.");
        var scene = window.Desk.Document!.Value;
        var other = window.Workspace.CreateDocument("Other");
        var gone = window.Workspace.CreateDocument("Gone");
        window.Desk.Select(gone);
        window.Type("Ada left.");
        window.Desk.Select(other);
        await window.Workspace.FlushAsync();
        window.Desk.Report(await window.Workspace.TrashAsync(gone));
        IPluginContext? context = null;
        await Assert.That(await window.Workspace.Modules.ActivateAsync(Mentions(c => context = c))).IsTrue();
        var panel = window.Workspace.Modules.Panels.Single();

        await Eventually.IsAsync(() => Titles(window, panel), "Ada,Scene 1");
        var read = context!.ReadProject();
        await Assert.That(read.Items.Select(item => item.Title)).IsEquivalentTo(new[] { "Chapter 1", "Scene 1", "Other" });
        await Assert.That((read.ManuscriptId, read.Markdown(gone))).IsEqualTo((window.Workspace.ManuscriptId, ""));

        window.Type("Ada again.");
        await window.Workspace.FlushAsync();
        await Eventually.IsAsync(() => Titles(window, panel), "Ada,Scene 1,Other");
        await Assert.That(read.Markdown(other)).IsEqualTo("");

        using var library = new LibraryView(window.Desk);
        library.OpenRow(window.Workspace.RowsOf(panel, other)!.Single(row => row.Opens == scene));
        await Assert.That(window.Desk.Document).IsEqualTo(scene);
        await Assert.That(window.Desk.Left!.Range).IsEqualTo((5, 8));
        library.ModuleSections();
        await Assert.That(window.Desk.Folds.Titles).Contains("Ada");

        await window.Workspace.Modules.DisableAsync(Id);
        await Assert.That(window.Workspace.Modules.Panels).IsEmpty();
    }

    [Test]
    public async Task A_row_that_points_nowhere_does_no_harm()
    {
        using var window = new Window();
        window.Type("A \U0001F600 b");
        using var library = new LibraryView(window.Desk);
        var scene = window.Desk.Document!.Value;
        var before = window.Desk.Left!.Range;

        library.OpenRow(new("Heading"));
        foreach (var (start, length) in new[] { (-1, 2), (0, 99), (int.MaxValue, int.MaxValue), (3, 1), (2, 1) })
        {
            library.OpenRow(new("Bad", "", scene, start, length));
            await Assert.That(window.Desk.Left!.Range).IsEqualTo(before);
        }

        library.OpenRow(new("Nobody", "", Guid.NewGuid()));
        await Assert.That(window.Desk.Document).IsEqualTo(scene);
        await Assert.That(window.Desk.Message).Contains("not there");
    }

    [Test]
    public async Task A_list_is_made_again_when_its_module_asks_and_is_not_made_forever()
    {
        using var window = new Window();
        var made = 0;
        IPluginContext? context = null;
        await window.Workspace.Modules.ActivateAsync(new Sample(c =>
        {
            context = c;
            c.AddPanel(new(Id, "Count", _ =>
            {
                c.Refresh();
                return [new($"{Interlocked.Increment(ref made)}")];
            }));
        }));
        var panel = window.Workspace.Modules.Panels.Single();
        await Eventually.IsAsync(() => Titles(window, panel), "1");
        Titles(window, panel);
        await Task.Delay(100);
        await Assert.That(Titles(window, panel)).IsEqualTo("1");

        context!.Refresh();
        await Eventually.IsAsync(() => Titles(window, panel), "2");
    }

    [Test]
    public async Task A_long_list_is_cut_and_a_broken_one_turns_its_module_off_with_a_reason()
    {
        using var window = new Window();
        var broken = false;
        IPluginContext? context = null;
        await window.Workspace.Modules.ActivateAsync(new Sample(c =>
        {
            context = c;
            c.AddPanel(new(Id, "Many", _ => broken ? [new(null!)] : [.. Enumerable.Range(0, 5000).Select(i => new PanelRow($"{i}"))]));
        }));
        var panel = window.Workspace.Modules.Panels.Single();
        await Eventually.IsAsync(() => window.Workspace.RowsOf(panel, null)?.Count, Workspace.PanelRows + 1);

        broken = true;
        for (var i = 0; i < 3; i++)
        {
            context!.Refresh();
            var revision = i + 1;
            await Eventually.TrueAsync(() =>
            {
                window.Workspace.RowsOf(panel, null);
                return window.Workspace.Modules.Failures.SingleOrDefault()?.Count == revision;
            });
        }

        await Eventually.TrueAsync(() => window.Workspace.Modules.Active.Count == 0);
        await Eventually.TrueAsync(() => window.Desk.Message.Contains("turned off", StringComparison.Ordinal));
        await Assert.That(window.Workspace.ModuleProblem(Id)).Contains("3 times").And.Contains("off until");
    }

    [Test]
    public async Task Safe_mode_opens_with_modules_off_and_they_are_back_without_it()
    {
        using var window = new Window();
        await window.Workspace.EnableModuleAsync(ReadingTimeModule.Id);
        window.Launcher.SafeMode = true;
        await window.ReopenAsync();

        await Assert.That(window.Workspace.Modules.Active).IsEmpty();
        await Assert.That(window.Desk.Message).Contains("Safe mode");
        using (var library = new LibraryView(window.Desk))
        {
            await library.ToggleAsync(ReadingTimeModule.Id);
            await Assert.That(window.Desk.Message).Contains("start screen");
            new ModulesView(library, window.Desk, () => { }).View("en", () => { });
        }

        window.Type("Still written.");
        window.Launcher.SafeMode = false;
        await window.ReopenAsync();
        await Assert.That(window.Workspace.Modules.Active).IsEquivalentTo(new[] { ReadingTimeModule.Id });
        await Assert.That(window.Workspace.Current(window.Desk.Document!.Value)).IsEqualTo("Still written.");
    }

    [Test]
    public async Task A_module_whose_clean_up_fails_does_not_keep_the_project_open()
    {
        using var window = new Window();
        await window.Workspace.Modules.ActivateAsync(new Sample(c => c.Lifetime.Register(() => throw new InvalidOperationException())));
        window.Type("Kept.");

        await window.ReopenAsync();

        await Assert.That(window.Workspace.Current(window.Desk.Document!.Value)).IsEqualTo("Kept.");
    }
}
