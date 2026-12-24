# P02 create slice

Date: 2026-12-24. Base commit `97287b9` plus the commit that adds this file. Platform and toolchain as in [P01](../P01/result.md): Windows 11 ARM64, .NET SDK 11.0.101, MSVC 14.52.37025.

**Result: not passed.** Every check run here and in CI succeeded. P02 stays unchecked because P01 is open, no x64 Windows 11 machine has run it and no clean offline machine was used.

## What was built

`Larik.slnx` with Contracts (C#), Core (F#), Application, Storage, Desktop (console probe for now) and the TUnit project. One create command goes through generated JSON, `decide`, `apply`, a SQLite commit, reopen and replay. Storage is a feasibility store for disposable directories. It is not the v1 project format.

## Commands and results

The restore, build, test and publish commands in `AGENTS.md`, run from a tree with no `bin`, `obj` or `artifacts`, then `Larik.exe probe <new-directory> --expect <digest>` for each target.

| Check | Expected | Observed |
| --- | --- | --- |
| Tests before the behavior existed (stubs) | fail | 13 failed of 13 |
| Release build | no warnings | 0 warnings, 0 errors |
| Tests | pass | 13 passed, 0 failed, 0 skipped |
| Publish win-arm64, win-x64 | no trim or AOT warnings | 0 and 0 |
| Probe win-arm64 (native) | exit 0 | exit 0, `nativeAot=True`, version 2 |
| Probe win-x64 (**emulated**) | same digest | exit 0, same digest |

Digest over canonical state and both committed batches: `554dcd92811ea0fbb175fc218e1e728058138ca3923e13296426cf830629cfd6`. It covers fixed IDs, a fixed time and a title with a combining mark, Arabic and a non-BMP character. The probe also checks that a stale base is rejected with the version unchanged. There is no random input, so there is no seed. Test source SHA-256: `0a1191ef1832ee197eb69315aedf097ed1815633165c6fd81c610d59d5d4b78a`.

## Sizes and allocations

| | win-arm64 | win-x64 |
| --- | ---: | ---: |
| `Larik.exe` bytes | 4,502,528 | 4,375,552 |
| `e_sqlite3.dll` bytes | 1,816,064 | 1,972,224 |
| Managed bytes allocated by the probe flow | 395,184 | 395,136 |

The publish folder also holds `.pdb` files (about 17 MB for `Larik.pdb`). Installer packaging has to leave them out. No test package is in the output.

## Trim and AOT warnings

The first ARM64 publish failed with 47 ILC errors, all in `FSharp.Core` (`sformat.fs`, `printf.fs`, `reflect.fs`): IL2055 1, IL2060 5, IL2067 9, IL2070 14, IL2072 3, IL2075 5, IL2080 1, IL3050 9. F# generates a `%A`-based `ToString` for records and unions, which roots that reflection code. `--reflectionfree` in `Larik.Core.fsproj` removes the generated members and all 47 diagnostics. Nothing is suppressed. Warnings stay errors, so a later `printf "%A"` fails the publish. FSharp.Core has no `ToString` detail for engine records, so diagnostics must format values explicitly.

## CI, 2026-12-24

[run 51542055496](https://github.com/dodyg/larik/actions/runs/51542055496) on commit `47c8069` passed both jobs on the first attempt, with no annotations.

| | win-x64 | win-arm64 |
| --- | --- | --- |
| Runner | Windows Server 2025 (`windows-2025-vs2026`), native x64 | Windows 11 ARM64 (`windows-11-vs2026-arm64`) |
| Build and publish | 0 warnings, 0 errors | 0 warnings, 0 errors |
| Probe | exit 0, `nativeAot=True`, expected digest | exit 0, `nativeAot=True`, expected digest |
| Probe allocations, bytes | 388,312 | 388,336 |

The x64 digest is now confirmed on native x64 hardware, on Windows Server. The hosted runners have .NET installed, so neither job is the clean-machine launch.

## Open

- x64 Windows 11 native run (P01 gate).
- Both binaries launched offline on clean machines with no .NET runtime. Here `DOTNET_ROOT` was pointed at a missing folder on one earlier run, which is not the same thing.
- Unknown JSON fields are not yet preserved. That is D01.

## Next

P03. Its consumers of this slice are the FsCheck properties and proof checks.
