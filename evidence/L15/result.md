# L15 Application/Approval.cs — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements AIR-04, AIR-05. Synthetic data only.

Built:

- `Origin` follows the flow of control; the project writer, the session, stored originals, extension data, the editor buffer, exports, remote queues, delivery, synchronization and script grants refuse a model's flow.
- `Approvals`: proposals kept apart, a preview of the exact difference, a one-use authorization bound to person, project, payload, base revisions and five minutes, applied as one attributed, undoable step.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L15/*/*"`. 3 passed, 0 failed. FsCheck seeds are random and none failed.

Limits and not done:

- The guard depends on every adapter entering `Origin.Ai` for model work, as `Larik.AI` does. Code that captured its context before the flow began (a long-running consumer) does not carry it.
- No window shows the diff.
- Nothing is wired into the desktop app, so it is off by default.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
