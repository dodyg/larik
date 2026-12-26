/// Validation (decide) is separate from deterministic application (apply).
module internal Larik.Core.Decisions

open System
open System.Collections.Generic
open System.Text.Json
open Larik.Contracts
open Larik.Core.Structure

let batchDigest (batch: EventBatch) =
    Replacements.digest (JsonSerializer.SerializeToUtf8Bytes(batch, LarikJson.Default.EventBatch))

let private isTaken (shared: Shared) (id: Guid) =
    List.contains id shared.Roots || shared.Nodes.ContainsKey id

let private checkNewNode (shared: Shared) (nodeId: Guid) (parentId: Guid) (kind: string) (title: string) =
    let parent = shared.Nodes.TryFind parentId

    if nodeId = Guid.Empty then
        Rejection.EmptyIdentity
    elif isTaken shared nodeId then
        Rejection.DuplicateNode
    elif not (isTaken shared parentId) then
        Rejection.UnknownParent
    elif parent |> Option.exists (fun node -> node.Kind <> NodeKinds.Folder) then
        Rejection.ParentNotFolder
    elif Tree.isInTrash shared parentId then
        Rejection.ParentNotWritable
    elif kind <> NodeKinds.Folder && kind <> NodeKinds.Document then
        Rejection.UnknownKind
    elif not (isWellFormed title) then
        Rejection.InvalidText
    else
        Rejection.None

let private checkProject (shared: Shared) (name: string) (manuscript: Guid) (research: Guid) (trash: Guid) =
    if not shared.Roots.IsEmpty || shared.Version <> 0L then
        Rejection.ProjectExists
    elif manuscript = Guid.Empty || research = Guid.Empty || trash = Guid.Empty then
        Rejection.EmptyIdentity
    elif manuscript = research || manuscript = trash || research = trash then
        Rejection.DuplicateNode
    elif not (isWellFormed name) || String.IsNullOrWhiteSpace name then
        Rejection.InvalidText
    else
        Rejection.None

let private replicaSequence (shared: Shared) (replica: Guid) =
    shared.ReplicaSequences |> Map.tryFind replica |> Option.defaultValue 0L

/// The fields that every command carries.
[<Struct>]
type Header =
    { Schema: int
      ProjectId: Guid
      OperationId: Guid
      ActorId: Guid
      ReplicaId: Guid
      Timestamp: DateTimeOffset
      ExpectedVersion: int64 }

let private admit (shared: Shared) (header: Header) (permitted: bool) =
    if header.Schema <> ContractVersion.Current then
        Rejection.UnsupportedSchema
    elif header.ProjectId <> shared.ProjectId then
        Rejection.WrongProject
    elif header.OperationId = Guid.Empty || header.ActorId = Guid.Empty || header.ReplicaId = Guid.Empty then
        Rejection.EmptyIdentity
    elif not permitted then
        Rejection.NotPermitted
    elif shared.Operations.ContainsKey header.OperationId then
        Rejection.DuplicateOperation
    elif header.ExpectedVersion <> shared.Version then
        Rejection.StaleVersion
    elif
        not (Rules.canAdvance shared.Version)
        || not (Rules.canAdvance (replicaSequence shared header.ReplicaId))
    then
        Rejection.CounterExhausted
    else
        Rejection.None

let private accept (shared: Shared) (header: Header) (change: ProjectEvent) (bases: Guid array) =
    Ok(
        EventBatch(
            ContractVersion.Current,
            header.OperationId,
            header.ProjectId,
            header.ActorId,
            header.ReplicaId,
            header.Timestamp,
            shared.Version,
            Rules.nextVersion shared.Version,
            [| change |],
            Rules.nextVersion (replicaSequence shared header.ReplicaId),
            bases
        )
    )

let private withEvents (events: ProjectEvent array) (batch: EventBatch) =
    EventBatch(
        batch.SchemaVersion, batch.OperationId, batch.ProjectId, batch.ActorId, batch.ReplicaId, batch.Timestamp,
        batch.BaseVersion, batch.Sequence, events, batch.ReplicaSequence, batch.BaseRevisionIds)

let private threadSet (threads: Collections.Generic.IReadOnlyList<Guid> | null) =
    match threads with
    | null -> Set.empty
    | listed -> Set.ofSeq listed

/// A review change is accepted when it applies, which checks everything about it.
let private reviewed (shared: Shared) (header: Header) (change: ProjectEvent) =
    match accept shared header change [||] with
    | Ok batch -> Review.apply shared batch change |> Result.map (fun _ -> batch)
    | error -> error

let decideProject (shared: Shared) (header: Header) (role: ActorRole) (command: CreateProjectCommand) =
    match admit shared header (role = ActorRole.Owner) with
    | Rejection.None ->
        match checkProject shared command.Name command.ManuscriptId command.ResearchId command.TrashId with
        | Rejection.None ->
            let created = ProjectCreated(command.Name, command.ManuscriptId, command.ResearchId, command.TrashId)
            accept shared header created [||]
        | rejection -> Error rejection
    | rejection -> Error rejection

