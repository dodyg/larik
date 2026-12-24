/// Project undo of structural changes. The history is built from the committed events themselves, so
/// it survives reopening, checkpoints and pruned payloads. An action can be reversed while nothing
/// newer has changed the same title or place of the same item; other work does not block it.
module internal Larik.Core.Undo

open System
open Larik.Contracts

let private quoted (title: string) = "\u201C" + title + "\u201D"

let private stamped (shared: Shared) (id: Guid) (change: Change) (stamp: Guid) =
    let node = shared.Nodes[id]

    let node =
        match change with
        | Renamed _ -> { node with TitleStamp = stamp }
        | Placed _ -> { node with PlaceStamp = stamp }
        // Text is recognised by its digest, not by a stamp, and details by their values.
        | Restructured _
        | Detailed _ -> node

    { shared with
        Nodes = shared.Nodes.Add(id, node) }

let private push (before: Shared) (after: Shared) (operation: Guid) (name: string) (nodeId: Guid) (change: Change) =
    let previous =
        match change with
        | Renamed _ -> before.Nodes[nodeId].TitleStamp
        | Placed _ -> before.Nodes[nodeId].PlaceStamp
        | Restructured _
        | Detailed _ -> Guid.Empty

    let action =
        { Id = operation
          Name = name
          NodeId = nodeId
          Change = change
          PreviousStamp = previous }

    { stamped after nodeId change operation with
        Done = action :: after.Done }

let private sideOf (shared: Shared) (id: Guid) =
    let node = shared.Nodes[id]

    { ParentId = node.ParentId
      Position = node.Position
      Trashed = shared.Trashed.TryFind id }

/// Notes what an ordinary event did. A purge forgets the actions on what it deleted.
let record (before: Shared) (after: Shared) (operation: Guid) (event: ProjectEvent) =
    let placed verb (id: Guid) =
        let name = verb + " " + quoted before.Nodes[id].Title
        push before after operation name id (Placed(sideOf before id, sideOf after id))

    match event with
    | :? NodeRenamed as renamed ->
        let name = "Rename " + quoted renamed.PreviousTitle + " to " + quoted renamed.Title
        push before after operation name renamed.NodeId (Renamed(renamed.PreviousTitle, renamed.Title))
    | :? NodeMoved as moved -> placed "Move" moved.NodeId
    | :? NodeTrashed as trashed -> placed "Move to Trash" trashed.NodeId
    | :? NodeRestored as restored -> placed "Restore" restored.NodeId
    | :? NodeDetailsChanged as changed ->
        let name = "Change details of " + quoted before.Nodes[changed.NodeId].Title
        push before after operation name changed.NodeId (Detailed(changed.Previous, changed.Details))
    | :? DocumentSplit as split ->
        let join =
            { SecondId = split.NewNodeId
              JoinedAfter = false
              Offset = split.Offset
              Joined = Structure.digest before split.NodeId
              First = split.Sha256
              Second = split.NewSha256 }

        let name = "Split " + quoted before.Nodes[split.NodeId].Title
        push before after operation name split.NodeId (Restructured join)
    | :? DocumentsMerged as merged ->
        let join =
            { SecondId = merged.SecondId
              JoinedAfter = true
              Offset = merged.Offset
              Joined = merged.Sha256
              First = Structure.digest before merged.NodeId
              Second = Structure.digest before merged.SecondId }

        let name =
            "Merge " + quoted before.Nodes[merged.SecondId].Title + " into " + quoted before.Nodes[merged.NodeId].Title

        push before after operation name merged.NodeId (Restructured join)
    | :? NodePurged as purged ->
        let gone = Set.ofSeq purged.Removed

        let kept =
            List.filter (fun action ->
                match action.Change with
                | Restructured join when gone.Contains join.SecondId -> false
                | _ -> not (gone.Contains action.NodeId))

        { after with
            Done = kept after.Done
            Undone = kept after.Undone }
    | _ -> after

let find (shared: Shared) (redo: bool) (actionId: Guid) =
    (if redo then shared.Undone else shared.Done)
    |> List.tryFind (fun action -> action.Id = actionId)

