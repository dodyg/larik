using Goo;
using Goo.Embedding;
using Larik.Desktop;
using Larik.Editor;

namespace Larik.Tests.P04;

/// <summary>
/// An edit moves the text below it, so the caret and clicks there must follow. Runs the production
/// controls in a host without a window or a GPU.
/// </summary>
[NotInParallel]
public sealed class CaretPlaceTests
{
    private const string Before = "The boat left early.\n\nNobody waved.\n\nThe harbour was quiet.\n";
    private const string After = "The old boat left early.\n\nNobody waved.\n\nThe #harbour was quiet.\n";

    static CaretPlaceTests() => Goo.Application.Renderer = RendererPreference.Software;

    private sealed class Page(EditorPane pane) : Cell
    {
        protected override Blob Build()
        {
            var view = pane.CreateView(EditorTheme.Light, styled: false);
            view.Handle = pane.Handle;
            return new Column(EditorLayout.Body(view, null))
            {
                Width = Length.Percent(100),
                Height = Length.Percent(100),
            };
        }
    }

    /// <summary>Keeps what is typed and hands it back at the next build, as the side panels do.</summary>
    private sealed class Form(string text) : Cell
    {
        public ElementHandle Handle { get; } = new();

        public string Value { get; set; } = text;

        protected override Blob Build() => new Column(
            Kit.Area(new Goo.Widgets.TextArea(Value, typed => Value = typed, null!)
            {
                Handle = Handle,
                AccessibilityName = "Synopsis",
                MinimumRows = 8,
                MaximumRows = 8,
            }))
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
        };
    }

    private sealed class Host : EmbeddedWindowHost
    {
        private readonly ElementHandle handle;

        public Host(Cell root, ElementHandle handle)
        {
            this.handle = handle;
            _ = new Goo.Window { Root = root }.Attach(this);
            Resize(800, 600, 800, 600);
            SetFocused(true);
            Frame();
            handle.Focus();
            Frame();
        }

        public void Frame() => RenderFrame(TimeSpan.FromSeconds(1.0 / 60));

        public void Type(string text)
        {
            if (!Input.CommitText(text))
            {
                throw new InvalidOperationException("The box is not focused.");
            }

            Frame();
        }

        /// <summary>Where the caret is drawn for a place in the text.</summary>
        public ElementRect Caret(int offset) =>
            handle.GetTextCaretRect(new TextPosition(offset), TextCoordinateSpace.Window)
            ?? throw new InvalidOperationException("The box is not laid out.");

        /// <summary>Clicks where a caret was drawn when it was measured.</summary>
        public void Click(ElementRect place)
        {
            var (x, y) = (place.X + 1, place.Y + (place.Height / 2));
            Input.PointerPress(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 1);
            Input.PointerRelease(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 0);
            Frame();
        }

        protected override void RequestFrame()
        {
        }
    }

    /// <summary>Types in the first line, then where a word further down was before that.</summary>
    private static void TypeAboveThenClickBelow(Host host)
    {
        var (first, below) = (host.Caret(3), host.Caret(Before.IndexOf("harbour", StringComparison.Ordinal)));
        host.Click(first);
        host.Type(" old");
        host.Click(below);
        host.Type("#");
    }

    [Test]
    [Arguments("\n\n")]
    [Arguments("\n")]
    [Arguments("\r\n\r\n")]
    public async Task The_caret_stays_after_what_is_typed_at_a_paragraph_end(string gap)
    {
        using var workspace = new BufferWorkspace();
        var pane = workspace.OpenPane("scene", $"The boat left early.{gap}Nobody waved.\n");
        using var host = new Host(new Page(pane), pane.Handle);
        var end = "The boat left early.".Length;
        var before = host.Caret(end);
        host.Click(before);
        host.Type(" ");
        host.Type("f");

        var after = host.Caret(pane.Range.End);

        await Assert.That(pane.Range.End).IsEqualTo(end + 2);
        await Assert.That(after.Y).IsEqualTo(before.Y);
        await Assert.That(after.X).IsGreaterThan(before.X);
    }

    [Test]
    public async Task A_click_below_an_edit_puts_the_caret_where_it_was_clicked()
    {
        using var workspace = new BufferWorkspace();
        var pane = workspace.OpenPane("scene", Before);
        using var host = new Host(new Page(pane), pane.Handle);

        TypeAboveThenClickBelow(host);

        await Assert.That(pane.Buffer.Text).IsEqualTo(After);
    }

    [Test]
    public async Task Typing_leaves_the_lines_below_alone_until_something_could_tell()
    {
        using var workspace = new BufferWorkspace();
        var pane = workspace.OpenPane("scene", Before);
        using var host = new Host(new Page(pane), pane.Handle);
        host.Click(host.Caret(3));
        var line = host.Caret(3).Y;
        // Far more letters than the rest of the paragraph has, one at a time.
        for (var i = 0; i < 40; i++)
        {
            host.Type("a");
            await Assert.That(host.Caret(pane.Range.End).Y).IsEqualTo(line);
        }

        // A letter in the middle of a line waits; one at its end cannot.
        host.Click(host.Caret(3));
        host.Type("b");
        await Assert.That(pane.Buffer.NeedsSettling).IsTrue();
        pane.Buffer.Settle();
        host.Frame();
        await Assert.That(pane.Buffer.NeedsSettling).IsFalse();
        var end = pane.Buffer.Text.IndexOf('\n');
        host.Click(host.Caret(end));
        host.Type("c");
        await Assert.That(pane.Buffer.NeedsSettling).IsFalse();
    }

    [Test]
    public async Task Moving_down_after_typing_lands_in_the_line_below()
    {
        using var workspace = new BufferWorkspace();
        var pane = workspace.OpenPane("scene", "One two three\nfour five six\nseven\n");
        using var host = new Host(new Page(pane), pane.Handle);
        host.Click(host.Caret(0));
        host.Type("a");
        host.Type("b");
        await Assert.That(pane.Buffer.NeedsSettling).IsTrue();

        pane.Controller.Execute(new TextCommand(TextCommandKind.MoveDown, false));
        host.Frame();
        host.Type("#");
        var second = pane.Buffer.Text.Split('\n')[1];
        await Assert.That(second.Replace("#", "", StringComparison.Ordinal)).IsEqualTo("four five six");
        await Assert.That(second.IndexOf('#')).IsBetween(1, 3);
    }

    [Test]
    public async Task A_click_below_an_edit_is_right_in_a_box_of_several_lines()
    {
        var form = new Form(Before);
        using var host = new Host(form, form.Handle);

        TypeAboveThenClickBelow(host);

        await Assert.That(form.Value).IsEqualTo(After);
    }

    [Test]
    public async Task The_caret_stays_at_a_paragraph_end_in_a_box_of_several_lines()
    {
        var form = new Form(Before);
        using var host = new Host(form, form.Handle);
        var end = "The boat left early.".Length;
        var before = host.Caret(end);
        host.Click(before);
        host.Type(" ");
        host.Type("f");

        await Assert.That(form.Value).IsEqualTo(Before.Replace("early.", "early. f", StringComparison.Ordinal));
        await Assert.That(host.Caret(end + 2).Y).IsEqualTo(before.Y);
    }
}
