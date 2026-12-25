using Larik.Desktop;
using Larik.RemoteContent;
using Larik.Tests.L14;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.L10;

public sealed class SiteWindowTests
{
    private const string Private = "---\nsecret: yes\n---\n";

    /// <summary>The site in memory with typed fields.</summary>
    private sealed class Typed(FakeCms cms) : IRemoteCms, IRemoteSchema
    {
        public ContentType Type { get; set; } = new("article", 1,
        [
            new("title", FieldType.Text, Required: true), new("body", FieldType.Text, Required: true),
            new("section", FieldType.Category, Options: ["news", "culture"]),
        ]);

        public string ConnectionId => cms.ConnectionId;

        public Capabilities Capabilities => cms.Capabilities;

        public bool ConditionalWrites => cms.ConditionalWrites;

        public ContentType Schema(string contentTypeId) => Type;

        public RemoteItem Read(string remoteId, string locale) => cms.Read(remoteId, locale);

        public string SaveDraft(Guid operationId, string remoteId, string locale, string representation) => cms.SaveDraft(operationId, remoteId, locale, representation);

        public IReadOnlyList<RemoteSummary> Browse(string query) => cms.Browse(query);

        public bool Exists(string remoteId, string locale) => cms.Exists(remoteId, locale);

        public RemoteItem CreateDraft(Guid operationId, string locale, string representation) => cms.CreateDraft(operationId, locale, representation);

        public string? SaveDraftIf(Guid operationId, string remoteId, string locale, string representation, string revision) =>
            cms.SaveDraftIf(operationId, remoteId, locale, representation, revision);

        public RemoteItem? Find(Guid operationId) => cms.Find(operationId);

        public IReadOnlyList<RemoteMedia> Media(string query) => cms.Media(query);

        public RemoteMedia Upload(Guid operationId, string digest, byte[] bytes, string alt, string caption) => cms.Upload(operationId, digest, bytes, alt, caption);

        public RemoteMedia Describe(string mediaId, string alt, string caption) => cms.Describe(mediaId, alt, caption);
    }

    private static async Task<SitesView> Open(Window window, string text = "One.\n\nTwo.\n\nThree.\n")
    {
        await window.Workspace.EnableModuleAsync(SitesModule.Id);
        window.Type(text);
        return new SitesView(window.Desk);
    }

    private static Guid Here(Window window) => window.Desk.Document!.Value;

    private static void Write(Window window, string text)
    {
        window.Workspace.Replace(Here(window), text);
        window.Desk.Refresh();
    }

    [Test]
    public async Task CMS_06_a_draft_goes_without_private_lines_and_a_lost_answer_makes_no_second_one()
    {
        var cms = new FakeCms { LoseAnswer = true };
        using var window = new Window(connections: new() { Sites = [cms] });
        var view = await Open(window, Private + "Public words.");
        await view.SaveDraftAsync();
        await Assert.That((view.Drafts.Actions.Single().State, cms.Count)).IsEqualTo((RemoteState.Uncertain, 1));
        _ = view.Items().ToList();
        await view.TryAgainAsync(view.Drafts.Actions.Single());
        await Assert.That((view.Drafts.Actions.Single().State, cms.Count)).IsEqualTo((RemoteState.Confirmed, 1));
        await Assert.That(cms.Stored("item-1")).Contains("Public words.").And.DoesNotContain("secret");

        Write(window, Private + "Public words, changed.");
        await view.SaveDraftAsync();
        await Assert.That(cms.Count).IsEqualTo(1);
        await Assert.That(cms.Stored("item-1")).Contains("changed");
        await window.ReopenAsync();
        await Assert.That(new SitesView(window.Desk).Mapped!.Mapping.RemoteId).IsEqualTo("item-1");
    }

