using System.Text.Json.Serialization;

namespace Larik.Contracts;

public sealed record NodeSnapshot(Guid NodeId, Guid ParentId, int Position, string Kind, string Title,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NodeDetails? Details = null);

/// <summary>Canonical view of shared state: nodes in depth-first sibling order.</summary>
public sealed record ProjectSnapshot(
    int SchemaVersion,
    Guid ProjectId,
    Guid RootId,
    long Version,
    IReadOnlyList<NodeSnapshot> Nodes);

/// <summary>A structural action that undo or redo can name.</summary>
public sealed record ProjectAction(Guid ActionId, string Name, Guid NodeId);

/// <summary>
/// What an action left, or what undoing it left, beside what is there now, for when they differ.
/// <see cref="Reason"/> is None when the action can still be applied.
/// </summary>
public sealed record ActionComparison(
    Guid ActionId,
    string Name,
    Guid NodeId,
    string ExpectedTitle,
    string CurrentTitle,
    Guid ExpectedParentId,
    Guid CurrentParentId,
    Rejection Reason);

/// <summary>One message of a thread.</summary>
public sealed record ReviewComment(Guid CommentId, Guid AuthorId, DateTimeOffset At, string Body);

/// <summary>Who opened, resolved, reopened, assigned or reattached a thread, and when.</summary>
public sealed record ReviewChange(Guid ActorId, DateTimeOffset At, string What);

/// <summary>
/// A private thread. The range counts UTF-16 units and is half open; a length of zero means the whole
/// document. When detached, the excerpt shows what it was about. An empty owner is whoever opened it.
/// </summary>
public sealed record ReviewThread(
    Guid ThreadId,
    Guid DocumentId,
    int Start,
    int Length,
    bool Detached,
    Guid OriginalDocumentId,
    Guid OriginalRevisionId,
    string Excerpt,
    string Prefix,
    string Suffix,
    bool Resolved,
    Guid AssigneeId,
    IReadOnlyList<ReviewComment> Comments,
    IReadOnlyList<ReviewChange> Changes,
    // Written only when set, so that earlier checkpoints stay as they were.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ThreadPriority Priority = ThreadPriority.Normal,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] Guid OwnerId = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Guid>? Mentions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Links = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Guid>? Attachments = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Suggestion? Suggestion = null);

public enum ThreadPriority
{
    Normal = 0,
    Low = 1,
    High = 2,
}

public enum SuggestionState
{
    Pending = 0,
    Deferred = 1,
    Rejected = 2,
    Accepted = 3,
}

/// <summary>A proposed replacement of a thread's passage. The source changes only when it is accepted.</summary>
/// <param name="Replacement">What was proposed, or what was accepted after an edit.</param>
public sealed record Suggestion(
    Guid SuggestionId, Guid BaseRevisionId, string Original, string Replacement, SuggestionState State,
    Guid DecidedById = default);

/// <summary>What the writer records about a binder item beside its title and text.</summary>
/// <param name="Target">The word goal of the item; zero when there is none.</param>
/// <param name="Excluded">Left out of the manuscript, with everything under it.</param>
public sealed record NodeDetails(string Synopsis, string Status, int Target, bool Excluded)
{
    public static NodeDetails None { get; } = new("", "", 0, false);
}

/// <summary>A folder of the asset library. The zero parent is the library itself.</summary>
public sealed record AssetFolder(Guid FolderId, Guid ParentId, string Name);

/// <summary>One catalogued image. Digest, format, size and original name never change.</summary>
public sealed record AssetRecord(
    Guid AssetId,
    Guid FolderId,
    string FileName,
    string Title,
    string Description,
    IReadOnlyList<string> Tags,
    string Author,
    string Source,
    string License,
    string Digest,
    string Format,
    long Length,
    int Width,
    int Height);

/// <summary>The kept text of a document as it was, under a name. It never changes.</summary>
/// <param name="Data">What modules kept for the document then, or null for nothing.</param>
public sealed record NamedRevision(
    Guid SnapshotId,
    Guid NodeId,
    string Name,
    DateTimeOffset At,
    string Source,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ModuleData>? Data = null);

/// <summary>
/// A value that a module keeps in the project. The module, scope, owner and key name it together, and
/// what the JSON means is known to the module alone.
/// </summary>
/// <param name="Scope">"document" for data that belongs to the document <paramref name="OwnerId"/> and goes with it.</param>
public sealed record ModuleData(string ModuleId, string Scope, Guid OwnerId, string Key, int SchemaVersion, string Json);

/// <summary>What a read-only query can see of one manuscript document.</summary>
public sealed record QueryRow(Guid NodeId, string Title, string Status, int WordCount, int Target);

/// <summary>A query's table, or why it could not be run. Results are never part of a project.</summary>
/// <param name="Line">The line of the query an error is on, from one.</param>
public sealed record QueryTable(
    IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows, IReadOnlyList<Guid> Ids, bool Truncated,
    string? Error = null, int Line = 0);
