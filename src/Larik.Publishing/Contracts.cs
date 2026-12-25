using Larik.Markdown;

namespace Larik.Publishing;

/// <summary>One included document, in reading order. A null heading omits its title.</summary>
public sealed record Section(Guid Id, string? Heading, int Level, string Source, string Title = "");

/// <summary>The stored bytes of an image and their extension.</summary>
public sealed record PublicationImage(byte[] Bytes, string Extension);

/// <param name="Style">An independent CSL style.</param>
/// <param name="Sources">A CSL-JSON array.</param>
public sealed record PublicationRequest(IReadOnlyList<Section> Sections, string Style, string Sources)
{
    /// <summary>Asked only for images that included text places. Null means the bytes are not there.</summary>
    public Func<Guid, PublicationImage?> Images { get; init; } = _ => null;

    /// <summary>
    /// The picture of a fenced block for Word, or null to keep it as code. Mermaid is drawn unless the
    /// caller says otherwise.
    /// </summary>
    public Func<string, string, Larik.Markdown.DiagramDrawing?> Draw { get; init; } =
        (language, code) => language == "mermaid" ? DiagramRenderer.Draw(code) : null;

    /// <summary>The folder beside the output that holds its images.</summary>
    public string AssetsFolder { get; init; } = "assets";

    /// <summary>Titles of documents that links may name, to say which target was left out.</summary>
    public IReadOnlyDictionary<Guid, string> Titles { get; init; } = new Dictionary<Guid, string>();
}

/// <param name="Sources">CSL-JSON holding only the cited items.</param>
public sealed record Publication(string Markdown, byte[] Docx, string Sources)
{
    /// <summary>Image files by their name inside <see cref="PublicationRequest.AssetsFolder"/>.</summary>
    public IReadOnlyDictionary<string, byte[]> Assets { get; init; } = new Dictionary<string, byte[]>();
}

/// <summary>Either a complete publication or the reasons there is none.</summary>
public sealed record PublishResult(Publication? Publication, IReadOnlyList<Diagnostic> Diagnostics);
