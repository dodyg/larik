# D10 compile and Markdown export — own tests pass, not signed off

Date: 2026-12-24. Built on D09. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so D10 stays unchecked.

`Core/Compile.fs` orders the binder under the manuscript root, depth first, with inherited exclusion. `Publishing/Markdown.cs` stages UTF-8 beside the destination, asks before replacing, swaps, and puts the previous file back after a half swap. `Publisher.CompileMarkdown` produces Markdown alone through the same private-span filter as publication. `Workspace.ExportMarkdownAsync` joins them.

Run: the 9 D10 tests: order and exclusion, private header, directive and hidden link target left out, uncertain boundary publishes nothing, empty selection, confirmation, locked output, half swap, non-Markdown destination. Not run: P06 publishing tests, although `Publisher` and `MarkdownWriter` changed (a title-only section no longer adds blank lines), the engine digest probe, the rest of the suite, full checks, native builds, CI.

Limits: excluded items are passed in by the caller; no inclusion flag is stored in the project yet. Nothing in the window starts an export. `Workspace.ExportMarkdownAsync` has no test of its own.
