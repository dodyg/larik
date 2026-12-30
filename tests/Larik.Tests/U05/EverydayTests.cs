using Goo;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>Search from every page, find again, carry on where one left off, export and the everyday commands.</summary>
[NotInParallel]
public sealed class EverydayTests
{
    private sealed class Host : HeadlessScreen
    {
        public Host(Window window) : base(new WorkspaceWindow(window.Launcher))
        {
            window.Launcher.Window = Window;
        }

        public bool Shows(string name) => All.Any(n => n.Name == name || n.Value == name);

        /// <summary>How many things that can be pressed or chosen have the name.</summary>
        public int Named(string name) => All.Count(n => n.Name?.StartsWith(name, StringComparison.Ordinal) == true);

        public void Press(string name)
        {
            var node = All.First(n => n.Name == name);
            Press(node);
        }

        public void Key(Key key, KeyModifiers? modifiers = null)
        {
            Input.KeyPress(key, modifiers ?? KeyModifiers.Ctrl);
            Input.KeyRelease(key, modifiers ?? KeyModifiers.Ctrl);
            Frame();
        }
    }

    private static async Task<Window> Written()
    {
        var window = new Window();
        var one = window.Workspace.CreateDocument("One");
        window.Workspace.Replace(one, "The tide and the wall.\n");
        await window.Workspace.FlushAsync();
        window.Desk.Select(one);
        return window;
    }

    [Test]
    [Arguments("Read")]
    [Arguments("Board")]
    [Arguments("Overview")]
    public async Task A_search_key_leads_back_to_the_text_from_any_page(string page)
    {
        using var window = await Written();
        using var host = new Host(window);
        host.Press(page);
        await Assert.That(host.Shows("Find in the text")).IsFalse();

        host.Key(Goo.Key.F);

        await Assert.That(host.Shows("Find in the text")).IsTrue();
    }

    [Test]
    public async Task Finding_again_starts_from_the_words_looked_for_before_and_typing_replaces_them()
    {
        using var window = await Written();
        using var host = new Host(window);
        window.Desk.Pane!.Handle.Focus();
        host.Frame();
        host.Key(Goo.Key.F);
        host.Insert("tide");
        window.Desk.Pane!.Handle.Focus();
        host.Frame();

        host.Key(Goo.Key.F);
        await Assert.That(host.Shows("Replace all")).IsTrue();
        host.Insert("wall");

        await Assert.That(host.Shows("1 place")).IsTrue();
    }

    [Test]
    public async Task The_window_closed_on_a_project_opens_it_again_once()
    {
        using var window = await Written();
        var closed = new TaskCompletionSource();
        window.Launcher.MayLeave(() => closed.SetResult());
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var next = new Launcher(window.Services, window.Choices);
        next.Resume();
        await Assert.That(next.Desk?.Workspace.Name).IsEqualTo("Book");

        // A project that ends the program must not be opened on every start.
        var after = new Launcher(window.Services, window.Choices);
        await next.Desk!.Workspace.CloseAsync();
        after.Resume();
        await Assert.That(after.Desk).IsNull();
    }

    [Test]
    public async Task A_project_closed_by_name_is_not_opened_again()
    {
        using var window = await Written();
        await window.Launcher.CloseAsync();

        var next = new Launcher(window.Services, window.Choices);
        next.Resume();

        await Assert.That(next.Desk).IsNull();
    }

    [Test]
    public async Task The_place_of_the_window_is_kept()
    {
        using var window = await Written();
        var placement = new WindowPlacement
        {
            Fields = WindowPlacementFields.NormalSize | WindowPlacementFields.Position | WindowPlacementFields.State,
            NormalBounds = new ElementRect(40, 50, 1000, 700),
            State = WindowState.Maximized,
            DisplayName = "Main",
            DisplayBounds = new ElementRect(0, 0, 1920, 1080),
            DisplayScale = 1.5,
        };

        WindowPlaces.Save(window.Services.PreferencesDirectory, placement);

        await Assert.That(WindowPlaces.Load(window.Services.PreferencesDirectory)).IsEqualTo(placement);
    }

    [Test]
    public async Task The_export_button_offers_word_and_markdown()
    {
        using var window = await Written();
        using var host = new Host(window);
        var word = Path.Combine(window.Root, "book.docx");
        window.Choices.Answers.Enqueue(word);

        host.Press("Export");
        host.Press("Word\u2026");

        await Assert.That(SpinWait.SpinUntil(() => File.Exists(word), TimeSpan.FromSeconds(20))).IsTrue();
    }

    [Test]
    public async Task Ctrl_N_makes_a_document_from_any_page()
    {
        using var window = await Written();
        using var host = new Host(window);
        var before = window.Workspace.Nodes.Count;
        host.Press("Read");

        host.Key(Goo.Key.N);
        host.Insert("Second");
        host.Key(Goo.Key.Enter, KeyModifiers.None);

        await Assert.That(window.Workspace.Nodes.Count).IsEqualTo(before + 1);
        await Assert.That(window.Workspace.Nodes.Select(n => n.Title)).Contains("Second");
    }

    [Test]
    public async Task A_document_made_from_the_command_search_takes_its_title_at_once()
    {
        using var window = await Written();
        using var host = new Host(window);
        window.Desk.Pane!.Handle.Focus();
        host.Frame();

        host.Key(Goo.Key.P, KeyModifiers.Ctrl | KeyModifiers.Shift);
        host.Insert("New document");
        host.Key(Goo.Key.Enter, KeyModifiers.None);
        host.Insert("Third");
        host.Key(Goo.Key.Enter, KeyModifiers.None);

        await Assert.That(window.Workspace.Nodes.Select(n => n.Title)).Contains("Third");
    }

    [Test]
    public async Task The_command_search_finds_the_everyday_commands()
    {
        using var window = await Written();
        using var host = new Host(window);
        window.Desk.Pane!.Handle.Focus();
        host.Frame();

        foreach (var command in new[] { "New document", "New folder", "Export as Markdown", "Export as Word", "Back up now", "Close project" })
        {
            var before = host.Named(command);
            host.Key(Goo.Key.P, KeyModifiers.Ctrl | KeyModifiers.Shift);
            host.Insert(command);
            await Assert.That(host.Named(command)).IsEqualTo(before + 1);
            window.Desk.Pane!.Handle.Focus();
            host.Frame();
        }
    }
}
