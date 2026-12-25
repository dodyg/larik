using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Larik.Contracts;
using Larik.Markdown;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Publishing;

/// <summary>A node of the included manuscript, with what it holds.</summary>
public sealed record EditableItem(Guid Id, Guid ParentId, string Kind, string Title, string Source, NodeDetails Details);

public sealed record EditableImage(AssetRecord Record, byte[]? Bytes);

/// <summary>What the writer may add to a bundle beyond titles, text and structure.</summary>
public static class EditableFields
{
    public const string Metadata = "metadata";
    public const string Synopsis = "synopsis";
    public const string Status = "status";
    public const string Target = "target";
    public const string ImageDetails = "image details";

    public static IReadOnlyList<string> All { get; } = [Metadata, Synopsis, Status, Target, ImageDetails];
}

/// <param name="Items">Depth first, parents before what they hold.</param>
public sealed record EditableRequest(
    IReadOnlyList<EditableItem> Items, IReadOnlySet<string> Fields, Func<Guid, EditableImage?> Images,
    IReadOnlyList<SourceEntry> Sources);

/// <summary>Every file of a bundle by relative path, or the reasons there is none.</summary>
public sealed record EditableBuild(IReadOnlyDictionary<string, byte[]>? Files, IReadOnlyList<Diagnostic> Diagnostics);

public sealed record EditableBundle(
    EditableManifest Manifest, IReadOnlyDictionary<string, string> Texts, IReadOnlyDictionary<string, byte[]> Images,
    IReadOnlyList<SourceEntry> Sources);

/// <summary>
/// A readable copy that can be imported again: one Markdown file per document, relative links and
/// images, citation tokens as written and the cited sources beside them. The same project gives the
/// same bytes.
/// </summary>
public static class Editable
{
    public const int Version = 1;
    public const string ManifestName = "larik-bundle.json";
    public const string SourcesName = "sources.json";
    private const string Internal = "larik://document/";
    private const long MaximumBytes = 512L << 20;

