using Larik.Markdown;

namespace Larik.Publishing;

/// <summary>One included document, in reading order. A null heading omits its title.</summary>
public sealed record Section(Guid Id, string? Heading, int Level, string Source);

/// <param name="Style">An independent CSL style.</param>
/// <param name="Sources">A CSL-JSON array.</param>
public sealed record PublicationRequest(IReadOnlyList<Section> Sections, string Style, string Sources);

/// <param name="Sources">CSL-JSON holding only the cited items.</param>
public sealed record Publication(string Markdown, byte[] Docx, string Sources);

/// <summary>Either a complete publication or the reasons there is none.</summary>
public sealed record PublishResult(Publication? Publication, IReadOnlyList<Diagnostic> Diagnostics);
