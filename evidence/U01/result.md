# U01 binder in the window — own tests pass, not signed off

Date: 2026-12-24. Built on O11. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so U01 stays unchecked.

Built: `Desktop/Binder.cs`, a tree of Manuscript, Research and Trash with create, rename, move by buttons, Alt+arrow keys and drag, trash, restore and a confirmed permanent deletion; taking something out of Research asks first. `Desktop/Desk.cs` holds what the window shows, so tests drive the same actions as the controls. `Desktop/Launcher.cs` creates or opens a project from the window; starting `Larik` with no arguments shows it.

Run: U01 4/4 (tree order equals the outline through create, rename, move, drop and reopen; trash, restore and purge; the Research question; create and open without a command line) and related tests. Proofs, full checks, CI: not run.

Not met or not verified:

- No person has clicked, dragged or typed in the window. Tests call the actions behind the controls, not the controls.
- The file choosers were not opened.
- No list of recent projects.

## Check of the published app

2026-12-24, native win-arm64. The publish passed with only accepted diagnostics (50). The app was started on a disposable project and with no arguments; the start screen and the main window with binder and toolbar were captured, and it closed with exit 0. The Revise and Library columns were also rendered offscreen from a Release (not native) build. No control was operated in the running app: posted clicks did not reach it, so the manual check of the actions is still owed. win-x64 was not published.
