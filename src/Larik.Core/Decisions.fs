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

/// Every surrogate must be paired, otherwise UTF-8 storage would silently change the source.
let private isWellFormed (text: string) =
    let rec scan index =
        if index >= text.Length then true
        elif not (Char.IsSurrogate text[index]) then scan (index + 1)
        elif index + 1 < text.Length && Char.IsSurrogatePair(text[index], text[index + 1]) then scan (index + 2)
        else false

    not (isNull (box text)) && scan 0

let private checkBody (state: ProjectState) (nodeId: Guid) (source: string) =
    match state.Nodes.TryFind nodeId with
    | Some node when node.Kind = NodeKinds.Document ->
        if isWellFormed source then Rejection.None else Rejection.InvalidText
    | _ -> Rejection.NotADocument

/// Checks shared by every command.
let private admit (state: ProjectState) schema projectId operationId actorId replicaId expectedVersion =
    if schema <> ContractVersion.Current then
        Rejection.UnsupportedSchema
    elif projectId <> state.ProjectId then
        Rejection.WrongProject
    elif operationId = Guid.Empty || actorId = Guid.Empty || replicaId = Guid.Empty then
        Rejection.EmptyIdentity
    elif state.Operations.Contains operationId then
        Rejection.DuplicateOperation
    elif expectedVersion <> state.Version then
        Rejection.StaleVersion
    elif not (Rules.canAdvance state.Version) then
        Rejection.CounterExhausted
    else
        Rejection.None

let decideBody (state: ProjectState) (command: ReplaceBodyCommand) : Result<EventBatch, Rejection> =
    let admitted =
        admit
            state
            command.SchemaVersion
            command.ProjectId
            command.OperationId
            command.ActorId
            command.ReplicaId
            command.ExpectedVersion

    match admitted with
    | Rejection.None ->
        match checkBody state command.NodeId command.Source with
        | Rejection.None ->
            let replaced: ProjectEvent = BodyReplaced(command.NodeId, command.Source)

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
                    [| replaced |]
                )
            )
        | rejection -> Error rejection
    | rejection -> Error rejection

let decide (state: ProjectState) (command: CreateNodeCommand) : Result<EventBatch, Rejection> =
    let admitted =
        admit
            state
            command.SchemaVersion
            command.ProjectId
            command.OperationId
            command.ActorId
            command.ReplicaId
            command.ExpectedVersion

    if admitted <> Rejection.None then
        Error admitted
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
                    state.Operations,
                    state.Bodies
                )
            )
        | Rejection.None -> Error Rejection.SequenceGap
        | rejection -> Error rejection
    | :? BodyReplaced as replaced ->
        match checkBody state replaced.NodeId replaced.Source with
        | Rejection.None ->
            Ok(
                ProjectState(
                    state.ProjectId,
                    state.RootId,
                    state.Version,
                    state.Nodes,
                    state.Operations,
                    state.Bodies.Add(replaced.NodeId, replaced.Source)
                )
            )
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
                next.Operations.Add batch.OperationId,
                next.Bodies
            ))
