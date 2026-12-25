# L05 Server/Reviews phase 3 — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements REV-07, REV-08. Synthetic data only.

Built:

- `GuestReviews`: frozen scopes, identity-bound expiring invitations, filtered search, feed and images, refusal of replies that arrive after revocation.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L05/*/*"`. 3 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- No desktop window belongs to this task: a guest reads in a browser. Rounds with people, scope and due dates are in the Revise column, see [L06](../L06/result.md).

Limits and not done:

- No browser client for a guest. State is in memory and there is no authentication.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
