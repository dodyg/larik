using Larik.Contracts;
using Larik.Desktop;
using Larik.Plugin.Abstractions;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.O11;

/// <summary>Point of view, plot lines and story time of scenes, and the outline by them.</summary>
public sealed class ScenePlanTests
{
    private static async Task<Window> OpenAsync()
    {
        var window = new Window();
        await Assert.That(await window.Workspace.EnableModuleAsync(ScenePlanModule.Id)).IsTrue();
        return window;
    }

    private static FieldContribution Field(Window window, string key) => window.Workspace.Modules.Fields.Single(f => f.Key == key);

    private static bool Set(Window window, string key, params string[] values) => window.Desk.Inspector!.SetField(key, values);

    private static Guid Scene(Window window, string title, string source)
    {
        var id = window.Workspace.CreateDocument(title);
        window.Workspace.Replace(id, source);
        return id;
    }

    private static string Shown(Window window, OutlineChoice choice) =>
        string.Join('|', choice.Apply(window.Workspace).Select(r => new string('>', r.Level - 1) + r.Title));

    [Test]
    public async Task Fields_are_private_text_of_the_scene_that_one_undo_takes_back()
    {
        using var window = await OpenAsync();
        var scene = window.Desk.Document!.Value;
        window.Type("It rained.\n");

        await Assert.That(Set(window, "pov", "Ada")).IsTrue();
        await Assert.That(window.Workspace.Current(scene)).IsEqualTo("---\npov: Ada\n---\nIt rained.\n");
        await Assert.That(Set(window, "plot", "The theft")).IsTrue();
        await Assert.That(Set(window, "plot", "The theft", "Harbour: night, Sea")).IsTrue();
        await Assert.That(Set(window, "when", "1912-04-14")).IsTrue();
        await Assert.That(window.Workspace.FieldValues(scene, Field(window, "plot"))).IsEquivalentTo(new[] { "The theft", "Harbour: night", "Sea" });
        await Assert.That(window.Workspace.FieldValues(scene, Field(window, "when"))).IsEquivalentTo(new[] { "1912-04-14" });

        await new CommandBar(window.Desk, window.Launcher).UndoAsync();
        await Assert.That(window.Workspace.FieldValues(scene, Field(window, "when"))).IsEmpty();
        await Assert.That(Set(window, "when")).IsTrue();
        await Assert.That(Set(window, "plot")).IsTrue();
        await Assert.That(Set(window, "pov")).IsTrue();
        await Assert.That(window.Workspace.Current(scene)).IsEqualTo("It rained.\n");

        Set(window, "pov", "Ada");
        await window.Workspace.FlushAsync();
        var path = Path.Combine(window.Root, "book.md");
        await window.Workspace.ExportMarkdownAsync(path, new HashSet<Guid>(), confirmedReplace: false);
        await Assert.That(File.ReadAllText(path)).DoesNotContain("pov");
    }

    [Test]
    public async Task A_header_that_cannot_be_read_is_left_alone_and_says_so()
    {
        using var window = await OpenAsync();
        const string source = "---\npov: Ada\npov: Ben\n---\nText.\n";
        window.Type(source);

        await Assert.That(Set(window, "pov", "Cy")).IsFalse();

        await Assert.That(window.Desk.Inspector!.Message).IsNotEmpty();
        await Assert.That(window.Workspace.Current(window.Desk.Document!.Value)).IsEqualTo(source);
    }

    [Test]
    public async Task Known_values_are_those_in_use_and_the_characters_of_the_project()
    {
        using var window = await OpenAsync();
        await window.Workspace.EnableModuleAsync(CharactersModule.Id);
        window.Desk.Actions.StartMaking(window.Workspace.Modules.Makers.Single());
        window.Desk.Actions.MadeName = "Ben";
        await window.Desk.Actions.MakeAsync();
        Scene(window, "Two", "---\npov: Ada\nplot: The theft, The harbour\n---\nText.\n");
        await window.Workspace.FlushAsync();

        await Eventually.IsAsync(() => string.Join('|', window.Workspace.KnownValues(Field(window, "pov"))), "Ada|Ben");
        await Assert.That(window.Workspace.KnownValues(Field(window, "plot"))).IsEquivalentTo(new[] { "The harbour", "The theft" });
        await Assert.That(window.Workspace.KnownValues(Field(window, "when"))).IsEmpty();
    }

