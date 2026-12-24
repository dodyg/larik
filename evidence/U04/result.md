# U04 library, search, links and modules in the window — own tests pass, not signed off

Date: 2026-12-24. Built on U03. Windows 11 ARM64. Synthetic data. U04 stays unchecked.

Built: `Desktop/Library.cs`, a column with images added by file chooser, drop or paste, placed at the cursor, each use changeable, with where each image is used; project search by scope that opens the found item; replace next and replace all in the open document; a link picker and the documents linking here; and a switch for each bundled module. The separate reading-time button is gone.

Run: U04 4/4 (the same image taken once by all three ways; invalid files, a web address and an empty clipboard leave nothing and the Desktop assembly has no HTTP reference; the right one of two equally titled documents opens at the match; link, backlink and module switch) and related tests. Proofs, full checks, CI: not run.

Not met or not verified:

- Drop, clipboard and file chooser have not been used in a real window. Tests give the same data to the actions behind them.
- Turning the checklist view and text exchange modules on gives no window control to show the view, export or import with them.
- Which modules are on is not remembered. A used image cannot be removed, and unused ones have no remove control.