/// Merges the two again, or takes them apart, when both still hold the recorded text.
let private rejoin (shared: Shared) (id: Guid) (join: Join) (joining: bool) (revision: Guid) (at: DateTimeOffset) =
    let second = join.SecondId

    if not (shared.Nodes.ContainsKey second) then
        Error Rejection.UnknownNode
    elif joining then
        match Structure.adjacent shared id second with
        | Error rejection -> Error rejection
        | Ok _ when
            Structure.digest shared id <> join.First || Structure.digest shared second <> join.Second
            ->
            Error Rejection.ChangedSince
        | Ok _ when Structure.linked shared second -> Error Rejection.LinksWouldBreak
        | Ok(_, node) ->
            Tree.trash shared second at
            |> Result.map (fun next ->
                DocumentsMerged(
                    id, second, node.ParentId, node.Position, shared.TrashId, next.Nodes[second].Position,
                    join.Offset, revision, join.Joined, at)
                :> ProjectEvent)
    elif Tree.isInTrash shared id then
        Error Rejection.AlreadyInTrash
    elif
        not (shared.Trashed.ContainsKey second)
        || Structure.digest shared id <> join.Joined
        || Structure.digest shared second <> join.Second
    then
        Error Rejection.ChangedSince
    elif Structure.anchored shared id then
        Error Rejection.LinksWouldBreak
    else
        let first = shared.Nodes[id]

        Ok(
            DocumentsUnmerged(
                id, second, shared.TrashId, shared.Nodes[second].Position, first.ParentId, first.Position + 1,
                join.Offset, revision, join.First)
            :> ProjectEvent
        )

/// The event that takes the item back (undo) or forward again (redo), or why it cannot. A change of
/// text takes `revision` as its new revision.
let compensation
    (shared: Shared)
    (redo: bool)
    (action: HistoryAction)
    (revision: Guid)
    (at: DateTimeOffset)
    : Result<ProjectEvent, Rejection> =
    let id = action.NodeId

    match shared.Nodes.TryFind id with
    | None -> Error Rejection.UnknownNode
    | Some node ->
        let expected = if redo then action.PreviousStamp else action.Id

        match action.Change with
        | Restructured join -> rejoin shared id join (join.JoinedAfter = redo) revision at
        | Detailed(before, after) ->
            let current, target = if redo then before, after else after, before

            if not (node.Details.Equals current) then
                Error Rejection.ChangedSince
            elif Tree.isInTrash shared id then
                Error Rejection.AlreadyInTrash
            else
                Ok(NodeDetailsChanged(id, target, current))
        | Renamed(before, after) ->
            if node.TitleStamp <> expected then
                Error Rejection.ChangedSince
            elif Tree.isInTrash shared id then
                Error Rejection.AlreadyInTrash
            else
                Ok(NodeRenamed(id, (if redo then after else before), node.Title))
        | Placed(before, after) ->
            let target = if redo then after else before
            let trashed = shared.Trashed.ContainsKey id

            if node.PlaceStamp <> expected then
                Error Rejection.ChangedSince
            elif target.Trashed.IsSome then
                Tree.trash shared id at
                |> Result.map (fun next ->
                    NodeTrashed(id, node.ParentId, node.Position, shared.TrashId, next.Nodes[id].Position, at)
                    :> ProjectEvent)
            else
                let siblings =
                    Tree.childCount shared target.ParentId - (if node.ParentId = target.ParentId then 1 else 0)

                let position = min target.Position siblings

                if trashed then
                    match Tree.restore shared id target.ParentId position with
                    | Ok _ -> Ok(NodeRestored(id, shared.TrashId, node.Position, target.ParentId, position))
                    // The former folder is gone or in Trash; the writer restores by hand.
                    | Error _ -> Error Rejection.ParentMissing
                else
                    Tree.move shared id target.ParentId position
                    |> Result.map (fun _ ->
                        NodeMoved(id, node.ParentId, node.Position, target.ParentId, position) :> ProjectEvent)

/// Moves the action between the lists once its compensation is applied.
let settle (shared: Shared) (redo: bool) (action: HistoryAction) =
    let without = List.filter (fun other -> other.Id <> action.Id)

    // Undoing a restore brings back the Trash entry as it was, not as of now.
    let shared =
        match action.Change with
        | Placed({ Trashed = Some entry }, _) when not redo ->
            { shared with
                Trashed = shared.Trashed.Add(action.NodeId, entry) }
        | _ -> shared

    let shared =
        stamped shared action.NodeId action.Change (if redo then action.Id else action.PreviousStamp)

    if redo then
        { shared with
            Done = action :: shared.Done
            Undone = without shared.Undone }
    else
        { shared with
            Done = without shared.Done
            Undone = action :: shared.Undone }
