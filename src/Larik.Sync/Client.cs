using System.Text.Json;
using System.Text.Json.Serialization;
using Larik.Protocol;

namespace Larik.Sync;

/// <summary>The connection to one server project. Every method may throw <see cref="IOException"/> or
/// <see cref="UnauthorizedAccessException"/>.</summary>
public interface ISyncTransport
{
    Task<PushResponse> PushAsync(PushRequest request, CancellationToken cancellation);

    Task<PullResponse> PullAsync(PullRequest request, CancellationToken cancellation);

    Task<long> UploadOffsetAsync(string digest, CancellationToken cancellation);

    Task<bool> UploadAsync(string digest, long offset, ReadOnlyMemory<byte> part, bool last, CancellationToken cancellation);

    Task<byte[]?> DownloadAsync(string digest, CancellationToken cancellation);
}

/// <summary>An item of the local project. Siblings are listed in their order.</summary>
public sealed record LocalItem(
    Guid Id, Guid ParentId, string Kind, string Title, string Markdown, string? Digest = null, string? Extra = null);

/// <summary>The local project, which is saved on its own and works without any of this.</summary>
public interface ILocalReplica
{
    IReadOnlyList<LocalItem> Read();

    /// <summary>Makes the project hold exactly these items, durably.</summary>
    void Apply(IReadOnlyList<LocalItem> items);

    byte[]? Asset(string digest);

    void StoreAsset(string digest, byte[] bytes);
}

/// <summary>Where the connection state is kept.</summary>
public interface IClientStorage
{
    /// <summary>False where a browser may throw the data away, which the writer is told before editing.</summary>
    bool Durable { get; }

    string? Read();

    void Write(string state);
}

public enum SyncStatus
{
    /// <summary>Not connected. Saving is only local.</summary>
    Off,
    Offline,
    Pending,
    Syncing,
    Synchronized,
    Conflict,
    Denied,
}

/// <summary>Both versions of an item that could not be combined, until the writer chooses.</summary>
public sealed record SyncConflict(Guid ItemId, SyncItem? Mine, SyncItem Theirs, string Reason);

public sealed record SyncState(
    Guid ProjectId, long Cursor, IReadOnlyList<SyncItem> Baseline, IReadOnlyList<SyncOperation> Outbox,
    IReadOnlyList<SyncConflict> Conflicts, bool Connected);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SyncState))]
internal sealed partial class SyncJson : JsonSerializerContext;

/// <summary>What enrolling would send, shown before the writer agrees.</summary>
public sealed record Disclosure(int Documents, int ResearchAndNotes, int Assets, long AssetBytes, string Destination)
{
    public string Text =>
        $"Connecting sends {Documents} documents, including {ResearchAndNotes} research notes, and {Assets} images "
        + $"({AssetBytes} bytes) to {Destination}. Titles, order and later changes are sent too. Earlier history, "
        + "review comments and device settings stay here.";
}

/// <summary>
/// Keeps one local project and one server project together, on request. What was sent is remembered
/// before it is sent, so a lost answer is asked again under the same identity, and nothing that
/// conflicts is overwritten.
/// </summary>
public sealed class SyncClient
{
    private const int Part = 64 * 1024;

    private readonly ILocalReplica replica;
    private readonly IClientStorage storage;
    private readonly Func<Guid> newId;
    private ISyncTransport? transport;
    private SyncState state;

    public SyncClient(Guid projectId, ILocalReplica replica, IClientStorage storage, Func<Guid> newId)
    {
        this.replica = replica;
        this.storage = storage;
        this.newId = newId;
        state = storage.Read() is { } saved
            ? JsonSerializer.Deserialize(saved, SyncJson.Default.SyncState)!
            : new(projectId, 0, [], [], [], false);
        Status = SyncStatus.Off;
    }

    public SyncStatus Status { get; private set; }

    public IReadOnlyList<SyncConflict> Conflicts => state.Conflicts;

    /// <summary>Whether it was connected when it was last used. Each start needs the connection given again.</summary>
    public bool WasConnected => state.Connected;

