using Goo;
using Goo.Embedding;
using Larik.Contracts;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>Links and citations chosen in a list at the caret, used in the whole window by typing.</summary>
[NotInParallel]
public sealed class CaretListTests
{
    private sealed class Reader : AccessibilityAdapter
    {
        public AccessibilityTree? Tree { get; private set; }

        public void Update(AccessibilityTree tree) => Tree = tree;
    }

    private sealed class Host : EmbeddedWindowHost
    {
        private readonly Reader reader = new();
        private readonly Window window;

        public Host(Window window)
        {
            this.window = window;
            AccessibilityAdapter = reader;
            var shell = new Goo.Window { Root = new WorkspaceWindow(window.Launcher) };
            _ = shell.Attach(this);
            window.Launcher.Window = shell;
            Resize(1200, 800, 1200, 800);
            SetFocused(true);
            Frame();
        }

        public string Text => window.Workspace.Current(window.Desk.Document!.Value);

        public void Frame()
        {
            RenderFrame(TimeSpan.FromSeconds(1.0 / 60));
            RenderFrame(TimeSpan.FromSeconds(1.0 / 60));
        }

        private static IEnumerable<AccessibilityNode> Under(AccessibilityNode node) => node.Children.SelectMany(Under).Prepend(node);

        public bool Shows(string name) => Under(reader.Tree!.Root!).Any(n => n.Name == name);

        public void Write()
        {
            window.Desk.Pane!.Handle.Focus();
            Frame();
        }

        public void Press(string name)
        {
            var node = Under(reader.Tree!.Root!).First(n => n.Name == name);
            var (x, y) = (node.Bounds.X + (node.Bounds.Width / 2), node.Bounds.Y + (node.Bounds.Height / 2));
            Input.PointerPress(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 1);
            Input.PointerRelease(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 0);
            Frame();
        }

        public void Type(string text)
        {
            foreach (var letter in text)
            {
                if (!Input.CommitText(letter.ToString()))
                {
                    throw new InvalidOperationException("No text is focused.");
                }

                Frame();
            }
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

    private static async Task<(Window Window, string Link)> OpenAsync()
    {
        var window = new Window();
        var (idea, _) = window.Workspace.AddItem(window.Workspace.ResearchId, NodeKinds.Document, "Idea");
        var file = Path.Combine(window.Root, "sources.json");
        await File.WriteAllTextAsync(file, """
            [{"id":"lee2021","title":"Tides","author":[{"family":"Lee"}],"issued":{"date-parts":[[2021]]}},
             {"id":"tanaka2019","title":"Walls","author":[{"family":"Tanaka"}]}]
            """);
        await window.Workspace.ImportSourcesAsync(file);
        return (window, Larik.Application.Links.Markdown(idea, "Idea"));
    }

    [Test]
    public async Task Two_brackets_offer_documents_and_Enter_puts_the_link_in()
    {
        var (window, link) = await OpenAsync();
        using var owned = window;
        using var host = new Host(window);
        host.Write();

        host.Type("See [[ide");
        await Assert.That(host.Shows("Documents")).IsTrue();
        host.Key(Goo.Key.Enter);
        host.Type(".");

        await Assert.That(host.Text).IsEqualTo($"See {link}.");
        await Assert.That(host.Shows("Documents")).IsFalse();
    }

    [Test]
    public async Task A_bracket_and_at_offer_sources_by_author_and_more_than_one_can_be_cited()
    {
        var (window, _) = await OpenAsync();
        using var owned = window;
        using var host = new Host(window);
        host.Write();

        host.Type("Tides [@lee");
        await Assert.That(host.Shows("Sources")).IsTrue();
        host.Key(Goo.Key.Enter);
        await Assert.That(host.Text).IsEqualTo("Tides [@lee2021]");

        host.Type(" and [@lee2021; @wall");
        host.Key(Goo.Key.Tab);
        host.Type(".");
        await Assert.That(host.Text).IsEqualTo("Tides [@lee2021] and [@lee2021; @tanaka2019].");
    }

    [Test]
    public async Task Escape_and_a_backslash_leave_the_marks_as_typed()
    {
        var (window, _) = await OpenAsync();
        using var owned = window;
        using var host = new Host(window);
        host.Write();

        host.Type("\\[[ide");
        await Assert.That(host.Shows("Documents")).IsFalse();
        host.Type(" [[i");
        host.Key(Goo.Key.Escape);
        host.Type("d");

        await Assert.That(host.Shows("Documents")).IsFalse();
        await Assert.That(host.Text).IsEqualTo("\\[[ide [[id");
    }

    [Test]
    public async Task A_line_of_an_outline_offers_the_same()
    {
        var (window, link) = await OpenAsync();
        using var owned = window;
        window.Type("---\nview: outline\n---\n- one\n- two\n");
        using var host = new Host(window);
        host.Press("Line: one");

        host.Type(" [[ide");
        await Assert.That(host.Shows("Documents")).IsTrue();
        host.Key(Goo.Key.Enter);
        host.Type(" [@tan");
        await Assert.That(host.Shows("Sources")).IsTrue();
        host.Key(Goo.Key.Enter);
        host.Type("!");

        await Assert.That(host.Text).IsEqualTo($"---\nview: outline\n---\n- one {link} [@tanaka2019]!\n- two\n");
    }

    [Test]
    public async Task A_line_of_an_outline_offers_emoji_names()
    {
        var (window, _) = await OpenAsync();
        using var owned = window;
        window.Type("---\nview: outline\n---\n- one\n- two\n");
        using var host = new Host(window);
        host.Press("Line: one");

        host.Type(" :smile");
        await Assert.That(host.Shows("Emoji names")).IsTrue();
        host.Key(Goo.Key.Enter);
        host.Type("!");

        await Assert.That(host.Text).IsEqualTo("---\nview: outline\n---\n- one :smile:!\n- two\n");
        await Assert.That(host.Shows("Emoji names")).IsFalse();
    }
    [Test]
    public async Task A_note_of_an_outline_offers_the_same_and_the_list_takes_its_keys()
    {
        var (window, link) = await OpenAsync();
        using var owned = window;
        window.Type("---\nview: outline\n---\n- one\n  first\n  last\n");
        using var host = new Host(window);
        host.Press("Note of one");
        // To the end of the note, wherever the press landed.
        host.Key(Goo.Key.End, KeyModifiers.Ctrl);

        host.Type(" [[ide");
        await Assert.That(host.Shows("Documents")).IsTrue();
        host.Key(Goo.Key.Enter);
        host.Type(" [@");
        // The arrows choose in the list and leave the caret where it is.
        host.Key(Goo.Key.Down);
        host.Key(Goo.Key.Tab);
        host.Type(" [[i");
        host.Key(Goo.Key.Escape);
        host.Type("d");

        await Assert.That(host.Shows("Documents")).IsFalse();
        await Assert.That(host.Text).IsEqualTo($"---\nview: outline\n---\n- one\n  first\n  last {link} [@tanaka2019] [[id\n");
    }

}
