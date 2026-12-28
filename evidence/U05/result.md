# U05 editing controls in the window — signed off 2026-12-25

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

## Side panel

2026-12-24. The five tabs were redone at the owner's request. They are now Metadata, Revise, Find, Library and Settings.

- Metadata: an item's synopsis, status and word target moved here from Revise. They save when a box is left; before, choosing another item lost what was typed. A chosen folder shows its details and what it holds.
- Revise: comments, drafts, spelling, split and merge. A reply is written under its own thread, and a thread leads to its text.
- Find replaces Go: one box over documents, headings, text or commands, with arrow keys, Enter and Escape. Ctrl+F is new. Search and replace moved here from Library.
- Library: groups that open and close. A description and caption are asked for when an image is placed.
- Settings replaces Look: themes drawn in their own colors, text, writing aids, and the language, shortcuts and history that were in Go.

Found on the way and fixed: no Arabic letter was drawn anywhere in the window, the manuscript included, because Goo draws nothing for a letter that the named face lacks. The bundled Arabic faces are now named after the chosen one.

Live window, Release (not native), disposable project: all tabs in a dark theme, several in a light one, Find in Arabic, Ctrl+F, Enter through matches, arrow keys, Escape, project search, and saving a status by leaving its box and by choosing another item.

Run: U01 to U05 (U05 48/48), O03, O06, R01 to R09 and R11 tests pass. `R09.NavigationTests` and `U05.EditingTests` were changed: a shortcut is now apart from the name, and Find starts with documents. Proofs, full checks, CI: not run.

## Logo

2026-12-24. `Desktop/Logo/larik.svg` is the drawing: four lines of verse, the last one long, that make an L. It was drawn for this project and uses no outside artwork. `larik.ico` holds nine sizes from 16 to 256, with the lines on whole pixels up to 48. It is the icon of the program file and the window, and the logo is in the title bar and on the start page.

## Renaming a project

2026-12-24. The Project menu and a right click on the name offer Rename project. A project is named after its folder, so it is saved and closed, the folder is renamed and it opens again. What the device keeps about it goes along, so it stays the same replica. A taken or unusable name, unsaved text or a folder in use stops it and the project stays open under its old name. Typing cannot be undone past a rename; project undo can. Tried in a live window from the right-click menu.

Fixed on the way: closing a project kept the place of the hidden second view instead of the first.

Run: U01, U02, U05 (52/52), O04 and R11 tests pass. Proofs, full checks, CI: not run.

## Choosing a font

The writing, reading and code fonts are chosen from a list that can be searched: the fonts that ship with Larik, then those of a fixed selection that this computer has. A font typed in an earlier version stays in the list, marked when it is not installed.

Goo found only about half of the listed Windows fonts by name and drew the others in a fallback without saying so. `SystemFonts.cs` now hands it the faces from Windows. A sheet of every listed font, drawn in a window, showed each as itself. Building the lists took 82 ms and about 20 MB the first time. Variable fonts are left to Goo.

Run: U05 55/55, U01, U02 and R07 pass. Bold and italic faces of a Windows font were not looked at. Native publish, x64, full checks: not run.

## Board

`Board.cs`: the cards of the folder chosen in the binder (ORG-04), with title, synopsis, status and words. Synopsis and status are typed on the card and saved when it is left, the board is left or the project closes. Cards are moved by dragging, also into a folder's card, or with the keys and menu of the binder; both go through the binder's move command and one undo. It replaces the list of cards that was under Details. Details beside the text now follow a change made elsewhere to the same item.

Tried in a live window on a disposable project: dragging before a card and into a folder, arrow keys, Alt+Down and undo, typing a synopsis, selecting inside a box without dragging the card, the menu, opening a scene, and closing the window while typing. With 126 cards, opening, choosing and typing each finished within the 200 ms step of the check.

Run: U05 59/59, U01, U02, U03, O06, O11 and R07 pass. Not tried in a window: opening a folder card, dragging near the edge to scroll, touch, right-to-left cards in a window, light themes. Native publish, x64, full checks: not run.

## Recent projects

The start screen lists the ten projects opened last, with their folder and day. The list is `recent.json` among the preferences of this device and holds folders and times only; it is not in the project, an export or a backup. A project can be taken off it and the list can be cleared, neither of which touches a project. Whether a folder still exists is looked at when it is chosen. FND-07 asks for clearing or turning off; clearing is there.

Tried in a live window: opening from the list, a missing project, and ten entries in the smallest window. Run: U05 62/62 and U01 pass. Native publish, x64, full checks: not run.

## Not met or not verified

- Placing an image and editing its description, the menu of a thread, and typing a new shortcut were not tried in the window.

