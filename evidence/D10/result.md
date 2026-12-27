# D10 compile and Markdown export — own tests pass, not signed off

Date: 2026-12-24. Built on D09. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so D10 stays unchecked.

`Core/Compile.fs` orders the binder under the manuscript root, depth first, with inherited exclusion. `Publishing/Markdown.cs` stages UTF-8 beside the destination, asks before replacing, swaps, and puts the previous file back after a half swap. `Publisher.CompileMarkdown` produces Markdown alone through the same private-span filter as publication. `Workspace.ExportMarkdownAsync` joins them.

Run: the 9 D10 tests: order and exclusion, private header, directive and hidden link target left out, uncertain boundary publishes nothing, empty selection, confirmation, locked output, half swap, non-Markdown destination. Not run: P06 publishing tests, although `Publisher` and `MarkdownWriter` changed (a title-only section no longer adds blank lines), the engine digest probe, the rest of the suite, full checks, native builds, CI.

Limits: excluded items are passed in by the caller; no inclusion flag is stored in the project yet. Nothing in the window starts an export. `Workspace.ExportMarkdownAsync` has no test of its own.

## Proof coverage, 2026-12-27

Windows 11 ARM64, DotNetProve 0.1.19, 64-bit width. Synthetic data.

- Publication eligibility stays **unproved**. A throwaway spec that built a two-node binder and called `Compiling.Order` was skipped: `an array of Larik.Contracts.NodeSnapshot needs a flat struct or sealed class with scalar fields`. In its place, `Generated_binders_compile_exactly_what_no_exclusion_covers` (500 cases, seed 20261227, gamma 1000001) compares the order and levels with a definition that walks up from each item. With inherited exclusion broken on purpose it failed.
- Added role proofs for commenting, suggesting and their order.
- The sibling shift of `Tree.place` moved to `Rules.shiftedPosition`, with three proofs: within a folder, the folder left and the folder joined. With `>=` changed to `>` on purpose, two of them were refuted. They do not cover parents or cycles.

Run: D10 10/10, D01 12/12, D05 17/17, O01 9/9, O02 15/15, O04 13/13, P03 2/2, proofs 9 as expected. Not run: the rest of the suite, full checks, native builds, probes, CI.
