using Goo;
using Goo.Embedding;
using Larik.Contracts;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.R08;

/// <summary>Where the Read page stands when it is opened from the whole window.</summary>
[NotInParallel]
public sealed class ReaderPlaceTests
{
    private sealed class Screen : AccessibilityAdapter
    {
        public AccessibilityTree? Tree { get; private set; }

        public void Update(AccessibilityTree tree) => Tree = tree;
    }

    private sealed class Host : EmbeddedWindowHost
    {
        private readonly Screen screen = new();
        private readonly Goo.Window goo;

        public string Selected => goo.Input.SelectedText;

        public Host(Window window)
        {
            AccessibilityAdapter = screen;
            goo = new Goo.Window { Root = new WorkspaceWindow(window.Launcher) };
            _ = goo.Attach(this);
            Resize(1200, 800, 1200, 800);
            SetFocused(true);
            Frame();
        }

        public void Frame()
        {
            for (var i = 0; i < 4; i++)
            {
                RenderFrame(TimeSpan.FromSeconds(1.0 / 60));
            }
        }

        private static IEnumerable<AccessibilityNode> Under(AccessibilityNode node) => node.Children.SelectMany(Under).Prepend(node);

        public AccessibilityNode Named(string name) => Under(screen.Tree!.Root!).Last(n => n.Name == name || n.Value == name);

        public IEnumerable<AccessibilityNode> All => Under(screen.Tree!.Root!);

        /// <summary>A click in the middle of what has this name, with the keys held.</summary>
        public void Click(string name, KeyModifiers held)
        {
            var node = Named(name);
            var (x, y) = (node.Bounds.X + (node.Bounds.Width / 2), node.Bounds.Y + (node.Bounds.Height / 2));
            Input.PointerPress(1, PointerDevice.Mouse, x, y, PointerButton.Primary, held, 1);
            Input.PointerRelease(1, PointerDevice.Mouse, x, y, PointerButton.Primary, held, 0);
            Frame();
        }

        /// <summary>A drag across what has this name.</summary>
        public void Drag(string name)
        {
            var node = Named(name);
            var y = node.Bounds.Y + (node.Bounds.Height / 2);
            Input.PointerPress(1, PointerDevice.Mouse, node.Bounds.X + 1, y, PointerButton.Primary, KeyModifiers.None, 1);
            Input.PointerMove(1, PointerDevice.Mouse, node.Bounds.X + node.Bounds.Width - 1, y, KeyModifiers.None, 1);
            Input.PointerRelease(1, PointerDevice.Mouse, node.Bounds.X + node.Bounds.Width - 1, y, PointerButton.Primary, KeyModifiers.None, 0);
            Frame();
        }

        /// <summary>A drag from the start of one thing to the end of another.</summary>
        public void Drag(string from, string to)
        {
            var (first, last) = (Named(from).Bounds, Named(to).Bounds);
            var (x, y) = (first.X + 1, first.Y + (first.Height / 2));
            var (endX, endY) = (last.X + last.Width - 1, last.Y + (last.Height / 2));
            Input.PointerPress(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 1);
            Input.PointerMove(1, PointerDevice.Mouse, endX, endY, KeyModifiers.None, 1);
            Frame();
            Input.PointerRelease(1, PointerDevice.Mouse, endX, endY, PointerButton.Primary, KeyModifiers.None, 0);
            Frame();
        }

        public void Key(Goo.Key key, KeyModifiers held)
        {
            Input.KeyPress(key, held);
            Input.KeyRelease(key, held);
            Frame();
        }

        public void Press(string name)
        {
            var node = Named(name);
            var (x, y) = (node.Bounds.X + (node.Bounds.Width / 2), node.Bounds.Y + (node.Bounds.Height / 2));
            Input.PointerPress(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 1);
            Input.PointerRelease(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 0);
            Frame();
        }

        protected override void RequestFrame()
        {
        }
    }

    private static List<Guid> Chapters(Window window)
    {
        var ids = new List<Guid>();
        for (var i = 1; i <= 8; i++)
        {
            var id = window.Workspace.CreateDocument($"scene {i}");
            window.Workspace.Replace(id, string.Concat(Enumerable.Range(1, 12).Select(p => $"Paragraph {p} of scene {i}.\n\n")));
            window.Workspace.FlushAsync().GetAwaiter().GetResult();
            ids.Add(id);
        }

        return ids;
    }

