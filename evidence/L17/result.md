# L17 AI/Connectors.cs — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements AIR-06, AIR-07. Synthetic data only.

Built:

- `ResearchConnectors` with an MCP client adapter: allowed read-only tools, shown arguments, revocation that discards late answers; optional classification labelled as an estimate.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L17/*/*"`. 4 passed, 0 failed. FsCheck seeds are random and none failed.

Limits and not done:

- Tested with an in-process MCP server. No remote server was contacted, and the HTTP transport was not exercised.
- Nothing is wired into the desktop app, so it is off by default.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
