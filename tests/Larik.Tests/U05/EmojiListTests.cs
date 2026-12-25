using Goo;
using Goo.Embedding;
using Larik.Desktop;
using Larik.Markdown;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>The list of emoji names that opens at the caret, used in the whole window by typing.</summary>
[NotInParallel]
public sealed class EmojiListTests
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

        public Host(Window window, int width = 1200, int height = 800)
        {
            this.window = window;
            AccessibilityAdapter = reader;
            _ = new Goo.Window { Root = new WorkspaceWindow(window.Launcher) }.Attach(this);
            Resize(width, height, width, height);
            SetFocused(true);
            Frame();
            window.Desk.Pane!.Handle.Focus();
            Frame();
        }

        public string Text => window.Desk.Pane!.Buffer.Text;

        public void Frame()
        {
            RenderFrame(TimeSpan.FromSeconds(1.0 / 60));
            RenderFrame(TimeSpan.FromSeconds(1.0 / 60));
        }

        private static IEnumerable<AccessibilityNode> Under(AccessibilityNode node) => node.Children.SelectMany(Under).Prepend(node);

        private AccessibilityNode? List => Under(reader.Tree!.Root!).FirstOrDefault(n => n.Name == "Emoji names");

        public bool Open => List is not null;

        public IReadOnlyList<AccessibilityNode> Rows =>
            List is { } list ? [.. Under(list).Where(n => n.Name?.StartsWith(':') == true)] : [];

        public string? Marked => Rows.FirstOrDefault(n => n.Selected == true)?.Name;

        public void Type(string text)
        {
            foreach (var letter in text)
            {
                if (!Input.CommitText(letter.ToString()))
                {
                    throw new InvalidOperationException("The text is not focused.");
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

        public void Press(string name) =>
            Press(Under(reader.Tree!.Root!).First(n => n.Name?.StartsWith(name, StringComparison.Ordinal) == true));

        public void Press(AccessibilityNode node)
        {
            var (x, y) = (node.Bounds.X + (node.Bounds.Width / 2), node.Bounds.Y + (node.Bounds.Height / 2));
            Input.PointerPress(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 1);
            Input.PointerRelease(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 0);
            Frame();
        }

        protected override void RequestFrame()
        {
        }
    }

    [Test]
    [Arguments("smile", "smile")]
    [Arguments("SMIL", "smile")]
    [Arguments("roc", "rock")]
    [Arguments("+1", "+1")]
    public async Task The_nearest_name_comes_first(string typed, string first) =>
        await Assert.That(EmojiNames.Find(typed)[0].Name).IsEqualTo(first);

    [Test]
    public async Task Names_are_found_by_any_of_their_words()
    {
        var found = EmojiNames.Find("heart").Select(e => e.Name).ToList();
        await Assert.That(found).Contains("sparkling_heart").And.Contains("heart_eyes");
        await Assert.That(found.IndexOf("heart_eyes")).IsLessThan(found.IndexOf("sparkling_heart"));
        await Assert.That(EmojiNames.Find("zzzz")).IsEmpty();
    }

    [Test]
    [Arguments("Go :ro", 3, "ro")]
    [Arguments(":smi", 0, "smi")]
    [Arguments("(:+1", 1, "+1")]
    [Arguments(":tada::ro", 6, "ro")]
    public async Task A_colon_and_two_letters_ask_for_a_name(string text, int start, string typed) =>
        await Assert.That(EmojiList.Asked(text, text.Length)).IsEqualTo((start, typed));

    [Test]
    [Arguments(":s")]
    [Arguments("At 9:30")]
    [Arguments("Note:this")]
    [Arguments(":) :30")]
    [Arguments("\\:smi")]
    [Arguments("`a :smi")]
    [Arguments("```\n:smi")]
    [Arguments(":smile:")]
    [Arguments(": smi")]
    public async Task Other_colons_do_not(string text) =>
        await Assert.That(EmojiList.Asked(text, text.Length)).IsNull();

    [Test]
    public async Task Typing_opens_the_list_and_Enter_puts_the_name_in()
    {
        using var window = new Window();
        using var host = new Host(window);
        host.Type("Go :r");
        await Assert.That(host.Open).IsFalse();
        host.Type("ocke");
        await Assert.That(host.Marked).IsEqualTo(":rocket:");

        host.Key(Goo.Key.Enter);
        await Assert.That(host.Text).IsEqualTo("Go :rocket:");
        await Assert.That(host.Open).IsFalse();
        host.Type("!");
        await Assert.That(host.Text).IsEqualTo("Go :rocket:!");
        // Without a list the keys do what they always do.
        host.Key(Goo.Key.Enter);
        await Assert.That(host.Text).StartsWith("Go :rocket:!").And.EndsWith("\n");
    }

    [Test]
    public async Task Arrows_choose_and_go_round_and_Tab_accepts()
    {
        using var window = new Window();
        using var host = new Host(window);
        host.Type(":heart");
        var names = EmojiNames.Find("heart");
        await Assert.That(names.Count).IsGreaterThan(EmojiList.Shown);
        await Assert.That(host.Rows.Count).IsEqualTo(EmojiList.Shown);

        host.Key(Goo.Key.Up);
        await Assert.That(host.Marked).IsEqualTo($":{names[^1].Name}:");
        host.Key(Goo.Key.Down);
        host.Key(Goo.Key.Down);
        await Assert.That(host.Marked).IsEqualTo($":{names[1].Name}:");
        host.Key(Goo.Key.Tab);
        await Assert.That(host.Text).IsEqualTo($":{names[1].Name}:");
    }

    [Test]
    public async Task Escape_leaves_the_text_and_the_list_stays_away_for_this_name()
    {
        using var window = new Window();
        using var host = new Host(window);
        host.Type(":smi");
        host.Key(Goo.Key.Escape);
        await Assert.That(host.Open).IsFalse();
        host.Type("l");
        await Assert.That(host.Open).IsFalse();
        await Assert.That(host.Text).IsEqualTo(":smil");
        host.Type(" :smi");
        await Assert.That(host.Open).IsTrue();
        // Moving away closes it.
        host.Key(Goo.Key.Left);
        await Assert.That(host.Open).IsFalse();
    }

    [Test]
    public async Task A_row_can_be_pressed_and_writing_goes_on()
    {
        using var window = new Window();
        using var host = new Host(window);
        host.Type(":smi");
        var row = host.Rows[1];
        host.Press(row);
        await Assert.That(host.Text).IsEqualTo(row.Name);
        host.Type("!");
        await Assert.That(host.Text).IsEqualTo(row.Name + "!");
    }

    [Test]
    public async Task With_two_views_the_name_goes_where_it_is_typed()
    {
        using var window = new Window();
        using var host = new Host(window);
        host.Press("Two views of the document");
        window.Desk.Pane!.Handle.Focus();
        host.Frame();
        host.Type("Go :smi");
        host.Key(Goo.Key.Backspace);
        await Assert.That(host.Marked).IsNotNull();
        host.Type("il");
        host.Key(Goo.Key.Enter);
        host.Type("!");
        await Assert.That(host.Text).IsEqualTo("Go :smile:!");
    }

    [Test]
    [Arguments(1200, 800, "Go ")]
    [Arguments(1200, 800, "1\n\n2\n\n3\n\n4\n\n5\n\n6\n\n7\n\n8\n\n9\n\n10 ")]
    [Arguments(900, 420, "One.\n\nTwo.\n\nThree. ")]
    [Arguments(900, 420, "Some words that lead close to the edge ")]
    public async Task The_list_is_beside_the_line_and_inside_the_text(int width, int height, string before)
    {
        using var window = new Window();
        window.Type(before);
        using var host = new Host(window, width, height);
        var pane = window.Desk.Pane!;
        var end = new TextPosition(before.Length);
        pane.Controller.Selection = new(end, end);
        host.Frame();
        host.Type(":heart");

        var (line, text) = (pane.Handle.GetTextCaretRect(end, TextCoordinateSpace.Window)!.Value, pane.Handle.BorderBox);
        var (top, bottom) = (host.Rows[0].Bounds, host.Rows[^1].Bounds);
        await Assert.That(top.Y > line.Bottom || bottom.Bottom < line.Y).IsTrue();
        await Assert.That(Math.Min(Math.Abs(top.Y - line.Bottom), Math.Abs(line.Y - bottom.Bottom))).IsLessThan(12);
        await Assert.That(top.Y >= text.Y && bottom.Bottom <= text.Bottom && top.X >= text.X && top.Right <= text.Right).IsTrue();
        await Assert.That(host.Marked).IsNotNull();
    }

    [Test]
    public async Task The_shortcut_opens_the_list_at_a_colon_alone_and_typing_narrows_it()
    {
        using var window = new Window();
        using var host = new Host(window);
        host.Type("Go :");
        await Assert.That(host.Open).IsFalse();
        host.Key(Goo.Key.Space, KeyModifiers.Ctrl);
        await Assert.That(host.Text).IsEqualTo("Go :");
        await Assert.That(host.Rows.Count).IsEqualTo(EmojiList.Shown);
        await Assert.That(host.Marked).IsEqualTo(":smile:");

        host.Type("r");
        await Assert.That(host.Rows.All(r => r.Name!.StartsWith(":r", StringComparison.Ordinal))).IsTrue();
        host.Key(Goo.Key.Backspace);
        await Assert.That(host.Marked).IsEqualTo(":smile:");
        host.Type("rocket");
        host.Key(Goo.Key.Enter);
        await Assert.That(host.Text).IsEqualTo("Go :rocket:");
    }

    [Test]
    public async Task The_shortcut_finds_names_that_begin_with_a_digit_and_brings_a_closed_list_back()
    {
        using var window = new Window();
        using var host = new Host(window);
        host.Type(":1");
        host.Key(Goo.Key.Space, KeyModifiers.Ctrl);
        await Assert.That(host.Marked).IsEqualTo(":100:");
        host.Key(Goo.Key.Escape);
        host.Type("0");
        await Assert.That(host.Open).IsFalse();
        host.Key(Goo.Key.Space, KeyModifiers.Ctrl);
        await Assert.That(host.Open).IsTrue();
        host.Key(Goo.Key.Tab);
        await Assert.That(host.Text).IsEqualTo(":100:");

        // The next colon is an ordinary one again.
        host.Type(" :s");
        await Assert.That(host.Open).IsFalse();
    }

    [Test]
    [Arguments("Go")]
    [Arguments("At 9:")]
    [Arguments("`:")]
    [Arguments(":zzzz")]
    public async Task Where_no_name_can_be_the_shortcut_says_so_and_types_nothing(string text)
    {
        using var window = new Window();
        using var host = new Host(window);
        host.Type(text);
        host.Key(Goo.Key.Space, KeyModifiers.Ctrl);
        await Assert.That(host.Open).IsFalse();
        await Assert.That(host.Text).IsEqualTo(text);
        await Assert.That(window.Desk.Message).Contains("emoji");
    }

    [Test]
    public async Task Page_keys_go_through_the_names_faster()
    {
        using var window = new Window();
        using var host = new Host(window);
        host.Type(":");
        host.Key(Goo.Key.Space, KeyModifiers.Ctrl);
        var all = EmojiNames.Find("");
        await Assert.That(all.Select(e => e.Name).Distinct().Count()).IsEqualTo(all.Count);
        await Assert.That(all.Count).IsGreaterThan(1900);
        host.Key(Goo.Key.PageDown);
        await Assert.That(host.Marked).IsEqualTo($":{all[EmojiList.Shown].Name}:");
        host.Key(Goo.Key.PageUp);
        host.Key(Goo.Key.PageUp);
        await Assert.That(host.Marked).IsEqualTo($":{all[0].Name}:");
    }

    [Test]
    public async Task One_undo_brings_back_what_was_typed()
    {
        using var window = new Window();
        using var host = new Host(window);
        host.Type(":smi");
        host.Key(Goo.Key.Enter);
        await Assert.That(host.Text).IsEqualTo(":smile:");
        window.Desk.Pane!.Controller.Execute(new(TextCommandKind.Undo, false));
        host.Frame();
        await Assert.That(host.Text).IsEqualTo(":smi");
    }
}
