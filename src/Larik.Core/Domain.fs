namespace Larik.Core

open System

type internal Node =
    { Id: Guid
      ParentId: Guid
      Position: int
      Kind: string
      Title: string }

/// Where an item in Trash was. Only the root of a trashed subtree has one.
type internal TrashEntry =
    { FormerParent: Guid
      FormerPosition: int
      DeletedAt: DateTimeOffset }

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
