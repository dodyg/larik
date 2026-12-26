using System.Text.Json.Serialization;

namespace Larik.Contracts;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ProjectCreated), "projectCreated")]
[JsonDerivedType(typeof(NodeCreated), "nodeCreated")]
[JsonDerivedType(typeof(BodyReplaced), "bodyReplaced")]
[JsonDerivedType(typeof(BodyEdited), "bodyEdited")]
[JsonDerivedType(typeof(NodeRenamed), "nodeRenamed")]
[JsonDerivedType(typeof(NodeMoved), "nodeMoved")]
[JsonDerivedType(typeof(NodeTrashed), "nodeTrashed")]
[JsonDerivedType(typeof(NodeRestored), "nodeRestored")]
[JsonDerivedType(typeof(NodePurged), "nodePurged")]
[JsonDerivedType(typeof(DocumentSplit), "documentSplit")]
[JsonDerivedType(typeof(DocumentsMerged), "documentsMerged")]
[JsonDerivedType(typeof(DocumentsUnmerged), "documentsUnmerged")]
[JsonDerivedType(typeof(ThreadOpened), "threadOpened")]
[JsonDerivedType(typeof(ThreadReplied), "threadReplied")]
[JsonDerivedType(typeof(ThreadResolved), "threadResolved")]
[JsonDerivedType(typeof(ThreadAssigned), "threadAssigned")]
[JsonDerivedType(typeof(ThreadReattached), "threadReattached")]
[JsonDerivedType(typeof(ThreadTraitsSet), "threadTraitsSet")]
[JsonDerivedType(typeof(SuggestionMade), "suggestionMade")]
[JsonDerivedType(typeof(SuggestionDecided), "suggestionDecided")]
[JsonDerivedType(typeof(NodeDetailsChanged), "nodeDetailsChanged")]
[JsonDerivedType(typeof(AssetFolderAdded), "assetFolderAdded")]
[JsonDerivedType(typeof(AssetAdded), "assetAdded")]
[JsonDerivedType(typeof(AssetDescribed), "assetDescribed")]
[JsonDerivedType(typeof(AssetRemoved), "assetRemoved")]
[JsonDerivedType(typeof(RevisionNamed), "revisionNamed")]
[JsonDerivedType(typeof(TextReplacedKeeping), "textReplacedKeeping")]
[JsonDerivedType(typeof(ActionUndone), "actionUndone")]
[JsonDerivedType(typeof(ActionRedone), "actionRedone")]
[JsonDerivedType(typeof(SourceSaved), "sourceSaved")]
[JsonDerivedType(typeof(SourceRemoved), "sourceRemoved")]
[JsonDerivedType(typeof(SpellingSet), "spellingSet")]
[JsonDerivedType(typeof(ChangesApplied), "changesApplied")]
[JsonDerivedType(typeof(ModuleDataStored), "moduleDataStored")]
public abstract record ProjectEvent;

public sealed record ProjectCreated(string Name, Guid ManuscriptId, Guid ResearchId, Guid TrashId) : ProjectEvent;

public sealed record NodeCreated(Guid NodeId, Guid ParentId, int Position, string NodeKind, string Title) : ProjectEvent;

/// <summary>The whole Markdown source of a document. D05 adds range replacements.</summary>
/// <remarks>Version 1 events carry no revision.</remarks>
public sealed record BodyReplaced(Guid NodeId, string Source, Guid RevisionId = default) : ProjectEvent;

/// <summary>
/// Replaces <see cref="Removed"/> at <see cref="Start"/>, in UTF-16 units, with <see cref="Inserted"/>.
/// Keeping the removed text checks the base and lets the change be reversed.
/// </summary>
public sealed record TextReplacement(int Start, string Removed, string Inserted);

/// <summary>A body change against the revision in the batch's base IDs. <see cref="Sha256"/> is of the result.</summary>
public sealed record BodyEdited(Guid NodeId, Guid RevisionId, IReadOnlyList<TextReplacement> Replacements, string Sha256)
    : ProjectEvent;

// Structural events keep what was there before, so that they can be checked and reversed.
public sealed record NodeRenamed(Guid NodeId, string Title, string PreviousTitle) : ProjectEvent;

public sealed record NodeMoved(Guid NodeId, Guid FromParentId, int FromPosition, Guid ParentId, int Position)
    : ProjectEvent;

public sealed record NodeTrashed(
    Guid NodeId, Guid FromParentId, int FromPosition, Guid TrashId, int Position, DateTimeOffset DeletedAt) : ProjectEvent;

public sealed record NodeRestored(Guid NodeId, Guid TrashId, int FromPosition, Guid ParentId, int Position)
    : ProjectEvent;