    [Test]
    public async Task CMS_06_a_draft_saved_offline_waits_as_it_was_and_goes_later()
    {
        var cms = new FakeCms();
        using var window = new Window(connections: new() { Sites = [cms] });
        var view = await Open(window, "First.");
        await view.SaveDraftAsync();
        cms.Offline = true;
        Write(window, "Second.");
        await view.SaveDraftAsync();
        await Assert.That(view.Drafts.Actions[^1].State).IsEqualTo(RemoteState.Pending);
        Write(window, "Third.");
        cms.Offline = false;
        await view.TryAgainAsync(view.Drafts.Actions[^1]);
        await Assert.That(view.Drafts.Actions[^1].State).IsEqualTo(RemoteState.Confirmed);
        await Assert.That(cms.Stored("item-1")).Contains("Second.").And.DoesNotContain("Third.");
        await Assert.That(window.Workspace.Current(Here(window))).IsEqualTo("Third.");
    }

    [Test]
    public async Task CMS_04_a_download_is_opened_with_its_text_when_the_disk_is_slow()
    {
        var cms = new FakeCms();
        cms.Put("One.");
        using var window = new Window(connections: new() { Sites = [cms] });
        var view = await Open(window, "");
        await view.BrowseAsync();
        window.DiskDelay = TimeSpan.FromMilliseconds(50);
        await view.DownloadAsync(view.Found.Single());
        await Assert.That(window.Desk.Left!.Buffer.Text).IsEqualTo("One.");
    }

    [Test]
    public async Task CMS_07_a_download_is_compared_combined_and_saved_without_losing_either_side()
    {
        var cms = new FakeCms();
        var id = cms.Put("One.\n\nTwo.\n\nThree.\n");
        using var window = new Window(connections: new() { Sites = [cms] });
        var view = await Open(window, "");
        await view.BrowseAsync();
        await view.DownloadAsync(view.Found.Single());
        await Assert.That(window.Workspace.Current(Here(window))).IsEqualTo("One.\n\nTwo.\n\nThree.\n");

        cms.Edit(id, "One there.\n\nTwo.\n\nThree.\n");
        Write(window, "One.\n\nTwo.\n\nThree here.\n");
        await view.SaveDraftAsync();
        await Assert.That(view.Drafts.Actions.Single().State).IsEqualTo(RemoteState.Blocked);
        view.Cancel(view.Drafts.Actions.Single());
        await view.CompareAsync();
        _ = view.Items().ToList();
        await view.SettleAsync(view.Comparing!.Value.Compared.Merged);
        const string both = "One there.\n\nTwo.\n\nThree here.\n";
        await Assert.That(window.Workspace.Current(Here(window))).IsEqualTo(both);
        await Assert.That(cms.Stored(id)).DoesNotContain("Three here");
        await view.PreviewAsync();
        await Assert.That(view.Previewed).StartsWith("preview:");
        await view.SaveDraftAsync();
        await Assert.That(cms.Stored(id)).Contains("One there.").And.Contains("Three here.");
    }

    [Test]
    public async Task CMS_07_text_with_private_lines_is_not_replaced_by_the_sites()
    {
        var cms = new FakeCms();
        using var window = new Window(connections: new() { Sites = [cms] });
        var view = await Open(window, Private + "Mine.");
        await view.SaveDraftAsync();
        cms.Edit("item-1", "Theirs.");
        await view.CompareAsync();
        await view.SettleAsync(view.Comparing!.Value.Compared.Remote);
        await Assert.That(window.Workspace.Current(Here(window))).IsEqualTo(Private + "Mine.");
        await Assert.That(view.Comparing).IsNotNull();
        await view.SettleAsync(null);
        await Assert.That(view.Comparing).IsNull();
    }

    [Test]
    public async Task CMS_08_publishing_happens_only_after_a_yes_to_exactly_that()
    {
        var cms = new FakeCms();
        using var window = new Window(connections: new() { Sites = [cms] });
        var view = await Open(window);
        await view.SaveDraftAsync();
        await view.GoLiveAsync(LiveAction.Publish);
        await Assert.That(window.Desk.Question!.Body).Contains("item-1").And.Contains("visible to readers now");
        await window.Desk.AnswerAsync(false);
        await Assert.That(cms.Live).IsEmpty();
        await view.GoLiveAsync(LiveAction.Schedule);
        await Assert.That(window.Desk.Question).IsNull();

        await view.GoLiveAsync(LiveAction.Publish);
        cms.LoseAnswer = true;
        await window.Desk.AnswerAsync(true);
        await Assert.That(view.Unanswered).IsNotNull();
        _ = view.Items().ToList();
        await view.AskAgainAsync();
        await Assert.That((cms.Live.Count, view.Unanswered is null, window.Desk.Message)).IsEqualTo((1, true, "Done on the site."));
    }

