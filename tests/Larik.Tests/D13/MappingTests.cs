using Larik.Application;
using Larik.Contracts;
using Larik.Core;
using Larik.FaultHost;
using Larik.RemoteContent;
using Larik.Storage;
using Larik.Tests.P05;

namespace Larik.Tests.D13;

public sealed class MappingTests
{
    private const string Original = """{ "title": "T", "body": "Hello.", "unknown": { "blocks": [1, 2] }, "status": "draft" }""";

    private sealed class Site(string connection, params RemoteCommand[] rights) : IRemoteSite
    {
        public int Writes;
        public bool Live;
        public string Revision = "r1";
        public string Stored = Original;
        public int Schema = 1;

        public string ConnectionId => connection;

        public Capabilities Capabilities => new(
            Schema, Enum.GetValues<RemoteCommand>().ToHashSet(), rights.ToHashSet());

        public RemoteItem Read(string remoteId, string locale) => new(remoteId, locale, Revision, Live, Stored);

        public string SaveDraft(Guid operationId, string remoteId, string locale, string representation)
        {
            Writes++;
            Stored = representation;
            return Revision = $"r{Writes + 1}";
        }
    }

    private static Site Writable(string connection = "site-a") =>
        new(connection, RemoteCommand.Browse, RemoteCommand.Read, RemoteCommand.SaveDraft, RemoteCommand.Publish);

    private static SiteMapping Download(RemoteBoundary boundary, Site site, Guid document) =>
        boundary.Download(site, "1", "en", document).Mapping!;

    [Test]
    public async Task A_read_only_site_offers_no_write_and_refuses_one_asked_anyway()
    {
        var boundary = new RemoteBoundary();
        var site = new Site("site-a", RemoteCommand.Browse, RemoteCommand.Read);
        var mapping = Download(boundary, site, Guid.NewGuid());

        var outcome = boundary.SaveDraft(site, mapping, "changed", Guid.NewGuid());

        await Assert.That(boundary.Available(site)).DoesNotContain(RemoteCommand.SaveDraft);
        await Assert.That(outcome.Done).IsFalse();
        await Assert.That(site.Writes).IsEqualTo(0);
    }

    [Test]
    public async Task Publishing_is_never_offered_and_an_unknown_capability_version_offers_nothing()
    {
        var boundary = new RemoteBoundary();
        var newer = Writable();
        newer.Schema = 2;

        await Assert.That(boundary.Available(Writable())).DoesNotContain(RemoteCommand.Publish);
        await Assert.That(boundary.Available(newer)).IsEmpty();
        await Assert.That(boundary.Download(newer, "1", "en", Guid.NewGuid()).Done).IsFalse();
    }

    [Test]
    public async Task Two_sites_with_the_same_remote_id_keep_their_own_mappings()
    {
        var boundary = new RemoteBoundary();
        var (a, b) = (Writable("site-a"), Writable("site-b"));
        var document = Guid.NewGuid();
        var (first, second) = (Download(boundary, a, document), Download(boundary, b, document));

        var saved = boundary.SaveDraft(a, first, "For A.", Guid.NewGuid());

        await Assert.That(saved.Mapping!.BaseRevision).IsEqualTo("r2");
        await Assert.That(second.BaseRevision).IsEqualTo("r1");
        await Assert.That(b.Stored).IsEqualTo(Original);
        await Assert.That(boundary.SaveDraft(b, first, "x", Guid.NewGuid()).Done).IsFalse();
        await Assert.That(b.Writes).IsEqualTo(0);
    }

    [Test]
    public async Task No_edit_returns_the_original_and_an_edit_changes_only_the_body()
    {
        var boundary = new RemoteBoundary();
        var mapping = Download(boundary, Writable(), Guid.NewGuid());

        await Assert.That(RemoteBoundary.Outbound(mapping, mapping.BaseMarkdown)).IsEqualTo(Original);
        var edited = RemoteBoundary.Outbound(mapping, "New.")!;
        await Assert.That(edited).Contains("\"unknown\":{\"blocks\":[1,2]}").And.Contains("\"body\":\"New.\"");
    }

