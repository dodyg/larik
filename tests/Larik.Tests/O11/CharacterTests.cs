using Larik.Desktop;
using Larik.Plugin.Abstractions;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.O11;

/// <summary>Characters as documents, and the list of where they are named.</summary>
public sealed class CharacterTests
{
    private static async Task<Window> OpenAsync()
    {
        var window = new Window();
        await Assert.That(await window.Workspace.EnableModuleAsync(CharactersModule.Id)).IsTrue();
        return window;
    }

    private static async Task MakeAsync(Window window, string name)
    {
        var actions = window.Desk.Actions;
        actions.Menu().Single(item => item.Label == "New character\u2026").OnClick!();
        actions.MadeName = name;
        await actions.MakeAsync();
    }

    private static string List(Window window) => string.Join('|', (window.Workspace.RowsOf(
        window.Workspace.Modules.Panels.Single(), window.Desk.Document) ?? []).Select(r => new string('>', r.Level) + r.Title + (r.Level > 0 ? $" {r.Note}" : "")));

    private static string Found(string text, params string[] names)
    {
        var owners = names.ToDictionary(_ => Guid.NewGuid());
        return string.Join(' ', new NameFinder(owners.Select(o => (o.Value, o.Key))).Find(text).Select(f => $"{owners[f.Owner]}@{f.Start}"));
    }

    [Test]
    public async Task A_new_character_is_a_document_in_Research_that_opens_and_one_undo_takes_back()
    {
        using var window = await OpenAsync();
        var before = window.Workspace.Nodes.Count;

        await MakeAsync(window, " Ada Lovelace ");

        var ada = window.Node("Ada Lovelace");
        var folder = window.Workspace.Nodes.Single(n => n.Title == "Characters");
        await Assert.That(folder.ParentId).IsEqualTo(window.Workspace.ResearchId);
        await Assert.That(window.Workspace.Nodes.Single(n => n.NodeId == ada).ParentId).IsEqualTo(folder.NodeId);
        await Assert.That((window.Desk.Document, window.Desk.Actions.Making)).IsEqualTo((ada, null));
        await Assert.That(window.Workspace.Current(ada)).StartsWith("---\naliases: Ada\n---\n## Role");

        // What undo takes back goes to Trash, like everything else that is removed.
        await new CommandBar(window.Desk, window.Launcher).UndoAsync();
        var trash = window.Workspace.TrashId;
        await Assert.That(window.Desk.Message).IsEqualTo("Undid: New character Ada Lovelace.");
        await Assert.That(window.Workspace.Nodes.Count(n => n.ParentId == trash)).IsEqualTo(window.Workspace.Nodes.Count - before);

        await MakeAsync(window, "Ben");
        await MakeAsync(window, "Cy");
        await Assert.That(window.Workspace.Nodes.Count(n => n.Title == "Characters" && n.ParentId == window.Workspace.ResearchId)).IsEqualTo(1);
        await Assert.That(window.Workspace.Current(window.Node("Ben"))).StartsWith("## Role");
    }

    [Test]
    public async Task A_name_that_cannot_be_used_adds_nothing_and_stays_in_the_box()
    {
        using var window = await OpenAsync();
        await MakeAsync(window, "Ada");
        var before = window.Workspace.Nodes.Count;
        foreach (var (name, why) in new[] { ("", "name"), ("two\nlines", "one short line"), ("ada", "already"), (new string('x', 201), "short line") })
        {
            await MakeAsync(window, name);
            await Assert.That((window.Desk.Actions.Making is null, window.Desk.Actions.MadeName)).IsEqualTo((false, name));
            await Assert.That(window.Desk.Message).Contains(why);
            window.Desk.Actions.Dialog();
        }

        window.Desk.Actions.StopMaking();
        await window.Desk.Actions.MakeAsync();
        await Assert.That(window.Workspace.Nodes.Count).IsEqualTo(before);
        await MakeAsync(window, new string('y', 200));
        await Assert.That(window.Workspace.Nodes.Count).IsEqualTo(before + 1);
    }

