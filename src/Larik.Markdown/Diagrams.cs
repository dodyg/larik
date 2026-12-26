using System.Security.Cryptography;
using System.Text;
using Markdig.Syntax;

namespace Larik.Markdown;

/// <summary>One fence that may be drawn, a mermaid one unless it says otherwise. <see cref="Version"/> names exactly this code, so that a picture is never
/// shown for code it was not drawn from.</summary>
/// <param name="Line">The line of the opening fence, from one.</param>
public sealed record DiagramBlock(int Line, string Code, string Version, string Language = "mermaid");

/// <summary>What drawing a block gave. A line in an error counts within the block.</summary>
public sealed record DiagramDrawing(byte[]? Png, int Width, int Height, string? Error, int? Line = null);

/// <param name="ErrorLine">The document line an error is on.</param>
public sealed record DiagramResult(DiagramBlock Block, DiagramDrawing Drawing)
{
    public int? ErrorLine => Drawing.Error is null ? null : Block.Line + (Drawing.Line ?? 0);
}

/// <summary>Finds the diagrams in a text and draws each once. Pictures are disposable and the text is
/// never changed.</summary>
public static class Diagrams
{
    /// <param name="draws">Which languages are asked for; mermaid alone when it is not given.</param>
    public static IReadOnlyList<DiagramBlock> Find(string source, Func<string, bool>? draws = null) =>
    [
        .. LarikMarkdown.Parse(source).Descendants<FencedCodeBlock>().Select(Of).OfType<DiagramBlock>()
            .Where(block => draws?.Invoke(block.Language) ?? block.Language == "mermaid"),
    ];

    /// <summary>A fence that names its language, or null. Whether anything draws it is for the caller.</summary>
    public static DiagramBlock? Of(FencedCodeBlock block)
    {
        if (block.Info is not { Length: > 0 } language)
        {
            return null;
        }

        var code = block.Lines.ToString();
        var told = language == "mermaid" ? code : $"{language}\n{code}";
        return new(block.Line + 1, code, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(told))), language);
    }

    public static IReadOnlyList<DiagramResult> Draw(
        IReadOnlyList<DiagramBlock> blocks, Func<DiagramBlock, DiagramDrawing> draw,
        IReadOnlyDictionary<string, DiagramDrawing> known, CancellationToken cancellation = default) =>
    [
        .. blocks.Select(block =>
        {
            cancellation.ThrowIfCancellationRequested();
            return new DiagramResult(block, known.TryGetValue(block.Version, out var drawing) ? drawing : draw(block));
        }),
    ];

    /// <param name="known">Drawings by version. Those still in the text are kept, others dropped.</param>
    public static IReadOnlyList<DiagramResult> Draw(
        IReadOnlyList<DiagramBlock> blocks, Func<string, DiagramDrawing> draw,
        IReadOnlyDictionary<string, DiagramDrawing> known, CancellationToken cancellation = default) =>
        Draw(blocks, block => draw(block.Code), known, cancellation);
}
