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
              Operations = Set.empty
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
