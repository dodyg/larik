# L06 Application/Reviews phase 4 — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements REV-09, REV-10. Synthetic data only.

Built:

- `ReviewRounds`: distinct approvals, changes requested, cancellation, follow-up rounds, outdated on content change, and in-app notices kept once per event, person and kind.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L06/*/*"`. 2 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- Review rounds in the Revise column: ask, decide, follow up, cancel, an overdue filter and what happened. They are kept with the project.
- It belongs to a module that is off by default.
- Window tests for this task: 3, in `L06.RoundWindowTests`, all passing. The panel was drawn offscreen on synthetic data and looked at.

Limits and not done:

- The writer notes the decisions of other people. Nobody is contacted.
- Nobody has used it with mouse and keyboard in a real window.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
