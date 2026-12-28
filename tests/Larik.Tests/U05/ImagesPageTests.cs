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

        /// <summary>Presses, moves and lets go, at places counted from the upper left of what has the name.</summary>
        public void Drag(string name, (double X, double Y) from, (double X, double Y) to)
        {
            var box = All.First(n => n.Name?.StartsWith(name, StringComparison.Ordinal) == true).Bounds;
            Input.PointerPress(1, PointerDevice.Mouse, box.X + from.X, box.Y + from.Y, PointerButton.Primary, KeyModifiers.None, 1);
            Input.PointerMove(1, PointerDevice.Mouse, box.X + to.X, box.Y + to.Y, KeyModifiers.None, 1);
            Input.PointerRelease(1, PointerDevice.Mouse, box.X + to.X, box.Y + to.Y, PointerButton.Primary, KeyModifiers.None, 0);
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

    /// <summary>Runs what comes after a wait on the thread of the window, as the running application does.</summary>
    private sealed class Pump : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Do, object? With)> waiting = [];

        public override void Post(SendOrPostCallback d, object? state) => waiting.Add((d, state));

        /// <summary>Does something that goes on after it returns, and waits on this thread until it has.</summary>
        public static bool Run(Action action, Func<bool> met)
        {
            var (before, pump, clock) = (Current, new Pump(), System.Diagnostics.Stopwatch.StartNew());
            SetSynchronizationContext(pump);
            try
            {
                action();
                while (!met() && clock.Elapsed < TimeSpan.FromSeconds(20))
                {
                    if (pump.waiting.TryTake(out var next, 20))
                    {
                        next.Do(next.With);
                    }
                }

                return met();
            }
            finally
            {
                SetSynchronizationContext(before);
            }
        }
    }

    private static byte[] Png(SKColor color, int width = 8, int height = 8)
    {
        using var bitmap = new SKBitmap(width, height);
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
    public async Task A_crop_is_saved_as_a_new_image_and_cropped_again_from_the_original()
    {
        using var window = new Window();
        await window.Workspace.AddImageAsync(Png(SKColors.Teal, 40, 20), "wall.png");
        using var host = new Host(window);
        host.Open();

        host.Press("Image wall");
        host.Press("Crop");
        host.Press("Square");
        var saved2 = Pump.Run(() => host.Press("Save as a new image"), () =>
        {
            host.Frame();
            return window.Workspace.Assets.Count == 2 && !host.Shows("Save as a new image");
        });
        await Assert.That(saved2).IsTrue();
        var copy = window.Workspace.Assets.Single(a => a.Title == "wall (cropped)");
        await Assert.That((copy.Width, copy.Height)).IsEqualTo((20, 20));

        host.Press("Crop");
        await Assert.That(host.Shows("Save as a new image")).IsTrue();
        // Draws a new part from the upper left corner of the picture, which is shown at its own size.
        host.Press("Any shape");
        host.Press("Cancel");
        host.Press("Crop");
        host.Drag("Part to keep", (1, 1), (9, 11));
        host.Drag("Part to keep", (2, 2), (4, 2));
        var saved3 = Pump.Run(() => host.Press("Save as a new image"), () =>
        {
            host.Frame();
            return window.Workspace.Assets.Count == 3 && !host.Shows("Save as a new image");
        });
        await Assert.That(saved3).IsTrue();
        var again = window.Workspace.Assets.Single(a => a.Title == "wall (cropped 2)");
        var origin = Larik.Assets.Cropping.Origin(again.Tags)!.Value;
        await Assert.That(origin.Original).IsEqualTo(window.Workspace.Assets.Single(a => a.Title == "wall").AssetId);
        await Assert.That((again.Width, again.Height)).IsEqualTo((origin.Area.Width, origin.Area.Height));
    }

    [Test]
    public async Task A_chosen_part_is_adjusted_by_its_sides_and_corners()
    {
        using var window = new Window();
        await window.Workspace.AddImageAsync(Png(SKColors.Teal, 400, 200), "wall.png");
        using var host = new Host(window);
        host.Open();
        host.Press("Image wall");
        host.Press("Crop");
        host.Drag("Part to keep", (100, 50), (300, 150));

        async Task<int[]> Saved(string title)
        {
            var saved = Pump.Run(() => host.Press("Save as a new image"), () =>
            {
                host.Frame();
                return window.Workspace.Assets.Any(a => a.Title == title) && !host.Shows("Save as a new image");
            });
            await Assert.That(saved).IsTrue();
            var area = Larik.Assets.Cropping.Origin(window.Workspace.Assets.Single(a => a.Title == title).Tags)!.Value.Area;
            return [area.X, area.Y, area.Width, area.Height];
        }

        // The right side, taken a little off it; then the upper left corner; then the inside.
        host.Drag("Part to keep", (297, 100), (347, 120));
        host.Drag("Part to keep", (100, 50), (80, 30));
        host.Drag("Part to keep", (200, 100), (210, 110));
        await Assert.That(await Saved("wall (cropped)")).IsEquivalentTo(new[] { 90, 40, 270, 120 });

        // With a shape chosen it is kept.
        host.Press("Image wall");
        host.Press("Crop");
        host.Press("Square");
        host.Drag("Part to keep", (300, 100), (250, 100));
        await Assert.That(await Saved("wall (cropped 2)")).IsEquivalentTo(new[] { 100, 25, 150, 150 });
    }

    [Test]
    public async Task Placing_from_the_page_goes_back_to_the_text()
    {
        using var window = await OpenAsync();
        using var host = new Host(window);
        host.Open();

        host.Press("Image tide");
        await Assert.That(host.Shows("Place at the cursor")).IsFalse();
        host.Press("Place");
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
        Pump.Run(() => host.Press("Add from file"), () => window.Desk.Pane.Buffer.Text.Contains("![gate]("));

        await Assert.That(window.Desk.Pane.Buffer.Text).StartsWith("![gate](");
    }
}
