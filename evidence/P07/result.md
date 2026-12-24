# P07 combined probe and decisions — not passed: x64 Windows 11 and clean offline machines missing

Date: 2026-12-24. Based on the P06 branch (PR 5, not merged at this time). Synthetic data only.

## Hardware and toolchain

Windows 11 10.0.26300 ARM64, ASUS Zenbook A14 UX3407RA, Snapdragon X Elite (12 cores), 31.6 GB RAM, Adreno X1-85 driver 31.0.112.0, NVMe SSD, Balanced power plan. .NET SDK 11.0.101, MSVC 14.52.37025. Full list: [P01](../P01/result.md). The x64 build runs under emulation here.

## Combined probe

`Larik probe-all` runs the engine and replay, storage with index and archive, publication, R3 cancellation, word counting and an offscreen two-pane editor drawing in one Native AOT process. It passed on both targets and replaces the three separate probe steps in CI. Both publishes pass the diagnostic gate with 50 accepted entries.

## Proposed baselines

30 consecutive runs per target on this machine, no failures. Each run is a new process on a warm file cache. Cold trials were not taken. **These are proposals until the owner reviews them.**

| Stage | arm64 p50 / p95 ms | x64 emulated p50 / p95 ms | arm64 bytes allocated |
| --- | --- | --- | --- |
| Engine and replay | 15 / 21 | 16 / 23 | 378 K |
| Storage, index, archive | 122 / 132 | 143 / 156 | 7.1 M |
| Publication | 155 / 166 | 229 / 239 | 196 M |
| Cancellation (mostly the configured pause) | 260 / 268 | 261 / 279 | 3 K |
| Editor offscreen drawing | 33 / 40 | 48 / 59 | 4.9 M |
| Peak working set | 80.8 / 82.9 MB | 96.4 / 96.8 MB | |
| Published binaries | 85.0 MB (`Larik.exe` 67.2 MB) | 87.5 MB | |

Interactive typing, scrolling and paste figures are in [P04](../P04/result.md). The P1 fixture suite in the validation strategy is not built.

## Segmentation

Count segments that hold a letter or digit. Implemented as `WordCounter` and held by [WordCountTests](../../tests/Larik.Tests/P07/WordCountTests.cs).

| Text | Words | Note |
| --- | --- | --- |
| `don't stop`, `don’t stop` | 2 | apostrophe joins |
| `a well-known state-of-the-art tool` | 4 | single hyphens join |
| `yes -- no - maybe` | 3 | dashes do not |
| `3.14 and 1,000 items, e.g. U.S.A.` | 6 | |
| `anak-anak bermain di taman` | 4 | Indonesian reduplication counts once |
| `محمد كتب الكتاب` | 3 | |
| `我喜欢读书` | 5 | one per Han character |
| `これは本です` | 6 | one per Kana or Han character |
| `한국어 단어` | 2 | spaced Hangul |
| `ภาษาไทย and English` | 3, approximate | Thai, Lao and Khmer need a dictionary |

Body and footnote words are counted apart. Private headers and directives, destinations, alt text, citations and Mermaid blocks count nothing. Other code blocks count.

`WordCounter` follows the parts of UAX #29 these cases need. It is **not** a conforming implementation and was not run against `WordBreakTest.txt`.

## Processor and style

| Choice | Value | State |
| --- | --- | --- |
| Citation processor | Fsharp.Citeproc 1.1.0, commit `a7f5a862` | Its 47 publish diagnostics were accepted by the owner; adopting it is still to be confirmed |
| Style | Chicago author-date, 18th edition, styles commit `cb48cd7d`, SHA-256 `002fade7…` | Proposed. Used as a test fixture, not shipped |
| Year-suffix defect | Worked around in `Citations.cs` | Recheck when the processor changes |

Not supported in citations: prefixes, suffixes, suppressed authors, in-text author form, and locators other than page, chapter and section.

## Warning dispositions

| Entries | Source | Disposition |
| --- | --- | --- |
| 3 | Goo 0.34.2 | Accepted during P04 |
| 27 (47 diagnostics) | FSharp.Core via Fsharp.Citeproc | Accepted by the owner, risk in [P06](../P06/result.md) |

## Licenses

[licenses.md](licenses.md). Notice files are not yet shipped, which blocks release.

## The six gates

| Gate | State | Missing |
| --- | --- | --- |
| Platform | partly | x64 Windows 11, clean offline machines |
| Editor | partly, P04 passed by owner decision | long single paragraph crash, styled Arabic defect, IME, screen reader, manual checks |
| Data | partly | disk full, power loss, x64 Windows 11 |
| Documents | partly | DOCX not opened in Word, x64 Windows 11 |
| Citations | partly | x64 Windows 11, processor confirmation |
| Verification | local and CI checks pass | see [P03](../P03/result.md) |

## Consequence

P07 stays unchecked, and D01 depends on it. Starting D01 needs either the missing evidence or an owner decision to continue without it.
