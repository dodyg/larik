using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FsCheck;
using FsCheck.Fluent;
using Larik.Contracts;
using Larik.Protocol;
using Larik.Server;
using Larik.Sync;
using Larik.Tests.O01;

namespace Larik.Tests.L03;

/// <summary>A connection in the same process, which can be cut before or after the server acts.</summary>
internal sealed class Wire(ProjectHub hub, Principal who) : ISyncTransport
{
    public bool Down { get; set; }

    public bool LoseNextAnswer { get; set; }

    public int Pushes { get; private set; }

    public int PartLimit { get; set; } = int.MaxValue;

    private T Send<T>(Func<T> call) => Down ? throw new IOException("offline") : call();

    // Through JSON, as over a network.
    public Task<PushResponse> PushAsync(PushRequest request, CancellationToken cancellation) => Task.FromResult(Send(() =>
    {
        Pushes++;
        var response = hub.Push(who, JsonSerializer.Deserialize(
            JsonSerializer.Serialize(request, ProtocolJson.Default.PushRequest), ProtocolJson.Default.PushRequest)!);
        if (LoseNextAnswer)
        {
            LoseNextAnswer = false;
            throw new IOException("lost");
        }

        return response;
    }));

    public Task<PullResponse> PullAsync(PullRequest request, CancellationToken cancellation) =>
        Task.FromResult(Send(() => hub.Pull(who, request)));

    public Task<long> UploadOffsetAsync(string digest, CancellationToken cancellation) =>
        Task.FromResult(Send(() => hub.UploadOffset(who, digest)));

    public Task<bool> UploadAsync(string digest, long offset, ReadOnlyMemory<byte> part, bool last, CancellationToken cancellation) =>
        Task.FromResult(Send(() => PartLimit-- <= 0 ? throw new IOException("cut") : hub.Upload(who, digest, offset, part.Span, last)));

    public Task<byte[]?> DownloadAsync(string digest, CancellationToken cancellation) =>
        Task.FromResult(Send(() => hub.Download(who, digest)));
}

internal sealed class MemoryReplica : ILocalReplica
{
    public List<LocalItem> Items = [];

    public Dictionary<string, byte[]> Assets = [];

    public IReadOnlyList<LocalItem> Read() => [.. Items];

    public void Apply(IReadOnlyList<LocalItem> items) => Items = [.. items];

    public byte[]? Asset(string digest) => Assets.GetValueOrDefault(digest);

    public void StoreAsset(string digest, byte[] bytes) => Assets[digest] = bytes;

    public string Text(Guid id) => Items.Single(i => i.Id == id).Markdown;

    public void Edit(Guid id, Func<LocalItem, LocalItem> change) =>
        Items = [.. Items.Select(i => i.Id == id ? change(i) : i)];

    public Guid Add(string title, string markdown = "", Guid parent = default, string kind = SyncKinds.Document)
    {
        var id = Guid.NewGuid();
        Items.Add(new(id, parent, kind, title, markdown));
        return id;
    }

    public string Describe() => string.Join('\n', Items.GroupBy(i => i.ParentId).OrderBy(g => g.Key)
        .SelectMany(g => g).Select(i => $"{i.ParentId}/{i.Id}:{i.Title}:{i.Markdown}:{i.Digest}:{i.Extra}"));
}

internal sealed class Storage(bool durable = true) : IClientStorage
{
    private string? state;

    public bool Durable => durable;

    public string? Read() => state;

    public void Write(string next) => state = next;
}

public sealed class SyncTests
{
    private static readonly Principal Writer = new(Guid.NewGuid());
    private static readonly Guid ProjectId = Guid.NewGuid();

    private sealed record Device(SyncClient Client, MemoryReplica Replica, Wire Wire, Storage Storage);

    private static Device Connect(ProjectHub hub, Principal? who = null, bool durable = true)
    {
        var replica = new MemoryReplica();
        var storage = new Storage(durable);
        var wire = new Wire(hub, who ?? Writer);
        var client = new SyncClient(ProjectId, replica, storage, Guid.NewGuid);
        client.Connect(wire);
        return new(client, replica, wire, storage);
    }

    private static (ProjectHub Hub, Device A, Device B) Pair()
    {
        var hub = new ProjectHub(ProjectId, Writer);
        return (hub, Connect(hub), Connect(hub));
    }

    private static async Task Settle(Device a, Device b)
    {
        await a.Client.SyncAsync();
        await b.Client.SyncAsync();
        await a.Client.SyncAsync();
    }

