using Goo;
using Goo.Embedding;
using Larik.Contracts;
using Larik.Desktop;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.U05;

/// <summary>The page that lists every source, used in the whole window.</summary>
[NotInParallel]
public sealed class SourcesPageTests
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

        /// <summary>The keys of the sources listed, in their order.</summary>
        public string Listed => string.Join(' ', All.Select(n => n.Name)
            .Where(n => n?.StartsWith("Source ", StringComparison.Ordinal) == true).Select(n => n![7..]));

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
            Press("Sources");
            Press("All sources");
        }

        protected override void RequestFrame()
        {
        }
    }

    private static async Task<Window> OpenAsync(string? sources = null)
    {
        var window = new Window();
        var file = Path.Combine(window.Root, "sources.json");
        await File.WriteAllTextAsync(file, sources ?? """
            [{"id":"tanaka2019","type":"book","title":"Walls","author":[{"family":"Tanaka"}],"issued":{"date-parts":[[2019]]}},
             {"id":"lee2021","type":"article-journal","title":"Tides","author":[{"family":"Lee"}],"issued":{"date-parts":[[2021]]}}]
            """);
        await window.Workspace.ImportSourcesAsync(file);
        return window;
    }

    [Test]
    public async Task Every_source_is_listed_and_the_search_narrows_the_list()
    {
        var many = string.Join(',', Enumerable.Range(100, 130).Select(i => $$"""{"id":"k{{i}}","title":"T{{i}}"}"""));
        using var window = await OpenAsync($"[{many}]");
        using var host = new Host(window);
        host.Open();

        await Assert.That(host.Listed.Split(' ').Length).IsEqualTo(130);

        host.Press("Find a source");
        host.Type("t22");
        await Assert.That(host.Listed).IsEqualTo("k220 k221 k222 k223 k224 k225 k226 k227 k228 k229");
    }

    [Test]
    public async Task Sources_are_sorted_by_author_year_or_key()
    {
        using var window = await OpenAsync();
        using var host = new Host(window);
        host.Open();
        await Assert.That(host.Listed).IsEqualTo("lee2021 tanaka2019");

        host.Press("By year");
        await Assert.That(host.Listed).IsEqualTo("tanaka2019 lee2021");
    }

    [Test]
    public async Task A_chosen_source_shows_where_it_is_cited()
    {
        using var window = await OpenAsync();
        var (idea, _) = window.Workspace.AddItem(window.Workspace.ResearchId, NodeKinds.Document, "Idea");
        window.Workspace.Replace(idea, "As [@lee2021] says.");
        using var host = new Host(window);
        host.Open();

        host.Press("Source lee2021");
        await Assert.That(host.Shows("Cited in Idea")).IsTrue();
        host.Press("Cited in Idea");

        await Assert.That(window.Desk.Document).IsEqualTo(idea);
    }

    [Test]
    public async Task The_side_panel_lists_only_what_the_open_document_cites()
    {
        using var window = await OpenAsync();
        window.Type("As [@lee2021] and [@gone] say.");
        using var host = new Host(window);
        host.Press("Library");
        host.Press("Sources");

        await Assert.That(host.Shows("Open source lee2021")).IsTrue();
        await Assert.That(host.Shows("Open source tanaka2019")).IsFalse();
        await Assert.That(host.Shows("New source")).IsFalse();
        host.Press("Open source lee2021");

        await Assert.That(host.Shows("Find a source")).IsTrue();
        await Assert.That(host.Shows("Edit")).IsTrue();
    }

    [Test]
    public async Task A_pasted_BibTeX_entry_becomes_a_source()
    {
        using var window = await OpenAsync();
        using var host = new Host(window);
        host.Open();

        host.Press("Paste BibTeX");
        host.Press("BibTeX");
        host.Type("@book{ada2020, title = {Quays}}");
        host.Press("Add sources");

        await Assert.That(host.Listed).Contains("ada2020");
        await Assert.That(host.Shows("Add sources")).IsFalse();
    }

    [Test]
    public async Task Citing_from_the_page_goes_back_to_the_text()
    {
        using var window = await OpenAsync();
        using var host = new Host(window);
        host.Open();

        host.Press("Source lee2021");
        host.Press("Cite");

        await Assert.That(window.Desk.Pane!.Buffer.Text).Contains("[@lee2021]");
        await Assert.That(host.Shows("Find a source")).IsFalse();
    }
}
