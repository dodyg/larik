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

        public bool Shows(string name) => Under(reader.Tree!.Root!).Any(n => n.Name == name);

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

    private const string Header = "---\nview: outline\n---\n";

    /// <summary>A document in Research that is marked as an outline, chosen and holding these lines.</summary>
    private static Guid Outline(Window window, string lines)
    {
        var (id, _) = window.Workspace.AddItem(window.Workspace.ResearchId, NodeKinds.Document, "Plan");
        window.Desk.Select(id);
        window.Type(Header + lines);
        return id;
    }

    [Test]
    public async Task A_new_outline_is_written_under_Write_by_typing_and_keys()
    {
        using var window = new Window();
        window.Desk.Select(window.Workspace.ResearchId);
        var host = new Host(window);
        host.Press("New document");
        host.Press("New outline");
        var id = window.Desk.Document!.Value;
        await Assert.That(host.Text).IsEqualTo(Header);
        host.Key(Goo.Key.Escape);

        host.Press("Line: Untitled line");
        host.Type("Act one");
        host.Key(Goo.Key.Enter);
        host.Type("Letter");
        host.Key(Goo.Key.Tab);
        host.Key(Goo.Key.Enter);
        host.Type("Train");
        await Assert.That(host.Text).IsEqualTo(Header + "\n- Act one\n  - Letter\n  - Train\n");

        host.Key(Goo.Key.Up, KeyModifiers.Alt);
        host.Type("!");
        host.Key(Goo.Key.Down);
        host.Key(Goo.Key.Tab, KeyModifiers.Shift);
        await Assert.That(host.Text).IsEqualTo(Header + "\n- Act one\n  - Train!\n- Letter\n");

        // An empty line goes with Backspace and the keyboard returns to the one above.
        host.Key(Goo.Key.Enter);
        host.Key(Goo.Key.Backspace);
        host.Type("s");

        // A note is written where Shift+Enter puts the keyboard, and Escape goes back to its line.
        host.Key(Goo.Key.Enter, KeyModifiers.Shift);
        host.Type("Soon");
        host.Key(Goo.Key.Escape);
        host.Type(".");
        const string kept = Header + "\n- Act one\n  - Train!\n- Letters.\n  Soon\n";
        await Assert.That(host.Text).IsEqualTo(kept);

        // The window is closed here, on the thread that opened it: reopening goes on from another.
        host.Dispose();
        await window.ReopenAsync();
        await Assert.That(window.Workspace.Stored(id)).IsEqualTo(kept);
    }

    [Test]
    public async Task The_writer_chooses_how_a_document_is_edited_and_the_document_remembers()
    {
        using var window = new Window();
        window.Type("- a\n- b\n");
        using var host = new Host(window);
        await Assert.That(host.Shows("Line: a")).IsFalse();
        host.Press("Outline");
        await Assert.That(host.Text).IsEqualTo(Header + "- a\n- b\n");
        await Assert.That(host.Shows("Line: a")).IsTrue();
        await Assert.That(host.Shows("Two views of the document")).IsFalse();
        host.Press("Markdown");
        await Assert.That(host.Text).IsEqualTo("- a\n- b\n");
        await Assert.That(host.Shows("Line: a")).IsFalse();
    }

    [Test]
    public async Task A_new_outline_in_the_manuscript_is_left_out_of_it_and_a_new_document_is_not_an_outline()
    {
        using var window = new Window();
        var binder = new BinderPanel(window.Desk);
        window.Desk.Select(window.Node("Chapter 1"));
        binder.AddOutline();
        var outline = window.Desk.Document!.Value;
        await Assert.That(window.Workspace.Outline().Row(outline).Details.Excluded).IsTrue();
        await Assert.That(window.Workspace.Current(outline)).IsEqualTo(Header);
        binder.Add(NodeKinds.Document);
        await Assert.That(window.Workspace.Current(window.Desk.Document!.Value)).IsEqualTo("");
    }

    [Test]
    public async Task An_empty_outline_has_a_line_to_type_on_and_stays_as_it_is_until_then()
    {
        using var window = new Window();
        Outline(window, "");
        using var host = new Host(window);
        await Assert.That(host.Text).IsEqualTo(Header);
        host.Press("Line: Untitled line");
        host.Type("a");
        await Assert.That(host.Text).IsEqualTo(Header + "\n- a\n");
    }

    [Test]
    public async Task A_line_is_dragged_by_its_mark_to_another_place()
    {
        using var window = new Window();
        Outline(window, "- a\n- b\n- c\n");
        using var host = new Host(window);

        host.Drag("c", "a", 0.1);
        await Assert.That(host.Text).IsEqualTo(Header + "- c\n- a\n- b\n");
        host.Drag("c", "b", 0.9);
        await Assert.That(host.Text).IsEqualTo(Header + "- a\n- b\n- c\n");
        host.Drag("c", "a", 0.5);
        await Assert.That(host.Text).IsEqualTo(Header + "- a\n  - c\n- b\n");
        // Below an open line with others under it is above the first of them.
        host.Drag("b", "a", 0.9);
        await Assert.That(host.Text).IsEqualTo(Header + "- a\n  - b\n  - c\n");
        // The triangle is also the mark of its line: a press without a drag still folds.
        host.Press("Fold a");
        host.Press("Open a");
        await Assert.That(host.Text).IsEqualTo(Header + "- a\n  - b\n  - c\n");
    }

    [Test]
    public async Task Undo_takes_back_what_was_typed_on_a_line_at_one_go()
    {
        using var window = new Window();
        Outline(window, "");
        // What was typed to set it up is not part of what is undone.
        var id = window.Desk.Document!.Value;
        await window.ReopenAsync();
        window.Desk.Select(id);
        using var host = new Host(window);
        host.Press("Line: Untitled line");
        host.Type("Act one");
        host.Key(Goo.Key.Enter);
        host.Type("Letter");

        async Task Undo(string left)
        {
            host.Press("Undo");
            await Assert.That(host.Text).IsEqualTo(Header + left);
        }

        await Undo("\n- Act one\n- \n");
        host.Press("Redo");
        await Assert.That(host.Text).IsEqualTo(Header + "\n- Act one\n- Letter\n");
        await Undo("\n- Act one\n- \n");
        // The new line was a step of its own, and so is what was typed before it.
        await Undo("\n- Act one\n");
        await Undo("");

        // Writing goes on as before after an undo.
        host.Press("Line: Untitled line");
        host.Type("Act two");
        await Assert.That(host.Text).IsEqualTo(Header + "\n- Act two\n");
        await Undo("");
    }

    [Test]
    public async Task Folding_hides_what_is_under_a_line_and_changes_nothing()
    {
        using var window = new Window();
        var id = Outline(window, "- a\n  - b\n- c\n");
        var view = new OutlinerView(window.Desk, () => { });
        view.Fold(view.Visible()[0].Id);
        await Assert.That(string.Join(",", view.Visible().Select(i => i.Title))).IsEqualTo("a,c");
        await Assert.That(window.Workspace.Current(id)).IsEqualTo(Header + "- a\n  - b\n- c\n");

        // What was typed in the text itself is read again.
        window.Desk.Left!.Controller.Selection = new(new TextPosition(Header.Length), new TextPosition(Header.Length));
        window.Type("- z\n");
        await Assert.That(view.Visible().Any(i => i.Title == "z")).IsTrue();
    }
}
