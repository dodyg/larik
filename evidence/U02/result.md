# U02 commands and save state in the window — own tests pass, not signed off

Date: 2026-12-24. Built on U01. Windows 11 ARM64. Synthetic data. U02 stays unchecked.

Built: `Desktop/Commands.cs`, a toolbar row for undo and redo (also Ctrl+Z and Ctrl+Y outside a text field), Markdown export with items left out for one export, backup, a copy of text that could not be saved, restore of a backup into a new folder (also on the start screen) and retry. The status line shows the save state and why a save failed.

Run: U02 4/4 (undo, redo and the empty case; export with exclusions, replace asked and declined, a wrong file name refused; backup, restore, refusal over an existing folder, reopen; a full disk shown, copied out and retried) and related tests. Proofs, full checks, CI: not run.

Not met or not verified:

- No person has pressed the controls or the keys. The file choosers were not opened.
- "Save a copy" copies only unsaved text; a copy of the whole project is a backup.
- Undo takes the newest action only; there is no list to choose from.

## Check of the published app

2026-12-24, native win-arm64. The publish passed with only accepted diagnostics (50). The app was started on a disposable project and with no arguments; the start screen and the main window with binder and toolbar were captured, and it closed with exit 0. The Revise and Library columns were also rendered offscreen from a Release (not native) build. No control was operated in the running app: posted clicks did not reach it, so the manual check of the actions is still owed. win-x64 was not published.
