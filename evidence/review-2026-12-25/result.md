# Review of architecture, code and window — speed and safety fixes

Date: 2026-12-25. At the owner's request. Windows 11 ARM64, managed Release build, synthetic projects in disposable folders. Nothing is signed off by this.

## Speed

A project of 500 scenes in a live window, from a key or click to the presented frame. Medians, before and after.

| What | Before | After |
| --- | --- | --- |
| Typing in the middle of a 4,000 word scene | 50 ms, about 31 MB a key | 4 to 5 ms, 1.7 MB |
| Typing in a 400 word scene | not measured | 4 ms, 0.7 MB |
| Changing scene | 40 to 45 ms, 25 MB | 28 to 33 ms, 13 MB |

- The window was built again for every key. It now is when typing pauses for 300 ms, or at once when what is said about saving changes. The binder is drawn again only when its items change.
- The workaround for the caret fault in Goo laid out the page after every key. It now waits until the caret nears the line below, a click, another command or a pause. Typing at the end of a paragraph with text below still lays it out.
- Words are counted with one parse instead of two. Image use no longer reads image files. Search captures and compares texts on a worker, keeps one index, and shows that it is searching.
- A save is acknowledged after its commit; the checkpoint follows. A checkpoint is loaded again only when it is needed.
- Not measured again: the first search of a session, which still builds the index from the whole project, and opening a project (about 200 ms, unchanged).

## Safety

- Closing the window with unsaved text waited 10 seconds and then wrote a rescue folder although the text could be saved. It now saves first and closes in under 0.1 s. With a failing disk it stays open and offers a copy. The path without a question, as when Windows shuts down, was run by closing the window directly.
- Commands act at the caret of the view last written in, not always the left one.
- Any failed action is said in the window. Several could end the program. A damaged project says so and is let go of.
- A comment, a reply, the details of an item and typed field values are no longer cleared by something else being done.
- A private session no longer erases earlier bookmarks and pins. Clearing the history asks first.
- PUB-04: when the destination fails, Markdown, preview, Word, plain text and script exports offer another place. A name without an ending gets one.
- Backup, restore, export, project check and repair run apart from the window, and closing waits for them.
- After a permanent delete the search index is erased.
- Found by a random case: with a footnote before a code fence, a directive below could be judged from the wrong starting line. It was removed from public text and the export stayed blocked, but the reason named was wrong. It was there before this review.

## Run

54 test namespaces pass on ARM64: P02 to P07, D01 to D14, O01 to O11, U01 to U05, R01 to R11, and L01, L02, L03, L04, L06, L10, L16. The directive property ran 48 times with 20,000 random texts each without a new case. A run sometimes prints a `NullReferenceException` from `SaveCoordinator.Settle`: the test stand-in for the window runs callbacks on the writer's thread, which the app never does. The stand-in was left as it is.

Not run: proofs, the full checks, native publish and its probe, x64, CI, L05, L07 to L09, L11 to L15, L17. No person has used the changes. The caret of the second view has no test of its own and was not tried in a live window.

## Left for the owner

- Goo 0.34.3 does not fix the caret fault. Tried in a throwaway copy: the bare reproduction gives the same wrong result, and without the workaround the same 7 of 26 P04 tests fail as on 0.34.2. With the workaround P04 and 22 other test namespaces pass and typing takes as long as before. The pin stays at 0.34.2.
- An index of revisions in the project file, which is a format change.
- Highlighting a commented passage (O05) and a word goal for the whole project (O06).
