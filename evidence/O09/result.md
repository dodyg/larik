# O09 search and replace — own tests pass, not signed off

Date: 2026-12-24. Built on O08. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so O09 stays unchecked.

Built: `Larik.Search/Index.cs`, a LeanCorpus cache of titles, synopses, body paragraphs, metadata values, review comments and asset fields, built from the project state and open buffers. The cache only narrows the candidates; offsets, case and diacritic folding are done on the text itself, so a result points into the source. It is scoped to Project, Manuscript, Research or Trash, with Trash out by default, and rebuilds from nothing. Each result carries a digest that shows when its document has changed. The desktop search box drops old results at once and publishes only the newest query after 200 ms. Replace one or all in the current document is one undo step.

Also fixed: a title, move or details change made while a body save was being written could be refused as a stale version. Changes now wait for the save (`ProjectSession.BetweenSaves`).

Run: O09 6/6, three times, and related tests. Proofs, native builds, full checks, CI: not run.

Not met or not verified:

- The index is built from the whole project state on each search and keeps only changed owners. It does not read `search_pending`; the P05 `ProjectIndex` that does is left as it was. Not measured on a large project.
- Whole words only: no prefixes, phrases across paragraphs or stemming. Scripts without spaces other than Han and Kana are not segmented.
- No search box, result list, navigation or replace panel in the window, so RES-02 navigation is offsets only.
- Source notes (RES-01) are header fields that can be searched; there is no URL action.
