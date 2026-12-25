/// Small pure predicates that the engine uses and tests/Proofs checks for every input.
module Larik.Core.Rules

open System
open Larik.Contracts

/// Holds for the project version and for each replica sequence.
let canAdvance (counter: int64) = counter < Int64.MaxValue

/// Callers must check canAdvance first.
let nextVersion (version: int64) = version + 1L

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
