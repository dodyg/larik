# L10 RemoteContent phase 2 — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements CMS-04 to CMS-06. Synthetic data only.

Built:

- `DraftQueue`: explicit queued draft saves with frozen text, one upload per image, reconciliation of an uncertain answer, no draft save to a live item.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L10/*/*"`. 4 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- A Websites panel: find and download items, save drafts, what was sent and what waits, and descriptions of images on the site. Saving a draft while offline now queues it instead of failing.
- It belongs to a module that is off by default.
- Window tests for this task: 3, in `L10.SiteWindowTests`, all passing. The panel was drawn offscreen on synthetic data and looked at.

Limits and not done:

- Nobody has used it with mouse and keyboard in a real window.
- Tested against an in-memory CMS. No adapter for a real site, so media browsing and editing are exercised only through that fake.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
