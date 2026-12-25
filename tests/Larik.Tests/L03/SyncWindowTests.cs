using Larik.Desktop;
using Larik.Protocol;
using Larik.Server;
using Larik.Sync;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.L03;

public sealed class SyncWindowTests
{
    private static async Task<(Window Window, SyncView View, Wire Wire, ProjectHub Hub, Principal Who)> Open()
    {
        var backends = new List<(string, ISyncTransport)>();
        var window = new Window(connections: new() { Backends = backends });
        var who = new Principal(Guid.NewGuid());
        var hub = new ProjectHub(window.Workspace.ProjectId, who);
        var wire = new Wire(hub, who);
        backends.Add(("https://sync.invalid", wire));
        await window.Workspace.EnableModuleAsync(SyncModule.Id);
        window.Type("One.");
        return (window, new SyncView(window.Desk), wire, hub, who);
    }

    /// <summary>Another device changes the same document on the server.</summary>
    private static void Elsewhere(ProjectHub hub, Principal who, Guid project, Guid document, string text)
    {
        var now = hub.Pull(who, new(ProtocolVersion.Current, project, 0, 200)).Entries.Last(e => e.Item.Id == document).Item;
        hub.Push(who, new(ProtocolVersion.Current, project, [new(Guid.NewGuid(), now, now with { Markdown = text })]));
    }

    [Test]
    public async Task SYN_01_nothing_goes_before_the_writer_saw_what_would_and_the_open_text_follows_the_server()
    {
        var (window, view, wire, hub, who) = await Open();
        using var closing = window;
        await view.ConnectAsync();
        await view.PreviewAsync();
        await Assert.That(view.Shown!.Text).Contains("https://sync.invalid");
        _ = view.Items().ToList();
        await Assert.That(wire.Pushes).IsEqualTo(0);
        await view.ConnectAsync();
        await Assert.That(view.Status).IsEqualTo(SyncStatus.Synchronized);

        var document = window.Desk.Document!.Value;
        Elsewhere(hub, who, window.Workspace.ProjectId, document, "One, from elsewhere.");
        await view.SynchronizeAsync();
        window.Desk.Refresh();
        await Assert.That(window.Desk.Left!.Buffer.Text).IsEqualTo("One, from elsewhere.");
        window.Workspace.Replace(document, "One, mine.");
        await Assert.That(view.Status).IsEqualTo(SyncStatus.Pending);
        wire.Down = true;
        await view.SynchronizeAsync();
        await Assert.That(view.Status).IsEqualTo(SyncStatus.Offline);
        _ = view.Items().ToList();
    }

    [Test]
    public async Task SYN_04_a_conflict_shows_both_and_ends_with_the_text_the_writer_wrote()
    {
        var (window, view, _, hub, who) = await Open();
        using var closing = window;
        await view.PreviewAsync();
        await view.ConnectAsync();
        var document = window.Desk.Document!.Value;
        Elsewhere(hub, who, window.Workspace.ProjectId, document, "Theirs.");
        window.Workspace.Replace(document, "Mine.");
        window.Desk.Refresh();
        await view.SynchronizeAsync();
        await Assert.That((view.Status, window.Workspace.Current(document))).IsEqualTo((SyncStatus.Conflict, "Mine."));
        _ = view.Items().ToList();
        var conflict = view.Conflicts.Single();
        await Assert.That(conflict.Theirs.Markdown).IsEqualTo("Theirs.");
        await view.ResolveAsync(conflict, conflict.Mine, "Both.");
        await Assert.That((window.Workspace.Current(document), view.Conflicts.Count)).IsEqualTo(("Both.", 0));
        await view.SynchronizeAsync();
        await Assert.That(view.Status).IsEqualTo(SyncStatus.Synchronized);
    }

    /// <summary>Lets something happen while the project waits for the server.</summary>
    private sealed class Slow(ISyncTransport inner) : ISyncTransport
    {
        public Action? Meanwhile { get; set; }

        public Task<PushResponse> PushAsync(PushRequest request, CancellationToken cancellation) => inner.PushAsync(request, cancellation);

        public Task<PullResponse> PullAsync(PullRequest request, CancellationToken cancellation)
        {
            var page = inner.PullAsync(request, cancellation);
            Meanwhile?.Invoke();
            Meanwhile = null;
            return page;
        }

        public Task<long> UploadOffsetAsync(string digest, CancellationToken cancellation) => inner.UploadOffsetAsync(digest, cancellation);

        public Task<bool> UploadAsync(string digest, long offset, ReadOnlyMemory<byte> part, bool last, CancellationToken cancellation) =>
            inner.UploadAsync(digest, offset, part, last, cancellation);

        public Task<byte[]?> DownloadAsync(string digest, CancellationToken cancellation) => inner.DownloadAsync(digest, cancellation);
    }

    [Test]
    public async Task SYN_02_what_is_written_while_it_runs_is_never_overwritten()
    {
        var backends = new List<(string, ISyncTransport)>();
        using var window = new Window(connections: new() { Backends = backends });
        var who = new Principal(Guid.NewGuid());
        var hub = new ProjectHub(window.Workspace.ProjectId, who);
        var slow = new Slow(new Wire(hub, who));
        backends.Add(("https://sync.invalid", slow));
        await window.Workspace.EnableModuleAsync(SyncModule.Id);
        window.Type("One.");
        var view = new SyncView(window.Desk);
        await view.PreviewAsync();
        await view.ConnectAsync();
        var document = window.Desk.Document!.Value;
        Elsewhere(hub, who, window.Workspace.ProjectId, document, "Theirs.");
        slow.Meanwhile = () => window.Type(" Typed meanwhile.");
        await view.SynchronizeAsync();
        await Assert.That(window.Workspace.Current(document)).Contains("Typed meanwhile.");
        await Assert.That(window.Desk.Message).Contains("Nothing is lost");
    }
}
