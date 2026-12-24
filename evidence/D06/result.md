# D06 save coordinator — own tests pass, not signed off

Date: 2026-12-24. Built on D05. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so D06 stays unchecked.

`Application/SaveCoordinator.cs` tracks the unsaved generation of each buffer, writes after 750 ms idle, two seconds after the first unsaved edit, or on request, and acknowledges only what a commit covered. `Reactive/Timers.cs` supplies the delays on the injected clock. `SessionSaveSink` and `ProjectSession.ExecuteAsync` commit one body change at a time.

Run: the 9 D06 tests, including a fake-clock continuous-typing case, a late acknowledgement, and a simulated full disk against a real project. Not run: the rest of the suite, full checks, native builds, CI.

Limits: the full disk is a raised exception. The warning before closing and "save a copy" have no screen; the coordinator only reports unsaved text. Coalescing across structural changes relies on callers flushing first. Tests were written with the code, not run failing first.
