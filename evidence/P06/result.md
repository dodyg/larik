# P06 Markdown and publishing prototype — signed off 2026-12-25

Date: 2026-12-24. Windows 11 ARM64, Snapdragon X Elite. .NET 11.0.1. Markdig 1.8.0, VYaml 1.6.2, Mermaider 0.20.2, Svg.Skia 6.0.0 (SkiaSharp 4.151.1), DocumentFormat.OpenXml 3.5.1, Fsharp.Citeproc 1.1.0 (commit a7f5a862). Synthetic data. Test files and their hashes: [third-party fixtures](../../tests/fixtures/third-party/README.md).

## Accepted publish diagnostics

With `Fsharp.Citeproc`, publishing raises 47 trim and AOT diagnostics on each target, all in `Microsoft.FSharp.*` (FSharp.Core's reflection-based text formatting). The project owner accepted them on 2026-12-24. They are 27 distinct code and member pairs in [accepted-ilc-warnings.json](../../tools/accepted-ilc-warnings.json); both targets give the same set, and the gate now reports 50 accepted with Goo's three.

Recorded risk:

- Under Native AOT, code that formats F# values by reflection may throw or print less than the managed build. A likely place is an error message from the citation processor.
- The published output matched the managed arm64 build for the sample manuscript. Other styles, inputs and error paths were not exercised.
- An entry matches by code and member, so it also accepts the same diagnostic if other code, `Larik.Core` included, causes it later.
- `Larik.exe` grows from 20.3 MB to 67 MB. The cause of the growth was not measured separately.

Review this again at P07, and whenever FSharp.Core or the citation processor changes.

## What was built

- `Larik.Markdown`: the `larik-md-1` parser configuration, header and paragraph directive removal, a restricted YAML subset, citation syntax, and blocking diagnostics for anything uncertain.
- `Larik.Publishing`: one plan for Markdown and DOCX (citations, bibliography, global footnote numbers, internal links, Mermaid as PNG) and a CSL-JSON sidecar of cited items only.
- `Larik probe-publish <dir> <style.csl>`, added to CI. The style is not shipped with the app.

## Results

91 tests pass (47 registered, 2 proofs), 0 build warnings, both native publishes pass the gate. This includes the P05 reopen fix, merged from its branch.

| Case | Observed |
| --- | --- |
| CommonMark 0.31.2, 652 cases | parser passes all, ignoring the line break Markdig omits after `<li>`; the dialect differs only as a parser with raw HTML disabled does |
| Private header and directive | removed; all other bytes unchanged |
| 14 uncertain or malformed private inputs | disclosure blocked with a line number |
| Unknown source, image, unclosed directive, broken diagram, bad source data | no output, reason reported |
| Same author and year, undated, Arabic author, page and chapter locators | formatted as expected |
| Footnote label repeated across documents | two native Word footnotes; Markdown labels renumbered |
| Sidecar used as the only source | same Markdown, sidecar and DOCX parts; unknown fields kept |
| DOCX | passes the Open XML SDK validator; no private marker in any part |
| SVG with script, file or network reference, DTD or huge size | refused |

| Digest | arm64 native | arm64 managed | x64 native (emulated) |
| --- | --- | --- | --- |
| Markdown | `b40813cd…` | same | same |
| Sidecar | `68a519f2…` | same | same |
| DOCX parts | `3dc2e646…` | same | `6e9263d9…`, only `media/image.png` differs |
| Diagram PNG, 264x312 | `244fc02b…` | same | `7bb6487c…` |

In the diagram, 50 of 82,368 pixels differ between targets, by one colour level. The arm64 image was viewed: layout and shaped Arabic are correct.

## Found while testing

`Fsharp.Citeproc` 1.1.0 gives no year suffix to two works by one author and year that are only ever cited together: it printed `(Hassan 2025, 2025, 14)`. Each work is now also cited alone in the same pass and those extra results are discarded.

## Limits

- DOCX was not opened in Word or another editor.
- Images and asset placements are refused; no asset store exists yet.
- Diagram rendering has size limits but no time or memory limit, and runs in process.
- Diagrams and Word text use system fonts. Bundled fonts are not chosen.
- Writing to disk has no replace confirmation or atomic swap.
- Word counts, metadata patching and backlinks are not built. Only `en-US` terms were exercised.
- The styled Arabic defect seen in the editor under P04 was not looked at.
- CI passed on both runners in [PR 5](https://github.com/dodyg/larik/pull/5). Its x64 runner is Windows Server, and x64 Windows 11 native evidence is missing.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
