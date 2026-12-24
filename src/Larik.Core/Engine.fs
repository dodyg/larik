namespace Larik.Core

open System
open Larik.Contracts

/// Outcome of a decision. Batch is set only when accepted.
[<Sealed>]
type Decision internal (rejection: Rejection, batch: EventBatch) =
    member _.Accepted = rejection = Rejection.None
    member _.Rejection = rejection
    member _.Batch = batch

/// Outcome of applying a batch. State is the unchanged input when rejected.
[<Sealed>]
type Application internal (rejection: Rejection, state: ProjectState) =
    member _.Accepted = rejection = Rejection.None
    member _.Rejection = rejection
    member _.State = state

/// .NET facade over the deterministic engine. No clock, I/O or generated identity.
[<AbstractClass; Sealed>]
type Engine private () =
    static let empty (projectId: Guid) (rootId: Guid) (roots: Guid list) =
        ProjectState(
            { ProjectId = projectId
              RootId = rootId
              Roots = roots
              TrashId = Guid.Empty
              Name = ""
              Version = 0L
              Schema = 1
              Nodes = Map.empty
              Trashed = Map.empty
              Operations = Map.empty
              ReplicaSequences = Map.empty
              Bodies = Map.empty
              Revisions = Map.empty
              UsedRevisions = Set.empty }
        )

    static let decision result =
        match result with
        | Ok batch -> Decision(Rejection.None, batch)
        | Error rejection -> Decision(rejection, Unchecked.defaultof<EventBatch>)

    /// A project that does not exist yet. CreateProjectCommand gives it its roots.
    static member New(projectId: Guid) = empty projectId Guid.Empty []

    /// A version 1 project with one root and no ProjectCreated batch, as the prototypes wrote.
    static member Empty(projectId: Guid, rootId: Guid) = empty projectId rootId [ rootId ]

    static member Decide(state: ProjectState, command: CreateProjectCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideProject state.Shared header role command)

    static member Decide(state: ProjectState, command: CreateNodeCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideNode state.Shared header role command)

    static member Decide(state: ProjectState, command: ReplaceBodyCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideBody state.Shared header role command)

    static member Decide(state: ProjectState, command: RenameNodeCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideRename state.Shared header role command)

    static member Decide(state: ProjectState, command: MoveNodeCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideMove state.Shared header role command)

    static member Decide(state: ProjectState, command: TrashNodeCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideTrash state.Shared header role command)

    static member Decide(state: ProjectState, command: RestoreNodeCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideRestore state.Shared header role command)

    static member Decide(state: ProjectState, command: PurgeNodeCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decidePurge state.Shared header role command)

    /// The documents that link into what a purge of this entry would delete.
    static member Dependents(state: ProjectState, nodeId: Guid) : System.Collections.Generic.IReadOnlyList<Guid> =
        Array.ofList (Tree.dependents state.Shared nodeId)

    /// The Markdown source of a document; empty when none has been written.
    static member Source(state: ProjectState, nodeId: Guid) =
        state.Shared.Bodies |> Map.tryFind nodeId |> Option.defaultValue ""

    /// The current revision of a document; empty when it has none.
    static member Revision(state: ProjectState, nodeId: Guid) =
        state.Shared.Revisions |> Map.tryFind nodeId |> Option.defaultValue Guid.Empty

    static member ReplicaSequence(state: ProjectState, replicaId: Guid) =
        state.Shared.ReplicaSequences |> Map.tryFind replicaId |> Option.defaultValue 0L

    static member Apply(state: ProjectState, batch: EventBatch) =
        match Decisions.apply state.Shared batch with
        | Ok next -> Application(Rejection.None, ProjectState next)
        | Error rejection -> Application(rejection, state)

    /// The result of the replacements on source, or null when one does not fit.
    static member TryEdit(source: string, replacements: System.Collections.Generic.IReadOnlyList<TextReplacement>) : string | null =
        match Replacements.tryApply source replacements with
        | Some result -> result
        | None -> null

    static member TextDigest(text: string) = Replacements.textDigest text

    /// Everything in the state, in a fixed order.
    static member Export(state: ProjectState) =
        let shared = state.Shared

        CheckpointState(
            shared.Schema,
            shared.ProjectId,
            shared.RootId,
            Array.ofList shared.Roots,
            shared.TrashId,
            shared.Name,
            shared.Version,
            [| for node in shared.Nodes.Values -> CheckpointNode(node.Id, node.ParentId, node.Position, node.Kind, node.Title) |],
            [| for KeyValue(id, sha) in shared.Operations -> CheckpointOperation(id, sha) |],
            [| for KeyValue(id, sequence) in shared.ReplicaSequences -> CheckpointReplica(id, sequence) |],
            [| for KeyValue(id, source) in shared.Bodies -> CheckpointBody(id, source) |],
            [| for KeyValue(id, revision) in shared.Revisions -> CheckpointRevision(id, revision) |],
            Set.toArray shared.UsedRevisions,
            (if shared.Trashed.IsEmpty then
                 null
             else
                 [| for KeyValue(id, entry) in shared.Trashed ->
                        CheckpointTrash(id, entry.FormerParent, entry.FormerPosition, entry.DeletedAt) |])
        )

    /// The state a checkpoint holds. The caller has verified the checkpoint's digest.
    static member Restore(checkpoint: CheckpointState) =
        ProjectState(
            { ProjectId = checkpoint.ProjectId
              RootId = checkpoint.RootId
              Roots = List.ofSeq checkpoint.Roots
              TrashId = checkpoint.TrashId
              Name = checkpoint.Name
              Version = checkpoint.Version
              Schema = checkpoint.SchemaVersion
              Nodes =
                Map.ofSeq
                    [ for node in checkpoint.Nodes ->
                          node.NodeId,
                          { Id = node.NodeId
                            ParentId = node.ParentId
                            Position = node.Position
                            Kind = node.Kind
                            Title = node.Title } ]
              Trashed =
                match checkpoint.Trashed with
                | null -> Map.empty
                | entries ->
                    Map.ofSeq
                        [ for entry in entries ->
                              entry.NodeId,
                              { FormerParent = entry.FormerParentId
                                FormerPosition = entry.FormerPosition
                                DeletedAt = entry.DeletedAt } ]
              Operations = Map.ofSeq [ for operation in checkpoint.Operations -> operation.OperationId, operation.Sha256 ]
              ReplicaSequences = Map.ofSeq [ for replica in checkpoint.Replicas -> replica.ReplicaId, replica.Sequence ]
              Bodies = Map.ofSeq [ for body in checkpoint.Bodies -> body.NodeId, body.Source ]
              Revisions = Map.ofSeq [ for revision in checkpoint.Revisions -> revision.NodeId, revision.RevisionId ]
              UsedRevisions = Set.ofSeq checkpoint.UsedRevisions }
        )

    static member Snapshot(state: ProjectState) =
        let shared = state.Shared

        let children =
            shared.Nodes.Values
            |> Seq.toList
            |> List.groupBy _.ParentId
            |> Map.ofList

        let rec walk (parent: Guid) : NodeSnapshot list =
            children
            |> Map.tryFind parent
            |> Option.defaultValue []
            |> List.sortBy _.Position
            |> List.collect (fun node ->
                NodeSnapshot(node.Id, node.ParentId, node.Position, node.Kind, node.Title) :: walk node.Id)

        ProjectSnapshot(
            ContractVersion.Current,
            shared.ProjectId,
            shared.RootId,
            shared.Version,
            Array.ofList (shared.Roots |> List.collect walk)
        )
