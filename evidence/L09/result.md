# L09 Integrations/Delivery — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements ASN-07, ASN-08. Synthetic data only.

Built:

- `DeliveryQueue`: frozen submissions, reconciliation before retry, block on changed permission, dead letter; `WebhookVerifier`: signature, age, scope and replay.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L09/*/*"`. 3 passed, 0 failed. FsCheck seeds are random and none failed.

Limits and not done:

- No HTTP endpoint or scoped API tokens. The queue is not persisted.
- Nothing is wired into the desktop app, so it is off by default.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
