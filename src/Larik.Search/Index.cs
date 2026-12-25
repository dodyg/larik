using System.Security.Cryptography;
using System.Text;
using Larik.Contracts;
using Larik.Core;
using Larik.Markdown;
using Markdig.Syntax;
using Rowles.LeanCorpus.Document;
using Rowles.LeanCorpus.Document.Fields;
using Rowles.LeanCorpus.Index.Indexer;
using Rowles.LeanCorpus.Search.Queries;
using Rowles.LeanCorpus.Search.Searcher;
using Rowles.LeanCorpus.Store;

namespace Larik.Search;

public enum SearchArea
{
    Manuscript,
    Research,
    Trash,
    Assets,
}

public enum SearchScope
{
    /// <summary>Manuscript, Research and the asset library. Never Trash.</summary>
    Project,
    Manuscript,
    Research,
    Trash,
}

/// <summary>
/// One searchable piece: a title, synopsis, paragraph, metadata value, comment or asset field.
/// <see cref="Start"/> is where <see cref="Text"/> begins in the document's source, for body text, and
/// where the paragraph begins for the metadata of a paragraph.
/// </summary>
public sealed record SearchEntry(
    Guid OwnerId, SearchArea Area, string Path, string Field, string Text, int Start, string Basis);

/// <param name="Start">Where to go in the document's source.</param>
/// <param name="Basis">Digest of the text the result was found in.</param>
public sealed record SearchHit(
    Guid OwnerId, SearchArea Area, string Path, string Field, string Excerpt, int Start, int Length, string Basis)
{
    /// <summary>False as soon as the document differs from what was searched.</summary>
    public bool IsCurrent(string source) => Corpus.Digest(source) == Basis;
}

/// <summary>Everything that can be found, read from the project state and the open buffers.</summary>
public static class Corpus
{
    public static IReadOnlyList<SearchEntry> Build(ProjectState state, IReadOnlyDictionary<Guid, string>? unsaved = null)
    {
        var nodes = Engine.Snapshot(state).Nodes;
        var byId = nodes.ToDictionary(n => n.NodeId);
        var research = Engine.Research(state);
        var comments = Engine.Threads(state).ToLookup(t => t.DocumentId);
        var entries = new List<SearchEntry>();
        foreach (var node in InBinderOrder(nodes))
        {
            var names = new List<string>();
            var root = node.NodeId;
            for (var at = node; ; at = byId[at.ParentId])
            {
                names.Insert(0, at.Title);
                // The system roots are not listed themselves; the walk ends below one of them.
                root = at.ParentId == Guid.Empty ? at.NodeId : at.ParentId;
                if (!byId.ContainsKey(at.ParentId))
                {
                    break;
                }
            }

            var area = root == state.RootId ? SearchArea.Manuscript : root == research ? SearchArea.Research : SearchArea.Trash;
            var path = string.Join(" / ", names);
            var source = node.Kind != NodeKinds.Document ? ""
                : unsaved is not null && unsaved.TryGetValue(node.NodeId, out var typed) ? typed
                : Engine.Source(state, node.NodeId);
            var read = Known.GetValue(source, Read);
            var basis = read.Basis;

            void Add(string field, string text, int start = 0)
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    entries.Add(new(node.NodeId, area, path, field, text, start, basis));
                }
            }

            Add("title", node.Title);
            Add("synopsis", node.Details?.Synopsis ?? "");
            foreach (var piece in read.Pieces)
            {
                Add(piece.Field, piece.Text, piece.Start);
            }