- No person has used it. Cut, Copy and Paste from the menu were not run, to leave the clipboard alone.
- The menu of an item in Trash was tested but not seen in the window. Only one dark theme was seen.
- With a menu open, a right click elsewhere only closes it.
- A document with many footnotes and directives is still read in full for some directives, and was not timed.
- A stored personal shortcut that equals a new default is passed over without a message.
- Screen readers, right-to-left text, input methods, native publish and win-x64.

## Preview

2026-12-25. A Preview button over the text, Ctrl+Shift+M and the command search show the open document formatted beside where it is written, with the drawing that Read uses. The editor itself stays plain. The preview leaves out private fields, follows typing after 0.15 s, keeps to the paragraph of the caret, and a press on a paragraph puts the caret there. It takes the place of the second view; focus mode hides it and brings it back. Library images that stand alone in a paragraph are shown as small pictures.

Run: U05 65/65, R07, R08, R09. Tried in a live window on a disposable project with real keys and clicks. With 3,000 paragraphs, 360,000 characters, the longest pause while typing was 80 ms with the preview and 74 ms without, managed Release build on ARM64. Full checks, proofs, native publish, x64, CI: not run.

Not met: Mermaid diagrams are shown as their code (the Library column draws them), images inside a line or from outside the library as their description, links do not open, text in the preview cannot be selected.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). The owner has used the app (2026-12-25) and its editing controls were reworked from that use. The owner did not name single steps or the build used; a development build was running that day. This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.

## Caret in the wrong place, 2026-12-25

Reported by the owner: after typing at the end of a paragraph the caret was drawn on the empty line below. The text went in at the right place, but lines below an edit were as many characters off as had been typed, so a click there put the caret, and what was typed next, in the wrong place.

Cause: Goo 0.34.2, the latest release, keeps the lines it has laid out below an edit without moving their offsets (`TextEditorRenderState.DocumentChanged`). It happens in a bare Goo window with none of our code; 0.34.1 does the same. The editor now has a layer that styles nothing and is changed after every edit, which makes Goo lay out the lines near the view again. The boxes with several lines (synopsis in the panel and on a board card, comment, reply) are a Goo.Widgets control with the same fault and now have the same layer.

Run: P04 24/24, of which six cases failed before the fix; U05 65/65, O11 44/44, D07, R05, R07, U01, U03 and U04 pass. Tried in a live window with eight kinds of line ending. In one of three live runs the window stopped taking input after the first case, with no caret shown; the likely reason is that it lost the focus of Windows, which was not proven. A key and its frame on a page full of wrapped text, in a document of 663,000 characters, take 10 ms at the median where they took 3 ms (software drawing, managed Release build, ARM64). Full checks, proofs, native publish, x64, CI: not run.

In a live window the synopsis was typed over several lines, clicked into above and below an edit, saved on leaving and kept apart for two scenes; the comment box and a board card were tried too. The reply box was not.

Not met: the fault has not been reported to Goo.

## Binder and header, 2026-12-25

Asked for by the owner. The buttons for two views, the side panel and the reading text settings show only on the Write page. On Read they could still be pressed and did nothing there. A button before the project name, Ctrl+Shift+B and the command search hide the binder and bring it back, on every page. The menu of a card on the board works while the binder is hidden. Whether the binder is hidden is not kept after the program closes.

Run on ARM64: U05 84/84, R07 and R09; the new tests press the real buttons in the whole window without a display. Full checks, native publish, x64: not run here.

## Emoji names, 2026-12-25

Asked for by the owner. A GitHub name such as `:smile:` is shown as its emoji in the preview, on Read and in Word. The editor, the stored text and exported Markdown keep the name. Code, escaped names, unknown names, times and smileys such as `:)` stay as written. A name is not counted as a word or spell-checked. Text already in a project that holds a known name now shows the emoji too; nothing stored changes, so the dialect version was left at `larik-md-1`.

The names are those of Markdig 1.8.0 with 327 added or corrected from GitHub's gemoji 4.1.0 (MIT) in `EmojiNames.cs`. All 1,913 Unicode names that GitHub's API listed on this day gave the same emoji. GitHub's 23 own pictures, such as `:octocat:`, are not emoji and stay as written.

Limits: a name directly after a letter or digit is not converted. Windows has no flag pictures, so country flags show as letters. The gemoji license has to travel with the binaries, like the others listed in `evidence/P07/licenses.md`.

Run on ARM64: the 17 new cases, 11 of the first 16 failing before the change; D09, D10, O03, O04, P06, P07, R01, R03, R06, R07, R08 and U05 pass. Reader lines were drawn offscreen and looked at. Not run here: the live window, opening the file in Word, full checks, native publish, x64.

## Help, 2026-12-25

