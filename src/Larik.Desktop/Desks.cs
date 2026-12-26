using System.Globalization;
using Goo;
using Goo.Widgets;
using Larik.Contracts;
using Larik.Integrations.Delivery;
using Larik.Integrations.Desk;
using Larik.Markdown;
using Larik.Plugin.Abstractions;

namespace Larik.Desktop;

/// <summary>Shows what assignment desks ask for. It adds nothing through the plugin host.</summary>
internal sealed class DesksModule() : BundledModule(Id, Help)
{
    public const string Id = "dev.larik.desks";

    private const string Help = """
        Shows assignments from an editorial desk, and submits finished work to it. It is in the side panel under Modules, Assignment desks.

        No desk can be connected in this version, so the panel stays empty.

        Once there is one, you can accept an assignment, make a project for it and submit the open document. A desk is asked only when you press the button, and what you submit goes without your private notes.
        """;

    protected override void Register(IPluginContext context)
    {
    }
}

internal sealed partial class Workspace
{
    /// <summary>Makes a project beside this one, with a brief among its research, and closes it again.</summary>
    public async Task CreateOtherAsync(string directory, ProjectTemplate template, string name, Guid projectId, string brief)
    {
        using var made = Create(directory, template, name, services, projectId);
        made.Replace(made.Add(made.ResearchId, NodeKinds.Document, "Brief"), brief);
        if (!await made.CloseAsync())
        {
            throw new IOException("The brief could not be saved in the new project.");
        }
    }
}

/// <summary>
/// The writer's assignments from the desks that are connected, and work on its way to them. A desk only
/// hears of what is done here when the writer asks, and it never changes a draft.
/// </summary>
internal sealed class DesksView(Desk desk) : ServicePanel(desk)
{
    private readonly HashSet<Guid> unmade = [];
    private IReadOnlyList<InboxItem>? items;

    /// <summary>What was in the inbox when it was last looked at.</summary>
    public IReadOnlyList<InboxItem> Inbox => items ?? [];

    public CommissionStatus? Status { get; set; }

    public string Connection { get; set; } = "";

    public string Type { get; set; } = "";

    public string Before { get; set; } = "";

    public ProjectTemplate Template { get; set; } = ProjectTemplate.Blank;

    private Connections Connections => Workspace.Connections;

    /// <summary>Everything that asks a desk goes through here, apart from the window and one at a time.</summary>
    private Task InboxAsync(Func<DeskInbox, string> work) => AwayAsync(async () =>
    {
        DateTimeOffset? before = null;
        if (Before.Trim().Length > 0)
        {
            if (!DateOnly.TryParseExact(Before.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                Desk.Say("Write the date like 2027-01-31.");
                return;
            }

            var end = day.ToDateTime(new TimeOnly(23, 59, 59));
            before = new DateTimeOffset(end, Workspace.Time.LocalTimeZone.GetUtcOffset(end));
        }

        var filter = new InboxFilter(
            ConnectionId: Connection.Length > 0 ? Connection : null, Type: Type.Trim().Length > 0 ? Type.Trim() : null,
            Status: Status, DueBefore: before);
        var inbox = Connections.Inbox;
        (var said, items) = await Workspace.AwayAsync(() => (work(inbox), inbox.Items(filter)));
        Desk.Say(said);
    });

    public Task CheckAsync() => InboxAsync(inbox => inbox.Synchronize() is { Count: > 0 } unreachable
        ? $"Not reached: {string.Join(", ", unreachable)}. What was done here waits."
        : "Up to date with the desks.");

    public Task FilterAsync() => InboxAsync(_ => "");

    private Task MoveAsync(Func<DeskInbox, bool> move, string done) => InboxAsync(inbox =>
        move(inbox) ? done + " The desk is told at the next check." : "Not changed: the assignment is not in that state any more.");

    public Task AcceptAsync(Guid id) => MoveAsync(inbox => inbox.Accept(id), "Accepted.");

    public Task DeclineAsync(Guid id) => MoveAsync(inbox => inbox.Decline(id), "Declined.");

    public Task StartAsync(Guid id) => MoveAsync(inbox => inbox.Start(id), "Started.");

    public Task LinkAsync(Guid id)
    {
        var project = Workspace.ProjectId;
        return InboxAsync(inbox => inbox.Link(id, project) ? "This project is its work now." : "It has another project already.");
    }

    /// <summary>A new project of its own beside this one. Trying again makes the same project.</summary>
    public async Task CreateAsync(InboxItem item)
    {
        if (await Desk.Picker.FolderAsync("Where to keep the new project") is not { } parent)
        {
            return;
        }

        var commission = item.Commission;
        var name = string.Concat(commission.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c)).Trim(' ', '.');
        name = name.Length == 0 ? "Assignment" : name.Length > 80 ? name[..80].Trim(' ', '.') : name;
        var directory = Path.Combine(parent, name + ".larik");
        if (Directory.Exists(directory) || File.Exists(directory))
        {
            Desk.Say($"{directory} exists already. Choose another folder.");
            return;
        }

        var project = Guid.Empty;
        await InboxAsync(inbox =>
        {
            project = inbox.CreateFrom(item.Id, Template.ToString(), (_, _, _) => { });
            return "";
        });
        if (project == Guid.Empty)
        {
            return;
        }

        unmade.Add(item.Id);
        await Workspace.CreateOtherAsync(directory, Template, name, project, commission.Brief);
        unmade.Remove(item.Id);
        Desk.Say($"Made {directory}. Open it from the start screen.");
    }

