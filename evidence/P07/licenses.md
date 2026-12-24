# Shipped dependency licenses

Generated on 2026-12-24 from the restored win-x64 and win-arm64 package graph of `Larik.Desktop`, reading each nuspec. Only packages that put a file in the output are listed. This is an inventory, not a legal review.

| Package | Version | License | Notice file in the package |
| --- | --- | --- | --- |
| DocumentFormat.OpenXml.Framework | 3.5.1 | MIT |  |
| DocumentFormat.OpenXml | 3.5.1 | MIT |  |
| ExCSS | 4.3.2 | MIT |  |
| Fsharp.Citeproc | 1.1.0 | MIT |  |
| FSharp.Core | 11.0.102 | MIT |  |
| Goo.Widgets | 0.25.0 | MIT |  |
| Goo | 0.34.2 | MIT | THIRD-PARTY-NOTICES.md |
| HarfBuzzSharp.NativeAssets.Win32 | 14.4.0 | MIT | THIRD-PARTY-NOTICES.txt |
| HarfBuzzSharp | 14.4.0 | MIT |  |
| LeanCorpus | 4.2.2 | Apache-2.0 (license file) | THIRD-PARTY-NOTICES.md |
| Markdig | 1.8.0 | BSD-2-Clause |  |
| Mermaider | 0.20.2 | MIT |  |
| Microsoft.Data.Sqlite.Core | 11.0.1 | MIT |  |
| Microsoft.Extensions.ObjectPool | 11.0.1 | MIT | THIRD-PARTY-NOTICES.txt |
| R3 | 1.3.1 | MIT |  |
| ShimSkiaSharp | 6.0.0 | MIT |  |
| SkiaSharp.NativeAssets.Win32 | 4.151.1 | MIT | THIRD-PARTY-NOTICES.txt |
| SkiaSharp | 4.151.1 | MIT |  |
| SQLite | 3.53.4 | Public domain (license file) |  |
| SQLitePCLRaw.config.e_sqlite3 | 3.0.5 | Apache-2.0 |  |
| SQLitePCLRaw.core | 3.0.5 | Apache-2.0 |  |
| SQLitePCLRaw.provider.e_sqlite3 | 3.0.5 | Apache-2.0 |  |
| Sugiyama | 0.20.2 | MIT | THIRD-PARTY-NOTICES.md |
| Svg.Animation | 6.0.0 | MIT |  |
| Svg.Custom | 6.0.0 | MS-PL |  |
| Svg.Model | 6.0.0 | MIT |  |
| Svg.SceneGraph | 6.0.0 | MIT |  |
| Svg.Skia | 6.0.0 | MIT |  |
| System.IO.Packaging | 10.0.2 | MIT | THIRD-PARTY-NOTICES.txt |
| Unicode.Bidi | 0.4.0 | MIT | THIRD-PARTY-NOTICES.md |
| VYaml.Annotations | 1.6.2 | MIT |  |
| VYaml | 1.6.2 | MIT |  |

## Native binaries

| File | From |
| --- | --- |
| `SDL3.dll`, `goo-harfbuzz.dll`, `goo-harfbuzz-gpu.dll` | Goo 0.34.2 (`THIRD-PARTY-NOTICES.md`, HarfBuzz `COPYING`) |
| `libSkiaSharp.dll` | SkiaSharp.NativeAssets.Win32 4.151.1 |
| `libHarfBuzzSharp.dll` | HarfBuzzSharp.NativeAssets.Win32 14.4.0 |
| `e_sqlite3.dll` | SQLite 3.53.4 |

## Open before release

- The published folder carries no license or notice files. MIT, BSD, Apache-2.0 and MS-PL require them to travel with the binaries.
- `Svg.Custom` is under MS-PL, unlike the rest of the `Svg.*` packages. Confirm that its terms are acceptable.
- Licenses of components inside the native binaries are only those the notice files declare. They were not checked one by one.
- Fonts are not chosen or bundled.
