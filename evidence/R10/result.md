# R10 verifier and health — signed off 2026-12-25

Date: 2026-12-24. Branch feat/r01-publication. Windows 11 ARM64. R10 stays unchecked, as do its prerequisites.

Built: `Storage/Health.cs` checks the open project (database integrity, journal continuity, checkpoint digests, replay against the current tables, originals) and repairs only into a new folder beside it: damaged checkpoints are left out, tables are rewritten from the log, and missing or damaged originals stay missing. `tools/Verifier` reads a closed project or restored backup with no Larik code, from a private copy of the database, through `LarikSourceV1`, and checks versions, journal, references and digests. `tools/Verifier/FORMAT.md` publishes the format and points to the schema and the frozen version 1 fixture. The Library column has Health: check, rebuild previews, repair into a copy.

Run: R10 3/3 (healthy project passes both checks, rebuilding previews makes no new version, verifier digest equals the exact source; a tampered row and a deleted original are named, the copy is repaired, the original project is unchanged; a bad checkpoint is repaired and a missing commit stays reported) and related D03, D05, D08, O07, U01 tests. Proofs, full checks, CI, native publish: not run for R10.

Limits:

- Repair needs a project that still opens. One that does not is only reported by the verifier.
- A log that no longer replays is reported; the copy keeps the tables as they are.
- The verifier checks checkpoints' digests, not their meaning.
- The verifier is run from source and is not packaged.
- "Rebuild previews" clears previews and diagrams. The search index keeps its own rebuild.
- Faults were injected by deleting a file, editing a row, adding a bad checkpoint and deleting a commit, not by real disk damage.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
