# D03 opening projects and schema v1 — signed off 2026-12-25

Date: 2026-12-24. Built on the D02 branch. Windows 11 ARM64, .NET 11.0.1. Synthetic data in disposable directories only. Started at the owner's request while D02 and its prerequisites are unchecked, so D03 stays unchecked.

## What changed

- `Storage/schema/v1.sql` is the published schema, embedded in the assembly, with the `LarikSourceV1` view.
- `Storage/Open.cs` judges a project before writing anything: location, manifest, features, identity, format, Markdown and schema versions against the database. The writer lock and recovery come after.
- A project written by a newer version, or in an unsupported location, can be read through the source view from a disposable copy. Required features, a newer reader or Markdown version, and disagreeing identities are refused entirely.
- `Storage/Location.cs` refuses network shares, network and removable drives, OneDrive and Dropbox folders and cloud placeholders. A folder that is only named like a provider, or a path through a link, gives a warning. Create and restore apply the same rule.
- A project can be created from the template: Manuscript, Research and Trash, committed as one `projectCreated` batch inside the staged copy.
- An upgrade compares the migrated copy with the live database (identity, integrity, operations, source rows) before swapping, and removes the copy if anything fails.

"Template fixtures" is read here as the three-root template and a committed version 1 fixture (`tests/Larik.Tests/D03/fixtures`, never regenerate).

## Results

165 tests pass (81 registered) and 3 proofs, 0 build warnings. The full test run passed 30 times in a row after the fixes below. Both native publishes pass the diagnostic gate and `probe-all`, which now also creates a template project and reads it read-only (x64 emulated).

The D03 cases and the implementation were written together; they were not run failing first.

## Found while testing

- After a kill, the new read-only open could report the project as in use for a moment. It now retries for two seconds.
- A D02 test moved and checkpointed the database straight after a kill and failed the same way. Test-only fix.
- `P04.LatestWorkTests.A_late_result_that_ignores_cancellation_is_not_published` failed twice in 30 runs, then not in the next 30. It waits for any posted result, which can be the stale one. Not changed here.

## Limits

- The upgrade's schema change is still synthetic; no real version 2 exists.
- Unsupported locations offer read-only access only. There is no "copy to this computer" action.
- Provider detection was tested with injected facts, not against real OneDrive, Dropbox or network folders. Other providers are only warned about, by folder name.
- A process killed while a read-only view is open leaves its copy of the project text in the temporary folder.
- Unknown fields are preserved because the manifest is never rewritten. Unknown fields inside events are still not preserved by replay (D05).
- The standalone verifier and health report are not built.
- Not run on CI or x64 Windows 11.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
