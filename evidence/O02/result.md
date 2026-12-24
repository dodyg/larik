# O02 project undo and redo — signed off 2026-12-25

Date: 2026-12-24. Built on O01. Windows 11 ARM64. Synthetic data. Started at the owner's request while O01 and earlier tasks are unchecked, so O02 stays unchecked.

Built: `Core/Undo.fs` with `UndoCommand` and `RedoCommand` for rename, move, move to Trash and restore. The history is built from committed events and kept in the state and checkpoints, so it survives reopening and pruned payloads. Each undo or redo is one new batch: a marker and the compensating event, which replay checks against the history. An action is reversible while no newer change touched the same title or place of the same item; otherwise nothing is written and `Engine.Compare` gives what was expected beside what is there. A purge removes the actions on what it deleted.

Choices to review: any action may be named, not only the newest, when its own preconditions hold. A new change does not clear the redo list; a conflicting redo is refused instead. Undoing a move that now takes material out of Research needs confirmation. History is not expired by age or count.

Run: O02 9/9, and O01 9/9. Because they share changed code also D01 12/12, D02 26/26, D03 19/19, D05 17/17, D11 10/10, P05 22/22. Proofs exit 0. Not run: the rest of the suite, full checks, native builds, probes, CI.

Not met or not verified:

- No comparison view or undo command in the window; only the engine calls.
- Typing history is not invalidated, because no undoable change alters document text yet. Split and merge (O04) must add that, with preimages of the text.
- No file pins: these changes involve no files.
- Creating an item is not undoable.
- A move undone after other items were added or moved goes to its former index, not necessarily between the former neighbours.
- The history grows with every structural change and is stored in each checkpoint.
- The tests were written together with the code, not shown failing first.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