    /// <summary>Shows what would be delivered, from the open document as it is now.</summary>
    public async Task SubmitAsync(InboxItem item, IDeliveryDestination destination)
    {
        if (Desk.Document is not { } document || !await Workspace.FlushAsync())
        {
            Desk.Say("Open the document to submit first, and let it be saved.");
            return;
        }

        if (Workspace.PublicText(document) is not { } text)
        {
            Desk.Say("Not submitted: what is private in the text is not certain.");
            return;
        }

        var assets = Workspace.Assets.ToDictionary(a => a.AssetId, a => a.Digest);
        var placed = Placements.Find(text).Where(p => p.AssetId is not null).Select(p => p.AssetId!.Value).Distinct().ToList();
        if (placed.Any(id => !assets.ContainsKey(id)))
        {
            Desk.Say("Not submitted: an image of the text is missing.");
            return;
        }

        var (title, version, user) = (TitleOf(document), item.Commission.Version, Connections.UserId);
        Desk.Ask(new(
            $"Submit \u201c{title}\u201d to {destination.Name}?",
            $"For \u201c{item.Commission.Title}\u201d. This sends {WordCounter.CountSource(text).Body:N0} words and {placed.Count} images as they are now, "
            + "without your private notes. What you write later is not part of it.",
            () => AwayAsync(async () =>
            {
                var queue = Connections.Deliveries(destination, Workspace.Time);
                var id = queue.Queue(item.ExternalId, version, document, text, [.. placed.Select(p => assets[p])], user);
                Connections.Submitted.Add((queue, id, title));
                await RunAsync(queue, id, item.Id);
            })));
    }

    private async Task RunAsync(DeliveryQueue queue, Guid id, Guid? item)
    {
        await Workspace.AwayAsync(() =>
        {
            queue.Run();
            return true;
        });
        var delivery = queue[id];
        if (delivery.State == DeliveryState.Delivered && item is { } assignment)
        {
            var inbox = Connections.Inbox;
            items = await Workspace.AwayAsync(() =>
            {
                inbox.Submitted(assignment);
                inbox.Synchronize();
                return inbox.Items();
            });
        }

        Desk.Say(Said(delivery.State) + (delivery.Reason.Length > 0 ? $" {delivery.Reason}" : ""));
    }

    private Guid? AssignmentOf(Delivery delivery) =>
        Inbox.FirstOrDefault(i => i.ExternalId == delivery.Submission.AssignmentId && i.ConnectionId == delivery.Submission.Destination)?.Id;

    public Task TryAgainAsync(DeliveryQueue queue, Guid id) => AwayAsync(async () =>
    {
        queue.Retry(id);
        await RunAsync(queue, id, AssignmentOf(queue[id]));
    });

    public void Cancel(DeliveryQueue queue, Guid id)
    {
        if (!Busy)
        {
            queue.Cancel(id);
            Desk.Say("Cancelled. What had arrived already stays there.");
        }
    }

    private static string Said(DeliveryState state) => state switch
    {
        DeliveryState.Queued => "Waiting to be sent.",
        DeliveryState.Delivered => "Delivered.",
        DeliveryState.Rejected => "The desk did not take it.",
        DeliveryState.Unknown => "Sent, with no answer. The desk is asked first before it is sent again.",
        DeliveryState.Blocked => "Not sent.",
        DeliveryState.DeadLetter => "Given up after several tries.",
        _ => "Cancelled.",
    };

    private static string Said(CommissionStatus status) => status switch
    {
        CommissionStatus.InProgress => "In progress",
        CommissionStatus.ChangesRequested => "Changes requested",
        _ => status.ToString(),
    };

    public IEnumerable<Blob> Items()
    {
        if (Connections.Missing(DesksModule.Id) is { } missing)
        {
            yield return Kit.Muted(missing);
            yield break;
        }

        yield return Kit.Line(Kit.Press(Desk, Busy ? "Working\u2026" : "Check the desks", CheckAsync, ButtonVariant.Primary));
        if (items is null)
        {
            yield return Kit.Muted("Nothing is asked of a desk until you check.");
            yield break;
        }

        void Refilter() => _ = Kit.Run(Desk, FilterAsync);
        yield return Kit.Choose(
            "State", [((CommissionStatus?)null, "Any"), .. Enum.GetValues<CommissionStatus>().Select(s => ((CommissionStatus?)s, Said(s)))], Status, status =>
            {
                Status = status;
                Refilter();
            });
        if (Connections.Desks.Count > 1)
        {
            yield return Kit.Choose("Desk", [("", "Any"), .. Connections.Desks.Select(d => (d.Desk.ConnectionId, d.Desk.ConnectionId))], Connection, connection =>
            {
                Connection = connection;
                Refilter();
            });
        }

        yield return Kit.Field(Type, text => Type = text, "Kind", "Any");
        yield return Kit.Field(Before, text => Before = text, "Due before", "2027-01-31, or empty");
        yield return Kit.Line(Kit.Press(Desk, "Filter", FilterAsync));
        if (items.Count == 0)
        {
            yield return Kit.Muted("No assignment here.");
        }

        foreach (var item in items)
        {
            yield return Card(item);
        }

        foreach (var row in OnTheirWay())
        {
            yield return row;
        }
    }

