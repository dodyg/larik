# R08 reader and spelling — own tests pass, not signed off

Date: 2026-12-24. Branch feat/r01-publication. Windows 11 ARM64, Windows en-US spell checker. R08 stays unchecked, as do its prerequisites.

Built: a Read view that runs the included documents on in compile order, without headers or directives, 120 lines at a time; pressing a paragraph opens its document with the caret there. `Editor/Spelling.cs` takes words from prose only (not code, addresses, citations, headers or directives) in the paragraph's language, then the document header's, then the project's. The Library column has Spelling: suggestions, replace as one typing-undo step, ignore once, ignore all, a personal list per computer and a project list and language kept in the project (`spellingSet` event). Dictionaries are the ones Windows has, through its spell-checking API; a language without one is named.

Run: R08 4/4 (prose and language selection, unavailable language, ignore; correction and undo, project and personal words after reopen; three scenes crossed and returned without a new version; the Windows en-US dictionary answers and a missing language is refused) and related D01, D05, R02, U01, U04, P04 tests. Proofs, full checks, CI: not run.

Limits and choices:

- No dictionaries are bundled. Coverage depends on the Windows language features installed, and suggestions come from Windows. Larik never adds to the Windows word lists.
- Spelling runs when asked, with no underlines while typing.
- The reader does not virtualize beyond its fixed window. Images are named, not drawn, and links do not open.
- Ignore once counts occurrences of a word, so editing before it can move which use is passed over.
- No Arabic diacritic folding.

Not verified: the views on screen; offline behavior of the Windows checker was not tested with the network off; only en-US was exercised against Windows; native AOT COM activation is checked at the next publish.

## Formatted reading

2026-12-24. At the owner's request the Read view shows formatted text: headings, emphasis, code, links, lists, task boxes, quotes, tables, rules and notes, without their marks (`Desktop/ReaderText.cs`). It showed the source before. A list item or table row is a line of its own, and pressing it leads back to its place. R08 5/5 and related tests pass. Seen in a live window of a Release (not native) build with synthetic text.
