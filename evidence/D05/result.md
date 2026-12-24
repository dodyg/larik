# D05 replay and checkpoints — signed off 2026-12-25

Date: 2026-12-24. Built on the D04 branch. Windows 11 ARM64, .NET 11.0.1. Synthetic data in disposable directories only. Started at the owner's request while D04 and its prerequisites are unchecked, so D05 stays unchecked.

## What changed

- Later body changes are stored as `bodyEdited`: a UTF-16 replacement with the removed and inserted text and the digest of the result. The first body, and any change that would not be smaller, is stored in full.
- A replacement is made on grapheme boundaries of both texts. Replay checks only surrogate pairs, the removed text and the result digest, so that a newer Unicode version cannot make old history unreadable.
- `Core/Replay.fs` replays committed payloads in order, skips identical duplicates and stops before conflicting reuse, a gap, an unknown payload, a newer schema or a wrong base.
- `Storage/Checkpoints.cs` makes a checkpoint after 1,000 batches or 64 MiB of new log. It is read back and compared before it is committed; bodies are stored once by digest with a byte comparison. The newest two verified ones are kept.
- With two checkpoints, payloads older than thirty days that the older one covers are emptied, after replay from it reaches the current state. Operation rows stay as receipts.
- Digests named by any committed revision are recorded, so an original stays even when no single payload holds its whole digest.
- A failed checkpoint is reported and does not fail the commit before it.
- Schema version 1 gains `checkpoints`, `bodies` and `history_refs`. The D03 fixture changed with it. Projects made by D04 builds cannot be written to.

## Results

Run for this task: the 17 D05 tests five times in a row, all passing, and the data probe on the managed build, which now stores a replacement and replays it from a checkpoint.

The whole suite passed once (192 tests) before the last change, which was the handling of a failed checkpoint and its test, and the probe addition.

Not run, at the owner's direction (full checks only on request): the final full test run, `Invoke-Checks.ps1`, the proofs, native publishing and native probes, and CI.

The D05 cases were run first and failed to compile. The failed-checkpoint case failed before its fix.

## Limits

- A full-body change carries no inverse of its own; the earlier text is rebuilt from history until that is pruned. Project undo is not built (O02).
- A checkpoint holds every operation ID, so it grows with the life of the project.
- Checkpoints are made on the writer's thread and delay the acknowledgement of the commit that triggers them. The delay was not measured.
- Retention uses the batch timestamp supplied by the caller.
- Named revisions, review bases and replica dependencies do not exist yet, so pruning does not consider them.
- No kill test during pruning. No power-loss or real full-disk test.
- Not run on x64 Windows 11.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
