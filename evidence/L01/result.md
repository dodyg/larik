# L01 Scripting.Hosting and Worker — not signed off

Date: 2026-12-25. Branch feat/scene-planning, up to `4db0fe6`. Windows 11 ARM64, .NET SDK 11.0.101. Requirements SCR-01 to SCR-05. Synthetic data only.

Built:

- `Larik.Scripting.Abstractions`, `.Jint`, `.Worker`, `.Hosting`: script files and packages, grants bound to content and project, a fresh Jint interpreter in one worker process per run, previewed changes applied as one undoable batch.
- The worker runs in a Windows AppContainer with no capabilities inside a job (memory limit, one process, ends with its host). A test confirms it cannot read or write a file of the writer, connect to loopback or start a process. Without the sandbox, scripts do not run.

Run: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release -- --treenode-filter "/*/Larik.Tests.L01/*/*"`. 8 passed, 0 failed. FsCheck seeds are random and none failed.

Window, added later the same day (uncommitted when written):

- The Scripts page asks for each access and lets a script run only as it is now. Grants are kept on the device per script digest and project. Changes a script proposes are shown first and applied as one undo step. The native publish ships the worker in `scripts`.
- It belongs to a module that is off by default.
- Window tests for this task: 3, in `L02.ScriptWindowTests`, all passing. The panel was drawn offscreen on synthetic data and looked at.

Limits and not done:

- CPU time is bounded by wall time only.
- Nobody has used it with mouse and keyboard in a real window.
- Jint 4.18.2 does not compile with Native AOT without new trim and AOT warnings. The worker is published as a self-contained single file instead (checked on ARM64: it runs a script).
- Starting the sandbox registers the container profile `dev.larik.script-worker` for the Windows user and grants it read access to the worker's folder.
- Full checks, proofs, CI and x64 not run. Prerequisite R12 is open; the owner asked for this task anyway.
