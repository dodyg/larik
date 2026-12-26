using Goo;
using Goo.Embedding;
using Larik.Desktop;
using Larik.Plugin.Abstractions;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>The help of the app and of its modules, on a page of its own.</summary>
[NotInParallel]
public sealed class HelpTests
{
    private sealed class Reader : AccessibilityAdapter
    {
        public AccessibilityTree? Tree { get; private set; }

        public void Update(AccessibilityTree tree) => Tree = tree;
    }

    /// <summary>The whole window without a display, found and pressed by the names a screen reader gets.</summary>
    internal sealed class Host : EmbeddedWindowHost
    {
        private readonly Reader reader = new();

        public Host(Launcher launcher)
        {
            AccessibilityAdapter = reader;
            _ = new Goo.Window { Root = new WorkspaceWindow(launcher) }.Attach(this);
            Resize(1200, 900, 1200, 900);
            SetFocused(true);
            Frame();
        }

        public void Frame()
        {
            RenderFrame(TimeSpan.FromSeconds(1.0 / 60));
            RenderFrame(TimeSpan.FromSeconds(1.0 / 60));
        }

        private static IEnumerable<AccessibilityNode> Under(AccessibilityNode node) => node.Children.SelectMany(Under).Prepend(node);

        private AccessibilityNode? Find(string name) =>
            Under(reader.Tree!.Root!).FirstOrDefault(n =>
                n.Name?.StartsWith(name, StringComparison.Ordinal) == true || n.Value?.StartsWith(name, StringComparison.Ordinal) == true);

        public bool Shows(string name) => Find(name) is not null;

        /// <summary>How many things are named exactly so.</summary>
        public int Count(string name) => Under(reader.Tree!.Root!).Count(n => n.Name == name || n.Value == name);

        public double WidthOf(string name) => Find(name)!.Bounds.Width;

        public void Press(string name)
        {
            var place = Find(name)!.Bounds;
            var (x, y) = (place.X + (place.Width / 2), place.Y + (place.Height / 2));
            Input.PointerPress(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 1);
            Input.PointerRelease(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 0);
            Frame();
        }

        public void Type(string text)
        {
            if (!Input.CommitText(text))
            {
                throw new InvalidOperationException("The text is not focused.");
            }

            Frame();
        }

        public void Key(Goo.Key key, KeyModifiers modifiers = default)
        {
            Input.KeyPress(key, modifiers);
            Input.KeyRelease(key, modifiers);
            Frame();
        }

        protected override void RequestFrame()
        {
        }
    }

    private sealed class Guide(params HelpTopic[] topics) : ILarikPlugin
    {
        public PluginDescriptor Descriptor { get; } = new("org.example.tides", new Version(1, 0), 1, 1) { Help = topics };

        public ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation) => ValueTask.CompletedTask;

