# L03 Protocol, Sync and Server — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements SYN-01 to SYN-06. Synthetic data only.

Built:

- `Larik.Protocol` (messages and three-way merge), `Larik.Sync` (consent, outbox, cursor, conflicts, a desktop project replica) and `Larik.Server` (`ProjectHub`: order, receipts, roles, verified uploads).
- `tools/Compare-WasmFixtures.ps1`: a WebAssembly build of the protocol gives the same serialized and merged output as the desktop (2800 characters, run in Node).

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L03/*/*"`. 9 passed, 0 failed. FsCheck seeds are random and none failed.

Limits and not done:

- The SharpFlare staging test was not run: no Worker, Durable Object or R2 adapter is built and nothing was deployed. The plan requires that before a remote release.
- No browser editor, no HTTP transport, no authentication. The hub keeps its state in memory.
- Review threads and project history are not synchronized. Edits to adjacent lines are treated as a conflict.
- Nothing is wired into the desktop app, so it is off by default.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
