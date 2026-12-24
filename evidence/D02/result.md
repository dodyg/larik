# D02 recoverable storage operations — signed off 2026-12-25

Date: 2026-12-24. Built on the D01 branch. Windows 11 ARM64, .NET 11.0.1. Synthetic data in disposable directories only. Started at the owner's request while D01 and its prerequisites are unchecked, so D02 stays unchecked.

## What changed

- `Storage/Intents.cs` records ID, type, phase, relative paths and SHA-256 before files change. Creation, restore and upgrade keep the intent in the destination's parent under an exclusive lock; imports keep it in the project under the writer lock.
- Staged, verified, installed. A verified directory is finished on restart; an unfinished one is discarded. A retry with the same intent ID repeats nothing, and reuse for another operation is refused. The same archive gives the same restore intent.
- Removal is committed first. The file goes only when no pin is held and a fresh scan finds it nowhere in the catalog, text, history, a retained database or a pending intent.
- A database missing after an interrupted swap comes back from the verified copy, else from the retained one. A non-empty log without its database stops the open.
- Intents that name unexpected paths, and verified copies that changed, are left in place.
- Archives now include removed originals that are still retained.

## Results

146 tests pass (70 registered) and 3 proofs, 0 build warnings. The D02 tests passed 15 runs in a row. Both native publishes pass the diagnostic gate and `probe-all` with the D01 digest (x64 emulated).

| Format crash point | Covered by a killed process |
| --- | --- |
| Staged only | create, import, upgrade and restore phases |
| Original installed before commit | `import:installed` |
| Committed before acknowledgement | `import:committed`, `commit:after` |
| Delete requested | `delete:committed` |
| Directory swap interrupted | `upgrade:swapped`, `create:installed`, `restore:installed`; a half-done database replacement is simulated |

## Found while testing

- Recovery that finished a creation made the retry fail with "destination already exists".
- The destination lock needed the same short retry as the writer lock after a kill.
- Discarding a staged file failed when its folder had not been created yet.
- After a kill, an empty log file can outlive the last close.

## Limits

- Export swaps, duplication and protection migration do not exist yet. They must use these phases when built.
- The upgrade's schema change is still synthetic (D03).
- An installed original whose import is never retried stays on disk with its intent.
- If both a destination and a staged copy exist, creation and opening stop. There is no repair command yet.
- The history scan matches the digest as text. It can keep a file longer than needed.
- Pins last only as long as the process.
- Process kill only. No power loss, full disk or other file-system faults. Directory entries are not flushed.
- Not run on x64 Windows 11.

## CI

[PR 6](https://github.com/dodyg/larik/pull/6): three jobs passed and one windows-2025 x64 job failed in `A_database_lost_during_the_swap_comes_back_from_the_complete_copy` with SQLite error 10. The test checkpointed and moved the database while the killed process's handles were still closing. It now retries that step for two seconds; production code is unchanged.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