    private Blob Card(InboxItem item)
    {
        var commission = item.Commission;
        var due = commission.Due is { } at
            ? $"Due {TimeZoneInfo.ConvertTime(at, Workspace.Time.LocalTimeZone):yyyy-MM-dd HH:mm}. " : "";
        var words = commission.TargetWords > 0 ? $"{commission.TargetWords:N0} words. " : "";
        var rows = new List<Blob>
        {
            Kit.Strong(commission.Title),
            Kit.Muted($"{commission.Type}, {item.ConnectionId}. {Said(item.Status)}."),
            Kit.Muted($"{due}{words}Priority {commission.Priority}."),
        };
        if (commission.Brief.Length > 0)
        {
            rows.Add(Kit.Label(commission.Brief));
        }

        void Listed(string title, IReadOnlyList<string> values)
        {
            if (values.Count > 0)
            {
                rows.Add(Kit.Muted($"{title}: {string.Join(", ", values)}"));
            }
        }

        Listed("Needs sources", commission.RequiredSources);
        Listed("Needs images", commission.RequiredAssets);
        rows.AddRange(item.Flags.Select(Kit.Label));
        if (item.Pending.Count > 0)
        {
            rows.Add(Kit.Muted("The desk is not told yet."));
        }

        if (item.Stale)
        {
            rows.Add(Kit.Muted("The desk no longer lets you see this. Your own project stays."));
            return Kit.Card(rows);
        }

        var (id, status) = (item.Id, item.Status);
        var actions = new List<Blob>();
        if (status == CommissionStatus.Assigned)
        {
            actions.Add(Kit.Press(Desk, "Accept", () => AcceptAsync(id), ButtonVariant.Primary));
            actions.Add(Kit.Press(Desk, "Decline", () => DeclineAsync(id), ButtonVariant.Ghost));
        }

        if (status is CommissionStatus.Accepted or CommissionStatus.ChangesRequested)
        {
            actions.Add(Kit.Press(Desk, "Start on it", () => StartAsync(id), ButtonVariant.Primary));
        }

        var open = status is not (CommissionStatus.Assigned or CommissionStatus.Declined or CommissionStatus.Cancelled);
        if (item.ProjectId == Workspace.ProjectId)
        {
            rows.Add(Kit.Muted("This project is its work."));
            if (status is CommissionStatus.InProgress or CommissionStatus.ChangesRequested)
            {
                actions.AddRange(Connections.Destinations.Where(d => d.Name == item.ConnectionId)
                    .Select(d => Kit.Press(Desk, "Submit the open document\u2026", () => SubmitAsync(item, d))));
            }
        }
        else if (item.ProjectId != Guid.Empty && !unmade.Contains(id))
        {
            rows.Add(Kit.Muted("Another project is its work."));
        }
        else if (open)
        {
            rows.Add(Kit.Choose("New project from", Enum.GetValues<ProjectTemplate>().Select(t => (t, t == ProjectTemplate.ResearchPaper ? "Research paper" : t.ToString())), Template, template =>
            {
                Template = template;
                Desk.Say("");
            }));
            actions.Add(Kit.Press(Desk, "Make a project for it\u2026", () => CreateAsync(item)));
            if (item.ProjectId == Guid.Empty)
            {
                actions.Add(Kit.Press(Desk, "Use this project", () => LinkAsync(id)));
            }
        }

        if (actions.Count > 0)
        {
            rows.Add(Kit.Line([.. actions]));
        }

        return Kit.Card(rows);
    }

    private IEnumerable<Blob> OnTheirWay()
    {
        if (Connections.Submitted.Count == 0)
        {
            yield break;
        }

        yield return Kit.Strong("Submitted");
        if (Busy)
        {
            yield return Kit.Muted("Working\u2026");
            yield break;
        }

        foreach (var (queue, id, title) in Connections.Submitted.AsEnumerable().Reverse())
        {
            var delivery = queue[id];
            var rows = new List<Blob>
            {
                Kit.Label($"{title}, to {delivery.Submission.Destination}"),
                Kit.Muted($"{Said(delivery.State)} {delivery.Reason}"),
            };
            var again = delivery.State is DeliveryState.Queued or DeliveryState.Unknown or DeliveryState.DeadLetter;
            if (again)
            {
                rows.Add(Kit.Line(
                    Kit.Press(Desk, delivery.State == DeliveryState.Unknown ? "Ask what became of it" : "Try again", () => TryAgainAsync(queue, id)),
                    Kit.Press(Desk, "Cancel", () => Cancel(queue, id), ButtonVariant.Ghost)));
            }

            yield return Kit.Card(rows);
        }
    }
}
