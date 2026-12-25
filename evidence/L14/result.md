# L14 Integrations/Connectors — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements ASN-09. Synthetic data only.

Built:

- Import of an authorized image through the project's own checks; delivery of an approved revision once, as a draft. An approval sends nothing.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L14/*/*"`. 2 passed, 0 failed. FsCheck seeds are random and none failed.

Limits and not done:

- Tested with an in-memory library and CMS.
- Nothing is wired into the desktop app, so it is off by default.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
