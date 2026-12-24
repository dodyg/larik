# O08 asset usage — own tests pass, not signed off

Date: 2026-12-24. Built on O07. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so O08 stays unchecked.

Built: `Larik.Assets/Usage.cs`. Placements come from the publishing parser, each with its own description and caption. A scan covers Manuscript, Research, Trash and unsaved buffers, reports unresolved references and missing originals, and remembers any reference a committed revision ever held. Removal is refused while any of these apply and can be repeated after an interruption. Relink takes only bytes with the expected digest and sets a damaged file aside. Inserting and editing a placement goes through the editor as one undo step.

Storage changes: `history_refs` now also records asset references, and a batch that only catalogued or described an image no longer counts as a use of its bytes.

Run: O08 7/7 (independent captions, refusal for draft, Trash and unsaved use, a stop at both removal phases, archive restore of unused, shared and earlier-draft originals, relink, edit and undo across reopen) and related tests. Proofs, native builds, full checks, CI: not run.

Not met or not verified:

- An image that was ever saved in a document cannot be removed for good, because the history is kept. There is no action to prune it.
- References written by earlier builds were not recorded in `history_refs`; none existed before O07.
- Restoring on another machine was not tried; the archive test restores on this one.
- No insert, caption editor, usage list or navigation in the window.
