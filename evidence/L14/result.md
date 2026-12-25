# L14 Integrations/Connectors — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements ASN-09. Synthetic data only.

Built:

- Import of an authorized image through the project's own checks; delivery of an approved revision once, as a draft. An approval sends nothing.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L14/*/*"`. 2 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- An Image libraries panel shows author, license and source before an image is added. The text a round approved can be sent once, and only when asked.
- It belongs to a module that is off by default.
- Window tests for this task: 2, in `L10.SiteWindowTests`, all passing. The panel was drawn offscreen on synthetic data and looked at.

Limits and not done:

- Nobody has used it with mouse and keyboard in a real window.
- Tested with an in-memory library and CMS.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
