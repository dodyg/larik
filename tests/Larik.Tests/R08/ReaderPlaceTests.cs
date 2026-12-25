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

        public Host(Window window)
        {
            AccessibilityAdapter = screen;
            _ = new Goo.Window { Root = new WorkspaceWindow(window.Launcher) }.Attach(this);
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

        public AccessibilityNode Named(string name) => Under(screen.Tree!.Root!).First(n => n.Name == name);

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
        var host = new Host(window);

        host.Press("Read");

        await Assert.That(host.Named("Go to scene 6").Bounds.Y).IsBetween(50, 250);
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
        var host = new Host(window);

        host.Press("Read");

        await Assert.That(host.Named("Go to Later chapters").Bounds.Y).IsBetween(50, 250);
    }
}
