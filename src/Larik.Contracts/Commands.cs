using System.Text.Json.Serialization;

namespace Larik.Contracts;

public static class ContractVersion
{
    /// <summary>Version 2 added replica sequence, base revisions and system roots. Version 1 still replays.</summary>
    public const int Current = 2;
}

public static class NodeKinds
{
    public const string Folder = "folder";
    public const string Document = "document";
}

/// <summary>
/// What the host has established the actor may do. It is passed beside a command and never read from
/// commands, events or imported data.
/// </summary>
public enum ActorRole
{
    None = 0,
    Reader,
    Commenter,
    Reviewer,
    Editor,
    Owner,
}

/// <summary>Creates the project and its three system roots. The caller supplies every identity.</summary>
public sealed record CreateProjectCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    string Name,
    Guid ManuscriptId,
    Guid ResearchId,
    Guid TrashId);

/// <summary>Creates a binder node. The caller supplies every identity and the time.</summary>
public sealed record CreateNodeCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId,
    Guid ParentId,
    string Kind,
    string Title);

/// <summary>Replaces the Markdown source of a document with exactly these characters.</summary>
public sealed record ReplaceBodyCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId,
    string Source,
    Guid RevisionId,
    Guid BaseRevisionId);

/// <summary>Changes a title. Titles may repeat.</summary>
public sealed record RenameNodeCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId,
    string Title);

/// <summary>Puts an item at a position of a folder, which may be its own. Taking it out of Research has to be confirmed.</summary>
public sealed record MoveNodeCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId,
    Guid ParentId,
    int Position,
    bool ConfirmedForPublication = false);

/// <summary>Moves an item and what is under it to Trash.</summary>
public sealed record TrashNodeCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId);

/// <summary>Takes an item out of Trash, to its former folder unless another is given.</summary>
public sealed record RestoreNodeCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId,
    Guid DestinationId = default);

/// <summary>Deletes a Trash entry for good. The dependents are those the writer was shown.</summary>
public sealed record PurgeNodeCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId,
    bool Confirmed,
    IReadOnlyList<Guid> Dependents,
    IReadOnlyList<Guid>? Threads = null);

/// <summary>Reverses the named structural action.</summary>
public sealed record UndoCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid ActionId,
    bool ConfirmedForPublication = false);

/// <summary>Applies an undone action again.</summary>
public sealed record RedoCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid ActionId,
    bool ConfirmedForPublication = false);

/// <summary>Cuts a document at a UTF-16 offset. The rest goes to a new sibling after it.</summary>
public sealed record SplitCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId,
    int Offset,
    Guid NewNodeId,
    string Title,
    Guid RevisionId,
    Guid NewRevisionId,
    Guid BaseRevisionId);

/// <summary>Appends the next sibling to a document and moves the sibling to Trash.</summary>
public sealed record MergeCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId,
    Guid SecondId,
    Guid RevisionId,
    Guid BaseRevisionId,
    Guid SecondBaseRevisionId,
    bool ConfirmedMetadata = false);

/// <summary>Starts a private thread on a range, or with both zero on the whole document.</summary>
public sealed record OpenThreadCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid ThreadId,
    Guid CommentId,
    Guid DocumentId,
    int Start,
    int Length,
    string Body,
    bool AssignToSelf = false);

/// <summary>Adds a message to a thread.</summary>
public sealed record ReplyCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid ThreadId,
    Guid CommentId,
    string Body);

/// <summary>Resolves a thread, or reopens it.</summary>
public sealed record ResolveThreadCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid ThreadId,
    bool Resolved);

/// <summary>Takes a thread on, or gives it up.</summary>
public sealed record AssignThreadCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid ThreadId,
    bool ToSelf);

/// <summary>Points a thread at a passage the writer chose.</summary>
public sealed record ReattachThreadCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid ThreadId,
    Guid DocumentId,
    int Start,
    int Length);

/// <summary>Sets the priority, owner, mentions, links and attached images of a thread.</summary>
public sealed record SetThreadTraitsCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid ThreadId,
    ThreadPriority Priority,
    Guid OwnerId,
    IReadOnlyList<Guid> Mentions,
    IReadOnlyList<string> Links,
    IReadOnlyList<Guid> Attachments);

/// <summary>Opens a thread on a passage with a proposed replacement. The text stays as it is.</summary>
public sealed record SuggestCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid ThreadId,
    Guid CommentId,
    Guid SuggestionId,
    Guid DocumentId,
    int Start,
    int Length,
    string Replacement,
    string Body);

/// <summary>
/// Defers, rejects or accepts a suggestion. Accepting names what the person deciding saw: the revision
/// of the document and the passage, so that a change in between asks for a new decision.
/// </summary>
/// <param name="Replacement">The text to accept in place of the proposed one, or null to take it as is.</param>
public sealed record DecideSuggestionCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid ThreadId,
    SuggestionState State,
    Guid BaseRevisionId,
    string Passage,
    string? Replacement = null);

