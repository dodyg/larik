# Working on Larik

Start with [the plan](IMPLEMENTATION-PLAN.md) and its linked contracts. The repository begins as documentation. All solution paths below are proposed until P02. Keep the six source documents intact unless explicitly revising the specification.

## Resume and finish

1. Run `git status --short --branch` and inspect the diff and applicable local instructions. Preserve unrelated edits. Read the latest handoff and prerequisite reports. Choose the first authorized unchecked task with all prerequisites passed. Keep protection and later branches disabled by default.
2. Read its full acceptance rows and corresponding architecture section. Write a failing synthetic case first. Change only the owning module and necessary tests. Verify candidate APIs from pinned sources. Record uncertainty instead of inventing signatures or weakening gates.
3. Run relevant checks below. Review staged and unstaged diffs, new files and `git diff --check`. Add redacted evidence and update the plan checkbox only after passing. Record failures, recovery steps and next task even if blocked. Keep IDs stable and refresh line links after approved spec changes. Follow the user's commit instructions.

## Build and verify

For docs only, check relative targets and requirement line anchors, unique coverage, earlier prerequisites and whitespace. No application build exists at intake. For P01 use the preflight in the plan. From P02 use PowerShell at repository root on matching Windows 11 native runners with the pinned .NET 11 SDK and C++ tools. Run each command separately and stop on nonzero exit.

~~~powershell
dotnet restore Larik.slnx
dotnet build Larik.slnx -c Release --no-restore
# Runs TUnit (with FsCheck) and DotNetProve, then fails on missing, skipped or undecided results.
./tools/Invoke-Checks.ps1
./tools/Test-ReportGate.ps1
# On x64 use win-x64. On ARM64 use win-arm64.
$rid = 'win-x64'
# Fails on any trim or AOT diagnostic not listed in tools/accepted-ilc-warnings.json.
./tools/Publish-Native.ps1 -Rid $rid
# Published smoke path. The directory must be new or empty.
& "artifacts/$rid/Larik.exe" probe "artifacts/probe-$rid-$(Get-Random)"
# Storage, search and archive on synthetic data.
& "artifacts/$rid/Larik.exe" probe-data "artifacts/probe-data-$rid-$(Get-Random)"
# Markdown and publishing with the pinned test style. Compare the digests across targets.
& "artifacts/$rid/Larik.exe" probe-publish "artifacts/probe-publish-$rid-$(Get-Random)" tests/fixtures/third-party/chicago-author-date.csl
# All of the above plus cancellation, counting and offscreen editor drawing, with timings.
& "artifacts/$rid/Larik.exe" probe-all "artifacts/probe-all-$rid-$(Get-Random)" tests/fixtures/third-party/chicago-author-date.csl --expect f850c76a3d3acaf0d75c64947200964edbde895db3e4abca736a3172e32fb64a
~~~

Tests alone: `dotnet run --project tests/Larik.Tests/Larik.Tests.csproj -c Release --no-build`. Proofs alone: `dotnet tool restore` then `dotnet dotnet-prove tests/Proofs/bin/Release/net11.0/Larik.Proofs.dll`. UI tests run without a display on Goo's `HeadlessWindowHost`, following its [testing guide](https://github.com/obselate/goo/blob/main/docs/guides/testing.md): derive a window test from `tests/Larik.Tests/HeadlessScreen.cs` and mark its class `[NotInParallel]`. Add each required test and proof to `tests/required-checks.json`. Capture FsCheck seeds, minimized cases, relevant proofs and golden diffs per change. Keep verification tools out of shipping artifacts. Launch published binaries offline on clean machines without a runtime. Never substitute a managed build for native evidence. Follow [validation](larik-validation-strategy.md) for nightly and release checks.

## Boundaries and safety

- Use one application. Keep Larik.Contracts independent with versioned C# records and generated JSON. Larik.Core.fsproj is deterministic F# 11 behind a small .NET facade. Inject time and IDs. Keep I/O, clocks, observers and third-party types outside. Order F# compile items explicitly.
- C# 15 Application owns use cases and ports. Desktop composes Goo Widgets, Editor owns Goo, Reactive alone references R3. Cancel scopes and reject stale results on the UI dispatcher. Storage owns SQL and the serialized writer. Only durable commit permits Saved. Replay has no external effects.
- Preserve exact Markdown, stable IDs, unknown fields and historical readers. SQLite owns project state. Use verified copies for migrations and fault tests. Never open a live user project for testing, discard sidecars, reset history or delete pinned originals. Keep experiments in disposable directories.
- Use only synthetic or licensed fixtures. Keep content, filenames, credentials, local caches, binaries and private reports out of Git and logs. No telemetry, automatic uploads, remote fetches or external delivery. Treat imported metadata as untrusted. Filter before handing data to exporters or extensions. Fail closed on uncertain boundaries. Require exact human consent for any AI-originated edit.
- Stop on corruption, saved loss, replay mismatch, disclosure or unexpected traffic. Preserve sanitized reproduction evidence. Reopen the affected task and invalidate dependent sign-offs until rerun.