    /// <summary>Said before editing where local saves are not durable.</summary>
    public string? Warning => storage.Durable ? null : "This browser may discard local work. Saving here is not permanent.";

    /// <summary>What a disconnected project still has on the server.</summary>
    public string Remote => state.Cursor > 0
        ? "What was uploaded stays on the server until it is deleted there."
        : "Nothing has been uploaded.";

    public Disclosure Preview(string destination)
    {
        var items = replica.Read();
        var assets = items.Where(i => i.Digest is not null).Select(i => i.Digest!).Distinct().ToList();
        var documents = items.Where(i => i.Kind == SyncKinds.Document).ToList();
        var notes = documents.Count(d => d.Extra?.Contains("\"research\":true", StringComparison.Ordinal) == true);
        return new(documents.Count, notes, assets.Count, assets.Sum(d => (long)(replica.Asset(d)?.Length ?? 0)), destination);
    }

    /// <summary>Only the writer connects, after seeing <see cref="Preview"/>. A restored copy is not connected.</summary>
    public void Connect(ISyncTransport connection)
    {
        Larik.Contracts.Origin.Demand("connect a project");
        transport = connection;
        Save(state with { Connected = true });
        Status = SyncStatus.Pending;
    }

    /// <summary>Forgets the connection and its credential. Drafts, the cursor and server data stay.</summary>
    public void Disconnect()
    {
        transport = null;
        Save(state with { Connected = false });
        Status = SyncStatus.Off;
    }

    /// <summary>Called after a local save, so that the status never claims more than was sent.</summary>
    public void Saved()
    {
        if (Status == SyncStatus.Synchronized)
        {
            Status = SyncStatus.Pending;
        }
    }

    public async Task<SyncStatus> SyncAsync(CancellationToken cancellation = default)
    {
        Larik.Contracts.Origin.Demand("synchronize");
        if (transport is null)
        {
            return Status = SyncStatus.Off;
        }

        Status = SyncStatus.Syncing;
        try
        {
            var denied = !await FlushAsync(cancellation).ConfigureAwait(false);
            await PullAsync(cancellation).ConfigureAwait(false);
            if (!denied)
            {
                Queue();
                denied = !await FlushAsync(cancellation).ConfigureAwait(false);
                await PullAsync(cancellation).ConfigureAwait(false);
            }

            return Status = denied ? SyncStatus.Denied
                : state.Conflicts.Count > 0 ? SyncStatus.Conflict
                : state.Outbox.Count > 0 || Changed() ? SyncStatus.Pending
                : SyncStatus.Synchronized;
        }
        catch (IOException)
        {
            return Status = SyncStatus.Offline;
        }
        catch (UnauthorizedAccessException)
        {
            // Not tried again until access changes; the draft stays in the project.
            return Status = SyncStatus.Denied;
        }
    }

    /// <summary>
    /// Settles a conflict with the text the writer chose or wrote, which is sent as a new change. Null
    /// means that the item is gone.
    /// </summary>
    public void Resolve(Guid itemId, LocalItem? chosen)
    {
        var conflict = state.Conflicts.Single(c => c.ItemId == itemId);
        var items = replica.Read().ToList();
        var here = items.FindIndex(i => i.Id == itemId);
        if (chosen is not null && here >= 0 && items[here].ParentId == chosen.ParentId)
        {
            // It stays where it is among its siblings.
            items[here] = chosen;
        }
        else
        {
            items.RemoveAll(i => i.Id == itemId);
            if (chosen is not null)
            {
                items.Insert(items.FindLastIndex(i => i.ParentId == chosen.ParentId) + 1, chosen);
            }
        }

        replica.Apply(items);
        Save(state with
        {
            Baseline = With(state.Baseline, conflict.Theirs),
            Conflicts = [.. state.Conflicts.Where(c => c.ItemId != itemId)],
        });
        Status = SyncStatus.Pending;
    }

    private bool Changed() => Differences().Count > 0;

