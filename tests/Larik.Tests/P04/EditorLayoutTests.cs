using Goo;
using Larik.Desktop;
using Larik.Editor;

namespace Larik.Tests.P04;

/// <summary>
/// Renders the production layout with Goo's software renderer, which needs no GPU or window.
/// </summary>
[NotInParallel]
public sealed class EditorLayoutTests
{
    private const int Width = 800;
    private const int Height = 600;

    // A bounded editor allocates for the visible lines only. A content-sized one lays out every line.
    private const long RenderBudget = 60_000_000;

    // Goo accepts this only before the first window or session in the process.
    static EditorLayoutTests() => Goo.Application.Renderer = RendererPreference.Software;

    private sealed class Page(Blob first, Blob? second) : Cell
    {
        protected override Blob Build() => new Column(EditorLayout.Body(first, second))
        {
            Width = Length.Percent(100),
            Height = Length.Percent(100),
        };
    }

    private static string Text(int chars) =>
        string.Concat(Enumerable.Repeat("synthetic words fill this line of the fixture for layout\n\n", chars / 57));

    private static (WindowCapture Capture, long Allocated) Render(int panes, string text)
    {
        using var workspace = new BufferWorkspace();
        var first = workspace.OpenPane("scene", text).CreateView(EditorTheme.Light, styled: false);
        var second = panes == 2
            ? workspace.OpenPane("scene", text).CreateView(EditorTheme.Light, styled: false)
            : null;

        // Software rendering completes synchronously, on the thread that created the session.
        using var session = OffscreenRenderSession.Create()!;
        var before = GC.GetAllocatedBytesForCurrentThread();
        var render = session.RenderAsync(
            new Page(first, second),
            OffscreenRenderOptions.FromPixels(Width, Height, background: Color.Rgb(255, 255, 255)));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        return (render.GetAwaiter().GetResult()!, allocated);
    }

    private static int InkedPixels(WindowCapture capture, int fromX, int toX)
    {
        var inked = 0;
        for (var y = 0; y < capture.Height; y++)
        {
            for (var x = fromX; x < toX; x++)
            {
                var offset = (y * capture.RowBytes) + (x * 4);
                if (capture.Pixels[offset] < 128)
                {
                    inked++;
                }
            }
        }

        return inked;
    }

    [Test]
    public async Task Two_panes_are_both_visible()
    {
        var (capture, _) = Render(panes: 2, Text(2_000));

        // Well inside each half, away from the divider.
        await Assert.That(InkedPixels(capture, 10, 300)).IsGreaterThan(500);
        await Assert.That(InkedPixels(capture, 500, 790)).IsGreaterThan(500);
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    public async Task A_long_document_is_laid_out_only_where_visible(int panes)
    {
        var (_, allocated) = Render(panes, Text(200_000));

        await Assert.That(allocated).IsLessThan(RenderBudget);
    }
}
