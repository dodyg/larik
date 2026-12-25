using Goo;
using Goo.Embedding;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>The buttons over the text, pressed in the whole window as a screen reader finds them.</summary>
[NotInParallel]
public sealed class HeaderTests
{
    static HeaderTests() => Goo.Application.Renderer = RendererPreference.Software;

    private sealed class Reader : AccessibilityAdapter
    {
        public AccessibilityTree? Tree { get; private set; }

        public void Update(AccessibilityTree tree) => Tree = tree;
    }

    private sealed class Host : EmbeddedWindowHost
    {
        private readonly Reader reader = new();

        public Host(Window window)
        {
            AccessibilityAdapter = reader;
            _ = new Goo.Window { Root = new WorkspaceWindow(window.Launcher) }.Attach(this);
            Resize(1200, 800, 1200, 800);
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
            Under(reader.Tree!.Root!).FirstOrDefault(n => n.Name?.StartsWith(name, StringComparison.Ordinal) == true);

        public bool Shows(string name) => Find(name) is not null;

        public void Press(string name, double? down = null)
        {
            var place = Find(name)!.Bounds;
            var (x, y) = (place.X + (place.Width / 2), place.Y + (down ?? place.Height / 2));
            Input.PointerPress(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 1);
            Input.PointerRelease(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 0);
            Frame();
        }

        public void Key(Goo.Key key, KeyModifiers modifiers)
        {
            Input.KeyPress(key, modifiers);
            Input.KeyRelease(key, modifiers);
            Frame();
        }

        protected override void RequestFrame()
        {
        }
    }

    [Test]
    public async Task What_acts_on_the_written_text_shows_only_where_it_is_written()
    {
        using var window = new Window();
        using var host = new Host(window);
        string[] tools = ["Two views of the document", "Side panel", "Use the reading text settings"];
        foreach (var page in new[] { "Board", "Outline", "Read", "Write" })
        {
            host.Press(page);
            foreach (var tool in tools)
            {
                await Assert.That(host.Shows(tool)).IsEqualTo(page == "Write");
            }
        }
    }

    [Test]
    public async Task The_binder_hides_and_comes_back_by_button_and_key_on_every_page()
    {
        using var window = new Window();
        using var host = new Host(window);
        foreach (var page in new[] { "Write", "Board", "Outline", "Read" })
        {
            host.Press(page);
            await Assert.That(host.Shows("New folder")).IsTrue();
            host.Press("Hide the binder");
            await Assert.That(host.Shows("New folder")).IsFalse();
            host.Press("Show the binder");
            await Assert.That(host.Shows("New folder")).IsTrue();
        }

        host.Press("Write");
        host.Key(Goo.Key.B, KeyModifiers.Ctrl | KeyModifiers.Shift);
        await Assert.That(host.Shows("New folder")).IsFalse();
        // The text has the focus now, so the same key leads back.
        host.Key(Goo.Key.B, KeyModifiers.Ctrl | KeyModifiers.Shift);
        await Assert.That(host.Shows("New folder")).IsTrue();
    }

    [Test]
    public async Task The_menu_of_a_card_opens_while_the_binder_is_hidden()
    {
        using var window = new Window();
        window.Desk.Select(window.Node("Chapter 1"));
        using var host = new Host(window);
        host.Press("Board");
        host.Press("Hide the binder");
        // On its title, not in a box.
        host.Press("Scene 1", down: 20);
        host.Key(Goo.Key.F10, KeyModifiers.Shift);
        await Assert.That(host.Shows("Move to Trash")).IsTrue();
    }
}
