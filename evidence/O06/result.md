# O06 counts and outline — own tests pass, not signed off

Date: 2026-12-24. Built on O05. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so O06 stays unchecked.

Built: item details (synopsis, status, word target, excluded) as a versioned, undoable command kept in the log and checkpoints. `Markdown/Counts.cs` totals body, footnote and caption words separately, with image captions found by the new `Markdown/Placements.cs`. `Desktop/Outline.cs` is one ordered model for outline rows and cards, with up, down and include buttons in the window. Excluded items are left out of export and totals without changing their descendants' flags.

Run: O06 2/2 and the tests that share changed code (O01, O02, O04, D03, D07, D09, P07). Proofs, native builds, full checks, CI: not run.

Not met or not verified:

- Counting is the P07 rule, not a reviewed or conforming segmentation; dictionary scripts are approximate.
- No card view, synopsis or status editing, drag and drop or keyboard shortcuts in the window. The outline view was not looked at.
- The binder row of the window does not show the order or nesting.
- No project goal is stored; a target can be set per item.