    [Test]
    public async Task Private_parts_and_header_claims_never_reach_the_site()
    {
        var boundary = new RemoteBoundary();
        var site = Writable();
        var mapping = Download(boundary, site, Guid.NewGuid());
        const string source = "---\nstatus: published\npublish: true\n---\n:::metadata {scope=next}\nnote: PRIVATE\n:::\nPublic.\n";

        var outcome = boundary.SaveDraft(site, mapping, source, Guid.NewGuid());

        await Assert.That(outcome.Done).IsTrue();
        await Assert.That(site.Stored).DoesNotContain("PRIVATE").And.DoesNotContain("published").And.Contains("\"status\":\"draft\"");
        var uncertain = boundary.SaveDraft(site, outcome.Mapping!, ":::metadata {scope=next}\nnote: PRIVATE\n", Guid.NewGuid());
        await Assert.That(uncertain.Done).IsFalse();
        await Assert.That(site.Writes).IsEqualTo(1);
    }

    [Test]
    public async Task A_live_or_changed_item_is_not_written_and_a_repeated_request_writes_once()
    {
        var boundary = new RemoteBoundary();
        var site = Writable();
        var mapping = Download(boundary, site, Guid.NewGuid());

        site.Live = true;
        await Assert.That(boundary.SaveDraft(site, mapping, "a", Guid.NewGuid()).Done).IsFalse();
        (site.Live, site.Revision) = (false, "r9");
        await Assert.That(boundary.SaveDraft(site, mapping, "a", Guid.NewGuid()).Done).IsFalse();
        site.Revision = "r1";
        var operation = Guid.NewGuid();
        boundary.SaveDraft(site, mapping, "a", operation);
        boundary.SaveDraft(site, mapping, "a", operation);

        await Assert.That(site.Writes).IsEqualTo(1);
    }

    [Test]
    [Arguments("""{ "title": "T" }""")]
    [Arguments("""{ "body": 7 }""")]
    [Arguments("""{ "body": "a", "body": "b" }""")]
    [Arguments("<html>not json</html>")]
    public async Task An_item_without_one_certain_body_is_not_mapped(string representation)
    {
        var site = Writable();
        site.Stored = representation;

        await Assert.That(new RemoteBoundary().Download(site, "1", "en", Guid.NewGuid()).Done).IsFalse();
    }

    [Test]
    public async Task Saving_replaying_restoring_and_requesting_review_write_nothing_remote()
    {
        var site = Writable();
        var boundary = new RemoteBoundary();
        var root = ProjectFixture.NewRoot();
        var directory = Path.Combine(root, "p.larik");
        Scenario.Run(directory);
        Download(boundary, site, Scenario.DocumentId);
        var archive = Path.Combine(root, "p.larik.zip");

        using (var project = Project.Open(directory))
        {
            var session = new ProjectSession(project, Scenario.Replayed(project), ActorRole.Owner);
            var identity = new SaveIdentity(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid, TimeProvider.System);
            await new SessionSaveSink(session, identity).SaveAsync(Scenario.DocumentId, "---\nstatus: published\n---\nnew");
            var desk = new AssignmentDesk(new CatalogFile(Path.Combine(root, "catalog.json")), Guid.NewGuid);
            desk.RequestReview(desk.AssignToSelf("Essay", "").Id, Guid.NewGuid());
            ProjectArchive.Create(project, archive);
        }

        ProjectArchive.Restore(archive, Path.Combine(root, "restored.larik"));
        using var restored = Project.Open(Path.Combine(root, "restored.larik"));
        await Assert.That(Engine.Source(Scenario.Replayed(restored), Scenario.DocumentId)).EndsWith("new");
        await Assert.That(site.Writes).IsEqualTo(0);
    }
}
