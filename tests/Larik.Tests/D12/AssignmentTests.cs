using Larik.Application;
using Larik.Contracts;
using Larik.FaultHost;
using Larik.Integrations.Abstractions;
using Larik.Storage;
using Larik.Tests.P05;

namespace Larik.Tests.D12;

public sealed class AssignmentTests
{
    private sealed class Desk(string connection, params ExternalBrief[] briefs) : IAssignmentProvider, IAssignmentStatusSink
    {
        public List<ExternalBrief> Briefs { get; } = [.. briefs];

        public List<StatusReport> Sent { get; } = [];

        public string ConnectionId => connection;

        public IReadOnlyList<ExternalBrief> Receive() => Briefs;

        public void Send(StatusReport report) => Sent.Add(report);
    }

    private static ExternalBrief Brief(string id, long version = 1, string title = "Brief", int schema = 1) =>
        new(schema, id, version, title, "Write it.", null, new Dictionary<string, string> { ["desk.role"] = "owner" });

    private static (AssignmentDesk Desk, CatalogFile Catalog, string Root) Rig()
    {
        var root = ProjectFixture.NewRoot();
        var catalog = new CatalogFile(Path.Combine(root, "workspace", "catalog.json"));
        return (new AssignmentDesk(catalog, Guid.NewGuid), catalog, root);
    }

    [Test]
    public async Task Retries_match_once_and_equal_ids_from_two_desks_stay_apart()
    {
        var (work, catalog, _) = Rig();
        var first = new Desk("desk-a", Brief("42", title: "A"));
        var second = new Desk("desk-b", Brief("42", title: "B"));

        work.Receive(first);
        work.Receive(first);
        work.Receive(second);

        await Assert.That(string.Join(',', work.Assignments.Select(w => w.Title))).IsEqualTo("A,B");
        await Assert.That(catalog.Read().References.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_newer_brief_updates_the_text_and_keeps_where_the_work_stands()
    {
        var (work, _, _) = Rig();
        var desk = new Desk("desk-a", Brief("1", version: 2, title: "Second"));
        work.Receive(desk);
        work.Move(work.Assignments.Single().Id, AssignmentStatus.Accepted);

        desk.Briefs[0] = Brief("1", version: 3, title: "Third");
        work.Receive(desk);
        desk.Briefs[0] = Brief("1", version: 1, title: "Stale");
        work.Receive(desk);

        await Assert.That(work.Assignments.Single().Title).IsEqualTo("Third");
        await Assert.That(work.Assignments.Single().Status).IsEqualTo(AssignmentStatus.Accepted);
    }

    [Test]
    public async Task A_brief_of_an_unknown_version_changes_nothing()
    {
        var (work, catalog, _) = Rig();
        work.Receive(new Desk("desk-a", Brief("1", title: "Known")));
        var before = catalog.Read().Assignments.Single();

        var skipped = work.Receive(new Desk("desk-a", Brief("1", version: 9, title: "New shape", schema: 2)));

        await Assert.That(skipped.Single()).IsEqualTo("1");
        await Assert.That(catalog.Read().Assignments.Single().Title).IsEqualTo(before.Title);
    }

    [Test]
    public async Task A_self_assigned_brief_exists_before_a_project_and_takes_two_reviews()
    {
        var (work, _, root) = Rig();
        var essay = work.AssignToSelf("Essay", "For the spring issue.");
        var round = Guid.NewGuid();

        await Assert.That(work.RequestReview(essay.Id, round)).IsTrue();
        await Assert.That(work.RequestReview(essay.Id, round)).IsFalse();
        await Assert.That(work.RequestReview(essay.Id, Guid.NewGuid())).IsTrue();
        Scenario.Run(Path.Combine(root, "p.larik"));
        using var project = Project.Open(Path.Combine(root, "p.larik"));
        work.Link(Scenario.Store(project), essay.Id);

        await Assert.That(work.Assignments.Single().ReviewRounds.Count).IsEqualTo(2);
        await Assert.That(work.Linked(Scenario.Store(project)).Single().Active).IsTrue();
    }

    [Test]
    public async Task Status_moves_only_along_allowed_steps()
    {
        var (work, _, _) = Rig();
        var id = work.AssignToSelf("Essay", "").Id;

        await Assert.That(work.Move(id, AssignmentStatus.Completed)).IsFalse();
        await Assert.That(work.Move(id, AssignmentStatus.InProgress)).IsTrue();
        await Assert.That(work.Move(id, AssignmentStatus.Submitted)).IsTrue();
        await Assert.That(work.Move(id, AssignmentStatus.Completed)).IsTrue();
        await Assert.That(work.Move(id, AssignmentStatus.Cancelled)).IsFalse();
    }

    [Test]
    public async Task Only_an_asked_for_report_leaves_and_it_holds_the_status_alone()
    {
        var (work, _, _) = Rig();
        var desk = new Desk("desk-a", Brief("7"));
        work.Receive(desk);
        var id = work.Assignments.Single().Id;
        work.Move(id, AssignmentStatus.Accepted);
        await Assert.That(desk.Sent).IsEmpty();

        await Assert.That(work.Report(id, "desk-b", desk)).IsFalse();
        await Assert.That(work.Report(id, "desk-a", desk)).IsTrue();

        var sent = desk.Sent.Single();
        await Assert.That((sent.ExternalId, sent.Status)).IsEqualTo(("7", AssignmentStatus.Accepted));
    }

    [Test]
    public async Task A_restored_copy_opens_without_the_catalog_and_its_link_waits_to_be_bound()
    {
        var (work, catalog, root) = Rig();
        var directory = Path.Combine(root, "p.larik");
        var archive = Path.Combine(root, "p.larik.zip");
        var desk = new Desk("desk-a", Brief("9", title: "PRIVATE-BRIEF-TITLE"));
        work.Receive(desk);
        var id = work.Assignments.Single().Id;
        Scenario.Run(directory);
        using (var project = Project.Open(directory))
        {
            work.Link(Scenario.Store(project), id);
            ProjectArchive.Create(project, archive);
        }

        var destination = Path.Combine(root, "restored.larik");
        ProjectArchive.Restore(archive, destination);
        using var restored = Project.Open(destination);
        var absent = new AssignmentDesk(new CatalogFile(Path.Combine(root, "none.json")), Guid.NewGuid);

        await Assert.That(absent.Linked(Scenario.Store(restored)).Single()).IsEqualTo(new LinkedWork(id, false, null));
        await Assert.That(work.Linked(Scenario.Store(restored)).Single().Active).IsFalse();
        await Assert.That(Scenario.Replayed(restored).Version).IsGreaterThan(0);
        await Assert.That(desk.Sent).IsEmpty();
        work.Link(Scenario.Store(restored), id);
        await Assert.That(work.Linked(Scenario.Store(restored)).Single().Active).IsTrue();
        restored.Dispose();
        await Assert.That(System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(destination, "project.sqlite"))))
            .DoesNotContain("PRIVATE-BRIEF-TITLE");
        await Assert.That(catalog.Read().Links.Count).IsEqualTo(2);
    }

    [Test]
    public async Task A_catalog_from_a_newer_version_is_not_replaced()
    {
        var (work, _, root) = Rig();
        var path = Path.Combine(root, "workspace", "catalog.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{"schemaVersion":2,"other":true}""");

        await Assert.That(() => work.AssignToSelf("x", "")).Throws<UnsupportedProjectException>();
        await Assert.That(File.ReadAllText(path)).Contains("other");
    }
}
