using Larik.Contracts;

namespace Larik.Integrations.Desk;

public enum CommissionStatus
{
    Assigned,
    Accepted,
    Declined,
    InProgress,
    Submitted,
    ChangesRequested,
    Approved,
    Cancelled,
}

/// <summary>What a desk asked for. Everything in it is data and grants nothing.</summary>
public sealed record Commission(
    string ExternalId, long Version, string Type, string Title, string Brief, int Priority, DateTimeOffset? Due,
    int TargetWords, IReadOnlyList<string> RequiredSources, IReadOnlyList<string> RequiredAssets, string State);

public sealed record DeskAction(Guid OperationId, string ExternalId, string State);

/// <summary>An existing assignment desk. A tenant is what it says the signed-in person may see.</summary>
public interface IDeskProvider
{
    string ConnectionId { get; }

    Guid WorkspaceId { get; }

    bool HasAccess(string userId);

    IReadOnlyList<Commission> Assigned(string userId);

    /// <summary>The desk drops a repeated operation ID.</summary>
    void Send(string userId, DeskAction action);
}

/// <summary>How a desk's states read here. An unmapped one needs a person, and never means anything by itself.</summary>
public sealed record WorkflowMapping(IReadOnlyDictionary<string, CommissionStatus> States)
{
    public string? ExternalName(CommissionStatus status) => States.FirstOrDefault(s => s.Value == status).Key;
}

public sealed record InboxItem(
    Guid Id, Guid WorkspaceId, string ConnectionId, string ExternalId, string Assignee, long Version,
    Commission Commission, CommissionStatus Status, Guid ProjectId, bool Stale,
    IReadOnlyList<string> Flags, IReadOnlyList<DeskAction> Pending);

public sealed record InboxFilter(
    Guid? WorkspaceId = null, string? ConnectionId = null, string? Type = null, CommissionStatus? Status = null,
    DateTimeOffset? DueBefore = null);

/// <summary>Creates a project from an approved template. Called with the same identity, it creates it once.</summary>
public delegate void CreateProject(Guid projectId, string template, Commission brief);

/// <summary>
/// One person's inbox across desks, kept on the device and readable offline. It links work to projects
/// and never changes or removes a draft.
/// </summary>
public sealed class DeskInbox(string userId, Func<Guid> newId)
{
    private readonly Dictionary<(string Connection, string External), InboxItem> items = [];
    private readonly Dictionary<string, (IDeskProvider Desk, WorkflowMapping Mapping)> desks = new(StringComparer.Ordinal);

    public void Connect(IDeskProvider desk, WorkflowMapping mapping) => desks.Add(desk.ConnectionId, (desk, mapping));

    public IReadOnlyList<InboxItem> Items(InboxFilter? filter = null) =>
    [
        .. items.Values
            .Where(i => desks.TryGetValue(i.ConnectionId, out var d) && d.Desk.HasAccess(userId))
            .Where(i => filter is null
                || ((filter.WorkspaceId is null || filter.WorkspaceId == i.WorkspaceId)
                    && (filter.ConnectionId is null || filter.ConnectionId == i.ConnectionId)
                    && (filter.Type is null || filter.Type == i.Commission.Type)
                    && (filter.Status is null || filter.Status == i.Status)
                    && (filter.DueBefore is null || i.Commission.Due <= filter.DueBefore)))
            .OrderBy(i => i.Commission.Due ?? DateTimeOffset.MaxValue).ThenByDescending(i => i.Commission.Priority),
    ];

    /// <summary>Sends what waits, then takes what is new. A desk that cannot be reached keeps both as they are.</summary>
    public IReadOnlyList<string> Synchronize()
    {
        var unreachable = new List<string>();
        foreach (var (connection, (desk, mapping)) in desks)
        {
            try
            {
                if (!desk.HasAccess(userId))
                {
                    foreach (var key in items.Keys.Where(k => k.Connection == connection).ToList())
                    {
                        // The brief is the desk's; the link to the writer's own project stays.
                        items[key] = items[key] with
                        {
                            Stale = true,
                            Commission = items[key].Commission with { Brief = "", Title = "No longer available" },
                        };
                    }

                    continue;
                }

                var incoming = desk.Assigned(userId).ToDictionary(c => c.ExternalId);
                foreach (var commission in incoming.Values)
                {
                    Take(desk, mapping, commission);
                }

                foreach (var key in items.Keys.Where(k => k.Connection == connection).ToList())
                {
                    foreach (var action in items[key].Pending)
                    {
                        // What the desk cancelled is not overwritten by what was done offline.
                        if (items[key].Status != CommissionStatus.Cancelled)
                        {
                            desk.Send(userId, action);
                        }

                        items[key] = items[key] with { Pending = [.. items[key].Pending.Where(a => a != action)] };
                    }
                }
            }
            catch (IOException)
            {
                unreachable.Add(connection);
            }
        }

        return unreachable;
    }

