# U05 editing controls in the window — own tests pass, not signed off

Date: 2026-12-24. Built on U04. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so U05 stays unchecked.

Built:

- `Editor/Formatting.cs`: bold, italic, code, link, three heading levels, lists and quote, each switched on and off as one undo step. A formatting bar, shortcuts (Ctrl+B, I, K, 1 to 3 and others) and a right-click menu call it. An edit that would change or detach private metadata is refused.
- `Desktop/Inspector.cs`: a form adds a field to the document or to the paragraph at the cursor. The title shown follows a rename.
- `Desktop/Binder.cs`: a right click or the menu key opens a row's menu, with Rename; in Trash the menu has only restore and delete. A new document or folder asks for its name at once.
- `Desktop/Commands.cs`: the header's undo and redo take back the newest change, typed or structural.

First run: U05 38/38 and P04, U01, U02, U03, U04, R07, R08, R09, R11, O03, O06 tests pass. Proofs, full checks, CI: not run.

`U02.CommandTests.A_failed_save_is_shown_copied_out_and_retried` was changed because undo now takes back typing first. It still checks that a project change is refused while a save has failed.

## Live window

A Release (not native) build was driven on disposable projects through Goo's own pointer and key input, with captures. Tried: seven formatting shortcuts, typing a link address, both right-click menus and a submenu, rename from the binder menu, header undo of a rename, two views, tabs, focus mode and back, and adding a paragraph field by keyboard. This found and fixed:

- the binder tree disappeared because its new wrapper gave it no height
- menus and text fields were white on dark themes
- a menu near the bottom or right edge ran out of the window
- after focus mode nothing had the focus, so F11 did not lead back

## Follow-up

2026-12-24. Live styling of the Markdown was built, tried and removed at the owner's request. The editor shows plain source.

Two faults were fixed:

- Formatting paused in long documents. The directive reader parsed the whole text twice for each directive, and the metadata panel read it about seven times for each redraw. The reader now goes through the text once and the panel reads only after a change.
- A metadata box kept its old text after an undo. A box now follows the value in the text. Typing in a box is kept until that value changes.

Because the reader decides what stays private, it was compared with the first algorithm, kept in the tests as a reference: 3.9 million random documents, no difference. The committed parser equals that reference on 3.2 million documents without lone carriage returns. With a lone carriage return before a directive the committed parser miscounted lines and could miss a later stray marker. That is fixed and has a test.

Live window, Release (not native), one run each, 549,740 characters with 20 directives: bold 147 ms, setting a field 378 ms, one keystroke 2 ms. The metadata check alone took 5,884 ms before and 66 ms after.

Run: U05 41/41 and P04, P06, P07, D07, D09, D10, O03 to O11, U01 to U04, R01 to R09 and R11 tests pass. Proofs, full checks, CI: not run.

## Not met or not verified

- No person has used it. Cut, Copy and Paste from the menu were not run, to leave the clipboard alone.
- The menu of an item in Trash was tested but not seen in the window. Only one dark theme was seen.
- With a menu open, a right click elsewhere only closes it.
- A document with many footnotes and directives is still read in full for some directives, and was not timed.
- A stored personal shortcut that equals a new default is passed over without a message.
- Screen readers, right-to-left text, input methods, native publish and win-x64.
