# L04 Core/Review.fs phase 2 — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements REV-04 to REV-06. Synthetic data only.

Built:

- Priority, owner, mentions, links and attached images of a thread; suggestions that change the text only when accepted against the passage the decider saw, as one undoable step; a dashboard query.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L04/*/*"`. 5 passed, 0 failed. FsCheck seeds are random and none failed.

Limits and not done:

- New events: an older build stops replay at them. No window shows any of this.
- Nothing is wired into the desktop app, so it is off by default.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
