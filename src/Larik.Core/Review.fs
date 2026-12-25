/// Private review threads and where they point. A thread is kept apart from the text, so nothing that
/// publishes text can reach it. Its range follows committed changes; when the passage is crossed or
/// lost it is detached, and it returns only on one exact match with its context or by hand.
module internal Larik.Core.Review

open System
open System.Globalization
open Larik.Contracts
open Larik.Core.Structure

/// How much text on each side identifies a passage.
let private context = 32

let private splitsPair (text: string) (index: int) =
    index > 0 && index < text.Length && Char.IsSurrogatePair(text[index - 1], text[index])

let private before (text: string) (start: int) =
    let from = max 0 (start - context)
    let from = if splitsPair text from then from + 1 else from
    text.Substring(from, start - from)

let private after (text: string) (finish: int) =
    let until = min text.Length (finish + context)
    let until = if splitsPair text until then until - 1 else until
    text.Substring(finish, until - finish)

/// The passage and what surrounds it, or nothing for a comment on the whole document.
let passage (text: string) (start: int) (length: int) =
    if length = 0 then
        "", "", ""
    else
        text.Substring(start, length), before text start, after text (start + length)

/// A range a comment may be made on. Nothing at all means the whole document.
let checkRange (text: string) (start: int) (length: int) =
    if start = 0 && length = 0 then
        Rejection.None
    elif start < 0 || length <= 0 || int64 start + int64 length > int64 text.Length then
        Rejection.InvalidBoundary
    elif splitsPair text start || splitsPair text (start + length) then
        Rejection.InvalidBoundary
    else
        Rejection.None

/// The stricter rule for a new range. Replay does not repeat it, as it follows the runtime.
let onGraphemes (text: string) (start: int) (length: int) =
    let starts = StringInfo.ParseCombiningCharacters text
    let boundary index = index = text.Length || Array.contains index starts
    length = 0 || (boundary start && boundary (start + length))

let private find (shared: Shared) (id: Guid) =
    match shared.Threads.TryFind id with
    | Some thread -> Ok thread
    | None -> Error Rejection.UnknownThread

let private keep (shared: Shared) (thread: Note) =
    { shared with
        Threads = shared.Threads.Add(thread.ThreadId, thread) }

let private message (text: string) =
    not (String.IsNullOrWhiteSpace text) && isWellFormed text

