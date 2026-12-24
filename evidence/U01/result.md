# U01 binder in the window — signed off 2026-12-25

Date: 2026-12-24. Built on O11. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so U01 stays unchecked.

Built: `Desktop/Binder.cs`, a tree of Manuscript, Research and Trash with create, rename, move by buttons, Alt+arrow keys and drag, trash, restore and a confirmed permanent deletion; taking something out of Research asks first. `Desktop/Desk.cs` holds what the window shows, so tests drive the same actions as the controls. `Desktop/Launcher.cs` creates or opens a project from the window; starting `Larik` with no arguments shows it.

Run: U01 4/4 (tree order equals the outline through create, rename, move, drop and reopen; trash, restore and purge; the Research question; create and open without a command line) and related tests. Proofs, full checks, CI: not run.

Not met or not verified:

- No person has clicked, dragged or typed in the window. Tests call the actions behind the controls, not the controls.
- The file choosers were not opened.
- No list of recent projects.

## Check of the published app

2026-12-24, native win-arm64. The publish passed with only accepted diagnostics (50). The app was started on a disposable project and with no arguments; the start screen and the main window with binder and toolbar were captured, and it closed with exit 0. The Revise and Library columns were also rendered offscreen from a Release (not native) build. No control was operated in the running app: posted clicks did not reach it, so the manual check of the actions is still owed. win-x64 was not published.

## Window restyled

2026-12-24. The two rows of text buttons and the binder's button block became one header, a binder with icons and an actions menu, a tabbed side panel, an outline table and a status line. `Desktop/Look.cs` holds the theme, icons and shared controls. One editor view is shown by default; a header button shows two. Rename is a dialog (F2 or the menu).

Operated in a live window of a Release (not native) build, through Goo's own pointer and key input on a disposable project: create, type and autosave, rename by F2 and by menu, both menus, side panel and two-view toggles, a module switch, the outline checkbox, undo and close. This found that moving a mounted editor to another parent ends the app; the layout now keeps its place. U01 to U04, P04, O06 and O11 tests pass.

Not verified: a person's use, a real drag, Trash and restore from the menu, file choosers in the restyled window, screen readers, win-x64.

Published natively for win-arm64 with only accepted diagnostics (50). The published app opened a new disposable project and closed with exit 0; its controls were not operated.

## Window buttons

2026-12-24. On this Windows 11 preview build (26300) a real click on a system-drawn minimize or maximize button does nothing, in Larik and in Character Map alike, with PowerToys running or closed. Larik now draws its own title bar. It also opens at no more than 75% by 80% of the display, so that restoring a maximized window is visible. In the published win-arm64 app, simulated mouse clicks on minimize, maximize, restore and close each worked at 150% scaling.

The icon cache was not safe across threads, which failed two U01 tests in 3 of 8 runs. With a concurrent cache U01 passed 20 of 20 runs.

Not verified: dragging and edge resizing with the new title bar, Snap Layouts, the 100% monitors, win-x64.

## Signed off, 2026-12-25

At the owner's request. The full checks passed on `main` at `c8985ea`, [run 51671872433](https://github.com/dodyg/larik/actions/runs/51671872433): 536 tests, the proofs, the native publish and its probe, on Windows 11 ARM64 and on native x64 (Windows Server). The owner has used the app and confirmed drag and drop (2026-12-25). This closes the owed check by a person. The owner did not name single steps or the build used; a development build was running that day. This replaces "not run on CI" and "stays unchecked" above. The limits above still hold. A run on x64 Windows 11 is owed at R12, which repeats every check on both targets.
