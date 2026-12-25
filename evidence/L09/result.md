# L09 Integrations/Delivery — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements ASN-07, ASN-08. Synthetic data only.

Built:

- `DeliveryQueue`: frozen submissions, reconciliation before retry, block on changed permission, dead letter; `WebhookVerifier`: signature, age, scope and replay.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L09/*/*"`. 3 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- The desk panel submits the open document after a yes, without private lines, and shows each delivery with a retry.
- It belongs to a module that is off by default.
- Window tests for this task: 1, in `L08.DeskWindowTests`, all passing. The submission itself was not looked at.

Limits and not done:

- Nobody has used it with mouse and keyboard in a real window.
- No HTTP endpoint or scoped API tokens. The queue is not persisted.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
