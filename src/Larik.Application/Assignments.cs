using Larik.Contracts;
using Larik.Core;
using Larik.Integrations.Abstractions;

namespace Larik.Application;

public interface IAssignmentCatalogStore
{
    AssignmentCatalog Read();

    void Write(AssignmentCatalog catalog);
}

/// <summary>What a project keeps about its work: assignment IDs and nothing else of the catalog.</summary>
public interface IProjectLinks
{
    Guid ProjectId { get; }

    Guid CopyId { get; }

    IReadOnlyList<Guid> ReadLinks();

    void WriteLinks(IReadOnlyList<Guid> assignments);
}

/// <param name="Active">False until this catalog has bound this copy of the project.</param>
public sealed record LinkedWork(Guid AssignmentId, bool Active, WorkAssignment? Assignment);

/// <summary>
/// Briefs and self-assigned work in the personal workspace. Nothing is sent except by
/// <see cref="Report"/>, and a project opens and works without any of this.
/// </summary>
public sealed class AssignmentDesk(IAssignmentCatalogStore store, Func<Guid> newId)
{
    public const string Me = "me";
    private const string Kind = "assignment";

    public IReadOnlyList<WorkAssignment> Assignments => store.Read().Assignments;

    public WorkAssignment AssignToSelf(string title, string brief, DateTimeOffset? due = null)
    {
        var work = new WorkAssignment(newId(), title, brief, Me, [Me], due, AssignmentStatus.Accepted, 1, []);
        var catalog = store.Read();
        store.Write(catalog with { Assignments = [.. catalog.Assignments, work] });
        return work;
    }

    /// <summary>
    /// Takes new and newer briefs. A repeat changes nothing, and a brief of an unknown version is
    /// left out and named.
    /// </summary>
    public IReadOnlyList<string> Receive(IAssignmentProvider provider)
    {
        var skipped = new List<string>();
        var catalog = store.Read();
        var work = catalog.Assignments.ToList();
        var references = catalog.References.ToList();
        foreach (var brief in provider.Receive())
        {
            if (brief.SchemaVersion != 1)
            {
                skipped.Add(brief.ExternalId);
                continue;
            }

            var at = references.FindIndex(r =>
                r.ConnectionId == provider.ConnectionId && r.EntityKind == Kind && r.ExternalId == brief.ExternalId);
            if (at < 0)
            {
                var id = newId();
                work.Add(new(id, brief.Title, brief.Brief, provider.ConnectionId, [Me], brief.Due,
                    AssignmentStatus.Proposed, 1, []));
                references.Add(new(provider.ConnectionId, Kind, brief.ExternalId, id, brief.Version, brief.Metadata));
            }
            else if (brief.Version > references[at].ExternalVersion)
            {
                var index = work.FindIndex(w => w.Id == references[at].InternalId);
                // The desk owns its brief. Where the work stands here stays.
                work[index] = work[index] with
                {
                    Title = brief.Title,
                    Brief = brief.Brief,
                    Due = brief.Due,
                    Version = work[index].Version + 1,
                };
                references[at] = references[at] with { ExternalVersion = brief.Version, Metadata = brief.Metadata };
            }
        }

        store.Write(catalog with { Assignments = work, References = references });
        return skipped;
    }

    public bool Move(Guid assignmentId, AssignmentStatus target) => Change(
        assignmentId,
        work => Core.Assignments.CanMove(work.Status, target) ? work with { Status = target } : null);

    /// <summary>Asks for one more review of the same commission. A repeated request adds nothing.</summary>
    public bool RequestReview(Guid assignmentId, Guid reviewRoundId) => Change(
        assignmentId,
        work => work.ReviewRounds.Contains(reviewRoundId)
            ? null
            : work with { ReviewRounds = [.. work.ReviewRounds, reviewRoundId] });

    /// <summary>Binds work to this copy of a project. Also how a restored copy is bound again.</summary>
    public void Link(IProjectLinks project, Guid assignmentId, Guid? documentId = null)
    {
        var catalog = store.Read();
        if (catalog.Assignments.All(w => w.Id != assignmentId))
        {
            throw new InvalidOperationException("No such assignment.");
        }

        var links = project.ReadLinks();
        if (!links.Contains(assignmentId))
        {
            project.WriteLinks([.. links, assignmentId]);
        }

        var link = new WorkLink(assignmentId, project.ProjectId, project.CopyId, documentId);
        store.Write(catalog with
        {
            Links = [.. catalog.Links.Where(l => (l.AssignmentId, l.ProjectId, l.CopyId) != (assignmentId, link.ProjectId, link.CopyId)), link],
        });
    }

    public IReadOnlyList<LinkedWork> Linked(IProjectLinks project)
    {
        var catalog = store.Read();
        return [.. project.ReadLinks().Select(id => new LinkedWork(
            id,
            catalog.Links.Any(l => l.AssignmentId == id && l.ProjectId == project.ProjectId && l.CopyId == project.CopyId),
            catalog.Assignments.FirstOrDefault(w => w.Id == id)))];
    }

    /// <summary>
    /// The one way anything leaves, on the writer's request: the status of work that came from this
    /// connection. False when it did not come from there.
    /// </summary>
    public bool Report(Guid assignmentId, string connectionId, IAssignmentStatusSink sink)
    {
        var catalog = store.Read();
        var reference = catalog.References.FirstOrDefault(r => r.InternalId == assignmentId && r.ConnectionId == connectionId);
        var work = catalog.Assignments.FirstOrDefault(w => w.Id == assignmentId);
        if (reference is null || work is null)
        {
            return false;
        }

        sink.Send(new StatusReport(newId(), reference.ExternalId, work.Status));
        return true;
    }

    private bool Change(Guid assignmentId, Func<WorkAssignment, WorkAssignment?> change)
    {
        var catalog = store.Read();
        var work = catalog.Assignments.ToList();
        var index = work.FindIndex(w => w.Id == assignmentId);
        if (index < 0 || change(work[index]) is not { } changed)
        {
            return false;
        }

        work[index] = changed with { Version = changed.Version + 1 };
        store.Write(catalog with { Assignments = work });
        return true;
    }
}
