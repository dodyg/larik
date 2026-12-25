# L02 Scripting.Editor and Core/Query.fs — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements SCR-06, SCR-07. Synthetic data only.

Built:

- `Core/Query.fs`: a parsed, read-only query language. `Scripting.Editor`: live tables of research notes that drop stale runs, and the workspace model (highlighting, completion, help, TypeScript declarations, run and stop, console, grants, history without manuscript text).

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L02/*/*"`. 7 passed, 0 failed. FsCheck seeds are random and none failed.

Limits and not done:

- The workspace is a model. No Goo window draws it or the query tables.
- Nothing is wired into the desktop app, so it is off by default.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
