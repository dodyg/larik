# R04 publication plan — own tests pass, not signed off

Date: 2026-12-24. Branch feat/r01-publication. Windows 11 ARM64. Synthetic text and images. R04 stays unchecked, as do its prerequisites.

Built: an export is made from a frozen request holding order, headings and text. Folder titles are headings and document titles are not, and each can be switched. `Publishing/Preflight.cs` checks only images that included text places, names each file by its content and stops on a missing or unmanaged one, saying the document and line. Markdown goes out with its images in `<name>.assets` beside it; image files are only added, so an earlier output keeps what it names. Links to included text get anchors (a Word bookmark too); links to left-out text keep the label and give a warning naming it. A missing original can be restored from a file with the very same bytes. The Library column has Publication preview.

Run: R04 4/4 (preview and export agree and stay frozen; excluded link warned, included link anchored; a moved bundle holds one shared image with captions and descriptions and nothing from left-out text; a missing original keeps the old output, then relinks) and related R02, P06, D10, U01, U04 tests. Proofs, full checks, CI, native publish: not run.

Limits:

- Word export still refuses images; that is R05. So "both exports agree" is proven for Markdown only.
- Heading switches and left-out items last while the project is open.
- Web images stay as written, with a warning, so a bundle holding one is not fully offline.
- Images written by an export that later fails stay in the assets folder.

Not verified: "move the bundle offline" was checked by reading the files, not by opening them in a Markdown editor; no person has used the preview.
