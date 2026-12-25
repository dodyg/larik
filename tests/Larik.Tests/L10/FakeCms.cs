using System.Text.Json;
using Larik.RemoteContent;

namespace Larik.Tests.L10;

/// <summary>A CMS in memory, which can lose answers, cut uploads, end access and change on its own.</summary>
internal sealed class FakeCms : IRemoteCms, IRemoteWorkflow, IRemotePreview
{
    public sealed record Item(string Representation, int Revision, bool Live);

    private readonly Dictionary<string, Item> items = [];
    private readonly Dictionary<Guid, string> operations = [];
    private readonly Dictionary<string, RemoteMedia> media = [];

    public HashSet<RemoteCommand> Permitted { get; } =
        [RemoteCommand.Browse, RemoteCommand.Read, RemoteCommand.SaveDraft, RemoteCommand.Publish];

    public string ConnectionId { get; init; } = "cms";

    public bool ConditionalWrites { get; set; } = true;

    public bool LoseAnswer { get; set; }

    public int UploadsBeforeCut { get; set; } = int.MaxValue;

    public bool Expired { get; set; }

    public bool Offline { get; set; }

    public int Writes { get; private set; }

    public int Uploads { get; private set; }

    public List<Larik.RemoteContent.LivePrompt> Live { get; } = [];

    public Capabilities Capabilities => new(1, Enum.GetValues<RemoteCommand>().ToHashSet(), Permitted);

    private void Access()
    {
        if (Expired)
        {
            throw new UnauthorizedAccessException();
        }

        if (Offline)
        {
            throw new IOException("offline");
        }
    }

    public string Put(string body, bool live = false, string extra = "")
    {
        var id = $"item-{items.Count + 1}";
        items[id] = new($$"""{"title":"T","body":{{JsonSerializer.Serialize(body)}}{{extra}}}""", 1, live);
        return id;
    }

    public void Edit(string id, string body)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(items[id].Representation)!;
        node["body"] = body;
        items[id] = items[id] with { Representation = node.ToJsonString(), Revision = items[id].Revision + 1 };
    }

    public void Delete(string id) => items.Remove(id);

    public string Stored(string id) => items[id].Representation;

    public int Count => items.Count;

    public RemoteItem Read(string remoteId, string locale)
    {
        Access();
        var item = items[remoteId];
        return new(remoteId, locale, $"r{item.Revision}", item.Live, item.Representation);
    }

    public IReadOnlyList<RemoteSummary> Browse(string query) =>
        [.. items.Where(i => i.Value.Representation.Contains(query, StringComparison.Ordinal)).Select(i => new RemoteSummary(i.Key, "en", "T", i.Value.Live))];

    public bool Exists(string remoteId, string locale) => items.ContainsKey(remoteId);

    private T Answer<T>(T value)
    {
        if (LoseAnswer)
        {
            LoseAnswer = false;
            throw new IOException("lost");
        }

        return value;
    }

    public string SaveDraft(Guid operationId, string remoteId, string locale, string representation)
    {
        Access();
        Writes++;
        items[remoteId] = items[remoteId] with { Representation = representation, Revision = items[remoteId].Revision + 1 };
        operations[operationId] = remoteId;
        return Answer($"r{items[remoteId].Revision}");
    }

    public string? SaveDraftIf(Guid operationId, string remoteId, string locale, string representation, string revision) =>
        $"r{items[remoteId].Revision}" == revision ? SaveDraft(operationId, remoteId, locale, representation) : null;

    public RemoteItem CreateDraft(Guid operationId, string locale, string representation)
    {
        Access();
        if (!operations.TryGetValue(operationId, out var id))
        {
            Writes++;
            id = $"item-{items.Count + 1}";
            items[id] = new(representation, 1, false);
            operations[operationId] = id;
        }

        return Answer(Read(id, locale));
    }

    public RemoteItem? Find(Guid operationId) => operations.TryGetValue(operationId, out var id) ? Read(id, "en") : null;

    public IReadOnlyList<RemoteMedia> Media(string query) => [.. media.Values.Where(m => m.Alt.Contains(query, StringComparison.Ordinal))];

    public RemoteMedia Upload(Guid operationId, string digest, byte[] bytes, string alt, string caption)
    {
        Access();
        if (UploadsBeforeCut-- <= 0)
        {
            throw new IOException("cut");
        }

        Uploads++;
        return media[$"m{Uploads}"] = new($"m{Uploads}", $"https://cms.invalid/media/{Uploads}", digest, alt, caption);
    }

    public RemoteMedia Describe(string mediaId, string alt, string caption) =>
        media[mediaId] = media[mediaId] with { Alt = alt, Caption = caption };

    public void Apply(Guid operationId, Larik.RemoteContent.LivePrompt request)
    {
        Access();
        Live.Add(request);
        operations[operationId] = request.RemoteId;
        Answer(true);
    }

    public bool Applied(Guid operationId) => operations.ContainsKey(operationId);

    public string Preview(string representation) => "preview:" + representation.Length;
}

internal sealed class MemoryStore : IRemoteStore
{
    private string? state;

    public string? Read() => state;

    public void Write(string next) => state = next;
}
