using Goo;
using Goo.Embedding;
using Larik.Desktop;
using SkiaSharp;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>The page that shows every image, and placing one while writing, used in the whole window.</summary>
[NotInParallel]
public sealed class ImagesPageTests
{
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
            var shell = new Goo.Window { Root = new WorkspaceWindow(window.Launcher) };
            _ = shell.Attach(this);
            window.Launcher.Window = shell;
            Resize(1200, 1600, 1200, 1600);
            SetFocused(true);
            Frame();
        }

        public void Frame()
        {
            RenderFrame(TimeSpan.FromSeconds(1.0 / 60));
            RenderFrame(TimeSpan.FromSeconds(1.0 / 60));
        }

        private static IEnumerable<AccessibilityNode> Under(AccessibilityNode node) => node.Children.SelectMany(Under).Prepend(node);

        private IEnumerable<AccessibilityNode> All => Under(reader.Tree!.Root!);

        public bool Shows(string name) => All.Any(n => n.Name == name);

        /// <summary>The titles of the images shown on the page, in their order.</summary>
        public string Listed => string.Join(' ', All.Select(n => n.Name)
            .Where(n => n?.StartsWith("Image ", StringComparison.Ordinal) == true).Select(n => n![6..]));

        public void Press(string name)
        {
            var node = All.First(n => n.Name?.StartsWith(name, StringComparison.Ordinal) == true);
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

        public void Open()
        {
            Press("Library");
            Press("All images");
        }

        protected override void RequestFrame()
        {
        }
    }

    private static byte[] Png(SKColor color)
    {
        using var bitmap = new SKBitmap(8, 8);
        bitmap.Erase(color);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static async Task<Window> OpenAsync()
    {
        var window = new Window();
        await window.Workspace.AddImageAsync(Png(SKColors.Teal), "wall.png");
        await window.Workspace.AddImageAsync(Png(SKColors.Navy), "tide.png");
        return window;
    }

    [Test]
    public async Task Every_image_is_shown_and_search_and_use_narrow_the_page()
    {
        using var window = await OpenAsync();
        var wall = window.Workspace.Assets.Single(a => a.Title == "wall");
        window.Workspace.InsertImage(window.Desk.Document!.Value, 0, wall.AssetId, "A wall");
        using var host = new Host(window);
        host.Open();
        await Assert.That(host.Listed).IsEqualTo("tide wall");

        host.Press("Not used");
        await Assert.That(host.Listed).IsEqualTo("tide");

        host.Press("In this document");
        await Assert.That(host.Listed).IsEqualTo("wall");

        host.Press("All");
        host.Press("Find an image");
        host.Type("tid");
        await Assert.That(host.Listed).IsEqualTo("tide");
    }

    [Test]
    public async Task Placing_from_the_page_goes_back_to_the_text()
    {
        using var window = await OpenAsync();
        using var host = new Host(window);
        host.Open();

        host.Press("Image tide");
        host.Press("Place at the cursor");

        await Assert.That(window.Desk.Pane!.Buffer.Text).Contains("![tide](");
        await Assert.That(host.Shows("Find an image")).IsFalse();
    }

    [Test]
    public async Task An_image_is_placed_by_typing_in_the_text_or_with_the_button_above_it()
    {
        using var window = await OpenAsync();
        using var host = new Host(window);
        window.Desk.Pane!.Handle.Focus();
        host.Frame();

        host.Type("![wa");
        host.Press("wall");
        await Assert.That(window.Desk.Pane!.Buffer.Text).StartsWith("![wall](");

        window.Desk.Pane.Controller.Execute(new(TextCommandKind.MoveDocumentEnd, false));
        host.Type(" ");
        host.Press("Place an image");
        host.Press("tide");
        await Assert.That(window.Desk.Pane.Buffer.Text).Contains(" ![tide](");
    }

    [Test]
    public async Task A_file_is_added_and_placed_from_the_list_at_the_cursor()
    {
        using var window = new Window();
        var file = Path.Combine(window.Root, "gate.png");
        File.WriteAllBytes(file, Png(SKColors.Olive));
        window.Choices.Answers.Enqueue(file);
        using var host = new Host(window);
        window.Desk.Pane!.Handle.Focus();
        host.Frame();

        host.Press("Place an image");
        host.Press("Add from file");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!window.Desk.Pane.Buffer.Text.Contains("![gate](") && clock.Elapsed < TimeSpan.FromSeconds(20))
        {
            await Task.Delay(20);
        }

        await Assert.That(window.Desk.Pane.Buffer.Text).StartsWith("![gate](");
    }
}
