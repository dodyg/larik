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
        var fields = References.Describe(source.Csl) with { Authors = "Smythe, Ana" };

        await window.Workspace.SaveSourcesAsync([source with { Csl = References.With(source.Csl, fields)! }]);
        var text = await Export(window);

        await Assert.That(text.Split("Smythe 2020").Length - 1).IsGreaterThanOrEqualTo(2);
        await Assert.That(text).DoesNotContain("Smith");
        await Assert.That(window.Workspace.SourcesJson()).Contains("x-shelf");
        await Assert.That(window.Workspace.Sources.Count).IsEqualTo(3);
    }

    [Test]
    public async Task A_journal_article_holds_several_authors_where_it_appeared_and_its_doi()
    {
        using var window = await WithSources();
        var csl = References.With(null, new("lee2021", "article-journal", "Tides", "Lee, Sam\nDiaz, Mar\nWorld Health Organization",
            "2021", "Sea Studies", "12", "101-118", "https://doi.org/10.1000/tide"))!;
        await window.Workspace.SaveSourcesAsync([new BibliographySource(Guid.NewGuid(), "lee2021", csl)]);
        await Chapter(window, "one", "Claim [@lee2021].\n");

        var text = await Export(window);

        await Assert.That(text).Contains("Lee, Sam").And.Contains("Mar Diaz").And.Contains("World Health Organization")
            .And.Contains("*Sea Studies* 12").And.Contains("101\u201318").And.Contains("https://doi.org/10.1000/tide")
            .And.DoesNotContain("doi.org/https");
        var fields = References.Describe(csl);
        await Assert.That(fields.Authors).IsEqualTo("Lee, Sam\nDiaz, Mar\nWorld Health Organization");
        await Assert.That(fields.Doi).IsEqualTo("10.1000/tide");
    }

    [Test]
    public async Task Changing_one_author_keeps_what_the_others_held_and_what_the_form_does_not_show()
    {
        const string csl = """
            {"id":"a","type":"dataset","title":"T","volume":3,"x-shelf":"B4","author":[
              {"family":"Gogh","given":"Vincent","non-dropping-particle":"van"},
              {"family":"King","given":"Martin","suffix":"Jr."},{"literal":"Acme, Inc."}]}
            """;
        var fields = References.Describe(csl);
        await Assert.That(fields.Authors).IsEqualTo("van Gogh, Vincent\nKing, Martin\nAcme, Inc.");

        var same = References.With(csl, fields)!;
        var changed = References.With(csl, fields with { Authors = fields.Authors + "\r\nNew, Ann\n\n", Volume = "" })!;

        await Assert.That(same).Contains("non-dropping-particle").And.Contains("\"volume\":3").And.Contains("\"type\":\"dataset\"");
        await Assert.That(changed).Contains("non-dropping-particle").And.Contains("Jr.").And.Contains("\"literal\":\"Acme, Inc.\"")
            .And.Contains("\"family\":\"New\",\"given\":\"Ann\"").And.Contains("x-shelf").And.DoesNotContain("volume");
    }

    [Test]
    [NotInParallel]
    public async Task A_source_is_filled_in_by_hand_on_the_sources_page()
    {
        using var window = new Window();
        using var host = new U05.OutlinerTests.Host(window, height: 1600);
        host.Press("Library");
        host.Press("Sources");
        host.Press("All sources");
        host.Press("New source");

        void Fill(string box, string text)
        {
            host.Press(box);
            host.Type(text);
        }

        Fill("Key", "lee2021");
        Fill("Title", "Tides");
        Fill("Authors", "Lee, Sam");
        host.Key(Goo.Key.Enter);
        host.Type("Diaz, Mar");
        Fill("Year", "2021");
        Fill("Journal or book title", "Sea Studies");
        Fill("Volume", "12");
        Fill("Pages", "101-118");
        Fill("DOI", "10.1000/tide");
        Fill("Address", "https://example.org/tides");
        Fill("Accessed", "2026-12-29");
        host.Press("Save source");
        await O11.Eventually.IsAsync(() => $"{window.Workspace.Sources.Count}", "1");

        var saved = References.Describe(window.Workspace.Sources.Single().Csl);
        await Assert.That(saved).IsEqualTo(new SourceFields(
            "lee2021", "article-journal", "Tides", "Lee, Sam\nDiaz, Mar", "2021", "Sea Studies", "12", "101-118", "10.1000/tide",
            "https://example.org/tides", "2026-12-29"));
    }

    [Test]
    public async Task A_web_page_keeps_its_address_and_the_day_it_was_accessed()
    {
        using var window = await WithSources();
        await window.Workspace.AddBibTexAsync("@online{post, author={Lee, Sam}, title={Post}, year={2026}, url={https://example.org/post}, urldate={2026-03-05}}");
        await Chapter(window, "one", "Claim [@post].\n");
        var text = await Export(window);
        await Assert.That(text).Contains("https://example.org/post");
        var read = BibTex.Read("@online{lee2026, author={Lee, Sam}, title={Post}, year={2026}, url={https://example.org/post}, urldate={2026-03-05}}");

        await Assert.That(read.Notes).IsEmpty();
        var csl = read.Entries.Single().Csl;
        await Assert.That(csl).Contains("\"accessed\":{\"date-parts\":[[2026,3,5]]}");
        var fields = References.Describe(csl);
        await Assert.That(fields.Url).IsEqualTo("https://example.org/post");
        await Assert.That(fields.Accessed).IsEqualTo("2026-03-05");
        await Assert.That(References.With(csl, fields with { Accessed = "2026-04" })!).Contains("[[2026,4]]");
        await Assert.That(References.With(csl, fields with { Url = "", Accessed = "" })!)
            .DoesNotContain("URL").And.DoesNotContain("accessed");
        foreach (var good in new[] { "", "2026", "2026-03", "2026-03-05" })
        {
            await Assert.That(References.IsDate(good)).IsTrue();
        }

        foreach (var bad in new[] { "yesterday", "05/03/2026", "2026-13-01", "2026-02-30" })
        {
            await Assert.That(References.IsDate(bad)).IsFalse();
        }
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
