using System.Text;
using Larik.Contracts;
using Larik.Markdown;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larik.Application;

/// <summary>What the bytes of an image are, or why they are not taken.</summary>
public sealed record ImageFacts(string? Format, int Width, int Height, string? Problem);

public enum ImageState
{
    /// <summary>Read and checked; it goes into the library and the reference is rewritten.</summary>
    Ready,

    /// <summary>Outside the chosen folder. It is read only with the writer's consent.</summary>
    Outside,
    Missing,

    /// <summary>A web or other address. It is never fetched and stays as written.</summary>
    Remote,
    Refused,
}

/// <param name="Start">Where the destination is written in the source.</param>
public sealed record ImageReference(int Start, int Length, string Url, string? Path, ImageState State, string? Problem);

public sealed record StagedItem(
    Guid Id, Guid ParentId, string Kind, string Title, string SourcePath, string Text,
    IReadOnlyList<ImageReference> Images);

/// <summary>An import that has been read and not applied. Nothing in the project has changed.</summary>
/// <param name="Items">Depth first, so that a folder comes before what is in it.</param>
public sealed record StagedFiles(
    IReadOnlyList<StagedItem> Items,
    IReadOnlyDictionary<string, byte[]> Images,
    IReadOnlyList<string> Refused,
    IReadOnlyList<string> MissingLinks)
{
    public IReadOnlyList<string> Outside =>
        [.. Items.SelectMany(i => i.Images).Where(i => i.State == ImageState.Outside).Select(i => i.Path!)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
}

/// <summary>What an accepted import adds.</summary>
public sealed record PreparedImport(
    IReadOnlyList<ImportedNode> Nodes, IReadOnlyList<AssetRecord> Assets, IReadOnlyList<string> Problems);

/// <summary>
/// Reads Markdown files and folders into a preview, then turns an accepted preview into one command.
/// Links that are not followed: symbolic links and junctions are left out, so nothing outside the
/// chosen folder is read without being named.
/// </summary>
public static class MarkdownImport
{
    public const int MaximumDocuments = 2000;
    public const int MaximumBytes = 10 << 20;
    public const int MaximumImageBytes = 20 << 20;
    private const long MaximumStagedImages = 256L << 20;

    public static StagedFiles Stage(
        IReadOnlyList<string> chosen, Func<byte[], ImageFacts> inspect, Func<Guid> newId,
        CancellationToken cancellation = default)
    {
        var items = new List<StagedItem>();
        var images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var refused = new List<string>();
        var missing = new List<string>();
        var staged = 0L;

        ImageReference Reference(int start, int length, string url, string directory, string root)
        {
            ImageReference Result(ImageState state, string? path = null, string? problem = null) =>
                new(start, length, url, path, state, problem);

            if (Local(url, directory) is not { } path)
            {
                return Result(ImageState.Remote);
            }

            if (!IsWithin(path, root) || HasLink(path, root))
            {
                return Result(ImageState.Outside, path);
            }

            if (!File.Exists(path))
            {
                return Result(ImageState.Missing, path);
            }

            if (images.ContainsKey(path))
            {
                return Result(ImageState.Ready, path);
            }

            var file = new FileInfo(path);
            if (file.Length > MaximumImageBytes || staged + file.Length > MaximumStagedImages)
            {
                return Result(ImageState.Refused, path, "The image is too large, or the import holds too many.");
            }

            var bytes = File.ReadAllBytes(path);
            if (inspect(bytes).Problem is { } problem)
            {
                return Result(ImageState.Refused, path, problem);
            }

            images.Add(path, bytes);
            staged += bytes.Length;
            return Result(ImageState.Ready, path);
        }

        StagedItem? Document(string path, Guid parent, string root)
        {
            cancellation.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            if (new FileInfo(path).Length > MaximumBytes)
            {
                refused.Add($"{name}: larger than 10 MB.");
                return null;
            }

            string text;
            try
            {
                var bytes = File.ReadAllBytes(path).AsSpan();
                // A byte order mark says how the file is stored; it is not part of the text.
                text = new UTF8Encoding(false, true).GetString(bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[3..] : bytes);
            }
            catch (DecoderFallbackException)
            {
                refused.Add($"{name}: not UTF-8 text.");
                return null;
            }

            if (text.Contains('\0'))
            {
                refused.Add($"{name}: not a text file.");
                return null;
            }

            var references = new List<ImageReference>();
            var directory = Path.GetDirectoryName(path)!;
            foreach (var link in LarikMarkdown.Parse(text).Descendants<LinkInline>())
            {
                var url = link.Url ?? "";
                if (link.IsImage)
                {
                    // A reference style image keeps its address in the definition.
                    var span = link.Reference is { } definition ? definition.UrlSpan : link.UrlSpan;
                    if (span.Start >= 0 && span.Length > 0 && !url.StartsWith(Placement.Scheme, StringComparison.OrdinalIgnoreCase))
                    {
                        references.Add(Reference(span.Start, span.Length, url, directory, root));
                    }
                }
                else if (Local(url, directory) is { } target && IsWithin(target, root) && !File.Exists(target) && !Directory.Exists(target))
                {
                    missing.Add($"{name}: {url}");
                }
            }

            var title = Path.GetFileNameWithoutExtension(path);
            return new(
                newId(), parent, NodeKinds.Document, title.Length > 200 ? title[..200] : title, path, text,
                [.. references.DistinctBy(r => r.Start)]);
        }

        List<StagedItem> Folder(string path, Guid parent, string root)
        {
            cancellation.ThrowIfCancellationRequested();
            var id = newId();
            var inside = new List<StagedItem>();
            foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos()
                         .Where(e => (e.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) == 0)
                         .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Name, StringComparer.Ordinal))
            {
                if (entry is DirectoryInfo)
                {
                    inside.AddRange(Folder(entry.FullName, id, root));
                }
                else if (IsMarkdown(entry.Name) && items.Count + inside.Count < MaximumDocuments
                         && Document(entry.FullName, id, root) is { } document)
                {
                    inside.Add(document);
                }
                else if (IsMarkdown(entry.Name) && items.Count + inside.Count >= MaximumDocuments)
                {
                    refused.Add($"{entry.Name}: more than {MaximumDocuments} documents at once.");
                }
            }

            if (inside.Count == 0)
            {
                return [];
            }

            var name = Path.GetFileName(path);
            inside.Insert(0, new(id, parent, NodeKinds.Folder, name.Length is 0 ? "Imported" : name, path, "", []));
            return inside;
        }

        foreach (var selected in chosen.Select(Path.GetFullPath))
        {
            if (Directory.Exists(selected))
            {
                var root = Path.TrimEndingDirectorySeparator(selected);
                items.AddRange(Folder(root, Guid.Empty, root));
            }
            else if (File.Exists(selected) && IsMarkdown(selected))
            {
                if (Document(selected, Guid.Empty, Path.GetDirectoryName(selected)!) is { } document)
                {
                    items.Add(document);
                }
            }
            else
            {
                refused.Add($"{Path.GetFileName(selected)}: not a Markdown file or a folder.");
            }
        }

        return new(items, images, refused, missing);
    }

    /// <summary>
    /// Turns the preview into what one command adds. Only image destinations that were resolved are
    /// rewritten; every other character stays.
    /// </summary>
    /// <param name="consented">Paths outside the chosen folder the writer allowed.</param>
    /// <param name="existing">The library, so that the same image is not catalogued twice.</param>
    /// <param name="store">Keeps the bytes of an original and answers with their digest.</param>
    public static PreparedImport Prepare(
        StagedFiles staged, Guid destination, IReadOnlySet<string> consented, IReadOnlyList<AssetRecord> existing,
        Func<byte[], ImageFacts> inspect, Func<byte[], string, string> store, Func<Guid> newId)
    {
        var byDigest = existing.GroupBy(a => a.Digest).ToDictionary(g => g.Key, g => g.First().AssetId);
        var byPath = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var assets = new List<AssetRecord>();
        var problems = new List<string>();

        Guid? Catalogue(ImageReference image)
        {
            if (byPath.TryGetValue(image.Path!, out var known))
            {
                return known;
            }

            if (!staged.Images.TryGetValue(image.Path!, out var bytes))
            {
                var file = new FileInfo(image.Path!);
                if (!file.Exists || file.Length > MaximumImageBytes)
                {
                    problems.Add($"{image.Url}: missing or too large.");
                    return null;
                }

                bytes = File.ReadAllBytes(file.FullName);
            }

            var facts = inspect(bytes);
            if (facts.Format is not { } format)
            {
                problems.Add($"{image.Url}: {facts.Problem}");
                return null;
            }

            var digest = store(bytes, format);
            if (!byDigest.TryGetValue(digest, out var id))
            {
                var name = Path.GetFileName(image.Path!);
                id = newId();
                byDigest.Add(digest, id);
                assets.Add(new AssetRecord(
                    id, Guid.Empty, name, Path.GetFileNameWithoutExtension(name), "", [], "", "", "", digest, format,
                    bytes.Length, facts.Width, facts.Height));
            }

            byPath.Add(image.Path!, id);
            return id;
        }

        var nodes = new List<ImportedNode>();
        foreach (var item in staged.Items)
        {
            var text = new StringBuilder(item.Text);
            foreach (var image in item.Images.OrderByDescending(i => i.Start))
            {
                var allowed = image.State == ImageState.Ready
                    || (image.State == ImageState.Outside && consented.Contains(image.Path!));
                if (allowed && Catalogue(image) is { } asset)
                {
                    text.Remove(image.Start, image.Length).Insert(image.Start, Placement.Scheme + asset.ToString("N"));
                }
                else if (!allowed && image.State != ImageState.Remote)
                {
                    problems.Add($"{item.Title}: {image.Url} was not copied and stays as written.");
                }
            }

            nodes.Add(new(
                item.Id, item.ParentId == Guid.Empty ? destination : item.ParentId, item.Kind, item.Title,
                text.ToString(), item.Kind == NodeKinds.Document ? newId() : Guid.Empty));
        }

        return new(nodes, assets, problems);
    }

    private static bool IsMarkdown(string name) =>
        name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase);

    /// <summary>The file a relative or rooted path names, or null for an address with a scheme.</summary>
    private static string? Local(string url, string directory)
    {
        var end = url.IndexOfAny(['#', '?']);
        var path = Uri.UnescapeDataString(end < 0 ? url : url[..end]);
        var colon = path.IndexOf(':');
        // A drive letter is a path; any longer scheme is an address. Network shares are addresses too.
        if (path.Length == 0 || colon > 1 || path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)
            || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return null;
        }

        return Path.GetFullPath(path, directory);
    }

    private static bool IsWithin(string path, string root) => path.StartsWith(
        Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static bool HasLink(string path, string root)
    {
        for (var at = path; at is not null && IsWithin(at, root); at = Path.GetDirectoryName(at))
        {
            if ((File.Exists(at) || Directory.Exists(at)) && File.GetAttributes(at).HasFlag(FileAttributes.ReparsePoint))
            {
                return true;
            }
        }

        return false;
    }
}
