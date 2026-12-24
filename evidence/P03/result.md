# P03 test and proof tooling — signed off 2026-12-25

Date: 2026-12-24. Base commit `c19ce69` plus the commit that adds this file. Platform as in [P01](../P01/result.md). TUnit 1.95.10, FsCheck 3.6.0, DotNetProve 0.1.18 (local tool in `dotnet-tools.json`).

**Result: not passed.** The demonstrations succeeded locally and in CI. P03 stays unchecked only because its prerequisite P02 is open.

## Commands

Restore and build as in `AGENTS.md`, then `./tools/Invoke-Checks.ps1` and `./tools/Test-ReportGate.ps1`.

## Observed

| Demonstration | Observed |
| --- | --- |
| TUnit discovery with a temporary failing test | 16 discovered, 1 failed, checks exit 1. Removed afterwards |
| Temporary false proof without `[ProveFails]` | `refuted`, gate and checks exit 1. Removed afterwards |
| Restored suite | 15 passed, 0 failed, 0 skipped. 8 registered tests and 2 registered proofs pass |
| FsCheck shrink and replay, seed 20261224, gamma 1000001 | Shrunk from 2 steps to 1: `ParentChoice = 4, Folder = False, StaleBy = 1`. A second run gave the same original and shrunk values |
| Replay equivalence property, same seed | 500 cases passed (invariants I01 and I04 for node creation only) |
| Proof `AcceptedRevisionAdvances`, every `long` >= 0 that passes `canAdvance`, 64-bit | `proved`, no assumptions reported |
| Deliberately false `UnguardedRevisionAdvances` | `refuted` at `9223372036854775807`, as expected |
| Gate with no test report, no proof report, a skipped test, a missing test, an undecided proof, a missing proof | all 6 rejected |
| Shipping files, both targets | Publish folders hold the executable, `.pdb` files and `e_sqlite3.dll`. The ILC input lists name no TUnit, FsCheck, DotNetProve, testing platform or proof assembly |
| Probe after the engine change | same digest as P02 on both targets, 0 publish warnings |

SHA-256: `PropertyTests.cs` `d1e2472a…88a088`, `RevisionSpecs.cs` `92f6c4b6…6b5fd9`, `Prove.cs` `c5b93176…ab27d4`. `tests/Proofs/Prove.cs` is the MIT annotation file written by `dotnet prove annotations csharp`.

## CI, 2026-12-24

[run 51542055496](https://github.com/dodyg/larik/actions/runs/51542055496) on commit `47c8069`, on both runners: 15 tests passed, 0 failed, 0 skipped. Both proof reports show `proved` and the expected `refuted` at 64-bit. The gate passed, then rejected all 6 bad reports, including a missing test report and a missing proof report. DotNetProve ran on `windows-11-arm`. The reports are uploaded as `reports-win-x64` and `reports-win-arm64` and expire with the repository's artifact retention.

## Open

- The validation strategy also asks for a publication eligibility proof. No eligibility rule exists yet. D10 introduces it and must register the proof before P07's verification gate is signed off.
- Proofs ran at 64-bit width only, which covers both targets.
- Generators are C# inside the test project. The strategy's separate F# property library is not needed yet.

## Next

P04, the Goo editor, Desktop and R3 prototype. Its input, IME, screen reader and clean-machine checks need a person at the hardware.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
