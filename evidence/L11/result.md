# L11 RemoteContent phase 3 — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements CMS-07. Synthetic data only.

Built:

- Three-way comparison, conditional saves, a warned overwrite where a site cannot check, and a preview contract.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L11/*/*"`. 2 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- Compare shows both texts and offers to combine, keep mine or take the site's. It is refused when private lines would be lost. The connector's preview is shown as text.
- It belongs to a module that is off by default.
- Window tests for this task: 2, in `L10.SiteWindowTests`, all passing. The panel was drawn offscreen on synthetic data and looked at.

Limits and not done:

- The preview is shown as the text the connector returns, not as a rendered page.
- Nobody has used it with mouse and keyboard in a real window.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