    [Test]
    public async Task SYN_01_nothing_is_sent_before_consent_and_a_disconnected_project_saves_locally()
    {
        var hub = new ProjectHub(ProjectId, Writer);
        var replica = new MemoryReplica();
        replica.Add("Scene", "Text.");
        var client = new SyncClient(ProjectId, replica, new Storage(), Guid.NewGuid);
        var disclosure = client.Preview("sync.example");

        await Assert.That(disclosure.Text).Contains("sync.example");
        await Assert.That((disclosure.Documents, client.Remote)).IsEqualTo((1, "Nothing has been uploaded."));
        await Assert.That(await client.SyncAsync()).IsEqualTo(SyncStatus.Off);
        await Assert.That(hub.Latest).IsEqualTo(0);

        var wire = new Wire(hub, Writer);
        client.Connect(wire);
        await Assert.That(await client.SyncAsync()).IsEqualTo(SyncStatus.Synchronized);
        client.Disconnect();
        replica.Add("Later");
        await Assert.That(await client.SyncAsync()).IsEqualTo(SyncStatus.Off);
        await Assert.That(hub.Latest).IsEqualTo(1);
        await Assert.That(client.Remote).Contains("stays on the server");
    }

    [Test]
    public async Task SYN_02_a_lost_answer_is_retried_as_one_change_and_status_says_where_it_stands()
    {
        var (hub, a, b) = Pair();
        var scene = a.Replica.Add("Scene", "One.");
        a.Wire.Down = true;
        await Assert.That(await a.Client.SyncAsync()).IsEqualTo(SyncStatus.Offline);
        a.Wire.Down = false;
        a.Wire.LoseNextAnswer = true;
        await Assert.That(await a.Client.SyncAsync()).IsEqualTo(SyncStatus.Offline);
        await Assert.That(hub.Latest).IsEqualTo(1);

        // A new client from the saved state asks again under the same identity.
        var reopened = new SyncClient(ProjectId, a.Replica, a.Storage, Guid.NewGuid);
        reopened.Connect(a.Wire);
        await Assert.That(await reopened.SyncAsync()).IsEqualTo(SyncStatus.Synchronized);
        await Assert.That(hub.Latest).IsEqualTo(1);
        reopened.Saved();
        await Assert.That(reopened.Status).IsEqualTo(SyncStatus.Pending);

        // With no notification of any kind, the next connection pulls what was missed.
        await b.Client.SyncAsync();
        await Assert.That(b.Replica.Text(scene)).IsEqualTo("One.");
    }

