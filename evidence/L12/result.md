# L12 RemoteContent phase 4 — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements CMS-08. Synthetic data only.

Built:

- `LivePublishing`: a person's one-use confirmation per action, revision and schedule; permission and revision checked at delivery; time zones with skipped and repeated times refused.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L12/*/*"`. 3 passed, 0 failed. FsCheck seeds are random and none failed.

Limits and not done:

- Confirmations are held in memory. No window.
- Nothing is wired into the desktop app, so it is off by default.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
