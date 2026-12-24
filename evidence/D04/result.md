# D04 serialized writer — signed off 2026-12-25

Date: 2026-12-24. Built on the D03 branch. Windows 11 ARM64, .NET 11.0.1. Synthetic data in disposable directories only. Started at the owner's request while D03 and its prerequisites are unchecked, so D04 stays unchecked.

## What changed

- `Storage/Writer.cs` applies writes one at a time from a bounded queue (64) with one reader. A full queue makes the sender wait. `AppendAsync` completes after the durable commit or a refusal; closing finishes what was accepted.
- One transaction holds the source, per-node and project generation, revision row, batch (the receipt for its operation) and pending index work.
- SQLite refuses a reused operation ID and a reused replica sequence per project. The writer also refuses a replica gap, a reused revision and a stale base, rolling everything back.
- Observers subscribe through `ICommitSource` and are called after commit, in commit order. A throwing observer is reported and does not affect the commit. Writing or closing from a notification is refused.
- Every other use of the connection takes the same lock, so no write can fall between an upgrade's verification and its swap.
- Schema version 1 changed: `operations` has replica columns, `nodes` has `generation`, and there is a `revisions` table. The D03 fixture changed with it. Nothing built on the earlier layout has been released.

## Results

176 tests pass (91 registered) and 3 proofs, 0 build warnings. Both native publishes pass the diagnostic gate and `probe-all` (x64 emulated). The D04 cases were run first and failed to compile against the missing writer.

| Case | Observed |
| --- | --- |
| Process killed before commit | every table unchanged |
| Process killed after commit | source, revision, batch, generation and index work all present |
| Failure raised before commit | nothing changed, nobody notified, the same batch then commits |
| 100 writes on one base | 1 committed, 99 `StaleVersion` |
| Write sent during an upgrade | waits, then lands in the upgraded database |

In 30 repeated full runs, one failed on the known `P04.LatestWorkTests` timing flake and no other test.

## Limits

- Revisions record identity, base and sequence. Their text is in the batch payload; deltas and checkpoints are D05.
- Projects made by the earlier D02 and D03 prototypes have the old layout and will not accept writes. There is no migration for them.
- The full-disk case is a raised exception, not a real full disk. No power-loss test.
- The queue is not yet used asynchronously by the application; `ProjectSession` still waits for each write (D06).
- Observers run on the writer's thread, so a slow one delays later writes.
- Not run on CI or x64 Windows 11.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