    private static IReadOnlyList<SyncItem> With(IReadOnlyList<SyncItem> items, SyncItem item) =>
        [.. items.Where(i => i.Id != item.Id), item];

    private void Save(SyncState next)
    {
        state = next;
        storage.Write(JsonSerializer.Serialize(next, SyncJson.Default.SyncState));
    }

    /// <summary>The local project against what both sides last agreed on.</summary>
    private List<(SyncItem? Base, SyncItem Next)> Differences()
    {
        var baseline = state.Baseline.ToDictionary(i => i.Id);
        var local = replica.Read();
        var result = new List<(SyncItem?, SyncItem)>();
        foreach (var siblings in local.GroupBy(i => i.ParentId))
        {
            foreach (var (item, order) in siblings.Zip(Orders([.. siblings], baseline)))
            {
                var next = new SyncItem(item.Id, item.ParentId, order, item.Kind, item.Title, item.Markdown, false,
                    item.Digest, item.Extra);
                var known = baseline.GetValueOrDefault(item.Id);
                if (known != next)
                {
                    result.Add((known, next));
                }
            }
        }

        var present = local.Select(i => i.Id).ToHashSet();
        result.AddRange(state.Baseline.Where(i => !i.Deleted && !present.Contains(i.Id))
            .Select(i => ((SyncItem?)i, i with { Deleted = true })));
        return result;
    }

    /// <summary>Keeps the order values that still fit and gives the others a value between them.</summary>
    private static decimal[] Orders(IReadOnlyList<LocalItem> siblings, Dictionary<Guid, SyncItem> baseline)
    {
        var known = siblings.Select(s =>
            baseline.TryGetValue(s.Id, out var item) && item.ParentId == s.ParentId && !item.Deleted
                ? (decimal?)item.Order
                : null).ToArray();
        // The longest run that rises, so that a move changes as few values as it can.
        var length = new int[known.Length];
        var before = new int[known.Length];
        var best = -1;
        for (var i = 0; i < known.Length; i++)
        {
            before[i] = -1;
            if (known[i] is null)
            {
                continue;
            }

            length[i] = 1;
            for (var j = 0; j < i; j++)
            {
                if (known[j] is { } earlier && (earlier < known[i] || (earlier == known[i] && siblings[j].Id.CompareTo(siblings[i].Id) < 0))
                    && length[j] + 1 > length[i])
                {
                    length[i] = length[j] + 1;
                    before[i] = j;
                }
            }

            if (best < 0 || length[i] > length[best])
            {
                best = i;
            }
        }

        var keep = new bool[known.Length];
        for (var i = best; i >= 0; i = before[i])
        {
            keep[i] = true;
        }

        var result = new decimal[known.Length];
        var last = 0m;
        for (var i = 0; i < known.Length; i++)
        {
            if (keep[i])
            {
                last = result[i] = known[i]!.Value;
                continue;
            }

            var next = i + 1;
            while (next < known.Length && !keep[next])
            {
                next++;
            }

            last = result[i] = next < known.Length ? last + ((known[next]!.Value - last) / (next - i + 1)) : last + 1024;
        }

        return result;
    }

    private void Queue()
    {
        var waiting = state.Conflicts.Select(c => c.ItemId).Concat(state.Outbox.Select(o => o.Next.Id)).ToHashSet();
        var changes = Differences().Where(d => !waiting.Contains(d.Next.Id)).ToList();
        // Parents before children, and removals from the leaves up.
        var added = changes.Where(c => !c.Next.Deleted).ToList();
        var depth = added.ToDictionary(c => c.Next.Id, c => c.Next);
        int Depth(SyncItem item) => depth.TryGetValue(item.ParentId, out var parent) ? 1 + Depth(parent) : 0;
        var ordered = added.OrderBy(c => Depth(c.Next))
            .Concat(changes.Where(c => c.Next.Deleted).OrderBy(c => c.Next.Kind == SyncKinds.Folder));
        var operations = ordered.Select(c => new SyncOperation(newId(), c.Base, c.Next)).ToList();
        if (operations.Count > 0)
        {
            Save(state with { Outbox = [.. state.Outbox, .. operations] });
        }
    }