let decideNode (shared: Shared) (header: Header) (role: ActorRole) (command: CreateNodeCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        match checkNewNode shared command.NodeId command.ParentId command.Kind command.Title with
        | Rejection.None ->
            let position = Tree.childCount shared command.ParentId

            let created =
                NodeCreated(command.NodeId, command.ParentId, position, command.Kind, command.Title)

            accept shared header created [||]
        | rejection -> Error rejection
    | rejection -> Error rejection

let decideBody (shared: Shared) (header: Header) (role: ActorRole) (command: ReplaceBodyCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        let current = currentRevision shared command.NodeId

        match checkBody shared command.NodeId command.Source, checkRevision shared command.RevisionId with
        | Rejection.None, Rejection.None when command.BaseRevisionId = current ->
            // The first body is stored in full, later ones as a replacement when that is smaller.
            let change: ProjectEvent =
                let edit =
                    shared.Bodies.TryFind command.NodeId
                    |> Option.bind (fun source -> Replacements.tryDiff source command.Source)

                match edit with
                | Some replacement ->
                    BodyEdited(
                        command.NodeId,
                        command.RevisionId,
                        [| replacement |],
                        Replacements.textDigest command.Source
                    )
                | None -> BodyReplaced(command.NodeId, command.Source, command.RevisionId)

            accept shared header change [| current |]
        | Rejection.None, Rejection.None -> Error Rejection.StaleRevision
        | Rejection.None, rejection -> Error rejection
        | rejection, _ -> Error rejection
    | rejection -> Error rejection

let decideRename (shared: Shared) (header: Header) (role: ActorRole) (command: RenameNodeCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        match shared.Nodes.TryFind command.NodeId with
        | _ when List.contains command.NodeId shared.Roots -> Error Rejection.SystemArea
        | None -> Error Rejection.UnknownNode
        | Some _ when not (isWellFormed command.Title) -> Error Rejection.InvalidText
        | Some _ when Tree.isInTrash shared command.NodeId -> Error Rejection.AlreadyInTrash
        | Some node -> accept shared header (NodeRenamed(command.NodeId, command.Title, node.Title)) [||]
    | rejection -> Error rejection

let decideMove (shared: Shared) (header: Header) (role: ActorRole) (command: MoveNodeCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        match Tree.move shared command.NodeId command.ParentId command.Position with
        | Ok _ when
            not command.ConfirmedForPublication
            && Tree.leavesResearch shared command.NodeId command.ParentId
            ->
            Error Rejection.NotConfirmed
        | Ok _ ->
            let node = shared.Nodes[command.NodeId]

            let moved =
                NodeMoved(command.NodeId, node.ParentId, node.Position, command.ParentId, command.Position)

            accept shared header moved [||]
        | Error rejection -> Error rejection
    | rejection -> Error rejection

let decideTrash (shared: Shared) (header: Header) (role: ActorRole) (command: TrashNodeCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        match Tree.trash shared command.NodeId header.Timestamp with
        | Ok next ->
            let before = shared.Nodes[command.NodeId]

            let trashed =
                NodeTrashed(
                    command.NodeId,
                    before.ParentId,
                    before.Position,
                    shared.TrashId,
                    next.Nodes[command.NodeId].Position,
                    header.Timestamp
                )

            accept shared header trashed [||]
        | Error rejection -> Error rejection
    | rejection -> Error rejection

let decideRestore (shared: Shared) (header: Header) (role: ActorRole) (command: RestoreNodeCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        match Tree.restoreTarget shared command.NodeId command.DestinationId with
        | Ok(parent, position) ->
            let restored =
                NodeRestored(command.NodeId, shared.TrashId, shared.Nodes[command.NodeId].Position, parent, position)

            accept shared header restored [||]
        | Error rejection -> Error rejection
    | rejection -> Error rejection

/// The host has checked that the cut keeps private Markdown private.
let decideSplit (shared: Shared) (header: Header) (role: ActorRole) (command: SplitCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        match shared.Nodes.TryFind command.NodeId with
        | None -> Error Rejection.UnknownNode
        | Some node ->
            let whole = source shared command.NodeId
            let current = currentRevision shared command.NodeId

            if command.BaseRevisionId <> current then
                Error Rejection.StaleRevision
            elif command.RevisionId = command.NewRevisionId then
                Error Rejection.DuplicateRevision
            // Only here, so that replay does not depend on the Unicode tables of the runtime.
            elif
                not (canCut whole command.Offset)
                || not (Array.contains command.Offset (Globalization.StringInfo.ParseCombiningCharacters whole))
            then
                Error Rejection.InvalidBoundary
            elif anchored shared command.NodeId then
                Error Rejection.LinksWouldBreak
            else
                let change =
                    DocumentSplit(
                        command.NodeId, command.NewNodeId, node.ParentId, node.Position + 1, command.Title,
                        command.Offset, command.RevisionId, command.NewRevisionId,
                        Replacements.textDigest (whole.Substring(0, command.Offset)),
                        Replacements.textDigest (whole.Substring command.Offset))

                split shared [ current; Guid.Empty ] change
                |> Result.bind (fun _ -> accept shared header change [| current; Guid.Empty |])
    | rejection -> Error rejection

let decideMerge (shared: Shared) (header: Header) (role: ActorRole) (command: MergeCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        match adjacent shared command.NodeId command.SecondId with
        | Error rejection -> Error rejection
        | Ok(_, second) ->
            let current = currentRevision shared command.NodeId

            if
                command.BaseRevisionId <> current
                || command.SecondBaseRevisionId <> currentRevision shared command.SecondId
            then
                Error Rejection.StaleRevision
            elif linked shared command.SecondId then
                Error Rejection.LinksWouldBreak
            else
                match Tree.trash shared command.SecondId header.Timestamp with
                | Error rejection -> Error rejection
                | Ok trashed ->
                    let head = source shared command.NodeId

                    let change =
                        DocumentsMerged(
                            command.NodeId, command.SecondId, second.ParentId, second.Position, shared.TrashId,
                            trashed.Nodes[command.SecondId].Position, head.Length, command.RevisionId,
                            Replacements.textDigest (head + source shared command.SecondId), header.Timestamp)

                    merge shared [ current ] change
                    |> Result.bind (fun _ -> accept shared header change [| current |])
    | rejection -> Error rejection

let decideOpenThread (shared: Shared) (header: Header) (role: ActorRole) (command: OpenThreadCommand) =
    match admit shared header (Rules.mayComment role) with
    | Rejection.None ->
        let text = source shared command.DocumentId

        match checkBody shared command.DocumentId text, Review.checkRange text command.Start command.Length with
        | Rejection.None, Rejection.None when not (Review.onGraphemes text command.Start command.Length) ->
            Error Rejection.InvalidBoundary
        | Rejection.None, Rejection.None ->
            let excerpt, prefix, suffix = Review.passage text command.Start command.Length

            let change =
                ThreadOpened(
                    command.ThreadId, command.CommentId, command.DocumentId, command.Start, command.Length,
                    currentRevision shared command.DocumentId, excerpt, prefix, suffix, command.Body,
                    (if command.AssignToSelf then header.ActorId else Guid.Empty))

            reviewed shared header change
        | Rejection.None, rejection -> Error rejection
        | rejection, _ -> Error rejection
    | rejection -> Error rejection

let decideReply (shared: Shared) (header: Header) (role: ActorRole) (command: ReplyCommand) =
    match admit shared header (Rules.mayComment role) with
    | Rejection.None ->
        reviewed shared header (ThreadReplied(command.ThreadId, command.CommentId, command.Body))
    | rejection -> Error rejection

/// Resolving, assigning and reattaching are for editors, and for whoever opened the thread.
let private managing (shared: Shared) (header: Header) (role: ActorRole) (threadId: Guid) =
    let opened =
        shared.Threads.TryFind threadId
        |> Option.exists (fun thread -> thread.Comments.Head.AuthorId = header.ActorId)

    admit shared header (Rules.mayEdit role || (Rules.mayComment role && opened))

let decideTraits (shared: Shared) (header: Header) (role: ActorRole) (command: SetThreadTraitsCommand) =
    match managing shared header role command.ThreadId with
    | Rejection.None ->
        reviewed
            shared
            header
            (ThreadTraitsSet(
                command.ThreadId, command.Priority, command.OwnerId, command.Mentions, command.Links,
                command.Attachments))
    | rejection -> Error rejection

let decideSuggest (shared: Shared) (header: Header) (role: ActorRole) (command: SuggestCommand) =
    match admit shared header (Rules.maySuggest role) with
    | Rejection.None ->
        let text = source shared command.DocumentId

        match checkBody shared command.DocumentId text, Review.checkRange text command.Start command.Length with
        | Rejection.None, Rejection.None when
            command.Length = 0 || not (Review.onGraphemes text command.Start command.Length)
            ->
            Error Rejection.InvalidBoundary
        | Rejection.None, Rejection.None ->
            let excerpt, prefix, suffix = Review.passage text command.Start command.Length

            let opened: ProjectEvent =
                ThreadOpened(
                    command.ThreadId, command.CommentId, command.DocumentId, command.Start, command.Length,
                    currentRevision shared command.DocumentId, excerpt, prefix, suffix, command.Body, Guid.Empty)

            let made: ProjectEvent =
                SuggestionMade(command.ThreadId, command.SuggestionId, command.Replacement)

            accept shared header opened [||]
            |> Result.map (withEvents [| opened; made |])
        | Rejection.None, rejection -> Error rejection
        | rejection, _ -> Error rejection
    | rejection -> Error rejection

let decideResolve (shared: Shared) (header: Header) (role: ActorRole) (command: ResolveThreadCommand) =
    match managing shared header role command.ThreadId with
    | Rejection.None -> reviewed shared header (ThreadResolved(command.ThreadId, command.Resolved))
    | rejection -> Error rejection

let decideAssign (shared: Shared) (header: Header) (role: ActorRole) (command: AssignThreadCommand) =
    match managing shared header role command.ThreadId with
    | Rejection.None ->
        let assignee = if command.ToSelf then header.ActorId else Guid.Empty
        reviewed shared header (ThreadAssigned(command.ThreadId, assignee))
    | rejection -> Error rejection

let decideReattach (shared: Shared) (header: Header) (role: ActorRole) (command: ReattachThreadCommand) =
    match managing shared header role command.ThreadId with
    | Rejection.None ->
        let text = source shared command.DocumentId

        match checkBody shared command.DocumentId text, Review.checkRange text command.Start command.Length with
        | Rejection.None, Rejection.None when not (Review.onGraphemes text command.Start command.Length) ->
            Error Rejection.InvalidBoundary
        | Rejection.None, Rejection.None ->
            let excerpt, prefix, suffix = Review.passage text command.Start command.Length

            let change =
                ThreadReattached(
                    command.ThreadId, command.DocumentId, command.Start, command.Length, excerpt, prefix, suffix)

            reviewed shared header change
        | Rejection.None, rejection -> Error rejection
        | rejection, _ -> Error rejection
    | rejection -> Error rejection

let private validDetails (details: NodeDetails) =
    not (isNull (box details))
    && isWellFormed details.Synopsis
    && isWellFormed details.Status
    && details.Synopsis.Length <= 4096
    && details.Status.Length <= 64
    && details.Target >= 0

let private checkDetails (shared: Shared) (nodeId: Guid) (details: NodeDetails) =
    if List.contains nodeId shared.Roots then Rejection.SystemArea
    elif not (shared.Nodes.ContainsKey nodeId) then Rejection.UnknownNode
    elif not (validDetails details) then Rejection.InvalidText
    elif Tree.isInTrash shared nodeId then Rejection.AlreadyInTrash
    else Rejection.None

let decideDetails (shared: Shared) (header: Header) (role: ActorRole) (command: SetDetailsCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        match checkDetails shared command.NodeId command.Details with
        | Rejection.None ->
            let change =
                NodeDetailsChanged(command.NodeId, command.Details, shared.Nodes[command.NodeId].Details)

            accept shared header change [||]
        | rejection -> Error rejection
    | rejection -> Error rejection

let private cataloguing (shared: Shared) (header: Header) (role: ActorRole) (change: ProjectEvent) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        Library.apply shared change |> Result.bind (fun _ -> accept shared header change [||])
    | rejection -> Error rejection

let decideAssetFolder (shared: Shared) (header: Header) (role: ActorRole) (command: AddAssetFolderCommand) =
    cataloguing shared header role (AssetFolderAdded command.Folder)

let decideAddAsset (shared: Shared) (header: Header) (role: ActorRole) (command: AddAssetCommand) =
    cataloguing shared header role (AssetAdded command.Asset)

let decideDescribeAsset (shared: Shared) (header: Header) (role: ActorRole) (command: DescribeAssetCommand) =
    cataloguing shared header role (AssetDescribed command.Asset)

let decideRemoveAsset (shared: Shared) (header: Header) (role: ActorRole) (command: RemoveAssetCommand) =
    cataloguing shared header role (AssetRemoved command.AssetId)

let decideModuleData (shared: Shared) (header: Header) (role: ActorRole) (command: StoreModuleDataCommand) =
    cataloguing shared header role (ModuleDataStored command.Data)

let private sameData (first: IReadOnlyList<ModuleData> | null) (second: IReadOnlyList<ModuleData> | null) =
    let listed (data: IReadOnlyList<ModuleData> | null) =
        match data with
        | null -> []
        | values -> List.ofSeq values

    listed first = listed second

/// A named draft holds exactly what the document held when it was named.
let private keep (shared: Shared) (kept: NamedRevision) =
    match checkBody shared kept.NodeId kept.Source with
    | Rejection.None ->
        if kept.SnapshotId = Guid.Empty then
            Error Rejection.EmptyIdentity
        elif shared.Named.ContainsKey kept.SnapshotId then
            Error Rejection.DuplicateRevision
        elif String.IsNullOrWhiteSpace kept.Name || kept.Name.Length > 200 || not (isWellFormed kept.Name) then
            Error Rejection.InvalidText
        elif
            kept.Source <> source shared kept.NodeId
            || not (sameData kept.Data (Library.moduleDataOf shared kept.NodeId))
        then
            Error Rejection.StaleRevision
        else
            Ok
                { shared with
                    Named = shared.Named.Add(kept.SnapshotId, kept) }
    | rejection -> Error rejection

let private kept (shared: Shared) (header: Header) (node: Guid) (snapshot: Guid) (name: string) =
    NamedRevision(snapshot, node, name, header.Timestamp, source shared node, Library.moduleDataOf shared node)

let decideName (shared: Shared) (header: Header) (role: ActorRole) (command: NameRevisionCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        let draft = kept shared header command.NodeId command.SnapshotId command.Name

        keep shared draft
        |> Result.bind (fun _ -> accept shared header (RevisionNamed draft) [||])
    | rejection -> Error rejection

/// What modules kept with the draft that is brought back, or null when nothing changes for them.
let private restoredData (shared: Shared) (command: ReplaceKeepingCommand) =
    let kept (data: IReadOnlyList<ModuleData> | null) : Result<IReadOnlyList<ModuleData> | null, Rejection> = Ok data

    if command.RestoredId = Guid.Empty then
        kept null
    else
        match shared.Named.TryFind command.RestoredId with
        | Some draft when draft.NodeId = command.NodeId && draft.Source = command.Source ->
            if sameData draft.Data (Library.moduleDataOf shared command.NodeId) then
                kept null
            else
                match draft.Data with
                | null -> kept [||]
                | data -> kept data
        | _ -> Error Rejection.UnknownRevision

/// Puts back what modules kept for a document, older schemas included.
let private bringBack (node: Guid) (restored: IReadOnlyList<ModuleData> | null) (shared: Shared) =
    match restored with
    | null -> Ok shared
    | data when data |> Seq.exists (fun value -> isNull (box value) || value.OwnerId <> node) -> Error Rejection.UnknownNode
    | data ->
        match data |> Seq.map (Library.checkModuleData shared) |> Seq.tryFind (fun found -> found <> Rejection.None) with
        | Some rejection -> Error rejection
        | None ->
            let others = shared.ModuleData |> Map.filter (fun _ value -> value.OwnerId <> node)

            Ok
                { shared with
                    ModuleData = data |> Seq.fold (fun all value -> all.Add(Library.moduleKey value, value)) others }

let decideReplaceKeeping (shared: Shared) (header: Header) (role: ActorRole) (command: ReplaceKeepingCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        let current = currentRevision shared command.NodeId

        if command.BaseRevisionId <> current then
            Error Rejection.StaleRevision
        else
            match checkBody shared command.NodeId command.Source, checkRevision shared command.RevisionId with
            | Rejection.None, Rejection.None ->
                let draft = kept shared header command.NodeId command.SnapshotId command.Name

                keep shared draft
                |> Result.bind (fun _ -> restoredData shared command)
                |> Result.bind (fun data ->
                    accept
                        shared
                        header
                        (TextReplacedKeeping(command.NodeId, command.RevisionId, command.Source, draft, data))
                        [| current |])
            | Rejection.None, rejection
            | rejection, _ -> Error rejection
    | rejection -> Error rejection

/// Only an owner deletes for good, after seeing what still links there.
let decidePurge (shared: Shared) (header: Header) (role: ActorRole) (command: PurgeNodeCommand) =
    match admit shared header (role = ActorRole.Owner) with
    | Rejection.None ->
        if not (shared.Trashed.ContainsKey command.NodeId) then
            Error Rejection.NotInTrash
        elif not command.Confirmed then
            Error Rejection.NotConfirmed
        elif
            Set.ofSeq command.Dependents <> Set.ofList (Tree.dependents shared command.NodeId)
            || threadSet command.Threads <> Set.ofList (Review.on shared (Tree.subtree shared command.NodeId))
        then
            Error Rejection.DependentsChanged
        else
            let purged =
                NodePurged(
                    command.NodeId,
                    shared.TrashId,
                    shared.Nodes[command.NodeId].Position,
                    Array.ofList (Tree.subtree shared command.NodeId),
                    Array.ofList (Review.on shared (Tree.subtree shared command.NodeId))
                )

            accept shared header purged [||]
    | rejection -> Error rejection

let private isAt (shared: Shared) (id: Guid) (parent: Guid) (position: int) =
    match shared.Nodes.TryFind id with
    | Some node -> node.ParentId = parent && node.Position = position
    | None -> false

/// Applies one event. `bases` holds the base revisions not yet consumed; version 1 has none.
let private evolve (schema: int) (shared: Shared, bases: Guid list) (event: ProjectEvent) =
    match event with
    | :? ProjectCreated as created when schema > 1 ->
        match
            checkProject shared created.Name created.ManuscriptId created.ResearchId created.TrashId
        with
        | Rejection.None ->
            Ok(
                { shared with
                    RootId = created.ManuscriptId
                    Roots = [ created.ManuscriptId; created.ResearchId; created.TrashId ]
                    TrashId = created.TrashId
                    Name = created.Name },
                bases
            )
        | rejection -> Error rejection
    | :? NodeCreated as created ->
        match checkNewNode shared created.NodeId created.ParentId created.NodeKind created.Title with
        | Rejection.None when created.Position = Tree.childCount shared created.ParentId ->
            let node =
                { Id = created.NodeId
                  ParentId = created.ParentId
                  Position = created.Position
                  Kind = created.NodeKind
                  Title = created.Title
                  TitleStamp = Guid.Empty
                  PlaceStamp = Guid.Empty
                  Details = NodeDetails.None }

            Ok(
                { shared with
                    Nodes = shared.Nodes.Add(node.Id, node) },
                bases
            )
        | Rejection.None -> Error Rejection.SequenceGap
        | rejection -> Error rejection
    | :? BodyReplaced as replaced when schema = 1 ->
        match checkBody shared replaced.NodeId replaced.Source with
        | Rejection.None ->
            Ok(
                { shared with
                    Bodies = shared.Bodies.Add(replaced.NodeId, replaced.Source) },
                bases
            )
        | rejection -> Error rejection
    | :? BodyReplaced as replaced -> revise shared bases replaced.NodeId replaced.RevisionId replaced.Source
    | :? BodyEdited as edited when schema > 1 ->
        let current =
            shared.Bodies.TryFind edited.NodeId |> Option.defaultValue ""

        match Replacements.tryApply current edited.Replacements with
        | Some source when Replacements.textDigest source = edited.Sha256 ->
            revise shared bases edited.NodeId edited.RevisionId source
        | _ -> Error Rejection.StaleRevision
    | :? NodeRenamed as renamed when schema > 1 ->
        match shared.Nodes.TryFind renamed.NodeId with
        | Some node when node.Title = renamed.PreviousTitle && isWellFormed renamed.Title ->
            Ok(
                { shared with
                    Nodes = shared.Nodes.Add(node.Id, { node with Title = renamed.Title }) },
                bases
            )
        | _ -> Error Rejection.StaleRevision
    | :? NodeMoved as moved when schema > 1 ->
        if not (isAt shared moved.NodeId moved.FromParentId moved.FromPosition) then
            Error Rejection.StaleRevision
        else
            Tree.move shared moved.NodeId moved.ParentId moved.Position
            |> Result.map (fun next -> next, bases)
    | :? NodeTrashed as trashed when schema > 1 ->
        if
            not (isAt shared trashed.NodeId trashed.FromParentId trashed.FromPosition)
            || trashed.TrashId <> shared.TrashId
        then
            Error Rejection.StaleRevision
        else
            Tree.trash shared trashed.NodeId trashed.DeletedAt
            |> Result.map (fun next -> next, bases)
    | :? NodeRestored as restored when schema > 1 ->
        if not (isAt shared restored.NodeId restored.TrashId restored.FromPosition) then
            Error Rejection.StaleRevision
        else
            Tree.restore shared restored.NodeId restored.ParentId restored.Position
            |> Result.map (fun next -> next, bases)
    | :? NodePurged as purged when schema > 1 ->
        if
            not (isAt shared purged.NodeId purged.TrashId purged.FromPosition)
            || Set.ofSeq purged.Removed <> Set.ofList (Tree.subtree shared purged.NodeId)
            || threadSet purged.Threads <> Set.ofList (Review.on shared (Tree.subtree shared purged.NodeId))
        then
            Error Rejection.StaleRevision
        else
            let gone = threadSet purged.Threads

            Tree.purge shared purged.NodeId
            |> Result.map (fun next ->
                let removed = Set.ofSeq purged.Removed

                { next with
                    Threads = next.Threads |> Map.filter (fun id _ -> not (gone.Contains id))
                    Named = next.Named |> Map.filter (fun _ draft -> not (removed.Contains draft.NodeId))
                    ModuleData = next.ModuleData |> Map.filter (fun _ data -> not (removed.Contains data.OwnerId)) },
                bases)
    | :? RevisionNamed as named when schema > 1 ->
        keep shared named.Revision |> Result.map (fun next -> next, bases)
    | :? TextReplacedKeeping as replaced when schema > 1 && replaced.Kept.NodeId = replaced.NodeId ->
        keep shared replaced.Kept
        |> Result.bind (bringBack replaced.NodeId replaced.Data)
        |> Result.bind (fun next -> revise next bases replaced.NodeId replaced.RevisionId replaced.Source)
    | :? NodeDetailsChanged as changed when schema > 1 ->
        match checkDetails shared changed.NodeId changed.Details with
        | Rejection.None when shared.Nodes[changed.NodeId].Details.Equals changed.Previous ->
            let node = shared.Nodes[changed.NodeId]

            Ok(
                { shared with
                    Nodes = shared.Nodes.Add(node.Id, { node with Details = changed.Details }) },
                bases
            )
        | Rejection.None -> Error Rejection.StaleRevision
        | rejection -> Error rejection
    | :? DocumentSplit as cut when schema > 1 -> split shared bases cut
    | :? DocumentsMerged as joined when schema > 1 -> merge shared bases joined
    | :? DocumentsUnmerged as parted when schema > 1 -> unmerge shared bases parted
    | _ -> Error Rejection.UnknownEvent

/// Revision IDs for the texts that one operation changes, the same whenever they are worked out again.
let private derived (operation: Guid) (index: int) =
    let bytes = Array.append (operation.ToByteArray()) (BitConverter.GetBytes index)

    // The byte order of a number must not depend on the machine.
    if not BitConverter.IsLittleEndian then
        Array.Reverse(bytes, 16, 4)

    Guid(ReadOnlySpan(Security.Cryptography.SHA256.HashData bytes, 0, 16))

/// Takes an action back or forward again, a group part by part: the events, their base revisions and
/// the state after them.
let private compensated (shared: Shared) (redo: bool) (action: HistoryAction) (operation: Guid) (at: DateTimeOffset) =
    let parts =
        match action.Change with
        | Grouped parts -> if redo then parts else List.rev parts
        | _ -> [ action ]

    let step result (index: int, part: HistoryAction) =
        result
        |> Result.bind (fun (current, events, bases) ->
            let revision = if index = 0 then operation else derived operation index

            Undo.compensation current redo part revision at
            |> Result.bind (fun event ->
                let known =
                    match event with
                    | :? DocumentsMerged
                    | :? DocumentsUnmerged
                    | :? BodyEdited -> [ currentRevision current part.NodeId ]
                    | _ -> []

                evolve ContractVersion.Current (current, known) event
                |> Result.map (fun (next, _) ->
                    Undo.settlePart (Review.follow current next event) redo part, event :: events, List.rev known @ bases)))

    List.indexed parts
    |> List.fold step (Ok(shared, [], []))
    |> Result.map (fun (next, events, bases) -> Undo.settle next redo action, List.rev events, List.rev bases)

/// Why an action cannot be compensated now, with a revision ID that no text has.
let obstacle (shared: Shared) (redo: bool) (action: HistoryAction) =
    match compensated shared redo action (derived action.Id Int32.MinValue) DateTimeOffset.UnixEpoch with
    | Ok _ -> Rejection.None
    | Error rejection -> rejection

/// Undo and redo are new batches: a marker and the events that reverse or repeat the action.
let decideHistory
    (shared: Shared)
    (header: Header)
    (role: ActorRole)
    (redo: bool)
    (actionId: Guid)
    (confirmed: bool)
    =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        match Undo.find shared redo actionId with
        | None -> Error Rejection.UnknownAction
        | Some action ->
            compensated shared redo action header.OperationId header.Timestamp
            |> Result.bind (fun (_, events, bases) ->
                let exposes (event: ProjectEvent) =
                    match event with
                    | :? NodeMoved as moved -> Tree.leavesResearch shared moved.NodeId moved.ParentId
                    | _ -> false

                if not confirmed && List.exists exposes events then
                    Error Rejection.NotConfirmed
                else
                    let marker: ProjectEvent =
                        if redo then ActionRedone actionId else ActionUndone actionId

                    accept shared header marker (Array.ofList bases)
                    |> Result.map (withEvents (Array.ofList (marker :: events))))
    | rejection -> Error rejection

let private sameEvent (expected: ProjectEvent) (actual: ProjectEvent) =
    match expected, actual with
    // A list in a record is compared by reference.
    | (:? BodyEdited as a), (:? BodyEdited as b) ->
        a.NodeId = b.NodeId
        && a.RevisionId = b.RevisionId
        && a.Sha256 = b.Sha256
        && Seq.length a.Replacements = Seq.length b.Replacements
        && Seq.forall2 (fun (x: TextReplacement) (y: TextReplacement) -> x.Equals y) a.Replacements b.Replacements
    | _ -> expected.Equals actual

/// An undo or redo batch must hold exactly what the history calls for.
let private replayHistory (shared: Shared) (batch: EventBatch) (redo: bool) (actionId: Guid) =
    let found =
        match batch.BaseRevisionIds with
        | null -> []
        | ids -> List.ofSeq ids

    match Undo.find shared redo actionId with
    | None -> Error Rejection.UnknownAction
    | Some action ->
        match compensated shared redo action batch.OperationId batch.Timestamp with
        | Error rejection -> Error rejection
        | Ok(_, events, _) when batch.Events.Count <> events.Length + 1 -> Error Rejection.UnknownEvent
        | Ok(next, events, bases) when
            bases = found && Seq.forall2 sameEvent events (Seq.skip 1 batch.Events)
            ->
            Ok(next, [])
        | Ok _ -> Error Rejection.StaleRevision

/// A group is one action, whose parts are its events.
let private applyGroup (shared: Shared) (batch: EventBatch) (title: string) (bases: Guid list) =
    let step result (event: ProjectEvent) =
        result
        |> Result.bind (fun (current, rest, parts) ->
            match event with
            | :? SuggestionDecided ->
                Review.apply current batch event |> Result.map (fun next -> next, rest, parts)
            | _ ->

            evolve batch.SchemaVersion (current, rest) event
            |> Result.bind (fun (next, unused) ->
                match Undo.part current next batch.OperationId event with
                | Some part -> Ok(Undo.stampPart (Review.follow current next event) part, unused, part :: parts)
                | None -> Error Rejection.UnknownEvent))

    if batch.Events.Count < 2 then
        Error Rejection.UnknownEvent
    elif not (isWellFormed title) || String.IsNullOrWhiteSpace title then
        Error Rejection.InvalidText
    else
        Seq.skip 1 batch.Events
        |> Seq.fold step (Ok(shared, bases, []))
        |> Result.map (fun (next, unused, parts) -> Undo.group next batch.OperationId title (List.rev parts), unused)

/// Applies a whole batch or nothing. Never runs command handlers or checks permissions.
let apply (shared: Shared) (batch: EventBatch) : Result<Shared, Rejection> =
    let schema = batch.SchemaVersion

    if schema < 1 || schema > ContractVersion.Current || schema < shared.Schema then
        Error Rejection.UnsupportedSchema
    elif batch.ProjectId <> shared.ProjectId then
        Error Rejection.WrongProject
    elif shared.Operations.ContainsKey batch.OperationId then
        Error Rejection.DuplicateOperation
    elif batch.BaseVersion <> shared.Version || batch.Sequence - 1L <> shared.Version then
        Error Rejection.SequenceGap
    elif schema > 1 && batch.ReplicaSequence - 1L <> replicaSequence shared batch.ReplicaId then
        Error Rejection.SequenceGap
    elif Seq.isEmpty batch.Events then
        Error Rejection.UnknownEvent
    else
        let bases =
            match batch.BaseRevisionIds with
            | null -> []
            | ids -> List.ofSeq ids

        let step (current: Shared, unused) (event: ProjectEvent) =
            match event with
            | :? AssetFolderAdded
            | :? AssetAdded
            | :? AssetDescribed
            | :? AssetRemoved
            | :? SourceSaved
            | :? SourceRemoved
            | :? SpellingSet
            | :? ModuleDataStored when schema > 1 -> Library.apply current event |> Result.map (fun next -> next, unused)
            | :? ThreadOpened
            | :? ThreadReplied
            | :? ThreadResolved
            | :? ThreadAssigned
            | :? ThreadReattached
            | :? ThreadTraitsSet
            | :? SuggestionMade
            | :? SuggestionDecided when schema > 1 ->
                Review.apply current batch event |> Result.map (fun next -> next, unused)
            | _ ->
                evolve schema (current, unused) event
                |> Result.map (fun (next, rest) ->
                    Undo.record current (Review.follow current next event) batch.OperationId event, rest)

        match batch.Events[0] with
        | :? ActionUndone as undone when schema > 1 -> replayHistory shared batch false undone.ActionId
        | :? ActionRedone as redone when schema > 1 -> replayHistory shared batch true redone.ActionId
        | :? ChangesApplied as changes when schema > 1 -> applyGroup shared batch changes.Title bases
        | _ ->
            batch.Events
            |> Seq.fold (fun result event -> Result.bind (fun current -> step current event) result) (Ok(shared, bases))
        |> Result.bind (fun (next, unused) ->
            if not unused.IsEmpty then
                Error Rejection.StaleRevision
            else
                Ok
                    { next with
                        Version = batch.Sequence
                        Schema = schema
                        Operations = next.Operations.Add(batch.OperationId, batchDigest batch)
                        ReplicaSequences =
                            if schema > 1 then
                                next.ReplicaSequences.Add(batch.ReplicaId, batch.ReplicaSequence)
                            else
                                next.ReplicaSequences })

/// Everything an import adds, as one batch: the same events the single commands make, so that replay
/// needs nothing new. The batch is applied here, so it is accepted whole or not at all.
let decideImport (shared: Shared) (header: Header) (role: ActorRole) (command: ImportCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        let events = ResizeArray<ProjectEvent>()
        let bases = ResizeArray<Guid>()
        let added = Collections.Generic.Dictionary<Guid, int>()

        for asset in command.Assets do
            events.Add(AssetAdded asset)

        match command.Sources with
        | null -> ()
        | sources ->
            for source in sources do
                events.Add(SourceSaved source)

        for node in command.Nodes do
            let before =
                match added.TryGetValue node.ParentId with
                | true, count -> count
                | _ -> 0

            added[node.ParentId] <- before + 1
            let position = Tree.childCount shared node.ParentId + before
            events.Add(NodeCreated(node.NodeId, node.ParentId, position, node.NodeKind, node.Title))

            if not (String.IsNullOrEmpty node.Source) then
                events.Add(BodyReplaced(node.NodeId, node.Source, node.RevisionId))
                bases.Add Guid.Empty

            match node.Details with
            | null -> ()
            | details when details = NodeDetails.None -> ()
            | details -> events.Add(NodeDetailsChanged(node.NodeId, details, NodeDetails.None))

        let batch =
            EventBatch(
                ContractVersion.Current,
                header.OperationId,
                header.ProjectId,
                header.ActorId,
                header.ReplicaId,
                header.Timestamp,
                shared.Version,
                Rules.nextVersion shared.Version,
                events.ToArray(),
                Rules.nextVersion (replicaSequence shared header.ReplicaId),
                bases.ToArray()
            )

        apply shared batch |> Result.map (fun _ -> batch)
    | rejection -> Error rejection

/// Cuts at the middle one first and then each half, so that a long text is not copied once per part.
let rec private cuts (nodeId: Guid) (start: int) (parts: SplitPart list) =
    match parts with
    | [] -> []
    | _ ->
        let before, rest = List.splitAt (parts.Length / 2) parts
        let middle = rest.Head

        (nodeId, middle.Offset - start, middle)
        :: cuts nodeId start before
        @ cuts middle.NodeId middle.Offset rest.Tail

/// Several changes as one batch, each decided by the rules of the single command against what the
/// ones before it left. The batch is applied here, so it is accepted whole or not at all.
let decideChanges (shared: Shared) (header: Header) (role: ActorRole) (command: ApplyChangesCommand) =
    let mutable revisions = 0

    let revision () =
        revisions <- revisions + 1
        derived header.OperationId revisions

    let schema, operation, project = header.Schema, header.OperationId, header.ProjectId
    let actor, replica, time, version = header.ActorId, header.ReplicaId, header.Timestamp, header.ExpectedVersion

    let expand (change: ProjectChange) : (Shared -> Result<EventBatch, Rejection>) list =
        match change with
        | :? AddItemChange as add ->
            [ fun current ->
                  decideNode current header role (
                      CreateNodeCommand(
                          schema, operation, project, actor, replica, time, version, add.NodeId, add.ParentId, add.NodeKind,
                          add.Title)) ]
        | :? SplitDocumentChange as cut ->
            [ for nodeId, offset, part in cuts cut.NodeId 0 (List.ofSeq cut.Parts) ->
                  fun current ->
                      decideSplit current header role (
                          SplitCommand(
                              schema, operation, project, actor, replica, time, version, nodeId, offset, part.NodeId,
                              part.Title, revision (), revision (), currentRevision current nodeId)) ]
        | :? ReplaceTextChange as text ->
            [ fun current ->
                  decideBody current header role (
                      ReplaceBodyCommand(
                          schema, operation, project, actor, replica, time, version, text.NodeId, text.Source, revision (),
                          currentRevision current text.NodeId)) ]
        | :? RenameItemChange as rename ->
            [ fun current ->
                  decideRename current header role (
                      RenameNodeCommand(
                          schema, operation, project, actor, replica, time, version, rename.NodeId, rename.Title)) ]
        | :? MoveItemChange as move ->
            [ fun current ->
                  decideMove current header role (
                      MoveNodeCommand(
                          schema, operation, project, actor, replica, time, version, move.NodeId, move.ParentId,
                          move.Position, command.ConfirmedForPublication)) ]
        | :? TrashItemChange as trash ->
            [ fun current ->
                  decideTrash current header role (
                      TrashNodeCommand(schema, operation, project, actor, replica, time, version, trash.NodeId)) ]
        | _ -> [ fun _ -> Error Rejection.UnknownEvent ]

    let step result decide =
        result
        |> Result.bind (fun (current, events, bases) ->
            decide current
            |> Result.bind (fun (batch: EventBatch) ->
                let event = batch.Events[0]

                let known =
                    match batch.BaseRevisionIds with
                    | null -> []
                    | ids -> List.ofSeq ids

                evolve header.Schema (current, known) event
                |> Result.map (fun (next, _) -> next, event :: events, List.rev known @ bases)))

    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        command.Changes
        |> Seq.collect expand
        |> Seq.fold step (Ok(shared, [], []))
        |> Result.bind (fun (_, events, bases) ->
            let marker: ProjectEvent = ChangesApplied command.Title

            accept shared header marker (Array.ofList (List.rev bases))
            |> Result.map (withEvents (Array.ofList (marker :: List.rev events))))
        |> Result.bind (fun batch -> apply shared batch |> Result.map (fun _ -> batch))
    | rejection -> Error rejection

/// Adds or changes sources, all of them or none.
let decideSaveSources (shared: Shared) (header: Header) (role: ActorRole) (command: SaveSourcesCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        let events = [| for source in command.Sources -> SourceSaved source :> ProjectEvent |]

        accept shared header (SourceRemoved Guid.Empty) [||]
        |> Result.map (withEvents events)
        |> Result.bind (fun batch -> apply shared batch |> Result.map (fun _ -> batch))
    | rejection -> Error rejection

let decideRemoveSource (shared: Shared) (header: Header) (role: ActorRole) (command: RemoveSourceCommand) =
    cataloguing shared header role (SourceRemoved command.SourceId)

let decideSpelling (shared: Shared) (header: Header) (role: ActorRole) (command: SetSpellingCommand) =
    cataloguing shared header role (SpellingSet command.Settings)

/// A rejection or deferral only marks the suggestion. An acceptance changes the text and marks it in
/// one batch that undo reverses as one step.
let decideSuggestion (shared: Shared) (header: Header) (role: ActorRole) (command: DecideSuggestionCommand) =
    match admit shared header (Rules.mayEdit role) with
    | Rejection.None ->
        match shared.Threads.TryFind command.ThreadId with
        | None -> Error Rejection.UnknownThread
        | Some thread ->
            match thread.Suggestion with
            | Some known when known.State = SuggestionState.Pending || known.State = SuggestionState.Deferred ->
                let replacement =
                    match command.Replacement with
                    | null -> known.Replacement
                    | edited -> edited

                let decided: ProjectEvent =
                    SuggestionDecided(command.ThreadId, command.State, replacement)

                if command.State = SuggestionState.Accepted then
                    let text = source shared thread.DocumentId

                    if
                        thread.Detached
                        || command.BaseRevisionId <> currentRevision shared thread.DocumentId
                        || text.Substring(thread.Start, thread.Length) <> command.Passage
                    then
                        Error Rejection.StaleRevision
                    else
                        let next =
                            text.Substring(0, thread.Start) + replacement + text.Substring(thread.Start + thread.Length)

                        let body =
                            ReplaceBodyCommand(
                                header.Schema, header.OperationId, header.ProjectId, header.ActorId, header.ReplicaId,
                                header.Timestamp, header.ExpectedVersion, thread.DocumentId, next,
                                derived header.OperationId 1, currentRevision shared thread.DocumentId)

                        decideBody shared header role body
                        |> Result.bind (fun batch ->
                            let marker: ProjectEvent = ChangesApplied "Accept suggestion"

                            accept
                                shared
                                header
                                marker
                                (match batch.BaseRevisionIds with
                                 | null -> [||]
                                 | ids -> Array.ofSeq ids)
                            |> Result.map (withEvents [| marker; batch.Events[0]; decided |]))
                        |> Result.bind (fun batch -> apply shared batch |> Result.map (fun _ -> batch))
                else
                    reviewed shared header decided
            | Some _ -> Error Rejection.ChangedSince
            | None -> Error Rejection.UnknownThread
    | rejection -> Error rejection
