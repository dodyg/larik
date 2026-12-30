using Goo;
using Goo.Embedding;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>The buttons over the text, pressed in the whole window as a screen reader finds them.</summary>
[NotInParallel]
public sealed class HeaderTests
{
    private sealed class Host : HeadlessScreen
    {
        public Host(Window window) : base(new WorkspaceWindow(window.Launcher))
        {
        }

        private AccessibilityNode? Find(string name) =>
            All.FirstOrDefault(n => n.Name?.StartsWith(name, StringComparison.Ordinal) == true);

        public bool Shows(string name) => Find(name) is not null;

        public void Press(string name, double? down = null)
        {
            var place = Find(name)!.Bounds;
            var (x, y) = (place.X + (place.Width / 2), place.Y + (down ?? place.Height / 2));
            Input.PointerPress(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 1);
            Input.PointerRelease(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 0);
            Frame();
        }
    }

    [Test]
    public async Task What_acts_on_the_written_text_shows_only_where_it_is_written()
    {
        using var window = new Window();
        using var host = new Host(window);
        string[] tools = ["Two views of the document", "Side panel", "Use the reading text settings"];
        foreach (var page in new[] { "Board", "Overview", "Read", "Write" })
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
        foreach (var page in new[] { "Write", "Board", "Overview", "Read" })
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
