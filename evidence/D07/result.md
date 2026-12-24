# D07 workspace and buffers — own tests pass, not signed off

Date: 2026-12-24. Built on D06. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so D07 stays unchecked.

`Desktop/Workspace.cs` creates the three starters, opens and closes a project, shows documents in two panes, saves on switch and close, and keeps carets and the last document in per-device preferences outside the project. `Editor/Buffers.cs` keeps one buffer per document and says why typing undo ended on replacement and close. `Larik open <directory>` shows a plain window over it.

Run: the 9 D07 tests: starters reopen, exact pasted text after reopen, second writer refused, two selections, undo across switches, full disk keeps the project open and can save a copy. A test run first showed that typing after a replacement was not saved; fixed.

Not run: the window itself was built but never opened or checked by eye. No rest of suite, full checks, native build or CI. Soft wrapping, IME, keyboard and screen reader behaviour are not verified, and the P04 open items (very long paragraph, Arabic styling) remain. Scroll positions are not remembered, only carets. Tests were mostly written with the code.