            foreach (var comment in comments[node.NodeId].SelectMany(t => t.Comments))
            {
                Add("comment", comment.Body);
            }
        }

        foreach (var asset in Engine.Assets(state))
        {
            var basis = Digest("");
            foreach (var (field, text) in new[]
            {
                ("title", asset.Title), ("description", asset.Description), ("tags", string.Join(", ", asset.Tags)),
                ("author", asset.Author), ("source", asset.Source), ("license", asset.License), ("file name", asset.FileName),
            })
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    entries.Add(new(asset.AssetId, SearchArea.Assets, "Assets / " + asset.Title, field, text, 0, basis));
                }
            }
        }

        return entries;
    }

    public static string Digest(string source) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));

    /// <summary>A text as it was read, for as long as something holds that text.</summary>
    private sealed record Reading(string Basis, IReadOnlyList<(string Field, string Text, int Start)> Pieces);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, Reading> Known = [];

    private static Reading Read(string source)
    {
        var pieces = new List<(string Field, string Text, int Start)>();
        AddSource(source, (field, text, start) => pieces.Add((field, text, start)));
        return new(Digest(source), pieces);
    }

    private static void AddSource(string source, Action<string, string, int> add)
    {
        if (source.Length == 0)
        {
            return;
        }

        // Prose, without the header and the directives, with positions mapped back into the source.
        var analysis = LarikMarkdown.Private(source);
        var (counted, line) = (0, 1);
        var paragraphs = new List<(int Start, int Line)>();
        foreach (var block in LarikMarkdown.Parse(analysis.PublicSource).Descendants<LeafBlock>())
        {
            if (block.Span.Length <= 0)
            {
                continue;
            }

            var start = analysis.Map.ToSource(block.Span.Start);
            var end = Math.Min(source.Length, analysis.Map.ToSource(block.Span.End) + 1);
            if (end > start)
            {
                add("body", source[start..end], start);
                // Counted on from the block before, except for notes, which are listed out of order.
                line = start >= counted
                    ? line + source.AsSpan(counted, start - counted).Count('\n')
                    : source.AsSpan(0, start).Count('\n') + 1;
                counted = start;
                paragraphs.Add((start, line));
            }
        }

        foreach (var block in Metadata.Read(source))
        {
            var at = block.Scope == MetadataScope.Document
                ? 0
                : paragraphs.Where(p => p.Line > block.Line).Select(p => p.Start).DefaultIfEmpty(0).Min();
            foreach (var field in block.Fields)
            {
                add("metadata " + field.Key, string.Join(", ", field.Values), at);
            }
        }
    }

    private static IEnumerable<NodeSnapshot> InBinderOrder(IReadOnlyList<NodeSnapshot> nodes)
    {
        var ids = nodes.Select(n => n.NodeId).ToHashSet();
        var children = nodes.ToLookup(n => n.ParentId);
        var pending = new Stack<NodeSnapshot>(nodes.Where(n => !ids.Contains(n.ParentId)).Reverse());
        while (pending.TryPop(out var node))
        {
            yield return node;
            foreach (var child in children[node.NodeId].OrderByDescending(n => n.Position))
            {
                pending.Push(child);
            }
        }
    }
}

/// <summary>
/// The LeanCorpus cache of the corpus, outside the project. It only narrows down where to look, so it
/// can be deleted and rebuilt at any time, and an entry that no longer matches gives no result.
/// </summary>
public sealed class SearchIndex : IDisposable
{
    private const string Marker = "larik-search";
    private readonly string directory;
    private readonly Lock gate = new();
    private readonly Dictionary<Guid, List<SearchEntry>> indexed = [];
    private bool fresh = true;

    public SearchIndex(string cacheDirectory)
    {
        directory = cacheDirectory;
        Directory.CreateDirectory(directory);
        var marker = Path.Combine(directory, Marker);
        if (!File.Exists(marker))
        {
            // Rebuilding deletes files here, so never adopt a directory holding anything else.
            if (Directory.EnumerateFileSystemEntries(directory).Any())
            {
                throw new IOException("The index directory is not empty and is not a Larik index.");
            }

            File.WriteAllText(marker, "");
        }
    }