/// <summary>Sets the synopsis, status, target and inclusion of an item.</summary>
public sealed record SetDetailsCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId,
    NodeDetails Details);

/// <summary>Adds a library folder.</summary>
public sealed record AddAssetFolderCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    AssetFolder Folder);

/// <summary>Catalogs an original that is already stored.</summary>
public sealed record AddAssetCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    AssetRecord Asset);

/// <summary>Changes the folder or descriptive fields of an asset.</summary>
public sealed record DescribeAssetCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    AssetRecord Asset);

/// <summary>Takes an asset that no document refers to out of the catalog.</summary>
public sealed record RemoveAssetCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid AssetId);

/// <summary>Keeps the current text of a document under a name.</summary>
public sealed record NameRevisionCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId,
    Guid SnapshotId,
    string Name);

/// <summary>Replaces the text of a document and keeps the text it replaces, for restoring a draft or applying chosen
/// changes of one. Refused when the document is no longer at the base revision.</summary>
/// <param name="RestoredId">The draft whose text this is, to bring back what modules kept with it, or empty.</param>
public sealed record ReplaceKeepingCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid NodeId,
    string Source,
    Guid RevisionId,
    Guid BaseRevisionId,
    Guid SnapshotId,
    string Name,
    Guid RestoredId = default);

/// <summary>A folder or document an import adds. Folders have no source; an empty document none either.</summary>
public sealed record ImportedNode(
    Guid NodeId, Guid ParentId, string NodeKind, string Title, string Source, Guid RevisionId,
    NodeDetails? Details = null);

/// <summary>Adds everything an accepted import holds in one batch, or nothing. Parents come before children.</summary>
public sealed record ImportCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    IReadOnlyList<ImportedNode> Nodes,
    IReadOnlyList<AssetRecord> Assets,
    IReadOnlyList<BibliographySource>? Sources = null);

/// <summary>A bibliography source: a stable identity, the key text cites it by and its CSL-JSON object,
/// kept as written so that fields Larik does not know survive.</summary>
public sealed record BibliographySource(Guid SourceId, string Key, string Csl, Guid NoteId = default);

/// <summary>Adds or changes sources in one batch.</summary>
public sealed record SaveSourcesCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    IReadOnlyList<BibliographySource> Sources);

public sealed record RemoveSourceCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    Guid SourceId);

/// <summary>The project's writing language and its own words, which travel with the project.</summary>
public sealed record SpellingSettings(string Language, IReadOnlyList<string> Words);

public sealed record SetSpellingCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    SpellingSettings Settings);

/// <summary>A module keeps a value in the project. One of a lower schema than what is there is refused.</summary>
public sealed record StoreModuleDataCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    ModuleData Data);

/// <summary>One step of an accepted set of changes. Each step sees what the ones before it did.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(AddItemChange), "addItem")]
[JsonDerivedType(typeof(SplitDocumentChange), "splitDocument")]
[JsonDerivedType(typeof(ReplaceTextChange), "replaceText")]
[JsonDerivedType(typeof(RenameItemChange), "renameItem")]
[JsonDerivedType(typeof(MoveItemChange), "moveItem")]
[JsonDerivedType(typeof(TrashItemChange), "trashItem")]
public abstract record ProjectChange;

/// <summary>A new, empty item at the end of a folder.</summary>
public sealed record AddItemChange(Guid NodeId, Guid ParentId, string NodeKind, string Title) : ProjectChange;

/// <summary>Where a new document begins, as a UTF-16 offset in the text before it is cut.</summary>
public sealed record SplitPart(int Offset, Guid NodeId, string Title);

/// <summary>Cuts a document at rising offsets. What is before the first stays, the parts follow it as siblings.</summary>
public sealed record SplitDocumentChange(Guid NodeId, IReadOnlyList<SplitPart> Parts) : ProjectChange;

public sealed record ReplaceTextChange(Guid NodeId, string Source) : ProjectChange;

public sealed record RenameItemChange(Guid NodeId, string Title) : ProjectChange;

public sealed record MoveItemChange(Guid NodeId, Guid ParentId, int Position) : ProjectChange;

public sealed record TrashItemChange(Guid NodeId) : ProjectChange;

/// <summary>Makes every change or none, as one batch and one step of undo with this title.</summary>
public sealed record ApplyChangesCommand(
    int SchemaVersion,
    Guid OperationId,
    Guid ProjectId,
    Guid ActorId,
    Guid ReplicaId,
    DateTimeOffset Timestamp,
    long ExpectedVersion,
    string Title,
    IReadOnlyList<ProjectChange> Changes,
    bool ConfirmedForPublication = false);
