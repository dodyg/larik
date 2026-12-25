# L13 RemoteContent phase 5 — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements CMS-09. Synthetic data only.

Built:

- Typed fields, preservation of unmapped fields and a block on incompatible schema drift.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L13/*/*"`. 2 passed, 0 failed. FsCheck seeds are random and none failed.

Limits and not done:

- No schema discovery from a real site and no field editors in a window.
- Nothing is wired into the desktop app, so it is off by default.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