/// <summary><see cref="Removed"/> is the whole subtree, the entry included.</summary>
public sealed record NodePurged(
    Guid NodeId, Guid TrashId, int FromPosition, IReadOnlyList<Guid> Removed, IReadOnlyList<Guid>? Threads = null)
    : ProjectEvent;

// Each is followed in its batch by the one structural event that compensates or repeats the action.
public sealed record ActionUndone(Guid ActionId) : ProjectEvent;

public sealed record ActionRedone(Guid ActionId) : ProjectEvent;

// Split and merge name the texts by digest and offset; the text itself is already in the log.
public sealed record DocumentSplit(
    Guid NodeId, Guid NewNodeId, Guid ParentId, int Position, string Title, int Offset, Guid RevisionId, Guid NewRevisionId,
    string Sha256, string NewSha256) : ProjectEvent;

public sealed record DocumentsMerged(
    Guid NodeId, Guid SecondId, Guid ParentId, int Position, Guid TrashId, int TrashPosition, int Offset, Guid RevisionId,
    string Sha256, DateTimeOffset DeletedAt) : ProjectEvent;

/// <summary>The reverse of a merge: the second document comes back from Trash.</summary>
public sealed record DocumentsUnmerged(
    Guid NodeId, Guid SecondId, Guid TrashId, int TrashPosition, Guid ParentId, int Position, int Offset, Guid RevisionId,
    string Sha256) : ProjectEvent;

// Review threads are private. Their events say what was quoted, so that replay can check it.
public sealed record ThreadOpened(
    Guid ThreadId, Guid CommentId, Guid DocumentId, int Start, int Length, Guid RevisionId, string Excerpt, string Prefix,
    string Suffix, string Body, Guid AssigneeId) : ProjectEvent;

public sealed record ThreadReplied(Guid ThreadId, Guid CommentId, string Body) : ProjectEvent;

public sealed record ThreadResolved(Guid ThreadId, bool Resolved) : ProjectEvent;

public sealed record ThreadAssigned(Guid ThreadId, Guid AssigneeId) : ProjectEvent;

public sealed record ThreadReattached(
    Guid ThreadId, Guid DocumentId, int Start, int Length, string Excerpt, string Prefix, string Suffix) : ProjectEvent;

/// <summary>Mentions name people; they give nobody access.</summary>
public sealed record ThreadTraitsSet(
    Guid ThreadId, ThreadPriority Priority, Guid OwnerId, IReadOnlyList<Guid> Mentions, IReadOnlyList<string> Links,
    IReadOnlyList<Guid> Attachments) : ProjectEvent;

public sealed record SuggestionMade(Guid ThreadId, Guid SuggestionId, string Replacement) : ProjectEvent;

public sealed record SuggestionDecided(Guid ThreadId, SuggestionState State, string Replacement) : ProjectEvent;

public sealed record NodeDetailsChanged(Guid NodeId, NodeDetails Details, NodeDetails Previous) : ProjectEvent;

public sealed record AssetFolderAdded(AssetFolder Folder) : ProjectEvent;

public sealed record AssetAdded(AssetRecord Asset) : ProjectEvent;

public sealed record AssetDescribed(AssetRecord Asset) : ProjectEvent;

public sealed record AssetRemoved(Guid AssetId) : ProjectEvent;

public sealed record RevisionNamed(NamedRevision Revision) : ProjectEvent;

/// <param name="Data">What modules keep for the document from now on, when a draft was brought back, or null for no change.</param>
public sealed record TextReplacedKeeping(
    Guid NodeId,
    Guid RevisionId,
    string Source,
    NamedRevision Kept,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ModuleData>? Data = null) : ProjectEvent;

/// <summary>One accepted batch. <see cref="Sequence"/> is the project version after applying it.</summary>
/// <remarks>
/// <see cref="ReplicaSequence"/> counts the batches of one replica. <see cref="BaseRevisionIds"/> holds the
/// revision each body change was made against, in event order, empty for a first body. Version 1
/// batches have neither.
/// </remarks>
public sealed record EventBatch(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long BaseVersion,
    long Sequence,
    IReadOnlyList<ProjectEvent> Events,
    long ReplicaSequence = 0,
    IReadOnlyList<Guid>? BaseRevisionIds = null);

public sealed record SourceSaved(BibliographySource Source) : ProjectEvent;

public sealed record SourceRemoved(Guid SourceId) : ProjectEvent;

public sealed record SpellingSet(SpellingSettings Settings) : ProjectEvent;

/// <summary>A module keeps a value in the project, in place of the one with the same key. It is not an undo step.</summary>
public sealed record ModuleDataStored(ModuleData Data) : ProjectEvent;

/// <summary>Opens a batch whose other events were accepted together and are undone together.</summary>
public sealed record ChangesApplied(string Title) : ProjectEvent;
