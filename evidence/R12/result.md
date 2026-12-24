# R12 release checks — blocked, not signed off

Date: 2026-12-24. Branch feat/r01-publication. Windows 11 ARM64. The release is blocked. R12 and its prerequisites stay unchecked.

Built:

- `tests/Release/ScenarioTests.cs`: requirements §6 scenarios on small synthetic books.
- `tests/Release/register.json`: I01–I13 with tests, proofs, domain, bounds and assumptions.
- `tests/Release/matrix.json`: both targets, the novel thresholds and 26 runs per target, all `not-run`.
- `tools/Test-Release.ps1`: fails on any unchecked P, D, O, U or R task, run without passed evidence, invariant without a required test, or target without runs.

Run: Release tests 7/7. The gate exits 1 with 99 blockers (47 unsigned tasks, 52 runs). Native ARM64 publish with the 50 accepted diagnostics; `probe-all` passed with the expected digest f850c76a…. Full tests, proofs, CI: not run.

Scenario coverage:

| Scenario | Covered here | Not covered |
|---|---|---|
| 1 Novel | split, move, left-out ending, restored draft, order in Markdown and Word | large fixture, independently prepared list |
| 2 Research paper | imported folder with figure, footnote, citation, rearranged, both exports, no private text, counts | hand verification of the bibliography |
| 3 Failure and recovery | full disk, retry, backup restored into a new folder with new device settings | another computer, interrupted save (covered by D02 and D04) |
| 4 Offline | no shipped Larik assembly refers to a network library | networking disconnected from first launch |
| 5 Illustrated | chart used twice, backup restored, only the included caption exported | |
| 6 Missing extension | covered only at module level by D11 safe mode | the app has no safe-mode switch and no export warning for a custom document |
| 7 Private note | anchor follows an edit and a restore, never exported | |

Still needed for release: scenario 6 in the app; a win-x64 and a win-arm64 clean machine; the eight validation fixtures (no generator is built); the eight-hour soak, energy and growth measurements; theme screenshots; keyboard, screen reader, IME and 200% checks; 30 cold and warm trials against the thresholds; a signing key and certificate; bundled fonts and a citation style (owner decisions).