    public static EditableBuild Build(EditableRequest request)
    {
        var diagnostics = new List<Diagnostic>();
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var paths = Paths(request.Items);
        var images = new SortedDictionary<string, EditableAsset>(StringComparer.Ordinal);
        var cited = new HashSet<string>(StringComparer.Ordinal);
        var nodes = new List<EditableNode>();
        bool Has(string field) => request.Fields.Contains(field);

        foreach (var item in request.Items)
        {
            var path = paths[item.Id];
            nodes.Add(new(
                path, item.Kind, item.Title,
                Has(EditableFields.Synopsis) ? item.Details.Synopsis : null,
                Has(EditableFields.Status) ? item.Details.Status : null,
                Has(EditableFields.Target) ? item.Details.Target : null));
            if (item.Kind != NodeKinds.Document)
            {
                continue;
            }

            var analysis = LarikMarkdown.Analyze(item.Source);
            var text = item.Source;
            if (!Has(EditableFields.Metadata))
            {
                // Private lines that cannot be told apart cannot be left out safely.
                diagnostics.AddRange(analysis.Diagnostics.Select(d => d with { Message = $"{item.Title}: {d.Message}" }));
                if (analysis.Blocked)
                {
                    continue;
                }

                text = analysis.PublicSource;
            }

            foreach (var citation in LarikMarkdown.Parse(text).Descendants<CitationInline>())
            {
                cited.UnionWith(citation.Items.Select(i => i.Id));
            }

            text = Rewrite(text, (url, isImage, line) =>
            {
                if (isImage)
                {
                    var placement = new Placement(url, "", null, 0, 0, line);
                    if (placement.AssetId is not { } id)
                    {
                        return null;
                    }

                    if (request.Images(id) is not { Bytes: { } bytes } image)
                    {
                        diagnostics.Add(new("missing-image", line, $"{item.Title}, line {line}: the image file is missing or damaged."));
                        return null;
                    }

                    var record = image.Record;
                    var name = $"assets/{Convert.ToHexStringLower(SHA256.HashData(bytes))[..16]}.{record.Format}";
                    var detail = Has(EditableFields.ImageDetails);
                    files[name] = bytes;
                    images[name] = new(
                        name, detail ? record.FileName : Path.GetFileName(name),
                        detail ? record.Title : null, detail ? record.Description : null, detail ? record.Author : null,
                        detail ? record.Source : null, detail ? record.License : null, detail ? record.Tags : null);
                    return Relative(path, name);
                }

                if (!url.StartsWith(Internal, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                var parts = url[Internal.Length..].Split('#', 2);
                if (Guid.TryParse(parts[0], out var target) && paths.TryGetValue(target, out var to))
                {
                    return Relative(path, to) + (parts.Length > 1 ? "#" + parts[1] : "");
                }

                diagnostics.Add(new(
                    "excluded-link", line, $"{item.Title}: a link to text that is left out keeps only its label.", Blocks: false));
                return "";
            });
            if (text.Contains(Internal, StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(new("private-link", 1, $"{item.Title}: an internal link would be exported literally."));
            }

            files[path] = Encoding.UTF8.GetBytes(text);
        }

        var sources = request.Sources.Where(s => cited.Contains(s.Key)).OrderBy(s => s.Key, StringComparer.Ordinal).ToList();
        foreach (var key in cited.Where(k => sources.All(s => s.Key != k)).Order(StringComparer.Ordinal))
        {
            diagnostics.Add(new("unknown-source", 1, $"No source has the key {key}."));
        }

        if (sources.Count > 0)
        {
            files[SourcesName] = Encoding.UTF8.GetBytes(References.Array(sources.Select(s => s.Csl)) + "\n");
        }

        if (request.Items.Count == 0)
        {
            diagnostics.Add(new("empty-selection", 1, "Nothing is included."));
        }

        var manifest = new EditableManifest(
            Version, [.. EditableFields.All.Where(Has)], nodes, [.. images.Values]);
        files[ManifestName] = JsonSerializer.SerializeToUtf8Bytes(manifest, LarikJson.Default.EditableManifest);
        return new(diagnostics.Any(d => d.Blocks) ? null : files, diagnostics);
    }

    /// <summary>Writes into a folder that is new or empty, so that nothing there is replaced.</summary>
    public static ExportResult Write(string folder, IReadOnlyDictionary<string, byte[]> files)
    {
        Origin.Demand("export");
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (File.Exists(target) || (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()))
        {
            return new(ExportOutcome.Failed, "Choose a new or empty folder.");
        }

        var staged = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            foreach (var (name, bytes) in files)
            {
                var file = Path.Combine(staged, name.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            if (Directory.Exists(target))
            {
                Directory.Delete(target);
            }

            Directory.Move(staged, target);
            return new(ExportOutcome.Written);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try
            {
                Directory.Delete(staged, recursive: true);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
            }

            return new(ExportOutcome.Failed, error.Message);
        }
    }

    /// <summary>Reads a bundle. Everything in it is untrusted, so paths stay inside it and sizes are bounded.</summary>
    public static (EditableBundle? Bundle, string? Problem) Read(string folder)
    {
        var total = 0L;
        byte[] Take(string name)
        {
            var parts = name.Split('/');
            if (parts.Any(p => p is "" or "." or ".." || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            {
                throw new InvalidDataException($"{name} is not a path inside the bundle.");
            }

            var path = folder;
            foreach (var part in parts)
            {
                path = Path.Combine(path, part);
                if ((File.Exists(path) || Directory.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                {
                    throw new InvalidDataException($"{name} is a link.");
                }
            }

            var length = new FileInfo(path).Length;
            if ((total += length) > MaximumBytes || length > 32L << 20)
            {
                throw new InvalidDataException("The bundle is too large.");
            }

            return File.ReadAllBytes(path);
        }

        string Text(string name) => new UTF8Encoding(false, true).GetString(Take(name));

        try
        {
            var manifest = JsonSerializer.Deserialize(Take(ManifestName), LarikJson.Default.EditableManifest)!;
            if (manifest.Version != Version || manifest.Nodes.Count > 4000 || manifest.Assets.Count > 4000)
            {
                return (null, "This bundle is of a version or size that is not read.");
            }

            var texts = manifest.Nodes.Where(n => n.Kind == NodeKinds.Document)
                .ToDictionary(n => n.Path, n => Text(n.Path), StringComparer.Ordinal);
            var images = manifest.Assets.ToDictionary(a => a.File, a => Take(a.File), StringComparer.Ordinal);
            IReadOnlyList<SourceEntry> sources = [];
            if (File.Exists(Path.Combine(folder, SourcesName)))
            {
                var (entries, problem) = References.Read(Text(SourcesName));
                if (problem is not null)
                {
                    return (null, problem);
                }

                sources = entries;
            }

            return (new(manifest, texts, images, sources), null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
            or InvalidDataException or DecoderFallbackException or ArgumentException or NullReferenceException)
        {
            return (null, $"This is not a readable bundle. {error.Message}");
        }
    }

    /// <summary>
    /// Turns the relative links and images of a document back into project references. Anything else
    /// stays as written.
    /// </summary>
    public static string Restore(string path, string text, Func<string, Guid?> document, Func<string, Guid?> asset) =>
        Rewrite(text, (url, isImage, _) =>
        {
            var parts = url.Split('#', 2);
            if (parts[0].Length == 0 || parts[0].Contains(':') || Resolve(path, parts[0]) is not { } target)
            {
                return null;
            }

            return isImage
                ? asset(target) is { } image ? Placement.Scheme + image.ToString("N") : null
                : document(target) is { } id ? Internal + id.ToString("D") + (parts.Length > 1 ? "#" + parts[1] : "") : null;
        });

    /// <summary>
    /// Changes link and image destinations only. A null answer keeps one; an empty answer drops a
    /// link and keeps its label.
    /// </summary>
    private static string Rewrite(string text, Func<string, bool, int, string?> replace)
    {
        var edits = new Dictionary<int, (int Length, string Text)>();
        foreach (var link in LarikMarkdown.Parse(text).Descendants<LinkInline>())
        {
            if (link.Url is not { } url || replace(url, link.IsImage, link.Line + 1) is not { } next)
            {
                continue;
            }

            if (next.Length == 0)
            {
                var labelEnd = link.LastChild is { } last ? last.Span.End + 1 : link.Span.Start + 1;
                edits[link.Span.Start] = (1, "");
                edits[labelEnd] = (link.Span.End + 1 - labelEnd, "");
                continue;
            }

            var span = link.Reference is { } definition ? definition.UrlSpan : link.UrlSpan;
            if (span.Start >= 0 && span.Length > 0)
            {
                edits[span.Start] = (span.Length, next);
            }
        }

        var output = new StringBuilder(text);
        foreach (var (start, edit) in edits.OrderByDescending(e => e.Key))
        {
            output.Remove(start, edit.Length).Insert(start, edit.Text);
        }

        return output.ToString();
    }

    /// <summary>A file or folder for every node: its place among its siblings and a plain form of its title.</summary>
    private static Dictionary<Guid, string> Paths(IReadOnlyList<EditableItem> items)
    {
        var paths = new Dictionary<Guid, string>();
        var counts = new Dictionary<Guid, int>();
        foreach (var item in items)
        {
            var parent = paths.ContainsKey(item.ParentId) ? item.ParentId : Guid.Empty;
            var number = counts[parent] = counts.GetValueOrDefault(parent) + 1;
            var plain = new string([.. item.Title.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-')]).Trim('-');
            var name = $"{number:000}-{(plain.Length > 40 ? plain[..40] : plain)}".TrimEnd('-');
            var prefix = parent == Guid.Empty ? "" : paths[parent] + "/";
            paths[item.Id] = prefix + name + (item.Kind == NodeKinds.Document ? ".md" : "");
        }

        return paths;
    }

    private static string Relative(string from, string to)
    {
        var here = from.Split('/')[..^1];
        var there = to.Split('/');
        var shared = 0;
        while (shared < here.Length && shared < there.Length - 1 && here[shared] == there[shared])
        {
            shared++;
        }

        var path = string.Concat(Enumerable.Repeat("../", here.Length - shared)) + string.Join('/', there[shared..]);
        return string.Join('/', path.Split('/').Select(p => p == ".." ? p : Uri.EscapeDataString(p)));
    }

    /// <summary>The bundle path a relative destination names, or null when it leaves the bundle.</summary>
    private static string? Resolve(string from, string url)
    {
        var parts = from.Split('/').SkipLast(1).ToList();
        foreach (var part in Uri.UnescapeDataString(url).Split('/'))
        {
            if (part == "..")
            {
                if (parts.Count == 0)
                {
                    return null;
                }

                parts.RemoveAt(parts.Count - 1);
            }
            else if (part is not ("" or "."))
            {
                parts.Add(part);
            }
        }

        return string.Join('/', parts);
    }
}
