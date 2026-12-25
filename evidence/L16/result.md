# L16 AI/Research.cs — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements AIR-01 to AIR-03. Synthetic data only.

Built:

- `Research` over `IChatClient`: an accepted disclosure of the exact request, no tools, no fallback, statements tied to evidence, unknown references marked unverified.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L16/*/*"`. 3 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- The Research assistant panel shows the whole request before it is sent, marks statements without a source, and estimates topics only after a yes.
- It belongs to a module that is off by default.
- Window tests for this task: 2, in `L16.AssistantWindowTests`, all passing. The panel was drawn offscreen on synthetic data and looked at.

Limits and not done:

- No model provider is bundled or connected; tests use a fake.
- Nobody has used it with mouse and keyboard in a real window.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
