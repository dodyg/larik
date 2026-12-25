using Larik.Contracts;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Larik.Markdown;
using Markdig.Extensions.Footnotes;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Publishing;

/// <summary>
/// Builds Markdown and DOCX from one resolved plan. Anything that would be dropped, disclosed or
/// left unresolved stops the whole publication.
/// </summary>
public static class Publisher
{
    public static PublishResult Publish(PublicationRequest request) => Run(request, docx: true);

    /// <summary>The Markdown of a publication alone. A style is needed only if something is cited.</summary>
    public static PublishResult CompileMarkdown(PublicationRequest request) => Run(request, docx: false);

    private static PublishResult Run(PublicationRequest request, bool docx)
    {
        Origin.Demand("publish or export");
        var diagnostics = new List<Diagnostic>();
        try
        {
            var publication = Build(request, diagnostics, docx);
            return new(diagnostics.Any(d => d.Blocks) ? null : publication, diagnostics);
        }
        catch (PublicationException error)
        {
            diagnostics.Add(new(error.Code, 1, error.Message));
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            diagnostics.Add(new("invalid-sources", 1, "The sources are not a CSL-JSON array with keys."));
        }
        catch (DiagramException error)
        {
            diagnostics.Add(new("diagram", 1, error.Message));
        }

        return new(null, diagnostics);
    }

    /// <summary>A digest of part names and contents, which ignores ZIP timestamps.</summary>
    public static string DocxDigest(byte[] docx)
    {
        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        var text = new StringBuilder();
        foreach (var entry in zip.Entries.OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            using var content = entry.Open();
            text.Append(entry.FullName).Append(' ').Append(Convert.ToHexStringLower(SHA256.HashData(content))).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static Publication? Build(PublicationRequest request, List<Diagnostic> diagnostics, bool withDocx)
    {
        if (request.Sections.All(s => s.Heading is null && string.IsNullOrWhiteSpace(s.Source)))
        {
            throw new PublicationException("empty-selection", "Nothing is included.");
        }

        if (request.Sections.Any(s => s.Level is < 1 or > 6))
        {
            throw new PublicationException("invalid-heading", "Heading levels run from 1 to 6.");
        }

        var parts = new List<Part>();
        foreach (var section in request.Sections)
        {
            var analysis = LarikMarkdown.Analyze(section.Source);
            diagnostics.AddRange(analysis.Diagnostics);
            if (!analysis.Blocked)
            {
                parts.Add(new(section, analysis.PublicSource, LarikMarkdown.Parse(analysis.PublicSource)));
            }
        }

        if (diagnostics.Any(d => d.Blocks))
        {
            return null;
        }

        var assets = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        parts = [.. parts.Select(p => p with { Images = Preflight.Images(request, p, assets, diagnostics) })];
        if (diagnostics.Any(d => d.Blocks))
        {
            return null;
        }

        var plan = Plan.Create(parts, diagnostics, request.Titles);
        plan.AssetsFolder = Uri.EscapeDataString(request.AssetsFolder);
        if (diagnostics.Any(d => d.Blocks))
        {
            return null;
        }

        using var sources = JsonDocument.Parse(request.Sources);
        var cited = Cited(sources.RootElement, plan.Citations);
        var (clusters, bibliography) = plan.Citations.Count == 0
            ? ([], [])
            : Citations.Format(request.Style, cited, plan.Citations.Select(c => c.Citation).ToList());
        foreach (var image in parts.SelectMany(p => p.Images))
        {
            plan.Pictures[image.Link] = (image.Name, assets[image.Name]);
        }

        for (var i = 0; i < plan.Citations.Count; i++)
        {
            plan.Formatted.Add(plan.Citations[i].Inline, clusters[i]);
        }

        plan.Draw = request.Draw;
        var docx = withDocx ? DocxWriter.Write(plan, bibliography) : [];
        var markdown = MarkdownWriter.Write(plan, bibliography);
        if (markdown.Contains("larik://", StringComparison.OrdinalIgnoreCase))
        {
            throw new PublicationException("private-link", "An internal link would be exported literally.");
        }

        var sidecar = "[" + string.Join(",", cited.Select(c => c.GetRawText())) + "]";
        return new(markdown, docx, sidecar) { Assets = assets };
    }

    private static List<JsonElement> Cited(JsonElement sources, IReadOnlyList<PlannedCitation> citations)
    {
        var byId = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var item in sources.EnumerateArray())
        {
            if (!byId.TryAdd(item.GetProperty("id").ToString(), item))
            {
                throw new PublicationException("duplicate-source", "Two sources share a key.");
            }
        }

        var cited = new List<JsonElement>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in citations.SelectMany(c => c.Citation.Items))
        {
            if (!byId.TryGetValue(item.Id, out var source))
            {
                throw new PublicationException("unknown-source", $"No source has the key {item.Id}.");
            }

            if (seen.Add(item.Id))
            {
                cited.Add(source);
            }
        }

        return cited;
    }
}

