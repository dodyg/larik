# P01 preflight

Date: 2026-12-24. Base commit: `e8cdc78`, branch `docs/larik-implementation-plan`, clean before this task. No application build exists, so there are no tests, seeds or hashes.

**Result: not passed.** The ARM64 target is verified. No x64 Windows 11 native runner has been checked. P01 stays unchecked and P02 stays blocked.

## ARM64 machine (observed)

| Item | Value |
| --- | --- |
| OS | Windows 11 Home Single Language, 10.0.26300, ARM64 |
| Hardware, proposed reference | ASUS Zenbook A14 UX3407RA, Snapdragon X Elite X1E78100 (12 cores), 31.6 GB RAM |
| GPU | Qualcomm Adreno X1-85, driver 31.0.112.0. `vulkan-1.dll` present |
| Storage | NVMe SSD, 954 GB |
| Power | Balanced plan |
| .NET SDK | 11.0.101 (`dotnet --list-sdks` also shows 8.0.428, 10.0.100-rc.1, 10.0.116). Host 11.0.1 arm64 |
| C++ | MSVC 14.52.37025, compiler 19.52.37035, Visual Studio 18 Insiders |
| Windows SDK | 10.0.26100.0 with arm64, x64 and x86 libraries |

`cl.exe` and `link.exe` resolve after `vcvarsall.bat arm64` under `VC\Tools\MSVC\14.52.37025\bin\HostARM64\arm64`. After `vcvarsall.bat arm64_amd64` the x64 tools resolve under `HostARM64\x64`. Git's unrelated `link.exe` is also on PATH, after the MSVC one. `vcvarsall.bat` warns that `vswhere.exe` is not on PATH.

Visual Studio Build Tools 2026 (18.13) is installed too. `vswhere -latest -prerelease` selects the Insiders install, a prerelease toolchain.

## x64 target (gap)

- No x64 Windows 11 hardware has been checked. This machine can cross-compile x64 and run it under emulation. Neither counts as a matching native runner.
- The repository (`dodyg/larik`, public) has no self-hosted runners and no workflows. GitHub's hosted `windows-11-arm` image matches ARM64. Its hosted x64 Windows images are Windows Server, not Windows 11.

## Dependency inventory

Versions are the latest stable on nuget.org on 2026-12-24. Licenses come from each package's nuspec. Listing a package does not show that it restores, runs or survives Native AOT. That is unverified until P02 to P06.

| Dependency | Version | License | Notes |
| --- | --- | --- | --- |
| .NET SDK | 11.0.101 (runtime 11.0.1, 2026-12-08) | MIT | STS release |
| FSharp.Core | 11.0.102 | MIT | |
| Goo | 0.34.2 | MIT | Targets net10.0 and net11.0. Commit `c6ecf68` |
| Goo.Widgets | 0.25.0 | MIT | Declares Goo 0.34.0. Commit `c46a931` |
| R3 | 1.3.1 | MIT | Matches the architecture pin. No net11.0 asset, net8.0 applies |
| LeanCorpus | 4.2.2 | Apache-2.0 (license file) | Commit `c7d6bbd` |
| Microsoft.Data.Sqlite | 11.0.1 | MIT | Uses SQLitePCLRaw 3.0.5 (Apache-2.0), SQLite 3.53.4 (public domain) |
| Markdig | 1.8.0 | BSD-2-Clause | |
| VYaml | 1.6.2 | MIT | |
| Mermaider | 0.20.2 | MIT | Depends on Sugiyama 0.20.2 |
| Svg.Skia | 6.0.0 | MIT | Rasterizer candidate. Declares SkiaSharp 4.151.1 and HarfBuzzSharp 14.4.0 |
| SkiaSharp | 4.159.0 | MIT | Latest. The pair with Svg.Skia is untested |
| DocumentFormat.OpenXml | 3.5.1 | MIT | |
| TUnit | 1.95.10 | MIT | Test only |
| FsCheck | 3.6.0 | BSD-3-Clause | Test only |
| DotNetProve | 0.1.18 | MIT | Development tool only. win-x64 and win-arm64 packages exist |
| Fsharp.Citeproc | 1.1.0 | MIT | Citation processor candidate. Young package, AOT unverified |
| Source Serif 4, Amiri, IBM Plex Sans, Sans Arabic, Mono | not chosen | SIL OFL 1.1 per architecture | Not downloaded. Releases and hashes still to pin |

Deferred branches (Jint, Microsoft.Extensions.AI, MCP SDK, SharpFlare) are not inventoried.

## Draft decisions, to be reviewed at P07

**Segmentation.** Count Unicode UAX #29 word segments that contain a letter or digit. Contractions (`don't`) count once. Segments joined by single hyphens (`well-known`) count once, a tailoring of UAX #29. Arabic and Indonesian follow the same rule. In unspaced scripts, count each Han or Kana character. Thai, Lao and Khmer need a dictionary and are outside the launch languages, so their counts are marked approximate.

**Citation style.** Chicago author-date, from a pinned commit of the CSL styles repository (CC BY-SA 3.0, which needs attribution). The exact file, edition, hash and processor are still open. P06 has to show that the processor renders it offline.

## Decision, 2026-12-24

The project owner chose to continue P02 and later work on ARM64. x64 is cross-compiled locally and built by CI. P01 and P02 stay unchecked until native x64 Windows 11 evidence exists. No acceptance gate is weakened.
