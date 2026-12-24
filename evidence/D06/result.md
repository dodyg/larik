# D06 save coordinator — signed off 2026-12-25

Date: 2026-12-24. Built on D05. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so D06 stays unchecked.

`Application/SaveCoordinator.cs` tracks the unsaved generation of each buffer, writes after 750 ms idle, two seconds after the first unsaved edit, or on request, and acknowledges only what a commit covered. `Reactive/Timers.cs` supplies the delays on the injected clock. `SessionSaveSink` and `ProjectSession.ExecuteAsync` commit one body change at a time.

Run: the 9 D06 tests, including a fake-clock continuous-typing case, a late acknowledgement, and a simulated full disk against a real project. Not run: the rest of the suite, full checks, native builds, CI.

Limits: the full disk is a raised exception. The warning before closing and "save a copy" have no screen; the coordinator only reports unsaved text. Coalescing across structural changes relies on callers flushing first. Tests were written with the code, not run failing first.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). The failure display, retry and copy that had no screen here are in the window since U02. This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
