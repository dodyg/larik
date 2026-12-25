# L13 RemoteContent phase 5 — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements CMS-09. Synthetic data only.

Built:

- Typed fields, preservation of unmapped fields and a block on incompatible schema drift.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L13/*/*"`. 2 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- Editors for typed fields. A changed schema is shown and stops the save until the writer accepts it.
- It belongs to a module that is off by default.
- Window tests for this task: 1, in `L10.SiteWindowTests`, all passing. The field editors were not looked at.

Limits and not done:

- No schema discovery from a real site.
- Nobody has used it with mouse and keyboard in a real window.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