    [Test]
    public async Task The_outline_shows_the_scenes_of_one_value_inside_their_folders_or_all_in_story_order()
    {
        using var window = await OpenAsync();
        window.Type("---\npov: Ada\nwhen: Day 12\n---\nOne two three.\n");
        Scene(window, "B", "---\npov: Ben\nplot: [Theft, Sea]\nwhen: Day 3\n---\nOne two.\n");
        Scene(window, "C", "---\npov: Ada\nplot: Sea\nwhen: Day 3\n---\nOne.\n");
        Scene(window, "D", "No plan.\n");
        var choice = new OutlineChoice();
        await Assert.That(Shown(window, choice)).IsEqualTo("Chapter 1|>Scene 1|B|C|D");

        choice.Choose("pov", "Ada");
        await Assert.That(Shown(window, choice)).IsEqualTo("Chapter 1|>Scene 1|C");
        choice.Choose("plot", "Sea");
        await Assert.That(Shown(window, choice)).IsEqualTo("C");
        choice.Choose("pov", null);
        await Assert.That(Shown(window, choice)).IsEqualTo("B|C");
        choice.Choose("plot", OutlineChoice.Missing);
        await Assert.That(Shown(window, choice)).IsEqualTo("Chapter 1|>Scene 1|D");

        // Numbers count as numbers, equal times keep the order of the binder, and scenes without one come last.
        choice.Choose("plot", null);
        choice.OrderBy = "when";
        await Assert.That(Shown(window, choice)).IsEqualTo("B|C|Scene 1|D");
        OutlineView.Build(window.Workspace, () => { }, choice, _ => { });

        // What a module that is off had chosen has no effect.
        choice.Choose("pov", "Ada");
        await window.Workspace.DisableModuleAsync(ScenePlanModule.Id);
        await Assert.That(Shown(window, choice)).IsEqualTo("Chapter 1|>Scene 1|B|C|D");
        OutlineView.Build(window.Workspace, () => { }, choice, _ => { });
    }

    [Test]
    public async Task A_scene_has_locations_that_are_offered_again_and_filter_the_outline()
    {
        using var window = await OpenAsync();
        window.Type("Text.\n");
        var scene = window.Desk.Document!.Value;

        await Assert.That(Set(window, "location", "Harbour", "Attic")).IsTrue();
        Scene(window, "B", "---\nlocation: Harbour\n---\nText.\n");
        await Assert.That(window.Workspace.FieldValues(scene, Field(window, "location"))).IsEquivalentTo(new[] { "Harbour", "Attic" });
        await Assert.That(string.Join('|', window.Workspace.KnownValues(Field(window, "location")))).IsEqualTo("Attic|Harbour");

        var choice = new OutlineChoice();
        choice.Choose("location", "Attic");
        await Assert.That(Shown(window, choice)).IsEqualTo("Chapter 1|>Scene 1");
    }

    [Test]
    [Arguments("1912-04-14", "1912-04-15", -1)]
    [Arguments("1912-4-14", "1912-04-14", 0)]
    [Arguments("1912-04-14", "1912-04-14 09:30", -1)]
    [Arguments("Day 3", "day 12", -1)]
    [Arguments("Year 99999999999999999999999", "Year 100000000000000000000000", -1)]
    [Arguments("\u0627\u0644\u064a\u0648\u0645 \u0663", "\u0627\u0644\u064a\u0648\u0645 \u0661\u0662", -1)]
    public async Task Times_are_compared_with_their_numbers_as_numbers(string first, string second, int order)
    {
        await Assert.That(Math.Sign(StoryOrder.Compare(first, second))).IsEqualTo(order);
        await Assert.That(Math.Sign(StoryOrder.Compare(second, first))).IsEqualTo(-order);
    }

    [Test]
    public async Task The_boxes_are_there_for_scenes_only()
    {
        using var window = await OpenAsync();
        window.Type("---\npov: Ada\nmood: calm\n---\nText.\n");
        await Assert.That(PlannedFields.For(window.Desk).Count).IsEqualTo(1);
        await Assert.That(window.Desk.Inspector!.Elsewhere).IsEquivalentTo(new[] { "pov", "plot", "location", "when" });
        window.Workspace.Move(window.Desk.Document!.Value, window.Workspace.ResearchId, 0);
        await Assert.That(PlannedFields.For(window.Desk).Count).IsEqualTo(0);
        await Assert.That(window.Desk.Inspector!.Elsewhere).IsEmpty();
    }

    [Test]
    public async Task A_long_novel_is_filtered_and_ordered_quickly()
    {
        using var window = await OpenAsync();
        var words = string.Concat(Enumerable.Repeat("She walked along the harbour wall and back. ", 100));
        for (var i = 0; i < 150; i++)
        {
            Scene(window, $"S{i}", $"---\npov: P{i % 5}\nplot: [L{i % 3}, L{i % 7}]\nwhen: Day {150 - i}\n---\n{words}\n");
        }

        var choice = new OutlineChoice { OrderBy = "when" };
        choice.Choose("pov", "P1");
        choice.Apply(window.Workspace);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var rows = choice.Apply(window.Workspace);
        OutlineView.Build(window.Workspace, () => { }, choice, _ => { });
        await Assert.That(rows.Count).IsEqualTo(30);
        await Assert.That(rows[0].Title).IsEqualTo("S146");
        await Assert.That(clock.ElapsedMilliseconds).IsLessThan(500);
    }
}
