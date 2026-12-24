# D01 versioned envelopes and decisions — local checks pass, not signed off

Date: 2026-12-24. Based on the P07 branch. Windows 11 ARM64, .NET 11.0.1. Synthetic identities only. Started by owner decision while [P07](../P07/result.md) is not passed; its prerequisite chain and x64 Windows 11 evidence are still open, so D01 stays unchecked.

## What changed

- Contract version 2. The batch envelope adds `replicaSequence` and `baseRevisionIds`. `BodyReplaced` carries a revision ID, and `ReplaceBodyCommand` supplies the new and base revision.
- `CreateProjectCommand` creates the Manuscript, Research and Trash roots. Nothing can be created under Trash. The Assets library is not a binder root and is not built.
- `ActorRole` is passed beside each command by the host. It is never read from commands, events or imported data. Editors and owners may create nodes and replace bodies; only an owner creates a project.
- `Decide` validates and `Apply` replays. A batch applies whole or not at all, and permissions are not rechecked on replay.
- Version 1 batches still apply, including the P05 fixture. A version 1 batch cannot follow a version 2 one.

## Results

120 tests pass (58 registered) and 3 proofs, 0 build warnings. Both native publishes pass the diagnostic gate and `probe-all`.

| Case (I01) | Observed |
| --- | --- |
| Reader, commenter, reviewer, no role, unknown role | `NotPermitted`; state unchanged |
| Stale version, stale or reused revision, reused operation, node in Trash | rejected; state unchanged |
| Version or replica sequence at `Int64.MaxValue` | `CounterExhausted`; state unchanged |
| Replica gap, wrong base, empty batch, second event invalid, newer or downgraded schema | whole batch refused; state unchanged |
| Generated command sequences (FsCheck) | each advances the version by one or changes nothing; replay gives the same state |
| `Rules.mayEdit` | proved true only for editor and owner, for every integer |

The exhausted-counter states are built through an internal test helper, since commands cannot reach them.

## Pinned digest

The published engine probe's digest changed from `554dcd92…` to `f850c76a3d3acaf0d75c64947200964edbde895db3e4abca736a3172e32fb64a` because it hashes the envelope. Removing the two new fields and restoring `schemaVersion` 1 reproduces the old digest exactly. arm64 and emulated x64 agree. CI and `AGENTS.md` are updated.

## Limits

- Storage does not yet store a `ProjectCreated` batch or enforce unique replica sequences in SQLite (D02 to D04).
- Unknown JSON fields are dropped on reading and an unknown event kind fails to deserialize (D03, D05).
- No move, rename, inclusion or Trash operations yet.
- Titles and names are checked for well-formed UTF-16 only. There are no length limits.
- Not run on CI.