/// Applies one review event. The batch says who did it and when.
let apply (shared: Shared) (batch: EventBatch) (event: ProjectEvent) : Result<Shared, Rejection> =
    let changed (thread: Note) (what: string) =
        { thread with
            Changes = thread.Changes @ [ ReviewChange(batch.ActorId, batch.Timestamp, what) ] }

    let comment (id: Guid) (body: string) =
        ReviewComment(id, batch.ActorId, batch.Timestamp, body)

    match event with
    | :? ThreadOpened as opened ->
        let text = source shared opened.DocumentId

        match checkBody shared opened.DocumentId text, checkRange text opened.Start opened.Length with
        | Rejection.None, Rejection.None ->
            let excerpt, prefix, suffix = passage text opened.Start opened.Length

            if opened.ThreadId = Guid.Empty || opened.CommentId = Guid.Empty then
                Error Rejection.EmptyIdentity
            elif shared.Threads.ContainsKey opened.ThreadId then
                Error Rejection.DuplicateThread
            elif not (message opened.Body) then
                Error Rejection.InvalidText
            elif
                excerpt <> opened.Excerpt
                || prefix <> opened.Prefix
                || suffix <> opened.Suffix
                || opened.RevisionId <> currentRevision shared opened.DocumentId
            then
                Error Rejection.StaleRevision
            else
                Ok(
                    keep
                        shared
                        { ThreadId = opened.ThreadId
                          DocumentId = opened.DocumentId
                          Start = opened.Start
                          Length = opened.Length
                          Detached = false
                          OriginalDocumentId = opened.DocumentId
                          OriginalRevisionId = opened.RevisionId
                          Excerpt = excerpt
                          Prefix = prefix
                          Suffix = suffix
                          Resolved = false
                          AssigneeId = opened.AssigneeId
                          Comments = [ comment opened.CommentId opened.Body ]
                          Changes = [ ReviewChange(batch.ActorId, batch.Timestamp, "opened") ]
                          Priority = ThreadPriority.Normal
                          // Empty means whoever opened it, so that threads of older logs replay unchanged.
                          OwnerId = Guid.Empty
                          Mentions = []
                          Links = []
                          Attachments = []
                          Suggestion = None }
                )
        | Rejection.None, rejection -> Error rejection
        | rejection, _ -> Error rejection
    | :? ThreadReplied as reply ->
        find shared reply.ThreadId
        |> Result.bind (fun thread ->
            if reply.CommentId = Guid.Empty then
                Error Rejection.EmptyIdentity
            elif thread.Comments |> List.exists (fun c -> c.CommentId = reply.CommentId) then
                Error Rejection.DuplicateThread
            elif not (message reply.Body) then
                Error Rejection.InvalidText
            else
                Ok(
                    keep
                        shared
                        { thread with
                            Comments = thread.Comments @ [ comment reply.CommentId reply.Body ] }
                ))
    | :? ThreadResolved as resolved ->
        find shared resolved.ThreadId
        |> Result.map (fun thread ->
            let next = changed thread (if resolved.Resolved then "resolved" else "reopened")
            keep shared { next with Resolved = resolved.Resolved })
    | :? ThreadAssigned as assigned ->
        find shared assigned.ThreadId
        |> Result.map (fun thread ->
            let next = changed thread "assigned"

            keep
                shared
                { next with
                    AssigneeId = assigned.AssigneeId })
    | :? ThreadReattached as moved ->
        find shared moved.ThreadId
        |> Result.bind (fun thread ->
            let text = source shared moved.DocumentId

            match checkBody shared moved.DocumentId text, checkRange text moved.Start moved.Length with
            | Rejection.None, Rejection.None ->
                let excerpt, prefix, suffix = passage text moved.Start moved.Length

                if excerpt <> moved.Excerpt || prefix <> moved.Prefix || suffix <> moved.Suffix then
                    Error Rejection.StaleRevision
                else
                    // The original stays in the history; the passage followed from now on is this one.
                    let next = changed thread ("reattached from: " + thread.Excerpt)

                    Ok(
                        keep
                            shared
                            { next with
                                DocumentId = moved.DocumentId
                                Start = moved.Start
                                Length = moved.Length
                                Detached = false
                                Excerpt = excerpt
                                Prefix = prefix
                                Suffix = suffix }
                    )
            | Rejection.None, rejection -> Error rejection
            | rejection, _ -> Error rejection)
    | :? ThreadTraitsSet as traits ->
        find shared traits.ThreadId
        |> Result.bind (fun thread ->
            let present (value: string) =
                not (String.IsNullOrWhiteSpace value) && value.Length <= 2000 && isWellFormed value

            if not (Enum.IsDefined traits.Priority) || not (Seq.forall present traits.Links) then
                Error Rejection.InvalidText
            elif not (traits.Attachments |> Seq.forall shared.Assets.ContainsKey) then
                Error Rejection.UnknownAsset
            else
                let next = changed thread ("owner: " + traits.OwnerId.ToString("D"))

                Ok(
                    keep
                        shared
                        { (if traits.OwnerId = thread.OwnerId then thread else next) with
                            Priority = traits.Priority
                            OwnerId = traits.OwnerId
                            Mentions = List.ofSeq traits.Mentions
                            Links = List.ofSeq traits.Links
                            Attachments = List.ofSeq traits.Attachments }
                ))
    | :? SuggestionMade as made ->
        find shared made.ThreadId
        |> Result.bind (fun thread ->
            if made.SuggestionId = Guid.Empty then
                Error Rejection.EmptyIdentity
            elif thread.Length = 0 || thread.Suggestion.IsSome then
                Error Rejection.InvalidBoundary
            elif not (isWellFormed made.Replacement) || made.Replacement = thread.Excerpt then
                Error Rejection.InvalidText
            else
                let suggestion =
                    Suggestion(
                        made.SuggestionId, thread.OriginalRevisionId, thread.Excerpt, made.Replacement,
                        SuggestionState.Pending)

                Ok(keep shared { thread with Suggestion = Some suggestion }))
    | :? SuggestionDecided as decided ->
        find shared decided.ThreadId
        |> Result.bind (fun thread ->
            match thread.Suggestion with
            | Some known when known.State = SuggestionState.Pending || known.State = SuggestionState.Deferred ->
                let what =
                    match decided.State with
                    | SuggestionState.Accepted -> "accepted"
                    | SuggestionState.Rejected -> "rejected"
                    | _ -> "deferred"

                let next = changed thread ("suggestion " + what)

                let suggestion =
                    Suggestion(
                        known.SuggestionId, known.BaseRevisionId, known.Original, decided.Replacement, decided.State,
                        batch.ActorId)

                Ok(
                    keep
                        shared
                        { next with
                            Suggestion = Some suggestion
                            Resolved = next.Resolved || decided.State <> SuggestionState.Deferred }
                )
            | _ -> Error Rejection.ChangedSince)
    | _ -> Error Rejection.UnknownEvent

