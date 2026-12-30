using Goo;
using Goo.Embedding;

namespace Larik.Tests;

/// <summary>
/// A window without a display, held in Goo's headless host. A test class derives from it to name what a
/// writer does there. Create, use and dispose it on one thread, in a test that does not run beside others.
/// </summary>
internal abstract class HeadlessScreen : IDisposable
{
    /// <summary>Keeps the tree for searches the host does not offer, and passes it on to the host.</summary>
    private sealed class Reader(AccessibilityAdapter host) : AccessibilityAdapter
    {
        public AccessibilityTree? Tree { get; private set; }

        public void Update(AccessibilityTree tree)
        {
            Tree = tree;
            host.Update(tree);
        }
    }

    private readonly HeadlessWindowHost host;
    private readonly Reader reader;

    // A change is often built a frame after the one that asked for it, and some take another to be laid out.
    private readonly int frames;

    protected HeadlessScreen(Cell root, int width = 1200, int height = 800, int frames = 2)
    {
        this.frames = frames;
        host = new HeadlessWindowHost(root, width, height);
        reader = new Reader(host.AccessibilityAdapter!);
        host.AccessibilityAdapter = reader;
        Frame();
    }

    /// <summary>The window, as the running application holds it.</summary>
    public Goo.Window Window => host.Window!;

    public PlatformInput Input => host.Input;

    /// <summary>Everything a screen reader is told of, in reading order.</summary>
    public IEnumerable<AccessibilityNode> All => Under(reader.Tree!.Root!);

    public static IEnumerable<AccessibilityNode> Under(AccessibilityNode node) => node.Children.SelectMany(Under).Prepend(node);

    public void Frame()
    {
        for (var i = 0; i < frames; i++)
        {
            host.RenderFrame();
        }
    }

    /// <summary>Clicks the middle of what is visible of an element, and fails when none of it is.</summary>
    public void Press(AccessibilityNode node)
    {
        host.Click(node);
        Frame();
    }

    public void Key(Goo.Key key, KeyModifiers modifiers = default)
    {
        Input.KeyPress(key, modifiers);
        Input.KeyRelease(key, modifiers);
        Frame();
    }

    /// <summary>Puts text in the focused box at once, and fails when no box takes it.</summary>
    public void Insert(string text)
    {
        host.TypeText(text);
        Frame();
    }

    /// <summary>Types one letter at a time, as a writer does.</summary>
    public void Type(string text)
    {
        foreach (var letter in text)
        {
            Insert(letter.ToString());
        }
    }

    public void Dispose() => host.Dispose();
}
