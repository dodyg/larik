using Larik.Application;
using Rowles.LeanCorpus.Document;
using Rowles.LeanCorpus.Document.Fields;
using Rowles.LeanCorpus.Index.Indexer;
using Rowles.LeanCorpus.Search.Queries;
using Rowles.LeanCorpus.Search.Searcher;
using Rowles.LeanCorpus.Store;

namespace Larik.Search;

/// <summary>
/// P05 prototype of the disposable LeanCorpus cache. SQLite stays authoritative, so the cache can be
/// deleted and rebuilt at any time. O09 adds scopes, offsets and dirty-buffer overlays.
/// </summary>
public sealed class ProjectIndex : IDisposable
{
    private const string Marker = "larik-index";
    private readonly string directory;

    public ProjectIndex(string cacheDirectory)
    {
        directory = cacheDirectory;
        Directory.CreateDirectory(directory);
        var marker = Path.Combine(directory, Marker);
        if (!File.Exists(marker))
        {
            // Rebuild deletes files here, so never adopt a directory holding anything else.
            if (Directory.EnumerateFileSystemEntries(directory).Any())
            {
                throw new IOException("The index directory is not empty and is not a Larik index.");
            }

            File.WriteAllText(marker, "");
        }
    }

    /// <summary>Indexes the committed changes, then acknowledges exactly the generations it read.</summary>
    public void Drain(ISearchSource source)
    {
        var pending = source.ReadPending();
        if (pending.Count == 0)
        {
            return;
        }

        var documents = source.ReadDocuments().ToDictionary(document => document.NodeId);
        Write(writer =>
        {
            foreach (var entry in pending)
            {
                if (documents.TryGetValue(entry.NodeId, out var document))
                {
                    writer.UpdateDocument("id", document.NodeId.ToString("D"), Indexed(document));
                }
                else
                {
                    writer.DeleteDocuments(new TermQuery("id", entry.NodeId.ToString("D")));
                }
            }
        });
        foreach (var entry in pending)
        {
            source.Acknowledge(entry);
        }
    }

    public void Rebuild(ISearchSource source)
    {
        var pending = source.ReadPending();
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) != Marker)
            {
                File.Delete(file);
            }
        }

        var documents = source.ReadDocuments();
        Write(writer =>
        {
            foreach (var document in documents)
            {
                writer.AddDocument(Indexed(document));
            }
        });
        foreach (var entry in pending)
        {
            source.Acknowledge(entry);
        }
    }

    /// <summary>Nodes whose title or body contains the single literal word.</summary>
    public IReadOnlyList<Guid> Find(string word)
    {
        var term = word.ToLowerInvariant();
        using var searcher = new IndexSearcher(new MMapDirectory(directory));
        var found = new SortedSet<Guid>();
        foreach (var field in (string[])["title", "body"])
        {
            foreach (var hit in searcher.Search(new TermQuery(field, term), 1000).ScoreDocs)
            {
                found.Add(Guid.Parse(searcher.GetStoredFields(hit.DocId)["id"][0]));
            }
        }

        return [.. found];
    }

    public void Dispose()
    {
    }

    private static LeanDocument Indexed(SearchDocument source)
    {
        var document = new LeanDocument();
        document.Add(new StringField("id", source.NodeId.ToString("D")));
        document.Add(new TextField("title", source.Title));
        document.Add(new TextField("body", source.Body));
        return document;
    }

    private void Write(Action<IndexWriter> change)
    {
        using var writer = new IndexWriter(new MMapDirectory(directory), new IndexWriterConfig());
        change(writer);
        writer.Commit();
    }
}
