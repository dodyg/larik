using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Larik.Markdown;

namespace Larik.RemoteContent;

public sealed record RemoteSummary(string RemoteId, string Locale, string Title, bool IsLive);

public sealed record RemoteMedia(string MediaId, string Url, string Digest, string Alt, string Caption);

/// <summary>A CMS that takes drafts and images. Methods throw <see cref="IOException"/> when no answer
/// comes and <see cref="UnauthorizedAccessException"/> when access has ended.</summary>
public interface IRemoteCms : IRemoteSite
{
    IReadOnlyList<RemoteSummary> Browse(string query);

    bool Exists(string remoteId, string locale);

    /// <summary>Whether an update can be made conditional on the revision it was based on.</summary>
    bool ConditionalWrites { get; }

    /// <summary>Creates a new draft. The same operation ID creates one.</summary>
    RemoteItem CreateDraft(Guid operationId, string locale, string representation);

    /// <summary>Saves only if the item is still at the revision. Null when it is not.</summary>
    string? SaveDraftIf(Guid operationId, string remoteId, string locale, string representation, string revision);

    /// <summary>What an operation did, or null when it never arrived.</summary>
    RemoteItem? Find(Guid operationId);

    IReadOnlyList<RemoteMedia> Media(string query);

    RemoteMedia Upload(Guid operationId, string digest, byte[] bytes, string alt, string caption);

    RemoteMedia Describe(string mediaId, string alt, string caption);
}

public enum RemoteState
{
    Queued,
    /// <summary>Not all of it arrived. It is tried again.</summary>
    Pending,
    /// <summary>Sent, with no answer. The site is asked before anything is sent again.</summary>
    Uncertain,
    Confirmed,
    /// <summary>It cannot go as it is. The reason says why.</summary>
    Blocked,
    Cancelled,
}

/// <summary>One explicit request to save a draft, with the text frozen as it was asked.</summary>
/// <param name="RemoteId">Empty for a new draft.</param>
/// <param name="Markdown">The publication text: private lines are already gone.</param>
public sealed record DraftAction(
    Guid Id, string ConnectionId, string RemoteId, string Locale, string Title, string Markdown, Guid? Featured,
    string BaseRevision, RemoteState State, string Reason = "", bool RaceAccepted = false);

public sealed record MediaReceipt(string ConnectionId, string Digest, string MediaId, string Url);

public sealed record RemoteOutbox(IReadOnlyList<DraftAction> Actions, IReadOnlyList<MediaReceipt> Media);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RemoteOutbox))]
internal sealed partial class OutboxJson : JsonSerializerContext;

/// <summary>Kept on this device, apart from the project, its backups and synchronization.</summary>
public interface IRemoteStore
{
    string? Read();

    void Write(string state);
}

/// <summary>An image of the project as it would be sent.</summary>
public sealed record OutboundImage(string Digest, byte[] Bytes, string Alt, string Caption);

/// <summary>
/// Explicit draft saves that can wait for a connection. Saving, replaying and restoring a project queue
/// nothing here, and a draft save never changes what is published.
/// </summary>
public sealed class DraftQueue
{
    private readonly IRemoteCms site;
    private readonly IRemoteStore store;
    private readonly Func<Guid, OutboundImage?> image;
    private readonly RemoteBoundary boundary = new();
    private RemoteOutbox state;

    public DraftQueue(IRemoteCms site, IRemoteStore store, Func<Guid, OutboundImage?> image)
    {
        this.site = site;
        this.store = store;
        this.image = image;
        state = store.Read() is { } saved
            ? JsonSerializer.Deserialize(saved, OutboxJson.Default.RemoteOutbox)!
            : new([], []);
    }

    public IReadOnlyList<DraftAction> Actions => state.Actions;

    public DraftAction this[Guid id] => state.Actions.Single(a => a.Id == id);

    /// <summary>Freezes the text. A new draft names no remote item.</summary>
    public (Guid? Id, string? Problem) Queue(
        string source, string title, string locale, string remoteId = "", string baseRevision = "", Guid? featured = null)
    {
        Larik.Contracts.Origin.Demand("send to a site");
        if (!boundary.Available(site).Contains(RemoteCommand.SaveDraft))
        {
            return (null, "This connection cannot save drafts.");
        }

        var analysis = LarikMarkdown.Analyze(source);
        if (analysis.Blocked)
        {
            return (null, "Private parts of the text are not certain, so nothing was queued.");
        }

        try
        {
            if (remoteId.Length > 0 && site.Exists(remoteId, locale) && site.Read(remoteId, locale).IsLive)
            {
                return (null, LiveExplanation);
            }
        }
        catch (IOException)
        {
            // Offline it is queued all the same, and this is checked again before anything is sent.
        }

        var id = Guid.NewGuid();
        Save(state with
        {
            Actions = [.. state.Actions, new(id, site.ConnectionId, remoteId, locale, title, analysis.PublicSource, featured, baseRevision, RemoteState.Queued)],
        });
        return (id, null);
    }

    private const string LiveExplanation =
        "Saving would change the published page at once, so saving a draft is off for this item.";

    public void Cancel(Guid id)
    {
        if (this[id].State is RemoteState.Queued or RemoteState.Pending or RemoteState.Blocked)
        {
            Set(this[id] with { State = RemoteState.Cancelled });
        }
    }

