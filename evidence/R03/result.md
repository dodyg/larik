# R03 Mermaid preview — signed off 2026-12-25

Date: 2026-12-24. Branch feat/r01-publication. Windows 11 ARM64. Synthetic diagrams. R03 stays unchecked, as do its prerequisites.

Built: `Markdown/Diagrams.cs` finds mermaid fences and names each by the digest of its code, so a picture is shown only for the code it was drawn from. The Library column has Diagrams: after a 400 ms pause in typing the open document's blocks are drawn off the UI thread with the existing strict renderer; unchanged blocks are not drawn again; a newer edit drops the older work. An error shows the document line. Pictures are files in the disposable cache. The text is never changed.

Run: R03 4/4 (flowchart and sequence drawn, text unchanged; a broken block has a line and no picture while the other stays, and repair recovers; diagrams are not counted; cancelled work stops) and related P06, U01, U04 tests. Proofs, full checks, CI, native publish: not run.

Limits:

- Source, SVG size and picture dimensions are capped. There is no time or memory limit on the renderer itself, which the architecture asks for.
- The preview sits in the Library column, not beside the block in the editor.

Not verified: the preview on screen has not been looked at; no timing of typing with many diagrams.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). Nobody has reported looking at the diagram preview on screen. This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
