using Larik.AI;
using Larik.Application;
using Larik.Contracts;
using Larik.Integrations.Connectors;
using Larik.Integrations.Delivery;
using Larik.Integrations.Desk;
using Larik.RemoteContent;
using Larik.Sync;

namespace Larik.Desktop;

/// <summary>
/// The adapters a build comes with, for everything outside the device. Larik ships none yet, so the
/// panels for them say so. Nothing here is used until its module is on and the writer asks.
/// </summary>
internal sealed class Connections
{
    /// <summary>Who the writer is to a desk or a library.</summary>
    public string UserId { get; init; } = AssignmentDesk.Me;

    public IReadOnlyList<ModelProvider> Models { get; init; } = [];

    public IReadOnlyList<IResearchServer> Research { get; init; } = [];

    /// <summary>Connects a server by its name and address. Null while nothing that ships can reach the network.</summary>
    public Func<string, Uri, CancellationToken, Task<IResearchServer>>? Connect { get; init; }

    public IReadOnlyList<(IDeskProvider Desk, WorkflowMapping Mapping)> Desks { get; init; } = [];

    /// <summary>Where finished work goes, each named after the desk it belongs to.</summary>
    public IReadOnlyList<IDeliveryDestination> Destinations { get; init; } = [];

    public IReadOnlyList<IRemoteCms> Sites { get; init; } = [];

    public IReadOnlyList<IAssetProvider> Libraries { get; init; } = [];

    public IReadOnlyList<(string Destination, ISyncTransport Transport)> Backends { get; init; } = [];

    /// <summary>One inbox for every project opened in this run.</summary>
    public DeskInbox Inbox => field ??= Connected();

    private readonly Dictionary<string, DeliveryQueue> queues = [];

    public DeliveryQueue Deliveries(IDeliveryDestination destination, TimeProvider time) =>
        queues.TryGetValue(destination.Name, out var known)
            ? known
            : queues[destination.Name] = new(destination, time, Guid.NewGuid);

    /// <summary>What was submitted in this run, by destination.</summary>
    public List<(DeliveryQueue Queue, Guid Id, string Title)> Submitted { get; } = [];

    private DeskInbox Connected()
    {
        var inbox = new DeskInbox(UserId, Guid.NewGuid);
        foreach (var (desk, mapping) in Desks)
        {
            inbox.Connect(desk, mapping);
        }

        return inbox;
    }

    /// <summary>Why a module that is on has nothing to work with, or null.</summary>
    public string? Missing(string moduleId) => moduleId switch
    {
        AssistantModule.Id when Models.Count == 0 => Connect is null
            ? "No model comes with this version, and no research server can be connected."
            : "No model comes with this version. Research servers can be added by address.",
        DesksModule.Id when Desks.Count == 0 => "No assignment desk can be connected in this version.",
        SitesModule.Id when Sites.Count == 0 => "No website can be connected in this version.",
        SyncModule.Id when Backends.Count == 0 => "No server can be connected in this version. Everything stays on this computer.",
        _ => null,
    };
}

/// <summary>A small text kept on this device, apart from the project and its backups.</summary>
internal sealed class DeviceFile(string path) : IRemoteStore, IClientStorage
{
    public bool Durable => true;

    public string? Read() => File.Exists(path) ? File.ReadAllText(path) : null;

    public void Write(string state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", state);
        File.Move(path + ".tmp", path, overwrite: true);
    }
}

/// <summary>Who writes at this device. It stays the same, so that "mine" still is after a restart.</summary>
internal static class DeviceActor
{
    public static Guid Read(string directory)
    {
        var file = new DeviceFile(Path.Combine(directory, "writer.id"));
        try
        {
            if (Guid.TryParse(file.Read(), out var known) && known != Guid.Empty)
            {
                return known;
            }

            var made = Guid.NewGuid();
            file.Write(made.ToString("D"));
            return made;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Guid.NewGuid();
        }
    }
}

internal sealed partial class Workspace
{
    public Connections Connections => services.Connections;

