/// Small pure predicates that the engine uses and tests/Proofs checks for every input.
module Larik.Core.Rules

open System
open Larik.Contracts

/// Holds for the project version and for each replica sequence.
let canAdvance (counter: int64) = counter < Int64.MaxValue

/// Callers must check canAdvance first.
let nextVersion (version: int64) = version + 1L

/// Where another item of the binder ends up when the item at position `from` moves to `slot`. `leaves`: it is
/// in the folder being left. `enters`: it is in the folder being joined. Both for a move within one folder.
let shiftedPosition (position: int) (leaves: bool) (from: int) (enters: bool) (slot: int) =
    let without = if leaves && position > from then position - 1 else position
    if enters && without >= slot then without + 1 else without

/// Commenting and replying need less than changing the text.
let mayComment (role: ActorRole) =
    role = ActorRole.Commenter
    || role = ActorRole.Reviewer
    || role = ActorRole.Editor
    || role = ActorRole.Owner

/// Proposing a replacement needs more than commenting.
let maySuggest (role: ActorRole) =
    role = ActorRole.Reviewer || role = ActorRole.Editor || role = ActorRole.Owner

let mayEdit (role: ActorRole) =
    role = ActorRole.Editor || role = ActorRole.Owner
