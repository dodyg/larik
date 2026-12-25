# L16 AI/Research.cs — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements AIR-01 to AIR-03. Synthetic data only.

Built:

- `Research` over `IChatClient`: an accepted disclosure of the exact request, no tools, no fallback, statements tied to evidence, unknown references marked unverified.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L16/*/*"`. 3 passed, 0 failed. FsCheck seeds are random and none failed.

Limits and not done:

- No model provider is bundled or connected; tests use a fake. No window.
- Nothing is wired into the desktop app, so it is off by default.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
