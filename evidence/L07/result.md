# L07 Core/Templates.fs phase 5 — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements REV-11. Synthetic data only.

Built:

- Versioned templates with stages and checks; a round keeps its own copy.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L07/*/*"`. 2 passed, 0 failed. FsCheck seeds are random and none failed.

Limits and not done:

- Templates are not persisted and no window edits them.
- Nothing is wired into the desktop app, so it is off by default.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
