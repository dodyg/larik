# L12 RemoteContent phase 4 — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements CMS-08. Synthetic data only.

Built:

- `LivePublishing`: a person's one-use confirmation per action, revision and schedule; permission and revision checked at delivery; time zones with skipped and repeated times refused.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L12/*/*"`. 3 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- Submit, publish, schedule and take offline each show the exact action and wait for a yes. An action with no answer is asked about, not repeated.
- It belongs to a module that is off by default.
- Window tests for this task: 1, in `L10.SiteWindowTests`, all passing. The panel was drawn offscreen on synthetic data and looked at.

Limits and not done:

- Confirmations are held in memory.
- Nobody has used it with mouse and keyboard in a real window.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
