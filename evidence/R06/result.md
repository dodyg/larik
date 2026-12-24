# R06 editable export — signed off 2026-12-25

Date: 2026-12-24. Branch feat/r01-publication. Windows 11 ARM64. Synthetic text and images. R06 stays unchecked, as do its prerequisites.

Built: `Publishing/Editable.cs` makes a bundle from the included manuscript: one Markdown file per document in folders, relative links and images, citation tokens as written, the cited sources in `sources.json` and a list in `larik-bundle.json` (a versioned contract with no project IDs). The writer chooses whether document headers and directives, synopsis, status, target and image details go along, and sees the file list first. It is written only into a new or empty folder, staged then moved. Import reads the bundle as untrusted, gives new identities, turns relative references back and adds everything (folders, texts, details, images, sources) as one commit; `ImportCommand` gained node details and sources.

Run: R06 3/3 (same bytes twice; nothing from excluded text, header, synopsis, file name or source note when not chosen, and no IDs; import into another empty project gives the same order, prose with remapped links, image, caption, citation, header comment, details, source fields and image digest; a non-empty folder and a path leaving the bundle are refused) and related R01, R04, D01, D05, U04 tests. Proofs, full checks, CI, native publish: not run. Archive profile isolation relies on the existing D07 tests, not rerun here.

Limits:

- A source whose key exists with different content stops the import; there is no merge.
- Without the metadata choice, a document whose private lines cannot be told apart stops the export.
- Titles of left-out link targets are not named in the warning.
- Imported bundles land at the end of Manuscript.
- A link written as an autolink to an internal address stops the export.

Not verified: no person has used the controls; bundles were not opened in another Markdown editor; long Windows paths.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
