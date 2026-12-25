using Goo;
using Goo.Embedding;
using Larik.Contracts;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>The Outliner page, used in the whole window by pressing and typing.</summary>
[NotInParallel]
public sealed class OutlinerTests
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
            _ = new Goo.Window { Root = new WorkspaceWindow(window.Launcher) }.Attach(this);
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

        public void Press(string name)
        {
            var node = Under(reader.Tree!.Root!).First(n => n.Name == name
                || (name is "Undo" or "Redo" && n.Name?.StartsWith(name, StringComparison.Ordinal) == true));
            var (x, y) = (node.Bounds.X + (node.Bounds.Width / 2), node.Bounds.Y + (node.Bounds.Height / 2));
            Input.PointerPress(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 1);
            Input.PointerRelease(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 0);
            Frame();
        }

        /// <summary>Takes hold of the mark of one line and lets go over another, at this part of its height.</summary>
        public void Drag(string from, string to, double down)
        {
            var nodes = Under(reader.Tree!.Root!).ToList();
            var start = nodes.First(n => n.Name == $"Drag {from}").Bounds;
            var end = nodes.First(n => n.Name == $"Line: {to}").Bounds;
            var (x, y) = (end.X + 20, end.Y + (end.Height * down));
            Input.PointerPress(1, PointerDevice.Mouse, start.X + (start.Width / 2), start.Y + (start.Height / 2), PointerButton.Primary, KeyModifiers.None, 1);
            Input.PointerMove(1, PointerDevice.Mouse, x, y, KeyModifiers.None, 1);
            Frame();
            Input.PointerMove(1, PointerDevice.Mouse, x + 1, y, KeyModifiers.None, 1);
            Frame();
            Input.PointerRelease(1, PointerDevice.Mouse, x + 1, y, PointerButton.Primary, KeyModifiers.None, 0);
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

    [Test]
    public async Task A_story_is_outlined_by_typing_and_keys_and_kept_as_a_list_in_Research()
    {
        using var window = new Window();
        var host = new Host(window);
        host.Press("Outliner");
        host.Press("Start an outline");
        var id = window.Node("Story outline");
        await Assert.That(window.Workspace.Nodes.Single(n => n.NodeId == id).ParentId).IsEqualTo(window.Workspace.ResearchId);

        host.Type("Act one");
        host.Key(Goo.Key.Enter);
        host.Type("Letter");
        host.Key(Goo.Key.Tab);
        host.Key(Goo.Key.Enter);
        host.Type("Train");
        await Assert.That(host.Text).IsEqualTo("- Act one\n  - Letter\n  - Train\n");

        host.Key(Goo.Key.Up, KeyModifiers.Alt);
        await Assert.That(host.Text).IsEqualTo("- Act one\n  - Train\n  - Letter\n");
        host.Type("!");
        host.Key(Goo.Key.Down);
        host.Key(Goo.Key.Tab, KeyModifiers.Shift);
        await Assert.That(host.Text).IsEqualTo("- Act one\n  - Train!\n- Letter\n");

        // An empty line goes with Backspace and the keyboard returns to the one above.
        host.Key(Goo.Key.Enter);
        host.Key(Goo.Key.Backspace);
        host.Type("s");
        await Assert.That(host.Text).IsEqualTo("- Act one\n  - Train!\n- Letters\n");

        // A note is written where Shift+Enter puts the keyboard, and Escape goes back to its line.
        host.Key(Goo.Key.Enter, KeyModifiers.Shift);
        host.Type("Soon");
        await Assert.That(host.Text).IsEqualTo("- Act one\n  - Train!\n- Letters\n  Soon\n");
        host.Key(Goo.Key.Escape);
        host.Type(".");
        await Assert.That(host.Text).IsEqualTo("- Act one\n  - Train!\n- Letters.\n  Soon\n");

        // The window is closed here, on the thread that opened it: reopening goes on from another.
        host.Dispose();
        await window.ReopenAsync();
        await Assert.That(window.Workspace.Stored(id)).IsEqualTo("- Act one\n  - Train!\n- Letters.\n  Soon\n");
    }

    [Test]
    public async Task A_line_is_dragged_by_its_mark_to_another_place()
    {
        using var window = new Window();
        var (id, _) = window.Workspace.AddItem(window.Workspace.ResearchId, NodeKinds.Document, "Story outline");
        window.Desk.Select(id);
        window.Type("- a\n- b\n- c\n");
        using var host = new Host(window);
        host.Press("Outliner");

        host.Drag("c", "a", 0.1);
        await Assert.That(host.Text).IsEqualTo("- c\n- a\n- b\n");
        host.Drag("c", "b", 0.9);
        await Assert.That(host.Text).IsEqualTo("- a\n- b\n- c\n");
        host.Drag("c", "a", 0.5);
        await Assert.That(host.Text).IsEqualTo("- a\n  - c\n- b\n");
        // Below an open line with others under it is above the first of them.
        host.Drag("b", "a", 0.9);
        await Assert.That(host.Text).IsEqualTo("- a\n  - b\n  - c\n");
        // The triangle is also the mark of its line: a press without a drag still folds.
        host.Press("Fold a");
        host.Press("Open a");
        await Assert.That(host.Text).IsEqualTo("- a\n  - b\n  - c\n");
    }

    [Test]
    public async Task Undo_takes_back_what_was_typed_on_a_line_at_one_go()
    {
        using var window = new Window();
        var host = new Host(window);
        host.Press("Outliner");
        host.Press("Start an outline");
        host.Type("Act one");
        host.Key(Goo.Key.Enter);
        host.Type("Letter");

        async Task Undo(string left)
        {
            host.Press("Undo");
            await Assert.That(host.Text).IsEqualTo(left);
        }

        await Undo("- Act one\n- \n");
        host.Press("Redo");
        await Assert.That(host.Text).IsEqualTo("- Act one\n- Letter\n");
        await Undo("- Act one\n- \n");
        // The new line was a step of its own, and so is what was typed before it.
        await Undo("- Act one\n");
        await Undo("- \n");

        // Writing goes on as before after an undo.
        host.Press("Line: Untitled line");
        host.Type("Act two");
        await Assert.That(host.Text).IsEqualTo("- Act two\n");
        await Undo("- \n");
        host.Dispose();
    }

    [Test]
    public async Task Folding_hides_what_is_under_a_line_and_changes_nothing()
    {
        using var window = new Window();
        var (id, _) = window.Workspace.AddItem(window.Workspace.ResearchId, NodeKinds.Document, "Story outline");
        window.Desk.Select(id);
        window.Type("- a\n  - b\n- c\n");
        var view = new OutlinerView(window.Desk, () => { });
        view.Open();
        view.Fold(view.Visible()[0].Id);
        await Assert.That(string.Join(",", view.Visible().Select(i => i.Title))).IsEqualTo("a,c");
        await Assert.That(window.Workspace.Current(id)).IsEqualTo("- a\n  - b\n- c\n");

        // What was typed in the text itself is read again.
        window.Desk.Left!.Controller.Selection = new(new TextPosition(0), new TextPosition(0));
        window.Type("- z\n");
        await Assert.That(view.Visible().Any(i => i.Title == "z")).IsTrue();
    }
}
