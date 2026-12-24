# O01 binder tree, Trash and permanent deletion — signed off 2026-12-25

Date: 2026-12-24. Windows 11 ARM64. Synthetic data. D14 is unchecked and O01 was started at the owner's request, so O01 stays unchecked.

Built: `Core/Tree.fs` with rename, move, trash, restore and purge commands and events, their storage projection and checkpoint state. A move rejects cycles, documents as parents, system roots and Trash. Leaving Research needs confirmation. Restore goes to the former place or asks for a destination. A purge needs an owner, confirmation and the current list of documents that link into it. It then keeps one checkpoint without the deleted content, empties the payloads that mention it and rewrites the database; an interrupted cleanup finishes at the next open.

Run: O01 9/9, and because they share changed code D01 12/12, D02 26/26, D03 19/19, D05 17/17, D11 10/10, P05 22/22. Proofs ran. First O01 run: 7/9, both purge cases found deleted text in free database pages; fixed with `VACUUM`. Not run: the rest of the suite, full checks, native builds, probes, CI.

Not met or not verified:

- No binder view, so no drag and drop or keyboard commands (ORG-02).
- The dependency scan reads only `larik://document/` links in bodies. Asset pins, reviews and remote mappings are not checked.
- After a purge the deleted text can remain in manual and daily backups, upgrade copies, imported originals and the search cache until it is rebuilt. No physical erasure from the disk is claimed.
- The baseline leaves one checkpoint. If that is damaged before the next one, the project cannot be loaded from the log alone.
- The new event kinds keep contract version 2. An earlier build stops at the first one with `UnknownEvent`.
- Power loss during the cleanup is not tested; the interrupted case raises an error before it.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). The binder view that was missing here is U01. The owner has used the app and confirmed drag and drop. This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
