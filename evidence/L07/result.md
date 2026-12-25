# L07 Core/Templates.fs phase 5 — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements REV-11. Synthetic data only.

Built:

- Versioned templates with stages and checks; a round keeps its own copy.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L07/*/*"`. 2 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- Review forms with stages and checks are edited in the Revise column and kept on the device. A round keeps the version it was asked with.
- It belongs to a module that is off by default.
- Window tests for this task: 1, in `L06.RoundWindowTests`, all passing. The forms were not looked at.

Limits and not done:

- Nobody has used it with mouse and keyboard in a real window.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
