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
    static member Empty(projectId: Guid, rootId: Guid) =
        ProjectState(projectId, rootId, 0L, Map.empty, Set.empty, Map.empty)

    static member Decide(state: ProjectState, command: CreateNodeCommand) =
        match Decisions.decide state command with
        | Ok batch -> Decision(Rejection.None, batch)
        | Error rejection -> Decision(rejection, Unchecked.defaultof<EventBatch>)

    static member Decide(state: ProjectState, command: ReplaceBodyCommand) =
        match Decisions.decideBody state command with
        | Ok batch -> Decision(Rejection.None, batch)
        | Error rejection -> Decision(rejection, Unchecked.defaultof<EventBatch>)

    /// The Markdown source of a document; empty when none has been written.
    static member Source(state: ProjectState, nodeId: Guid) =
        state.Bodies |> Map.tryFind nodeId |> Option.defaultValue ""

    static member Apply(state: ProjectState, batch: EventBatch) =
        match Decisions.apply state batch with
        | Ok next -> Application(Rejection.None, next)
        | Error rejection -> Application(rejection, state)

    static member Snapshot(state: ProjectState) =
        let children =
            state.Nodes.Values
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
            state.ProjectId,
            state.RootId,
            state.Version,
            Array.ofList (walk state.RootId)
        )