    /// <summary>Brings the cache up to the entries, touching only what changed. Returns how many owners did.</summary>
    public int Update(IReadOnlyList<SearchEntry> entries)
    {
        lock (gate)
        {
            if (fresh)
            {
                Clear();
            }

            var owners = entries.GroupBy(e => e.OwnerId).ToDictionary(g => g.Key, g => g.ToList());
            var changed = owners.Where(o => !indexed.TryGetValue(o.Key, out var known) || !Same(known, o.Value)).Select(o => o.Key).ToList();
            var gone = indexed.Keys.Where(id => !owners.ContainsKey(id)).ToList();
            if (changed.Count + gone.Count > 0 || fresh)
            {
                using var writer = new IndexWriter(new MMapDirectory(directory), new IndexWriterConfig());
                foreach (var id in changed.Concat(gone))
                {
                    writer.DeleteDocuments(new TermQuery("owner", id.ToString("N")));
                }

                writer.Commit();
                foreach (var id in changed)
                {
                    foreach (var word in owners[id].SelectMany(e => Matching.Words(e.Text)).Select(w => w.Folded).Distinct())
                    {
                        var document = new LeanDocument();
                        document.Add(new StringField("owner", id.ToString("N")));
                        document.Add(new StringField("word", word));
                        writer.AddDocument(document);
                    }
                }

                writer.Commit();
            }

            foreach (var id in gone)
            {
                indexed.Remove(id);
            }

            foreach (var id in changed)
            {
                indexed[id] = owners[id];
            }

            fresh = false;
            return changed.Count + gone.Count;
        }
    }

    /// <summary>Entries of the scope that hold every word of the query, in binder order.</summary>
    public IReadOnlyList<SearchHit> Search(IReadOnlyList<SearchEntry> entries, string query, SearchScope scope)
    {
        var words = Matching.Words(query).Select(w => w.Folded).ToList();
        if (words.Count == 0)
        {
            return [];
        }

        HashSet<Guid> owners;
        lock (gate)
        {
            // Under one lock, or an older search could put its text back in between.
            Update(entries);
            owners = Holding(words);
        }

        return
        [
            .. entries
                .Where(e => owners.Contains(e.OwnerId) && InScope(e.Area, scope))
                .Select(e => (Entry: e, Match: Matching.Find(e.Text, words)))
                .Where(found => found.Match is not null)
                .Select(found => Hit(found.Entry, found.Match!)),
        ];
    }

    /// <summary>Deletes every word from the disk, for when a text is deleted for good. The next search reads all again.</summary>
    public void Erase()
    {
        lock (gate)
        {
            fresh = true;
            Clear();
        }
    }

    public void Dispose()
    {
    }

    /// <summary>Texts read before are the same objects, so this mostly compares references.</summary>
    private static bool Same(List<SearchEntry> known, List<SearchEntry> now) =>
        known.Count == now.Count && known.Zip(now).All(pair => pair.First.Field == pair.Second.Field && pair.First.Text == pair.Second.Text);

    private static bool InScope(SearchArea area, SearchScope scope) => scope switch
    {
        SearchScope.Manuscript => area == SearchArea.Manuscript,
        SearchScope.Research => area == SearchArea.Research,
        SearchScope.Trash => area == SearchArea.Trash,
        _ => area != SearchArea.Trash,
    };

    private static SearchHit Hit(SearchEntry entry, Match match)
    {
        var from = Math.Max(0, match.Start - 40);
        var to = Math.Min(entry.Text.Length, match.Start + match.Length + 40);
        from -= from > 0 && char.IsLowSurrogate(entry.Text[from]) ? 1 : 0;
        to += to < entry.Text.Length && char.IsLowSurrogate(entry.Text[to]) ? 1 : 0;
        var excerpt = entry.Text[from..to].ReplaceLineEndings(" ");

        // Only body text is at a position of the source; other fields lead to their paragraph.
        var (start, length) = entry.Field == "body" ? (entry.Start + match.Start, match.Length) : (entry.Start, 0);
        return new(entry.OwnerId, entry.Area, entry.Path, entry.Field, excerpt, start, length, entry.Basis);
    }

    private HashSet<Guid> Holding(List<string> words)
    {
        lock (gate)
        {
            HashSet<Guid>? found = null;
            using var searcher = new IndexSearcher(new MMapDirectory(directory));
            foreach (var word in words.Distinct())
            {
                var holding = searcher.Search(new TermQuery("word", word), 100_000).ScoreDocs
                    .Select(hit => Guid.ParseExact(searcher.GetStoredFields(hit.DocId)["owner"][0], "N"))
                    .ToHashSet();
                if (found is null)
                {
                    found = holding;
                }
                else
                {
                    found.IntersectWith(holding);
                }
            }

            return found ?? [];
        }
    }

    private void Clear()
    {
        indexed.Clear();
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) != Marker)
            {
                File.Delete(file);
            }
        }
    }
}
