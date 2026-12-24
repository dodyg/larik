/// Small pure predicates that the engine uses and tests/Proofs checks for every input.
module Larik.Core.Rules

open System
open Larik.Contracts

/// Holds for the project version and for each replica sequence.
let canAdvance (counter: int64) = counter < Int64.MaxValue

/// Callers must check canAdvance first.
let nextVersion (version: int64) = version + 1L

let mayEdit (role: ActorRole) =
    role = ActorRole.Editor || role = ActorRole.Owner
