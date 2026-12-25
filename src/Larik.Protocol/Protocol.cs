using System.Text.Json.Serialization;

namespace Larik.Protocol;

public static class ProtocolVersion
{
    public const int Current = 1;
}

public static class SyncKinds
{
    public const string Folder = "folder";
    public const string Document = "document";
    public const string Asset = "asset";
}

/// <summary>
/// One shared item: a folder, a document, an image or something a newer client made. Kinds and
/// <see cref="Extra"/> that a client does not understand are carried unchanged.
/// </summary>
/// <param name="Order">The place among siblings. Equal places are ordered by identity.</param>
/// <param name="Digest">The bytes of an asset, which the server must hold before it accepts the item.</param>
/// <param name="Extra">Extension data as JSON text.</param>
public sealed record SyncItem(
    Guid Id, Guid ParentId, decimal Order, string Kind, string Title, string Markdown, bool Deleted = false,
    string? Digest = null, string? Extra = null);

/// <summary>One change: what the client saw and what it wants. A new item has no base.</summary>
public sealed record SyncOperation(Guid OperationId, SyncItem? Base, SyncItem Next);

public sealed record PushRequest(int SchemaVersion, Guid ProjectId, IReadOnlyList<SyncOperation> Operations);

public enum PushOutcome
{
    Accepted,
    Merged,
    Conflict,
    Denied,
    /// <summary>The bytes it names have not arrived whole. Nothing was recorded.</summary>
    PendingAsset,
    Invalid,
}

/// <param name="Item">What the server holds for the item after this operation.</param>
public sealed record Receipt(Guid OperationId, PushOutcome Outcome, long Sequence, SyncItem? Item, string? Reason = null);

public sealed record PushResponse(IReadOnlyList<Receipt> Receipts, long Latest);

public sealed record PullRequest(int SchemaVersion, Guid ProjectId, long After, int Limit);

public sealed record Entry(long Sequence, Guid OperationId, Guid ActorId, SyncItem Item);

public sealed record PullResponse(IReadOnlyList<Entry> Entries, long Latest, bool More);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(PushRequest))]
[JsonSerializable(typeof(PushResponse))]
[JsonSerializable(typeof(PullRequest))]
[JsonSerializable(typeof(PullResponse))]
[JsonSerializable(typeof(SyncItem))]
[JsonSerializable(typeof(Entry))]
public sealed partial class ProtocolJson : JsonSerializerContext;
