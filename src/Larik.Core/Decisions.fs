/// Validation (decide) is separate from deterministic application (apply).
module internal Larik.Core.Decisions

open System
open Larik.Contracts

let private isFolder (state: ProjectState) (id: Guid) =
    id = state.RootId || state.Nodes[id].Kind = NodeKinds.Folder

let private childCount (state: ProjectState) (parent: Guid) =
    state.Nodes.Values |> Seq.filter (fun node -> node.ParentId = parent) |> Seq.length

let private checkNewNode (state: ProjectState) (nodeId: Guid) (parentId: Guid) (kind: string) =
    if nodeId = Guid.Empty then
        Rejection.EmptyIdentity
    elif nodeId = state.RootId || state.Nodes.ContainsKey nodeId then
        Rejection.DuplicateNode
    elif parentId <> state.RootId && not (state.Nodes.ContainsKey parentId) then
        Rejection.UnknownParent
    elif not (isFolder state parentId) then
        Rejection.ParentNotFolder
    elif kind <> NodeKinds.Folder && kind <> NodeKinds.Document then
        Rejection.UnknownKind
    else
        Rejection.None

let decide (state: ProjectState) (command: CreateNodeCommand) : Result<EventBatch, Rejection> =
    if command.SchemaVersion <> ContractVersion.Current then
        Error Rejection.UnsupportedSchema
    elif command.ProjectId <> state.ProjectId then
        Error Rejection.WrongProject
    elif command.OperationId = Guid.Empty || command.ActorId = Guid.Empty || command.ReplicaId = Guid.Empty then
        Error Rejection.EmptyIdentity
    elif state.Operations.Contains command.OperationId then
        Error Rejection.DuplicateOperation
    elif command.ExpectedVersion <> state.Version then
        Error Rejection.StaleVersion
    elif not (Rules.canAdvance state.Version) then
        Error Rejection.CounterExhausted
    else
        match checkNewNode state command.NodeId command.ParentId command.Kind with
        | Rejection.None ->
            let created: ProjectEvent =
                NodeCreated(
                    command.NodeId,
                    command.ParentId,
                    childCount state command.ParentId,
                    command.Kind,
                    command.Title
                )

            Ok(
                EventBatch(
                    ContractVersion.Current,
                    command.OperationId,
                    command.ProjectId,
                    command.ActorId,
                    command.ReplicaId,
                    command.Timestamp,
                    state.Version,
                    Rules.nextVersion state.Version,
                    [| created |]
                )
            )
        | rejection -> Error rejection

let private evolve (state: ProjectState) (event: ProjectEvent) : Result<ProjectState, Rejection> =
    match event with
    | :? NodeCreated as created ->
        match checkNewNode state created.NodeId created.ParentId created.NodeKind with
        | Rejection.None when created.Position = childCount state created.ParentId ->
            let node =
                { Id = created.NodeId
                  ParentId = created.ParentId
                  Position = created.Position
                  Kind = created.NodeKind
                  Title = created.Title }

            Ok(
                ProjectState(
                    state.ProjectId,
                    state.RootId,
                    state.Version,
                    state.Nodes.Add(node.Id, node),
                    state.Operations
                )
            )
        | Rejection.None -> Error Rejection.SequenceGap
        | rejection -> Error rejection
    | _ -> Error Rejection.UnknownEvent

/// Applies a whole batch or nothing. Never runs command handlers.
let apply (state: ProjectState) (batch: EventBatch) : Result<ProjectState, Rejection> =
    if batch.SchemaVersion <> ContractVersion.Current then
        Error Rejection.UnsupportedSchema
    elif batch.ProjectId <> state.ProjectId then
        Error Rejection.WrongProject
    elif state.Operations.Contains batch.OperationId then
        Error Rejection.DuplicateOperation
    elif batch.BaseVersion <> state.Version || batch.Sequence - 1L <> state.Version then
        Error Rejection.SequenceGap
    else
        batch.Events
        |> Seq.fold (fun result event -> Result.bind (fun current -> evolve current event) result) (Ok state)
        |> Result.map (fun next ->
            ProjectState(
                next.ProjectId,
                next.RootId,
                batch.Sequence,
                next.Nodes,
                next.Operations.Add batch.OperationId
            ))
