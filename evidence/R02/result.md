# R02 offline references — own tests pass, not signed off

Date: 2026-12-24. Branch feat/r01-publication. Windows 11 ARM64. Synthetic sources; the pinned CC BY-SA test style. R02 stays unchecked, as do its prerequisites.

Built: bibliography sources are project records (`sourceSaved` and `sourceRemoved` events, a checkpoint field absent when there are none), so they replay and are backed up with the project. Each keeps its CSL-JSON object as written, so unknown fields survive. Keys that differ only in case are refused. `Publishing/References.cs` reads, writes and edits CSL-JSON and makes citation text. The Library column has Sources: import, export, new, edit, remove, cite at the caret with a page, and choosing a style file. Footnote labels were already local to a document and cited sources already listed once.

Run: R02 4/4 (correcting an author changes both citations; an unknown key stops the export; two chapters in two scripts keep their own notes after reordering and list each work once; uncited and excluded works and the source note are absent) and related D01, D04, D05, P06, U04 tests. Proofs, full checks, CI, native publish: not run.

Choices to review:

- **Larik ships no citation style.** Bundling one is a licensing decision for the owner. The writer picks a .csl file; only its path is kept, per copy, so a moved file must be chosen again.
- Before publication the `note`, `abstract` and `annote` fields are removed from every source.
- The editor changes key, title, first author and year. Other fields are changed by importing again.
- Removing a source that text still cites is allowed; the export then stops and names the key.

Not verified: the output against a reviewed "approved" rendering of the style (the tests check order, notes and counts, not every punctuation mark); no person has used the controls.

Later change, 2026-12-29: at the owner's request, **Fill from arXiv** fills a source from a pasted link or identifier. It runs only on a press and sends only the identifier. The four `ArxivTests` use a made-up answer; one live lookup of a public paper through the same client and parser succeeded on the ARM64 development machine. Not verified: the native AOT build with this HTTPS client.
