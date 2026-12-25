# L02 Scripting.Editor and Core/Query.fs — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements SCR-06, SCR-07. Synthetic data only.

Built:

- `Core/Query.fs`: a parsed, read-only query language. `Scripting.Editor`: live tables of research notes that drop stale runs, and the workspace model (highlighting, completion, help, TypeScript declarations, run and stop, console, grants, history without manuscript text).

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L02/*/*"`. 7 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- The Scripts page: code with highlighting and completion, run and stop, console with errors that lead to their line, tables, history and help. Live tables of a note are in the Library column.
- It belongs to a module that is off by default.
- Window tests for this task: 2, in `L02.ScriptWindowTests`, all passing. The panel was drawn offscreen on synthetic data and looked at.

Limits and not done:

- Nobody has used it with mouse and keyboard in a real window.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
