# O05 private review threads — own tests pass, not signed off

Date: 2026-12-24. Built on O04. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so O05 stays unchecked.

Built: `Core/Review.fs` with threads on a document or a passage: open, reply, assign to oneself, resolve, reopen and reattach by hand. Threads are kept in the log and checkpoints, apart from the text tables. Ranges are half-open UTF-16 and grapheme-aligned when made, follow committed edits, splits, merges and their undo, and are detached with their excerpt when crossed or lost. A detached thread returns only when its excerpt with up to 32 characters each side occurs exactly once. A purge must list the threads it deletes, removes them and scrubs their text from the database.

Run: O05 11/11, and because they share changed code O01 9/9, O02 9/9, O03 20/20, O04 13/13, D01 12/12, D02 26/26, D03 19/19, D05 17/17, D07 9/9, D08 9/9, D09 27/27, D11 10/10, D12 8/8, D14 1/1, P05 22/22. Proofs exit 0. First O05 run: 7/8, a test used a precomposed letter. Not run: the rest of the suite, full checks, native builds, probes, CI.

Not met or not verified:

- No comment list, highlight or navigation in the window.
- A change to a body is mapped from the old and new text, not from the keystrokes, so several separate changes saved together count as one span and can detach a passage between them. Exact context may then bring it back.
- A passage cut and pasted elsewhere stays detached unless its surroundings move with it.
- Replies are one flat list; there are no nested replies, attachments, rounds or suggestions.
- Export was checked for Markdown and search input. DOCX is not checked here; publication is built from document text only.
- Threads are not covered by undo, and their events and comment text grow the checkpoint.
- No revision is pinned: the thread keeps its excerpt, and the reviewed revision's text stays only while the log holds it.
- The tests were written together with the code, not shown failing first.