    public bool IsOn(string moduleId) => Modules.Active.Contains(moduleId);

    /// <summary>Kept for this copy of the project alone, so that a restored backup starts unconnected.</summary>
    private DeviceFile OnDevice(string name) =>
        new(Path.Combine(services.PreferencesDirectory, "connections", $"{ProjectId:N}-{project.CopyId:N}", name));

    /// <summary>A file name for a connection, whatever its own name holds.</summary>
    private static string FileFor(string kind, string connectionId) =>
        $"{kind}-{ReviewRounds.Digest(connectionId)[..16]}.json";

    /// <summary>
    /// Does something slow apart from the window and comes back to the UI thread with the result, so that
    /// what follows an await may touch the project.
    /// </summary>
    public Task<T> AwayAsync<T>(Func<Task<T>> work) => AwayAsync(services.Ui, work);

    public static Task<T> AwayAsync<T>(Larik.Application.IUiDispatcher ui, Func<T> work) => AwayAsync(ui, () => Task.FromResult(work()));

    private static Task<T> AwayAsync<T>(Larik.Application.IUiDispatcher ui, Func<Task<T>> work)
    {
        var back = new TaskCompletionSource<T>();
        Task.Run(work).ContinueWith(
            done => ui.Post(() =>
            {
                if (done.IsCompletedSuccessfully)
                {
                    back.SetResult(done.Result);
                }
                else if (done.IsCanceled)
                {
                    back.SetCanceled();
                }
                else
                {
                    back.SetException(done.Exception!.InnerExceptions);
                }
            }),
            TaskScheduler.Default);
        return back.Task;
    }

    /// <summary>The other way: does something on the UI thread for work that runs apart from it.</summary>
    public Task<T> OnUiAsync<T>(Func<Task<T>> work)
    {
        var back = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        services.Ui.Post(async () =>
        {
            try
            {
                back.SetResult(await work());
            }
            catch (Exception error)
            {
                back.SetException(error);
            }
        });
        return back.Task;
    }

    public Task<T> AwayAsync<T>(Func<T> work) => AwayAsync(() => Task.FromResult(work()));

    /// <summary>The text of a document that may leave the device: private lines are gone. Null when that is not certain.</summary>
    public string? PublicText(Guid documentId) =>
        Larik.Markdown.LarikMarkdown.Analyze(Current(documentId)) is { Blocked: false } analysis ? analysis.PublicSource : null;

    /// <summary>The text of a document as it was at a revision, found again in the project's history.</summary>
    public Task<string?> EarlierAsync(Guid documentId, Guid revision) => AwayAsync(() =>
    {
        Larik.Core.ProjectState? state = null;
        foreach (var payload in project.ReadPayloads(0))
        {
            var applied = state is null
                ? Larik.Core.Replaying.FromStart(project.ProjectId, project.RootId, [payload])
                : Larik.Core.Replaying.Run(state, [payload]);
            if (applied.Rejection != Rejection.None)
            {
                return null;
            }

            state = applied.State;
            if (Larik.Core.Engine.Revision(state, documentId) == revision)
            {
                return Larik.Core.Engine.Source(state, documentId);
            }
        }

        return null;
    });
}

/// <summary>One slow thing at a time in a panel, which shows that it is under way.</summary>
internal abstract class ServicePanel(Desk desk)
{
    protected Desk Desk => desk;

    protected Workspace Workspace => desk.Workspace;

    public bool Busy { get; private set; }

    /// <summary>Talks to something outside. A second press while it runs does nothing.</summary>
    protected async Task AwayAsync(Func<Task> work)
    {
        if (Busy)
        {
            return;
        }

        Busy = true;
        desk.Say("");
        try
        {
            await work();
        }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException)
        {
            desk.Say("There was no answer.");
        }
        finally
        {
            Busy = false;
        }

        desk.Refresh();
    }

    protected void Redraw() => desk.Say(desk.Message);

    protected string TitleOf(Guid node) => Workspace.Nodes.FirstOrDefault(n => n.NodeId == node)?.Title ?? "a removed document";
}