    /// <summary>Sends what is queued. False when access was refused.</summary>
    private async Task<bool> FlushAsync(CancellationToken cancellation)
    {
        if (state.Outbox.Count == 0)
        {
            return true;
        }

        foreach (var digest in state.Outbox.Select(o => o.Next).Where(i => i.Digest is not null && !i.Deleted)
                     .Select(i => i.Digest!).Distinct())
        {
            await UploadAsync(digest, cancellation).ConfigureAwait(false);
        }

        var response = await transport!.PushAsync(
            new(ProtocolVersion.Current, state.ProjectId, state.Outbox), cancellation).ConfigureAwait(false);
        var baseline = state.Baseline;
        var conflicts = state.Conflicts.ToList();
        var done = new HashSet<Guid>();
        var denied = false;
        var merged = new List<(SyncItem Sent, SyncItem Result)>();
        foreach (var receipt in response.Receipts)
        {
            var sent = state.Outbox.First(o => o.OperationId == receipt.OperationId).Next;
            switch (receipt.Outcome)
            {
                case PushOutcome.Accepted or PushOutcome.Merged:
                    baseline = With(baseline, receipt.Item!);
                    if (receipt.Item != sent)
                    {
                        merged.Add((sent, receipt.Item!));
                    }

                    done.Add(receipt.OperationId);
                    break;
                case PushOutcome.Conflict when receipt.Item is { } theirs:
                    conflicts.RemoveAll(c => c.ItemId == sent.Id);
                    conflicts.Add(new(sent.Id, sent, theirs, receipt.Reason ?? ""));
                    done.Add(receipt.OperationId);
                    break;
                case PushOutcome.Denied:
                    denied = true;
                    done.Add(receipt.OperationId);
                    break;
                case PushOutcome.PendingAsset:
                    break;
                default:
                    done.Add(receipt.OperationId);
                    break;
            }
        }

        if (merged.Count > 0)
        {
            Adopt([.. merged.Select(m => ((SyncItem?)m.Sent, m.Result))]);
        }

        Save(state with
        {
            Baseline = baseline,
            Conflicts = conflicts,
            Outbox = [.. state.Outbox.Where(o => !done.Contains(o.OperationId))],
        });
        return !denied;
    }

    private async Task UploadAsync(string digest, CancellationToken cancellation)
    {
        var offset = await transport!.UploadOffsetAsync(digest, cancellation).ConfigureAwait(false);
        if (offset < 0 || replica.Asset(digest) is not { } bytes)
        {
            return;
        }

        do
        {
            var length = (int)Math.Min(Part, bytes.Length - offset);
            var last = offset + length == bytes.Length;
            if (!await transport.UploadAsync(digest, offset, bytes.AsMemory((int)offset, length), last, cancellation).ConfigureAwait(false))
            {
                return;
            }

            offset += length;
        }
        while (offset < bytes.Length);
    }

    /// <summary>
    /// Takes the changes from the server. The project is written before the cursor moves, and writing
    /// it again is harmless, so a stop between the two loses and repeats nothing.
    /// </summary>
    private async Task PullAsync(CancellationToken cancellation)
    {
        PullResponse page;
        do
        {
            page = await transport!.PullAsync(new(ProtocolVersion.Current, state.ProjectId, state.Cursor, 200), cancellation)
                .ConfigureAwait(false);
            if (page.Entries.Count == 0)
            {
                return;
            }

            var baseline = state.Baseline.ToDictionary(i => i.Id);
            var incoming = new Dictionary<Guid, (SyncItem? Base, SyncItem Theirs)>();
            foreach (var entry in page.Entries)
            {
                var before = incoming.TryGetValue(entry.Item.Id, out var first) ? first.Base : baseline.GetValueOrDefault(entry.Item.Id);
                incoming[entry.Item.Id] = (before, entry.Item);
                baseline[entry.Item.Id] = entry.Item;
            }

            var fresh = incoming.Values.Where(c => c.Base != c.Theirs).ToList();
            foreach (var digest in fresh.Select(c => c.Theirs).Where(i => i.Digest is not null && !i.Deleted).Select(i => i.Digest!))
            {
                if (replica.Asset(digest) is null)
                {
                    var bytes = await transport.DownloadAsync(digest, cancellation).ConfigureAwait(false);
                    if (bytes is null || Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)) != digest)
                    {
                        throw new IOException("An image did not arrive whole.");
                    }

                    replica.StoreAsset(digest, bytes);
                }
            }

