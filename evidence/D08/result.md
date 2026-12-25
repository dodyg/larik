# D08 archives, backups and restore — own tests pass, not signed off

Date: 2026-12-24. Built on D07. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so D08 stays unchecked.

`Storage/Archives.cs` (was `ProjectArchive.cs`) takes originals from the copied database, refuses links, unknown names, case collisions, oversize entries and digest or identity mismatches before writing, restores as a new copy, and duplicates under a new project ID with one checkpoint as baseline. `Backups.cs` keeps seven daily backups of changed projects apart from manual ones and records the last success and failure. A restore sets a copy ID, so the device issues a fresh replica ID.

Run: the 9 D08 tests and the 9 D07 tests (preferences changed). Not run: the P05, D02 and D03 tests, which also use the changed archive code, the rest of the suite, full checks, native builds, CI. Run those first when a full run is asked for.

Limits: there are no queued external actions in the schema yet, so there is nothing to strip; a restored copy has no connection to resume. No screen shows backup status, and nothing calls the daily backup on a schedule yet. A second machine was not used.

PR 8 CI found that the copy ID written into the restored database broke the P05 guarantee that restored files match the inventory. It now lives in `copy.id` beside the database. P05, D02, D03, D07, D08, D12 and D14 tests pass after the change.

## Daily backups in the app

2026-12-25. Until now nothing in the app started a daily backup. `Desktop/DailyBackups.cs` makes one a minute after a project opens and looks again every four hours, or after an hour when one failed. Nothing is made when nothing changed. A later one of the same day takes the place of that day's file, and seven days are kept. It saves the text first, works apart from the window, and is given up when the project closes, leaving the one before it. A failure is told in the status line. Library, Backups shows the last success, a newer failure and the folder, and Restore a backup starts its chooser there.

Backups are now filed per copy of a project. Before, a restored copy, which has the same project ID, would have written over the backup of the original. Backups made earlier stay where they are under `backups/<project>`.

Run: D08 14/14, the new cases 12 times; U01, U02, U05, D14, P05, R10, R11. Tried in a live window on a disposable project with 360,000 characters and ten images: a 189 MB backup took 8 s, and the longest pause while typing was 59 ms, managed Release build on ARM64. That run shortened the first minute. Full checks, native publish, x64, CI: not run.

Not met: DAT-04 on a second computer, so D08 stays unchecked. Backups are on the same disk as the project unless its folder is elsewhere, and the place cannot be chosen. A project open for less than a minute is not backed up. The file chooser was not opened. Closing waits for the file being copied at that moment.

## Long paths, 2026-12-25

CI failed five manual backup tests on both targets with SQLite error 14. The folder per copy made the database path inside a backup's staging folder pass the 260-character Windows limit under the runner's temp folder; a shorter local temp folder hid it. SQLite is now given the extended form of a long path. A test with paths past the limit fails without the change. With a temp path as long as CI's, the five tests and D07, D08, O11 and U02 pass.