    [Test]
    public async Task The_list_follows_the_scene_the_character_and_its_other_names()
    {
        using var window = await OpenAsync();
        var scene = window.Desk.Document!.Value;
        window.Type("Ada met Ben. Adamant, Ada left.");
        var second = window.Workspace.CreateDocument("Second");
        window.Desk.Select(second);
        window.Type("---\ncharacters: Ben\n---\nShe waited for the countess.");
        await Eventually.IsAsync(() => List(window), "No characters yet");
        await MakeAsync(window, "Ada Lovelace");
        await MakeAsync(window, "Ben");

        // A scene can name in a private field whom its text only calls she.
        await Eventually.IsAsync(() => List(window), "Ben is in 2 scenes|>Scene 1 once|>Second once|All characters|>Ada Lovelace 1 scene|>Ben 2 scenes");
        window.Desk.Select(scene);
        await Eventually.IsAsync(() => List(window), "In this scene|>Ada Lovelace 2 times|>Ben once|All characters|>Ada Lovelace 1 scene|>Ben 2 scenes");

        var ada = window.Node("Ada Lovelace");
        window.Desk.Select(ada);
        var sheet = window.Workspace.Current(ada);
        window.Desk.Left!.Buffer.Patch(sheet.IndexOf("Ada", StringComparison.Ordinal), 3, "\"Ada, the countess\"");
        await window.Workspace.FlushAsync();
        await Eventually.IsAsync(() => List(window), "Ada Lovelace is in 2 scenes|>Scene 1 2 times|>Second once|All characters|>Ada Lovelace 2 scenes|>Ben 2 scenes");

        using var library = new LibraryView(window.Desk);
        library.ModuleSections();
        var row = window.Workspace.RowsOf(window.Workspace.Modules.Panels.Single(), ada)!.Single(r => r.Opens == second);
        library.OpenRow(row);
        var (start, end) = window.Desk.Left!.Range;
        await Assert.That(window.Workspace.Current(second)[start..end]).IsEqualTo("the countess");
    }

    [Test]
    public async Task Names_are_whole_words_and_the_longest_counts()
    {
        await Assert.That(Found("Ada's ada Adam, \u201CAda\u201D Ada\U0001F600 xAda Ada1", "Ada")).IsEqualTo("Ada@0 Ada@17 Ada@22");
        await Assert.That(Found("Ada Byron and Ada", "Ada", "Ada Byron")).IsEqualTo("Ada Byron@0 Ada@14");
        await Assert.That(Found("Ada Byrons", "Ada", "Ada Byron")).IsEqualTo("Ada@0");
        await Assert.That(Found("Zo\u00eb Zo\u00ebs O'Brien. (J.)", "Zo\u00eb", "O'Brien", "J.")).IsEqualTo("Zo\u00eb@0 O'Brien@9 J.@19");
        await Assert.That(Found("\u592a\u90ce\u306f\u8d70\u3063\u305f", "\u592a\u90ce")).IsEqualTo("\u592a\u90ce@0");
        foreach (var (name, alias) in new[]
        {
            ("Ada", null), ("Ada Lovelace", "Ada"), ("Mr. Darcy", "Darcy"), ("The Old King", null), ("  ", null), ("Byron, Ada", null),
        })
        {
            await Assert.That(CharactersModule.ShortName(name)).IsEqualTo(alias);
        }
    }

    [Test]
    public async Task A_maker_can_only_add()
    {
        using var window = new Window();
        var scene = window.Desk.Document!.Value;
        window.Type("Mine.");
        await window.Workspace.FlushAsync();
        await window.Workspace.Modules.ActivateAsync(new Greedy(name => new("New", [new AddItem(Guid.NewGuid(), window.Workspace.ResearchId, false, name), new RenameItem(scene, "Taken")])));
        var staged = await window.Workspace.StageMakingAsync(Greedy.Id, "X");
        await Assert.That(staged.Problem).Contains("more than");
        await Assert.That(await window.Workspace.ApplyProposalAsync(staged)).IsNotEqualTo(Larik.Contracts.Rejection.None);
        await window.Workspace.Modules.DisableAsync(Greedy.Id);
        await window.Workspace.Modules.ActivateAsync(new Greedy(_ => new("New", [new ReplaceText(scene, "Theirs.")])));
        await Assert.That((await window.Workspace.StageMakingAsync(Greedy.Id, "X")).Problem).IsNotNull();
        await Assert.That(window.Workspace.Current(scene)).IsEqualTo("Mine.");
    }

    private sealed class Greedy(Func<string, Proposal> make) : ILarikPlugin
    {
        public const string Id = "dev.larik.tests.greedy";

        public PluginDescriptor Descriptor { get; } = new(Id, new Version(1, 0), 1, 1);

        public ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation)
        {
            context.AddMaker(new(Id, "Greedy", "Name", make));
            return ValueTask.CompletedTask;
        }

        public ValueTask DeactivateAsync() => ValueTask.CompletedTask;
    }

    [Test]
    public async Task A_long_novel_with_many_characters_is_listed_quickly_and_the_documents_stay_without_the_module()
    {
        using var window = await OpenAsync();
        var line = string.Concat(Enumerable.Range(0, 100).Select(i => $"Then Name{i} went along the unpaved road with Name{i + 1} all day. "));
        for (var i = 0; i < 120; i++)
        {
            window.Desk.Select(window.Workspace.CreateDocument($"Long {i}"));
            window.Type(line);
        }

        for (var i = 0; i < 40; i++)
        {
            await MakeAsync(window, $"Name{i} Surname");
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Eventually.TrueAsync(() => List(window).EndsWith(">Name39 Surname 120 scenes", StringComparison.Ordinal));
        Console.WriteLine($"{line.Length * 120} characters, 40 names: {clock.Elapsed}");
        await window.Workspace.DisableModuleAsync(CharactersModule.Id);
        await Assert.That(window.Workspace.Current(window.Node("Name3 Surname"))).Contains("## Role");
    }
}
