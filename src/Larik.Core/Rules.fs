/// Small pure predicates that the engine uses and tests/Proofs checks for every input.
module Larik.Core.Rules

open System

let canAdvance (version: int64) = version < Int64.MaxValue

/// Callers must check canAdvance first.
let nextVersion (version: int64) = version + 1L
