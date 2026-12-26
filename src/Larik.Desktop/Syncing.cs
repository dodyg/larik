using System.Text.Json;
using Goo;
using Goo.Widgets;
using Larik.Application;
using Larik.Assets;
using Larik.Contracts;
using Larik.Plugin.Abstractions;
using Larik.Protocol;
using Larik.Sync;
using Disclosure = Larik.Sync.Disclosure;

namespace Larik.Desktop;

/// <summary>Lets this project be kept together with a copy on a server. It adds nothing through the plugin host.</summary>
internal sealed class SyncModule() : BundledModule(Id, Help)
{
    public const string Id = "dev.larik.sync";

    private const string Help = """
        Keeps this project the same as a copy on a server. It is in the side panel under Modules, Synchronization.

        No server can be connected in this version. Everything stays on this computer.

        Once there is one, you see what would be sent before you connect. When something was changed in both places, you choose which text to keep or write one from both. Private notes in the text go along, because the copy is a whole project.
        """;

    protected override void Register(IPluginContext context)
    {
    }
}

/// <summary>
/// The open project for a synchronization that runs apart from the window. It holds only for the state
/// it began with: when the writer changes something meanwhile, it stops and nothing is overwritten.
/// </summary>
internal sealed class OpenReplica(
    ProjectSession session, ProjectReplica replica, Func<Func<Rejection>, Task<Rejection>> change) : ILocalReplica
{
    private long version;

    /// <summary>Whether the last run ended because the project changed under it.</summary>
    public bool Overtaken { get; private set; }

    public void Begin() => (version, Overtaken) = (session.State.Version, false);

    private IOException Stop()
    {
        Overtaken = true;
        return new IOException("The project changed meanwhile.");
    }

    public IReadOnlyList<LocalItem> Read()
    {
        var items = replica.Read();
        return session.State.Version == version ? items : throw Stop();
    }

    public void Apply(IReadOnlyList<LocalItem> items)
    {
        var rejection = change(() =>
        {
            if (session.State.Version != version)
            {
                return Rejection.StaleVersion;
            }

            replica.Apply(items);
            version = session.State.Version;
            return Rejection.None;
        }).GetAwaiter().GetResult();
        if (rejection != Rejection.None)
        {
            throw Stop();
        }
    }

    public byte[]? Asset(string digest) => replica.Asset(digest);

    public void StoreAsset(string digest, byte[] bytes) => replica.StoreAsset(digest, bytes);
}

internal sealed partial class Workspace
{
    public (SyncClient Client, OpenReplica Replica) StartSync()
    {
        var replica = new ProjectReplica(session, services.ActorId, preferences.ReplicaId, services.Time, new(
            record => project.ReadOriginal(record.Digest),
            (bytes, record) =>
            {
                // An image from a server is checked like one from a file.
                if (Importer.Inspect(bytes).Format != record.Format)
                {
                    throw new InvalidDataException("An image from the server is not what it says it is.");
                }

                project.ImportOriginal(Guid.NewGuid(), bytes, record.Format);
            }));
        var open = new OpenReplica(session, replica, change => OnUiAsync(() => Task.FromResult(ChangeNow(change))));
        try
        {
            return (new(ProjectId, open, OnDevice("sync.json"), Guid.NewGuid), open);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("What was last synchronized cannot be read, so this project cannot go on with it.");
        }
    }
}

/// <summary>Connects the project to a server on request, shows how that stands and lets conflicts be settled.</summary>
internal sealed class SyncView : ServicePanel, IDisposable
{
    private (SyncClient Client, OpenReplica Replica)? started;
    private CancellationTokenSource? stop;

    public SyncView(Desk desk) : base(desk)
    {
        desk.Owned.Add(this);
        desk.Workspace.SaveStateChanged += Saved;
        desk.Workspace.ModulesChanged += StopWhenOff;
    }

    public string Server { get; set; } = "";

    /// <summary>What connecting would send, waiting for a yes.</summary>
    public Disclosure? Shown { get; private set; }

    public bool Connected { get; private set; }

    public SyncStatus Status { get; private set; } = SyncStatus.Off;

    public IReadOnlyList<SyncConflict> Conflicts { get; private set; } = [];

