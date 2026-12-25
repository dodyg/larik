# U04 library, search, links and modules in the window — own tests pass, not signed off

Date: 2026-12-24. Built on U03. Windows 11 ARM64. Synthetic data. U04 stays unchecked.

Built: `Desktop/Library.cs`, a column with images added by file chooser, drop or paste, placed at the cursor, each use changeable, with where each image is used; project search by scope that opens the found item; replace next and replace all in the open document; a link picker and the documents linking here; and a switch for each bundled module. The separate reading-time button is gone.

Run: U04 4/4 (the same image taken once by all three ways; invalid files, a web address and an empty clipboard leave nothing and the Desktop assembly has no HTTP reference; the right one of two equally titled documents opens at the match; link, backlink and module switch) and related tests. Proofs, full checks, CI: not run.

Not met or not verified:

- Drop, clipboard and file chooser have not been used in a real window. Tests give the same data to the actions behind them.

## Check of the published app

2026-12-24, native win-arm64. The publish passed with only accepted diagnostics (50). The app was started on a disposable project and with no arguments; the start screen and the main window with binder and toolbar were captured, and it closed with exit 0. The Revise and Library columns were also rendered offscreen from a Release (not native) build. No control was operated in the running app: posted clicks did not reach it, so the manual check of the actions is still owed. win-x64 was not published.

## Module controls and image removal

2026-12-24, after PR 10. While on, the text exchange module gives export (to a .txt file, asking before replacing, honouring items left out of the export) and import (shown first, added only after confirming), and the checklist view can be read in the column. Which modules are on is remembered on this device per project copy. An image can be removed after confirming; one that a document or an earlier draft has used stays, with the reason.

U04 8/8 and related tests pass. Not operated in the running app, and the app was not published again.

Changed on 2026-12-25, asked for by the owner: the checklist view repeated the whole document with boxes. It now lists only the tasks, nested ones indented, with how many are done.