Asked for by the owner. A Help page in the window, opened by F1, the button with a question mark, the command search, or the question mark beside each module's switch, which opens the topic of that module. It is on the start screen too. A list of topics with a search on the left, the text on the right. Closing it leads back to the page that was open. The shortcuts it names are the ones the writer has chosen.

A module brings its own help in `PluginDescriptor.Help`, a list of titles with Markdown. It is data and not a call, so the help of the fourteen bundled modules can be read before they are turned on. Help of any other module is listed while it is active and goes with it. The host refuses a module whose help has more than 20 topics, a title that is empty, repeated, over 80 characters or not one line, or a text that is empty, over 50,000 characters or holds a null character. The text is drawn like the preview: HTML stays text, links are not followed and nothing is fetched. The plugin API version stays 1, because the property has a default.

With the new button, a header 900 pixels wide with the Scripts page on cut its labels short. The project name now gives way first.

Limits: the help is in English only, with its button and search box also in Arabic and Indonesian. It has no pictures, and its topics do not link to each other.

Run on ARM64: ten new tests, which did not compile before the change; U05 110/110, D11 19/19, O11, R05, R07, R08, R09, U01, U03, U04 and the suites that use modules or shortcuts (L02, L03, L04, L06, L10, L16, R11) pass. L08 failed once in its first run and in 3 of 71 repeats under load, always `ASN_07_the_open_document_is_submitted_after_a_yes_without_private_lines`. The dispatcher of the test window runs a finished save on a background thread, so it can meet the test inside `SaveCoordinator`, which is for one thread only. The app queues it to its own thread. The code before this change did not fail in 218 runs, but the same overlap was measured there (6 of 34 runs, 4 of 34 with the change). The test is not fixed. Five topics, the module list and the header at 900 pixels were drawn offscreen and looked at. Not run here: the live window, a screen reader, native publish, x64.

CI failed at `ff46316` on both targets: the 12 tests of HeaderTests and HelpTests chose the software renderer after another test had drawn, which Goo refuses. They passed alone and failed the same way here in a full run. The choice is now made once, before any test. After that the full tests and proofs pass here: 746 tests, none skipped.

## Emoji list while writing, 2026-12-25

Asked for by the owner. A colon and two letters open a list of the matching GitHub names with their emoji at the caret. Up and Down choose, Enter and Tab put the name in, a press on a row does too, Escape sends the list away until the next colon. The text gets the name, `:smile:`, as before. Names that begin with what was typed come first, the shortest first, then names with a later word that does. The list does not open after a letter, digit or backslash, in code, or when the first character is a digit, so `9:30` and `:p` stay as they are. While no name is typed, only the last 80 characters are looked at, so typing in a long text does not read all of it.

The list is not a Goo portal: a portal takes the focus from the text when it opens. It is placed over the page, under the line or above it, with fewer rows where there is little room.

Limits: names only, in English, so `happy` finds nothing.

Run on ARM64, Debug build, because the Release files were in use: 28 new cases that type in the whole window without a display; the full tests, 774, none skipped. The list was drawn offscreen by itself and looked at, and its place was measured in the window at 1200 and 900 pixels. In a live window with a disposable project, real key presses opened the list, Down and Enter put in the second name; a press with the mouse was not tried there. Not run here: an input method, a screen reader, proofs, typing speed, native publish, x64.

Ctrl+Space, added the same day at the owner's request, opens the list after a colon alone, after one letter or a digit, and again after Escape. It can be changed under Shortcuts. Opened that way the list stays while the name is typed or deleted back to the colon. With nothing typed it holds every name, eight common ones first and then by the alphabet; Page Up and Page Down go through it. Where no name can be, a line says what to type. Some input methods for Chinese use Ctrl+Space themselves; that was not tried.

Run on ARM64, Debug build: seven new cases, all failing before the change. Real key presses in a live window opened the list with Ctrl+Space at a colon and put in a name. Two full runs of the 781 tests failed on time limits only: `Checking_and_reading_metadata_do_not_slow_down_with_each_directive` in both (5.0 and 5.2 s, limit 4 s; 1.3 to 1.5 s alone) and `A_whole_novel_splits_and_undoes_without_a_long_wait` in one (20.8 s, limit 20 s). Four more full runs passed, two Debug and two Release, and so did two without the change. The same tests took between 17 and 43 seconds in all, so the load of the machine is the likely reason. Not run: proofs, native publish, x64.

## Modules on a page of their own, 2026-12-25

Asked for by the owner, because the list in the side panel keeps growing. The page has a search box and, for each module, its switch, a sentence on what it does, its help and, once it is on, its settings. It opens from a button in Library, the Project menu, the command search and Ctrl+Shift+U, which can be changed. Escape, the same key, another page or another document lead away, and help opened from a switch leads back to the page. In safe mode the page says why there are no switches.

