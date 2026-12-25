using Goo;
using Larik.Application;
using Larik.Markdown;
using Larik.Reactive;

namespace Larik.Desktop;

/// <summary>Pictures of the open document's diagrams, drawn after a pause in typing and off the UI thread.</summary>
internal sealed class DiagramPreview : IDisposable
{
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(400);

    private readonly string directory;
    private readonly Action changed;
    private readonly LatestWork<(IReadOnlyList<DiagramBlock> Blocks, IReadOnlyDictionary<string, DiagramDrawing> Known), IReadOnlyList<DiagramResult>> work;
    private readonly Dictionary<string, ImageSource> images = [];
    private Dictionary<string, DiagramDrawing> drawn = [];
    private IReadOnlyList<DiagramBlock> blocks = [];
    private string? text;

    public DiagramPreview(
        string directory, IUiDispatcher ui, TimeProvider time, Action changed, Func<DiagramBlock, DiagramDrawing> draw)
    {
        this.directory = directory;
        this.changed = changed;
        work = new(
            (input, cancellation) => Diagrams.Draw(input.Blocks, draw, input.Known, cancellation),
            Publish, ui, Pause, time);
    }

    /// <summary>The blocks of the text as it is now; a result only for the code it was drawn from.</summary>
    public IReadOnlyList<(DiagramBlock Block, DiagramResult? Result)> Current =>
        [.. blocks.Select(b => (b, drawn.TryGetValue(b.Version, out var d) ? new DiagramResult(b, d) : null))];

    public void Follow(string source)
    {
        if (ReferenceEquals(source, text))
        {
            return;
        }

        text = source;
        Follow(Diagrams.Find(source));
    }

    public void Follow(IReadOnlyList<DiagramBlock> found)
    {
        if (found.Select(b => b.Version).SequenceEqual(blocks.Select(b => b.Version)))
        {
            blocks = found;
            return;
        }

        blocks = found;
        work.Submit((blocks, drawn));
    }

    private void Publish(IReadOnlyList<DiagramResult> results)
    {
        drawn = results.DistinctBy(r => r.Block.Version).ToDictionary(r => r.Block.Version, r => r.Drawing);
        changed();
    }

    /// <summary>The picture of a drawing, kept as a file in the cache that may be deleted at any time.</summary>
    public ImageSource Image(DiagramResult result)
    {
        if (!images.TryGetValue(result.Block.Version, out var image))
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, result.Block.Version + ".png");
            File.WriteAllBytes(path, result.Drawing.Png!);
            images[result.Block.Version] = image = ImageSource.FromFile(path, default, default);
        }

        return image;
    }

    public void Dispose()
    {
        work.Dispose();
        foreach (var image in images.Values)
        {
            image.Dispose();
        }
    }
}
