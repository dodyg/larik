# L08 Integrations/Desk — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements ASN-04 to ASN-06. Synthetic data only.

Built:

- `DeskInbox`: inbox across desks filtered by access, accept, decline, start, create or link a project once, offline changes and cancellation that keep the draft.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L08/*/*"`. 3 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- An Assignment desks panel: inbox, filters, accept, decline, start, link a document, and make a project with the brief.
- It belongs to a module that is off by default.
- Window tests for this task: 2, in `L08.DeskWindowTests`, all passing. The panel was drawn offscreen on synthetic data and looked at.

Limits and not done:

- Tested against an in-memory desk, not an existing one. The inbox is not persisted and needs an open project. No web.
- Nobody has used it with mouse and keyboard in a real window.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
