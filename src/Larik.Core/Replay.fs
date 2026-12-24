namespace Larik.Core

open System
open System.Collections.Generic
open System.Text.Json
open Larik.Contracts

/// Replays committed payloads in their commit order. Runs no command handler and nothing with effects.
[<AbstractClass; Sealed>]
type Replaying private () =
    static let decode (payload: byte array) : Result<EventBatch, Rejection> =
        if payload.Length = 0 then
            // Pruned history is only reachable through a checkpoint.
            Error Rejection.SequenceGap
        else
            try
                match JsonSerializer.Deserialize(ReadOnlySpan payload, LarikJson.Default.EventBatch) with
                | null -> Error Rejection.UnknownEvent
                | batch -> Ok batch
            with
            | :? JsonException
            | :? NotSupportedException -> Error Rejection.UnknownEvent

    /// Skips a batch already applied if it is identical. Stops before the first payload that
    /// conflicts, leaves a gap, is not understood or depends on something absent; the state returned
    /// is the last good one.
    static member Run(state: ProjectState, payloads: IEnumerable<byte array>) : Application =
        use remaining = payloads.GetEnumerator()
        let mutable current = state
        let mutable rejection = Rejection.None

        while rejection = Rejection.None && remaining.MoveNext() do
            match decode remaining.Current with
            | Error reason -> rejection <- reason
            | Ok batch ->
                match current.Shared.Operations.TryFind batch.OperationId with
                | Some known when known = Decisions.batchDigest batch -> ()
                | Some _ -> rejection <- Rejection.DuplicateOperation
                | None ->
                    let applied = Engine.Apply(current, batch)

                    if applied.Accepted then
                        current <- applied.State
                    else
                        rejection <- applied.Rejection

        Application(rejection, current)

    /// Replays a whole log. A project made from the template starts with no roots; earlier ones
    /// have the single root.
    static member FromStart(projectId: Guid, rootId: Guid, payloads: IReadOnlyList<byte array>) : Application =
        let fromTemplate =
            payloads.Count > 0
            && match decode payloads[0] with
               | Ok batch -> batch.Events.Count > 0 && (batch.Events[0] :? ProjectCreated)
               | Error _ -> false

        let start =
            if fromTemplate then
                Engine.New projectId
            else
                Engine.Empty(projectId, rootId)

        Replaying.Run(start, payloads)