    private void Take(IDeskProvider desk, WorkflowMapping mapping, Commission commission)
    {
        var key = (desk.ConnectionId, commission.ExternalId);
        var mapped = mapping.States.TryGetValue(commission.State, out var status);
        if (!items.TryGetValue(key, out var known))
        {
            items[key] = new(newId(), desk.WorkspaceId, desk.ConnectionId, commission.ExternalId, userId, 1, commission,
                mapped ? status : CommissionStatus.Assigned, Guid.Empty, false,
                mapped ? [] : [$"The desk state “{commission.State}” has no meaning here."], []);
            return;
        }

        if (commission.Version <= known.Commission.Version)
        {
            return;
        }

        var flags = known.Flags.ToList();
        if (commission.Due != known.Commission.Due)
        {
            flags.Add($"The deadline changed from {known.Commission.Due:u} to {commission.Due:u}.");
        }

        if (!mapped)
        {
            flags.Add($"The desk state “{commission.State}” has no meaning here.");
        }

        var next = known.Status;
        if (mapped && commission.State != known.Commission.State)
        {
            next = status;
            if (known.Pending.Count > 0)
            {
                flags.Add("The desk changed the state while a change made here was waiting.");
            }
        }

        items[key] = known with { Commission = commission, Status = next, Flags = flags, Version = known.Version + 1 };
    }

    private InboxItem Item(Guid id) => items.Values.Single(i => i.Id == id);

    private bool Move(Guid id, CommissionStatus next, params CommissionStatus[] from)
    {
        var item = Item(id);
        var (desk, mapping) = desks[item.ConnectionId];
        if (item.Stale || !desk.HasAccess(userId) || !from.Contains(item.Status))
        {
            return false;
        }

        var actions = mapping.ExternalName(next) is { } name
            ? item.Pending.Append(new DeskAction(newId(), item.ExternalId, name)).ToList()
            : item.Pending;
        items[(item.ConnectionId, item.ExternalId)] = item with { Status = next, Pending = actions, Version = item.Version + 1 };
        return true;
    }

    public bool Accept(Guid id) => Move(id, CommissionStatus.Accepted, CommissionStatus.Assigned);

    public bool Decline(Guid id) => Move(id, CommissionStatus.Declined, CommissionStatus.Assigned);

    public bool Start(Guid id) =>
        Move(id, CommissionStatus.InProgress, CommissionStatus.Accepted, CommissionStatus.ChangesRequested);

    public bool Submitted(Guid id) =>
        Move(id, CommissionStatus.Submitted, CommissionStatus.InProgress, CommissionStatus.ChangesRequested);

    /// <summary>
    /// Creates the project of a commission, once. The identity is recorded first, so a retry after a
    /// failure creates the same project and no second one.
    /// </summary>
    public Guid CreateFrom(Guid id, string template, CreateProject create)
    {
        var item = Item(id);
        if (item.Status is CommissionStatus.Assigned or CommissionStatus.Declined or CommissionStatus.Cancelled)
        {
            throw new InvalidOperationException("Accept the commission first.");
        }

        var project = item.ProjectId == Guid.Empty ? newId() : item.ProjectId;
        items[(item.ConnectionId, item.ExternalId)] = item with { ProjectId = project };
        create(project, template, item.Commission);
        return project;
    }

    /// <summary>Links existing work. A commission has one project; a repeat changes nothing.</summary>
    public bool Link(Guid id, Guid projectId)
    {
        var item = Item(id);
        if (item.ProjectId != Guid.Empty && item.ProjectId != projectId)
        {
            return false;
        }

        items[(item.ConnectionId, item.ExternalId)] = item with { ProjectId = projectId };
        return true;
    }
}