    /// <summary>Lets a send that cannot be conditional overwrite what may have changed just now.</summary>
    public void AcceptRace(Guid id) => Set(this[id] with { State = RemoteState.Queued, Reason = "", RaceAccepted = true });

    public void Run()
    {
        foreach (var action in state.Actions.Where(a => a.ConnectionId == site.ConnectionId
                     && a.State is RemoteState.Queued or RemoteState.Pending or RemoteState.Uncertain).ToList())
        {
            Send(action);
        }
    }

    private void Send(DraftAction action)
    {
        var sending = false;
        try
        {
            if (action.State == RemoteState.Uncertain && site.Find(action.Id) is { } done)
            {
                Confirm(action, done.RemoteId, done.Revision);
                return;
            }

            if (!boundary.Available(site).Contains(RemoteCommand.SaveDraft))
            {
                Block(action, "Permission to save drafts has ended.");
                return;
            }

            RemoteItem? remote = null;
            if (action.RemoteId.Length > 0)
            {
                if (!site.Exists(action.RemoteId, action.Locale))
                {
                    Block(action, "The item was deleted on the site. The local draft is unchanged.");
                    return;
                }

                remote = site.Read(action.RemoteId, action.Locale);
                if (remote.IsLive)
                {
                    Block(action, LiveExplanation);
                    return;
                }

                if (remote.Revision != action.BaseRevision)
                {
                    Block(action, "The item changed on the site. Compare before saving.");
                    return;
                }

                if (!site.ConditionalWrites && !action.RaceAccepted)
                {
                    Block(action, "This site cannot check for changes while saving. Confirm to overwrite.");
                    return;
                }
            }

            if (Outbound(action, remote) is not { } representation)
            {
                return;
            }

            sending = true;
            if (remote is null)
            {
                var created = site.CreateDraft(action.Id, action.Locale, representation);
                Confirm(action, created.RemoteId, created.Revision);
            }
            else if (site.ConditionalWrites)
            {
                if (site.SaveDraftIf(action.Id, action.RemoteId, action.Locale, representation, action.BaseRevision) is { } revision)
                {
                    Confirm(action, action.RemoteId, revision);
                }
                else
                {
                    Block(action, "The item changed on the site. Compare before saving.");
                }
            }
            else
            {
                Confirm(action, action.RemoteId, site.SaveDraft(action.Id, action.RemoteId, action.Locale, representation));
            }
        }
        catch (IOException)
        {
            Set(this[action.Id] with
            {
                State = sending ? RemoteState.Uncertain : action.State == RemoteState.Uncertain ? RemoteState.Uncertain : RemoteState.Pending,
                Reason = "No answer from the site.",
            });
        }
        catch (UnauthorizedAccessException)
        {
            Block(action, "Access to the site has ended. The local draft is unchanged.");
        }
    }

    /// <summary>
    /// Uploads what is missing, once for each image, then builds the payload with links to the site. The
    /// local text is not changed.
    /// </summary>
    private string? Outbound(DraftAction action, RemoteItem? remote)
    {
        var placements = Placements.Find(action.Markdown).Where(p => p.AssetId is not null).ToList();
        var wanted = placements.Select(p => p.AssetId!.Value)
            .Concat(action.Featured is { } featured ? [featured] : []).Distinct().ToList();
        var urls = new Dictionary<Guid, MediaReceipt>();
        foreach (var asset in wanted)
        {
            if (image(asset) is not { } found)
            {
                Block(action, "An image of the draft is missing.");
                return null;
            }

            var receipt = state.Media.FirstOrDefault(m => m.ConnectionId == site.ConnectionId && m.Digest == found.Digest);
            if (receipt is null)
            {
                var operation = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(action.Id + found.Digest)).AsSpan(0, 16));
                var media = site.Upload(operation, found.Digest, found.Bytes, found.Alt, found.Caption);
                receipt = new(site.ConnectionId, found.Digest, media.MediaId, media.Url);
                Save(state with { Media = [.. state.Media, receipt] });
            }

            urls[asset] = receipt;
        }

        var body = action.Markdown;
        foreach (var placement in placements.OrderByDescending(p => p.Start))
        {
            var at = body.IndexOf(placement.Url, placement.Start, StringComparison.Ordinal);
            body = body[..at] + urls[placement.AssetId!.Value].Url + body[(at + placement.Url.Length)..];
        }

        var item = remote is null ? new JsonObject() : JsonNode.Parse(remote.Representation)!.AsObject();
        item["title"] = action.Title;
        item["body"] = body;
        if (action.Featured is { } main)
        {
            item["featuredImage"] = urls[main].MediaId;
        }

        return item.ToJsonString();
    }

    private void Confirm(DraftAction action, string remoteId, string revision) =>
        Set(action with { State = RemoteState.Confirmed, RemoteId = remoteId, BaseRevision = revision, Reason = "" });

    private void Block(DraftAction action, string reason) => Set(action with { State = RemoteState.Blocked, Reason = reason });

    private void Set(DraftAction action) =>
        Save(state with { Actions = [.. state.Actions.Select(a => a.Id == action.Id ? action : a)] });

    private void Save(RemoteOutbox next)
    {
        state = next;
        store.Write(JsonSerializer.Serialize(next, OutboxJson.Default.RemoteOutbox));
    }
}