/// The places where the same pure insertion or deletion could be said to have happened: repeated
/// characters make several of them give the same text.
let private slides (old: string) (start: int) (removed: int) (inserted: string) =
    let mutable left = start
    let mutable right = start

    if removed = 0 && inserted.Length > 0 then
        let mutable text = inserted

        while left > 0 && old[left - 1] = text[text.Length - 1] do
            text <- string old[left - 1] + text.Substring(0, text.Length - 1)
            left <- left - 1

        text <- inserted

        while right < old.Length && old[right] = text[0] do
            text <- text.Substring 1 + string old[right]
            right <- right + 1
    elif inserted.Length = 0 && removed > 0 then
        while left > 0 && old[left - 1] = old[left + removed - 1] do
            left <- left - 1

        while right + removed < old.Length && old[right] = old[right + removed] do
            right <- right + 1

    left, right

/// Moves a range through one replacement in `old`.
let private through (old: string) (thread: Note) (start: int) (removed: int) (inserted: string) =
    if thread.Detached || thread.Length = 0 then
        thread
    else
        let finish = thread.Start + thread.Length
        let delta = inserted.Length - removed
        let left, right = slides old start removed inserted

        // Text that could as well have changed outside the passage leaves the passage alone.
        if left + removed <= thread.Start then
            { thread with
                Start = thread.Start + delta }
        elif right >= finish then
            thread
        elif
            start >= thread.Start
            && start + removed <= finish
            && not (start = thread.Start && removed = thread.Length)
        then
            { thread with
                Length = thread.Length + delta }
        else
            { thread with Detached = true }

/// The single replacement between two texts, whatever its size.
let private hunk (old: string) (next: string) =
    let shortest = min old.Length next.Length
    let mutable prefix = 0

    while prefix < shortest && old[prefix] = next[prefix] do
        prefix <- prefix + 1

    let mutable suffix = 0

    while suffix < shortest - prefix && old[old.Length - 1 - suffix] = next[next.Length - 1 - suffix] do
        suffix <- suffix + 1

    prefix, old.Length - prefix - suffix, next.Substring(prefix, next.Length - prefix - suffix)

/// Brings a detached thread back when its passage with its context is there exactly once.
let private regain (text: string) (thread: Note) =
    if not thread.Detached || thread.Excerpt = "" then
        thread
    else
        let whole = thread.Prefix + thread.Excerpt + thread.Suffix
        let found = text.IndexOf(whole, StringComparison.Ordinal)

        if found < 0 || text.IndexOf(whole, found + 1, StringComparison.Ordinal) >= 0 then
            thread
        else
            { thread with
                Detached = false
                Start = found + thread.Prefix.Length
                Length = thread.Excerpt.Length }

let private onThreads (shared: Shared) (documents: Guid list) (change: Note -> Note) =
    { shared with
        Threads =
            shared.Threads
            |> Map.map (fun _ thread ->
                if List.contains thread.DocumentId documents then
                    change thread
                else
                    thread) }

let private settled (shared: Shared) (documents: Guid list) =
    onThreads shared documents (fun thread -> regain (source shared thread.DocumentId) thread)