    /// <summary>Texts written to settle a conflict, by item.</summary>
    public Dictionary<Guid, string> Combined { get; } = [];

    private (string Destination, ISyncTransport Transport)? Backend =>
        Workspace.Connections.Backends is { Count: > 0 } all ? all.FirstOrDefault(b => b.Destination == Server) is { Transport: not null } chosen ? chosen : all[0] : null;

    private SyncClient Client => (started ??= Workspace.StartSync()).Client;

    private void Saved()
    {
        if (started is not null && !Busy && Connected)
        {
            Client.Saved();
            Status = Client.Status;
        }
    }

    private void StopWhenOff()
    {
        if (!Workspace.IsOn(SyncModule.Id) && started is not null && Connected)
        {
            stop?.Cancel();
            Connected = false;
            Status = SyncStatus.Off;
        }
    }

    /// <summary>Runs work that reads or writes the project apart from the window, from a saved state.</summary>
    private Task WorkAsync(Func<SyncClient, CancellationToken, Task> work) => AwayAsync(async () =>
    {
        if (!await Workspace.FlushAsync())
        {
            Desk.Say("Some changes are not saved yet.");
            return;
        }

        var client = Client;
        var replica = started!.Value.Replica;
        replica.Begin();
        using var mine = stop = new CancellationTokenSource();
        try
        {
            await Workspace.AwayAsync(async () =>
            {
                await work(client, mine.Token);
                return true;
            });
        }
        catch (IOException) when (replica.Overtaken)
        {
        }
        finally
        {
            stop = null;
            (Status, Conflicts) = (Connected ? client.Status : SyncStatus.Off, client.Conflicts);
        }

        Desk.Say(replica.Overtaken ? "You changed something while it ran, so it stopped. Nothing is lost; synchronize again." : "");
    });

    public Task PreviewAsync() => WorkAsync((client, _) =>
    {
        Shown = Backend is { } backend ? client.Preview(backend.Destination) : null;
        return Task.CompletedTask;
    });

    public void DoNotConnect()
    {
        Shown = null;
        Desk.Say("Nothing was sent.");
    }

    public async Task ConnectAsync()
    {
        if (Shown is null || Backend is not { } backend || Shown.Destination != backend.Destination || Busy)
        {
            return;
        }

        Shown = null;
        Client.Connect(backend.Transport);
        Connected = true;
        await SynchronizeAsync();
    }

    public Task SynchronizeAsync() => WorkAsync((client, token) => client.SyncAsync(token));

    public void Disconnect()
    {
        if (Busy)
        {
            return;
        }

        Client.Disconnect();
        (Connected, Status) = (false, SyncStatus.Off);
        Desk.Say("Disconnected. Saving goes on here.");
    }

    public async Task ResolveAsync(SyncConflict conflict, SyncItem? chosen, string? markdown = null)
    {
        await WorkAsync((client, _) =>
        {
            client.Resolve(conflict.ItemId, chosen is null or { Deleted: true }
                ? null
                : new(chosen.Id, chosen.ParentId, chosen.Kind, chosen.Title, markdown ?? chosen.Markdown, chosen.Digest, chosen.Extra));
            return Task.CompletedTask;
        });
        if (Conflicts.All(c => c.ItemId != conflict.ItemId))
        {
            Combined.Remove(conflict.ItemId);
            Desk.Say("Settled here. The next synchronization sends it.");
        }
    }

    private string Said() => Busy ? "Working\u2026" : Status switch
    {
        SyncStatus.Offline => "The server was not reached. Everything is saved here.",
        SyncStatus.Pending => "There are changes the server does not have yet.",
        SyncStatus.Syncing => "Not finished. Synchronize again.",
        SyncStatus.Synchronized => "The server has everything.",
        SyncStatus.Conflict => "Something was changed in both places.",
        SyncStatus.Denied => "The server refused. Everything is saved here.",
        _ => "Not connected. Saving is only on this computer.",
    };

