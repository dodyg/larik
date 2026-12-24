# O04 split and merge — own tests pass, not signed off

Date: 2026-12-24. Built on O03. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so O04 stays unchecked.

Built: `Core/Structure.fs` with split and merge commands, events and their storage projection. A split cuts at a grapheme boundary and puts the rest in a new sibling; a merge appends the next sibling with no separator and moves it to Trash. Both can be undone and redone while the texts are still the recorded ones. `Application/Structuring.cs` refuses a cut or merge that would change what is private (header, directive) and previews a merge; a merge with directives needs confirmation. In the workspace, split, merge, undo and redo save first and then replace the buffers they rewrote, which ends typing undo for those documents.

Run: O04 13/13, and because they share changed code O01 9/9, O02 9/9, O03 20/20, D01 12/12, D02 26/26, D03 19/19, D05 17/17, D07 9/9, D09 27/27, D11 10/10, D12 8/8, D14 1/1, P05 22/22. Proofs exit 0. First O04 run: 12/13, a wrong offset in the test. Not run: the rest of the suite, full checks, native builds, probes, CI.

Not met or not verified:

- No split or merge command, preview or undo in the window; only the workspace calls.
- Named link anchors are not recorded anywhere, so a split of a document with a `#` link into it is refused, and links to the second document block a merge instead of being remapped.
- Only the first document's header can be kept. A second document with a header has to have it removed by hand first.
- No stored inclusion flag, so nothing for the second part to inherit.
- The first document's text before a merge is recoverable through undo, or from the log until it is pruned. No named revision is made.
- Carets and other positions are not remapped to the second part. IME composition is not handled.
- The private-Markdown check is in the application layer; the engine alone does not make it.
- The tests were written together with the code, not shown failing first.