            var conflicts = state.Conflicts.ToList();
            conflicts.AddRange(Adopt(fresh));
            foreach (var entry in page.Entries)
            {
                for (var i = 0; i < conflicts.Count; i++)
                {
                    if (conflicts[i].ItemId == entry.Item.Id)
                    {
                        conflicts[i] = conflicts[i] with { Theirs = entry.Item };
                    }
                }
            }

            // A conflicting item keeps its old base, so that it still shows as changed here.
            var kept = state.Baseline.ToDictionary(i => i.Id);
            foreach (var conflict in conflicts.Where(c => kept.ContainsKey(c.ItemId)))
            {
                baseline[conflict.ItemId] = kept[conflict.ItemId];
            }

            Save(state with { Baseline = [.. baseline.Values], Conflicts = conflicts, Cursor = page.Entries[^1].Sequence });
        }
        while (page.More);
    }

    /// <summary>
    /// Puts server changes into the project, combining them with local ones. What cannot be combined
    /// keeps the local version and is returned as a conflict.
    /// </summary>
    private List<SyncConflict> Adopt(IReadOnlyList<(SyncItem? Base, SyncItem Theirs)> changes)
    {
        var orders = state.Baseline.ToDictionary(i => i.Id, i => i.Order);
        var local = replica.Read().ToList();
        var mine = Differences().ToDictionary(d => d.Next.Id, d => d.Next);
        var conflicts = new List<SyncConflict>();
        var result = local.ToDictionary(i => i.Id);
        var touched = false;
        foreach (var (basis, theirs) in changes)
        {
            var wanted = theirs;
            if (mine.TryGetValue(theirs.Id, out var draft) && draft != theirs)
            {
                var merged = basis is null ? new MergeResult(null, "Both added it.") : ThreeWay.Items(basis, draft, theirs);
                if (merged.Item is null)
                {
                    conflicts.Add(new(theirs.Id, draft, theirs, merged.Conflict!));
                    continue;
                }

                wanted = merged.Item;
            }

            orders[wanted.Id] = wanted.Order;
            touched = true;
            if (wanted.Deleted)
            {
                // A folder keeps what was added to it here.
                if (local.Any(i => i.ParentId == wanted.Id && mine.ContainsKey(i.Id)))
                {
                    conflicts.Add(new(wanted.Id, draft, theirs, "Something here is in the deleted folder."));
                }
                else
                {
                    result.Remove(wanted.Id);
                }
            }
            else
            {
                result[wanted.Id] = new(wanted.Id, wanted.ParentId, wanted.Kind, wanted.Title, wanted.Markdown, wanted.Digest, wanted.Extra);
            }
        }

        if (touched)
        {
            // Unsynchronized local items follow the sibling they were behind.
            var place = new Dictionary<Guid, decimal>();
            foreach (var siblings in local.GroupBy(i => i.ParentId))
            {
                var last = 0m;
                foreach (var item in siblings)
                {
                    last = place[item.Id] = orders.TryGetValue(item.Id, out var order) ? order : last + 0.000001m;
                }
            }

            decimal Place(LocalItem item) => orders.TryGetValue(item.Id, out var order) ? order : place.GetValueOrDefault(item.Id);
            replica.Apply([.. result.Values.OrderBy(Place).ThenBy(i => i.Id)]);
        }

        return conflicts;
    }
}
