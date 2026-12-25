using Goo;
using Larik.Contracts;
using Larik.Desktop;
using Larik.Search;
using Larik.Tests.P05;
using Microsoft.Extensions.Time.Testing;

namespace Larik.Tests.O09;

public sealed class SearchTests
{
    private sealed class Writing : IDisposable
    {
        public readonly string Root = ProjectFixture.NewRoot();
        public readonly Workspace Workspace;
        public readonly Guid Scene;
        public readonly SearchIndex Index;

        public Writing()
        {
            var services = new WorkspaceServices(
                new O06.OutlineTests.Immediate(), TimeProvider.System, Path.Combine(Root, "device"), Guid.NewGuid());
            Workspace = Workspace.Create(Path.Combine(Root, "p.larik"), ProjectTemplate.Novel, "Name", services);
            Scene = Workspace.Nodes.Single(n => n.Title == "Scene 1").NodeId;
            Index = new(Path.Combine(Root, "cache"));
        }

        public void Type(Guid document, string text) =>
            Workspace.Show(0, document).Controller.Execute(new TextCommand(TextCommandKind.Paste, false) { Text = text });

        public IReadOnlyList<SearchHit> Find(string query, SearchScope scope = SearchScope.Project) =>
            Index.Search(Workspace.Searchable(), query, scope);

        public void Dispose()
        {
            Workspace.Dispose();
            ProjectFixture.Delete(Root);
        }
    }

    [Test]
    public async Task Identical_paragraphs_are_told_apart_and_an_edit_invalidates_old_results()
    {
        using var writing = new Writing();
        var text = ":::metadata {scope=next}\nverification: unchecked\n:::\nThe tide turned.\n\n:::metadata {scope=next}\nverification: confirmed\n:::\nThe tide turned.\n";
        writing.Type(writing.Scene, text);

        var bodies = writing.Find("tide turned").Where(h => h.Field == "body").ToList();
        var confirmed = writing.Find("confirmed").Single();

        await Assert.That(bodies.Select(h => h.Start))
            .IsEquivalentTo(new[] { text.IndexOf("The tide", StringComparison.Ordinal) + 4, text.LastIndexOf("The tide", StringComparison.Ordinal) + 4 });
        await Assert.That((confirmed.Field, confirmed.Start))
            .IsEqualTo(("metadata verification", text.LastIndexOf("The tide", StringComparison.Ordinal)));
        await Assert.That(confirmed.IsCurrent(writing.Workspace.Current(writing.Scene))).IsTrue();

        writing.Workspace.ReplaceText(writing.Scene, "confirmed", "disputed");

        await Assert.That(confirmed.IsCurrent(writing.Workspace.Current(writing.Scene))).IsFalse();
        await Assert.That(writing.Find("confirmed")).IsEmpty();
        await Assert.That(writing.Find("disputed").Count).IsEqualTo(1);
    }

    [Test]
    public async Task Scope_path_diacritics_synopsis_and_Trash_are_respected()
    {
        using var writing = new Writing();
        writing.Type(writing.Scene, "A café by the sea, and the résumé.\n");
        var other = writing.Workspace.CreateDocument("Scene 1");
        writing.Type(other, "Nothing of note.\n");
        await Assert.That(writing.Workspace.SetDetails(other, new NodeDetails("Arrival at the cafe", "", 0, false)))
            .IsEqualTo(Rejection.None);

        var hits = writing.Find("CAFE");

        await Assert.That(hits.Select(h => h.Field)).IsEquivalentTo(new[] { "body", "synopsis" });
        await Assert.That(hits.Single(h => h.Field == "body").OwnerId).IsEqualTo(writing.Scene);
        await Assert.That(hits.Single(h => h.Field == "body").Path).EndsWith("Chapter 1 / Scene 1");
        await Assert.That(writing.Find("the").Count).IsGreaterThan(0);
        await Assert.That(writing.Find("cafe", SearchScope.Research)).IsEmpty();
    }

