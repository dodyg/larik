# L06 Application/Reviews phase 4 — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements REV-09, REV-10. Synthetic data only.

Built:

- `ReviewRounds`: distinct approvals, changes requested, cancellation, follow-up rounds, outdated on content change, and in-app notices kept once per event, person and kind.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L06/*/*"`. 2 passed, 0 failed. FsCheck seeds are random and none failed.

Limits and not done:

- Rounds are not persisted and no window shows them.
- Nothing is wired into the desktop app, so it is off by default.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
