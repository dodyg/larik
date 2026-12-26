namespace Larik.Core

open System

type internal Node =
    { Id: Guid
      ParentId: Guid
      Position: int
      Kind: string
      Title: string
      /// The action that last set the title, and the one that last set the place. Empty since creation.
      TitleStamp: Guid
      PlaceStamp: Guid
      Details: Larik.Contracts.NodeDetails }

/// Where an item in Trash was. Only the root of a trashed subtree has one.
type internal TrashEntry =
    { FormerParent: Guid
      FormerPosition: int
      DeletedAt: DateTimeOffset }

/// Where an item sat. Trashed is set when it was the root of a Trash entry.
type internal Side =
    { ParentId: Guid
      Position: int
      Trashed: TrashEntry option }

/// Two documents that are one text joined, or two apart. The digests say which texts it applies to.
type internal Join =
    { SecondId: Guid
      /// Whether the action left them joined (a merge) or apart (a split).
      JoinedAfter: bool
      /// The length of the first text, which is where the two meet.
      Offset: int
      Joined: string
      First: string
      Second: string }

type internal Change =
    | Renamed of before: string * after: string
    | Placed of before: Side * after: Side
    | Restructured of Join
    | Detailed of before: Larik.Contracts.NodeDetails * after: Larik.Contracts.NodeDetails
    /// The next three are only made as parts of a group: a new item, a new text, and the group itself.
    | Created of Side
    | Rewritten of replacements: Larik.Contracts.TextReplacement list * before: string * after: string
    | Grouped of HistoryAction list

/// One reversible structural change, named by the operation that made it.
and internal HistoryAction =
    { Id: Guid
      Name: string
      NodeId: Guid
      Change: Change
      PreviousStamp: Guid }

/// A private note about a passage, or about a whole document when the length is zero.
type internal Note =
    { ThreadId: Guid
      DocumentId: Guid
      Start: int
      Length: int
      /// The passage was lost. The range is then only where it last was.
      Detached: bool
      OriginalDocumentId: Guid
      OriginalRevisionId: Guid
      Excerpt: string
      Prefix: string
      Suffix: string
      Resolved: bool
      AssigneeId: Guid
      Comments: Larik.Contracts.ReviewComment list
      Changes: Larik.Contracts.ReviewChange list
      Priority: Larik.Contracts.ThreadPriority
      OwnerId: Guid
      Mentions: Guid list
      Links: string list
      Attachments: Guid list
      Suggestion: Larik.Contracts.Suggestion option }

type internal Shared =
    {
        ProjectId: Guid
        /// The manuscript root, or the only root of a version 1 project.
        RootId: Guid
        /// System roots in display order. They are folders that are not in Nodes.
        Roots: Guid list
        /// Empty when the project has no Trash root.
        TrashId: Guid
        Name: string
        Version: int64
        /// Schema of the newest applied batch, so that an older one cannot follow a newer one.
        Schema: int
        Nodes: Map<Guid, Node>
        Trashed: Map<Guid, TrashEntry>
        Threads: Map<Guid, Note>
        Assets: Map<Guid, Larik.Contracts.AssetRecord>
        AssetFolders: Map<Guid, Larik.Contracts.AssetFolder>
        Sources: Map<Guid, Larik.Contracts.BibliographySource>
        Spelling: Larik.Contracts.SpellingSettings option
        /// What modules keep, by module, scope, owner and key.
        ModuleData: Map<string * string * Guid * string, Larik.Contracts.ModuleData>
        Named: Map<Guid, Larik.Contracts.NamedRevision>
        /// Newest first. Undone holds what redo can apply again.
        Done: HistoryAction list
        Undone: HistoryAction list
        /// Every applied operation with the digest of its batch.
        Operations: Map<Guid, string>
        ReplicaSequences: Map<Guid, int64>
        Bodies: Map<Guid, string>
        /// Current revision of each body that has one.
        Revisions: Map<Guid, Guid>
        UsedRevisions: Set<Guid>
    }

/// Shared project state. Opaque outside the engine.
[<Sealed>]
type ProjectState internal (shared: Shared) =
    member _.ProjectId = shared.ProjectId
    member _.RootId = shared.RootId
    member _.Version = shared.Version
    member internal _.Shared = shared

    /// The nodes in binder order, once something asked for them. States that hold the same nodes share
    /// it, so a saved text does not have the whole tree walked again. Never part of what is compared.
    member val internal Ordered: Larik.Contracts.NodeSnapshot array | null = null with get, set

/// Builds states that commands cannot reach in a test's lifetime.
module internal Testing =
    let atVersion (state: ProjectState) (version: int64) =
        ProjectState({ state.Shared with Version = version })

    let atReplicaSequence (state: ProjectState) (replica: Guid) (sequence: int64) =
        ProjectState(
            { state.Shared with
                ReplicaSequences = state.Shared.ReplicaSequences.Add(replica, sequence) }
        )

[<assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Larik.Tests")>]
do ()
