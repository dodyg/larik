# O10 links, named drafts and comparison — own tests pass, not signed off

Date: 2026-12-24. Built on O09. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so O10 stays unchecked.

Built: `Larik.Application/Links.cs`, a picker list with paths that tells equal titles apart, and a backlink and broken-link index over links by ID. Named drafts are a command kept in the log and checkpoints. Restoring a draft, or applying chosen paragraphs from one, is a single command that first keeps the text being replaced and is refused if the document moved on. `Desktop/Compare.cs` diffs by paragraph, with words and metadata fields for display. Drafts count as uses of their images, and purging an item removes its drafts.

Run: O10 4/4 and related tests. Proofs, native builds, full checks, CI: not run. Export of internal links was not retested here; it is P07 behaviour.

Not met or not verified:

- Only named drafts can be compared or restored, not arbitrary points of the log.
- Changes are chosen by paragraph; a single word cannot be applied on its own.
- A draft of a document that was merged into another stays until that document itself is purged, and it has no way to be deleted.
- No link picker, backlink list, preview or compare view in the window.
