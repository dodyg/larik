/// The binder: where each item sits, by ID. Every change keeps one valid parent, no cycle and
/// sibling positions 0 to n-1.
module internal Larik.Core.Tree

open System
open Larik.Contracts

let rec isWithin (shared: Shared) (ancestor: Guid) (id: Guid) =
    id <> Guid.Empty
    && (id = ancestor
        || match shared.Nodes.TryFind id with
           | Some node -> isWithin shared ancestor node.ParentId
           | None -> false)

let isInTrash (shared: Shared) (id: Guid) =
    shared.TrashId <> Guid.Empty && isWithin shared shared.TrashId id

let childCount (shared: Shared) (parent: Guid) =
    shared.Nodes.Values |> Seq.filter (fun node -> node.ParentId = parent) |> Seq.length

/// The Research root of a project made from the template; empty otherwise.
let private researchId (shared: Shared) =
    match shared.Roots with
    | [ _; research; _ ] -> research
    | _ -> Guid.Empty

let private isInResearch (shared: Shared) (id: Guid) =
    let research = researchId shared
    research <> Guid.Empty && isWithin shared research id

/// Takes the item out of its parent and puts it at a position of another, shifting the siblings.
let private place (shared: Shared) (id: Guid) (parent: Guid) (position: int) =
    let item = shared.Nodes[id]

    let shifted =
        shared.Nodes
        |> Map.map (fun key node ->
            if key = id then
                node
            else
                let without =
                    if node.ParentId = item.ParentId && node.Position > item.Position then
                        node.Position - 1
                    else
                        node.Position

                if node.ParentId = parent && without >= position then
                    { node with Position = without + 1 }
                else
                    { node with Position = without })

    { shared with
        Nodes = shifted.Add(id, { item with ParentId = parent; Position = position }) }

let private destination (shared: Shared) (id: Guid) (parent: Guid) =
    let isRoot = List.contains parent shared.Roots

    match shared.Nodes.TryFind parent with
    | None when not isRoot -> Rejection.UnknownParent
    | Some node when node.Kind <> NodeKinds.Folder -> Rejection.ParentNotFolder
    | _ when isWithin shared id parent -> Rejection.Cycle
    | _ when isInTrash shared parent -> Rejection.ParentNotWritable
    | _ -> Rejection.None

let private movable (shared: Shared) (id: Guid) =
    if List.contains id shared.Roots then Rejection.SystemArea
    elif not (shared.Nodes.ContainsKey id) then Rejection.UnknownNode
    else Rejection.None

/// The number of siblings the item would have at the destination.
let private slots (shared: Shared) (id: Guid) (parent: Guid) =
    childCount shared parent - (if shared.Nodes[id].ParentId = parent then 1 else 0)

/// True when the move would take material out of Research, where it is safe from publication.
let leavesResearch (shared: Shared) (id: Guid) (parent: Guid) =
    isInResearch shared id && not (isInResearch shared parent)

let move (shared: Shared) (id: Guid) (parent: Guid) (position: int) : Result<Shared, Rejection> =
    match movable shared id with
    | Rejection.None when isInTrash shared id -> Error Rejection.AlreadyInTrash
    | Rejection.None ->
        match destination shared id parent with
        | Rejection.None when position < 0 || position > slots shared id parent -> Error Rejection.InvalidPosition
        | Rejection.None -> Ok(place shared id parent position)
        | rejection -> Error rejection
    | rejection -> Error rejection

/// Moves the subtree's root to the end of Trash and notes where it was. Descendants stay with it.
let trash (shared: Shared) (id: Guid) (at: DateTimeOffset) : Result<Shared, Rejection> =
    match movable shared id with
    | Rejection.None when shared.TrashId = Guid.Empty -> Error Rejection.NoTrash
    | Rejection.None when isInTrash shared id -> Error Rejection.AlreadyInTrash
    | Rejection.None ->
        let item = shared.Nodes[id]

        let entry =
            { FormerParent = item.ParentId
              FormerPosition = item.Position
              DeletedAt = at }

        let moved = place shared id shared.TrashId (childCount shared shared.TrashId)

        Ok
            { moved with
                Trashed = moved.Trashed.Add(id, entry) }
    | rejection -> Error rejection

let private isEntry (shared: Shared) (id: Guid) =
    shared.Trashed.ContainsKey id

/// Where a restore goes: the chosen folder, else the former one, at the former position if it can.
let restoreTarget (shared: Shared) (id: Guid) (chosen: Guid) : Result<Guid * int, Rejection> =
    if not (isEntry shared id) then
        Error Rejection.NotInTrash
    else
        let entry = shared.Trashed[id]
        let parent = if chosen = Guid.Empty then entry.FormerParent else chosen

        match destination shared id parent with
        | Rejection.None ->
            let last = slots shared id parent

            let position =
                if parent = entry.FormerParent then
                    min entry.FormerPosition last
                else
                    last

            Ok(parent, position)
        // The writer has to choose a place, because the former one is gone or in Trash itself.
        | _ when chosen = Guid.Empty -> Error Rejection.ParentMissing
        | rejection -> Error rejection

let restore (shared: Shared) (id: Guid) (parent: Guid) (position: int) : Result<Shared, Rejection> =
    if not (isEntry shared id) then
        Error Rejection.NotInTrash
    else
        match destination shared id parent with
        | Rejection.None when position < 0 || position > slots shared id parent -> Error Rejection.InvalidPosition
        | Rejection.None ->
            let moved = place shared id parent position

            Ok
                { moved with
                    Trashed = moved.Trashed.Remove id }
        | rejection -> Error rejection

/// The item and everything under it, in ID order.
let subtree (shared: Shared) (id: Guid) =
    [ for key in shared.Nodes.Keys do
          if isWithin shared id key then
              yield key ]

/// Documents that stay and link into what would be deleted.
let dependents (shared: Shared) (id: Guid) =
    let going = subtree shared id |> Set.ofList
    let links = [ for target in going -> "larik://document/" + target.ToString("D") ]

    [ for KeyValue(document, source) in shared.Bodies do
          if
              not (going.Contains document)
              && links |> List.exists (fun link -> source.Contains(link, StringComparison.OrdinalIgnoreCase))
          then
              yield document ]

/// Forgets a Trash entry and its subtree. Operation and revision IDs stay as deletion markers.
let purge (shared: Shared) (id: Guid) : Result<Shared, Rejection> =
    if not (isEntry shared id) then
        Error Rejection.NotInTrash
    else
        let going = subtree shared id
        // Close the gap in Trash before the subtree goes.
        let last = place shared id shared.TrashId (childCount shared shared.TrashId - 1)

        let without (map: Map<Guid, 'a>) =
            going |> List.fold (fun (result: Map<Guid, 'a>) key -> result.Remove key) map

        Ok
            { last with
                Nodes = without last.Nodes
                Bodies = without last.Bodies
                Revisions = without last.Revisions
                Trashed = without last.Trashed }
