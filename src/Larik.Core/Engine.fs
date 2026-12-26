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

module private Checkpointing =
    let private side (nodeId: Guid) (side: Side) =
        let trashed : CheckpointTrash | null =
            match side.Trashed with
            | Some entry -> CheckpointTrash(nodeId, entry.FormerParent, entry.FormerPosition, entry.DeletedAt)
            | None -> null

        CheckpointSide(side.ParentId, side.Position, trashed)

    let rec action (undone: bool) (known: HistoryAction) : CheckpointAction =
        let (titleBefore: string | null), (titleAfter: string | null), (before: CheckpointSide | null), (after: CheckpointSide | null) =
            match known.Change with
            | Renamed(before, after) -> before, after, null, null
            | Placed(before, after) -> null, null, side known.NodeId before, side known.NodeId after
            | Created after -> null, null, null, side known.NodeId after
            | _ -> null, null, null, null

        let (detailsBefore: NodeDetails | null), (detailsAfter: NodeDetails | null) =
            match known.Change with
            | Detailed(before, after) -> before, after
            | _ -> null, null

        let join: CheckpointJoin | null =
            match known.Change with
            | Restructured join ->
                CheckpointJoin(join.SecondId, join.JoinedAfter, join.Offset, join.Joined, join.First, join.Second)
            | _ -> null

        let text: CheckpointText | null =
            match known.Change with
            | Rewritten(replacements, before, after) -> CheckpointText(Array.ofList replacements, before, after)
            | _ -> null

        let parts: System.Collections.Generic.IReadOnlyList<CheckpointAction> | null =
            match known.Change with
            | Grouped parts -> [| for part in parts -> action undone part |]
            | _ -> null

        CheckpointAction(
            known.Id, known.Name, known.NodeId, known.PreviousStamp,
            titleBefore, titleAfter, before, after, undone, join, detailsBefore, detailsAfter, text, parts)

    let private restoredSide (side: CheckpointSide) =
        { ParentId = side.ParentId
          Position = side.Position
          Trashed =
            match side.Trashed with
            | null -> None
            | entry ->
                Some
                    { FormerParent = entry.FormerParentId
                      FormerPosition = entry.FormerPosition
                      DeletedAt = entry.DeletedAt } }

    /// Null when nothing was set, so that earlier checkpoints and snapshots stay as they were.
    let details (node: Node) : NodeDetails | null =
        if node.Details.Equals NodeDetails.None then null else node.Details

    let restoredDetails (details: NodeDetails | null) =
        match details with
        | null -> NodeDetails.None
        | known -> known

    let rec restored (action: CheckpointAction) : HistoryAction =
        let change =
            match action.Parts, action.Text, action.Join, action.DetailsBefore, action.DetailsAfter with
            | NonNull parts, _, _, _, _ -> Grouped [ for part in parts -> restored part ]
            | _, NonNull text, _, _, _ -> Rewritten(List.ofSeq text.Replacements, text.Before, text.After)
            | _, _, NonNull join, _, _ ->
                Restructured
                    { SecondId = join.SecondId
                      JoinedAfter = join.JoinedAfter
                      Offset = join.Offset
                      Joined = join.Joined
                      First = join.First
                      Second = join.Second }
            | _, _, _, NonNull before, NonNull after -> Detailed(before, after)
            | _ ->
                match action.Before, action.After with
                | NonNull before, NonNull after -> Placed(restoredSide before, restoredSide after)
                | null, NonNull after -> Created(restoredSide after)
                | _ -> Renamed(string action.TitleBefore, string action.TitleAfter)

        { Id = action.ActionId
          Name = action.Name
          NodeId = action.NodeId
          PreviousStamp = action.PreviousStamp
          Change = change }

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
              Threads = Map.empty
              Assets = Map.empty
              AssetFolders = Map.empty
              Sources = Map.empty
              Spelling = None
              ModuleData = Map.empty
              Named = Map.empty
              Done = []
              Undone = []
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

    static member Decide(state: ProjectState, command: UndoCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (
            Decisions.decideHistory state.Shared header role false command.ActionId command.ConfirmedForPublication
        )

    static member Decide(state: ProjectState, command: RedoCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (
            Decisions.decideHistory state.Shared header role true command.ActionId command.ConfirmedForPublication
        )

    static member Decide(state: ProjectState, command: SplitCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideSplit state.Shared header role command)

    static member Decide(state: ProjectState, command: MergeCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideMerge state.Shared header role command)

    static member Decide(state: ProjectState, command: OpenThreadCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideOpenThread state.Shared header role command)

    static member Decide(state: ProjectState, command: ReplyCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideReply state.Shared header role command)

    static member Decide(state: ProjectState, command: ResolveThreadCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideResolve state.Shared header role command)

    static member Decide(state: ProjectState, command: AssignThreadCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideAssign state.Shared header role command)

    static member Decide(state: ProjectState, command: ReattachThreadCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideReattach state.Shared header role command)

    /// The Research root; empty for a project without one.
    static member Research(state: ProjectState) =
        match state.Shared.Roots with
        | [ _; research; _ ] -> research
        | _ -> Guid.Empty

    /// The named drafts of a document, oldest first.
    static member NamedRevisions(state: ProjectState, nodeId: Guid) : System.Collections.Generic.IReadOnlyList<NamedRevision> =
        let drafts =
            state.Shared.Named.Values
            |> Seq.filter (fun draft -> draft.NodeId = nodeId)
            |> Seq.sortBy (fun draft -> draft.At, draft.SnapshotId)
            |> Array.ofSeq

        drafts

    static member Assets(state: ProjectState) : System.Collections.Generic.IReadOnlyList<AssetRecord> =
        Array.ofSeq state.Shared.Assets.Values

    static member Sources(state: ProjectState) : System.Collections.Generic.IReadOnlyList<BibliographySource> =
        state.Shared.Sources.Values |> Seq.sortBy (fun source -> source.Key) |> Array.ofSeq :> _

    static member Spelling(state: ProjectState) : SpellingSettings =
        match state.Shared.Spelling with
        | Some settings -> settings
        | None -> SpellingSettings("en-US", [||])

    /// What a module keeps under a key, or null.
    static member ModuleData(state: ProjectState, moduleId: string, scope: string, ownerId: Guid, key: string) : ModuleData =
        match state.Shared.ModuleData.TryFind((moduleId, scope, ownerId, key)) with
        | Some data -> data
        | None -> Unchecked.defaultof<ModuleData>

    static member AssetFolders(state: ProjectState) : System.Collections.Generic.IReadOnlyList<AssetFolder> =
        Array.ofSeq state.Shared.AssetFolders.Values

    /// The documents whose current text, Trash included, names the asset.
    static member AssetUsers(state: ProjectState, assetId: Guid) : System.Collections.Generic.IReadOnlyList<Guid> =
        Array.ofList (Library.users state.Shared assetId)

    static member Trash(state: ProjectState) = state.Shared.TrashId

    /// The private review threads, in ID order.
    static member Threads(state: ProjectState) : System.Collections.Generic.IReadOnlyList<ReviewThread> =
        Array.ofList [ for thread in state.Shared.Threads.Values -> Review.publish thread ]

    /// The threads that a purge of this entry would delete, to be shown before it is confirmed.
    static member ThreadsUnder(state: ProjectState, nodeId: Guid) : System.Collections.Generic.IReadOnlyList<Guid> =
        Array.ofList (Review.on state.Shared (Tree.subtree state.Shared nodeId))

    static member Decide(state: ProjectState, command: SetThreadTraitsCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideTraits state.Shared header role command)

    static member Decide(state: ProjectState, command: SuggestCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideSuggest state.Shared header role command)

    static member Decide(state: ProjectState, command: DecideSuggestionCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideSuggestion state.Shared header role command)

    static member Decide(state: ProjectState, command: SetDetailsCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideDetails state.Shared header role command)

    static member Decide(state: ProjectState, command: AddAssetFolderCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideAssetFolder state.Shared header role command)

    static member Decide(state: ProjectState, command: SaveSourcesCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideSaveSources state.Shared header role command)

    static member Decide(state: ProjectState, command: RemoveSourceCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideRemoveSource state.Shared header role command)

    static member Decide(state: ProjectState, command: SetSpellingCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideSpelling state.Shared header role command)

    static member Decide(state: ProjectState, command: StoreModuleDataCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideModuleData state.Shared header role command)

    static member Decide(state: ProjectState, command: ImportCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideImport state.Shared header role command)

    static member Decide(state: ProjectState, command: ApplyChangesCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideChanges state.Shared header role command)

    static member Decide(state: ProjectState, command: AddAssetCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideAddAsset state.Shared header role command)

    static member Decide(state: ProjectState, command: DescribeAssetCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideDescribeAsset state.Shared header role command)

    static member Decide(state: ProjectState, command: RemoveAssetCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideRemoveAsset state.Shared header role command)

    static member Decide(state: ProjectState, command: NameRevisionCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideName state.Shared header role command)

    static member Decide(state: ProjectState, command: ReplaceKeepingCommand, role: ActorRole) =
        let header: Decisions.Header =
            { Schema = command.SchemaVersion
              ProjectId = command.ProjectId
              OperationId = command.OperationId
              ActorId = command.ActorId
              ReplicaId = command.ReplicaId
              Timestamp = command.Timestamp
              ExpectedVersion = command.ExpectedVersion }

        decision (Decisions.decideReplaceKeeping state.Shared header role command)

    /// What undo can reverse, newest first.
    static member Undoable(state: ProjectState) : System.Collections.Generic.IReadOnlyList<ProjectAction> =
        Array.ofList [ for action in state.Shared.Done -> ProjectAction(action.Id, action.Name, action.NodeId) ]

    /// What redo can apply again, the last undone first.
    static member Redoable(state: ProjectState) : System.Collections.Generic.IReadOnlyList<ProjectAction> =
        Array.ofList [ for action in state.Shared.Undone -> ProjectAction(action.Id, action.Name, action.NodeId) ]

    /// Null for an action that is in neither list.
    static member Compare(state: ProjectState, actionId: Guid) : ActionComparison | null =
        let shared = state.Shared

        let found =
            match Undo.find shared false actionId with
            | Some action -> Some(false, action)
            | None -> Undo.find shared true actionId |> Option.map (fun action -> true, action)

        match found with
        | None -> null
        | Some(redo, action) ->
            let node = shared.Nodes[action.NodeId]

            let title, parent =
                match action.Change with
                | Renamed(before, after) -> (if redo then before else after), node.ParentId
                | Placed(before, after) -> node.Title, (if redo then before else after).ParentId
                | _ -> node.Title, node.ParentId

            let reason = Decisions.obstacle shared redo action

            ActionComparison(action.Id, action.Name, action.NodeId, title, node.Title, parent, node.ParentId, reason)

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
        | Ok next ->
            let after = ProjectState next

            if
                obj.ReferenceEquals(next.Nodes, state.Shared.Nodes)
                && obj.ReferenceEquals(next.Roots, state.Shared.Roots)
            then
                after.Ordered <- state.Ordered

            Application(Rejection.None, after)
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
            [| for node in shared.Nodes.Values ->
                   CheckpointNode(
                       node.Id, node.ParentId, node.Position, node.Kind, node.Title, node.TitleStamp, node.PlaceStamp,
                       Checkpointing.details node) |],
            [| for KeyValue(id, sha) in shared.Operations -> CheckpointOperation(id, sha) |],
            [| for KeyValue(id, sequence) in shared.ReplicaSequences -> CheckpointReplica(id, sequence) |],
            [| for KeyValue(id, source) in shared.Bodies -> CheckpointBody(id, source) |],
            [| for KeyValue(id, revision) in shared.Revisions -> CheckpointRevision(id, revision) |],
            Set.toArray shared.UsedRevisions,
            (if shared.Trashed.IsEmpty then
                 null
             else
                 [| for KeyValue(id, entry) in shared.Trashed ->
                        CheckpointTrash(id, entry.FormerParent, entry.FormerPosition, entry.DeletedAt) |]),
            (if shared.Done.IsEmpty && shared.Undone.IsEmpty then
                 null
             else
                 // Oldest first, so that reading them back by prepending restores the order.
                 [| for action in List.rev shared.Done -> Checkpointing.action false action
                    for action in List.rev shared.Undone -> Checkpointing.action true action |]),
            (if shared.Threads.IsEmpty then
                 null
             else
                 [| for thread in shared.Threads.Values -> Review.publish thread |]),
            (if shared.Assets.IsEmpty then null else Array.ofSeq shared.Assets.Values),
            (if shared.AssetFolders.IsEmpty then null else Array.ofSeq shared.AssetFolders.Values),
            (if shared.Named.IsEmpty then null else Array.ofSeq shared.Named.Values),
            (if shared.Sources.IsEmpty then null else Array.ofSeq shared.Sources.Values),
            Option.toObj shared.Spelling,
            (if shared.ModuleData.IsEmpty then null else Array.ofSeq shared.ModuleData.Values)
        )

    /// The state a checkpoint holds. The caller has verified the checkpoint's digest.
    static member Restore(checkpoint: CheckpointState) =
        let history undone =
            match checkpoint.History with
            | null -> []
            | actions ->
                actions
                |> Seq.filter (fun action -> action.Undone = undone)
                |> Seq.fold (fun list action -> Checkpointing.restored action :: list) []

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
                            Title = node.Title
                            TitleStamp = node.TitleStamp
                            PlaceStamp = node.PlaceStamp
                            Details = Checkpointing.restoredDetails node.Details } ]
              Threads =
                match checkpoint.Threads with
                | null -> Map.empty
                | threads -> Map.ofSeq [ for thread in threads -> thread.ThreadId, Review.restored thread ]
              Assets =
                match checkpoint.Assets with
                | null -> Map.empty
                | assets -> Map.ofSeq [ for asset in assets -> asset.AssetId, asset ]
              AssetFolders =
                match checkpoint.AssetFolders with
                | null -> Map.empty
                | folders -> Map.ofSeq [ for folder in folders -> folder.FolderId, folder ]
              Sources =
                match checkpoint.Sources with
                | null -> Map.empty
                | sources -> Map.ofSeq [ for source in sources -> source.SourceId, source ]
              Spelling = Option.ofObj checkpoint.Spelling
              ModuleData =
                match checkpoint.ModuleData with
                | null -> Map.empty
                | values -> Map.ofSeq [ for data in values -> Library.moduleKey data, data ]
              Named =
                match checkpoint.NamedRevisions with
                | null -> Map.empty
                | drafts -> Map.ofSeq [ for draft in drafts -> draft.SnapshotId, draft ]
              Done = history false
              Undone = history true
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

        let ordered =
            match state.Ordered with
            | null ->
                let children =
                    shared.Nodes.Values
                    |> Seq.toList
                    |> List.groupBy (fun (node: Node) -> node.ParentId)
                    |> dict

                let found = ResizeArray shared.Nodes.Count

                let rec walk (parent: Guid) =
                    match children.TryGetValue parent with
                    | true, nodes ->
                        for node in nodes |> List.sortBy (fun (node: Node) -> node.Position) do
                            found.Add(
                                NodeSnapshot(
                                    node.Id, node.ParentId, node.Position, node.Kind, node.Title, Checkpointing.details node)
                            )

                            walk node.Id
                    | _ -> ()

                List.iter walk shared.Roots
                let nodes = found.ToArray()
                // Two threads may both get here. They find the same.
                state.Ordered <- nodes
                nodes
            | known -> known

        ProjectSnapshot(
            ContractVersion.Current,
            shared.ProjectId,
            shared.RootId,
            shared.Version,
            ordered
        )
