namespace Larik.Core

open Larik.Contracts

/// Which steps a piece of work may take. A review is a separate decision and is not one of them.
[<AbstractClass; Sealed>]
type Assignments =
    static member CanMove(from: AssignmentStatus, target: AssignmentStatus) =
        match from, target with
        | AssignmentStatus.Proposed, AssignmentStatus.Accepted
        | AssignmentStatus.Accepted, AssignmentStatus.InProgress
        | AssignmentStatus.InProgress, AssignmentStatus.Submitted
        // Sent back for changes.
        | AssignmentStatus.Submitted, AssignmentStatus.InProgress
        | AssignmentStatus.Submitted, AssignmentStatus.Completed -> true
        | _, AssignmentStatus.Cancelled ->
            from <> AssignmentStatus.Completed && from <> AssignmentStatus.Cancelled
        | _ -> false
