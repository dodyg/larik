using Larik.Contracts;
using Larik.Desktop;
using Larik.Publishing;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.R02;

public sealed class ReferenceTests
{
    private const string Multilingual = """
        [
          {"id":"smith2020","type":"book","title":"Walls","author":[{"family":"Smith","given":"Ana"}],
           "issued":{"date-parts":[[2020]]},"note":"PRIVATE-NOTE","x-shelf":"B4"},
          {"id":"tanaka2019","type":"book","title":"\u57ce\u58c1","author":[{"family":"\u7530\u4e2d","given":"\u82b1"}],
           "issued":{"date-parts":[[2019]]}},
          {"id":"uncited","type":"book","title":"UNCITED-TITLE","author":[{"family":"Zed"}]}
        ]
        """;

    private static string Style => Path.Combine(
        AppContext.BaseDirectory, "third-party", "chicago-author-date.csl");

    private static async Task<Guid> Chapter(Window window, string title, string text)
    {
        var id = window.Workspace.CreateDocument(title);
        window.Workspace.Replace(id, text);
        await window.Workspace.FlushAsync();
        return id;
    }

    private static async Task<string> Export(Window window)
    {
        var path = Path.Combine(window.Root, "out.md");
        var result = await window.Workspace.ExportMarkdownAsync(path, new HashSet<Guid>(), confirmedReplace: true);
        return result.Outcome == ExportOutcome.Written ? await File.ReadAllTextAsync(path) : result.Reason!;
    }

    private static async Task<Window> WithSources()
    {
        var window = new Window();
        var file = Path.Combine(window.Root, "sources.json");
        await File.WriteAllTextAsync(file, Multilingual);
        await window.Workspace.ImportSourcesAsync(file);
        window.Workspace.Style = Style;
        return window;
    }

    [Test]
    public async Task Sources_are_kept_offline_and_a_corrected_author_updates_every_citation()
    {
        using var window = await WithSources();
        await Chapter(window, "one", "First [@smith2020, p. 4].\n\nSecond [@smith2020].\n");
        await window.ReopenAsync();
        var source = window.Workspace.Sources.Single(s => s.Key == "smith2020");
        var fields = References.Describe(source.Csl) with { Family = "Smythe" };

        await window.Workspace.SaveSourcesAsync([source with { Csl = References.With(source.Csl, fields)! }]);
        var text = await Export(window);

        await Assert.That(text.Split("Smythe 2020").Length - 1).IsGreaterThanOrEqualTo(2);
        await Assert.That(text).DoesNotContain("Smith");
        await Assert.That(window.Workspace.SourcesJson()).Contains("x-shelf");
        await Assert.That(window.Workspace.Sources.Count).IsEqualTo(3);
    }

    [Test]
    public async Task An_unresolved_citation_stops_publication_and_ambiguous_keys_are_refused()
    {
        using var window = await WithSources();
        await Chapter(window, "one", "Claim [@nobody].\n");

        await Assert.That(await Export(window)).Contains("nobody");
        var clash = await window.Workspace.SaveSourcesAsync(
            [new BibliographySource(Guid.NewGuid(), "SMITH2020", "{\"id\":\"SMITH2020\"}")]);
        await Assert.That(clash).IsEqualTo(Rejection.DuplicateSource);
        await Assert.That(References.Read("[{\"id\":\"a\"},{\"id\":\"A\"}]").Problem).IsNotNull();
        await Assert.That(References.Citation("bad key")).IsNull();
    }

    [Test]
    public async Task Reordered_multilingual_chapters_keep_their_own_notes_and_list_each_source_once()
    {
        using var window = await WithSources();
        var one = await Chapter(window, "one", "Body [@smith2020].[^a]\n\n[^a]: Note one [@tanaka2019].\n");
        var two = await Chapter(window, "two", "\u57ce [@tanaka2019].[^a]\n\n[^a]: Note two [@smith2020].\n");
        var excluded = await Chapter(window, "left out", "Secret [@uncited].\n");
        var left = new HashSet<Guid> { excluded };
        var path = Path.Combine(window.Root, "out.md");

        await window.Workspace.ExportMarkdownAsync(path, left, confirmedReplace: true);
        var before = await File.ReadAllTextAsync(path);
        window.Workspace.Move(two, window.Workspace.ManuscriptId, 0);
        await window.Workspace.ExportMarkdownAsync(path, left, confirmedReplace: true);
        var after = await File.ReadAllTextAsync(path);

        await Assert.That(after.IndexOf("Note two", StringComparison.Ordinal))
            .IsLessThan(after.IndexOf("Note one", StringComparison.Ordinal));
        foreach (var text in new[] { before, after })
        {
            await Assert.That(text).Contains("[^1]").And.Contains("[^2]");
            await Assert.That(text.Split("*Walls*").Length - 1).IsEqualTo(1);
            await Assert.That(text).DoesNotContain("UNCITED-TITLE").And.DoesNotContain("PRIVATE-NOTE");
        }
    }

    [Test]
    public async Task Sources_survive_a_backup_copy_and_citations_go_in_as_keys()
    {
        using var window = await WithSources();
        var id = await Chapter(window, "one", "Claim .\n");

        await Assert.That(window.Workspace.InsertCitation(id, 6, "smith2020", "14-16")).IsTrue();
        await window.ReopenAsync();

        await Assert.That(window.Workspace.Stored(id)).IsEqualTo("Claim [@smith2020, p. 14-16].\n");
        await Assert.That(window.Workspace.Sources.Select(s => s.Key))
            .IsEquivalentTo(new[] { "smith2020", "tanaka2019", "uncited" });
    }
}
