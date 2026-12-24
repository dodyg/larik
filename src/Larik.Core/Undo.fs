/// Project undo of structural changes. The history is built from the committed events themselves, so
/// it survives reopening, checkpoints and pruned payloads. An action can be reversed while nothing
/// newer has changed the same title or place of the same item; other work does not block it. A group
/// is reversed part by part from its last, and only as a whole.
module internal Larik.Core.Undo

open System
open Larik.Contracts

let private quoted (title: string) = "\u201C" + title + "\u201D"

let private stamped (shared: Shared) (id: Guid) (change: Change) (stamp: Guid) =
    let node = shared.Nodes[id]

    let node =
        match change with
        | Renamed _ -> { node with TitleStamp = stamp }
        | Placed _
        | Created _ -> { node with PlaceStamp = stamp }
        // Text is recognised by its digest, not by a stamp, and details by their values.
        | Restructured _
        | Rewritten _
        | Grouped _
        | Detailed _ -> node

    { shared with
        Nodes = shared.Nodes.Add(id, node) }

let private action (before: Shared) (operation: Guid) (name: string) (nodeId: Guid) (change: Change) =
    let previous =
        match change with
        | Renamed _ -> before.Nodes[nodeId].TitleStamp
        | Placed _ -> before.Nodes[nodeId].PlaceStamp
        | _ -> Guid.Empty

    { Id = operation
      Name = name
      NodeId = nodeId
      Change = change
      PreviousStamp = previous }

let private sideOf (shared: Shared) (id: Guid) =
    let node = shared.Nodes[id]

    { ParentId = node.ParentId
      Position = node.Position
      Trashed = shared.Trashed.TryFind id }

/// What an ordinary event did, if undo can take it back.
let private describe (before: Shared) (after: Shared) (operation: Guid) (event: ProjectEvent) =
    let action = action before operation

    let placed verb (id: Guid) =
        let name = verb + " " + quoted before.Nodes[id].Title
        Some(action name id (Placed(sideOf before id, sideOf after id)))

    match event with
    | :? NodeRenamed as renamed ->
        let name = "Rename " + quoted renamed.PreviousTitle + " to " + quoted renamed.Title
        Some(action name renamed.NodeId (Renamed(renamed.PreviousTitle, renamed.Title)))
    | :? NodeMoved as moved -> placed "Move" moved.NodeId
    | :? NodeTrashed as trashed -> placed "Move to Trash" trashed.NodeId
    | :? NodeRestored as restored -> placed "Restore" restored.NodeId
    | :? NodeDetailsChanged as changed ->
        let name = "Change details of " + quoted before.Nodes[changed.NodeId].Title
        Some(action name changed.NodeId (Detailed(changed.Previous, changed.Details)))
    | :? DocumentSplit as split ->
        let join =
            { SecondId = split.NewNodeId
              JoinedAfter = false
              Offset = split.Offset
              Joined = Structure.digest before split.NodeId
              First = split.Sha256
              Second = split.NewSha256 }

        Some(action ("Split " + quoted before.Nodes[split.NodeId].Title) split.NodeId (Restructured join))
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

        Some(action name merged.NodeId (Restructured join))
    | _ -> None

/// A step of a group. Unlike on their own, a new item and a new text can be taken back here.
let part (before: Shared) (after: Shared) (operation: Guid) (event: ProjectEvent) =
    let rewritten (id: Guid) (replacements: TextReplacement list) =
        let change = Rewritten(replacements, Structure.digest before id, Structure.digest after id)
        Some(action before operation "Change text" id change)

    match event with
    | :? NodeCreated as created ->
        Some(action before operation "Add" created.NodeId (Created(sideOf after created.NodeId)))
    | :? BodyReplaced as replaced ->
        rewritten replaced.NodeId [ TextReplacement(0, Structure.source before replaced.NodeId, replaced.Source) ]
    | :? BodyEdited as edited -> rewritten edited.NodeId (List.ofSeq edited.Replacements)
    | _ -> describe before after operation event

let stampPart (shared: Shared) (part: HistoryAction) =
    stamped shared part.NodeId part.Change part.Id

let group (shared: Shared) (operation: Guid) (title: string) (parts: HistoryAction list) =
    let whole =
        { Id = operation
          Name = title
          NodeId = parts.Head.NodeId
          Change = Grouped parts
          PreviousStamp = Guid.Empty }

    { shared with
        Done = whole :: shared.Done }

let rec private touches (gone: Set<Guid>) (action: HistoryAction) =
    match action.Change with
    | Restructured join when gone.Contains join.SecondId -> true
    | Grouped parts -> List.exists (touches gone) parts
    | _ -> gone.Contains action.NodeId

/// Notes what an ordinary event did. A purge forgets the actions on what it deleted.
let record (before: Shared) (after: Shared) (operation: Guid) (event: ProjectEvent) =
    match event with
    | :? NodePurged as purged ->
        let gone = Set.ofSeq purged.Removed

        let kept = List.filter (touches gone >> not)

        { after with
            Done = kept after.Done
            Undone = kept after.Undone }
    | _ ->
        match describe before after operation event with
        | Some action ->
            { stampPart after action with
                Done = action :: after.Done }
        | None -> after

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
        // The parts of a group are taken one at a time.
        | Grouped _ -> Error Rejection.UnknownAction
        | Rewritten(replacements, before, after) ->
            let current, target = if redo then before, after else after, before

            if Structure.digest shared id <> current then
                Error Rejection.ChangedSince
            elif Tree.isInTrash shared id then
                Error Rejection.AlreadyInTrash
            else
                let steps =
                    if redo then
                        replacements
                    else
                        replacements
                        |> List.rev
                        |> List.map (fun step -> TextReplacement(step.Start, step.Inserted, step.Removed))

                Ok(BodyEdited(id, revision, Array.ofList steps, target))
        | Created side ->
            // What was put into the new item since would go to Trash with it.
            let untouched =
                node.PlaceStamp = expected && Tree.childCount shared id = 0 && Structure.source shared id = ""

            if not untouched then
                Error Rejection.ChangedSince
            elif redo then
                let position = min side.Position (Tree.childCount shared side.ParentId)

                match Tree.restore shared id side.ParentId position with
                | Ok _ -> Ok(NodeRestored(id, shared.TrashId, node.Position, side.ParentId, position))
                | Error _ -> Error Rejection.ParentMissing
            else
                Tree.trash shared id at
                |> Result.map (fun next ->
                    NodeTrashed(id, node.ParentId, node.Position, shared.TrashId, next.Nodes[id].Position, at)
                    :> ProjectEvent)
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

/// Puts the stamps and the Trash entry right after one action or part was compensated.
let settlePart (shared: Shared) (redo: bool) (action: HistoryAction) =
    // Undoing a restore brings back the Trash entry as it was, not as of now.
    let shared =
        match action.Change with
        | Placed({ Trashed = Some entry }, _) when not redo ->
            { shared with
                Trashed = shared.Trashed.Add(action.NodeId, entry) }
        | _ -> shared

    stamped shared action.NodeId action.Change (if redo then action.Id else action.PreviousStamp)

/// Moves the action between the lists once all of it is compensated.
let settle (shared: Shared) (redo: bool) (action: HistoryAction) =
    let without = List.filter (fun other -> other.Id <> action.Id)

    if redo then
        { shared with
            Done = action :: shared.Done
            Undone = without shared.Undone }
    else
        { shared with
            Done = without shared.Done
            Undone = action :: shared.Undone }
