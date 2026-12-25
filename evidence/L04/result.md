# L04 Core/Review.fs phase 2 — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements REV-04 to REV-06. Synthetic data only.

Built:

- Priority, owner, mentions, links and attached images of a thread; suggestions that change the text only when accepted against the passage the decider saw, as one undoable step; a dashboard query.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L04/*/*"`. 5 passed, 0 failed. FsCheck seeds are random and none failed.

## Window controls, 2026-12-25

Behind the bundled module "Review suggestions", off until turned on in Library, Modules. With it on, the Revise panel suggests a new text or a cut for the selection, decides a suggestion (accept, edit then accept, defer, reject) against the passage on screen, and has a "Review" group listing threads across the project by filter.

`ReviewWindowTests` (5) with the earlier L04 tests: 10 passed. Related U01, U02, U03, U05, O08 and O11 tests passed. The solution builds with no warnings.

Limits and not done:

- New events: an older build stops replay at them.
- Priority, owner, mentions, links and attached images have no controls in the window.
- The dashboard opens the document at the passage as it is now. It cannot show the revision the thread was made on.
- One person uses the window, so "answered" stays empty until there are other authors.
- The window has not been looked at on screen, and no native publish was run after the controls were added.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