What modules add for the open document stays in Library: their lists as before, and their buttons under Module tools, which is there only when a module has some.

Limits: the sentences are in English only and belong to the bundled modules. A module from elsewhere has no switch, as before. Ctrl+Shift+X was tried first, but does not reach the window while the text has the focus.

Run on ARM64, Debug build: five new cases and a changed one in the whole window without a display, which did not compile before the change; the full tests, 789, none skipped. The page and the Library panel were drawn offscreen and looked at. Not run: a live window, a screen reader, proofs, native publish, x64.

## Outliner page, 2026-12-25

A page that edits a Markdown list in a Research document as rows: add, nest, move, fold and note by keyboard, and drag by the mark of a line (pointer input in an embedded window; not tried with a real mouse). Undo takes back what was typed on one line or note at one go; a new line, a move or a drop is a step of its own. `Larik.Markdown/OutlineText.cs` keeps every line it does not change; `Desktop/Outliner.cs` writes each change into the document's buffer.

Run (Release, not native): OutlineTextTests 11/11, OutlinerTests 4/4, HeaderTests, HelpTests and ModulesPageTests. The page was rendered offscreen once and looked at, which found missing indentation, now fixed. Full checks, proofs, native publish and CI: not run.

Not met: folding is not remembered; a line cannot be split at the caret. Not in the plan or requirements.

## Outlines under Write, 2026-12-25

Asked for by the owner: the Outliner page is gone, and a document with `view: outline` in its header is edited as an outline on the Write page. A Markdown or Outline switch sets and removes the field. The binder offers New Markdown document and New outline; an outline made in the Manuscript starts left out of it. The Outline page is now called Overview.

Not met: in an outline, a jump from Find, headings or comments does not show the place; two views and preview are not there.

Added the same day: outline lines and notes use the writing text settings, the switch and Preview are icons, and a line or note that is not being written in reads with its bold, italic, strikethrough and links. Then the formatting shortcuts, Ctrl+Shift+5 for strikethrough among them (the Markdown editor has it too), and the outline's keys moved from under its title to a Help entry, Outline shortcuts. Not met: a link cannot be followed.

Added on 2026-12-25, asked for by the owner: the bundled module GitHub Markdown, off at first. On, it puts Strikethrough, Task list, Table and Alert, a menu of the five types, above the text, and the preview and the Read page show alerts under their names and set table columns. Modules can now add editor buttons and name alerts. Off, what was read before is still read. Not met: a Word export keeps an alert as a quote with its marker; bare email addresses are not linked.

Added on 2026-12-25, asked for by the owner: the Modules page marks Research assistant, Assignment desks, Websites and Synchronization as not ready yet, with the reason, while nothing can be connected to them. The assistant no longer says that research servers can be added by address when they cannot.

Added on 2026-12-26, asked for by the owner: the bundled module Table of contents, off at first. Its button above the text lists the headings of the open document to 1 to 6 levels, and pressing it again rewrites the list. Not met: the entries are not links, the list does not follow the headings by itself, and it covers one document, not the whole manuscript.

Added on 2026-12-26, asked for by the owner: a Modules tab in the side panel. It holds a picture that leads to the Modules page and what each module adds, under its own name: lists, panels, diagrams, and the buttons of exporters, importers and views that were under Module tools. A module with only one button, such as Writing days or Checklist view, has a picture at the top and no section; a view opened from it is read below. Library keeps images, sources, links, import and export, backups and the check. The tabs are pictures now, with their name on hover and for a screen reader, and the name of the open one is written beside them. Diagrams shows only while something draws them. The tab was drawn offscreen, with and without modules, and looked at. Not run: a live window, a screen reader, large text sizes, full checks, native publish, x64, CI.

## Everyday use, 2026-12-28

At the owner's request, five points of a review. Windows 11 ARM64, managed Release build, synthetic projects in disposable folders.

- A search key pressed on Read, Board or Overview goes back to the text and shows the search.
- Find in the text starts with the selection, or the words looked for before, selected.
- Closing the window on a project opens it again next time, once, and the window comes back at its size and place. Close project does not.
- Export offers Word and Markdown.
- The command search has New document, New folder, both exports, Back up now and Close project. Ctrl+N makes a document. The stand-in name of a new item is selected, so typing replaces it.

Run: U01, U02, U04, U05, R04, R05, R09, R11, O11, O12 pass; EverydayTests passed three times. Not run: the full checks, proofs, native publish, x64, CI. Not tried in a real window: reopening at start, the restored window place, and the Export menu by eye. No person has used it.