internal sealed record Part(Section Section, string Source, MarkdownDocument Document)
{
    public IReadOnlyList<PlannedImage> Images { get; init; } = [];
}

internal sealed record PlannedCitation(CitationInline Inline, Citation Citation);

/// <summary>Reading order: citations, footnotes numbered globally and internal link targets.</summary>
internal sealed class Plan
{
    public required IReadOnlyList<Part> Parts { get; init; }

    public Func<string, string, Larik.Markdown.DiagramDrawing?> Draw { get; set; } = (_, _) => null;

    public List<PlannedCitation> Citations { get; } = [];

    public Dictionary<CitationInline, List<Span>> Formatted { get; } = [];

    public Dictionary<LinkInline, (string Name, byte[] Bytes)> Pictures { get; } = [];

    /// <summary>Global number of each definition, assigned at its first reference.</summary>
    public Dictionary<Footnote, int> Notes { get; } = [];

    public Dictionary<Guid, int> Anchors { get; } = [];

    public HashSet<int> Linked { get; } = [];

    public static bool IsInternal(string? url) => url?.StartsWith("larik:", StringComparison.OrdinalIgnoreCase) == true;

    public int? Target(string url)
    {
        const string prefix = "larik://document/";
        var id = url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? url[prefix.Length..].Split('#')[0] : "";
        return Guid.TryParse(id, out var target) && Anchors.TryGetValue(target, out var anchor) ? anchor : null;
    }

    public string AssetsFolder { get; set; } = "assets";

    private readonly List<string> _excluded = [];

    public static Plan Create(
        IReadOnlyList<Part> parts, List<Diagnostic> diagnostics, IReadOnlyDictionary<Guid, string> titles)
    {
        var plan = new Plan { Parts = parts };
        for (var i = 0; i < parts.Count; i++)
        {
            plan.Anchors.TryAdd(parts[i].Section.Id, i + 1);
        }

        var references = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in parts)
        {
            foreach (var block in Nodes(part.Document))
            {
                switch (block)
                {
                    case FencedCodeBlock { ClosingFencedCharCount: 0 } fence:
                        diagnostics.Add(new("unclosed-fence", fence.Line + 1, "A code fence is not closed."));
                        break;
                    case LinkReferenceDefinition definition when definition is not FootnoteLinkReferenceDefinition:
                        if (IsInternal(definition.Url)
                            || (definition.Label is { } label && !references.TryAdd(label, definition.Url) && references[label] != definition.Url))
                        {
                            diagnostics.Add(new("unsupported-content", definition.Line + 1, "A link definition is internal or conflicts with another."));
                        }

                        break;
                }
            }

            plan.Walk(part.Document.Where(b => b is not FootnoteGroup));
            foreach (var url in plan._excluded)
            {
                var id = url.Split('#')[0].Split('/')[^1];
                var name = Guid.TryParse(id, out var target) && titles.TryGetValue(target, out var title) ? $"“{title}”" : "text";
                diagnostics.Add(new(
                    "excluded-link", 1, $"{part.Section.Title}: a link to {name} that is left out keeps only its label.",
                    Blocks: false));
            }

            plan._excluded.Clear();
            foreach (var note in part.Document.Descendants<Footnote>().Where(n => !plan.Notes.ContainsKey(n)))
            {
                diagnostics.Add(new("unused-footnote", note.Line + 1, "A footnote is never referenced and would be lost."));
            }
        }

        return plan;
    }

    /// <summary>A block, its child blocks and their inlines, in reading order.</summary>
    public static IEnumerable<MarkdownObject> Nodes(Block block)
    {
        yield return block;
        if (block is ContainerBlock container)
        {
            foreach (var node in container.SelectMany(Nodes))
            {
                yield return node;
            }
        }
        else if (block is LeafBlock { Inline: { } inline })
        {
            foreach (var node in inline.Descendants())
            {
                yield return node;
            }
        }
    }

    private void Walk(IEnumerable<Block> blocks)
    {
        foreach (var node in blocks.SelectMany(Nodes))
        {
            switch (node)
            {
                case CitationInline citation:
                    Citations.Add(new(citation, new(citation.Items, citation.Span.Start, citation.Span.Length)));
                    break;
                case FootnoteLink { IsBackLink: false } link when !Notes.ContainsKey(link.Footnote):
                    Notes.Add(link.Footnote, Notes.Count + 1);
                    Walk(link.Footnote);
                    break;
                case LinkInline { IsImage: false, Url: { } url } when IsInternal(url):
                    if (Target(url) is { } anchor)
                    {
                        Linked.Add(anchor);
                    }
                    else
                    {
                        _excluded.Add(url);
                    }

                    break;
            }
        }
    }
}