    [Test]
    public async Task Trash_is_left_out_unless_asked_for_and_asset_and_comment_text_is_found()
    {
        using var binder = new O01.Binder();
        var note = binder.Add(binder.Research, "Source");
        binder.Write(note, "---\nsource: Harbour almanac\npages: \"41\"\n---\nTides.\n");
        binder.Comment(note, 0, 0, "check the almanac");
        var binned = binder.Add(binder.Manuscript, "Old");
        binder.Write(binned, "almanac draft\n");
        binder.Discard(binned);
        var root = ProjectFixture.NewRoot();
        using var index = new SearchIndex(root);
        var entries = Corpus.Build(binder.Session.State);

        await Assert.That(index.Search(entries, "almanac", SearchScope.Project).Select(h => h.Field))
            .IsEquivalentTo(new[] { "metadata source", "comment" });
        await Assert.That(index.Search(entries, "almanac", SearchScope.Manuscript)).IsEmpty();
        await Assert.That(index.Search(entries, "almanac", SearchScope.Trash).Single().OwnerId).IsEqualTo(binned);
        SearchEntry asset = new(Guid.NewGuid(), SearchArea.Assets, "Assets / Wall", "description", "North wall at dawn", 0, "");
        await Assert.That(index.Search([.. entries, asset], "dawn", SearchScope.Project).Single().OwnerId).IsEqualTo(asset.OwnerId);
        await Assert.That(index.Search(entries, "dawn", SearchScope.Project)).IsEmpty();
        ProjectFixture.Delete(root);
    }

    [Test]
    public async Task The_cache_can_be_deleted_and_rebuilt()
    {
        using var writing = new Writing();
        writing.Type(writing.Scene, "A lighthouse keeper.\n");
        await Assert.That(writing.Find("lighthouse").Count).IsEqualTo(1);

        using var rebuilt = new SearchIndex(Path.Combine(writing.Root, "cache"));

        await Assert.That(rebuilt.Search(writing.Workspace.Searchable(), "lighthouse keeper", SearchScope.Manuscript).Count)
            .IsEqualTo(1);
    }

    [Test]
    public async Task Replace_one_or_all_is_one_undo_step_in_the_current_document()
    {
        using var writing = new Writing();
        var other = writing.Workspace.CreateDocument("Other");
        writing.Type(other, "cat cat");
        writing.Type(writing.Scene, "cat, Cat and cat");
        var pane = writing.Workspace.Show(0, writing.Scene);

        await Assert.That(writing.Workspace.Occurrences(writing.Scene, "cat").Count).IsEqualTo(3);
        await Assert.That(writing.Workspace.ReplaceText(writing.Scene, "cat", "dog", occurrence: 1)).IsEqualTo(1);
        await Assert.That(writing.Workspace.Current(writing.Scene)).IsEqualTo("cat, dog and cat");
        await Assert.That(writing.Workspace.ReplaceText(writing.Scene, "cat", "fox")).IsEqualTo(2);
        pane.Controller.Execute(new TextCommand(TextCommandKind.Undo, false));

        await Assert.That(writing.Workspace.Current(writing.Scene)).IsEqualTo("cat, dog and cat");
        await Assert.That(writing.Workspace.Current(other)).IsEqualTo("cat cat");
    }

    [Test]
    public async Task Only_the_newest_query_publishes_after_a_pause()
    {
        using var writing = new Writing();
        writing.Type(writing.Scene, "harbour lantern");
        var time = new FakeTimeProvider();
        using var published = new SemaphoreSlim(0);
        Finding? finding = null;
        finding = new Finding(() => writing.Index, writing.Workspace.CaptureSearchable, new O06.OutlineTests.Immediate(), time, () =>
        {
            if (finding!.Results.Count > 0)
            {
                published.Release();
            }
        });
        using var held = finding;

        finding.Query("harbour");
        time.Advance(TimeSpan.FromMilliseconds(199));
        await Assert.That(finding.Results).IsEmpty();
        finding.Query("lantern");
        time.Advance(Finding.Pause);
        await Assert.That(await published.WaitAsync(TimeSpan.FromSeconds(20))).IsTrue();

        await Assert.That(finding.Results.Single().Excerpt).Contains("lantern");
        finding.Query("nothing");
        await Assert.That(finding.Results).IsEmpty();
    }
}
