# L17 AI/Connectors.cs — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements AIR-06, AIR-07. Synthetic data only.

Built:

- `ResearchConnectors` with an MCP client adapter: allowed read-only tools, shown arguments, revocation that discards late answers; optional classification labelled as an estimate.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L17/*/*"`. 4 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- Research servers are connected by an https address, each tool is allowed by itself, and a lookup is shown before it runs.
- It belongs to a module that is off by default.
- Window tests for this task: 1, in `L16.AssistantWindowTests`, all passing. Only the form to connect was looked at.

Limits and not done:

- Nobody has used it with mouse and keyboard in a real window.
- The MCP client is in `Larik.AI.Mcp`, which the app does not ship, because no shipped assembly may refer to the network. The form to connect by address appears only in a build that supplies it.
- Tested with an in-process MCP server. No remote server was contacted, and the HTTP transport was not exercised.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