    public IEnumerable<Blob> Items()
    {
        if (Workspace.Connections.Missing(SyncModule.Id) is { } missing)
        {
            yield return Kit.Muted(missing);
            yield break;
        }

        // Read once per redraw of an open group; a damaged state file must not end the window.
        string? damaged = null;
        try
        {
            _ = Client;
        }
        catch (InvalidDataException error)
        {
            damaged = error.Message;
        }

        if (damaged is not null)
        {
            yield return Kit.Label(damaged);
            yield break;
        }

        yield return Kit.Label(Said());
        if (Client.Warning is { } warning)
        {
            yield return Kit.Label(warning);
        }

        if (!Connected)
        {
            foreach (var row in Connecting())
            {
                yield return row;
            }

            yield break;
        }

        yield return Kit.Line(
            Kit.Press(Desk, "Synchronize now", SynchronizeAsync, ButtonVariant.Primary),
            Kit.Press(Desk, "Disconnect", Disconnect, ButtonVariant.Ghost));
        foreach (var conflict in Conflicts)
        {
            yield return Settling(conflict);
        }
    }

    private IEnumerable<Blob> Connecting()
    {
        var backends = Workspace.Connections.Backends;
        if (backends.Count > 1)
        {
            yield return Kit.Choose("Server", backends.Select(b => (b.Destination, b.Destination)), Backend!.Value.Destination, server =>
            {
                (Server, Shown) = (server, null);
                Desk.Say("");
            });
        }

        if (!Busy && Client.WasConnected)
        {
            yield return Kit.Muted("It was connected before. Each start needs your yes again.");
        }

        if (Shown is { } shown)
        {
            yield return Kit.Card(
                Kit.Label(shown.Text),
                Kit.Muted("The text goes as it is written, private notes in it included."),
                Kit.Line(
                    Kit.Press(Desk, "Connect and send", ConnectAsync, ButtonVariant.Primary),
                    Kit.Press("Do not connect", DoNotConnect, ButtonVariant.Ghost)));
        }
        else
        {
            yield return Kit.Line(Kit.Press(Desk, "Show what would be sent", PreviewAsync, ButtonVariant.Primary));
        }

        if (!Busy)
        {
            yield return Kit.Muted(Client.Remote);
        }
    }

    private Blob Settling(SyncConflict conflict)
    {
        var (mine, theirs) = (conflict.Mine, conflict.Theirs);
        static string Named(SyncItem? item) => item is null or { Deleted: true } ? "deleted" : $"\u201c{item.Title}\u201d";
        var rows = new List<Blob>
        {
            Kit.Strong(mine?.Title ?? theirs.Title), Kit.Muted(conflict.Reason),
            Kit.Muted($"Here: {Named(mine)}. On the server: {Named(theirs)}."),
        };
        var both = mine is { Deleted: false } && !theirs.Deleted;
        if (both && mine!.Markdown != theirs.Markdown)
        {
            rows.Add(Kit.Muted("\u201cNow\u201d is the text here, \u201cAfter\u201d the text on the server."));
            rows.AddRange(Kit.Difference(mine.Markdown, theirs.Markdown));
        }

        rows.Add(Kit.Line(
            Kit.Press(Desk, "Keep mine", () => ResolveAsync(conflict, mine)),
            Kit.Press(Desk, "Take the server's", () => ResolveAsync(conflict, theirs))));
        if (both && mine!.Kind == SyncKinds.Document)
        {
            var id = conflict.ItemId;
            if (Combined.TryGetValue(id, out var text))
            {
                rows.Add(Kit.Area(new TextArea(text, next => Combined[id] = next, "") { Label = "Your own version", MinimumRows = 4, MaximumRows = 14 }));
                rows.Add(Kit.Line(Kit.Press(Desk, "Use this text", () => ResolveAsync(conflict, mine, Combined[id]))));
            }
            else
            {
                rows.Add(Kit.Line(Kit.Press("Write one from both\u2026", () =>
                {
                    Combined[id] = mine.Markdown + "\n\n" + theirs.Markdown;
                    Desk.Say("");
                }, ButtonVariant.Ghost)));
            }
        }

        return Kit.Card(rows);
    }

    public void Dispose()
    {
        stop?.Cancel();
        Workspace.SaveStateChanged -= Saved;
        Workspace.ModulesChanged -= StopWhenOff;
    }
}