    [Test]
    public async Task CMS_09_typed_fields_are_saved_alone_and_a_changed_schema_stops_it()
    {
        var cms = new FakeCms();
        cms.Put("Words.", extra: ""","section":"news","widgets":{"x":1}""");
        var site = new Typed(cms);
        using var window = new Window(connections: new() { Sites = [site] });
        var view = await Open(window, "");
        await view.BrowseAsync();
        await view.DownloadAsync(view.Found.Single());
        view.ContentType = "article";
        await view.ShowFieldsAsync();
        view.Fields!.Value.Values["section"] = "sport";
        await view.SaveFieldsAsync();
        await Assert.That(view.Fields!.Value.Problems.Count).IsEqualTo(1);
        view.Fields!.Value.Values["section"] = "culture";
        _ = view.Items().ToList();
        await view.SaveFieldsAsync();
        await Assert.That(cms.Stored("item-1")).IsEqualTo("""{"title":"T","body":"Words.","section":"culture","widgets":{"x":1}}""");

        site.Type = site.Type with { Fields = [.. site.Type.Fields, new("byline", FieldType.Author, Required: true, ["a"])] };
        view.Fields!.Value.Values["section"] = "news";
        await view.SaveFieldsAsync();
        await Assert.That(cms.Stored("item-1")).Contains("culture");
        await view.ShowFieldsAsync();
        view.UseNewFields();
        view.Fields!.Value.Values["byline"] = "a";
        await view.SaveFieldsAsync();
        await Assert.That(cms.Stored("item-1")).Contains("\"byline\":\"a\"");
    }

    [Test]
    public async Task ASN_09_an_image_of_a_library_comes_in_with_its_license_and_an_altered_one_does_not()
    {
        var library = new ConnectorTests.Library(ConnectorTests.Png());
        using var window = new Window(connections: new() { UserId = "me", Libraries = [library] });
        var view = (await Open(window)).Libraries;
        await view.SearchAsync();
        library.Altered = true;
        await view.AddAsync(view.Found.Single());
        await Assert.That(window.Workspace.Assets.Count).IsEqualTo(0);
        library.Altered = false;
        await view.AddAsync(view.Found.Single());
        var asset = window.Workspace.Assets.Single();
        await Assert.That((asset.License, asset.Author, asset.Source)).IsEqualTo(("CC BY 4.0", "A. Writer", "library"));
        _ = view.Items().ToList();
    }

    [Test]
    public async Task ASN_09_an_approval_sends_nothing_until_asked_and_then_only_the_approved_text()
    {
        var cms = new FakeCms();
        using var window = new Window(connections: new() { Sites = [cms] });
        var view = await Open(window, "Approved words.");
        await window.Workspace.EnableModuleAsync(ReviewModule.Id);
        var rounds = new ReviseView(window.Desk).Rounds;
        (rounds.Title, rounds.Reviewers) = ("Read", "me");
        rounds.Request();
        rounds.Deciding = window.Workspace.Me;
        rounds.Decide(window.Workspace.Rounds.All.Single().Id, Larik.Contracts.ReviewDecision.Approve);
        await Assert.That(view.Approval).IsNotNull();
        await Assert.That(cms.Count).IsEqualTo(0);
        Write(window, "Other words.");
        await view.SendApprovedAsync();
        await Assert.That(cms.Count).IsEqualTo(0);
        Write(window, "Approved words.");
        await view.SendApprovedAsync();
        await view.SendApprovedAsync();
        await Assert.That(cms.Count).IsEqualTo(1);
    }
}
