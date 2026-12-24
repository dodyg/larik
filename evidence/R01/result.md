# R01 staged Markdown import — own tests pass, not signed off

Date: 2026-12-24. Branch feat/r01-publication, on top of PR 12. Windows 11 ARM64. Synthetic files. R01 stays unchecked, as do its prerequisites.

Built: `Application/Import.cs` reads files and nested folders into a preview (order, missing images and local links, web images, images outside the chosen folder, files refused) and turns an accepted preview into one `ImportCommand`. Core turns it into the existing node, body and asset events in a single batch, so no schema change. Only resolved image destinations are rewritten. The Library column has File and Folder buttons with the preview.

Run: R01 4/4 (preview and cancel change nothing; two same-named files keep their folders, one shared image survives removing the source, one commit; an outside image only with consent, reimport adds a second copy and leaves edits; a stop while storing originals leaves no document or asset) and related D01, D04, D05, O07, U04 tests. Proofs, full checks, CI, native publish: not run.

Choices to review:

- A byte order mark is not kept as part of the text.
- Imports go to the end of Manuscript. Symbolic links, junctions and hidden files are skipped without a line in the preview.
- Links between imported files are not turned into internal links. HTML image tags are not copied.
- Images outside the chosen folder are allowed all together, not one by one.

Not verified: no person has used the controls.