/// Splits the threads of the first text at `offset`; what is past it goes to the second.
let private parted (shared: Shared) (first: Guid) (second: Guid) (offset: int) =
    onThreads shared [ first ] (fun thread ->
        // Comments on a whole document, and lost ones, go back to where they were made.
        if thread.Length = 0 || thread.Detached then
            if thread.OriginalDocumentId = second then
                { thread with DocumentId = second }
            else
                thread
        elif thread.Start >= offset then
            { thread with
                DocumentId = second
                Start = thread.Start - offset }
        elif thread.Start + thread.Length <= offset then
            thread
        else
            { thread with Detached = true })

/// Carries the threads through what an accepted event did to the text.
let follow (previous: Shared) (next: Shared) (event: ProjectEvent) =
    if next.Threads.IsEmpty then
        next
    else
        match event with
        | :? BodyReplaced as replaced ->
            let id = replaced.NodeId
            let old = source previous id
            let start, removed, inserted = hunk old replaced.Source
            let moved = onThreads next [ id ] (fun thread -> through old thread start removed inserted)
            settled moved [ id ]
        | :? BodyEdited as edited ->
            let id = edited.NodeId
            let mutable text = source previous id
            let mutable current = next

            for change in edited.Replacements do
                let old = text

                current <-
                    onThreads current [ id ] (fun thread ->
                        through old thread change.Start change.Removed.Length change.Inserted)

                text <- old.Substring(0, change.Start) + change.Inserted + old.Substring(change.Start + change.Removed.Length)

            settled current [ id ]
        | :? DocumentSplit as cut ->
            settled (parted next cut.NodeId cut.NewNodeId cut.Offset) [ cut.NodeId; cut.NewNodeId ]
        | :? DocumentsUnmerged as apart ->
            settled (parted next apart.NodeId apart.SecondId apart.Offset) [ apart.NodeId; apart.SecondId ]
        | :? DocumentsMerged as joined ->
            let moved =
                onThreads next [ joined.SecondId ] (fun thread ->
                    { thread with
                        DocumentId = joined.NodeId
                        Start = (if thread.Length = 0 then 0 else thread.Start + joined.Offset) })

            settled moved [ joined.NodeId ]
        | _ -> next

/// The threads on any of these documents, which a purge removes with them.
let on (shared: Shared) (documents: Guid list) =
    [ for KeyValue(id, thread) in shared.Threads do
          if List.contains thread.DocumentId documents then
              yield id ]

let publish (thread: Note) =
    ReviewThread(
        thread.ThreadId, thread.DocumentId, thread.Start, thread.Length, thread.Detached, thread.OriginalDocumentId,
        thread.OriginalRevisionId, thread.Excerpt, thread.Prefix, thread.Suffix, thread.Resolved, thread.AssigneeId,
        Array.ofList thread.Comments, Array.ofList thread.Changes, thread.Priority, thread.OwnerId,
        (if thread.Mentions.IsEmpty then null else Array.ofList thread.Mentions),
        (if thread.Links.IsEmpty then null else Array.ofList thread.Links),
        (if thread.Attachments.IsEmpty then null else Array.ofList thread.Attachments),
        Option.toObj thread.Suggestion)

let private items (list: System.Collections.Generic.IReadOnlyList<'T> | null) =
    match list with
    | null -> []
    | found -> List.ofSeq found

let restored (thread: ReviewThread) =
    { ThreadId = thread.ThreadId
      DocumentId = thread.DocumentId
      Start = thread.Start
      Length = thread.Length
      Detached = thread.Detached
      OriginalDocumentId = thread.OriginalDocumentId
      OriginalRevisionId = thread.OriginalRevisionId
      Excerpt = thread.Excerpt
      Prefix = thread.Prefix
      Suffix = thread.Suffix
      Resolved = thread.Resolved
      AssigneeId = thread.AssigneeId
      Comments = List.ofSeq thread.Comments
      Changes = List.ofSeq thread.Changes
      Priority = thread.Priority
      OwnerId = thread.OwnerId
      Mentions = items thread.Mentions
      Links = items thread.Links
      Attachments = items thread.Attachments
      Suggestion = Option.ofObj thread.Suggestion }