    [Test]
    public async Task SYN_03_exact_text_order_unknown_kinds_and_extension_data_survive_and_volatile_storage_warns()
    {
        var (hub, desktop, _) = Pair();
        var browser = Connect(hub, durable: false);
        await Assert.That(browser.Client.Warning).IsNotNull();
        await Assert.That(desktop.Client.Warning).IsNull();

        const string markdown = "\uFEFF# Title\r\n\r\nTwo  spaces and a tab\t.\r\nمرحبا 👩‍👩‍👧\r\n";
        var first = desktop.Replica.Add("First", markdown);
        var second = desktop.Replica.Add("Second");
        var map = desktop.Replica.Add("Map", "", kind: "mindmap");
        desktop.Replica.Edit(map, i => i with { Extra = """{"nodes":[1,2]}""" });
        await desktop.Client.SyncAsync();
        await browser.Client.SyncAsync();

        browser.Wire.Down = true;
        browser.Replica.Items.Reverse();
        await browser.Client.SyncAsync();
        browser.Wire.Down = false;
        // Reload, then reconnect.
        var reloaded = new SyncClient(ProjectId, browser.Replica, browser.Storage, Guid.NewGuid);
        reloaded.Connect(browser.Wire);
        await reloaded.SyncAsync();
        await desktop.Client.SyncAsync();

        await Assert.That(desktop.Replica.Items.Select(i => i.Id)).IsEquivalentTo(new[] { map, second, first }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(desktop.Replica.Text(first)).IsEqualTo(markdown);
        await Assert.That(desktop.Replica.Items.Single(i => i.Id == map).Extra).IsEqualTo("""{"nodes":[1,2]}""");
    }

    [Test]
    public async Task SYN_04_independent_changes_merge_and_conflicts_keep_both_until_resolved()
    {
        var (_, a, b) = Pair();
        var one = a.Replica.Add("One", "alpha\n\nbeta\n\ngamma\n");
        var two = a.Replica.Add("Two", "text");
        var three = a.Replica.Add("Three", "keep");
        await Settle(a, b);

        a.Replica.Edit(one, i => i with { Markdown = i.Markdown.Replace("alpha", "ALPHA") });
        b.Replica.Edit(one, i => i with { Markdown = i.Markdown.Replace("gamma", "GAMMA") });
        b.Replica.Edit(two, i => i with { Title = "Renamed" });
        await Settle(a, b);
        await Settle(a, b);
        await Assert.That(a.Replica.Text(one)).IsEqualTo("ALPHA\n\nbeta\n\nGAMMA\n");
        await Assert.That(a.Replica.Describe()).IsEqualTo(b.Replica.Describe());

        a.Replica.Edit(one, i => i with { Markdown = i.Markdown.Replace("beta", "from A") });
        b.Replica.Edit(one, i => i with { Markdown = i.Markdown.Replace("beta", "from B") });
        a.Replica.Edit(two, i => i with { Title = "A's title" });
        b.Replica.Edit(two, i => i with { Title = "B's title" });
        a.Replica.Items.RemoveAll(i => i.Id == three);
        b.Replica.Edit(three, i => i with { Markdown = "edited" });
        await a.Client.SyncAsync();
        await Assert.That(await b.Client.SyncAsync()).IsEqualTo(SyncStatus.Conflict);
        await Assert.That(await b.Client.SyncAsync()).IsEqualTo(SyncStatus.Conflict);

        await Assert.That(b.Client.Conflicts.Select(c => c.ItemId)).IsEquivalentTo(new[] { one, two, three });
        var text = b.Client.Conflicts.Single(c => c.ItemId == one);
        await Assert.That(text.Theirs.Markdown).Contains("from A");
        await Assert.That(b.Replica.Text(one)).Contains("from B");
        await Assert.That(b.Replica.Text(three)).IsEqualTo("edited");

        foreach (var conflict in b.Client.Conflicts.ToList())
        {
            var mine = b.Replica.Items.Single(i => i.Id == conflict.ItemId);
            b.Client.Resolve(conflict.ItemId, mine);
        }

        await Settle(b, a);
        await Settle(a, b);
        await Assert.That(a.Replica.Describe()).IsEqualTo(b.Replica.Describe());
        await Assert.That(a.Replica.Text(three)).IsEqualTo("edited");
    }

    [Test]
    public async Task SYN_04_clients_that_edit_different_items_converge()
    {
        var step = from device in Gen.Choose(0, 1)
                   from kind in Gen.Choose(0, 3)
                   from index in Gen.Choose(0, 5)
                   select (device, kind, index);
        var property = Prop.ForAll(
            Gen.ListOf(step).ToArbitrary(),
            steps =>
            {
                var (_, a, b) = Pair();
                Device[] devices = [a, b];
                foreach (var (device, kind, index) in steps.Take(20))
                {
                    var target = devices[device];
                    var items = target.Replica.Items;
                    if (kind == 0 || items.Count == 0)
                    {
                        target.Replica.Add("n" + index);
                    }
                    else if (kind == 1)
                    {
                        items.Insert(0, items[index % items.Count]);
                        items.RemoveAt(items.FindLastIndex(i => i.Id == items[0].Id));
                    }
                    else if (kind == 2)
                    {
                        target.Replica.Edit(items[index % items.Count].Id, i => i with { Title = i.Title + "!" });
                    }
                    else
                    {
                        items.RemoveAt(index % items.Count);
                    }

                    // Each change is synchronized before the next, so none of them can conflict.
                    Settle(target, devices[1 - device]).GetAwaiter().GetResult();
                }

                Settle(a, b).GetAwaiter().GetResult();
                return a.Replica.Describe() == b.Replica.Describe();
            });
        Check.One(Config.QuickThrowOnFailure.WithMaxTest(60), property);
        await Task.CompletedTask;
    }

    [Test]
    public async Task SYN_05_an_interrupted_image_resumes_and_a_corrupt_one_stays_pending()
    {
        var (hub, a, b) = Pair();
        var bytes = new byte[200_000];
        new Random(7).NextBytes(bytes);
        var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        a.Replica.Assets[digest] = bytes;
        var figure = a.Replica.Add("figure.png", "", kind: SyncKinds.Asset);
        a.Replica.Edit(figure, i => i with { Digest = digest });
        a.Replica.Add("Uses", "![one](larik:asset/x) ![two](larik:asset/x)");
        a.Wire.PartLimit = 2;
        await Assert.That(await a.Client.SyncAsync()).IsEqualTo(SyncStatus.Offline);
        await Assert.That(hub.UploadOffset(Writer, digest)).IsEqualTo(2 * 64 * 1024);

        a.Wire.PartLimit = int.MaxValue;
        a.Replica.Assets[digest] = [.. bytes.Select((value, i) => i == bytes.Length - 1 ? (byte)(value + 1) : value)];
        await Assert.That(await a.Client.SyncAsync()).IsEqualTo(SyncStatus.Pending);
        await Assert.That(hub.UploadOffset(Writer, digest)).IsEqualTo(0);

        a.Replica.Assets[digest] = bytes;
        await Assert.That(await a.Client.SyncAsync()).IsEqualTo(SyncStatus.Synchronized);
        await b.Client.SyncAsync();
        await Assert.That(b.Replica.Assets[digest].AsSpan().SequenceEqual(bytes)).IsTrue();
        await Assert.That(b.Replica.Items.Count).IsEqualTo(2);
    }

    [Test]
    public async Task SYN_06_revocation_refuses_offline_uploads_and_keeps_the_draft()
    {
        var hub = new ProjectHub(ProjectId, Writer);
        var guest = new Principal(Guid.NewGuid());
        hub.SetRole(Writer, guest.UserId, ProjectRole.Editor);
        var owner = Connect(hub);
        var editor = Connect(hub, guest);
        var scene = owner.Replica.Add("Scene", "Original.");
        await Settle(owner, editor);
        editor.Wire.Down = true;
        editor.Replica.Edit(scene, i => i with { Markdown = "Guest draft." });
        await editor.Client.SyncAsync();

        hub.SetRole(Writer, guest.UserId, ProjectRole.Reader);
        editor.Wire.Down = false;
        await Assert.That(await editor.Client.SyncAsync()).IsEqualTo(SyncStatus.Denied);
        await owner.Client.SyncAsync();

        await Assert.That(owner.Replica.Text(scene)).IsEqualTo("Original.");
        await Assert.That(editor.Replica.Text(scene)).IsEqualTo("Guest draft.");
        await Assert.That(hub.Pull(Writer, new(1, ProjectId, 0, 10)).Entries.Single().ActorId).IsEqualTo(Writer.UserId);
        await Assert.That(hub.SetRole(guest, guest.UserId, ProjectRole.Owner)).IsFalse();
    }

    [Test]
    public async Task A_desktop_project_is_shared_and_takes_changes_back_without_loss()
    {
        using var binder = new Binder();
        var part = binder.Add(binder.Manuscript, "Part", NodeKinds.Folder);
        var scene = binder.Add(part, "Scene");
        binder.Write(scene, "Exact\r\ntext.\r\n");
        var project = binder.Project.ProjectId;
        var hub = new ProjectHub(project, Writer);
        var desktop = new SyncClient(project, new ProjectReplica(
            binder.Session, binder.Actor, Guid.NewGuid(), TimeProvider.System, new(_ => null, (_, _) => { })),
            new Storage(), Guid.NewGuid);
        desktop.Connect(new Wire(hub, Writer));
        await Assert.That(await desktop.SyncAsync()).IsEqualTo(SyncStatus.Synchronized);

        var other = new MemoryReplica();
        var browser = new SyncClient(project, other, new Storage(), Guid.NewGuid);
        browser.Connect(new Wire(hub, Writer));
        await browser.SyncAsync();
        await Assert.That(other.Text(scene)).IsEqualTo("Exact\r\ntext.\r\n");

        other.Edit(scene, i => i with { Markdown = "Changed\r\nelsewhere.\r\n", Title = "Opening" });
        var added = other.Add("New", "Body", binder.Manuscript);
        await browser.SyncAsync();
        await Assert.That(await desktop.SyncAsync()).IsEqualTo(SyncStatus.Synchronized);

        await Assert.That(binder.Text(scene)).IsEqualTo("Changed\r\nelsewhere.\r\n");
        await Assert.That(binder.Text(added)).IsEqualTo("Body");
        await Assert.That(binder.Nodes.Single(n => n.NodeId == scene).Title).IsEqualTo("Opening");
    }
}

public sealed class ProtocolFixtureTests
{
    [Test]
    public async Task Desktop_serialization_and_merging_match_the_fixtures_that_WebAssembly_must_match()
    {
        var expected = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "L03", "fixtures", "protocol.json"));
        await Assert.That(Larik.Fixtures.ProtocolFixtures.Produce()).IsEqualTo(expected);
    }
}
