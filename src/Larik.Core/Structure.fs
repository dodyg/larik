/// Split and merge of documents, and the body revision rules they share with typing. A split puts
/// the exact rest of a text in a new sibling; a merge concatenates two siblings with nothing between
/// them and moves the second to Trash. Each reverses the other.
module internal Larik.Core.Structure

open System
open Larik.Contracts

/// Every surrogate must be paired, otherwise UTF-8 storage would silently change the text.
let isWellFormed (text: string) =
    let rec scan index =
        if index >= text.Length then true
        elif not (Char.IsSurrogate text[index]) then scan (index + 1)
        elif index + 1 < text.Length && Char.IsSurrogatePair(text[index], text[index + 1]) then scan (index + 2)
        else false

    not (isNull (box text)) && scan 0

let checkBody (shared: Shared) (nodeId: Guid) (source: string) =
    match shared.Nodes.TryFind nodeId with
    | Some node when node.Kind = NodeKinds.Document ->
        if isWellFormed source then Rejection.None else Rejection.InvalidText
    | _ -> Rejection.NotADocument

let currentRevision (shared: Shared) (nodeId: Guid) =
    shared.Revisions |> Map.tryFind nodeId |> Option.defaultValue Guid.Empty

let checkRevision (shared: Shared) (revision: Guid) =
    if revision = Guid.Empty then Rejection.EmptyIdentity
    elif shared.UsedRevisions.Contains revision then Rejection.DuplicateRevision
    else Rejection.None

/// Gives a document a new body against the next base revision of the batch.
let revise (shared: Shared) (bases: Guid list) (nodeId: Guid) (revision: Guid) (source: string) =
    match checkBody shared nodeId source, checkRevision shared revision, bases with
    | Rejection.None, Rejection.None, expected :: rest when expected = currentRevision shared nodeId ->
        Ok(
            { shared with
                Bodies = shared.Bodies.Add(nodeId, source)
                Revisions = shared.Revisions.Add(nodeId, revision)
                UsedRevisions = shared.UsedRevisions.Add revision },
            rest
        )
    | Rejection.None, Rejection.None, _ -> Error Rejection.StaleRevision
    | Rejection.None, rejection, _ -> Error rejection
    | rejection, _, _ -> Error rejection

let source (shared: Shared) (id: Guid) =
    shared.Bodies |> Map.tryFind id |> Option.defaultValue ""

let digest (shared: Shared) (id: Guid) = Replacements.textDigest (source shared id)

/// Inside the text and not between the halves of one character.
let canCut (text: string) (offset: int) =
    offset > 0 && offset < text.Length && not (Char.IsSurrogatePair(text[offset - 1], text[offset]))

let private linksTo (shared: Shared) (target: Guid) (suffix: string) =
    let link = "larik://document/" + target.ToString("D") + suffix

    shared.Bodies
    |> Map.exists (fun document text ->
        not (Tree.isInTrash shared document) && text.Contains(link, StringComparison.OrdinalIgnoreCase))

/// A link to a named place cannot follow a split, because the place is not recorded anywhere.
let anchored (shared: Shared) (id: Guid) = linksTo shared id "#"

/// A link to the second document would be left pointing into Trash.
let linked (shared: Shared) (id: Guid) = linksTo shared id ""

let private document (shared: Shared) (id: Guid) =
    match shared.Nodes.TryFind id with
    | None -> Error Rejection.UnknownNode
    | Some node when node.Kind <> NodeKinds.Document -> Error Rejection.NotADocument
    | Some _ when Tree.isInTrash shared id -> Error Rejection.AlreadyInTrash
    | Some node -> Ok node

/// The two documents to merge: the second directly follows the first under the same folder.
let adjacent (shared: Shared) (first: Guid) (second: Guid) =
    match document shared first, document shared second with
    | Ok a, Ok b when a.ParentId = b.ParentId && b.Position = a.Position + 1 -> Ok(a, b)
    | Ok _, Ok _ -> Error Rejection.NotAdjacent
    | Error rejection, _
    | _, Error rejection -> Error rejection

let split (shared: Shared) (bases: Guid list) (e: DocumentSplit) =
    match document shared e.NodeId with
    | Error rejection -> Error rejection
    | Ok node ->
        let whole = source shared e.NodeId

        if e.NewNodeId = Guid.Empty || shared.Nodes.ContainsKey e.NewNodeId || List.contains e.NewNodeId shared.Roots then
            Error Rejection.DuplicateNode
        elif e.ParentId <> node.ParentId || e.Position <> node.Position + 1 then
            Error Rejection.StaleRevision
        elif not (canCut whole e.Offset) || not (isWellFormed e.Title) then
            Error Rejection.InvalidBoundary
        else
            let head, tail = whole.Substring(0, e.Offset), whole.Substring(e.Offset)

            if Replacements.textDigest head <> e.Sha256 || Replacements.textDigest tail <> e.NewSha256 then
                Error Rejection.StaleRevision
            else
                let added =
                    { Id = e.NewNodeId
                      ParentId = node.ParentId
                      Position = Tree.childCount shared node.ParentId
                      Kind = NodeKinds.Document
                      Title = e.Title
                      TitleStamp = Guid.Empty
                      PlaceStamp = Guid.Empty
                      // The second part is in or out of the manuscript as the first is.
                      Details = NodeDetails("", node.Details.Status, 0, node.Details.Excluded) }

                let grown =
                    { shared with
                        Nodes = shared.Nodes.Add(added.Id, added) }

                let placed = Tree.place grown added.Id node.ParentId e.Position

                revise placed bases e.NodeId e.RevisionId head
                |> Result.bind (fun (next, rest) -> revise next (rest) added.Id e.NewRevisionId tail)

let merge (shared: Shared) (bases: Guid list) (e: DocumentsMerged) =
    match adjacent shared e.NodeId e.SecondId with
    | Error rejection -> Error rejection
    | Ok(_, second) ->
        let head = source shared e.NodeId
        let whole = head + source shared e.SecondId

        if
            e.ParentId <> second.ParentId
            || e.Position <> second.Position
            || e.Offset <> head.Length
            || e.TrashId <> shared.TrashId
            || Replacements.textDigest whole <> e.Sha256
        then
            Error Rejection.StaleRevision
        else
            match Tree.trash shared e.SecondId e.DeletedAt with
            | Error rejection -> Error rejection
            | Ok trashed when trashed.Nodes[e.SecondId].Position <> e.TrashPosition -> Error Rejection.StaleRevision
            | Ok trashed -> revise trashed bases e.NodeId e.RevisionId whole

let unmerge (shared: Shared) (bases: Guid list) (e: DocumentsUnmerged) =
    match document shared e.NodeId, shared.Nodes.TryFind e.SecondId with
    | Error rejection, _ -> Error rejection
    | _, None -> Error Rejection.UnknownNode
    | Ok first, Some second ->
        let whole = source shared e.NodeId

        if
            not (shared.Trashed.ContainsKey e.SecondId)
            || second.Position <> e.TrashPosition
            || e.TrashId <> shared.TrashId
            || e.ParentId <> first.ParentId
            || e.Position <> first.Position + 1
            || not (canCut whole e.Offset)
            || whole.Substring(e.Offset) <> source shared e.SecondId
            || Replacements.textDigest (whole.Substring(0, e.Offset)) <> e.Sha256
        then
            Error Rejection.StaleRevision
        else
            Tree.restore shared e.SecondId e.ParentId e.Position
            |> Result.bind (fun next -> revise next bases e.NodeId e.RevisionId (whole.Substring(0, e.Offset)))
