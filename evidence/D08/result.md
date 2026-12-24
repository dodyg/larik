# D08 archives, backups and restore — own tests pass, not signed off

Date: 2026-12-24. Built on D07. Windows 11 ARM64. Synthetic data. Started at the owner's request while earlier tasks are unchecked, so D08 stays unchecked.

`Storage/Archives.cs` (was `ProjectArchive.cs`) takes originals from the copied database, refuses links, unknown names, case collisions, oversize entries and digest or identity mismatches before writing, restores as a new copy, and duplicates under a new project ID with one checkpoint as baseline. `Backups.cs` keeps seven daily backups of changed projects apart from manual ones and records the last success and failure. A restore sets a copy ID, so the device issues a fresh replica ID.

Run: the 9 D08 tests and the 9 D07 tests (preferences changed). Not run: the P05, D02 and D03 tests, which also use the changed archive code, the rest of the suite, full checks, native builds, CI. Run those first when a full run is asked for.

Limits: there are no queued external actions in the schema yet, so there is nothing to strip; a restored copy has no connection to resume. No screen shows backup status, and nothing calls the daily backup on a schedule yet. A second machine was not used.

PR 8 CI found that the copy ID written into the restored database broke the P05 guarantee that restored files match the inventory. It now lives in `copy.id` beside the database. P05, D02, D03, D07, D08, D12 and D14 tests pass after the change.