    [Test]
    public async Task Read_opens_with_the_paragraph_of_the_caret_in_sight_near_the_top()
    {
        using var window = new Window();
        var ids = Chapters(window);
        window.Desk.Select(ids[5]);
        using var host = new Host(window);

        host.Press("Read");

        await Assert.That(host.Named("scene 6").Bounds.Y).IsBetween(50, 250);
    }

    [Test]
    public async Task Read_opens_at_the_folder_chosen_in_the_binder()
    {
        using var window = new Window();
        var ids = Chapters(window);
        var folder = window.Workspace.AddItem(window.Workspace.Roots[0], NodeKinds.Folder, "Later chapters").Node;
        window.Workspace.Move(ids[5], folder, 0);
        window.Workspace.Move(ids[6], folder, 1);
        window.Workspace.FlushAsync().GetAwaiter().GetResult();
        window.Desk.Select(ids[0]);
        window.Desk.Select(folder);
        using var host = new Host(window);

        host.Press("Read");

        await Assert.That(host.Named("Later chapters").Bounds.Y).IsBetween(50, 250);
    }

    [Test]
    public async Task A_plain_click_or_a_drag_reads_on()
    {
        using var window = new Window();
        var ids = Chapters(window);
        window.Desk.Select(ids[5]);
        using var host = new Host(window);
        host.Press("Read");

        host.Click("Paragraph 2 of scene 6.", KeyModifiers.None);
        host.Drag("Paragraph 3 of scene 6.");

        await Assert.That(host.All.Any(n => n.Name == "Back to writing")).IsTrue();
        await Assert.That(host.Named("Paragraph 3 of scene 6.").SelectionLength ?? 0).IsGreaterThan(0);
    }

    [Test]
    public async Task A_click_with_Ctrl_goes_to_the_paragraph_in_the_text()
    {
        using var window = new Window();
        var ids = Chapters(window);
        window.Desk.Select(ids[5]);
        using var host = new Host(window);
        host.Press("Read");

        host.Click("Paragraph 3 of scene 6.", KeyModifiers.Ctrl);

        var at = window.Workspace.Current(ids[5]).IndexOf("Paragraph 3", StringComparison.Ordinal);
        await Assert.That(host.All.Any(n => n.Name == "Back to writing")).IsFalse();
        await Assert.That(window.Desk.Left!.Controller.Selection.Active.Offset).IsEqualTo(at);
    }

    [Test]
    public async Task A_link_still_opens_and_Ctrl_Enter_leads_to_the_text_without_a_pointer()
    {
        using var window = new Window();
        var id = window.Workspace.CreateDocument("Links");
        window.Workspace.Replace(id, "Plain words here.\n\n[A link that is long enough to reach well past the middle of the page it is on](https://example.org/)\n");
        window.Workspace.FlushAsync().GetAwaiter().GetResult();
        window.Desk.Select(id);
        using var host = new Host(window);
        host.Press("Read");

        host.Click("A link that is long enough to reach well past the middle of the page it is on", KeyModifiers.None);
        var opened = window.Opened.Count;
        host.Click("Plain words here.", KeyModifiers.None);
        host.Key(Goo.Key.Enter, KeyModifiers.Ctrl);

        await Assert.That(opened).IsEqualTo(1);
        await Assert.That(host.All.Any(n => n.Name == "Back to writing")).IsFalse();
    }

    [Test]
    public async Task A_drag_selects_across_paragraphs()
    {
        using var window = new Window();
        var ids = Chapters(window);
        window.Desk.Select(ids[5]);
        using var host = new Host(window);
        host.Press("Read");

        host.Drag("Paragraph 2 of scene 6.", "Paragraph 4 of scene 6.");
        var selected = host.Selected;

        await Assert.That(selected.ReplaceLineEndings("\n"))
            .IsEqualTo("Paragraph 2 of scene 6.\nParagraph 3 of scene 6.\nParagraph 4 of scene 6.");
    }
}