        public ValueTask DeactivateAsync() => ValueTask.CompletedTask;
    }

    private static HelpView View(Window window) => new(() => HelpTopics.All(new Keymap(), window.Workspace), () => { });

    [Test]
    public async Task Every_module_is_explained_also_while_it_is_off()
    {
        using var window = new Window();
        var help = View(window);

        foreach (var (id, name) in BundledModule.All)
        {
            await Assert.That(window.Workspace.IsOn(id)).IsFalse();
            help.Open(id);
            await Assert.That(help.Current.Title).IsEqualTo(name);
            await Assert.That(help.Current.Markdown.Length).IsGreaterThan(100);
            await Assert.That(help.Current.State).StartsWith("Off");
            // The rules of the host hold for it too.
            await Assert.That(await window.Workspace.EnableModuleAsync(id)).IsTrue();
            await Assert.That(help.Current.State).StartsWith("On");
        }
    }

    [Test]
    public async Task Another_module_adds_its_topics_and_takes_them_with_it()
    {
        using var window = new Window();
        var help = View(window);
        await window.Workspace.Modules.ActivateAsync(new Guide(
            new("Tide tables", "Shows **high water**."), new("Harbours", "Names of places.")));

        help.Query = "high water";
        await Assert.That(help.Found.Select(p => p.Title)).IsEquivalentTo(new[] { "Tide tables" });
        help.Query = "";
        await Assert.That(help.Found.Count(p => p.ModuleId == "org.example.tides")).IsEqualTo(2);
        help.Open("org.example.tides");
        await Assert.That(help.Current.Title).IsEqualTo("Tide tables");

        await window.Workspace.Modules.DisableAsync("org.example.tides");
        await Assert.That(help.Found.Count(p => p.ModuleId == "org.example.tides")).IsEqualTo(0);
        await Assert.That(help.Current.ModuleId).IsNull();
    }

    [Test]
    public async Task The_shortcuts_are_the_ones_the_writer_chose()
    {
        using var window = new Window();
        var keys = new Keymap(new Dictionary<string, string> { ["quickOpen"] = "Ctrl+Alt+O" });
        var pages = HelpTopics.All(keys, window.Workspace);

        var shortcuts = pages.Single(p => p.Title == "Keyboard shortcuts").Markdown;
        foreach (var command in Keymap.Commands)
        {
            await Assert.That(shortcuts).Contains($"| {UiText.Get("en", command)} | {keys[command]} |");
        }

        await Assert.That(pages.Where(p => p.Markdown.Contains("Ctrl+P", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(pages.Select(p => p.Key).Distinct().Count()).IsEqualTo(pages.Count);
    }

    [Test]
    public async Task Search_ignores_case_and_accents_and_puts_titles_first()
    {
        using var window = new Window();
        var help = View(window);

        help.Query = "BÁCKUPS";
        await Assert.That(help.Found[0].Title).IsEqualTo("Backups");
        await Assert.That(help.Found.Count).IsGreaterThan(1);
        help.Query = "zzz nothing";
        await Assert.That(help.Found).IsEmpty();
        help.Choose();
        await Assert.That(help.Current.Title).IsNotEmpty();
    }

    [Test]
    public async Task The_page_opens_by_key_and_button_and_leads_back_to_where_the_writer_was()
    {
        using var window = new Window();
        using var host = new Host(window.Launcher);
        host.Press("Board");
        await Assert.That(host.Shows("New card")).IsTrue();
        host.Press("Help (F1)");
        await Assert.That(host.Shows("Keyboard shortcuts")).IsTrue();
        await Assert.That(host.Shows("New card")).IsFalse();
        // The box to search in has the focus, so the key works at once.
        host.Key(Goo.Key.F1);
        await Assert.That(host.Shows("New card")).IsTrue();

        host.Press("Help (F1)");
        host.Key(Goo.Key.Escape);
        await Assert.That(host.Shows("New card")).IsTrue();

        host.Press("Help (F1)");
        host.Press("Write");
        await Assert.That(host.Shows("Keyboard shortcuts")).IsFalse();
        await Assert.That(host.Shows("Side panel")).IsTrue();
    }

    [Test]
    public async Task A_document_chosen_in_the_binder_is_shown_instead_of_the_help()
    {
        using var window = new Window();
        window.Workspace.CreateDocument("Second");
        using var host = new Host(window.Launcher);
        host.Press("Help (F1)");
        window.Desk.Select(window.Node("Second"));
        host.Frame();
        await Assert.That(host.Shows("Side panel")).IsTrue();
        await Assert.That(host.Shows("Keyboard shortcuts")).IsFalse();
    }

    [Test]
    public async Task A_module_is_explained_from_its_switch()
    {
        using var window = new Window();
        using var host = new Host(window.Launcher);
        window.Desk.Pane!.Handle.Focus();
        host.Frame();
        host.Key(Goo.Key.U, KeyModifiers.Ctrl | KeyModifiers.Shift);
        host.Press("Help on Reading time");
        await Assert.That(host.Shows("Keyboard shortcuts")).IsTrue();
        await Assert.That(host.Shows("Adds a reading time")).IsTrue();
        // A line of text takes the width of the page. In a column of its own it would be a letter wide.
        await Assert.That(host.WidthOf("Adds a reading time")).IsGreaterThan(400);
        // Back to the switches, not to the text.
        host.Key(Goo.Key.F1);
        await Assert.That(host.Shows("Search the modules")).IsTrue();
    }

    [Test]
    public async Task The_start_screen_has_the_help_too()
    {
        using var window = new Window();
        await window.Launcher.CloseAsync();
        using var host = new Host(window.Launcher);
        host.Press("Help");
        await Assert.That(host.Shows("Keyboard shortcuts")).IsTrue();
        host.Press("Close the help");
        await Assert.That(host.Shows("Open a project folder")).IsTrue();
    }

    [Test]
    public async Task Help_that_cannot_be_drawn_is_shown_as_it_is_written()
    {
        // Nested deeper than the parser goes.
        var lines = HelpView.Lines(new string('>', 5000) + " deep");
        await Assert.That(lines).IsNotEmpty();
    }
}
