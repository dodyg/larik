using Goo;
using Goo.Embedding;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.R08;

/// <summary>Links on the Read page, pressed as they are in the window. Nothing really opens a browser.</summary>
[NotInParallel]
public sealed class LinkTests
{
    private sealed class Reader : AccessibilityAdapter
    {
        public AccessibilityTree? Tree { get; private set; }

        public void Update(AccessibilityTree tree) => Tree = tree;
    }

    private sealed class Page(Func<Blob> build) : Cell
    {
        protected override Blob Build() => build();
    }

    private sealed class Host : EmbeddedWindowHost
    {
        private readonly Reader reader = new();

        public Host(Func<Blob> page)
        {
            AccessibilityAdapter = reader;
            _ = new Goo.Window { Root = new Page(page) }.Attach(this);
            Resize(900, 700, 900, 700);
            SetFocused(true);
            Frame();
        }

        protected override void RequestFrame()
        {
        }

        private void Frame()
        {
            RenderFrame(TimeSpan.FromSeconds(1.0 / 60));
            RenderFrame(TimeSpan.FromSeconds(1.0 / 60));
        }

        private static IEnumerable<AccessibilityNode> Under(AccessibilityNode node) => node.Children.SelectMany(Under).Prepend(node);

        public void Press(string name)
        {
            var node = Under(reader.Tree!.Root!).First(n => n.Name == name);
            var (x, y) = (node.Bounds.X + (node.Bounds.Width / 2), node.Bounds.Y + (node.Bounds.Height / 2));
            Input.PointerPress(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 1);
            Input.PointerRelease(1, PointerDevice.Mouse, x, y, PointerButton.Primary, KeyModifiers.None, 0);
            Frame();
        }
    }

    [Test]
    public async Task Pressing_a_link_opens_it_and_stays_on_the_page()
    {
        using var window = new Window();
        var id = window.Workspace.CreateDocument("Links");
        window.Workspace.Replace(id, "See [the map](https://example.org/map) or www.example.org today.\n");
        await window.Workspace.FlushAsync();
        var view = new ReaderView(window.Desk);
        view.Open();
        var left = 0;
        using var host = new Host(() => view.View(Appearance.Default.Writing, "Segoe UI", () => left++));

        host.Press("the map");
        host.Press("www.example.org");

        await Assert.That(window.Opened.Select(uri => uri.AbsoluteUri))
            .IsEquivalentTo(new[] { "https://example.org/map", "https://www.example.org/" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(left).IsEqualTo(0);
    }

    [Test]
    [Arguments("https://example.org", "https://example.org/")]
    [Arguments("www.example.org", "https://www.example.org/")]
    [Arguments("mailto:a@example.org", "mailto:a@example.org")]
    [Arguments("file:///C:/Windows/System32/calc.exe", null)]
    [Arguments("C:\\Windows\\System32\\calc.exe", null)]
    [Arguments("\\\\server\\share\\run.bat", null)]
    [Arguments("ms-settings:privacy", null)]
    [Arguments("javascript:alert(1)", null)]
    [Arguments("notes.md", null)]
    public async Task Only_web_and_email_addresses_are_opened(string written, string? opened) =>
        await Assert.That(ReaderText.Target(written)?.AbsoluteUri).IsEqualTo(opened);
}
