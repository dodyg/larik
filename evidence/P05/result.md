# P05 storage and search prototype — signed off 2026-12-25

Date: 2026-12-24. Windows 11 ARM64, Snapdragon X Elite. .NET 11.0.1, Microsoft.Data.Sqlite 11.0.1, LeanCorpus 4.2.2 (commit c7d6bbd9). Synthetic data only, fixed identities. Disposable directories only.

## What was built

- `BodyReplaced` event and `ReplaceBodyCommand` (whole source). The engine rejects unpaired surrogates, which UTF-8 storage would otherwise change.
- `Larik.Storage.Project`: a `.larik` directory with `writer.lock`, the committed log, current-state tables, the `LarikSourceV1` view, intent-recorded creation, import and upgrade, and recovery on open.
- `ProjectArchive`: online backup, originals and SHA-256 inventory; restore checks every name and byte before the destination appears.
- `Larik.Search.ProjectIndex`: LeanCorpus cache, drained by generation and rebuildable from SQLite.
- `tests/Larik.FaultHost`: runs the synthetic scenario so that tests can kill it at a named phase. Not shipped.

## Results

53 tests pass (33 registered, 2 proofs), six consecutive local runs of the final storage code before registration. 0 build warnings.

| Case | Observed |
| --- | --- |
| Two writers racing in one process | one opens, one refused |
| Writer in another process | refused; opens after that process is killed |
| Killed at create:staged, commit:before, commit:after, import:staged, import:installed, import:committed, upgrade:staged, upgrade:verified, upgrade:swapped | after a rerun, source bytes, receipts, schema version and asset, intent and staging files equal the uninterrupted control |
| Newer schema version | refused; database file unchanged |
| Version 1 event fixture (`tests/Larik.Tests/P05/fixtures/events-v1.jsonl`) | replays to the original source, including CRLF, trailing spaces, Arabic, combining mark and non-BMP |
| Batch with a newer schema version | `UnsupportedSchema`, state does not advance |
| Index dropped, then every cache file overwritten | rebuild gives the same hit |
| Restored archive | inventory digests and source bytes verified with only ZIP, SHA-256, JSON and SQLite |
| Archive with an escaping, unexpected or case-colliding entry, or an altered file | rejected, no destination created |

Published Native AOT `probe-data` (commit, upgrade, index, rebuild, archive, restore, replay) passed on win-arm64 and on win-x64 under emulation, with no new publish diagnostics. The P02 probe digest is unchanged. Binaries: 25.3 MB (arm64), 26.2 MB (x64), of which `Larik.exe` is 20.3 and 20.4 MB.

## Found while testing

After a writer is killed, Windows sometimes still reports `writer.lock` as in use for a moment: two kill cases failed in a run before the change. (An earlier run with seven failures started the helper through `dotnet`, which left a live process; the tests now start its executable and kill the process tree.) `Open` now retries for up to 2 seconds before refusing. What holds the file was not identified.

## Reopen failure found by CI

[Run 51577328058](https://github.com/dodyg/larik/actions/runs/51577328058) (win-arm64) failed once: after a kill at upgrade:swapped, reopening threw SQLite `disk I/O error`. Another run of the same commit passed.

Reproduced locally by killing the helper and reopening at once: extended code 1546 (`SQLITE_IOERR_TRUNCATE`) in 1 of 400 and 10 of 2,500 rounds, at commit:before, commit:after, upgrade:swapped and import:committed. Each one seen to clear did so on the second attempt, within 100 ms. Holding a memory mapping of `project.sqlite-shm` gives the same error on demand, so the likely cause is that Windows had not yet released the dead process's mapping. That was inferred, not observed.

`Project.Open` now retries that one code for up to 2 seconds, under the writer lock, and reports it if it lasts. Two tests in `ReopenTests` cover both outcomes; the first failed before the change. 55 tests pass (35 registered), the published data probe passes on both targets, and 1,200 further rounds had no failure.

## Limits

- Process kills only. Power loss and a full or failing disk were not tested.
- Creation is killed only once, after staging is complete. Restore and archive creation are not killed at all.
- A restored copy gets no new replica ID (D08). Duplication is not built.
- The version 2 upgrade is synthetic.
- The index handles one literal word over title and body. Arabic, Indonesian and diacritic matching, deletion of a node (no delete event yet) and detection of a damaged index on query were not tested.
- The inventory detects accidental damage, not forgery.
- No allocation or timing figures were taken.
- Intent phases other than those listed, and `probe-data` under kill, were not exercised.
- CI passed on both runners at `34bffb3` ([run 51581051152](https://github.com/dodyg/larik/actions/runs/51581051152)). Its x64 runner is Windows Server, and x64 Windows 11 native evidence is missing, so P05 stays unchecked.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
